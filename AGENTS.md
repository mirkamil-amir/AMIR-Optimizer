# AGENTS.md – instructions for coding agents

Matrix (formerly MatrixView): an educational portfolio-research platform. Students browse stocks and index ETFs from thirty-six markets, optimize
portfolios (mean-variance), train ML ranking models, compare strategies fairly and paper-trade. .NET 10 API +
PostgreSQL + React/Vite. **No real orders, not investment advice, never claim profitability or real-time prices.**
Read this file before changing code; details are in `docs/` (linked below).

## Working rules

1. Inspect the repository and its working-tree status before modifying it; verify behaviour in code, not in older docs.
2. The development database holds the user's real data: never delete or rewrite it without a dry run, backup and audit.
3. Never claim a test, browser check, provider call or deployment that did not happen; report failures and skips as such.
4. Keep financial calculations pure and independently tested (`Optimization`, `MachineLearning`, static helpers in `Application`).
5. No look-ahead, leakage or in-sample numbers presented as performance; label in-sample vs out-of-sample.
6. Timestamps, currency, price kind and data quality are part of every price, chart and article shown; data-provider names are shown to administrators only (decision D-30), article publishers to everyone.
7. Respect data and news licensing: metadata + links + provider teasers only; images only when enabled.
8. Never expose credentials or personal data (logs, responses, commits, screenshots).
9. Enforce authorization on the server; frontend guards are cosmetic.
10. Update the docs that describe changed behaviour in the same change.
11. Run the relevant suites after every change (`/ship-change`).
12. Record unresolved risks and limitations honestly (docs/implementation-status.md, docs/limitations.md).

## Branches and pull requests

Branch `<type>/amir_<n>_<short_description>` in lowercase with underscores, never hyphens (e.g.
`fix/amir_2_universe_names`); pull-request title and commit subject `<type>(AMIR-<N>): <Description>` (e.g.
`fix(AMIR-2): Universe names beyond 200 stocks`). Types: feat, fix,
chore, docs, refactor, perf, test, ci. IDs start at AMIR-1 and count up, never reused (highest used in branches and
merge commits + 1). CI enforces it (`pr-title.yml` → `scripts/check-pr-name.sh`). Ask before every commit and push. Details: `.claude/skills/ship-change/SKILL.md` steps 13–14.

## Repository map

| Path | What | Entry points |
|---|---|---|
| `src/PortfolioOptimizer.Api` | controllers, auth policies, antiforgery, rate limits, commands | `Program.cs` (`migrate`, `purge-test-data`), `Controllers/*`, `Security/*` |
| `src/PortfolioOptimizer.Application` | use cases (owner-scoped), DTOs, validation | `Fx/` (FxService, FxTable, CurrencyConverter), `Portfolios/` (PortfolioService, PortfolioTransactionService, PortfolioValuationService), `MarketData/` (quotes, universes, discovery, `Markets.cs`, `PriceHistory.cs`), `Optimization/`, `Analytics/RealityCheckService.cs`, `Watchlists/`, `News/` (rules, service, `EventPriceComparison`), `MachineLearning/`, `Comparisons/`, `Pilot/` (Matrix Pilot chat: `PilotChatService`, `PilotToolbox`), `Dtos/` |
| `src/PortfolioOptimizer.Domain` | entities, rules | `MarketData.cs`, `Portfolio.cs`, `PortfolioTransactions.cs`, `Runs.cs`, `MachineLearning.cs`, `Watchlist.cs`, `News.cs`, `Users.cs` (roles, audit, `TestDataPolicy`) |
| `src/PortfolioOptimizer.Optimization` | pure math: QP solver, mean-variance, `PortfolioSimulator`, diversification diagnostics | `Portfolio/MeanVarianceOptimizer.cs`, `Portfolio/DiversificationMath.cs`, `Backtesting/*` |
| `src/PortfolioOptimizer.MachineLearning` | pure ML (no I/O, no optimizer use) | `Training/ExperimentEngine.cs`, `Features/FeatureCatalog.cs` |
| `src/PortfolioOptimizer.Infrastructure` | EF Core/Npgsql, Identity, providers, jobs, seeding | `Persistence/AppDbContext.cs`, `MarketData/*Provider.cs`, `News/NewsProviders.cs`, `Jobs/BackgroundJobWorker.cs`, `Persistence/UniverseSeeder.cs`, `Seed/universes/*.csv` |
| `frontend/portfolio-dashboard/src` | React app | `main.tsx` (routes), `pages/*`, `components/*`, `pages/portfolios.tsx` (overview), `pages/portfolio-workspace.tsx`, `lib/` (navigation (top bar + sidebar model), portfolio-context (URL-scoped portfolio), markets (venues, exchange cities, region frames), world-map (background map state), map-camera (framing + camera math), api, auth, selection, queries, types, interpretation, strategy-guide, glossary, quote-status, news) |
| `tests/*` | unit, ML, integration (real PostgreSQL) | `IntegrationTests/ApiFactory.cs` |
| `frontend/.../e2e` | Playwright | `admin.setup.ts` (environment guard), `journeys.spec.ts`, `research.spec.ts` (watchlist, news), `pilot.spec.ts` (Matrix Pilot chat panel, admin only), `multi-currency.spec.ts` (EUR portfolio with four markets), `navigation.spec.ts` (top bar, sidebar, admin area, viewports), `portfolios.spec.ts` (two portfolios, two users), `missing-data.spec.ts` (download dialog), `optimizations.spec.ts` (backtest window, comparison of two runs, portfolio tabs, Overview layout, world map) |
| `tools/` | `universe-builder` (constituent CSVs, curated index-ETF lists), `world-map` (country outlines of the background map), `PortfolioOptimizer.DataMigration` (SQLite import) | |
| `deploy/hetzner` | production overlay for one server (Caddy/HTTPS), setup, deploy, backup and restore scripts | `docs/hetzner.md` |
| `docs/quant`, `scripts/quant` | formula reference (every formula → code, tests, status), audit and risk register, maintenance tool | `formula-reference.md`, `maintain.py`, `manifest.json` |

