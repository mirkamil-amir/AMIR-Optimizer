using System.Net;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using PortfolioOptimizer.Infrastructure.Llm;
using PortfolioOptimizer.Application.Dtos;
using PortfolioOptimizer.Domain;
using PortfolioOptimizer.MachineLearning.Models;

namespace PortfolioOptimizer.IntegrationTests;

/// <summary>
/// Comparing and backtesting the optimizations of one portfolio on the shared evaluation engine: mathematical vs
/// mathematical, ML vs ML, mathematical vs ML; only within the same portfolio of the same user.
/// </summary>
public sealed class StrategyComparisonTests(StrategyComparisonTests.Shared shared) : IClassFixture<StrategyComparisonTests.Shared>, IAsyncLifetime
{
    /// <summary>
    /// Seven years of prices and one user's "Comparison" portfolio with two Math Optimizations and one ML Optimization,
    /// created once: the tests only read them (and add their own optimizations, portfolios and comparisons).
    /// </summary>
    public sealed class Shared : SharedApi
    {
        public HttpClient User { get; private set; } = null!;
        public PortfolioDto Portfolio { get; private set; } = null!;
        public OptimizationRunDto Run { get; private set; } = null!;
        public OptimizationRunDto Run2 { get; private set; } = null!;
        public MlExperimentDto Experiment { get; private set; } = null!;

        protected override async Task SeedAsync(HttpClient admin)
        {
            await SyncAsync(admin, 7);
            (User, _) = await Factory.CreateApprovedUserAsync(admin);
            Portfolio = await CreatePortfolioAsync(User, "Comparison", "USD");
            Run = await RunAsync(User, Portfolio.Id, ObjectiveKind.MinimumVariance);
            Run2 = await RunAsync(User, Portfolio.Id, ObjectiveKind.MaximumSharpe);
            Experiment = await ExperimentAsync(User, Portfolio.Id, ModelFamily.RidgeRegression, 6);
        }
    }

    private static readonly string[] Universe = ["AAPL", "MSFT", "NVDA", "AMZN", "GOOGL", "META", "JPM", "JNJ", "XOM", "PG"];
    private readonly ApiFactory _factory = shared.Factory;
    private readonly HttpClient _user = shared.User;
    private readonly PortfolioDto _portfolio = shared.Portfolio;
    private readonly OptimizationRunDto _run = shared.Run;
    private readonly OptimizationRunDto _run2 = shared.Run2;
    private readonly MlExperimentDto _experiment = shared.Experiment;
    private HttpClient _admin = null!;

    public async Task InitializeAsync() => _admin = await _factory.CreateAdminSessionAsync();

    public Task DisposeAsync()
    {
        _admin.Dispose();
        return Task.CompletedTask;
    }

    private static async Task<PortfolioDto> CreatePortfolioAsync(HttpClient client, string name, string currency) =>
        await (await client.PostJsonAsync("/api/v1/portfolios", new CreatePortfolioRequest
        {
            Name = name,
            BaseCurrency = currency,
            Settings = new PortfolioSettingsDto { Universe = [.. Universe], MaxWeight = 0.3, LookbackDays = 252, Objective = ObjectiveKind.MinimumVariance },
        })).ReadAsync<PortfolioDto>();

    private Task<OptimizationRunDto> RunAsync(Guid portfolioId, ObjectiveKind objective) => RunAsync(_user, portfolioId, objective);

    private Task<MlExperimentDto> ExperimentAsync(Guid? portfolioId, ModelFamily family, int years) => ExperimentAsync(_user, portfolioId, family, years);

    private static async Task<OptimizationRunDto> RunAsync(HttpClient user, Guid portfolioId, ObjectiveKind objective)
    {
        var run = await (await user.PostJsonAsync($"/api/v1/portfolios/{portfolioId}/optimization-runs", new RunOptimizationRequest
        {
            Settings = new PortfolioSettingsDto { Universe = [.. Universe], MaxWeight = 0.3, LookbackDays = 252, Objective = objective },
            PersistSettings = false,
        })).ReadAsync<OptimizationRunDto>();
        Assert.Equal(OptimizationRunStatus.Succeeded, run.Status);
        return run;
    }

