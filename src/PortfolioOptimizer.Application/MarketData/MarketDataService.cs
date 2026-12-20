using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using PortfolioOptimizer.Application.Abstractions;
using PortfolioOptimizer.Application.Common;
using PortfolioOptimizer.Application.Dtos;
using PortfolioOptimizer.Domain;

namespace PortfolioOptimizer.Application.MarketData;

public sealed class MarketDataService(
    IApplicationDbContext db,
    IMarketDataProviderRegistry providers,
    IBackgroundJobQueue queue,
    PriceQueryService prices,
    Fx.FxDownloader fxDownloader,
    ICurrentUser currentUser,
    IAuditLog audit,
    TimeProvider clock,
    ILogger<MarketDataService> logger)
{
    /// <summary>Maximum number of symbols a non-administrator may synchronize per request.</summary>
    public const int UserSyncSymbolLimit = 50;

    /// <summary>Days re-downloaded before the last stored date to pick up late corrections.</summary>
    private const int OverlapDays = 7;
    /// <summary>Relative change of the adjustment factor on an overlapping date that indicates a new split/dividend adjustment.</summary>
    public const decimal AdjustmentTolerance = 0.0005m;
    /// <summary>
    /// Download logs are kept this long (about 170k rows a month on the full catalogue, 2026-12-01); older ones are removed
    /// after each download job, except every instrument's latest attempt, which the data status page shows.
    /// </summary>
    public const int SyncLogRetentionDays = 30;

    /// <summary>
    /// Whether a re-downloaded bar shows a new dividend or split adjustment: its adjustment factor (adjusted close ÷ close)
    /// differs from the stored bar's by more than <see cref="AdjustmentTolerance"/>. Comparing adjusted closes directly also
    /// fired when only the price moved – a bar stored while the session was open and re-downloaded after the close –
    /// and re-downloaded the full history of 354 US and Toronto stocks in one job (2026-11-02).
    /// </summary>
    public static bool AdjustmentChanged(decimal oldClose, decimal? oldAdjusted, decimal newClose, decimal? newAdjusted)
    {
        if (oldAdjusted is not { } oldAdj || newAdjusted is not { } newAdj || oldClose <= 0 || newClose <= 0 || oldAdj <= 0) return false;
        return Math.Abs(newAdj / newClose / (oldAdj / oldClose) - 1) > AdjustmentTolerance;
    }

    // ------------------------------------------------------------------ assets

    public async Task<IReadOnlyList<AssetDto>> GetAssetsAsync(bool? enabled, CancellationToken ct)
    {
        var q = db.Assets.AsNoTracking();
        if (enabled is { } e) q = q.Where(a => a.IsEnabled == e);
        return (await q.OrderBy(a => a.Symbol).ToListAsync(ct)).Select(a => a.ToDto()).ToList();
    }

    public async Task<AssetDto> CreateAssetAsync(CreateAssetRequest request, CancellationToken ct)
    {
        var symbol = Asset.NormalizeSymbol(request.Symbol);
        if (await db.Assets.AnyAsync(a => a.Symbol == symbol, ct))
            throw new ConflictException($"Asset {symbol} already exists.");
        // The listing's venue determines its trading currency; a contradicting value is an error, not a guess.
        var venue = Markets.ForSymbol(symbol);
        var venueCurrency = venue.Currency;
        if (request.Currency is { } given && given != venueCurrency)
            throw new ValidationException("currency", $"{symbol} is listed on {Markets.ForSymbol(symbol).Exchange}, which trades in {venueCurrency}, not {given}.");
        // An index level "^…" has no venue suffix: its market must be known, otherwise its currency would be a guess.
        if (request.AssetType == AssetType.Index && symbol.StartsWith('^') && !Markets.IndexVenues.ContainsKey(symbol))
            throw new ValidationException("symbol", $"The market of index {symbol} is not known; add it to Markets.IndexVenues first.");
        // An ETF is a possible benchmark (D-86), so what it tracks must be stated.
        if (request.AssetType == AssetType.Etf && string.IsNullOrWhiteSpace(request.Tracks))
            throw new ValidationException("tracks", "State what the ETF tracks (e.g. NASDAQ-100).");
        var asset = new Asset
        {
            Symbol = symbol,
            Name = request.Name?.Trim(),
            Exchange = request.Exchange?.Trim(),
            // The market (filter, peer group of the labels) follows from the symbol like the currency.
            Country = venue.Country,
            Mic = venue.Mic,
            Currency = venueCurrency,
            AssetType = request.AssetType,
            Sector = request.Sector?.Trim(),
            Industry = request.AssetType != AssetType.Equity && !string.IsNullOrWhiteSpace(request.Tracks) ? BenchmarkRule.IndustryFor(request.Tracks, request.AssetType) : null,
            IsEnabled = true,
            CreatedAtUtc = clock.GetUtcNow().UtcDateTime,
        };
        db.Assets.Add(asset);
        await db.SaveChangesAsync(ct);
        await audit.RecordAsync(AuditActions.AssetCreated, "Asset", symbol, ct: ct);
        return asset.ToDto();
    }

    public async Task<AssetDto> UpdateAssetAsync(string symbol, UpdateAssetRequest request, CancellationToken ct)
    {
        var asset = await FindAssetAsync(symbol, ct);
        if (request.Name is not null) asset.Name = request.Name.Trim();
        if (request.Sector is not null) asset.Sector = request.Sector.Trim();
        if (request.IsEnabled is { } e) asset.IsEnabled = e;
        await db.SaveChangesAsync(ct);
        await audit.RecordAsync(AuditActions.AssetUpdated, "Asset", asset.Symbol,
            $"name={request.Name ?? "-"}, sector={request.Sector ?? "-"}, enabled={request.IsEnabled?.ToString() ?? "-"}", ct: ct);
        return asset.ToDto();
    }

    public async Task<PagedResult<PriceBarDto>> GetPricesAsync(string symbol, DateOnly? from, DateOnly? to, string? source, int page, int pageSize, CancellationToken ct)
    {
        if (page < 1) throw new ValidationException("page", "Page must be ≥ 1.");
        if (pageSize is < 1 or > 5000) throw new ValidationException("pageSize", "Page size must be between 1 and 5000.");
        var asset = await FindAssetAsync(symbol, ct);
        source ??= (await prices.SettingsAsync(ct)).ActiveProvider;
        var q = db.HistoricalPrices.AsNoTracking().Where(p => p.AssetId == asset.Id && p.Source == source);
        if (from is { } f) q = q.Where(p => p.Date >= f);
        if (to is { } t) q = q.Where(p => p.Date <= t);
        var total = await q.CountAsync(ct);
        var items = await q.OrderBy(p => p.Date).Skip((page - 1) * pageSize).Take(pageSize)
            .Select(p => new PriceBarDto(p.Date, p.Open, p.High, p.Low, p.Close, p.AdjustedClose, p.Volume, p.Source, p.IsSimulated, p.RetrievedAtUtc))
            .ToListAsync(ct);
        return new PagedResult<PriceBarDto>(items, page, pageSize, total);
    }

    // ------------------------------------------------------------------ sync jobs

    /// <summary>
    /// Queues a download. Approved users may refresh up to <see cref="UserSyncSymbolLimit"/> named catalogue symbols from the
    /// active provider; full-universe syncs, forced full refreshes and other providers are administrator operations.
    /// Seeding and the scheduler call this without a user.
    /// </summary>
    public async Task<SyncJobDto> EnqueueSyncAsync(SyncRequest request, CancellationToken ct)
    {
        if (currentUser.UserId is not null && !currentUser.IsAdministrator)
        {
            if (request.Symbols.Count == 0) throw new ForbiddenException("Only administrators can synchronize the whole universe; list the symbols to refresh.");
            if (request.Symbols.Count > UserSyncSymbolLimit) throw new ValidationException("symbols", $"At most {UserSyncSymbolLimit} symbols per request.");
            if (request.ForceFullRefresh || request.Provider is not null)
                throw new ForbiddenException("Forced full refreshes and provider selection are administrator operations.");
        }

        var settings = await prices.SettingsAsync(ct);
        var providerName = request.Provider ?? settings.ActiveProvider;
        var provider = providers.Get(providerName); // validates name/configuration
        var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        var start = request.StartDate ?? PriceHistory.DefaultDownloadStart(today);
        var end = request.EndDate ?? today;
        if (end < start) throw new ValidationException("endDate", "EndDate must not be before StartDate.");
        if (end > today) end = today;

        List<string> symbols;
        if (request.Symbols.Count == 0)
        {
            var types = request.AssetTypes;
            var candidates = await db.Assets.Where(a => types.Count == 0 || types.Contains(a.AssetType))
                .OrderBy(a => a.Symbol).Select(a => new { a.Id, a.Symbol, a.IsEnabled }).ToListAsync(ct);
            // Tracked instruments; with IncludeNotTracked also those without any stored price (never downloaded or a failed
            // first download) – not the ones an administrator switched off, whose prices are kept.
            var withPrices = request.IncludeNotTracked ? await prices.AssetIdsWithPricesAsync(provider.Descriptor.Name, ct) : [];
            symbols = candidates.Where(a => a.IsEnabled || (request.IncludeNotTracked && !withPrices.Contains(a.Id)))
                .Select(a => a.Symbol).ToList();
        }
        else
        {
            symbols = request.Symbols.Select(Asset.NormalizeSymbol).Distinct().ToList();
            var known = await db.Assets.Where(a => symbols.Contains(a.Symbol)).Select(a => a.Symbol).ToListAsync(ct);
            var unknown = symbols.Except(known).ToList();
            if (unknown.Count > 0)
                throw new ValidationException("symbols", $"Unknown asset(s): {string.Join(", ", unknown)}. Add them to the universe first.");
        }
        if (symbols.Count == 0)
            throw new ValidationException("symbols", request.AssetTypes.Count == 0 ? "No enabled assets to synchronize."
                : $"No tracked {string.Join(" or ", request.AssetTypes.Select(t => t == AssetType.Index ? "indexes" : t == AssetType.Etf ? "ETFs" : "stocks"))} to synchronize; download one first.");

        var job = new MarketDataSyncJob
        {
            Id = Guid.NewGuid(),
            Status = JobStatus.Queued,
            Source = provider.Descriptor.Name,
            Symbols = string.Join(',', symbols),
            StartDate = start,
            EndDate = end,
            ForceFullRefresh = request.ForceFullRefresh,
            RequestedAtUtc = clock.GetUtcNow().UtcDateTime,
            AssetsTotal = symbols.Count,
        };
        db.SyncJobs.Add(job);
        await db.SaveChangesAsync(ct);
        await queue.EnqueueAsync(new BackgroundJob(BackgroundJobKind.MarketDataSync, job.Id), ct);
        return job.ToDto();
    }

    /// <summary>
    /// Queues a download for those symbols that have fewer than <paramref name="minimumObservations"/> stored prices from
    /// the active source since <paramref name="from"/>. Returns the symbols that were queued; when there are any, the caller
    /// queues its analysis in <see cref="JobLane.Data"/> right after the download, so it finds the history in place (D-78).
    /// </summary>
    public async Task<IReadOnlyList<string>> EnsureHistoryAsync(IReadOnlyCollection<string> symbols, DateOnly from, int minimumObservations, CancellationToken ct)
    {
        var source = (await prices.SettingsAsync(ct)).ActiveProvider;
        var list = symbols.Select(Asset.NormalizeSymbol).Distinct().ToList();
        var counts = await db.HistoricalPrices.AsNoTracking()
            .Where(p => list.Contains(p.Asset!.Symbol) && p.Source == source && p.Date >= from)
            .GroupBy(p => p.Asset!.Symbol).Select(g => new { Symbol = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Symbol, x => x.Count, ct);
        var lacking = list.Where(s => counts.GetValueOrDefault(s) < minimumObservations).Take(UserSyncSymbolLimit).ToList();
        if (lacking.Count == 0) return [];
        await EnqueueSyncAsync(new SyncRequest { Symbols = lacking, StartDate = from }, ct);
        return lacking;
    }

    public async Task<SyncJobDto> GetJobAsync(Guid id, CancellationToken ct)
    {
        var job = await db.SyncJobs.AsNoTracking().Include(j => j.Logs).SingleOrDefaultAsync(j => j.Id == id, ct)
                  ?? throw new NotFoundException("Sync job", id);
        return job.ToDto();
    }

    /// <summary>Executes a queued sync job (called by the background worker).</summary>
    public async Task ExecuteSyncJobAsync(Guid jobId, CancellationToken ct)
    {
        var job = await db.SyncJobs.SingleOrDefaultAsync(j => j.Id == jobId, ct);
        if (job is null || job.Status is not JobStatus.Queued) return;

        job.Status = JobStatus.Running;
        job.StartedAtUtc = clock.GetUtcNow().UtcDateTime;
        await db.SaveChangesAsync(ct);

        IMarketDataProvider provider;
        try { provider = providers.Get(job.Source); }
        catch (Exception ex) when (ExceptionFilters.IsRecoverable(ex))
        {
            job.Status = JobStatus.Failed;
            job.Message = ex.Message;
            job.CompletedAtUtc = clock.GetUtcNow().UtcDateTime;
            await db.SaveChangesAsync(ct);
            return;
        }

        var symbols = job.Symbols.Split(',', StringSplitOptions.RemoveEmptyEntries);
        var plans = await PlanAsync(provider.Descriptor.Name, symbols, job.StartDate, job.EndDate, job.ForceFullRefresh, ct);

        // Downloads run ahead in parallel (the provider's client keeps its rate limit); the database work stays sequential
        // and in job order, so progress, logs and the DbContext behave as before. At most `window` downloads are buffered.
        var parallelism = Math.Max(1, provider.HistoryParallelism);
        var window = parallelism * 4;
        using var gate = new SemaphoreSlim(parallelism, parallelism);
        var fetches = new Task<Fetched>[plans.Count];
        for (var i = 0; i < Math.Min(window, plans.Count); i++) fetches[i] = FetchAsync(provider, plans[i], gate, ct);
        var quoted = new List<Asset>();
        for (var i = 0; i < plans.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var fetched = await fetches[i];
            if (i + window < plans.Count) fetches[i + window] = FetchAsync(provider, plans[i + window], gate, ct);
            var log = await ApplyAsync(provider, plans[i], fetched, ct);
            log.JobId = job.Id;
            db.SyncLogs.Add(log);
            if (log.Success) { job.AssetsCompleted++; quoted.Add(plans[i].Asset!); }
            else job.AssetsFailed++;
            await db.SaveChangesAsync(ct);
            // Stored prices are not needed again in this job: without releasing them every save would scan all of them
            // (measured: 0.14 s per stock at the start of a 100-stock job, 0.31 s at its end).
            foreach (var entry in db.ChangeTracker.Entries<HistoricalPrice>().ToList()) entry.State = EntityState.Detached;
        }

        // Latest quotes in batches (20 symbols per request with Yahoo) instead of one request per symbol. A missing quote
        // never fails the download: the stored daily history is complete without it.
        await UpdateQuotesAsync(provider, quoted, ct);

        job.Status = job.AssetsFailed == 0 ? JobStatus.Succeeded
            : job.AssetsCompleted == 0 ? JobStatus.Failed
            : JobStatus.PartiallySucceeded;
        job.Message = $"{job.AssetsCompleted} succeeded, {job.AssetsFailed} failed.";
        job.CompletedAtUtc = clock.GetUtcNow().UtcDateTime;
        await db.SaveChangesAsync(ct);
        logger.LogInformation("Market data sync {JobId} from {Source} finished: {Message}", job.Id, job.Source, job.Message);
        var pruned = await PruneSyncLogsAsync(ct);
        if (pruned > 0) logger.LogInformation("Removed {Count} download logs older than {Days} days.", pruned, SyncLogRetentionDays);
    }

    /// <summary>
    /// Removes download logs older than <see cref="SyncLogRetentionDays"/> unless a log is its instrument's latest for that
    /// source (index Source, AssetId, CompletedAtUtc). Jobs stay; an old job's detail then lists no per-instrument logs.
    /// </summary>
    public async Task<int> PruneSyncLogsAsync(CancellationToken ct)
    {
        var cutoff = clock.GetUtcNow().UtcDateTime.AddDays(-SyncLogRetentionDays);
        return await db.SyncLogs
            .Where(l => l.CompletedAtUtc < cutoff && db.SyncLogs.Any(n => n.Source == l.Source && n.AssetId == l.AssetId
                && (n.CompletedAtUtc > l.CompletedAtUtc || (n.CompletedAtUtc == l.CompletedAtUtc && n.Id > l.Id))))
            .ExecuteDeleteAsync(ct);
    }

    /// <summary>What to download for one symbol: its asset and the date ranges missing from the stored history.</summary>
    private sealed record SyncPlan(string Symbol, Asset? Asset, bool HadHistory, DateOnly? StoredFrom, DateOnly Start, DateOnly End, bool Force,
        IReadOnlyList<(DateOnly From, DateOnly To)> Ranges);

    /// <summary>Downloaded histories per range, or the provider error that stopped the download.</summary>
    private sealed record Fetched(IReadOnlyList<ProviderHistory> Histories, string? Error);

    /// <summary>Plans every symbol of a job with two queries (assets, stored date range per asset) instead of two per symbol.</summary>
    private async Task<List<SyncPlan>> PlanAsync(string source, IReadOnlyList<string> symbols, DateOnly start, DateOnly end, bool force,
        CancellationToken ct)
    {
        var assets = await db.Assets.Where(a => symbols.Contains(a.Symbol)).ToDictionaryAsync(a => a.Symbol, ct);
        var ids = assets.Values.Select(a => a.Id).ToList();
        var stored = await db.HistoricalPrices.AsNoTracking()
            .Where(p => ids.Contains(p.AssetId) && p.Source == source)
            .GroupBy(p => p.AssetId)
            .Select(g => new { AssetId = g.Key, Min = g.Min(p => p.Date), Max = g.Max(p => p.Date) })
            .ToDictionaryAsync(x => x.AssetId, ct);

        var plans = new List<SyncPlan>(symbols.Count);
        foreach (var symbol in symbols)
        {
            if (!assets.TryGetValue(symbol, out var asset))
            {
                plans.Add(new SyncPlan(symbol, null, false, null, start, end, force, []));
                continue;
            }
            var existing = stored.GetValueOrDefault(asset.Id);
            var ranges = new List<(DateOnly From, DateOnly To)>();
            if (force || existing is null) ranges.Add((start, end));
            else
            {
                if (start < existing.Min) ranges.Add((start, existing.Min.AddDays(-1)));
                var incrementalFrom = existing.Max.AddDays(-OverlapDays);
                if (incrementalFrom < end) ranges.Add((incrementalFrom < start ? start : incrementalFrom, end));
            }
            plans.Add(new SyncPlan(symbol, asset, existing is not null, existing?.Min, start, end, force, ranges));
        }
        return plans;
    }

    /// <summary>Downloads the planned ranges of one symbol (no database access – runs in parallel with other symbols).</summary>
    private async Task<Fetched> FetchAsync(IMarketDataProvider provider, SyncPlan plan, SemaphoreSlim gate, CancellationToken ct)
    {
        if (plan.Asset is null || plan.Ranges.Count == 0) return new Fetched([], null);
        await gate.WaitAsync(ct);
        try
        {
            var histories = new List<ProviderHistory>(plan.Ranges.Count);
            foreach (var (from, to) in plan.Ranges)
                histories.Add(await provider.GetHistoricalPricesAsync(plan.Symbol, from, to, ct));
            return new Fetched(histories, null);
        }
        catch (MarketDataProviderException ex)
        {
            logger.LogWarning(ex, "Provider error syncing {Symbol} from {Source}", plan.Symbol, provider.Descriptor.Name);
            return new Fetched([], ex.Message);
        }
        catch (HttpRequestException ex)
        {
            logger.LogWarning(ex, "Network error syncing {Symbol} from {Source}", plan.Symbol, provider.Descriptor.Name);
            return new Fetched([], $"Network error: {ex.Message}");
        }
        catch (TaskCanceledException ex) when (!ct.IsCancellationRequested)
        {
            return new Fetched([], $"Request timed out: {ex.Message}");
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>Stores what was downloaded for one symbol and returns its log (sequential: uses the DbContext).</summary>
    private async Task<DataSyncLog> ApplyAsync(IMarketDataProvider provider, SyncPlan plan, Fetched fetched, CancellationToken ct)
    {
        var source = provider.Descriptor.Name;
        var log = new DataSyncLog { Symbol = plan.Symbol, Source = source };
        if (plan.Asset is not { } asset)
        {
            log.Message = "Asset no longer exists.";
            log.CompletedAtUtc = clock.GetUtcNow().UtcDateTime;
            return log;
        }
        log.AssetId = asset.Id;
        if (fetched.Error is { } error)
        {
            log.Success = false;
            log.Message = error;
            log.CompletedAtUtc = clock.GetUtcNow().UtcDateTime;
            return log;
        }

        try
        {
            var messages = new List<string>();
            foreach (var history in fetched.Histories)
            {
                var upsert = await UpsertAsync(asset, provider, history, ct);
                Accumulate(log, history, upsert);
                messages.AddRange(history.Warnings);

                if (upsert.AdjustmentsChanged && !plan.Force && plan is { HadHistory: true, StoredFrom: { } storedFrom })
                {
                    // Back-adjusted series changed (new dividend or split): refresh the full stored history.
                    var fullFrom = storedFrom < plan.Start ? storedFrom : plan.Start;
                    // Routine, not a problem: kept as a short note (shown on demand), logged for operators.
                    messages.Add($"History refreshed from {fullFrom:yyyy-MM-dd} after a dividend or split adjustment.");
                    logger.LogInformation("{Symbol}: adjusted closes changed (dividend/split); full history re-downloaded from {From}", plan.Symbol, fullFrom);
                    var full = await provider.GetHistoricalPricesAsync(plan.Symbol, fullFrom, plan.End, ct);
                    Accumulate(log, full, await UpsertAsync(asset, provider, full, ct));
                    break;
                }
            }

            // A catalogue instrument whose prices were fetched on demand becomes tracked (kept fresh by scheduled refreshes).
            if (!asset.IsEnabled && log.RowsReceived > 0) asset.IsEnabled = true;
            log.Success = true;
            log.Message = plan.Ranges.Count == 0 ? "Already up to date." : string.Join(" ", messages.Distinct().Take(10));
        }
        catch (MarketDataProviderException ex)
        {
            logger.LogWarning(ex, "Provider error syncing {Symbol} from {Source}", plan.Symbol, source);
            log.Success = false;
            log.Message = ex.Message;
        }
        catch (HttpRequestException ex)
        {
            logger.LogWarning(ex, "Network error syncing {Symbol} from {Source}", plan.Symbol, source);
            log.Success = false;
            log.Message = $"Network error: {ex.Message}";
        }
        catch (TaskCanceledException ex) when (!ct.IsCancellationRequested)
        {
            log.Success = false;
            log.Message = $"Request timed out: {ex.Message}";
        }

        log.CompletedAtUtc = clock.GetUtcNow().UtcDateTime;
        return log;
    }

    /// <summary>Latest quotes of the synced assets in provider batches; failures are logged and otherwise ignored.</summary>
    private async Task UpdateQuotesAsync(IMarketDataProvider provider, IReadOnlyList<Asset> assets, CancellationToken ct)
    {
        var bySymbol = assets.Where(a => provider.Supports(a.Symbol)).GroupBy(a => a.Symbol).ToDictionary(g => g.Key, g => g.First());
        foreach (var batch in bySymbol.Keys.Chunk(Math.Max(1, provider.QuoteBatchSize)))
        {
            ct.ThrowIfCancellationRequested();
            IReadOnlyList<QuoteFetch> results;
            try { results = await provider.GetLatestQuotesAsync(batch, ct); }
            catch (Exception ex) when (ex is MarketDataProviderException or HttpRequestException || ex is TaskCanceledException && !ct.IsCancellationRequested)
            {
                logger.LogWarning(ex, "Quote batch after a sync failed ({Count} symbols)", batch.Length);
                continue;
            }
            foreach (var (asset, quote) in results.Where(r => bySymbol.ContainsKey(r.Symbol))
                         .SelectMany(r => r.Quote is { } q ? new[] { (bySymbol[r.Symbol], q) } : []))
                await UpsertQuoteAsync(asset, provider, quote, ct);
            await db.SaveChangesAsync(ct);
        }
    }

    private static void Accumulate(DataSyncLog log, ProviderHistory h, UpsertResult u)
    {
        log.RowsReceived += h.RawRowCount;
        log.RowsRejected += h.RejectedRows;
        log.DuplicatesSkipped += h.DuplicateRows;
        log.RowsInserted += u.Inserted;
        log.RowsUpdated += u.Updated;
    }

    private sealed record UpsertResult(int Inserted, int Updated, bool AdjustmentsChanged);

    private async Task<UpsertResult> UpsertAsync(Asset asset, IMarketDataProvider provider, ProviderHistory history, CancellationToken ct)
    {
        // An empty answer (e.g. a period before the first trading day) stores nothing and says nothing about the currency.
        if (history.Bars.Count == 0 && history.RawRowCount == 0) return new UpsertResult(0, 0, false);
        if (!string.Equals(history.Currency, asset.Currency, StringComparison.OrdinalIgnoreCase))
        {
            throw new MarketDataProviderException(provider.Descriptor.Name, asset.Symbol,
                $"Provider currency {history.Currency} differs from the listing currency {asset.Currency}; prices are not stored. Check the listing (exchange suffix) of this asset.");
        }

        if (asset.Name is null && history.CompanyName is not null) asset.Name = history.CompanyName;
        if (asset.Exchange is null && history.Exchange is not null) asset.Exchange = history.Exchange;

        if (history.Bars.Count == 0) return new UpsertResult(0, 0, false);
        var from = history.Bars[0].Date;
        var to = history.Bars[^1].Date;
        var source = provider.Descriptor.Name;
        var existing = await db.HistoricalPrices
            .Where(p => p.AssetId == asset.Id && p.Source == source && p.Date >= from && p.Date <= to)
            .ToDictionaryAsync(p => p.Date, ct);

        var now = clock.GetUtcNow().UtcDateTime;
        int inserted = 0, updated = 0;
        var adjustmentsChanged = false;
        foreach (var bar in history.Bars)
        {
            if (existing.TryGetValue(bar.Date, out var row))
            {
                if (AdjustmentChanged(row.Close, row.AdjustedClose, bar.Close, bar.AdjustedClose))
                    adjustmentsChanged = true;

                if (row.Close != bar.Close || row.AdjustedClose != bar.AdjustedClose || row.Volume != bar.Volume)
                {
                    row.Open = bar.Open; row.High = bar.High; row.Low = bar.Low;
                    row.Close = bar.Close; row.AdjustedClose = bar.AdjustedClose; row.Volume = bar.Volume;
                    row.RetrievedAtUtc = now;
                    updated++;
                }
                continue;
            }

            db.HistoricalPrices.Add(new HistoricalPrice
            {
                AssetId = asset.Id,
                Date = bar.Date,
                Open = bar.Open,
                High = bar.High,
                Low = bar.Low,
                Close = bar.Close,
                AdjustedClose = bar.AdjustedClose,
                Volume = bar.Volume,
                Source = source,
                IsSimulated = provider.Descriptor.IsSimulated,
                RetrievedAtUtc = now,
            });
            inserted++;
        }
        await db.SaveChangesAsync(ct);
        // Keep the stored coverage (counts, first/last date, retrieval) in step with this asset's prices.
        if (inserted + updated > 0) await db.RebuildPriceCoverageAsync([asset.Id], ct);
        return new UpsertResult(inserted, updated, adjustmentsChanged);
    }

    private async Task UpsertQuoteAsync(Asset asset, IMarketDataProvider provider, MarketQuote quote, CancellationToken ct)
    {
        if (quote.Price <= 0 || !string.Equals(quote.Currency, asset.Currency, StringComparison.OrdinalIgnoreCase)) return;
        var source = provider.Descriptor.Name;
        var row = await db.LatestQuotes.SingleOrDefaultAsync(q => q.AssetId == asset.Id && q.Source == source, ct);
        if (row is null)
        {
            row = new LatestQuote { AssetId = asset.Id, Source = source };
            db.LatestQuotes.Add(row);
        }
        row.Price = quote.Price;
        row.PreviousClose = quote.PreviousClose;
        row.Currency = quote.Currency;
        row.AsOfUtc = quote.AsOfUtc;
        row.RetrievedAtUtc = clock.GetUtcNow().UtcDateTime;
        row.IsSimulated = provider.Descriptor.IsSimulated;
        await db.SaveChangesAsync(ct);
    }

    // ------------------------------------------------------------------ status

    public async Task<MarketDataStatusDto> GetStatusAsync(CancellationToken ct)
    {
        var settings = await prices.SettingsAsync(ct);
        var source = settings.ActiveProvider;
        // The whole catalogue: tracked instruments and those nobody has downloaded yet (shown as "Missing", downloadable), so the
        // counts match the stock chooser.
        var assets = await db.Assets.AsNoTracking().OrderBy(a => a.Symbol).ToListAsync(ct);
        // Stored coverage (one row per asset, kept by every price upsert and rebuilt on start) instead of an aggregate over every
        // price: 1.3–4.9 s on 3–13.8M prices (2026-11-02; docs/performance.md #13).
        var stats = await db.PriceCoverage.AsNoTracking().Where(c => c.Source == source).ToDictionaryAsync(c => c.AssetId, ct);

        // The latest download attempt of every instrument (index Source, AssetId, CompletedAtUtc). Taking only the newest 500
        // log rows overall left most of ~1,900 tracked instruments without a result (the page showed "—").
        var lastLogs = await db.SyncLogs.AsNoTracking().Where(l => l.Source == source)
            .GroupBy(l => l.AssetId)
            .Select(g => g.OrderByDescending(l => l.CompletedAtUtc).ThenByDescending(l => l.Id).Select(l => new { l.AssetId, l.Message, l.Success }).First())
            .ToDictionaryAsync(l => l.AssetId, ct);
        var latest = await prices.GetLatestPricesAsync(assets.Select(a => a.Id).ToList(), source, settings.StalePriceDays, ct);
        var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);

        var coverage = assets.Select(a =>
        {
            stats.TryGetValue(a.Id, out var s);
            lastLogs.TryGetValue(a.Id, out var log);
            latest.TryGetValue(a.Id, out var lp);
            var freshness = Freshness(s?.LastDate, today, settings.StalePriceDays);
            return new AssetCoverageDto(a.Id, a.Symbol, a.Name, a.IsEnabled, source, providers.Providers.Any(p => p.Name == source && p.IsSimulated),
                s?.Observations ?? 0, s?.FirstDate, s?.LastDate, s is not null && s.AdjustedObservations == s.Observations, s?.LastRetrievedAtUtc, freshness,
                lp?.Price, lp?.AsOfUtc, log?.Message, log?.Success, a.Currency, a.AssetType);
        }).ToList();

        // Recent jobs without their per-instrument logs (a job of ~2,150 instruments has as many; ten of them made the status
        // ~21k log rows every 2 s while a job ran). Running jobs say which instruments are still waiting and which came last;
        // the full log of one job is GET /market-data/jobs/{id}.
        var recent = await db.SyncJobs.AsNoTracking().OrderByDescending(j => j.RequestedAtUtc).Take(10).ToListAsync(ct);
        var activeIds = recent.Where(j => j.Status is JobStatus.Queued or JobStatus.Running).Select(j => j.Id).ToList();
        var done = activeIds.Count == 0 ? [] : await db.SyncLogs.AsNoTracking().Where(l => l.JobId != null && activeIds.Contains(l.JobId.Value))
            .Select(l => new { l.JobId, l.Symbol, l.CompletedAtUtc }).ToListAsync(ct);
        var doneByJob = done.ToLookup(l => l.JobId);
        var jobs = recent.Select(j =>
        {
            if (!activeIds.Contains(j.Id)) return j.ToSummaryDto(null, null);
            var logged = doneByJob[j.Id].Select(l => l.Symbol).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var pending = j.Symbols.Split(',', StringSplitOptions.RemoveEmptyEntries).Where(s => !logged.Contains(s)).ToList();
            return j.ToSummaryDto(pending, doneByJob[j.Id].MaxBy(l => l.CompletedAtUtc)?.Symbol);
        }).ToList();
        var active = providers.Providers.FirstOrDefault(p => p.Name == source);

        // Exchange rates of the FX source that converts this price source (simulated prices use simulated rates).
        // Real prices: ECB reference rates and, for currencies the ECB does not publish, market closes (AMIR-80).
        var fxSource = active?.IsSimulated == true ? Fx.FxSources.Mock : Fx.FxSources.Ecb;
        string[] fxSources = active?.IsSimulated == true ? [fxSource] : [fxSource, Fx.FxSources.MarketCloses];
        var fxStats = await db.FxRates.AsNoTracking().Where(r => fxSources.Contains(r.Source))
            .GroupBy(r => new { r.Source, r.Currency })
            .Select(g => new { g.Key.Source, g.Key.Currency, Count = g.Count(), First = g.Min(r => r.Date), Last = g.Max(r => r.Date), Retrieved = g.Max(r => r.RetrievedAtUtc), Simulated = g.Any(r => r.IsSimulated) })
            .ToListAsync(ct);
        var lastRates = fxStats.Count == 0 ? [] : await db.FxRates.AsNoTracking()
            .Where(r => fxSources.Contains(r.Source) && fxStats.Select(s => s.Last).Contains(r.Date))
            .Select(r => new { r.Source, r.Currency, r.Date, r.UnitsPerEur }).ToListAsync(ct);
        var currencies = fxStats.Select(s => new FxCoverageDto(s.Currency, s.Source, s.Simulated, s.Count, s.First, s.Last,
                lastRates.First(r => r.Source == s.Source && r.Currency == s.Currency && r.Date == s.Last).UnitsPerEur, s.Retrieved,
                Freshness(s.Last, today, settings.StalePriceDays)))
            .OrderBy(c => c.Currency).ToList();

        return new MarketDataStatusDto(
            source,
            active?.IsSimulated ?? false,
            providers.Providers.Select(ToDto).ToList(),
            coverage,
            jobs,
            settings.StalePriceDays,
            clock.GetUtcNow().UtcDateTime,
            currencies,
            fxSources.Any(fxDownloader.IsRunning));
    }

    /// <summary>Fresh / stale / missing by the date of the last stored close (the one rule for status and summary).</summary>
    public static DataFreshness Freshness(DateOnly? lastClose, DateOnly today, int stalePriceDays) =>
        lastClose is not { } last ? DataFreshness.Missing
        : PriceQueryService.BusinessDaysBetween(last, today) > stalePriceDays ? DataFreshness.Stale
        : DataFreshness.Fresh;

    /// <summary>
    /// Compact status for the navigation shown on every page: one aggregate over the tracked instruments' prices instead of the
    /// full per-instrument status (coverage, sync logs, latest prices, jobs).
    /// </summary>
    public async Task<MarketDataSummaryDto> GetSummaryAsync(CancellationToken ct)
    {
        var settings = await prices.SettingsAsync(ct);
        var source = settings.ActiveProvider;
        var enabled = await db.Assets.AsNoTracking().Where(a => a.IsEnabled).Select(a => a.Id).ToListAsync(ct);
        // Index lookups only (every page polls the summary): the newest bar per instrument through (AssetId, Source, Date) and
        // the latest retrieval through (Source, RetrievedAtUtc). A GROUP BY over the prices read the whole table (2.4 s on 13.8M
        // prices, 2026-11-02; docs/performance.md).
        var lastDates = await db.LatestPricesPerAsset(enabled, source, 1, DateOnly.MinValue, DateOnly.MaxValue)
            .Select(p => new { p.AssetId, p.Date })
            .ToDictionaryAsync(x => x.AssetId, x => x.Date, ct);
        var lastRetrieved = await db.HistoricalPrices.AsNoTracking()
            .Where(p => p.Source == source && enabled.Contains(p.AssetId))
            .MaxAsync(p => (DateTime?)p.RetrievedAtUtc, ct);
        var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        var counts = enabled.Select(id => Freshness(lastDates.TryGetValue(id, out var last) ? last : null, today, settings.StalePriceDays))
            .GroupBy(f => f).ToDictionary(g => g.Key, g => g.Count());
        var running = await db.SyncJobs.AsNoTracking().AnyAsync(j => j.Status == JobStatus.Queued || j.Status == JobStatus.Running, ct);
        return new MarketDataSummaryDto(source, providers.Providers.FirstOrDefault(p => p.Name == source)?.IsSimulated ?? false,
            counts.GetValueOrDefault(DataFreshness.Fresh), counts.GetValueOrDefault(DataFreshness.Stale), counts.GetValueOrDefault(DataFreshness.Missing),
            lastRetrieved, running, settings.StalePriceDays, clock.GetUtcNow().UtcDateTime);
    }

    public static ProviderStatusDto ToDto(ProviderDescriptor p) =>
        new(p.Name, p.DisplayName, p.IsSimulated, p.RequiresApiKey, p.IsConfigured, p.ProvidesAdjustedClose, p.RateLimit, p.Terms);

    private async Task<Asset> FindAssetAsync(string symbol, CancellationToken ct)
    {
        var s = Asset.NormalizeSymbol(symbol);
        return await db.Assets.SingleOrDefaultAsync(a => a.Symbol == s, ct) ?? throw new NotFoundException("Asset", s);
    }
}
