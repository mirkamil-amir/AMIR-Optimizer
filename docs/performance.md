# Performance

Audit, fixes and measurements of 2026-10-18/19 (decision D-33). Every number below was measured; conditions and limits are
stated with each table. Re-run the measurements with the tools at the end.

## Summary

Every page waited **2.4 s** for the navigation's data-status box: `/market-data/status` (and `/markets`, `/sectors` on
Portfolio Creation) counted "instruments with stored prices" with a correlated `EXISTS` per instrument, which PostgreSQL
executed as a **full scan of the price table for each of 912 instruments** (769,101 buffer reads). The status was also
re-requested every 60 s by every open page and carried 83 KB of per-instrument detail the box did not use. The news page
made the first viewer after each 30-minute window wait for every due source in sequence (**10.1 s**). Price helpers ran one
query per stock (N+1).

Fixes: one set-based query for "has prices" (2.4 s → 11–25 ms), a compact `/market-data/summary` for the navigation,
stored-articles-first news with a coalescing background refresh (10.1 s → 0.2 s), batched price queries with an
index-friendly "latest N per asset" query. **No cache and no Redis were added**: the slow paths were query shapes and
blocking provider calls, and PostgreSQL already is the shared, durable store for prices and news.

## Bottleneck inventory

| # | Symptom | Evidence | Root cause | Fix | Status |
|---|---|---|---|---|---|
| 1 | Every page took 3–4 s to settle | browser: slowest request on all 11 pages was `/market-data/status` (2.5–3.3 s); API median 2,410 ms | `Assets WHERE IsEnabled OR EXISTS(prices of asset)`; `EXPLAIN`: seq scan of 55k prices × 912 loops. Fresh statistics did not change the plan (tested in a rolled-back transaction) – the planner expects an early match for `EXISTS` | `PriceQueryService.AssetIdsWithPricesAsync` (one grouped query, 8.8–13 ms) used by status, markets, sectors, the "with price history" filter and the admin overview | done, measured |
| 2 | Portfolio Creation waited 2.4 s twice | `/markets` 2,474 ms, `/sectors` 2,407 ms | same pattern (count per index member / per sector) | same | done, measured |
| 3 | 83 KB + 2.4 s per page per minute for a 4-line box | sidebar used the full status; `refetchInterval` 60 s (2 s during a sync) | wrong granularity | `GET /market-data/summary` (counts, latest retrieval, running sync; one aggregate) for the sidebar and the portfolio overview card; same polling policy | done, measured |
| 4 | First news view after each refresh window took ~10 s | measured 10,147 ms; fetch states showed 9 sources fetched sequentially inside the request | provider fetches in the request path | never-fetched sources still fetched in the request; due sources refreshed by `NewsRefreshWorker` (one run at a time, concurrent requests merged); `refreshing` flag + 3 s re-check in the UI; one query for all fetch states | done, measured |
| 5 | Many SQL commands per request | in-process benchmark: risk 45, holdings 30, reality check 30, optimization 26 | one query per stock in `GetSeriesAsync`, `GetDailyObservationsAsync`, `GetLatestPricesAsync`, `LastTwoClosesAsync` | batched queries; "latest N per asset" via `IApplicationDbContext.LatestPricesPerAsset` (LATERAL + index) | done, measured |
| 6 | First batching attempt made valuation 2–3× slower | stack benchmark: risk 33 → 89 ms, holdings 23 → 57 ms | EF translated "take N per group" into a window function over all prices of the source (25.8 ms vs 0.4 ms) | replaced by the LATERAL query in Infrastructure | fixed, re-measured |
| 7 | An optimization takes 0.6–1.5 s | timing inside `EvaluateAsync`: data + estimation + solve ≈ 20–40 ms; analytics (efficient frontier, 30 QP solves) ≈ 95 % | ADMM convergence per frontier point on real covariance matrices | parallel frontier tried and **reverted**: first call faster, median slower (643–658 ms sequential vs 777–812 ms parallel; MathNet already multi-threads) | open (see remaining work) |
| 9 | Price downloads took ~1.4 s per symbol (142 symbols: 3 min 21 s) | job timings; per-symbol gap 0.50 s fixed = request spacing; provider answers in ~0.2 s | the throttle paused *after* each answer with one request in flight, `appsettings.json` kept 500 ms, and each symbol made an extra quote request | start-spaced throttle (250 ms, ≤ 4 in flight), parallel download with sequential storage, quotes batched after the job; 100 symbols × 5 years: 62 s → 36 s → per-symbol gap 0.25 s (the provider limit) | done, measured |
| 10 | Optimizations of ~230 stocks took ~2 min and could time out (504 after 120 s); "maximum return solver did not converge" | API log 116–129 s; benchmark (230 assets, Debug): frontier 154 s, maximum Sharpe 5.4 s; max-return LP hit 100,000 ADMM iterations | the maximum-return LP was solved with ADMM (slow on LPs); 30 frontier points solved cold at 1e-9; convergence checked every iteration | max return solved exactly by the greedy rule (bounds + disjoint sector caps; ADMM only with turnover), frontier warm-started at 1e-7 and capped at 1,500 iterations, last point = the max-return portfolio, early polish every 50 iterations, checks every 5 iterations; frontier 154 s → 6.9 s, maximum Sharpe 5.4 s → 0.65 s (benchmark); a 230-stock run through the API 10–11 s | done, measured |
| 8 | Reality check | rate-limited endpoint (30/min/user): stack benchmark repetitions partly measured 429 responses | – | measured in-process instead | measured in-process only |
| 11 | Pages hung again once the price table grew (2026-11-02, 13.8M prices, 2,184 instruments) | API log: `/market-data/summary` 1.2–4.0 s (every page, every 60 s), `/market-data/status` 2.8–4.9 s, `/watchlist` 2.5–2.9 s, single stock pages 1–2.8 s; `EXPLAIN ANALYZE` on the development database: summary aggregate 2,360 ms, "has prices" `GROUP BY` 1,036 ms (181k buffers read, parallel seq scan of every price), single-stock queries 2–27 ms | the fixes of #1 and #3 were set-based but still read **every price**: their cost grew with the price table (fine at 55k prices, 1–2 s at 13.8M); while they ran, their parallel scans also delayed the cheap requests | "has prices" = the newest price per instrument through `LatestPricesPerAsset` (one backward index lookup per instrument; 46 ms, same 2,184 instruments); summary: newest bar per tracked instrument the same way + latest retrieval via the new index `(Source, RetrievedAtUtc)` (1 ms; 94 MB, built in 7.4 s – migration `PriceRetrievalIndex`). Measured as SQL on the development data (index tested in a rolled-back transaction); results compared with the old queries by `DataAccessEfficiencyTests` | done; deployed: `/market-data/summary` 30–70 ms in the API log |
| 12 | The stock list and watchlist still took ~2 s per page after #11, and again after every quote refresh (list → refresh → list again) | API log: `GET /stocks` 1.7–2.2 s for a page of 50; `EXPLAIN ANALYZE`: the last two bars per stock (`StockDiscoveryService.QuotesAsync`, join on per-stock last dates) became a hash join over a **seq scan of all 13.8M prices**, 2,979 ms; for one stock the same query uses the index (27 ms) | the planner switches to a full scan once a page holds many stocks | last two bars per stock through `LatestPricesPerAsset(…, 2, …)`, previous bar kept only within 20 days of the last as before: 3 ms for 50 stocks, 14 ms for 200 (SQL); `ListQuotes_MatchEachStocksOwnQuote` checks a batched page against each stock's own quote | done, measured as SQL |
| 13 | Atlas opened slowly and stayed sluggish during downloads | API log: `/market-data/status` 1.3–3.2 s on 3–5M prices (2.8–4.9 s on 13.8M), polled every 2 s while a job runs; the status carried the last 10 jobs **with every per-instrument log** (~2,150 each) and Atlas rendered all of them (hidden `<details>` still render) and searched `symbols × logs` (~4.6M comparisons per poll) | the per-instrument count/first/last/retrieval/adjusted aggregate read every price; job logs travelled with every status | stored `PriceCoverage` (one row per asset and source): rewritten for the asset after every price upsert (2 ms per asset), rebuilt for all assets on start (864 ms on 5.1M prices, so manual SQL, restores or imports never leave it stale); the status reads it. Status jobs without logs (`LogsIncluded` false) plus `PendingSymbols`/`LastSymbol` for running jobs; a job's log loads when it is opened (`GET /market-data/jobs/{id}`, paged `SearchableTable`). Tests: stored coverage equals the prices after downloads and after an outside delete + rebuild | done, measured as SQL |
| 14 | Every first visit downloaded the whole bundle uncompressed; every visit re-checked every file (2026-11-25, AMIR-43) | browser: `/stocks` 1,702 KB of scripts on the wire, Lens 1,123 KB; `curl`: no `Content-Encoding`, no `Cache-Control` on hashed `/assets/*` (ETag revalidation per file) | nginx served files as stored | `nginx.conf`: gzip for CSS/JS/JSON/SVG (level 5, ≥ 1 KB) – **not** for proxied API responses (`gzip_proxied` off: small, and user data next to request-controlled text is the BREACH pattern); `/assets/` `Cache-Control: public, max-age=31536000, immutable` and 404 for a missing file; the page `no-cache` (a deployment is picked up at once). `/stocks`: 1,702 → 293 KB on the wire on a first visit, 0 KB and no revalidation on a repeat visit; first contentful paint on a repeat visit 528 → 288 ms | done, measured |
| 15 | The Math Optimization page downloaded the full per-instrument status (1.18 MB) for one check, every 60 s and every 2 s during downloads (2026-11-25, AMIR-43) | browser: `/market-data/status` 1,181 KB, 335–1,279 ms; `optimize.tsx` used it only for "benchmark outside the universe has no prices" | the page reused Atlas's hook | `POST /stocks/history-coverage` for the benchmark alone (`observations = 0` ⇔ freshness Missing: no stored close of the active source). The page's API data 84 KB in total; the status is no longer requested there. A benchmark absent from the status list now gets the warning too (before: none, although it had no prices) | done, measured |
| 16 | The API accepted requests only after rebuilding the price coverage (2026-11-25, AMIR-43) | 4 restarts: 4.0–8.4 s to `/health/ready`, of which the rebuild 1.6–5.2 s (5.3M prices) | the safety-net rebuild ran in `InitializeAsync`, before `app.Run` | `PriceCoverageRebuildService` runs it once after the start; readers see the stored coverage until it commits (one transaction, never empty); full and per-asset rebuilds take `pg_advisory_xact_lock` so a download during the rebuild cannot collide with it (`FullAndPerAssetRebuilds_RunConcurrently_WithoutCollision_AndEndCorrect` fails without the lock). Ready in 2.1–2.2 s (warm; rebuild ≈ 1.5 s afterwards) | done, measured |
| 17 | Optimizations of ~230 stocks still took ~12 s (2026-11-25, AMIR-44) | stored runs: 14 stocks 2.2–8.1 s, 50 stocks 13.7 s, 228 stocks 11.8 s; profiling harness on the same 228-stock universe (real prices, Release): frontier 10,862 ms of 12,001 ms; temporary solver counters: early polish 209 attempts, **183 failed**, 5,642 ms (53 % of the frontier); 10,653 ADMM iterations ≈ 4.7 s; factorizations 0.26 s | every 50 iterations the early polish built and LU-solved the dense KKT system of the current active set and discarded it when it missed the strict tolerance – again and again for the same active set | the early polish is a function of the active set alone (residual arguments 0, deterministic KKT build, solve and check), so `AdmmQpSolver` remembers the sets that failed in a solve and does not try them again – identical results by construction: weights, statistics and all 27 frontier points bit-identical on the real universe, and on the seeded 120-stock universe of `LargeUniverseTests` (pinned to 1e-9, computed with the old and the new code: difference 0). Frontier 10,862 → 6,845 ms | done, measured |
| 18 | The covariance estimate took 0.84 s and allocated ~320 MB per run (2026-11-25, AMIR-44) | harness: estimate median 840 ms (228 stocks × 378 days); `LedoitWolf` built `x_k x_kᵀ − S` as two n × n matrices per day (2·t·n² doubles) | allocation per day | the same sum element by element over the symmetric matrix: 26 ms; weights within 5.6·10⁻¹⁷, statistics 3.3·10⁻¹⁶, frontier 2.7·10⁻¹⁵ of the previous code, same iteration count; `LargeUniverseTests.LedoitWolf_EqualsTheDirectDayByDaySum` checks it against the textbook form to 1e-12 | done, measured |
| 19 | Each ADMM iteration still cost ~0.35 ms on ~230 stocks (2026-11-25, AMIR-45) | micro-benchmark of one iteration (228 variables, 230 rows): dense `Aᵀ·v` 144 µs + `A·x` 134 µs of ~350 µs; the same products on a sparse copy 18 + 13 µs | the constraint matrix is stored dense although it is mostly bound rows with one entry each | `AdmmQpSolver` multiplies with a sparse (CSR) copy of A when at most a quarter of its entries are non-zero; the KKT factorization and the polish keep the dense matrix. Bit-identical results again (the sparse product adds the same non-zero terms in the same order): weights, statistics and all 27 frontier points of the real 228-stock universe, `LargeUniverseTests` pins unchanged. Real 228-stock universe: frontier 6,745 → 3,425 ms, maximum Sharpe 233 → 97 ms, run total 7.1 → 3.6 s (12.0 s before AMIR-44) | done, measured |
| 20 | The polish step still took 57 % of a frontier (2026-11-25, AMIR-46) | temporary solver counters, real 228-stock universe: frontier 3,371 ms, of which polish 1,938 ms (76 attempts, ~25 ms each, 50 failing with different active sets), checks 474 ms; 3 of 29 solves stop at the iteration cap | the polish LU-solved the KKT system of all 228 weights plus every active row (~460 × 460) although most weights are pinned to a bound | `SolveReduced` eliminates the weights pinned by active single-entry rows (x_j = b/c), solves the free weights and the other active rows (same regularization and refinement), and recovers each pinned row's multiplier from stationarity – the full system's solution, of the size of the free weights; the full system remains for a weight pinned twice or none free. Same acceptance checks. Real universe: frontier 3,425 → 1,558 ms, maximum Sharpe 97 → 50 ms, run total 3.6 → 1.7 s; weights within 5.9·10⁻¹⁷, frontier 2.7·10⁻¹⁵, same iterations and points; `LargeUniverseTests` pins hold; `OptimizerTests.QpSolver_PolishWithBoundsAndBudget_GivesTheClosedFormAndMultipliers` (closed form incl. multipliers), `QpSolver_VariablePinnedTwice_AndEveryVariablePinned_StillSolve` (fallbacks) | done, measured |
| 21 | AMIR-44…46 were checked on maximum Sharpe and the frontier only, and not yet in the running app (2026-11-30, AMIR-47) | **Deployed:** the development stack's images were built after the AMIR-46 merge (rebuild = full cache hit). The October 228-stock run repeated through the API (`POST …/optimization-runs`, same settings, deleted afterwards): 4.1 s end to end (stored duration 3.8 s; 11.8 s in October), Succeeded, independent validation passed, 27 holdings, 27 frontier points; the Solver page shows the run, allocation, currency exposure and frontier. **All objectives:** read-only export of the run's return matrix (228 × 378, USD), then 14 cases + frontier with the code before AMIR-44 and with `main` (Release) | – | Old vs new on the real universe: weights within 2.6·10⁻¹⁶ (turnover cases 5.4·10⁻¹³), same status, iteration counts, solver calls and frontier points, all valid. Time old → new: minimum variance 469 → 146 ms, maximum Sharpe 327 → 99 ms, target return 266–340 → 79–93 ms, σ ≤ 15 %/25 % 8.9/6.0 → 1.8/1.4 s, ≤ 15 holdings 5.8 → 1.1 s, ≤ 10 holdings (minimum variance, 144 solves) 41.8 → 6.1 s, sector caps 213–274 → 46–49 ms, turnover (minimum variance) 16.5 → 2.0 s, **turnover (maximum Sharpe) 1,050 → 50 s** (102,775 iterations – see remaining work), frontier 9.2 → 1.3 s. Seeded 120-stock universe: differences ≤ 1.2·10⁻¹⁵; `LargeUniverseTests.Universe120_EveryObjectiveAndConstraint_IsPinned_AndValid` pins 11 cases to the old code's results (1e-9) | done, measured |
| 22 | Maximum Sharpe under a 25 % turnover limit took 50 s on 228 stocks; target return 51 s, maximum Sharpe with sector caps failed (2026-11-30, AMIR-48) | solver wrapper logging every solve (real universe, Release): the maximum-return LP that only checks "some portfolio beats r_f" 93,730 iterations / 41.8 s, the Sharpe problem 9,045 / 6.0 s; **no turnover solve was ever polished** | (1) with turnover rows the maximum return is an ADMM LP instead of the greedy rule; (2) one t_i per asset: for the ~200 unheld assets left at zero, t_i ≥ ±w_i and w_i = 0 are three active rows for two variables – the polish's KKT system is degenerate, so ADMM had to reach 1e-9 by itself | (1) maximum Sharpe solves the Sharpe problem first when the greedy bound without turnover rows beats r_f; a solution with excess return > 1e-9 proves the check, otherwise the LP decides as before. (2) t_i only for held assets, unheld weights enter the turnover sum directly (|w − 0| = w; same feasible set). Real universe old → new: maximum Sharpe/turnover 25 % 47.8 → 0.5 s, 50 % 62.7 → 0.46 s, target return 40 % 51.0 → 0.23 s, minimum variance 10 %/25 % 2.4/2.0 → 0.11/0.16 s, maximum Sharpe with sector caps + turnover **SolverFailure (100,000 iterations) → Optimal 0.49 s**, frontier with turnover 84 → 2.8 s; every turnover solve polished. Weights within 1.1·10⁻⁷ of the old ones, which exceeded the limit by up to 1.5·10⁻⁷ (within the validator's 1e-6); the new ones meet it to 10⁻¹⁶ and have the lower variance/higher Sharpe where the old one was feasible. Tests: exact turnover in `LargeUniverseTests` (fails on the old code), `OptimizerTests.TurnoverLimit_WithHeldAndUnheldAssets_BindsExactly_AndBeatsABruteForceSearch`, `MaxSharpe_WhenOnlyTheTurnoverLimitKeepsEveryPortfolioBelowRiskFree_IsInfeasibleWithTheMaximumReturn`. (3) Holdings + turnover limits that cannot both hold (30 equal holdings, ≤ 15 holdings, turnover ≤ 25 %: selling 15 positions alone is 49.5 %) ran the heuristic into a subproblem ADMM could not certify infeasible within 100,000 iterations: "SolverFailure" after 204 s (31.6 s with (1)+(2)). A lower bound of the turnover (F-OPT-002, `TurnoverConflict`) is checked before every solve of the heuristic: infeasible with the minimum turnover named, 1 ms, no solve (`HoldingsAndTurnoverLimits_ThatCannotBothHold_AreInfeasibleAtOnce_WithTheMinimumTurnover`); the same bound names the case where the universe's stocks are a small part of the portfolio (Demo Portfolio: 17 % now, 99 % invested after – a turnover ≥ 41 %; `TurnoverLimit_BelowWhatInvestingTheRestRequires_IsInfeasibleAtOnce`). (4) Checked in the app (232 stocks incl. 4 held, turnover ≤ 60 %, not binding): the run succeeded but took 42 s with an **empty frontier** – the frontier's maximum-return LP hit 100,000 ADMM iterations (29 s in the harness). The greedy portfolio now answers the LP whenever it meets the turnover limit (then it is optimal, F-OPT-006): frontier 0 → 24 points, 29 → 3.8 s; `MaximumReturn_WithATurnoverLimit_IsTheGreedyPortfolio_WhenItMeetsTheLimit`. Tried and reverted: a curvature ε·t² on the turnover variables to get the non-binding solves polished – no effect (still 30 of 30 unpolished) | done, measured |