    private static async Task<MlExperimentDto> ExperimentAsync(HttpClient user, Guid? portfolioId, ModelFamily family, int years)
    {
        var created = await (await user.PostJsonAsync("/api/v1/ml/experiments", new CreateMlExperimentRequest
        {
            Universe = [.. Universe], ModelFamily = family, HistoryYears = years, TopK = 4, MaxWeight = 0.3, PortfolioId = portfolioId,
        })).ReadAsync<MlExperimentDto>();
        var done = await WaitAsync<MlExperimentDto>(user, $"/api/v1/ml/experiments/{created.Summary.Id}", e => e.Summary.Status);
        Assert.True(done.Summary.Status == JobStatus.Succeeded, done.Summary.Error);
        return done;
    }

    private static async Task<T> WaitAsync<T>(HttpClient client, string url, Func<T, JobStatus> status)
    {
        for (var i = 0; i < 600; i++)
        {
            var value = await (await client.GetAsync(url)).ReadAsync<T>();
            if (status(value) is not (JobStatus.Queued or JobStatus.Running)) return value;
            await Task.Delay(200);
        }
        throw new TimeoutException(url);
    }

    private static StrategyRef Math(OptimizationRunDto run) => new() { Kind = OptimizationKind.Mathematical, Id = run.Id };
    private static StrategyRef Ml(MlExperimentDto e) => new() { Kind = OptimizationKind.MachineLearning, Id = e.Summary.Id };

    private CreateStrategyComparisonRequest Request(StrategyRef a, StrategyRef b) => new() { PortfolioId = _portfolio.Id, StrategyA = a, StrategyB = b };

    private async Task<StrategyComparisonDto> CompareAsync(CreateStrategyComparisonRequest request)
    {
        var response = await _user.PostJsonAsync("/api/v1/strategy-comparisons", request);
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var queued = await response.ReadAsync<StrategyComparisonDto>();
        var done = await WaitAsync<StrategyComparisonDto>(_user, $"/api/v1/strategy-comparisons/{queued.Summary.Id}", c => c.Summary.Status);
        Assert.True(done.Summary.Status == JobStatus.Succeeded, done.Summary.Error);
        return done;
    }

    [Fact]
    public async Task MathematicalVsMl_UsesSharedConventions_AndRanksFairly()
    {
        var c = await CompareAsync(Request(Math(_run), Ml(_experiment)) with { IncludeHybrid = true });
        var r = c.Result!;
        // Defaults to the ML experiment's untouched test period.
        Assert.Equal(_experiment.Results!.TestPeriod.Start, c.Summary.EvaluationStart);
        Assert.Equal(_portfolio.Id, c.Summary.PortfolioId);
        Assert.Equal(["a", "b", "hybrid", "equal", "benchmark"], r.Strategies.Select(s => s.Key));
        Assert.Equal([StrategyKind.Mathematical, StrategyKind.MachineLearning], r.Strategies.Take(2).Select(s => s.Kind));
        Assert.StartsWith("A: ", r.Strategies[0].Name);
        Assert.All(r.Strategies, s => Assert.Equal(r.Dates.Count, s.Values.Count));
        Assert.All(r.Strategies, s => Assert.Equal(100_000, s.Values[0], 6));

        // Identical rebalance dates for every rebalancing strategy (shared simulator).
        var signalDates = r.Strategies.Where(s => s.Kind != StrategyKind.Benchmark).Select(s => string.Join(",", s.Rebalances.Select(x => x.SignalDate))).Distinct().ToList();
        Assert.Single(signalDates);
        Assert.All(r.Strategies[0].Rebalances, x => Assert.True(x.ExecutionDate > x.SignalDate));

        Assert.True(r.Fairness.IsFair, string.Join(" | ", r.Fairness.Issues));
        Assert.NotNull(r.RankingBySharpe);
        Assert.Equal(c.Summary.IsFair, true);
        var overlap = Assert.Single(r.Overlaps);
        Assert.InRange(overlap.JaccardSimilarity, 0, 1);
        Assert.All(r.Strategies.Take(2), s => Assert.True(s.Performance.Rebalances > 0 && s.Performance.TotalTransactionCosts > 0));
        Assert.Contains(r.Strategies, s => s.AverageSectorExposure.Count > 0);
        var strategies = c.Configuration.Strategies!;
        Assert.Equal(_run.Settings.MaxWeight, strategies[0].MathSettings!.MaxWeight);
        Assert.Equal(_experiment.Results!.SelectedHyperparameters, strategies[1].MlHyperparameters);
    }

