# Portfolios: several independent portfolios per user

Every signed-in user owns any number of **independent, private portfolios**. Each has its own cash, holdings, transaction
ledger, optimization runs, proposals and history. This document describes the model, the accounting and performance rules,
the API and its authorization, the user journey, the migration, and what is (not) implemented. Decision record: D-32 in
[decisions.md](decisions.md).

## Baseline (audit, 2026-10-17)

The backend was already multi-portfolio: `Portfolio` had an `OwnerId`, every query was owner-scoped (another user's id →
404), holdings used weighted-average cost, cash moved only through an immutable ledger, runs/proposals/orders carried a
`PortfolioId`, paper trades were idempotent and concurrency-checked (`Portfolio.Version`). The single-portfolio behaviour
was in the **frontend** and a few gaps:

| Found | Where | Change |
|---|---|---|
| One "selected portfolio" in browser storage, switched in the header; no URL contained a portfolio id; pages read it implicitly | `lib/portfolio-context.tsx`, `app-shell.tsx` | Portfolio workspace `/portfolios/:id/…`: the URL decides the portfolio; header dropdown removed |
| Overview showed only the selected portfolio | `pages/overview.tsx` | Overview = **My portfolios** (all of the user's portfolios); the old page is the workspace's Overview tab |
| A run of portfolio A opened while B was selected showed B's currency and B's run list | `pages/optimize.tsx` | Runs open inside their own portfolio (redirect if the URL names another); results use the run's currency |
| Portfolio creation only in Settings (name, currency, cash) | `pages/settings.tsx` | **New portfolio** (sidebar: New) (`/stocks`): details + stock universe + review |
| No manual transactions (cash moved only through the initial deposit and confirmed proposals) | backend | Journal: buy, sell, deposit, withdrawal, dividend, fee, reversal |
| Delete was the only lifecycle action and removed all history | `PortfolioService.DeleteAsync` | Archive / restore; delete only after archiving |
| Deposits/withdrawals on a non-trading day were dropped from the performance replay | `PortfolioAnalyticsService` | Every cash entry applied on the next valued day |
| AI research used "the user's first portfolio" for its currency and saved runs | (research assistant, removed 2026-11-15, D-63) | – |

## Domain model

| Concept | Entity / place | Notes |
|---|---|---|
| Portfolio | `Portfolio` | `OwnerId`, `Name`, `Description`, `BaseCurrency` (fixed), `CashBalance`, `Settings` (optimizer config incl. working universe), `ArchivedAtUtc` (status), `Version` (optimistic concurrency) |
| Current holdings | `Holding` (unique per portfolio + asset) | quantity, weighted-average cost (fees capitalized), realized P&L; same stock in two portfolios = two independent rows |
| Cash ledger | `CashLedgerEntry` | immutable, signed; types Deposit, Withdrawal, BuySettlement, SellSettlement, Fee, **Dividend** |
| Trade fills | `TradeExecution` | native price, FX rate/date/source, gross, fees, net cash, realized P&L |
| Manual transactions | **`PortfolioTransaction`** (journal) | the user's input with idempotency key, note, links to the execution / cash entry it created and to a reversal |
| Working universe | `PortfolioSettings.Universe` | which stocks the optimizer may use – not holdings |
| Temporary selection | browser memory (`lib/selection.tsx`) | never persisted; becomes a universe only on "Forge portfolio" or an analysis |
| Target allocation | `OptimizationRun` + weights | a record of a calculation; never changes holdings |
| Proposed trades | `TradeProposal` | change holdings only when the user confirms the execution |
| History | derived from ledger + stored prices | no stored snapshots (see below) |

Derived values (total value, invested value, P&L, weights) are **not stored**: they are computed by
`PortfolioValuationService` from holdings, cash and the latest stored prices on each request, so they cannot drift.

## Transactions and accounting

Endpoint `POST /api/v1/portfolios/{id}/journal` (header `Idempotency-Key` required), service `PortfolioTransactionService`.

| Type | Input | Effect | Rules |
|---|---|---|---|
| Buy | stock, shares, price (stock currency), commission, date | holding +, cash − (price × shares × FX + commission) | positive values; enough cash (no margin); whole shares unless the portfolio allows fractions; foreign stock needs a dated reference rate |
| Sell | same | holding −, cash + (proceeds − commission); realized P&L = proceeds − commission − average cost × shares | cannot sell more than held (no short selling) |
| Deposit | amount (portfolio currency) | cash + | external flow |
| Withdrawal | amount | cash − | cannot exceed cash; external flow |
| Dividend | stock, net amount | cash + | stock must be or have been held; income (counts in return); no change to quantity or cost |
| Fee | amount | cash − | cannot exceed cash; reduces return |

* **Atomic:** the journal record, ledger entries, holding and cash change are saved in one database transaction; any
  validation error changes nothing (integration-tested). Concurrent changes fail with 409 (`Portfolio.Version`).
* **Idempotent:** repeating a request with the same key returns the original booking (`idempotentReplay: true`); the same
  key for a different transaction → 409; a unique index (portfolio, key) also catches races.
* **In time order:** a booking cannot be in the future or dated before the portfolio's latest booking, so the cash and
  quantity checks at booking time are valid for the effective date. Back-dated history (imports) is not supported.
  The form sends a date only when the user changes it; otherwise the server books "today" by its own clock (a browser
  clock ahead of the server's must not make a default booking look like a future one – found 2026-10-19 with a drifted VM clock).
* **Corrections, never edits:** deposits, withdrawals, dividends and fees can be reversed (`POST …/journal/{id}/reverse`):
  an opposite entry is appended, the original stays and is marked reversed; a reversal cannot be reversed or repeated.
  Trades are corrected by recording the opposite trade (reversing a fill would rewrite cost basis after later activity).
* **Money:** `decimal`, columns `numeric(18,6)`, amounts rounded to 6 decimals before they change cash so the ledger
  reconciles exactly (`CashBalance == Σ ledger`); FX rates `numeric(20,10)`.
* **Simulated:** recorded transactions are bookkeeping in a paper portfolio – no order is placed and no money moves.

## Valuation, P&L and performance

* **Total value** = cash + Σ quantity × latest stored price × FX rate of the price date. A position without a rate makes
  the total `null` ("cannot be valued"), never a partial sum.
* **Net contributions** = deposits − withdrawals. **Profit/loss** = total value − net contributions (includes realized and
  unrealized P&L, fees and recorded dividends). It is not a return: it ignores the timing of cash flows.
* **Performance (time-weighted):** daily value is rebuilt from the ledger and stored closes; `r_t = (V_t − F_t) / V_{t−1} − 1`
  where `F_t` are deposits and withdrawals of that day. Deposits are therefore never gains and withdrawals never losses;
  dividends and standalone fees are part of the return. A booking on a weekend/holiday takes effect on the next trading
  day. History starts at the first trade; nothing before the portfolio's own bookings is shown. Money-weighted return is not
  implemented.
* **No snapshots:** history is reconstructed deterministically from immutable inputs (ledger + stored prices), so a
  snapshot table would only duplicate it. Consequence: if stored prices are later corrected, history follows the
  corrected prices.
* **Backtests are not history:** backtests and in-sample run metrics are labelled as such and never mixed into the
  recorded performance of a portfolio.
* **Overview total:** each active portfolio's total converted with today's reference rate; shown only when every active
  portfolio can be valued and converted, otherwise "Not available" with the reason. No combined return is calculated.

## Optimizer integration

* The optimizer, holdings, transactions and performance of a portfolio live under `/portfolios/:id/…`; the id comes from
  the URL and every API call sends it, the server checks ownership on every request.
* New portfolio stores the chosen stocks as the portfolio's universe (`CreatePortfolioRequest.Universe`, with a
  feasible default cap of at least 1/n per stock). The optimizer starts from it; "from=selection" can replace it explicitly.
* A run is stored with the settings snapshot, universe, window, data hash and currency of its portfolio. It never changes
  holdings; a proposal shows the trades; only "Confirm simulated execution" changes holdings and cash.
* Switching portfolio remounts the workspace sections, so form state, chosen runs and proposals of one portfolio cannot
  appear under another.
* Archived portfolios refuse runs, proposals, executions and bookings (422); pending proposals are cancelled on archive.
* **Optimizations of a portfolio** (`GET /portfolios/{id}/strategies`): its successful mathematical runs and the successful
  ML experiments linked to it (`MlExperiment.PortfolioId`). Backtests of an optimization and strategy comparisons work only
  within one portfolio; ML experiments, backtests and comparisons keep an optional `PortfolioId` (deleting the portfolio
  unlinks them, it does not delete them).

## Ledger (2026-11-15, D-66)

The Ledger tab has three sub-tabs. **Transactions** lists what went into and out of the portfolio, once each, newest
first (`PortfolioActivityService`): every execution – booked by hand with Record transaction, from a confirmed trade
proposal or by Matrix Pilot – with its own fees and settlement, and every deposit, withdrawal, dividend and standalone fee
(the starting cash included). Each row names its source; reversible hand-booked cash events carry Reverse, and a reversal
is labelled as one. Orders are the intermediate step of a proposal (their fills are the executions), so they are not
listed; each executed proposal shows its order outcome (filled, partly filled, rejected with the reason) in **Proposals**.
**Cash** is the full cash ledger, settlements included. The earlier Recorded, Executions and Orders lists are merged.

## API and authorization

All endpoints require an approved account and antiforgery for unsafe methods. Every portfolio endpoint resolves the
portfolio with `PortfolioService.LoadAsync` / `EnsureExistsAsync` (`Id == id && OwnerId == current user`); another user's id
behaves exactly like an unknown id (404). The user id comes from the authenticated identity, never from the request.

| Method | Path | Purpose |
|---|---|---|
| GET | `/api/v1/portfolios` | the caller's portfolios (active and archived) with valuation |
| GET | `/api/v1/portfolios/overview?currency=EUR` | same plus totals over active portfolios |
| POST | `/api/v1/portfolios` | create (name, description, currency, cash, universe, max weight) |
| PUT | `/api/v1/portfolios/{id}/details` | rename / describe |
| POST | `/api/v1/portfolios/{id}/archive`, `/restore` | lifecycle |
| DELETE | `/api/v1/portfolios/{id}` | active or archived (the UI confirms first); removes every record of the portfolio incl. Math/ML Optimizations, backtests, comparisons and Matrix Pilot records – never shared prices; 409 while one of them is running |
| POST | `/api/v1/portfolios/{id}/quotes/refresh` | refresh the quotes of the open positions (cache window reused, `quotes` rate limit) |
| GET/POST | `/api/v1/portfolios/{id}/journal` | list / record manual transactions |
| POST | `/api/v1/portfolios/{id}/journal/{tid}/reverse` | reverse a cash event |
| GET | `/api/v1/portfolios/{id}/activity` | Ledger › Transactions: every buy and sell (by hand, proposal or Matrix Pilot) and every deposit, withdrawal, dividend and standalone fee, once each with its source, newest first (D-66) |
| GET | `…/holdings`, `…/transactions` (executions), `…/cash-ledger`, `…/orders` (`?proposalId=`), `…/performance`, `…/risk`, `…/optimization-runs`, `…/trade-proposals` | unchanged, owner-scoped |

Cross-user tests: `MultiPortfolioTests.AnotherUser_CannotReadOrChangeAnyPartOfAPortfolio` (every endpoint above),
`AuthTests.Users_CannotSeeOrChangeEachOthersData`, e2e `portfolios.spec.ts` (second user, URL and API).

## User journey and routes

| Route | Page |
|---|---|
| `/` | **My portfolios** (sidebar: Lens; visible title with Forge a portfolio, totals' currency in the totals line): equal-height cards with value, cash, invested, holdings, P/L, last optimization, last trade (buy or sell; deposits and fees do not count) and the actions Open · Refresh prices · Delete; totals; archived list (restore, delete); currency converter |
| `/stocks` | **New portfolio** (sidebar: New): details (name, description, currency, starting cash, advanced cap) → choose stocks → review → Create (the steps are in the title's tip) |
| `/portfolios/:id/optimize/stocks`, `/portfolios/:id/ml-optimize/stocks` | **Choose stocks** for a Math or ML Optimization: the New portfolio stock list (`StockChooser`) without the creation form; starts with the optimization's stocks, "Use N stocks" returns with them as the universe (`?from=selection`), "Back to …" returns unchanged |
| `/portfolios/:id` | workspace: header (name, currency, description, warnings, Record transaction – in More on phones –, rename, archive; portfolios are switched in the sidebar, which keeps the open tab, D-74) and tabs View · Solver · Pattern · Pilot · Ledger (overview, Math and ML Optimization – each with the sub-tabs Optimizations · Arena · Trade · Trace, D-79 –, Matrix Pilot (D-67), transactions – D-47; the plain-named titles under the tabs are screen-reader only); the Overview starts with its summary – **Value** (total value, daily change, cash · invested, unrealized P&L with cost basis, holdings; the valuation date above the Holdings card; a reporting currency converts the whole page for viewing), **Returns** for the date range (total and time-weighted return, annualized return, realized P&L, realized volatility, Sharpe, Sortino, max drawdown), then portfolio vs benchmark (date range) and allocation – then **Holdings** (currency exposure when more than one currency, the positions table with search, sector filter, closed/target-only and a side panel per stock; the former Holdings tab, merged 2026-10-26), **News** (about your holdings)
once a position is held (stories about its holdings and its currencies' rate decisions with each holding's weight from
the valuation; financial-news.md; the newest five, "Show all" for the rest), then folded sections with a one-line summary (D-74): **Risk** of today's weights (ex-ante volatility, Sharpe, max drawdown, beta, VaR, CVaR, tracking error, information ratio with window dates; risk contribution; correlation from two holdings), **Performance** (value and cash, drawdown, monthly returns) and **Weights** (allocation over time), then **Activity** (recent runs, transactions, data freshness); data notes last, folded with their count – each chart once; a sticky jump bar lists the sections |
| `/portfolios/:id/optimize[/:runId[/backtest|/save|/arena|/trade]]`, `/optimize/arena|trade|trace`, `/ml-optimize[/:experimentId[/backtest|/save|/arena|/trade]]`, `/ml-optimize/arena|trade|trace`, `/transactions` | sections of that portfolio (`/holdings` and `/performance` open the Overview, `/runs` Solver's Trace) (Math and ML Optimization share one layout, D-75–D-79: sub-tabs Optimizations · Arena · Trade · Trace; under Optimizations the steps Model Selection (no id), Stock Review (`?step=stocks`), Mandate (`?step=mandate`, Validate), Solver's Solve (`?step=solve`), Result (with an id), Backtesting (`/backtest`) and Save (`/save`; nothing is stored before it, D-80), `?from=<id>` starting from that run's settings; Arena (`/arena`) opens on its form, any two saved optimizations (D-83), and Trade (`/trade`) on a card to choose a saved optimization and create its trade proposal (D-84; with an id it is preselected); Trace the tab's own runs, a saved run opening read-only (`/trace/:id`, D-81); an experiment of another portfolio redirects to it) |
| `/portfolios/:id/runs`, `/backtest[/:backtestId]`, `/comparison[/:comparisonId]` | that portfolio's Math and ML Optimizations, backtests and comparisons only (`?portfolioId=` on the list endpoints); new backtests and comparisons belong to it, the portfolio cannot be changed there. The runs tab loads the latest 100 Math and 100 ML Optimizations, shows about ten rows of each and scrolls for the rest, with search and filters (status, objective / model) instead of pages; a bin in each row deletes that run after a confirmation (`DELETE /api/v1/optimization-runs/{id}` – its weights go, trade proposals made from it stay without the link, backtests and comparisons keep their frozen settings; refused for archived portfolios; ML Optimizations use the existing experiment delete, refused while queued or running). Backtest lists every optimization of the portfolio (Math and ML, filterable by kind) and backtests the one picked; there is no custom-strategy form in the UI (the `POST /api/v1/backtests` endpoint for ad-hoc settings remains). `/history`, `/backtest`, `/strategy-comparison` still list everything of the user across portfolios (opened from Lens: Open Trace, Open Rewind, Open Arena – D-74) |
| `/portfolios/:id/performance`, `/analytics` | earlier URLs: open the portfolio's Overview |
| `/optimize`, `/optimize/:runId`, `/ml-optimize`, `/machine-learning[/:experimentId]`, `/holdings`, `/trades` | sidebar links and old URLs: redirect into the most recently opened portfolio, or into the run's / experiment's own portfolio |

Unknown, deleted or foreign portfolio ids show "Portfolio not found" without revealing which case applies.

## Migration `20261017113808_MultiPortfolio`

Additive only: `Portfolios.Description` (nullable), `Portfolios.ArchivedAtUtc` (nullable → existing portfolios are
active), `ResearchSessions.PortfolioId` (nullable FK, SET NULL), new table `PortfolioTransactions` (FK cascade with its
portfolio, restrict to assets, unique (portfolio, idempotency key), unique filtered `ReversesId`, check constraints on FX
rate and fees). No existing row is rewritten; ownership already existed (`Portfolios.OwnerId` NOT NULL, FK to users), so
no data is reassigned.

Rehearsal on a copy of the development database (2026-10-17): backup with `pg_dump -Fc` into
`../PortfolioOptimizer-backups/`, restored into a scratch database, migration applied twice: all counts identical before
and after (1 portfolio, 12 holdings, 20 executions, 41 cash entries, 17 runs, 105 run weights, 7 proposals, 3 research
sessions, cash reconciles with the ledger); the second run applied nothing; the application role can write the new table
(default privileges). The scratch database was dropped.

**Rollback:** the migration is reversible (`dotnet ef database update MultiCurrency`), which drops the journal table and the
new columns – manual transactions, descriptions and archive states recorded after the upgrade are lost (their cash effects
stay in the ledger, which is consistent on its own). Prefer restoring the pre-upgrade backup (see
[deployment.md](deployment.md#restore)) and redeploying the previous image.

## Status

| Feature | Status |
|---|---|
| Multiple private portfolios, overview, workspace, URLs, switcher, archive/restore/delete | implemented, tested |
| New portfolio with universe and review | implemented, tested |
| Manual buy/sell/deposit/withdrawal/dividend/fee, idempotency, reversal of cash events | implemented, tested |
| Time-weighted performance with external flows, cash series | implemented, tested |
| Trade reversal, back-dated/imported history with duplicate detection | not implemented (record the opposite trade; no imports) |
| Money-weighted return, combined multi-portfolio return | not implemented (overview shows value and P/L only) |
| Backtests, ML experiments and strategy comparisons attached to a portfolio | not implemented: they stay per user and take their defaults from the most recently opened portfolio |
| AI questions about a portfolio's holdings ("why so much tech?") | planned: needs a validated holdings tool for the agent |
| Shared portfolios | out of scope (private only) |