## Redis decision matrix

The application runs one API instance (compose); rate limits, news single-flight and the job queue are in-process by design, and PostgreSQL is the store of record for prices, quotes, news and runs.

| Candidate | Decision | Reason |
|---|---|---|
| Financial news responses | **Do not implement** | Feed queries are 5–8 ms (median); the 10 s was provider latency in the request path, fixed by background refresh. Articles already live in PostgreSQL with source, publication and fetch times; a second cache would duplicate them and add a staleness layer. |
| Quotes, price history, company profiles | **Do not implement** | Stored in PostgreSQL by the sync/quote jobs with source and retrieval time; reads are 3–25 ms. Provider quotas are protected by existing per-source cooldowns and the batch refresh cycle. |
| Market/sector/coverage counts | **Do not implement** | Were 2.4 s because of the query shape; now 11–25 ms. Caching would have hidden the defect. |
| Optimization / reality-check results | **Do not implement** | Saved runs are persisted (PostgreSQL); an identical recomputation needs the same settings, universe, data snapshot hash, currency and code version – rare in this workload, and a cache would add invalidation risk to financial results. |
| Matrix Pilot / ML | **Do not implement** | Cycles and experiments are durable rows; a pilot decision must never be served from a cache (one decision per period, fail closed); caching model output would need prompt/model/user-scoped keys for little gain. |
| Exchange rates (converter, conversions) | **Do not implement** (D-34) | The 6–72 s were ECB calls inside requests (per added currency, endless BGN refetch, weekend-start ranges); fixed by fetching the whole rate set per request, closure-tolerant coverage, single-flight and a 25 s bound. Rates are stored in `FxRates`; reads are 6–21 ms. A provider cache in Redis would sit in front of the same stored rows. |
| Rate limiting, job coordination | **Defer** | Only needed with several API instances; then move rate limits, the news single-flight and the job queue together. |
| Session state | **Do not implement** | Cookie authentication; data-protection keys are already persisted. |