    [Fact]
    public async Task MathematicalVsMathematical_AndMlVsMl_AreComparable()
    {
        var math = await CompareAsync(Request(Math(_run), Math(_run2)) with { IncludeHybrid = true });
        // Two mean-variance strategies: no hybrid (it needs one ML and one mathematical strategy); three years by default.
        Assert.Equal(["a", "b", "equal", "benchmark"], math.Result!.Strategies.Select(s => s.Key));
        Assert.All(math.Result.Strategies.Take(2), s => Assert.Equal(StrategyKind.Mathematical, s.Kind));
        Assert.Equal(DateOnly.FromDateTime(DateTime.UtcNow).AddYears(-3), math.Summary.EvaluationStart);
        Assert.Single(math.Result.Overlaps);

        var second = await ExperimentAsync(_portfolio.Id, ModelFamily.RandomForest, 6);
        var ml = await CompareAsync(Request(Ml(_experiment), Ml(second)));
        Assert.Equal(["a", "b", "equal", "benchmark"], ml.Result!.Strategies.Select(s => s.Key));
        Assert.All(ml.Result.Strategies.Take(2), s => Assert.Equal(StrategyKind.MachineLearning, s.Kind));
        Assert.Equal(2, ml.Summary.StrategyLabels!.Count);
        // The compared optimizations' ids, A then B: the Arena step lists the comparisons of one optimization (D-77).
        Assert.Equal([_run.Id, _run2.Id], math.Summary.StrategyIds);
        Assert.Equal([_experiment.Summary.Id, second.Summary.Id], ml.Summary.StrategyIds);
    }

    [Fact]
    public async Task EvaluationOverlappingMlValidation_IsFlagged_AndNotRanked()
    {
        var start = _experiment.Results!.ValidationPeriod.Start;
        var c = await CompareAsync(Request(Math(_run), Ml(_experiment)) with { StartDate = start });
        Assert.False(c.Result!.Fairness.IsFair);
        Assert.Contains(c.Result.Fairness.Issues, i => i.Contains("partly in-sample"));
        Assert.Null(c.Result.RankingBySharpe);
    }