## Run and test

Toolchain: `export PATH="$HOME/.dotnet:/opt/homebrew/opt/node@22/bin:$PATH" DOTNET_ROOT="$HOME/.dotnet"`.
Secrets live in `.env` (gitignored) – load with `set -a; . ./.env; set +a`; never print or commit them.

* Stack: `podman compose up --build -d` → web http://localhost:8081, API http://localhost:5080/swagger.
* Local: `podman compose up -d db`; API `dotnet run` in `src/PortfolioOptimizer.Api` with `ConnectionStrings__DefaultConnection` (owner role) → :5080; `npm run dev` in the frontend → :5173.
* Tests: `./scripts/test.sh` (unit + ML + integration), `npm test`, `npm run build`, `npm run lint`, `./scripts/e2e.sh` (disposable stack). Details: [docs/testing.md](docs/testing.md).
* CI (`.github/workflows/`): `ci.yml` runs all of the above plus a pending-migration check on every PR; `codeql.yml`,
  `container-images.yml` (GHCR on `v*` tags), `live-smoke.yml` (weekly, real providers), `pr-title.yml` (PR title and branch name); see
  [testing.md](docs/testing.md#continuous-integration).
* Migration: `ConnectionStrings__DefaultConnection=… dotnet ef migrations add <Name> -p src/PortfolioOptimizer.Infrastructure -s src/PortfolioOptimizer.Api -o Persistence/Migrations`, then `dotnet build`.
* Knowledge checks: `python3 scripts/quant/maintain.py validate|check-skills|review-changes|audit|test-quant|full-check`
  ([docs/quant/README.md](docs/quant/README.md)); CI runs them in `.github/workflows/quant-maintenance.yml`.

## Skills (`.claude/skills/<name>/SKILL.md`)

Load the skill of the subsystem before changing it: `quant-formulas` (metrics, conventions, verifying a formula),
`optimization-backtesting` (optimizer, solver, backtest simulator, comparisons, reality check), `market-data-fx`
(providers, normalization, FX conversion), `ml-pipeline` (ML code), `portfolio-accounting` (ledger, proposals, valuation,
recorded performance), `platform-architecture` (API, auth, persistence, jobs, frontend data flow), `maintain-knowledge`
(formula reference, skills, CI). Operational: `run-app`, `ship-change`, `ml-experiment`. A change to quantitative code
updates its entry in [docs/quant/formula-reference.md](docs/quant/formula-reference.md) in the same change.

## Business rules you must not break

* **Auth:** every endpoint requires an approved account unless explicitly anonymous; admin endpoints use the
  `Administrator` policy; status is checked per request. Unsafe methods need `X-XSRF-TOKEN`. Never rely on frontend
  guards for security.
* **Ownership:** `Portfolio`, `OptimizationRun`, `BacktestRun`, `MlExperiment`, `StrategyComparison`, `WatchlistEntry` are filtered by
  `OwnerId` in every query; another user's id → 404. Add a cross-user test for every new owned entity.
* **Optimizations of a portfolio:** "Math Optimization" = an `OptimizationRun`, "ML Optimization" = an
  `MlExperiment` with `PortfolioId`. Backtests of an optimization and comparisons resolve both through
  `PortfolioStrategyService` (owner + same portfolio, else 404) and freeze a `StrategySnapshotDto`. Never link an
  experiment to a portfolio by guessing; only the owner links it (same currency).
* **Temporary vs persisted:** the stock selection is browser memory only (`lib/selection.tsx`) – never persist it.
  Runs store their own inputs. Quotes/prices/catalogue are shared.
* **Portfolios (fundamental):** a user has many independent private portfolios – see [portfolios.md](docs/portfolios.md).
  Every portfolio-specific operation (reads, bookings, runs, proposals, reports, background work) resolves the portfolio
  through `PortfolioService.LoadAsync`/`EnsureExistsAsync` with the authenticated user's id; never accept a user id from the
  request; another user's id → 404. Keep five concepts apart: **holdings** (ledger), **temporary selection** (browser),
  **working universe** (`Settings.Universe`), **target allocation** (a run) and **transactions** (journal/executions).
  Optimization never executes trades or mutates holdings; only a confirmed proposal or a recorded transaction does.
  Bookings are atomic, idempotent, in time order and never edited – corrections are reversing entries. Archived portfolios
  are read-only; deleting (active or archived, after a confirmation) removes every record of the portfolio (runs, ML Optimizations, backtests, comparisons, research) but never shared prices. Never fabricate history: performance starts at the first booking, is
  rebuilt from ledger + stored prices, and deposits/withdrawals are flows, not returns. Frontend: portfolio pages live under
  `/portfolios/:id/…` (the URL decides the portfolio, `PortfolioScope`); never act on a remembered portfolio silently.
* **Prices:** never fabricate or zero-fill; label kind (Delayed quote / Last close), as-of time, retrieval time,
  cached/stale/SIMULATED. Never say "live". Store prices in ISO major units (`CurrencyUnits`). Never mix sources.
* **Counts:** instrument counts are split by type (stocks, ETFs, indexes) and tracked/not tracked, and a download
  job names its types – never one unexplained total (`lib/instrument-counts.ts`; `market-data-fx` skill).
* **Currencies:** every instrument keeps its trading currency (`Asset.Currency`, derived from the venue) and native prices;
  everything that combines instruments is computed in one base currency, converted ONLY through `FxService`
  (`rate = target units per one source unit`, dated rate of each price date, ≤ 4 days carry-forward, never 1.0 or today's
  rate for history; ECB reference rates, or daily Yahoo EUR/xxx closes for a currency the ECB does not publish – one source
  per currency, labelled, D-90). Missing rates → explicit error/exclusion/`null` totals, never a plausible number. Simulated prices use
  simulated rates. Trades in another currency are simulated exchanges recorded with rate/date/source; the portfolio
  currency is fixed; reporting currencies change nothing. Details: [currency.md](docs/currency.md).
* **Analyses:** one analysis currency (portfolio base currency) with converted series and benchmark; weights are checked
  by the independent `AllocationValidator` before a run is accepted; infeasible → explanation, never relaxed.
  Reality-check findings are labelled Fact/Estimate/Interpretation/Caution with documented thresholds and never
  tell users to buy or sell.
* **Analyst data (D-70):** third-party ratings, consensus and price targets are shown as published with the disclaimer
  that they are not a Matrix recommendation; never use them in an optimization, ML, a language model or a reality check.
* **Benchmarks (D-86):** a benchmark is an index or an ETF of the catalogue, never a single stock – checked on the server
  (`BenchmarkRule`) wherever one is chosen; the UI uses the one picker `components/benchmark-select.tsx` (from
  `GET /api/v1/benchmarks`). An ETF states what it tracks.
* **News:** never fabricate or rewrite articles; store metadata and the provider's short summary only; link an
  article to a stock only via the provider's own ticker tag; record fetch failures instead of substituting content;
  images only with `News:ShowImages`; relevance is rule-based and never a price prediction; event comparisons say
  they are not evidence of causation. The mock news provider is for tests/e2e only.
* **ML:** features ≤ t, labels t+1…t+h, chronological purged splits, training-only preprocessing, one test
  evaluation; ML must not use the mean-variance optimizer; new feature formulas → new `FeatureCatalog.Version`.
* **Education content:** explanations must match the code. Interpretations (`lib/interpretation.ts`) only state what
  the stored numbers support, labelled fact/estimate/interpretation/caution.
* **Test data:** tests never run against real databases. e2e only via `scripts/e2e.sh` (guard endpoint
  `/api/v1/system/test-environment`); test accounts use the `.test` domain.
* **Matrix Pilot (the only model use, D-88):** a chat copilot (`PilotChatService`, `PilotController`, header button
  "Pilot" → `components/pilot-panel.tsx`), administrators by default (`Policies.PilotUser` on the server; `Pilot__Access=ApprovedUsers` opens it to every approved
  user – the owner's decision, AMIR-77). One answer per user at a time, with Stop; daily limits (none for administrators,
  `Pilot__LimitAdministrators`); chats deleted after
  `Pilot__RetentionDays`. The model
  (`IChatModel`: `OpenAiChatModel`, `MockChatModel` = test script) works only through `PilotToolbox` tools that call the
  owner-scoped application services as the signed-in user – no tool takes a user id, figures come from the services,
  never from the model. Limits per message (6 model calls, 20 tool calls, 160 s); a failure is recorded by Matrix in its
  own words, never answered in the model's place; every step is stored (no hidden reasoning). Tools read, screen every
  stored data point, search the web for names, tickers and facts with their sources – never prices or figures (AMIR-79, D-89),
  run unsaved drafts (AMIR-74: Math and ML Optimizations, backtests, the best-portfolio search – D-80, nothing stored) or *prepare* an action (AMIR-76:
  save, create a portfolio, Arena comparison, trade proposal, execute simulated trades, download prices – new listings and new
  exchanges with their currency by administrators only, AMIR-79, AMIR-80) that runs only when the owner
  confirms it with their own request (`POST …/pilot/actions/{id}/confirm`, `PilotActionRunner`, once, owner-scoped) – the
  model has no tool for confirming and chat text never counts. News headlines and provider summaries may be read (owner). The old autonomous Pilot (D-60 … D-68) is
  gone. Keys stay server-side. Details: [matrix-pilot.md](docs/matrix-pilot.md), [threat-model.md](docs/threat-model.md).
* Money `decimal`, math `double`; errors via `ValidationException`/`NotFoundException`/`ConflictException`/`ForbiddenException`.

## How to …

* **Add a market or index:** add the venue to `Markets.Venues` (suffix, MIC, currency, time zone, Alpha Vantage
  suffix or null) and its session to `Markets.Session`, with `SymbolMapper` tests; mirror it in `frontend/…/lib/markets.ts`
  (exchange city for the background map); add a parser + sector mapping in
  `tools/universe-builder/build_universes.py`, run it, validate every symbol and its currency against the price provider
  (listings in another currency → `CURRENCY_OVERRIDES`), commit the CSV (re-imported automatically on start). Benchmarks:
  `UniverseSeeder.Benchmarks` + `Markets.IndexVenues`. A currency without an ECB rate uses Yahoo market closes (D-90). An
  administrator can also add an exchange at run time through Pilot's download card (`AddedMarketVenues`, no code change).
  An exchange without a constituent list yet goes into `Markets.ReadyVenues` (D-91), a second exchange of a country too.
  Docs: [market-data.md](docs/market-data.md).
* **Update constituents:** admin upload, `Universes__Directory`, or re-run the builder (see market-data.md).
* **Add a data provider:** implement `IMarketDataProvider` (incl. `Supports`, `QuoteBatchSize`, `RemainingDailyRequests`,
  batch quotes, currency normalization), register it in `Infrastructure/DependencyInjection.cs`, unit-test parsing
  from recorded responses, add an opt-in live smoke test.
* **Add a mathematical strategy:** see [quantitative-strategies.md](docs/quantitative-strategies.md#implemented-strategies)
  (optimizer + tests + label + guide entry + interpretation branch).
* **Add an ML model:** implement `IModelTrainer` in `MachineLearning/Models`, register it in `ModelRegistry`, add a
  default grid, determinism and artifact round-trip tests, a guide entry and `guideForModel` mapping.
* **Company descriptions:** only via `ICompanyProfileProvider` + `CompanyProfileService` (cached in `CompanyProfiles`);
  never generate or paraphrase descriptions, never search by name; the catalogue's article first, else the listing's own
  Yahoo Finance profile by ticker (D-71); keep source, licence and date.
* **Add a news provider:** implement `ICompanyNewsProvider` and/or `INewsFeedProvider` in `Infrastructure/News`
  (return provider tags as canonical symbols, skip incomplete items, throw `NewsProviderException` on bad responses),
  register it with `AddProviderClient`, unit-test parsing from synthetic payloads in the real response shape, and
  document terms/coverage in [financial-news.md](docs/financial-news.md).
* **Add a portfolio feature:** take the portfolio id from the route, load it owner-scoped, call `EnsureActive()` before
  changes, add a cross-user case to `MultiPortfolioTests` and a section/link inside the workspace (`/portfolios/:id/…`).
* **Add an endpoint:** controller → application service → DTO; mirror types in `lib/types.ts` and hooks in
  `lib/queries.ts`; integration test incl. authorization.

## Prohibited shortcuts

Hard-coding market data or prices; calling providers from the browser; exposing or logging API keys; disabling
authorization/antiforgery "for testing"; running e2e or seeding against a non-test database; deleting user data
without a dry run, backup and audit; presenting in-sample or training metrics as performance; bypassing provider bot
protection (Stooq); force-pushing, committing or pushing without being asked (ask before every commit and push –
approval is per change).

## Known pitfalls

* **Query shape (performance, see [performance.md](docs/performance.md)):** never filter or count catalogue rows with a
  per-row `HistoricalPrices.Any(...)` – PostgreSQL may scan the whole price table once per instrument (2.4 s on every page
  before 2026-10-19); use `PriceQueryService.AssetIdsWithPricesAsync`. Never query prices in a loop per asset; use the batched
  `PriceQueryService` methods, and `IApplicationDbContext.LatestPricesPerAsset` for "latest N per asset" (a LINQ
  group-then-take becomes a window over every price). Measure with `PERF_BENCH=1` (`PerformanceBenchmarkTests`, SQL count per
  request) before and after; `scripts/bench/api_bench.py` measures a running stack. No cache layer exists by design – fix
  the query first.

* Repo in iCloud-synced `~/Desktop`: `node_modules` is a symlink to `node_modules.nosync`; after `npm ci` restore it
  (docs/testing.md). Prefer `./node_modules/.bin/<tool>` over `npx`. Use `git grep` – `grep -r` over `bin/obj` can hang.
  iCloud can also leave byte-identical untracked copies ("PortfolioService 2.cs") after branch switches; they break the build
  with duplicate types (CS0101) – compare with the original (`cmp`) and move them out, never commit them.
* FX history arrives through `FxDownloader` (2-year chunks, background, contiguous per currency – D-35); never store FX rates
  that leave a hole, since coverage is judged by first/last date. ML panels use only the benchmark's stored span.
* A local API on :5080 blocks the container API; the Vite dev server proxies to whichever owns :5080.
* Sign-in is rate limited (10/min/IP; e2e stack raises it). Max 2 active ML experiments per user (409).
* Yahoo spark: ≤ 20 symbols; occasional HTTP 400 handled by retry/fallback. Alpha Vantage free: 25 requests/day.
* zsh does not word-split `$var` in scripts.
* The Podman VM clock can drift hours behind the host after sleep (`podman machine ssh date -u` vs `date -u`): timestamps,
  "stale" flags and date checks then disagree with the browser. Resync with `podman machine ssh sudo chronyc makestep` or restart the VM.
* Container commands default to Production: `purge-test-data` refuses there unless `--allow-production`.
* `docker-compose` (used by `podman compose`) hangs on `--build` when `~/.docker/config.json` has `"credsStore": "desktop"`
  and Docker Desktop is not running (the credential helper blocks). Run with `DOCKER_CONFIG=<dir with {"auths":{}}>`.
* Ignore-file patterns are matched case-insensitively on macOS: an unanchored `data/` once hid
  `MachineLearning/Data/*.cs` from version control. Anchor such patterns.

## Documentation

[README](README.md) · [architecture](docs/architecture.md) · [database](docs/database.md) ·
[market data](docs/market-data.md) · [quantitative strategies](docs/quantitative-strategies.md) ·
[machine learning](docs/machine-learning.md) · [security](docs/security.md) · [testing](docs/testing.md) ·
[deployment](docs/deployment.md) · [Hetzner server](docs/hetzner.md) · [implementation status](docs/implementation-status.md) ·
[threat model](docs/threat-model.md) ·
[portfolios](docs/portfolios.md) · [performance](docs/performance.md) · [decisions](docs/decisions.md) · [limitations](docs/limitations.md) · [watchlist](docs/watchlist.md) ·
[financial news](docs/financial-news.md) · [portfolio reality check](docs/portfolio-reality-check.md) ·
[formula reference](docs/quant/formula-reference.md) · [quant audit](docs/quant/audit-2026-10-28.md) · [subsystem inventory](docs/quant/subsystem-inventory.md) ·
[Matrix Pilot](docs/matrix-pilot.md) · [roadmap](docs/roadmap.md) · [launch readiness](docs/launch-readiness.md) · [currencies & FX](docs/currency.md) · [currency audit](docs/currency-audit.md)