Revisit when the deployment runs more than one API instance or when measurements show repeated identical expensive reads.

## Measurements

**Environment:** MacBook (8 cores, 8 GB RAM); Podman VM 4 CPUs, 8 GiB; containers from the `performance` branch; the
user's development database (1 user, 1 portfolio, 916 instruments, 44 tracked, 55,404 daily prices, Yahoo provider);
read-only GET requests after sign-in, waiting until the sign-in quote refresh had finished. Single machine, single user –
absolute numbers will differ elsewhere; the ratios of the fixed paths are large enough to be repeatable (seen on every one
of 21 calls per endpoint).

### API (stack, `scripts/bench/api_bench.py`, 1 first call + 20 repetitions)

| Endpoint | Median before | Median after | p95 before | p95 after |
|---|---:|---:|---:|---:|
| `/market-data/status` | 2,410.0 ms | 24.5 ms | 2,492.3 ms | 31.1 ms |
| `/markets` | 2,473.6 ms | 11.2 ms | 2,511.0 ms | 11.8 ms |
| `/sectors` | 2,406.5 ms | 11.0 ms | 2,462.6 ms | 12.6 ms |
| `/portfolios/{id}/holdings` | 23.1 ms | 19.1 ms | 29.0 ms | 21.5 ms |
| `/portfolios/{id}/risk` | 32.9 ms | 30.1 ms | 36.3 ms | 36.7 ms |
| `/portfolios/{id}/performance` | 13.5 ms | 12.0 ms | 14.5 ms | 14.5 ms |
| `/portfolios` (every page) | 12.6 ms | 11.5 ms | 14.0 ms | 13.1 ms |
| `/news` (sources not due) | 8.0 ms | 7.2 ms | 8.9 ms | 12.5 ms |
| other endpoints (stocks, history, fx, watchlist, settings, runs) | 2–26 ms | 3–26 ms | – | – |