    [Fact]
    public async Task OnlyOptimizationsOfTheSamePortfolio_OfTheSameUser_CanBeCompared()
    {
        // An experiment of another portfolio, and one without a portfolio, are not part of this portfolio.
        var other = await CreatePortfolioAsync(_user, "Other", "USD");
        var foreign = await ExperimentAsync(other.Id, ModelFamily.RidgeRegression, 5);
        Assert.Equal(HttpStatusCode.NotFound, (await _user.PostJsonAsync("/api/v1/strategy-comparisons", Request(Math(_run), Ml(foreign)))).StatusCode);
        var unlinked = await ExperimentAsync(null, ModelFamily.RidgeRegression, 5);
        Assert.Equal(HttpStatusCode.NotFound, (await _user.PostJsonAsync("/api/v1/strategy-comparisons", Request(Math(_run), Ml(unlinked)))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _user.PostJsonAsync("/api/v1/strategy-comparisons",
            Request(new StrategyRef { Kind = OptimizationKind.Mathematical, Id = Guid.NewGuid() }, Ml(_experiment)))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await _user.PostJsonAsync("/api/v1/strategy-comparisons", Request(Math(_run), Math(_run)))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await _user.PostJsonAsync("/api/v1/strategy-comparisons",
            Request(Math(_run), Ml(_experiment)) with { Rebalance = RebalanceKind.None })).StatusCode);

        // The portfolio's strategy list holds its runs and linked experiments only.
        var listed = await (await _user.GetAsync($"/api/v1/portfolios/{_portfolio.Id}/strategies")).ReadAsync<List<PortfolioStrategyDto>>();
        Assert.Contains(listed, s => s.Kind == OptimizationKind.Mathematical && s.Id == _run.Id);
        Assert.Contains(listed, s => s.Kind == OptimizationKind.MachineLearning && s.Id == _experiment.Summary.Id);
        Assert.DoesNotContain(listed, s => s.Id == foreign.Summary.Id || s.Id == unlinked.Summary.Id);

        // Another user sees none of it.
        var (stranger, _) = await _factory.CreateApprovedUserAsync(_admin);
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.GetAsync($"/api/v1/portfolios/{_portfolio.Id}/strategies")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.PostJsonAsync("/api/v1/strategy-comparisons", Request(Math(_run), Ml(_experiment)))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.PutJsonAsync($"/api/v1/ml/experiments/{unlinked.Summary.Id}/portfolio",
            new AssignMlExperimentPortfolioRequest(_portfolio.Id))).StatusCode);
    }

    [Fact]
    public async Task AnUnlinkedExperiment_CanBeAssigned_ToAPortfolioOfItsCurrency()
    {
        var unlinked = await ExperimentAsync(null, ModelFamily.RidgeRegression, 5);
        Assert.Null(unlinked.Summary.PortfolioId);
        var withoutPortfolio = await (await _user.GetAsync("/api/v1/ml/experiments?unlinked=true")).ReadAsync<PagedResult<MlExperimentSummaryDto>>();
        // The class's user also keeps unlinked experiments of other tests: the filter returns only unlinked ones, ours among them.
        Assert.Contains(unlinked.Summary.Id, withoutPortfolio.Items.Select(e => e.Id));
        Assert.All(withoutPortfolio.Items, e => Assert.Null(e.PortfolioId));
        var eur = await CreatePortfolioAsync(_user, "Euro", "EUR");
        var mismatch = await _user.PutJsonAsync($"/api/v1/ml/experiments/{unlinked.Summary.Id}/portfolio", new AssignMlExperimentPortfolioRequest(eur.Id));
        Assert.Equal(HttpStatusCode.BadRequest, mismatch.StatusCode);

        var assigned = await (await _user.PutJsonAsync($"/api/v1/ml/experiments/{unlinked.Summary.Id}/portfolio",
            new AssignMlExperimentPortfolioRequest(_portfolio.Id))).ReadAsync<MlExperimentDto>();
        Assert.Equal(_portfolio.Id, assigned.Summary.PortfolioId);
        var mine = await (await _user.GetAsync($"/api/v1/ml/experiments?portfolioId={_portfolio.Id}")).ReadAsync<PagedResult<MlExperimentSummaryDto>>();
        Assert.Contains(mine.Items, e => e.Id == unlinked.Summary.Id);
        await CompareAsync(Request(Ml(_experiment), Ml(assigned)));
    }

    [Fact]
    public async Task EveryOptimization_CanBeBacktested_OverAChosenPeriod()
    {
        var end = DateOnly.FromDateTime(DateTime.UtcNow);
        var start = end.AddYears(-2);
        foreach (var strategy in new[] { Math(_run), Ml(_experiment) })
        {
            var response = await _user.PostJsonAsync("/api/v1/backtests/from-strategy", new CreateStrategyBacktestRequest
            {
                PortfolioId = _portfolio.Id, Strategy = strategy, StartDate = start, EndDate = end, TransactionCostBps = 10,
            });
            Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
            var queued = await response.ReadAsync<BacktestDto>();
            var done = await WaitAsync<BacktestDto>(_user, $"/api/v1/backtests/{queued.Id}", b => b.Status);
            Assert.True(done.Status == JobStatus.Succeeded, done.Error);
            var r = done.Result!;
            Assert.Equal(strategy.Kind, done.Config.Strategy!.Kind);
            Assert.Equal(strategy.Id, done.Config.Strategy.SourceId);
            Assert.Equal(_portfolio.Id, done.Config.PortfolioId);
            Assert.True(r.Dates[0] >= start && r.Dates[^1] <= end);
            Assert.Equal(100_000, r.Values["Strategy"][0], 6);
            Assert.True(r.Rebalances.Count > 3 && r.Rebalances.Any(x => x.Weights.Count > 0));
            Assert.All(r.Rebalances, x => Assert.True(x.ExecutionDate > x.SignalDate));
            if (strategy.Kind == OptimizationKind.MachineLearning)
            {
                // The period starts before the experiment's test period: said so, never presented as out-of-sample.
                Assert.Contains(r.Warnings, w => w.StartsWith("Partly in-sample"));
                Assert.Contains("retrained", r.Methodology);
            }
        }
        var list = await (await _user.GetAsync($"/api/v1/backtests?portfolioId={_portfolio.Id}")).ReadAsync<PagedResult<BacktestSummaryDto>>();
        Assert.Equal([OptimizationKind.MachineLearning, OptimizationKind.Mathematical], list.Items.Take(2).Select(b => b.StrategyKind!.Value));
        // The backtested optimization's id, so Solver's and Pattern's Backtesting step can list its own backtests (D-77).
        Assert.Equal([_experiment.Summary.Id, _run.Id], list.Items.Take(2).Select(b => b.StrategyId!.Value));

        var (stranger, _) = await _factory.CreateApprovedUserAsync(_admin);
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.PostJsonAsync("/api/v1/backtests/from-strategy", new CreateStrategyBacktestRequest
        {
            PortfolioId = _portfolio.Id, Strategy = Math(_run), StartDate = start, EndDate = end,
        })).StatusCode);
    }

    [Fact]
    public async Task UnsavedOptimizations_StoreNothing_UntilSave_ThenWithTheirBacktests()
    {
        // D-80: Solve and Learn with draft: true hold the result in memory; no list shows it, no setting changes.
        var p = await CreatePortfolioAsync(_user, "Unsaved", "USD");
        var settingsBefore = p.Settings;
        var run = await (await _user.PostJsonAsync($"/api/v1/portfolios/{p.Id}/optimization-runs", new RunOptimizationRequest
        {
            Settings = p.Settings with { Objective = ObjectiveKind.MinimumVariance, MaxWeight = 0.25 }, PersistSettings = true, Draft = true,
        })).ReadAsync<OptimizationRunDto>();
        Assert.Equal(OptimizationRunStatus.Succeeded, run.Status);
        Assert.False(run.IsSaved);
        Assert.False((await (await _user.GetAsync($"/api/v1/optimization-runs/{run.Id}")).ReadAsync<OptimizationRunDto>()).IsSaved);
        Assert.Equal(0, (await (await _user.GetAsync($"/api/v1/portfolios/{p.Id}/optimization-runs")).ReadAsync<PagedResult<OptimizationRunSummaryDto>>()).TotalCount);
        Assert.Equal(settingsBefore.MaxWeight, (await (await _user.GetAsync($"/api/v1/portfolios/{p.Id}")).ReadAsync<PortfolioDto>()).Settings.MaxWeight);

        var created = await (await _user.PostJsonAsync("/api/v1/ml/experiments", new CreateMlExperimentRequest
        {
            Universe = [.. Universe], ModelFamily = ModelFamily.RidgeRegression, HistoryYears = 6, TopK = 4, MaxWeight = 0.3, PortfolioId = p.Id, Draft = true,
        })).ReadAsync<MlExperimentDto>();
        var experiment = await WaitAsync<MlExperimentDto>(_user, $"/api/v1/ml/experiments/{created.Summary.Id}", e => e.Summary.Status);
        Assert.True(experiment.Summary.Status == JobStatus.Succeeded, experiment.Summary.Error);
        Assert.False(experiment.Summary.IsSaved);
        Assert.NotNull(experiment.LatestPredictions);
        Assert.Equal(0, (await (await _user.GetAsync($"/api/v1/ml/experiments?portfolioId={p.Id}")).ReadAsync<PagedResult<MlExperimentSummaryDto>>()).TotalCount);
        // Unsaved: not in the Arena's list, and Trade cannot use it.
        var strategies = await (await _user.GetAsync($"/api/v1/portfolios/{p.Id}/strategies")).ReadAsync<List<PortfolioStrategyDto>>();
        Assert.Empty(strategies);
        // The Backtesting step of an unsaved result asks for them explicitly.
        var withUnsaved = await (await _user.GetAsync($"/api/v1/portfolios/{p.Id}/strategies?includeUnsaved=true")).ReadAsync<List<PortfolioStrategyDto>>();
        Assert.Equal([experiment.Summary.Id, run.Id], withUnsaved.Select(s => s.Id));
        Assert.Equal(HttpStatusCode.NotFound, (await _user.PostJsonAsync($"/api/v1/optimization-runs/{run.Id}/trade-proposals", new { })).StatusCode);

        // Backtests of unsaved optimizations are held with them.
        var end = DateOnly.FromDateTime(DateTime.UtcNow);
        var backtests = new List<BacktestDto>();
        foreach (var strategy in new[] { Math(run), Ml(experiment) })
        {
            var queued = await (await _user.PostJsonAsync("/api/v1/backtests/from-strategy", new CreateStrategyBacktestRequest
            {
                PortfolioId = p.Id, Strategy = strategy, StartDate = end.AddYears(-2), EndDate = end, TransactionCostBps = 10,
            })).ReadAsync<BacktestDto>();
            Assert.False(queued.IsSaved);
            var done = await WaitAsync<BacktestDto>(_user, $"/api/v1/backtests/{queued.Id}", b => b.Status);
            Assert.True(done.Status == JobStatus.Succeeded, done.Error);
            backtests.Add(done);
        }
        var listed = await (await _user.GetAsync($"/api/v1/backtests?portfolioId={p.Id}")).ReadAsync<PagedResult<BacktestSummaryDto>>();
        Assert.All(listed.Items, b => Assert.False(b.IsSaved));
        Assert.Equal(2, listed.TotalCount);

        // Another user can neither read nor save them.
        var (stranger, _) = await _factory.CreateApprovedUserAsync(_admin);
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.GetAsync($"/api/v1/optimization-runs/{run.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.GetAsync($"/api/v1/ml/experiments/{experiment.Summary.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.GetAsync($"/api/v1/backtests/{backtests[0].Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.PostJsonAsync($"/api/v1/portfolios/{p.Id}/optimization-runs/{run.Id}/save", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.PostJsonAsync($"/api/v1/ml/experiments/{experiment.Summary.Id}/save", new { })).StatusCode);

        // Save stores each with its backtest; the portfolio's defaults change only now, as chosen at Solve.
        var savedRun = await (await _user.PostJsonAsync($"/api/v1/portfolios/{p.Id}/optimization-runs/{run.Id}/save", new { })).ReadAsync<OptimizationRunDto>();
        Assert.True(savedRun.IsSaved);
        Assert.Equal(run.Allocation.Select(a => a.Weight), savedRun.Allocation.Select(a => a.Weight));
        Assert.Equal(0.25, (await (await _user.GetAsync($"/api/v1/portfolios/{p.Id}")).ReadAsync<PortfolioDto>()).Settings.MaxWeight);
        var savedMl = await (await _user.PostJsonAsync($"/api/v1/ml/experiments/{experiment.Summary.Id}/save", new { })).ReadAsync<MlExperimentDto>();
        Assert.True(savedMl.Summary.IsSaved);
        // The stored deployment model scores new data (its file was written on Save).
        Assert.Equal(HttpStatusCode.Created, (await _user.PostJsonAsync($"/api/v1/ml/experiments/{experiment.Summary.Id}/predictions", new { })).StatusCode);

        Assert.Equal(1, (await (await _user.GetAsync($"/api/v1/portfolios/{p.Id}/optimization-runs")).ReadAsync<PagedResult<OptimizationRunSummaryDto>>()).TotalCount);
        Assert.Equal(1, (await (await _user.GetAsync($"/api/v1/ml/experiments?portfolioId={p.Id}")).ReadAsync<PagedResult<MlExperimentSummaryDto>>()).TotalCount);
        var after = await (await _user.GetAsync($"/api/v1/backtests?portfolioId={p.Id}")).ReadAsync<PagedResult<BacktestSummaryDto>>();
        Assert.Equal(2, after.TotalCount);
        Assert.All(after.Items, b => Assert.True(b.IsSaved));
        Assert.Equal(2, (await (await _user.GetAsync($"/api/v1/portfolios/{p.Id}/strategies")).ReadAsync<List<PortfolioStrategyDto>>()).Count);
        // Saving again changes nothing.
        Assert.Equal(HttpStatusCode.OK, (await _user.PostJsonAsync($"/api/v1/portfolios/{p.Id}/optimization-runs/{run.Id}/save", new { })).StatusCode);
    }

    [Fact]
    public async Task SavedComparisons_AreImmutable_Private_AndSurviveSourceDeletion()
    {
        var other = await ExperimentAsync(_portfolio.Id, ModelFamily.RidgeRegression, 5);
        var c = await CompareAsync(Request(Math(_run), Ml(other)));

        var (stranger, _) = await _factory.CreateApprovedUserAsync(_admin);
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.GetAsync($"/api/v1/strategy-comparisons/{c.Summary.Id}")).StatusCode);

        // Deleting the source experiment keeps the saved comparison with its frozen configuration and results.
        Assert.Equal(HttpStatusCode.NoContent, (await _user.DeleteAsync($"/api/v1/ml/experiments/{other.Summary.Id}")).StatusCode);
        var after = await (await _user.GetAsync($"/api/v1/strategy-comparisons/{c.Summary.Id}")).ReadAsync<StrategyComparisonDto>();
        Assert.Null(after.Summary.MlExperimentId);
        Assert.Equal(c.Result!.Strategies.Select(s => s.Values[^1]), after.Result!.Strategies.Select(s => s.Values[^1]));
        Assert.Equal(c.Configuration.Strategies![1].MlHyperparameters, after.Configuration.Strategies![1].MlHyperparameters);

        var list = await (await _user.GetAsync($"/api/v1/strategy-comparisons?portfolioId={_portfolio.Id}")).ReadAsync<PagedResult<StrategyComparisonSummaryDto>>();
        Assert.Contains(list.Items, x => x.Id == c.Summary.Id);
    }
    [Fact]
    public async Task DeletingAPortfolio_RemovesAllItsOptimizationData_ButNoPrices()
    {
        var p = await CreatePortfolioAsync(_user, "Delete everything", "USD");
        var run = await RunAsync(p.Id, ObjectiveKind.MinimumVariance);
        var experiment = await ExperimentAsync(p.Id, ModelFamily.RidgeRegression, 6);
        var end = DateOnly.FromDateTime(DateTime.UtcNow);
        var backtest = await (await _user.PostJsonAsync("/api/v1/backtests/from-strategy", new CreateStrategyBacktestRequest
        {
            PortfolioId = p.Id, Strategy = Math(run), StartDate = end.AddYears(-2), EndDate = end, TransactionCostBps = 10,
        })).ReadAsync<BacktestDto>();
        await WaitAsync<BacktestDto>(_user, $"/api/v1/backtests/{backtest.Id}", b => b.Status);
        var comparison = await CompareAsync(new CreateStrategyComparisonRequest { PortfolioId = p.Id, StrategyA = Math(run), StrategyB = Ml(experiment) });
        var prices = (await (await _user.GetAsync("/api/v1/stocks/AAPL/prices")).ReadAsync<PagedResult<PriceBarDto>>()).TotalCount;

        Assert.Equal(HttpStatusCode.NoContent, (await _user.DeleteAsync($"/api/v1/portfolios/{p.Id}")).StatusCode);

        foreach (var url in new[]
                 {
                     $"/api/v1/portfolios/{p.Id}", $"/api/v1/optimization-runs/{run.Id}", $"/api/v1/ml/experiments/{experiment.Summary.Id}",
                     $"/api/v1/backtests/{backtest.Id}", $"/api/v1/strategy-comparisons/{comparison.Summary.Id}",
                 })
            Assert.True((await _user.GetAsync(url)).StatusCode == HttpStatusCode.NotFound, url);
        // Shared market data stays: the stock's stored price history is unchanged.
        Assert.Equal(prices, (await (await _user.GetAsync("/api/v1/stocks/AAPL/prices")).ReadAsync<PagedResult<PriceBarDto>>()).TotalCount);
        // The other portfolio's optimizations are untouched.
        Assert.Equal(HttpStatusCode.OK, (await _user.GetAsync($"/api/v1/ml/experiments/{_experiment.Summary.Id}")).StatusCode);
    }

    [Fact]
    public async Task Pilot_RunsAnMlOptimization_AndBacktestsIt_AsUnsavedDrafts()
    {
        // Matrix Pilot (AMIR-74) through the scripted test model: the same ML service as Learn, out-of-sample metrics with
        // baselines, a backtest of the draft – and nothing stored.
        var model = _factory.Services.GetRequiredService<MockChatModel>();
        model.Reset();
        model.IsAvailable = true;
        var p = await CreatePortfolioAsync(_admin, "Pilot ML", "USD");
        model.EnqueueToolCall("run_ml_optimization", new { portfolioId = p.Id, historyYears = 6, topK = 4, maxWeight = 0.3 });
        model.EnqueueText("Trained.");
        var c = await (await _admin.PostJsonAsync("/api/v1/pilot/conversations", new SendPilotMessageRequest { Text = "Learn patterns" }))
            .EnsureStatus(HttpStatusCode.Created).ReadAsync<PilotConversationDto>();
        var tool = c.Messages.Single(m => m.Role == "tool");
        Assert.False(tool.Failed, tool.Content);
        var ml = JsonDocument.Parse(tool.Content!).RootElement;
        Assert.Equal("Succeeded", ml.GetProperty("status").GetString());
        Assert.False(ml.GetProperty("saved").GetBoolean());
        Assert.Equal("out-of-sample test period, evaluated once", ml.GetProperty("test").GetProperty("basis").GetString());
        Assert.True(ml.GetProperty("test").GetProperty("baselines").GetArrayLength() > 0);
        Assert.InRange(ml.GetProperty("weights").GetArrayLength(), 1, 4);
        var id = ml.GetProperty("experimentId").GetGuid();
        Assert.Equal($"/portfolios/{p.Id}/ml-optimize/{id}", ml.GetProperty("openInApp").GetString());

        model.EnqueueToolCall("backtest_optimization", new { optimizationId = id, kind = "ml" });
        model.EnqueueText("Backtested.");
        var next = await (await _admin.PostJsonAsync($"/api/v1/pilot/conversations/{c.Id}/messages", new SendPilotMessageRequest { Text = "Backtest it" }))
            .ReadAsync<PilotConversationDto>();
        var bt = next.Messages.Last(m => m.Role == "tool");
        Assert.False(bt.Failed, bt.Content);
        var backtest = JsonDocument.Parse(bt.Content!).RootElement;
        Assert.Equal("Succeeded", backtest.GetProperty("status").GetString());
        Assert.False(backtest.GetProperty("saved").GetBoolean());

        Assert.Equal(0, (await (await _admin.GetAsync($"/api/v1/ml/experiments?portfolioId={p.Id}")).ReadAsync<PagedResult<MlExperimentSummaryDto>>()).TotalCount);
        model.Reset();
    }
}
