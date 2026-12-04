using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PortfolioOptimizer.Application.Abstractions;
using PortfolioOptimizer.Application.Common;
using PortfolioOptimizer.Application.Dtos;
using PortfolioOptimizer.Application.MarketData;
using PortfolioOptimizer.Domain;
using PortfolioOptimizer.MachineLearning.Features;
using PortfolioOptimizer.MachineLearning.Labels;
using PortfolioOptimizer.MachineLearning.Models;
using PortfolioOptimizer.MachineLearning.Strategy;
using PortfolioOptimizer.MachineLearning.Training;

namespace PortfolioOptimizer.Application.MachineLearning;

public sealed class MachineLearningOptions
{
    public const string Section = "MachineLearning";

    /// <summary>Queued or running experiments allowed per user (protects the shared worker).</summary>
    public int MaxActiveExperimentsPerUser { get; set; } = 2;

    /// <summary>Hard time limit for one experiment (training + evaluation + backtest).</summary>
    public int MaxRunMinutes { get; set; } = 30;
}

public static class MlJson
{
    /// <summary>Web defaults, string enums, and NaN/Infinity tolerated as named literals (metrics of empty sets).</summary>
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
    };
}

/// <summary>
/// ML experiment lifecycle for the current user: submit (persisted and queued), inspect, list, re-predict with the stored
/// deployment model (no retraining), delete. All queries are restricted to the owner.
/// </summary>
public sealed class MlExperimentService(
    IApplicationDbContext db,
    PriceQueryService prices,
    MlDataLoader loader,
    MarketDataService marketData,
    Portfolios.PortfolioService portfolios,
    IModelArtifactStore artifacts,
    IBackgroundJobQueue queue,
    ICurrentUser currentUser,
    IOptions<MachineLearningOptions> options,
    TimeProvider clock,
    UnsavedResults unsaved,
    ILogger<MlExperimentService> logger)
{
    public const string Disclaimer =
        "Predictions are uncertain statistical estimates from historical data, not guarantees or investment advice. " +
        "Out-of-sample metrics refer to the test period only; backtests are hypothetical and ignore survivorship bias in today's universe.";

    public static MlCatalogDto Catalog() => new(
        ModelRegistry.Trainers.Select(t => new MlModelFamilyInfo(
            t.Family.ToString(),
            Label(t.Family),
            ModelRegistry.Describe(t.Family),
            Enum.GetValues<PredictionTarget>().Where(target => t.Supports(TargetCatalog.TaskOf(target))).Select(x => x.ToString()).ToList(),
            t.Supports(TaskKind.Regression) ? t.DefaultGrid(TaskKind.Regression).Select(h => h.Values).ToList() : [],
            t.Supports(TaskKind.BinaryClassification) ? t.DefaultGrid(TaskKind.BinaryClassification).Select(h => h.Values).ToList() : [])).ToList(),
        Enum.GetValues<PredictionTarget>().Select(t => new NamedOption(t.ToString(), TargetLabel(t), TargetCatalog.Describe(t, 21, "the benchmark"))).ToList(),
        FeatureCatalog.All.Select(f => new MlFeatureInfo(f.Name, f.Group.ToString(), f.Definition, f.WindowDays, f.RequiresVolume, f.RequiresBenchmark, f.RequiresSectorPeers)).ToList(),
        FeatureCatalog.Version,
        FeatureCatalog.MissingValuePolicy,
        [
            new(nameof(WeightingMethod.EqualWeight), "Equal weight", "Equal weights across the selected top-K stocks."),
            new(nameof(WeightingMethod.RankWeighted), "Rank weighted", "Weights K, K−1, …, 1 by rank (more weight to higher-ranked stocks)."),
            new(nameof(WeightingMethod.InverseVolatility), "Inverse volatility", "Weights ∝ 1/trailing 63-day volatility (risk scaling)."),
            new(nameof(WeightingMethod.ScoreProportional), "Score proportional", "Weights ∝ score above the lowest selected score."),
        ],
        ValidationMethodology,
        ExperimentEngine.BacktestMethodology,
        CreateMlExperimentRequest.MaxUniverse);

    public const string ValidationMethodology =
        "Chronological split of decision dates into training (default 60%), validation (20%) and test (20%) periods – never random. " +
        "Training samples whose label window reaches into the next period are purged (plus an optional embargo). Imputation and scaling " +
        "are fitted on training rows only. Hyperparameters are chosen on the validation period; the selected model is refit on " +
        "training + validation and evaluated once on the untouched test period. A deployment model refit on all realized labels produces " +
        "current predictions; its out-of-sample record is the evaluation model's test result.";

    public async Task<MlExperimentDto> CreateAsync(CreateMlExperimentRequest request, CancellationToken ct)
    {
        var owner = currentUser.RequireUserId();
        var universe = request.Universe.Select(Asset.NormalizeSymbol).Distinct().ToList();
        var benchmark = Asset.NormalizeSymbol(request.BenchmarkSymbol);
        var errors = new Dictionary<string, string[]>();
        var known = await db.Assets.AsNoTracking().Where(a => universe.Contains(a.Symbol) || a.Symbol == benchmark).Select(a => a.Symbol).ToListAsync(ct);
        var unknown = universe.Append(benchmark).Except(known).ToList();
        if (unknown.Count > 0) errors["universe"] = [$"Unknown symbol(s): {string.Join(", ", unknown)}."];
        if (universe.Count < 5) errors["universe"] = ["Select at least 5 distinct stocks."];
        var family = ModelRegistry.Get(request.ModelFamily);
        if (!family.Supports(TargetCatalog.TaskOf(request.Target)))
            errors["modelFamily"] = [$"{Label(request.ModelFamily)} does not support the target {TargetLabel(request.Target)}."];
        var badFeatures = request.Features.Where(f => FeatureCatalog.All.All(c => c.Name != f)).ToList();
        if (badFeatures.Count > 0) errors["features"] = [$"Unknown feature(s): {string.Join(", ", badFeatures)}."];
        if (request.Draft && request.PortfolioId is null) errors["portfolioId"] = ["An unsaved ML Optimization belongs to a portfolio."];
        if (errors.Count > 0) throw new ValidationException(errors);

        // An experiment of a portfolio is computed in that portfolio's base currency (owner-scoped: another user's → 404).
        Portfolio? portfolio = null;
        if (request.PortfolioId is { } portfolioId)
        {
            portfolio = await portfolios.LoadAsync(portfolioId, ct);
            portfolio.EnsureActive();
        }
        // Features, targets and the benchmark are computed in one analysis currency (prices converted with dated FX rates).
        var currency = await UniverseCurrency.ResolveAsync(db, universe, benchmark, portfolio?.BaseCurrency ?? request.Currency, ct);
        benchmark = currency.Benchmark;

        var active = await db.MlExperiments.CountAsync(e => e.OwnerId == owner && (e.Status == JobStatus.Queued || e.Status == JobStatus.Running), ct)
                     + unsaved.OfOwner(owner).Count(r => r.Entity is MlExperiment { Status: JobStatus.Queued or JobStatus.Running });
        if (active >= options.Value.MaxActiveExperimentsPerUser)
            throw new ConflictException($"You already have {active} experiment(s) queued or running (limit {options.Value.MaxActiveExperimentsPerUser}). Wait for them to finish.");

        var settings = await prices.SettingsAsync(ct);
        var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        var normalized = request with { Universe = universe, BenchmarkSymbol = benchmark, Currency = currency.Currency };
        var experiment = new MlExperiment
        {
            Id = Guid.NewGuid(),
            OwnerId = owner,
            PortfolioId = portfolio?.Id,
            Name = string.IsNullOrWhiteSpace(request.Name)
                ? $"{Label(request.ModelFamily)} · {TargetLabel(request.Target)} · {request.HorizonDays}d · {universe.Count} stocks"
                : request.Name.Trim(),
            Status = JobStatus.Queued,
            ProgressMessage = "Queued",
            CreatedAtUtc = clock.GetUtcNow().UtcDateTime,
            ModelFamily = request.ModelFamily.ToString(),
            Target = request.Target.ToString(),
            HorizonDays = request.HorizonDays,
            FeatureSetVersion = FeatureCatalog.Version,
            Symbols = universe,
            BenchmarkSymbol = benchmark,
            PriceSource = settings.ActiveProvider,
            Currency = currency.Currency,
            HistoryStart = today.AddYears(-request.HistoryYears),
            HistoryEnd = today,
            ConfigJson = JsonSerializer.Serialize(normalized, MlJson.Options),
        };
        if (currency.Note is not null) experiment.Warnings.Add(currency.Note);
        // Missing history (typically an index benchmark or newly selected stocks) is downloaded first: the experiment then runs
        // in the data lane right after that download, so it starts once the prices are stored (D-78); otherwise in its own lane.
        var queued = await marketData.EnsureHistoryAsync([.. universe, benchmark], experiment.HistoryStart, MlDataLoader.MinimumObservations, ct);
        if (queued.Count > 0)
            experiment.Warnings.Add($"Price history for {string.Join(", ", queued)} was incomplete and is downloaded before training starts.");
        if (request.Draft)
            unsaved.Put(new UnsavedResult { Id = experiment.Id, OwnerId = owner, PortfolioId = portfolio!.Id, Entity = experiment, ExpiresAtUtc = unsaved.NewExpiry() });
        else
        {
            db.MlExperiments.Add(experiment);
            await db.SaveChangesAsync(ct);
        }
        await queue.EnqueueAsync(new BackgroundJob(BackgroundJobKind.MlExperiment, experiment.Id, queued.Count > 0 ? JobLane.Data : null), ct);
        logger.LogInformation("ML experiment {ExperimentId} queued by {UserId}: {Family} {Target}", experiment.Id, owner, request.ModelFamily, request.Target);
        return await ToDtoAsync(experiment, ct);
    }

    /// <summary>One page of the caller's ML Optimizations, optionally limited to one portfolio or to unlinked ones.</summary>
    /// <param name="portfolioId">Only experiments of this portfolio (one of the caller's).</param>
    /// <param name="unlinked">Only experiments without a portfolio (created before portfolios were recorded).</param>
    public async Task<PagedResult<MlExperimentSummaryDto>> ListAsync(int page, int pageSize, CancellationToken ct, Guid? portfolioId = null, bool unlinked = false)
    {
        if (page < 1 || pageSize is < 1 or > 100) throw new ValidationException("Invalid paging parameters (page ≥ 1, 1 ≤ pageSize ≤ 100).");
        var owner = currentUser.RequireUserId();
        var q = db.MlExperiments.AsNoTracking().Where(e => e.OwnerId == owner);
        if (portfolioId is { } pid) q = q.Where(e => e.PortfolioId == pid);
        if (unlinked) q = q.Where(e => e.PortfolioId == null);
        var total = await q.CountAsync(ct);
        var items = await q.OrderByDescending(e => e.CreatedAtUtc).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);
        return new PagedResult<MlExperimentSummaryDto>(items.Select(Summary).ToList(), page, pageSize, total);
    }

    public async Task<MlExperimentDto> GetAsync(Guid id, CancellationToken ct) => await ToDtoAsync(await LoadAsync(id, ct), ct);

    public async Task<IReadOnlyList<MlModelVersionDto>> GetModelVersionsAsync(Guid id, CancellationToken ct) =>
        (await LoadAsync(id, ct)).ModelVersions.OrderBy(v => v.Version).Select(ToDto).ToList();

    public async Task<IReadOnlyList<MlPredictionSetDto>> GetPredictionSetsAsync(Guid id, CancellationToken ct)
    {
        var experiment = await LoadAsync(id, ct);
        // Only sets whose model version is part of the experiment snapshot loaded above (the job may commit in between).
        if (unsaved.Find(id)?.PredictionSet is MlPredictionSet draftSet) return [await ToDtoAsync(draftSet, experiment, ct)];
        var versionIds = experiment.ModelVersions.Select(v => v.Id).ToList();
        var sets = await db.MlPredictionSets.AsNoTracking().Where(p => p.ExperimentId == id && versionIds.Contains(p.ModelVersionId))
            .OrderByDescending(p => p.CreatedAtUtc).Take(20).ToListAsync(ct);
        var result = new List<MlPredictionSetDto>();
        foreach (var set in sets) result.Add(await ToDtoAsync(set, experiment, ct));
        return result;
    }

    /// <summary>
    /// Scores the latest available data with the experiment's stored deployment model (artifact checksum verified) and
    /// stores the prediction set. The model is not retrained; a different model version is never substituted silently.
    /// </summary>
    public async Task<MlPredictionSetDto> PredictAsync(Guid id, CancellationToken ct)
    {
        var experiment = await LoadAsync(id, ct);
        if (unsaved.Contains(id)) throw new ConflictException("Save the ML Optimization before scoring new data with it.");
        if (experiment.Status != JobStatus.Succeeded) throw new ConflictException("Only completed experiments can produce predictions.");
        var version = experiment.ModelVersions.Where(v => v.Role == "Deployment").MaxBy(v => v.Version)
                      ?? throw new ConflictException("The experiment has no deployment model.");
        var bytes = await artifacts.ReadAsync(version.ArtifactPath, ct);
        var (manifest, model) = ModelArtifact.Deserialize(bytes, version.ArtifactSha256);
        if (!manifest.FeatureNames.SequenceEqual(version.FeatureNames) || manifest.FeatureSetVersion != FeatureCatalog.Version)
            throw new ConflictException($"Model version {version.Version} was trained with feature set {manifest.FeatureSetVersion}; the current feature definitions ({FeatureCatalog.Version}) differ. Run a new experiment.");

        var request = JsonSerializer.Deserialize<CreateMlExperimentRequest>(experiment.ConfigJson, MlJson.Options)!;
        var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        var data = await loader.LoadAsync(experiment.Symbols, experiment.BenchmarkSymbol, experiment.PriceSource, today.AddYears(-2), today, experiment.Currency, ct);
        var engine = new FeatureEngine(data.Panel, manifest.FeatureNames.Select(FeatureCatalog.Get).ToList());
        var dataset = PortfolioOptimizer.MachineLearning.Data.Dataset.Build(data.Panel, engine, manifest.Target, manifest.HorizonDays, sampleStep: 21);
        var snapshot = ExperimentEngine.PredictLatest(dataset, model, MlExperimentRunner.ToConfiguration(request), residualQuantiles: null);

        var set = new MlPredictionSet
        {
            Id = Guid.NewGuid(),
            ExperimentId = experiment.Id,
            ModelVersionId = version.Id,
            AsOfDate = snapshot.AsOf,
            CreatedAtUtc = clock.GetUtcNow().UtcDateTime,
            HorizonDays = snapshot.HorizonDays,
            CashWeight = snapshot.CashWeight,
            IntervalMethod = null,
            Notes = [.. snapshot.ConstructionNotes, .. data.Warnings.Take(10)],
            UsesSimulatedData = data.UsesSimulatedData,
            PredictionsJson = JsonSerializer.Serialize(snapshot.Predictions, MlJson.Options),
        };
        db.MlPredictionSets.Add(set);
        await db.SaveChangesAsync(ct);
        return await ToDtoAsync(set, experiment, ct);
    }

    /// <summary>
    /// Save (D-80): writes an unsaved, finished experiment of the caller – model files, model versions, prediction set, results –
    /// and its finished backtests. An experiment that is already stored is returned as it is; still training or a backtest still
    /// running → 409; a failed one cannot be saved; another user's or an expired one → 404.
    /// </summary>
    public async Task<MlExperimentDto> SaveAsync(Guid id, CancellationToken ct)
    {
        var owner = currentUser.RequireUserId();
        if (unsaved.Get(id, owner) is not { } draft) return await GetAsync(id, ct);
        var experiment = draft.As<MlExperiment>();
        if (experiment.Status is JobStatus.Queued or JobStatus.Running) throw new ConflictException("The ML Optimization is still learning; save it once it has finished.");
        if (experiment.Status != JobStatus.Succeeded) throw new ConflictException("Only a finished ML Optimization can be saved.");
        var portfolio = await portfolios.LoadAsync(draft.PortfolioId, ct);
        portfolio.EnsureActive();
        var backtests = unsaved.ChildrenOf(id);
        if (backtests.Any(b => b.As<BacktestRun>().Status is JobStatus.Queued or JobStatus.Running))
            throw new ConflictException("A backtest of this ML Optimization is still running; save once it has finished.");

        foreach (var version in experiment.ModelVersions)
        {
            var bytes = draft.Artifacts.TryGetValue(version.Id, out var b) ? b : throw new ConflictException("The model file of this ML Optimization is missing; run it again.");
            var stored = await artifacts.SaveAsync(experiment.Id, version.Id, bytes, ct);
            version.ArtifactPath = stored.RelativePath;
            version.ArtifactSha256 = stored.Sha256;
            version.ArtifactSizeBytes = stored.SizeBytes;
        }
        try
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            db.MlExperiments.Add(experiment); // with its model versions
            if (draft.PredictionSet is MlPredictionSet set) db.MlPredictionSets.Add(set);
            foreach (var bt in backtests) db.Backtests.Add(bt.As<BacktestRun>());
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        catch
        {
            await artifacts.DeleteExperimentAsync(experiment.Id, CancellationToken.None);
            throw;
        }
        unsaved.Remove(id);
        logger.LogInformation("ML experiment {ExperimentId} saved with {Backtests} backtest(s)", id, backtests.Count);
        return await GetAsync(id, ct);
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct)
    {
        if (unsaved.Get(id, currentUser.RequireUserId()) is { } draft)
        {
            if (draft.As<MlExperiment>().Status is JobStatus.Queued or JobStatus.Running) throw new ConflictException("A queued or running experiment cannot be deleted.");
            unsaved.Remove(id);
            return;
        }
        var experiment = await LoadAsync(id, ct, tracking: true);
        if (experiment.Status is JobStatus.Queued or JobStatus.Running) throw new ConflictException("A queued or running experiment cannot be deleted.");
        await using (var tx = await db.Database.BeginTransactionAsync(ct))
        {
            // Prediction sets reference model versions (restrict): remove them before the versions and the experiment.
            await db.MlPredictionSets.Where(p => p.ExperimentId == id).ExecuteDeleteAsync(ct);
            db.MlExperiments.Remove(experiment);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        await artifacts.DeleteExperimentAsync(id, ct);
    }

    /// <summary>
    /// Links an experiment to one of the caller's portfolios (or unlinks it). Experiments created before portfolios were
    /// recorded are assigned this way – never by guessing. The experiment's currency must be the portfolio's base currency,
    /// because its strategy was trained on returns in that currency.
    /// </summary>
    public async Task<MlExperimentDto> AssignPortfolioAsync(Guid id, Guid? portfolioId, CancellationToken ct)
    {
        if (unsaved.Contains(id)) throw new ConflictException("Save the ML Optimization first.");
        var experiment = await LoadAsync(id, ct, tracking: true);
        if (portfolioId is { } pid)
        {
            var portfolio = await portfolios.LoadAsync(pid, ct);
            if (portfolio.BaseCurrency != experiment.Currency)
                throw new ValidationException("portfolioId",
                    $"The experiment was computed in {experiment.Currency}; the portfolio's currency is {portfolio.BaseCurrency}. Run a new experiment from that portfolio instead.");
        }
        experiment.PortfolioId = portfolioId;
        await db.SaveChangesAsync(ct);
        return await ToDtoAsync(experiment, ct);
    }

    /// <summary>Loads an experiment of the current user (other users' experiments are reported as not found).</summary>
    public async Task<MlExperiment> LoadAsync(Guid id, CancellationToken ct, bool tracking = false)
    {
        var owner = currentUser.RequireUserId();
        if (!tracking && unsaved.Get(id, owner) is { } draft) return draft.As<MlExperiment>();
        var q = db.MlExperiments.Include(e => e.ModelVersions).Where(e => e.Id == id && e.OwnerId == owner);
        if (!tracking) q = q.AsNoTracking();
        return await q.SingleOrDefaultAsync(ct) ?? throw new NotFoundException("ML experiment", id);
    }

    private async Task<MlExperimentDto> ToDtoAsync(MlExperiment e, CancellationToken ct)
    {
        // The experiment and its versions were loaded together; a running job may commit sets afterwards, so only use
        // sets that belong to the loaded versions (consistent view).
        var versionIds = e.ModelVersions.Select(v => v.Id).ToList();
        var draft = unsaved.Find(e.Id);
        var latestSet = draft is not null ? draft.PredictionSet as MlPredictionSet : versionIds.Count == 0 ? null : await db.MlPredictionSets.AsNoTracking()
            .Where(p => p.ExperimentId == e.Id && versionIds.Contains(p.ModelVersionId))
            .OrderByDescending(p => p.CreatedAtUtc).FirstOrDefaultAsync(ct);
        return new MlExperimentDto(
            Summary(e) with { IsSaved = draft is null },
            JsonSerializer.Deserialize<CreateMlExperimentRequest>(e.ConfigJson, MlJson.Options)!,
            e.FeatureSetVersion,
            e.BenchmarkSymbol,
            e.Symbols,
            e.PriceSource,
            e.HistoryStart,
            e.HistoryEnd,
            e.DataSnapshotHash,
            e.StartedAtUtc,
            e.DurationMs,
            e.Warnings,
            e.ResultJson is null ? null : JsonSerializer.Deserialize<MlResultDocument>(e.ResultJson, MlJson.Options),
            e.ModelVersions.OrderBy(v => v.Version).Select(ToDto).ToList(),
            latestSet is null ? null : await ToDtoAsync(latestSet, e, ct),
            Disclaimer, e.Currency);
    }

    public async Task<MlBacktestDocument?> GetBacktestAsync(Guid id, CancellationToken ct)
    {
        var e = await LoadAsync(id, ct);
        return e.BacktestJson is null ? null : JsonSerializer.Deserialize<MlBacktestDocument>(e.BacktestJson, MlJson.Options);
    }

    private async Task<MlPredictionSetDto> ToDtoAsync(MlPredictionSet set, MlExperiment experiment, CancellationToken ct)
    {
        var version = experiment.ModelVersions.Single(v => v.Id == set.ModelVersionId);
        var predictions = JsonSerializer.Deserialize<List<StockPrediction>>(set.PredictionsJson, MlJson.Options) ?? [];
        var symbols = predictions.Select(p => p.Symbol).ToList();
        var assets = await db.Assets.AsNoTracking().Where(a => symbols.Contains(a.Symbol)).ToDictionaryAsync(a => a.Symbol, ct);
        var latest = await prices.GetLatestPricesAsync(assets.Values.Select(a => a.Id).ToList(), experiment.PriceSource, 5, ct);
        return new MlPredictionSetDto(set.Id, version.Id, version.Version, version.Role, version.TrainedThrough, set.AsOfDate, set.CreatedAtUtc,
            set.HorizonDays, set.CashWeight, set.IntervalMethod, set.Notes, set.UsesSimulatedData,
            predictions.Select(p =>
            {
                assets.TryGetValue(p.Symbol, out var a);
                LatestPrice? lp = a is null ? null : latest.GetValueOrDefault(a.Id);
                return new MlPredictionDto(p.Symbol, a?.Name, p.Sector ?? a?.Sector, lp?.Price, lp?.PriceDate, p.PredictedValue, p.Score, p.Rank,
                    p.Selected, p.TargetWeight, p.IntervalLow, p.IntervalHigh, p.Drivers, a?.Currency);
            }).ToList());
    }

    private static MlExperimentSummaryDto Summary(MlExperiment e)
    {
        MlResultDocument? r = null;
        var config = JsonSerializer.Deserialize<CreateMlExperimentRequest>(e.ConfigJson, MlJson.Options);
        if (e.ResultJson is not null) r = JsonSerializer.Deserialize<MlResultDocument>(e.ResultJson, MlJson.Options);
        double? backtestReturn = null;
        if (e.BacktestJson is not null)
        {
            var bt = JsonSerializer.Deserialize<MlBacktestDocument>(e.BacktestJson, MlJson.Options);
            backtestReturn = bt?.Performance.FirstOrDefault()?.AnnualizedReturn.Value;
        }
        return new MlExperimentSummaryDto(e.Id, e.Name, e.Status, e.ProgressPercent, e.ProgressMessage,
            Enum.Parse<ModelFamily>(e.ModelFamily), Enum.Parse<PredictionTarget>(e.Target), e.HorizonDays, e.Symbols.Count,
            e.CreatedAtUtc, e.CompletedAtUtc, e.UsesSimulatedData, e.IsExploratory,
            r?.TestMetrics.Ranking.MeanInformationCoefficient, r?.TestMetrics.Regression?.OutOfSampleR2, r?.TestMetrics.Classification?.RocAuc,
            backtestReturn, e.Error, e.PortfolioId, e.Currency, config?.TopK, config?.Weighting);
    }

    private static MlModelVersionDto ToDto(MlModelVersion v) => new(v.Id, v.Version, v.Role, v.ModelFamily, v.TrainedFrom, v.TrainedThrough, v.TrainingSamples,
        JsonSerializer.Deserialize<Dictionary<string, double>>(v.HyperparametersJson, MlJson.Options) ?? [], v.FeatureNames, v.FeatureSetVersion,
        v.ArtifactSha256, v.ArtifactSizeBytes, v.CreatedAtUtc);

    public static string Label(ModelFamily f) => f switch
    {
        ModelFamily.RidgeRegression => "Ridge regression",
        ModelFamily.LogisticRegression => "Logistic regression",
        ModelFamily.RandomForest => "Random forest",
        ModelFamily.GradientBoosting => "Gradient boosting",
        _ => f.ToString(),
    };

    public static string TargetLabel(PredictionTarget t) => t switch
    {
        PredictionTarget.ForwardReturn => "Forward return",
        PredictionTarget.ForwardExcessReturn => "Forward excess return",
        PredictionTarget.OutperformBenchmark => "Probability of outperformance",
        PredictionTarget.ForwardVolatility => "Forward volatility",
        _ => t.ToString(),
    };
}