Differences of a few milliseconds on the unchanged endpoints are run-to-run noise.

### News with due sources (stack, first request after the 30-minute window)

| | Before | After |
|---|---:|---:|
| First request | 10,147 ms | 195 ms (stored articles, `refreshing: true`) |
| Background refresh of 9 sources | in the request | 8.8 s, off the request; all succeeded |
| Following requests | 23–28 ms | 31–36 ms (during the refresh) |

### Pages (browser, full load until network idle, Playwright against the stack)

| Page | Load before | Load after | Requests before → after | Data before → after |
|---|---:|---:|---|---|
| `/` (My portfolios) | 3,140 ms | 703 ms | 7 → 7 | 97 → 17 KB |
| `/portfolios/{id}` | 3,254 ms | 1,038 ms | 9 → 9 | 105 → 25 KB |
| `/portfolios/{id}/optimize` | 3,163 ms | 1,060 ms | 9 → 10 | 308 → 316 KB |
| `/portfolios/{id}/holdings` | 3,074 ms | 990 ms | 7 → 7 | 93 → 13 KB |
| `/portfolios/{id}/performance` | 3,760 ms | 1,043 ms | 10 → 10 | 196 → 116 KB |
| `/news` | 3,339 ms | 628 ms | 4 → 4 | 107 → 26 KB |
| `/watchlist` | 3,539 ms | 630 ms | 4 → 4 | 92 → 11 KB |
| `/market-data` | 3,674 ms | 638 ms | 3 → 4 | 82 → 89 KB |
| `/stocks` (Portfolio Creation) | 4,058 ms | 702 ms | 10 → 9 | 152 → 48 KB |
| `/research` | 3,310 ms | 652 ms | 4 → 4 | 82 → 2 KB |
| `/settings` | 3,094 ms | 610 ms | 3 → 3 | 82 → 1 KB |

One visit per page (cold SPA start each); "load" includes Playwright's 500 ms network-idle wait, so ~0.5 s is the floor.
No page made duplicate identical requests before or after (TanStack Query already deduplicates). Optimize and Market data
make one extra small request (the sidebar summary next to the full status they need).

### Database work and SQL commands (in-process, `PERF_BENCH=1`, disposable PostgreSQL, mock data, 15 repetitions)

| Request | SQL commands before → after | Median before → after |
|---|---|---|
| optimization run (POST, 10 stocks; 10 reps) | 26 → 17 | 858 → 736 ms (noisy, CPU-bound, see #7) |
| `/risk` | 45 → 24 | 26.5 → 15.1 ms |
| `/holdings` | 30 → 16 | 12.8 → 8.1 ms |
| `/optimization-runs/{id}/reality-check` | 30 → 12 | 52.6 → 32.4 ms |
| `/portfolios` (2 portfolios) | 20 → 13 | 8.9 → 6.1 ms |
| `/portfolios/overview` | 23 → 16 | 9.8 → 7.4 ms |
| `/market-data/status` | 19 → 10 | 12.6 → 10.0 ms |

`EXPLAIN (ANALYZE, BUFFERS)` on the development database: instruments-with-prices 2,394.8 ms / 769,101 buffer hits as
`EXISTS` per instrument vs 13.2 ms / 876 buffer hits as one grouped query; latest close per asset 25.8 ms (window
function) vs 0.4 ms (LATERAL with index).

**Not measured:** container CPU and memory before the change (only an after snapshot exists: API 220 MB, DB 134 MB);
production-like concurrency; external provider request counts (unchanged by design – fetch windows and quote cooldowns
were not modified; the news change does not add fetches, it moves them out of the request).

### Quick wins (AMIR-49, 2026-12-01)

In-process (`PERF_BENCH=1`, same conditions as above, 2 portfolios):

| Request | SQL commands | Median |
|---|---|---|
| `/portfolios` | 13 → 10 | 8.5 → 7.1 ms |
| `/portfolios/overview` | 17 → 11 | 15.7 → 7.7 ms |
| `/holdings` | 17 → 16 | 21.9 → 10.2 ms (noisy) |
| `/risk` | 25 → 23 | 20.7 → 19.2 ms |

* **Portfolio list and overview:** `PortfolioValuationService.ValueManyAsync` loads assets, latest prices and one FX table
  for all portfolios together. Before, each portfolio cost its own round of queries, so the count grew with the number of
  portfolios; now it does not. Results equal valuing each portfolio alone (`MultiPortfolioTests.BatchedValuation_…`). If
  the combined table cannot be built (a currency without rates), each portfolio falls back to its own table and message.
* **Settings row:** read once per scope instead of 2–6 times per request.
* **`SyncLogs`:** logs older than 30 days are removed after each download job, except every instrument's latest attempt,
  which the status page shows. Dry run on the development database: 54,348 of 217,723 rows, 61 ms.
* **Company figures:** the daily refresh asks only for valuation figures (1 request), and statements are fetched weekly
  (`FundamentalsService.StatementsTtl`, 3 more requests). For ~2,200 companies that is about 3,100 instead of 8,900 Yahoo
  requests a day (computed from the request counts, not measured against the provider). An empty valuation answer
  triggers a full fetch before a listing is marked "not found".

### Optimization wait (AMIR-50, 2026-12-01)

Every optimization now logs its phases (`PhaseTimer`: "Optimization run … (228 stocks) phases: setup, prices, returns,
estimate, holdings, solve, benchmark, frontier, analytics, json, store, response"). Benchmark: `PERF_BENCH=1 dotnet test
tests/PortfolioOptimizer.IntegrationTests -c Release --filter LargeOptimizationBenchmarkTests` (228 simulated USD stocks,
maximum Sharpe, 2 years, 27 frontier points, in-process, Release, 4 runs).

* **Where the time goes** (warm run, ms): frontier 900, solve 80, prices 90, returns 45, estimate 45, store 75 (1.15 MB
  analytics), JSON and response 10–20, the rest under 10. Outside the solver and frontier: about 0.4 s.
* **The first run after a start was twice as slow** (2.6 s vs 1.3–1.4 s; frontier 1,757 vs 900 ms): tiered compilation runs
  methods with loops unoptimized first. Optimizations are rare, so many runs in the app are likely such first runs (not
  counted). With
  `TieredCompilationQuickJitForLoops=false` (API project) the first run takes 1.7 s; later runs unchanged (1.24–1.34 s).
  Tiering off entirely gave the same (1.68 s) but affects every method. Start-up time of a test host: 8–9 s either way.
* **On the development stack** (the October run's settings: 407 stocks, 228 usable, 25 currencies, maximum Sharpe, 3 years;
  `PersistSettings=false`, each run deleted afterwards, API restarted before the cold run): cold 4,167 → **3,793 ms**, warm
  2,480 → 2,584 ms (noise). Phases after the change, cold / warm: prices 1,119 / 647, returns 267 / 239, frontier 1,659 /
  1,468, store 184 / 59, solve 118 / 46, the rest under 100 ms each. The JIT setting helps far less here than in-process
  (−9 % instead of −35 %) because real data cost more elsewhere:
  * **prices**: the query itself takes 62 ms warm for 304,582 rows (read-only `EXPLAIN ANALYZE`; 310 ms with reads from
    disk). The rest is loading the rows and converting them from 25 currencies, spread over all of them. In-process with
    4 currencies: load 82–132 ms and conversion 27–58 ms for 115,140 points. No single step to remove; not changed.
  * **frontier**: 1.5 s on real data vs 0.9 s on simulated data – solver work (#7, AMIR-52).

### The rest of the list (AMIR-52, 2026-12-01)

Every remaining item was measured; the numbers are with each item below. Changed: the frontier solves its points in 4
parallel chains (#7) and the volatility limit's bisection starts each solve from the previous one (#5). Everything else
was measured and left as it is, with the reason.

* **Found:** `FundamentalFacts` grew from 727 to 919 MB without new figures (all 3.33M rows date from the 2026-11-25
  fetch; 123 new since). Every refresh confirms each unchanged row by updating its `RetrievedAtUtc`: 5.96M row updates
  since then, only 184k in place (HOT), 551k dead rows. Nothing reads the per-row time (the stock list and the
  accounting card use `FundamentalsFetchStates`). Fixed in AMIR-53 (owner's decision, see the next section).
* `scripts/bench/api_bench.py`: `/market-data/status` is only the admin Market Data page (the navigation uses
  `/market-data/summary`); its label said "every page".

### Company figures as changes only (AMIR-53, 2026-12-01)

On the development database `FundamentalFacts` held 3.33M rows in 919 MB (727 MB a week earlier) with 551k dead tuples:
every refresh rewrote `RetrievedAtUtc` on every returned row (5.96M updates, of which 184k HOT), a value nothing in the
app reads. Now an unchanged figure is not written at all, a period the source stops returning is marked once
(`MissingSinceUtc`), and an identical weekly statements answer is skipped by its fingerprint without reading the stored
rows. The integration test `UnchangedRefresh_WritesNoFigureRow_AndTheFetchStateCarriesTheConfirmation` checks every
row's `xmin` before and after three unchanged refreshes. Expected writes per company and day: the new valuation dates
(a few rows) instead of ~1,500 updates. The dead space does not shrink by itself (autovacuum only makes it reusable); a
one-time `VACUUM FULL "FundamentalFacts"` on the development database (2026-12-01, owner's yes, after a backup) took it
from 919 MB to 635 MB with all 3,332,042 rows kept.

## Remaining work (prioritized)

Open after AMIR-43…48 (2026-11-30). Each item says what is known and what was **not yet checked**; measure before fixing.
Done since 2026-11-25: all objectives before/after on real data and deploy + verify AMIR-44…46 (#21, AMIR-47); turnover
limits (#22, AMIR-48).

**Next (correctness and the biggest unknowns)**

1. **Done (AMIR-51):** the turnover pre-check also covers per-stock bounds and sector caps – the exact smallest
   Σ|w − w0| over budget, bounds and caps (F-OPT-002). A sector over its cap or a stock above the maximum weight that the
   limit cannot absorb is infeasible at once, without a solve (before: decided by the solver). Not measured on
   a large universe. Not covered: a volatility limit or target return together with a turnover limit (not linear in
   the turnover; still decided by the solver).
2. **Done (AMIR-50), see "Optimization wait" above:** cold runs 4.2 → 3.8 s on the development stack. What is left is
   mostly the frontier (#7) and loading/converting ~300k prices (no single slow step).
3. **Measured (AMIR-52):** 500 simulated stocks through the API 6.3–7.1 s (frontier 3.8–4.1 s, maximum Sharpe 1.5 s),
   5.1 MB response, process working set 250–510 MB – within limits, no change.
4. **Dropped frontier points** – 3 of 30 points are left out because their solve stops at the 1,500-iteration cap
   (`FrontierSettings`, `if (!sol.IsOptimal) continue` in `EfficientFrontier`). Raising the cap for those points or
   keeping the unpolished point changes what users see. **Decided (AMIR-51): unchanged** – a point whose solve does not
   converge is left out. With a turnover limit an unpolished point
   can also exceed the limit slightly (frontier points are display-only and not validated): up to 3.5·10⁻⁴ on the real
   universe after AMIR-48 (1.5·10⁻⁴ on most points before), all polished points exact. With a turnover limit that does
   not bind (4 held stocks, 60 %), no solve of the run is polished (cause not found; an ε·t² curvature did not help)
   and 6 of 30 frontier points hit the cap; the run's own solve converges to 1e-9 and passes validation. These excesses
   stay (AMIR-51): frontier points are drawn, never traded, and dropping them could leave a turnover frontier nearly empty.
5. **Other constraint paths with many solves** – σ ≤ 15 % (32 solves, 1.8 s; with turnover 6.0 s on the seeded
   120-stock universe) and ≤ 10 holdings with minimum variance (144 solves, 6.1 s) on the real universe (#21, #22):
   **σ limit done (AMIR-52):** the bisection solves start from the previous one – 230 stocks 3.1–3.5 → 0.8–1.0 s (23,150 →
   3,385 iterations, same 31 solves and result). **Open:** warm starts for the holdings heuristic (they would have to go
   through every objective).

**Calculations not profiled yet**

6. **Measured (AMIR-52), no change:** stored durations – ML Optimizations 0.1–25 s (27), comparisons median 0.0 s, at
   most 3.7 s (16), Matrix Pilot cycles median 25 s, at most 340 s (20; mostly the model's answers); reality check 21–23 ms
   on the stack. All but the reality check run in the background.
7. Remaining solver cost: per iteration the dense residual product P·x (~96 µs per check) and the two triangular solves
   (~60 µs); a 228-stock run ≈ 1.7 s in the harness (frontier 1.6 s). Numerical guard: `LargeUniverseTests` (pinned to
   1e-9); timing: `PERF_BENCH=1 dotnet test tests/PortfolioOptimizer.UnitTests --filter Benchmark_Universe230`. **Frontier
   done (AMIR-52):** interior points in 4 parallel chains (a fixed number, so results never depend on the cores; 1, 2, 4,
   8 chains at 500 stocks: 5.2, 4.2, 3.8, 4.5 s) – 230 stocks 1.1–1.2 → 0.85 s, same 29 points (pinned frontier unchanged
   to 1e-9). **Open:** the per-iteration cost itself.

**Database and data**

8. **Measured (AMIR-52), not changed:** 512 MB instead of 128 MB `shared_buffers` (2.0 GB database, hit ratio 96.3 %):
   sum of 23 endpoint medians 600 → 571 ms, within noise – the VM's page cache (7 GB free) already holds the database.
9. **Done (AMIR-49):** company figures – statements weekly, valuation daily (one request instead of four per listing). The rows
   are no longer rewritten (AMIR-53); the one-time `VACUUM FULL` was run on 2026-12-01 (919 → 635 MB).
10. **Done for `SyncLogs` (AMIR-49):** 30-day retention. Other append-only tables not reviewed.
11. **Done (AMIR-49):** the portfolio list and overview value all portfolios in one batch.
12. Queries that still read every price: the universe import (`UniverseService`, only when a constituents file changed)
    and the coverage rebuild after the start (#13/#16, ~1.5–6 s, in the background since AMIR-43). Never add a query whose
    cost grows with the number of stored prices to a request every page makes. **Accepted (AMIR-52):** both run in the
    background, rarely.

**Frontend**

13. **Measured (AMIR-52)** (Playwright, stack, 1440 × 900): long tasks (> 50 ms) – Solver page with the 228-stock run one of
    106–237 ms, comparison 106–200 ms, overview ≤ 88 ms, stock list scrolling none. Not changed (single tasks).
14. **Measured (AMIR-52):** 50 in-app navigations over 10 pages – JS heap after GC 9 → 17 MB after the first round (caches),
    then +0.5 MB per round (17 → 19 MB). No leak found.
15. **Measured (AMIR-52):** chunks are already split (`charts` 443 KB, world-map geometry 274 KB, main 374 KB); all 19 npm
    dependencies are imported. NuGet packages not audited.

**Memory, startup, footprint**

16. **Measured (AMIR-52):** 318 MB 15 minutes after a start and a 228-stock optimization; Server GC with dynamic heap
    sizing (.NET 9+). No leak signal; not changed.
17. **Measured (AMIR-52):** API restart to `/health/ready` 2.1–2.7 s (8.4 s before AMIR-43).
18. **Measured (AMIR-52):** 12 old worktrees of merged branches 2.9 GB (all clean), Podman images 7.2 GB of which 6.9 GB
    unused, VM disk file 22 GB, `node_modules` 420 MB. **Done (2026-12-01, owner's yes):** the 12 worktrees and 63 untagged
    image layers removed (images 7.2 → 3.1 GB), `fstrim` – Mac free space 13 → 26 GB. Branch switches in the iCloud folder
    can leave byte-identical "… 2.cs" copies that break the build; check `git status` for them (AMIR-54).

**Low value / later**

19. **Done (AMIR-49):** the settings row is read once per scope (`PriceQueryService.SettingsAsync`).
20. Multi-instance deployment: distributed rate limits, news single-flight and job queue (then Redis becomes reasonable).
    **Not planned (AMIR-52):** one instance by design.

## How to measure

* Running stack: `BENCH_EMAIL=… BENCH_PASSWORD=… python3 scripts/bench/api_bench.py --base http://localhost:8081 --runs 20
  --out result.json` (read-only; `--only <name>` for one endpoint; mind the 30/min limit on expensive endpoints).
* SQL commands and latency per request: `PERF_BENCH=1 [PERF_BENCH_OUT=file.json] [PERF_BENCH_SQL=<name prefix>] dotnet test
  tests/PortfolioOptimizer.IntegrationTests --filter FullyQualifiedName~PerformanceBenchmarkTests` (prints grouped SQL with
  `PERF_BENCH_SQL`).
* Query plans: `EXPLAIN (ANALYZE, BUFFERS)` as the owner role; never change data while measuring the development database.
