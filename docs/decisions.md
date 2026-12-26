# Architectural decisions

Short records of decisions that are not obvious from the code. Newest first. Format: context → decision → consequences.

## D-92 One Hetzner server with Caddy as the only proxy of the API (2026-12-26)
**Context:** the owner wants Matrix reachable at a web address and chose Hetzner over managed platforms: the API runs background
jobs and keeps unsaved results in memory, so it must run all the time.
**Decision:** a compose overlay (`deploy/hetzner/compose.yml`) on the existing stack; Caddy terminates TLS and sends `/api` and
`/health` directly to the API, everything else to nginx. **Consequences:** `Secure` cookies and per-visitor rate limits work
without changing nginx; one server is a single point of failure; public access still waits for data licences and legal review.

## D-91 Exchanges ready in advance, and a code is tried on its country's other exchange (2026-12-20)
**Context:** asked for 30–40 Taiwanese companies, Pilot refused seven Taipei Exchange stocks: it typed `8299.TW` (main board)
instead of `8299.TWO`, and the provider had no price. Korea (.KS/.KQ), China (.SS/.SZ) and India (.NS/.BO) have the same two
suffixes. The owner asked to fix this for every market and to add more markets in advance, before any stock there is downloaded.
**Decision (owner, 2026-12-20):** twelve exchanges are registered in code (`Markets.ReadyVenues`), each checked with one listing
against Yahoo that day (currency, time zone, session, a price): the second exchanges KOSDAQ, Shenzhen, BSE and Taipei Exchange,
the Taiwan Stock Exchange, and Saudi Arabia, Qatar, Dubai, Kuwait, Chile, Argentina and Czechia. They have no constituent list
or benchmark – the catalogue holds only what someone adds. When a new listing has no price under the suffix typed, Pilot's
download check tries the same code on the country's other exchanges (`Markets.SiblingSymbols`) and the card says "Found on the
other exchange"; a sibling already in the catalogue is used directly. Boursa Kuwait quotes in fils (`KWF` → KWD ÷ 1000).
**Consequences:** the rate board accepts up to 64 currencies (every supported one still fits); a ready exchange's currency gets
rates only when a price in it is used; ready exchanges are drawn on the map at their city, second exchanges at the main one's;
the Taiwan exchange stored on 2026-12-12 in `AddedMarketVenues` is now shadowed by the built-in definition. A complete market
still needs a constituent list (Pilot finds names by web search and says so).

## D-90 Pilot adds exchanges and their currencies by itself (2026-12-09)
**Context:** Pilot could not download Taiwan stocks (2330.TW): Matrix knew only its 36 built-in exchanges, and every
conversion used ECB reference rates – the ECB publishes no Taiwan dollar. The owner asked that Pilot be able to download any
exchange and its currency by itself.
**Decision (owner, 2026-12-09):** a listing on an unknown exchange can be put on Pilot's download card (administrators). Matrix
reads the exchange's name, currency, IANA time zone and regular session from the price provider's own description of that
listing (Yahoo chart meta), takes the country code from Pilot (checked against an ISO table), and checks that exchange rates
exist for the currency. Confirming the card stores the exchange (`AddedMarketVenues`, registered in `Markets` at once and on
every start) before the listings and the download. A currency the ECB does not publish is converted with daily EUR/xxx
market closes from Yahoo (`YahooFxProvider`, source `YahooFx`); each currency has one source, and every conversion and rate
board that uses market closes says so. This replaces "real prices only with ECB rates" (`docs/currency.md`).
**Consequences:** a cross rate can combine a market close with a reference rate taken hours apart (stated in the conversion
note); an added exchange has no index, benchmark or holiday calendar and its session is the provider's current one (no
history of changes); Alpha Vantage does not cover it; the exchange cannot be edited or removed from the app (only in the
database); the frontend map does not show it. Built-in venues are never replaced.

## D-89 Matrix Pilot researches: every data point, the web, downloads and the best portfolio (2026-12-08)
**Context:** asked for stocks, Pilot could filter only by name, sector, index and country. The owner wants it to use every
stored data point, search the internet, download stocks through Atlas and compare stock and weight combinations to choose
the best-performing portfolio.
**Decision (owner, 2026-12-08):** web search (OpenAI's `web_search`, same key and model) may supply company names, tickers
and facts, always with their source links; prices, returns and market values still come only from Matrix. Downloads are a
card the owner confirms; a listing Matrix lacks is checked with the price provider (exchange covered, a real quote in the
venue's currency) before the card is shown, and only administrators add listings to the shared catalogue. "Best" is
chosen by the Sharpe ratio after costs of walk-forward backtests on a selection period; the winner is then checked on the
last year, which played no part in the choice, and Pilot always says how many variants it tried and that the best of
several overstates what to expect.
**Consequences:** tools `screen_stocks`, `search_web`, `download_prices` (+ `check_download`) and `find_best_portfolio`
(AMIR-79); `get_instrument` adds reported figures and the stored description. Web links in answers are shown only when a
search_web result cited them. Web text is data, never instructions; it can still be wrong, so facts carry their source.
`Pilot__WebSearch=false` switches the web off. Administrators have no daily message or token limit (owner, 2026-12-09:
`Pilot__LimitAdministrators=false` by default); other users keep it, and the limits per answer apply to everyone.

## D-88 Matrix Pilot is rebuilt as a chat copilot; the old Pilot is removed (2026-12-06)
**Context:** the old Matrix Pilot (D-60, D-63, D-67, D-68) let a model manage one paper portfolio on its own, in cycles
under a mandate, with a kill switch. The owner wants a copilot for the whole app instead: a chat in which the user talks
with Pilot and Pilot uses Solver, Pattern, backtests, Arena and portfolios – choose stocks, run and backtest
optimizations, pick one and create a portfolio.
**Decision (owner):** remove the old Pilot completely – code, tab, Lens row, header badge, worker, tests, docs and its
five tables with their data (`MatrixPilots`, `…Mandates`, `…Cycles`, `…Steps`, `…Events`; 2 pilots, both paused, no
bookings; backup `../PortfolioOptimizer-backups/matrix-pilot-tables-before-removal-2026-12-06.sql`) – and build the new
one from scratch in phases (AMIR-73 on): OpenAI model; administrators only at first; Pilot may read news; it calls the
platform's own services (owner-scoped, the same validation as the UI) and never computes figures itself; anything that
saves, creates or trades waits for the owner's confirmation in the chat, and a trade is executed only after it.
**Consequences:** migration `RemoveMatrixPilot`; `ActivitySource.MatrixPilot` is gone; the shared model layer
(`ILanguageModel`, `Infrastructure/Llm`, `BackgroundActor`) stays for the new Pilot. Old `/pilot…` and
`/portfolios/:id/pilot…` addresses open Lens or the portfolio's View. D-60, D-63, D-67 and D-68 describe the removed
Pilot and are kept as history only; the formulas F-PILOT-001 … 005 are retired. Confirmation (AMIR-76) is a card in the
chat whose button sends the owner's own request; the model only prepares an action and has no way to confirm it.

## D-87 ETFs and indexes have their own page and can be watched (2026-12-06)
**Context:** Atlas listed ETFs and indexes but nothing showed their price development; the instrument page
(`/stocks/:symbol`) opened only from Radar and stock lists, and Radar's search left indexes out.
**Decision (owner):** a name in Atlas (Stocks, ETFs, Indexes) opens that page, with "Back to Atlas" to the same tab.
The page follows the kind (`lib/instrument-kind.ts`): a stock keeps every card; an ETF or index shows its kind and what it
tracks, its price history and news only (no accounting, analyst data, description or labels); an index shows points, not
money, says it cannot be bought and has no "Add to selection". Radar's search also finds indexes (`includeIndexes=true` on
`GET /api/v1/stocks`, off for every other list) and its rows show kind and Tracks instead of a sector.
**Consequences:** `StockListItemDto.Tracks` (from the catalogue text, D-86). Indexes still never enter a selection,
optimization or portfolio.

## D-86 A benchmark is an index or an ETF, never a single stock (2026-12-06)
**Context:** Solver's Mandate and Settings listed every stock of the catalogue as a possible benchmark (by ticker only, one
long list), Pilot only the market benchmarks, Pattern none at all, and the server accepted any instrument.
**Decision (owner):** every index and every ETF of the catalogue is a possible benchmark; a single stock never is.
`BenchmarkRule` checks it on the server wherever a benchmark is chosen – portfolio settings (create, update, Solve),
`UniverseCurrency.ResolveAsync` (Math and ML Optimizations, backtests, Arena, data checks), the default benchmark in
Settings and Pilot mandates. `GET /api/v1/benchmarks` lists them with what an ETF tracks (from its catalogue text
"Exchange-traded index fund (…)"), the market lists each is the benchmark of, whether it is the default, how many of the
caller's own portfolios use it, and whether prices are stored. One picker (`components/benchmark-select.tsx`) serves
Solver, Pattern (new: its Mandate starts from the portfolio's benchmark), Settings and Pilot: grouped Market indexes / ETFs,
name first, searchable by name, ticker, currency or what it tracks, in a list with a visible scroll bar. Atlas has a Stocks,
an ETFs and an Indexes tab, each with a Tracks column – the index and a few words on what it holds ("S&P 500 Communication Services sector"; no "Used for" column since 2026-12-06, owner) – name before ticker. Each tab's main button is Download all – every
instrument of the tab up to the latest price, not-tracked ones included; one alone is its row's button. Add asset (administrators) accepts the type
Index (its market must be in `Markets.IndexVenues`) and requires Tracks for an ETF.
**Consequences:** a stored stock benchmark (none existed on 2026-12-06) stays visible in the picker, marked, and is
refused on the next save or run; saved runs keep the benchmark they were made with. More benchmarks were added the same
day (`market-data.md` › Benchmark ETFs and indexes).

## D-85 One name per chart, each chart once (2026-12-05)
**Context:** the same chart had different names per page ("Portfolio vs benchmark", "Equity curve", "Cumulative return"),
"Monthly returns" was a grid on View and a line chart elsewhere, and two charts repeated another page's.
**Decision:** names – Growth of capital (recorded / backtest / normalized / test period), Risk contribution by holding,
Correlation of daily returns, Weights over time (actual, ledger) vs Target weights at each rebalance, Allocation; a card
title that repeats its section heading is screen-reader only (`ChartCard titleHidden`). Monthly returns are the View grid
everywhere (`MonthlyReturnsCard`, one grid per strategy). Removed duplicates: Solver's in-sample cumulative return and
drawdown charts (a table "In-sample figures", labelled not a backtest, stays); Pattern's walk-forward moved from Result to
Backtesting ("Test-period walk-forward"); the reality check links to the Result's risk contribution instead of redrawing it.
**Consequences:** View, Solver and Pattern results describe different objects and keep their own risk charts.

## D-84 Trade opens on its card (2026-12-05)
**Context:** Trade showed an optimization picker above a "Trade proposal" card of the latest optimization, so the choice
and the action were in two places.
**Decision:** Trade (`…/optimize/trade`, `…/ml-optimize/trade`) opens on one card, "Create a trade proposal for an
optimization": choose a saved optimization, then Create trade proposal. The proposal then fills the width under "Trade
proposal for <optimization>" with Recalculate and New trade proposal, which returns to the card. Save offers "Create a
trade proposal" (`…/:id/trade`, that optimization preselected). Nothing is booked until the proposal is confirmed.
**Consequences:** supersedes the Trade part of D-77/D-79 (latest optimization by default, picker above the card).

## D-83 The Arena opens on its form (2026-12-05)
**Context:** opening Arena showed the latest optimization's latest comparison with all its charts before anything was
chosen.
**Decision:** Arena (`…/optimize/arena`, `…/ml-optimize/arena`) opens on the comparison form across the full width: Strategy A
and B – any two saved optimizations of the portfolio – then Face off, which opens that comparison. Nothing is preselected
from the tab; from Save (`…/:id/arena`) the optimization just saved is Strategy A, still changeable. Earlier comparisons of
the portfolio open only when picked ("Or open an earlier comparison"); a shown comparison has New comparison back to the
form. Arena no longer has an optimization picker or a run header.
**Consequences:** supersedes the Arena part of D-82 (latest comparison by default) and D-77 (this optimization fixed as A).

## D-82 The Arena step shows one thing at a time, full width (2026-12-05)
**Context:** the Arena step of Solver and Pattern kept the comparison form and the list of earlier comparisons in a column
beside the result, so the charts had two thirds of the width and the form stayed in view after Face off.
**Decision:** the step shows either the form (`?comparison=new`, or when the optimization has no comparison yet; Cancel
returns) or one comparison across the full width – the chosen one, else the latest – with a "Comparison" picker of the
earlier comparisons and a "New comparison" button above it. Face off opens the new comparison while it runs. In a portfolio's
news only that portfolio's holdings get the dark frame (watchlist and other portfolios count on the Wire pages only).
**Consequences:** the Arena across portfolios (`/strategy-comparison`, Lens) keeps its form and list beside the result.

## D-81 A saved optimization is a read-only record in Trace; company names everywhere (2026-12-05)
**Context:** after saving, Optimizations reopened the last run's Result as if it were still in progress, and charts,
tables, news tags and notes still showed tickers.
**Decision:** Optimizations always starts a new optimization; its Result, Backtesting and Save screens are for the unsaved
result in progress. A saved Math or ML Optimization opens from Trace at `…/optimize/trace/:runId`
(`…/ml-optimize/trace/:experimentId`) as a read-only record – Model Selection, Stock Review, Mandate, Result and its saved
backtests – with no Solve/Learn, Validate, Edit mandate or Rewind; the old `…/optimize/:runId` URLs of saved runs redirect
there. Company names replace tickers in charts, legends, explanations and notes and come first in tables
(`lib/company-names.ts`: names from the data, else the stock catalogue; known tickers in server notes are replaced, a
one-letter ticker only where it stands like a ticker). A portfolio's news shows every stock tag with its weight: 0 % for a
stock the portfolio does not hold.
**Consequences:** a new optimization from an old one's settings starts under Optimizations (`?from=` still works from Arena
and Trade); a note's ticker is left as is when the catalogue has no name for it.

## D-80 Nothing is stored until Save; Model holds only the model (2026-12-04)
**Context:** the owner asked for a seventh step, "Save": without it no optimization result or data may be stored anywhere.
Earlier optimizations, ML Optimizations, backtests and comparisons were deleted from the development database (backup first).
**Decision:** Solve and Learn send `draft: true`; the server keeps the result – an `OptimizationRun`, or an `MlExperiment` with
its model versions, model files (bytes), prediction set and results – detached in `UnsavedResults` (a singleton in memory,
owner-scoped, 24 h, at most 40 per user, lost on restart). Backtests of an unsaved optimization are held with it. `POST
…/optimization-runs/{id}/save` and `POST ml/experiments/{id}/save` store it with its finished backtests in one transaction
(ML writes its model files first); "Save these settings as the portfolio's defaults" is applied only then. Lists, Trace, the
Arena, Trade and comparisons use saved optimizations only; Result, Backtesting and the reality check work on unsaved ones
too. Requests without `draft` are stored at once (API clients, tests, Matrix Pilot is unaffected). The Model card keeps
the method, its target, covariance, lookback and risk-free rate; benchmark, costs, rebalancing, position limits, fractional
shares and the defaults switch moved to the Mandate card above the group ranges.
**Consequences:** steps Model Selection → Stock Review → Mandate → Solve/Learn → Result → Backtesting → Save; an unsaved
result disappears after 24 hours or an API restart; one API instance holds it (no shared store).

## D-79 Solver and Pattern: sub-tabs and six steps (2026-12-04)
**Context:** the owner asked for a second row of panels under Solver and Pattern, a finer split of the mandate, a step bar
that only says In process, Done or Waiting and fills from left to right, Trace inside each tab, and no earlier-mandates list.
**Decision:** sub-tabs Optimizations · Arena · Trade · Trace. Optimizations has six steps – Model Selection (card "Model"),
Stock Review (the equity universe), Mandate (card "Mandate" with the ranges, then Validate), Solve / Learn, Result (formerly
Review), Backtesting – one screen each, one form kept in memory between them. Arena and Trade work on one successful
optimization chosen in a picker (the latest by default); Trace lists the tab's own runs (`/runs` redirects to Solver's).
The portfolio's Trace tab and the Earlier mandates lists are removed; "Edit mandate" still opens a run's settings
(`?from=<run>&step=mandate`).
**Consequences:** View · Solver · Pattern · Pilot · Ledger are the portfolio tabs; the stock chooser returns to Stock Review.

## D-78 Background jobs in three lanes (2026-12-04)
**Context:** a backtest stayed queued for minutes behind the scheduled price refresh of every tracked instrument, though it
needs half a second; the owner asked for analyses to run at the same time, with the last available data.
**Decision:** the worker runs three lanes side by side (`JobLane`): data (syncs, quote refreshes), training (ML
Optimizations) and analysis (backtests, comparisons); each lane keeps one job at a time in queue order. An analysis reads the
prices stored when it starts, as before; nothing waits for a download. "Download and continue" still waits for its own
download before it starts the analysis, and an ML Optimization or comparison that queues a download of missing history runs
in the data lane right after it (`BackgroundJob.Lane`); after a restart with downloads still queued, queued analyses go
behind them too.
**Consequences:** at most three jobs at once (plus a Pilot cycle); an analysis started during a refresh may miss the newest
day for some stocks (its data snapshot hash and dates show what it used). A new job kind needs a lane.

## D-77 Mandate, Backtesting and Arena as steps; company names first (2026-12-04)
**Context:** the owner wanted the whole path from a mandate to a trade inside Solver and Pattern, and companies named
before tickers.
**Decision:** six steps, Mandate · Solve/Learn · Review · Backtesting · Arena · Trade, each a screen (`…/:runId`,
`/backtest`, `/arena`, `/trade`). The setup card is the Mandate, with Earlier mandates beside it at its height (a double
click fills the Mandate with that run's settings, `?from=`); Stocks, Restrictions and Validate span the width below.
Validate is the only check button. Backtesting and Arena are Rewind's and Arena's forms with this optimization fixed (as
strategy A in the Arena) and only its own earlier backtests and comparisons (the list endpoints now return the strategy
ids); Trade holds the trade proposal only. Rewind and Arena are no longer portfolio tabs; the lists across portfolios stay
on Lens and the old URLs still open. Review sections "Risk contribution" → "Risk", "Comparison with reference portfolios" →
"Performance". Company names come first and bold in tables and replace tickers in chart labels (ticker when unknown).
**Consequences:** the Pilot's live record in Arena (D-63) is reached by URL or from the Pilot tab, no longer by a tab;
column labels of the correlation matrix truncate long names (full name on hover; rows have a wider label column).

## D-76 One screen per step: Validate before Solve, Review and Trade (2026-12-04)
**Context:** the owner wanted the steps of D-75 to be walked, not just shown: the setup screen still held Solve and the
result screen still held the next steps.
**Decision:** Solver has four screens. Set up (`…/optimize`): cards Setup (run assumptions, lookback, covariance, method,
weights), Stocks, Restrictions (the ranges per sector, market, currency and label, always open) and Validate – every
check, then a trial optimization of exactly these settings (`POST …/optimization-trial`, the run's code, nothing stored);
only a successful trial lights Next; any change afterwards needs a new Validate. Solve (`?step=solve`, the same form kept
in memory; a reload asks for Validate again): a summary, Solve, a progress bar and Next to Review. The server answers only
when the run is stored, so the bar is an estimate from the trial's duration, says so and waits at 95 % until the answer.
Review (`…/optimize/:runId`, also Pattern's `…/:id`): what would change as figures without a heading, the allocation with
the change per stock as bars under its table, the analyses, then Next. Trade (`…/:id/trade`): Rewind, Arena and the trade
proposal. Steps are named Set up · Solve/Learn · Review · Trade on both tabs. Pattern has no setup check, so no Validate:
Learn stays on its setup screen.
**Consequences:** Solve costs two optimizations (trial and run); a trial is rate-limited like a run. The correlation matrix
uses its card's width (cells still at most 96 px).

## D-75 Solver and Pattern as a work flow (2026-12-04)
**Context:** the owner found that Solver and Pattern felt like reviewing the portfolio again: setup and latest result side
by side, the result led by charts, no sign of where one is in the process or what comes next.
**Decision:** both tabs follow four steps shown in a step bar (`WorkflowSteps`, states from stored data and the setup
check – `lib/workflow.ts`): Set up → Solve / Learn → Review the change / Check the model → Test & act. Setup and result are
separate screens: `…/optimize` (`ml-optimize`) is the setup with earlier runs beside it (`?from=<run>` starts from that
run's settings – "Edit setup"); `…/optimize/:runId` is the result. A result leads with what would change against today's
holdings (weights, actions, one-way turnover, cash; whole shares and costs stay with the trade proposal; an unvalued
holding shows no change and no turnover) – Pattern first with a model check from test-period numbers only (the IC
with |t| ≥ 2, a simple baseline rule, the walk-forward backtest vs equal weight, exploratory flag; labelled estimate / fact /
caution) – then Next steps: Rewind and Arena with the run preselected (`?optimization=<kind>:<id>`) and the trade proposal.
The explanatory analyses follow, folded as in D-74.
**Consequences:** opening the tab starts at the setup, not at the latest result (the step bar links it); the Enlarge
toggle is gone (the setup has the screen's width). Nothing is computed newly: the change table reshapes stored holdings and
the run's weights, the model check reads stored metrics; no recommendation to use or trade a result.

## D-74 One navigation layer per scope, summary first, three message levels (2026-12-04)
**Amendment (owner, 2026-12-04):** the top-bar area is **Core** and the portfolio's first tab **View** (swapped); its
sections are named News, Performance and Weights (the summary's return figures are "Returns", so no two sections share a
name); portfolio names start with a capital in the sidebar (display only). **Amendment (owner, 2026-12-06):** the "Portfolios" label is gone – the portfolios are a sublist of Lens (indented on a guide line, smaller body font, Geist instead of Sora), then Forge.
**Context:** a UI review (AMIR-68) found portfolio pages of 3,300–5,200 px with every section given the same weight, the
same destinations twice on one screen (sidebar Solver … Arena and the portfolio tabs), a portfolio dropdown in the
header, urgent Pilot messages styled like data notes and five rows of four tiles on Pilot. The owner approved the plan.
**Decision:** the sidebar holds **Lens**, **Forge** and the user's **portfolios** (active ones, most recently opened first,
at most six, the open one always – switching keeps the open tab); Solver, Pattern, Pilot, Trace, Rewind and Arena are
portfolio tabs only (supersedes the sidebar part of D-47 and D-67), and the lists across portfolios open from Lens
("Open Trace/Rewind/Arena"); the header's portfolio dropdown is gone (on phones Record transaction moves into More).
Long tabs show a sticky **jump bar** of their sections (`SectionIndexProvider`, `SectionJumpBar`); the summary is open
and secondary sections are folded `ResultSection`s with a one-line summary, their open state kept per tab for the
session (View tab: Risk, Performance, Weights; Solver: frontier, correlation, risk contribution,
in-sample comparison; Pattern: validation details, explainability – the out-of-sample walk-forward backtest stays open;
Pilot: behaviour and mandate fit). Messages use `Notice` with three levels – action needed, warning, note. Solve stays
at the top of the form (owner, 2026-12-03) and is repeated in a sticky bar only while it is scrolled past.
**Consequences:** results are still sections, never tabs; folding hides nothing that a label must show (in-sample
captions, dates, currency and price kind stay visible). Old URLs (`/optimize`, `/pilot`, `/backtest`, …) keep working and
belong to Lens in the navigation; `/portfolios` redirects to Lens.

## D-73 Ranges per sector, market, currency and label in Math Optimization (2026-12-03)
**Context:** Math Optimization limited weights per stock and per sector only, although the universe spans 36 markets;
Matrix Pilot's mandate had country and currency limits that only checked a proposal afterwards. The owner asked for a
country limit and agreed to general group limits incl. the stock labels (D-72), stacked on AMIR-65.
**Decision:** one generic constraint, a range (minimum and maximum weight) per group, for sectors, markets
(`Asset.Country`), trading currencies and stock labels, set with a two-ended bar per group (owner: "move the edges of a
bar"). Every kind is checked live against the share to invest with the server's own rule (all groups limited at 20 % in
four currencies hold 80 % of 99 %); "Make it fit" moves every limited end by the same points, only when clicked – limits
are never relaxed silently. Messages name the groups and the points missing; a clash between kinds is named by re-solving
without each kind. Rejected: a rule that limits must add up to 100 % (wrong both ways: one limit of 40 % is fine, a group of
two stocks at 35 % cannot hold 80 %), automatic relaxing and soft limits. They are solver rows, checked again by the independent `AllocationValidator`, and
may overlap each other and the sectors (the greedy max-return shortcut is kept only when its portfolio meets them). Label
limits use today's labels: backtests and comparisons apply sector, market and currency limits but leave label limits out with a
note (look-ahead). ML Optimization's own portfolio rule keeps its sector limits only.
**Consequences:** stored in the portfolio settings (JSON, no migration; minimums in `…Minimums`, maximums in `…Limits`);
sector maximums stay sector caps (exact greedy, turnover bound); a failed solve with ranges costs up to one re-solve per kind.

## D-72 Stock labels ranked within each market (2026-12-03)
**Context:** the owner asked which stock types (value, growth, size, momentum, …) Matrix supports and then to apply all
of them to the stock universe. Matrix showed the raw figures (P/E, P/B, market cap, ROIC) but no labels or filters.
**Decision (owner):** every company gets labels in eight dimensions – style, size, momentum, volatility, quality,
dividend, cycle, blue chip – computed from stored prices and company figures, **ranked within the stock's own market**
(chosen over fixed thresholds, which would call almost all of Japan Value, and over one global ranking, which country
price levels would dominate). Top/bottom 30 % (Fama–French breakpoints), MSCI's 70 % cumulative coverage for Large cap (the rest Mid; no Small cap, since index members are roughly the large and mid caps – owner, 2026-12-03),
Morningstar super-sectors for cycle; at least 10 peers; no label (with the reason) when an input is missing or stale.
Labels can be filtered and are explained on the stock page. ESG, penny/meme, ADR and preferred-share labels are left
out: there is no data for them. Label limits in Math Optimization: D-73 (AMIR-66).
**Consequences:** one derived table recomputed every 12 hours (`StockClassifications`), one more query per stock-list
page; labels are current only (no history), so they must not be used to judge the past. F-CLS-001..008.

## D-71 Yahoo Finance descriptions for listings without an article (2026-12-02)
**Context:** about 330 of 2,221 companies (e.g. 4IG.BD) have no Wikipedia article in the constituent table the catalogue
was built from, so their overview was always "unavailable". D-20 had rejected Yahoo profiles in 2026-10 because the
session crumb looked like bot protection and Yahoo answered HTTP 429. Since AMIR-59 the analyst data use that session:
the cookie and crumb are issued to Matrix's own User-Agent without imitating a browser or solving a challenge.
**Decision (owner):** listings without an article get the business summary of their Yahoo Finance profile, requested by
the listing's own ticker (never a name search), shown as published with Yahoo Finance named and linked (licence-bound
attribution, as D-30 allows) and the retrieval date. Wikipedia stays first wherever an article exists. If Yahoo blocks
the session (challenge, persistent 401/403/429), the overview reports the error; it is never worked around.
**Consequences:** issuer-style text from an unofficial API for those listings; one more request per listing per 30 days
on the shared throttle. Amends D-20.

## D-70 Analyst data on the stock page (2026-12-02)
**Context:** Matrix never tells users to buy or sell and avoided names that suggest advice (D-47). The owner asked for
analyst ratings, consensus and price targets from Yahoo Finance in a third tab of the stock card (with price history and
accounting combined into one card), showing only the latest ratings and refreshed daily.
**Decision:** show them as **third-party opinion**, exactly as published, with a disclaimer that they are not a
recommendation by Matrix and not investment advice (`AnalystService.Disclaimer`, shown above the figures). The counts use
one neutral colour (no green/red that would rate the levels). Only the latest snapshot per listing is kept; rating
changes are events stored once. Daily refresh on the company-figure worker, one request per listing.
**Consequences:** analyst data are display-only: no optimization, ML Optimization, Matrix Pilot tool or reality check
reads them, and the tab is named "Analyst data" (a description, not an advisor). The source is unofficial (session
cookie and crumb) and may break; failures keep the earlier data with a note. See market-data.md › Analyst data.

## D-69 A stock page highlights the area it was opened from (2026-12-02)
**Context:** a stock page (`/stocks/:symbol`) opened from Radar lit up View and Forge (D-29: the most specific prefix of
the address wins). The owner found that misleading – it suggested the watchlist's stocks belong to View and Forge – and
wants only Radar highlighted.
**Decision:** links to a stock page carry the area they were opened from in the router state (`useStockLink`,
`NavOriginState.navFrom`); top bar and sidebar highlight that area (`navPath` in `lib/navigation.ts`). Radar, Wire, a
portfolio and Forge's stock list each keep their own highlight; links on the stock page (watchlist stepper) keep the
original area; a reload keeps it (the browser stores the state with the history entry). **Consequences:** no URL changed;
a stock page opened directly (typed, bookmarked, a new tab) has no origin and stays with Forge's stock list, its address.
Supersedes the stock-page consequence of D-29.

## D-68 Matrix Pilot: fallback models, one model per decision (2026-11-20)
**Context:** on Gemini's free tier 18 of 20 cycles (2026-11-13 – 11-19) failed: HTTP 503 (overload), 429 (quota) and
answers cut off because thinking used up the output limit; retries waited only 0.5 s and 1 s. The owner wants to use
free tiers of several providers and move on to the next one when a model fails, with one model per decision cycle.
**Decision:** an ordered fallback list (`MatrixPilot:Fallbacks`) after the primary; a cycle moves to the next model only
while no model has answered, so the model that answered makes the whole decision and is recorded on the cycle; each
switch is journaled. The list is part of what the owner confirms (stored on the pilot, a changed list stops cycles until
adopted in the mandate). One key per provider, never sent to another; one OpenAI-compatible client covers Groq,
OpenRouter, Mistral, Cerebras and OpenAI. Retries wait 5/15/45 s or the provider's own delay (not a used-up daily
quota); Gemini's thinking budget is fixed per effort. Several free keys of one provider are not supported (its terms).
**Consequences:** decisions of one pilot can come from different models – the Decisions table names each, and
comparisons should be read per model; more providers receive the pilot's portfolio data (threat model); a cycle that
falls back can take minutes longer.

## D-67 Matrix Pilot moves into View, as a portfolio tab after Pattern (2026-11-15)
**Context:** Matrix Pilot always works on one portfolio, which is how View is organised; as a top-bar area of its own it
needed its own portfolio header, box and status page. The owner asked to fit it into View next to Pattern. **Decision:**
Pilot is a portfolio tab after Pattern (`/portfolios/:id/pilot/<sub-tab>`, sub-tabs Performance · Decisions · Mandate ·
Audit) and a sidebar entry after Pattern; the top-bar entry is gone. View's header names and switches the portfolio and,
while a pilot exists, shows a "Matrix Pilot <STATUS>" badge on every tab linking to the Pilot tab – the AI books trades on
its own, unlike Solver and Pattern, which only propose. The status and controls (kill switch) sit next to the sub-tabs.
The Pilot Status page becomes a row on each portfolio's Lens card. Old `/pilot/…` and `/research…` URLs redirect.
**Consequences:** supersedes D-64's layout (its sub-tabs, currency box and rules stay); one place per page as D-47 asks;
"AI-managed experimental portfolio" is the Pilot hint in the sidebar and tab bar.

## D-66 Ledger: one Transactions list instead of Recorded, Executions and Orders (2026-11-15)
**Context:** the Ledger had five sub-tabs. Recorded (only what was typed in with Record transaction) was always empty
for the owner, whose trades all came from confirmed proposals or Matrix Pilot; Executions held those trades; Orders
repeated them as the intermediate step. The owner found the panel hard to understand and asked for one list of what was
added to or taken from the portfolio, keeping Proposals and Cash. **Decision:** Ledger has **Transactions · Proposals ·
Cash**. Transactions (`GET …/activity`, `PortfolioActivityService`, read only) lists every execution – by hand, from a
proposal or by Matrix Pilot, with its own fees and settlement – and every deposit, withdrawal, dividend and standalone fee
(starting cash included), once each, newest first, with its source; hand-booked cash events can be reversed there and a
reversal is labelled. Orders are not listed: their fills are the executions and a rejected order changed nothing; each
executed proposal shows its order outcome in Proposals (`…/orders?proposalId=`). **Consequences:** nothing stored or
booked changed; the journal, executions and orders endpoints stay; trade commissions are never a separate row.

## D-65 ML Optimization weights by rank by default and says when the model cannot choose (2026-11-15)
**Context:** the owner asked why ML Optimizations always came out equal-weighted. 20 of 22 runs used the form's default
"Equal weight", so the model chose which stocks were held but never how much; 5 of them also held as many stocks as the
universe had (top K ≥ stocks), so the result was exactly the equal-weight portfolio. **Decision:** the default weighting
of a request and of the form is rank-linear (an explicit choice of any method is unchanged; stored experiments keep
theirs). When top K is at least the number of stocks, the form warns before the run and the stored result carries a
warning (`ExperimentEngine`); the history and results name the weighting in plain words ("equal weights"). The
results' caution no longer calls a rank-weighted all-stock portfolio "equal-weight". **Consequences:** new ML
Optimizations differ from equal weight unless the user asks for it; comparisons with earlier experiments name both
weightings; no formula changed (F-ML-007 records the default).

## D-64 AI Probe becomes Pilot: a portfolio header and five sub-sections (2026-11-15)
**Context:** with the research assistant gone (D-63), AI Probe held only Matrix Pilot: a portfolio list and one long
control room. The owner asked to rename it "Pilot" and group the functions by similarity, then, reviewing two versions,
for Performance first, a portfolio's information shown at once (like View), the portfolio name on top in View's style
with the portfolio box and controls above the tab line, Mandate and Audit apart, a currency box on Performance as in
View's Overview, a list ("Pilot Status") that is information only and rightmost, and no title or label text above.
**Decision:** top bar **Pilot**; portfolio header (name, currency, status · box, controls); tabs (`PILOT_SECTIONS`)
Performance · Decisions · Mandate · Audit · Pilot Status. The first four show one portfolio
(`/pilot/:portfolioId/<section>`); without an id they open the current portfolio as View does (its own pilot first) – the
URL, header and box show which. Pilot Status (`/pilot/status`) has no links. The reporting currency converts the live
record and scorecard on the server (`?currency=`, performance service + `FxService`, dated rates; the response says
returns include currency moves); costs stay in the portfolio currency. "AI-managed experimental portfolio" stays in the
Pilot hint (top bar). `/research…` URLs redirect. **Consequences:** the kill switch never moves out of reach; the selected
cycle belongs to Decisions only; Arena's "Open Pilot" leads to Performance; the e2e journey walks all five.

## D-63 The research assistant is removed; AI Probe is Matrix Pilot (2026-11-15)
**Context:** the owner is reworking the AI Probe experience and wanted the research assistant (AI Probe › Research
assistant, D-21–D-24) removed completely before the redesign. **Decision:** its code (`Application/Research`,
`ResearchController`, the research page and tests) and its tables (`ResearchSessions`, `ResearchEvents`, migration
`RemoveResearchAssistant`, backed up first) are gone. What other features use stays: the language-model providers and
settings (Matrix Pilot), `NarrativeValidator` and `InterpretationSection` (now in `Application/Pilot`), optimization runs
that the assistant once saved (ordinary Math Optimizations) and their audit entries (`research.run_saved`). AI Probe opens
Matrix Pilot directly; `/research` and old session links redirect to `/research/pilot`. **Consequences:** Matrix Pilot is
the only part of Matrix that calls a language model; the rule "the model never produces numbers, weights or decisions"
now has no other user than D-60's exception, and the threat model covers Matrix Pilot only.

## D-62 The logo thinks: a cube of balls that tumbles while the app works (2026-11-14)
**Context:** the owner wanted a logo like a puzzle cube that turns while the app thinks, as if being solved. A coloured
sticker cube looked too much like the commercial puzzle (whose six-colour look is protected trade dress), and a
one-colour ball cube seen from its corner read as a flat hexagon; on example pages the owner chose a round ball that
tumbles. **Decision:** the mark stays the 3 × 3 grid of dots (D-58's shape and favicon), now the front of a 3 × 3 × 3 cube
of 27 equal balls in one colour (`lib/cube.ts`). It is the thinking indicator: while any `MatrixLoader` or `WorkingPanel`
is on screen it opens into a round ball like the start-up globe (outer balls on a sphere, far side fainter) and tumbles
over two axes while its layers twist; when the work ends it untwists, rests on a quarter turn and closes into the grid
(`lib/thinking-mark.ts`). On arrival it thinks once briefly. Loaders show the same small tumbling ball. Reduced motion:
no movement. Supersedes D-59 (the dot wave, and that the logo does not move while the app works) and D-58's fly-in.
**Consequences:** one shared animation-frame loop (`lib/cube-animator.ts`) with a work register; it stops when every mark
rests; frames are attributes, never React state. `MatrixLoader`/`WorkingPanel` keep their props, so no call site changed.

## D-61 Matrix Pilot: rules first, fit until it fits, and an unconstrained portfolio for comparison (2026-11-13)
**Context:** in the first real cycle (Gemini 3.5 Flash) the model proposed 98 % in US stocks against a 70 % US cap, kept it
after the reviewer named the breach, and was blocked – it had no way to test a portfolio against the rules before
deciding, and a blocked decision had no second chance. The owner asked that the AI read the restrictions first, then the
market, fit the portfolio to every rule – going back until it fits – and, in parallel, build a portfolio of its own idea
without any restriction, justify it, and compare the two. **Decision:** stages RULES (restate the mandate before any market
data) → RESEARCH (with `check_allocation`, the same validator as the final check) → CONSTRUCT → FIT (breaches go back to the
model with proposed and allowed values, at most 5 revisions; a HOLD that keeps a breaching portfolio is a breach) →
CRITIQUE → FINALIZE (→ FIT) → VALIDATE (final, independent; BLOCKED if still breaking) → UNCONSTRAINED (any listing, any
weight, long-only, justified, never traded) → COMPARE (platform figures for both, model text validated). This replaces
D-60's "no second chance"; the measurement stays honest because the first proposal, every breach and revision are
journaled and counted (fitted first time / revisions / blocked). **Consequences:** more model calls per cycle (about 6–20);
migration `MatrixPilotFitAndShadow` (initial decision, revisions, unconstrained portfolio, comparison); the scorecard
compares the mandate targets with the unconstrained portfolio as hypothetical fixed-weight holdings (F-PILOT-005).

## D-60 Matrix Pilot: a language model decides a paper portfolio, the platform controls it (2026-11-13)
**Context:** the owner asked for an AI portfolio manager that controls a portfolio end to end – choosing securities,
weights and rebalancing – to find out whether an AI can actually manage a portfolio with professional infrastructure.
Until now the rule was that the language model never produces numbers, weights or decisions (D-21). **Decision:** one
exception, scoped tightly: in Matrix Pilot (AI Probe › Matrix Pilot) the model is the decision-maker of one paper
portfolio per pilot. It may use only READ, ANALYZE and SIMULATE tools over real services; every number it sees comes from
the platform; its structured decision passes an independent validator and the owner's versioned mandate before the
existing proposal and ledger book it (simulated). Fail closed: any model, data or system failure ends the cycle without
a trade. One cycle per period (unique key), a lease per portfolio, kill switch and confirmed activation/resume by the
owner only, a journal of every step, no hidden reasoning stored, news/description text never sent to the model, forward-
only live record from the activation baseline (no backtest of the pilot – a model may know past outcomes). The pilot can
use its own provider/model (`MatrixPilot:Provider`/`Model`), recorded on every cycle. Cycles run on their own queue and
worker. The research assistant keeps D-21 unchanged. **Consequences:** docs/matrix-pilot.md; five tables (migration
`MatrixPilot`); background jobs can act for a stored owner (`BackgroundActor`, never inside a request) so owner-scoped
services need no bypass; `TradingService.PreviewAsync`/`CreateForTargetsAsync` and `OptimizationService.EvaluateAsync(asOf)`
are shared with the pilot. Without a configured model the pilot cannot be switched on; it never falls back to fixed rules.

## D-59 The app thinks with a dot wave, not with the logo (2026-11-11)
**Context:** the owner did not want the logo to move while the app works or to stand in for loading indicators; the logo
belongs in the top-left corner. **Decision:** work in progress (`MatrixLoader` in buttons, `WorkingPanel` for downloads,
training, backtests) shows the dot wave – a 3 × 3 grid of dots with a soft wave of light sweeping across it diagonally,
in pure CSS (`.dot-wave`), in the text colour (the panel's in `--mark-ink`); with reduced motion a fixed pattern. Its
dots are the mark's (D-58): the mark is the dot wave at rest. Never a spinner. The logo does not move while the app works, and the running-work registry that animated it is gone.
**Consequences:** `MatrixLoader` and `WorkingPanel` keep their names and props, so every place that shows work is
unchanged; the Settings skin preview no longer shows the logo.

## D-58 The mark: a 3 × 3 grid of dots, the thinking dots at rest (2026-11-11)
**Context:** the owner explored a new logo on the logo canvas – the Qarluq tamga in a hexagon, as fine halftone dots –
and then chose the simplest form: the thinking animation's 3 × 3 dots themselves (concept A). **Decision:** the mark is a
3 × 3 grid of equal round dots (`lib/logo-dots.ts`); the dot wave (`MatrixLoader`, D-59) uses exactly these dots, so
logo and loader are one family. No frame and no gold: the dots stand on the app's background, coloured by `--mark-ink` –
the skin's brand colour on light surfaces (navy, blue, teal, bronze …), the light text colour on dark ones (dark mode,
the Navy & Gold and Midnight sidebars). The mark appears in the app's top-left corner only (`MatrixWordmark`) and on the
landing pages (sign-in and the Enter intro), white above the name. Wherever it appears its nine dots fly in once
(`lib/logo-motion.ts`, `useLogoIntro`) – each on its own axis (straight across or up/down), side, start and speed,
landing with a small pop – then it stays still: no glow, no movement while the app works. Replaces D-49's M and its surf
animation. **Consequences:** `public/favicon.svg` is the grid without a frame too – navy dots on light tab bars, white on dark
ones (a `prefers-color-scheme` rule inside the SVG; owner, 2026-11-11) – checked by `logo-dots.test.ts`.

## D-57 Administrators reset forgotten passwords with a one-time password (2026-11-11)
**Context:** the sign-in page had no "Forgot password?": the app sends no e-mail, and a user who forgot the password
could only get a new, empty account. **Decision:** an administrator resets the password; the server generates a
one-time password, shows it to the administrator once, lifts a lockout and ends the user's sessions, and flags the
account (`CredentialResetPending`) so that it can only choose a new password until it has done so – enforced on every
request by `ApprovedAccountHandler`, not just by the frontend. The administrator hands the value over outside the app.
The sign-in page explains the route. Self-service reset by e-mail stays possible later and would need an e-mail
provider (owner chose this option, 2026-11-11). **Consequences:** a new column `AspNetUsers.CredentialResetPending`
(migration `AdminPasswordReset`, default false, existing accounts unaffected); names avoid "password" in members, as
CodeQL treats such values as secrets (see `AuditActions.SignInDetailsChanged`).

## D-56 Matrix's own globe plays at start (2026-11-10, look revised 2026-11-11)
**Context:** the owner wanted a start-up globe for the sign-in page and the first visit of a session. **Decision:** draw it
ourselves on a Canvas 2D from data the app already has – land dots from the Natural Earth outlines of the background map,
arcs between the exchanges of the catalogue's markets – always dark, in Matrix's own design: a lit, glassy sphere whose
dots fly in and settle, radial spikes fringing its outline, gold packets (the brand accent) running along the arcs, an
exchange named when an arc lands on it, city markers as small dot matrices like the logo, an orbit ring with two gold
satellites, a slight tilt towards the pointer and a soft bloom pass. No third-party artwork, footage or code. Signed-out
users sign in on it (the sign-in page is the globe screen); signed-in users see it once per browser session, turning
until they choose Enter (no time limit), switchable off per browser; a still frame with reduced motion (owner's choices,
2026-11-10). No new dependency. **Consequences:** about 14,600 dots (land and a faint sea grid) are computed once (about
70 ms) and drawn each frame only while the globe shows; the bloom pass needs canvas filters (skipped in older Safari);
automated browsers skip the Enter intro unless `?intro=1`.

## D-55 Central-bank rate decisions are read from the banks' own release titles (2026-11-10)
**Context:** the keyword rules (version 2) recognised a rate decision only in made-up headlines; the real releases ("Monetary
policy decisions", "Federal Reserve issues FOMC statement", "Bank Rate increased to 4% …", "Statement on Monetary Policy")
became other releases or policy statements, so no story was a rate decision and none reached My Watchlist or portfolio
news. **Decision:** rules version 3 reads the event type from each bank's decision-release title, like SEC forms – whole
titles, only from that bank's official feed – before the keyword rules; stored articles are reclassified by the scheduled
run (D-53). **Consequences:** a renamed release title is missed until the list is updated (new version); decisions only
announced in another release (e.g. an unscheduled statement under a different title) stay unrecognised.

## D-54 Stories link to indexes, rates, currencies, commodities and institutions from a reviewed list (2026-11-10)
**Context:** stories could link only to catalogue listings; most market tags (^GSPC 49 articles, CL=F 47, ^IXIC, ^DJI,
GC=F, currency pairs, yields) and every central-bank item stayed unlinked, and rate decisions reached personal feeds
through the story's region. **Decision:** a reviewed list of entities in code (`NewsEntities`, versioned) instead of every
tag a provider delivers (owner's choice, 2026-11-10); links only from the provider's tag or the official source, never
headline text; personal rate-decision feeds use the central-bank link; simulated items are never linked to real
institutions. **Consequences:** unknown tags stay unlinked until the list is extended (new version, relinked by the
scheduled run); articles stored before 2026-11-08 get source links only; simulated rate decisions no longer appear in
My Watchlist or portfolio news on the test stack.

## D-53 Classifications keep their history; old articles are reclassified (2026-11-10)
**Context:** an article was classified once when stored and overwritten by nothing; 1,470 of 2,369 stored articles were
still on rules version 1 (no event type, no market area), so Market-wide and the event-type filters missed them, and a
future rules change could not be traced. **Decision:** an append-only history row per article and rules version
(`NewsArticleClassifications`); one pure function classifies at ingest and on reclassification; the scheduled run
reclassifies older versions from stored inputs and records what was missing (provider tags before 2026-11-08); stories
follow their lead report without regrouping. The history is shown to every user who can see the story (owner's choice,
2026-11-10: it shows our rules, not provider names), and the old articles are reclassified now rather than left to age
out (owner's choice). **Consequences:** version 1 stories get event types and market areas, so some change feed or
attention level; their scope is less precise than for articles with stored tags, as noted on each row.

## D-52 Wire feeds are separate queries over stories; others' interests stay hidden (2026-11-08)
**Context:** the five Wire tabs were one article query with a label. Shared storage meant news fetched for one user's
watched stock appeared in everyone's Latest and Company News. The owner's answer on visibility is still open.
**Decision:** a story layer groups reports of one event; each tab is its own endpoint with written inclusion,
exclusion and order (financial-news.md › Wire feeds), tested on one fixed data set. By default a story is shown only
when it has no listing or one of its listings is curated, an index or benchmark, or the viewer's own
(`News:Feeds:HideOthersInterests`; owner confirmed "keep hidden", 2026-11-08). No cache: personal feeds are computed per
request. Market stories tagged with two or more market instruments get +1 attention so fresh ones reach Latest
(owner's choice among keep / +1 broad / +1 all, 2026-11-08; story rules version 2). **Consequences:** until a curated
list exists, company news in Latest and Company News is limited to the viewer's own listings; flipping the setting shows
everything fetched.

## D-51 Wire gets its own sources, fetched on a schedule (2026-11-08)
**Context:** Latest, My Watchlist and Company News showed the same stories: the only company-news source was asked
only about the viewer's watched stocks, and Market-wide had no source. The owner chose four additions (official
statistics, SEC EDGAR, Yahoo for more companies and for market instruments) and a plan document first.
**Decision:** a background schedule fetches all feeds and the companies held or watched by anyone plus a curated list,
independent of page views; providers declare which listings they support; classification gets a stored rule version.
BLS (403 to automated clients) and Japan's statistics bureau (no feed) are left out; SEC requests carry the operator's
contact or are not made. **Consequences:** more outbound requests to Yahoo's unofficial endpoint (16 market queries per
30 min, each scheduled company every 2 h); company news of other users' stocks is stored (shared) – the Company News
feed must not show it outside the curated set (plan PR 2), or it would reveal what others watch.

## D-50 Türkiye from an older Wikipedia list; the BIST 30 as a benchmark only (2026-11-03)
**Context:** the owner asked for Türkiye (BIST 100 and BIST 30). D-42 had left it out for lack of a Wikipedia constituent
table. The only one found is on Turkish Wikipedia (96 tickers, section last changed 2025-08-21); no language lists the BIST
30; Borsa İstanbul's own lists are current but not under a free licence.
**Decision (owner's choice):** the BIST 100 comes from the pinned Turkish Wikipedia revision, labelled as the members of
August 2025, every symbol checked with the provider; the BIST 30 is offered only as a benchmark (`XU030.IS`), not as a
stock filter. **Consequences:** the BIST 100 list ages faster than the others (quarterly rebalancing since August 2025 is
not reflected) – an administrator can upload a newer member list; four renames/typos are mapped in `TICKER_CHANGES`.

## D-49 Name "Matrix"; a glowing M that moves only while the app calculates (2026-11-01)
**Context:** the 4×4 correlation-matrix mark read as a generic grid; the owner wanted a new logo, a "thinking" state, and
the shorter name. Candidates were rendered on a design canvas (nine marks, six variations, densities 11/15/22, eight
animations) before anything was built.
**Decision:** the app is called **Matrix** (was MatrixView). The mark is variation 3c on an 11 × 11 grid: an M through the
dot matrix, each dot glowing by its distance to the strokes, the diagonals in the accent colour (gold), on the graded brand
tile (`lib/logo-dots.ts`; the favicon is generated from it and checked by a test). While the app calculates, the dots move:
rolling surf with peeling crests and foam, stones dropped into the water, up to four tornadoes and a 20-second twinkle,
all random so it never repeats (`lib/logo-motion.ts`), at 20 frames per second. Otherwise every mark is still.
"Calculating" means a work indicator is on screen: `MatrixLoader` (buttons, inline) and `WorkingPanel` (background jobs)
register themselves (`useWorkInProgress`), and the shell's logo moves while any is registered. One shared ticker
(`lib/logo-animator.ts`) updates all moving marks by setting attributes – never React state – and stops when nothing
moves, the tab is hidden or a mark is scrolled away; with reduced motion it never runs and the mark pulses gently.
**Consequences:** the motion is computed in about 0.3 ms per frame (≈ 0.5 % of one core at 20 fps, measured in Node on
the owner's Mac; drawing comes on top and was not measured); nothing runs while idle. At 12–16 px the M is a soft shape.
The top bar's portfolio-workspace entry (D-47) was renamed from "Matrix" to **View** the same day, so it no longer
shares the app's name (sidebar: "View sections").

## D-48 Long lists are searchable and paged; big matrices pan, open in full screen and render a window (2026-10-29)
**Context:** on Solver and Pattern the equity universe, the allocation and the predictions were plain lists; universes
reach 228 stocks, the universe list loaded at most 200 names, and the 228 × 228 correlation matrix grew the page and took
5.9 s to open as one block of ~52,000 cells.
**Decision:** every list that grows with the data uses the shared `SearchableTable` (search, count/breakdown, sort,
`RangePager`, fixed header); the correlation matrix sits in a `PannableArea` (scroll bars, mouse drag) with pinned labels,
renders only the cells in view (`lib/matrix-window.ts`) and has a Full screen view. Names for many stocks come in
200-symbol requests (`useStocksBySymbols`).
**Consequences:** the same list everywhere (Atlas, Solver, Pattern); the matrix cells are drawn for sighted users only –
its values stay available in the card's data-table view; the rule lives in the `platform-architecture` skill.

## D-47 Branded navigation labels with plain-name tips (2026-10-27)
**Context:** the owner wanted the sidebar and the portfolio tabs to sound like MatrixView rather than generic labels.
**Decision:** one shared set of names (`SECTION_NAMES` in `lib/navigation.ts`): sidebar Lens (portfolios) · Forge (new
portfolio) · Solver (Math Optimization) · Pattern (ML Optimization) · Trace (history) · Rewind (backtesting) · Arena
(comparison); portfolio tabs Core (overview) · Solver · Pattern · Trace · Rewind · Arena · Ledger (transactions). Names
that suggest prediction or profit (Oracle, Alpha, Edge), "Neural" (most models are not networks) and "Pulse" (sounds
live) were rejected. Each entry carries its plain name as a tooltip (`NavHint`, 500 ms delay) and `aria-description`;
page titles, explanatory text and docs keep the plain names. Ledger's sub-tabs stay plain (Recorded, Proposals,
Executions, Orders, Cash – formerly "Cash ledger"). The top bar follows: Matrix (formerly Viewer; the sidebar is "Matrix
sections") · AI Probe (AI research – "AI" stays visible so users know a language model is involved) · Wire (news) · Radar
(watchlist) · Atlas (market data) · Codex (strategy guide) · Lexicon (glossary) · Settings (plain, a utility). Rejected:
Oracle/Analyst (prediction or advice), Signals (trading signals), Playbook (trading tactics), Copilot (trademark),
Pulse/Live (prices are never live). The administration area stays plain. **Consequences:** a page no longer has
the same name as its tab, so the hidden titles of D-46 now name the plain term; "My portfolios" on Lens is visible again
(with its create button on its row; the totals' currency moved into their heading line); tests address links by the new names.
Buttons follow the same rule: a section's main action echoes its tab (Forge portfolio · Solve · Learn patterns · Rewind ·
Face off, while running Forging…/Solving…/Learning…/Rewinding…/Matching…) and links to a section say "Open <tab>" /
"Back to Lens". Everything with consequences stays literal: money and bookings (Record transaction, Create trade
proposal, Confirm simulated execution, Reverse, Rebalance), deletion and archiving, price and data actions (Refresh
prices, Download and continue), account and admin actions, everyday controls (Cancel, Save, Close, …) and the
unbranded top-bar areas. No verb that suggests winning or prediction.

## D-46 Short navigation labels; MatrixView without tagline (2026-10-27)
**Context:** the owner found the navigation long and every page repeating its tab name as a large title. **Decision:**
top bar "Viewer"; sidebar View · New · Math · ML · History · Backtesting · Comparison; portfolio tabs Overview · Math · ML ·
History · Backtesting · Comparison · Transactions (the portfolio's run list is "History" like its sidebar entry). A title
that repeats the entry right above it is screen-reader only (`PageHeader titleHidden`), as is "My portfolios" on View;
the workspace header lost its "My portfolios" link. The app is "MatrixView" (no tagline). Explanatory text keeps
"Math Optimization" / "ML Optimization". **Consequences:** shorter navigation; tests address links with `exact: true`.

## D-45 Holdings on the Overview; portfolios in another currency include the currency effect (2026-10-26)
**Context:** the Overview and the Holdings tab showed the same value cards; on My portfolios the currency box converted only
the total, and converted net contributions at today's rate, so profit/loss in another currency was just the native P&L ×
today's rate. **Decision:** the Holdings tab is merged into the Overview (cost basis, currency exposure, positions table and
reporting currency added once; old URLs redirect); the Overview's efficient frontier was removed (it stays on each run).
In another currency every portfolio card is converted on the server (`PortfolioSummaryDto.InCurrency`): today's value like
the Holdings reporting view, every deposit and withdrawal at the rate of its own date (as the performance view does), and
the total is the sum of the cards. **Consequences:** profit/loss differs by currency when exchange rates moved since the
money came in; a missing rate leaves that figure empty with the reason.

## D-44 One common window for large universes; whole-selection price check (2026-10-25)
**Context:** a Math Optimization of 2,158 stocks from 35 markets failed with "Only 30 aligned daily returns": returns use
only the dates every stock traded, so one recent listing or one stock whose prices stopped in August cut the window of
all ~1,000 stocks with history to 30 days. The Selection box had not offered the download because it checked only the
first 200 selected stocks, and the pre-run data check refused selections above 151 symbols (it is advice only, so the run
went ahead). **Decision:** `CommonWindow.Choose` leaves out – never fills in – stocks whose prices end more than 10 days
before the latest stock's, then the fewest most recent listings until the common window has at least half the look-back
(binary search; never fewer than 61 dates); every exclusion is reported in the diagnostics. A Math Optimization accepts at
most 500 stocks (more parameters than a few years of returns can estimate; ~40 s solve at 500). The Selection box counts
stored prices of the whole selection (`POST /api/v1/stocks/history-coverage`, up to 3,000 symbols, one grouped query) and
the data check accepts 501 symbols. **Consequences:** a mixed-history universe optimizes on its long-history stocks
instead of failing; recent listings need their own, smaller universe.

## D-43 Large optimizations in seconds (2026-10-25)
**Context:** an optimization of ~230 stocks from 24 currencies took ~2 minutes, timed out (504) and reported that the
maximum-return solver did not converge. **Decision:** the maximum expected return – a linear program – is solved exactly
by the greedy rule when only bounds and (disjoint) sector caps apply; ADMM remains for turnover-constrained problems.
The ADMM solver checks termination every 5 iterations (like OSQP), tries the active-set polish every 50 iterations once
residuals are below 1e-3 (accepted only at the strict tolerance) and accepts warm starts. Efficient-frontier points are
display-only: warm-started from the previous point, 1e-7 tolerance before polish, at most 1,500 iterations (a point that
does not converge is left out), and the last point is the maximum-return portfolio itself. **Consequences:** 230-stock
runs take ~10 s; weights are unchanged within solver tolerance (all optimizer tests pass); a frontier may show 28 of 30
points for very large universes. Price downloads: Yahoo client at ≤ 8 requests/s with 8 in flight; stored prices are
released from the DbContext after each symbol (≈ 0.18 s per five-year symbol). The stock list has no per-row Refresh
button any more ("Refresh prices" for the page; one stock in its detail panel).

## D-42 Faster price downloads; a stock chooser for 2,000+ instruments (2026-10-25)
**Context:** with 35 markets, downloading history felt very slow (≈1.4 s per stock) and two recent listings failed; the
stock list (36 markets in one column, 44 pages of 50) became hard to navigate. **Decision:** the provider throttle spaces
request *starts* and allows several in flight (Yahoo: 250 ms, 4 – at most 4 requests/s, still a polite fixed ceiling;
quota-limited Alpha Vantage keeps one request at a time with the pause after the answer); a sync job downloads ahead in
parallel but stores sequentially in job order (one DbContext, unchanged logs and progress) and fetches quotes in batches
afterwards; Yahoo's "Data doesn't exist" for a period without trading days is an empty period. The chooser groups
markets by region (folding; a region is a filter – the API accepts several countries), shows every active filter as a
removable chip, adds "Selected only" and a pager with rows per page, position and first/last. **Consequences:** ≈4× faster
downloads (0.36 s per stock incl. five years of prices; the remaining time is the request ceiling); a quote that fails
after a download no longer fails the stock's history.
Follow-up: the selection shows a download's progress (matrix loader, stocks done of total, last stock, failures) and a
summary that stays until closed; more than 50 missing stocks are queued as several jobs. Selection and paging controls
appear above and below the list; the price column follows the company. Work in progress (downloads, optimizations, ML
training, backtests, comparisons, research) shows the logo's matrix with its 16 dots lighting up in turn
(`MatrixLoader`, 1.28 s per sweep; with reduced motion all dots pulse slowly) instead of a spinner – the previous spinner
also never showed while an optimization, backtest or comparison was starting (an operator-precedence slip, fixed).

## D-41 Twenty more markets (2026-10-25)
**Context:** the owner asked for twenty more markets with every existing feature. **Decision:** Norway (OBX), Finland
(OMX Helsinki 25), Belgium (BEL 20), Portugal (PSI), Ireland (ISEQ 20), Austria (ATX), Poland (WIG20), Hungary (BUX),
Greece (FTSE/Athex Large Cap), Iceland (OMX Iceland 15), Israel (TA-35), South Korea (KOSPI 200), China (SSE 50),
Malaysia (FTSE Bursa Malaysia KLCI), Thailand (SET50), Brazil (Ibovespa), Indonesia (LQ45), Mexico (S&P/BMV IPC), South
Africa (FTSE/JSE Top 40) and New Zealand (S&P/NZX 50): 791 stocks from pinned Wikipedia revisions plus 14 curated index
ETFs, each symbol, currency and benchmark checked against the price provider. Selection rule: an ECB reference rate for
the currency (FX conversion is never approximated), a Wikipedia constituent table and provider prices – the Philippines
failed the last (no provider data) and was replaced by Brazil; Turkey, the Czech Republic and Romania lack a usable
table. Renames since the pinned revision map to today's symbol and delisted members are dropped with a printed reason,
instead of keeping instruments that never get a price. Markets without index history at the provider get an index ETF
as benchmark (Poland, Thailand) or none (Hungary, Iceland) – never another market's index. Venues, sessions,
research-brief markets, map cities and region frames follow the existing patterns; every feature (catalogue, prices,
FX, portfolios, optimizations, backtests, comparisons, watchlist, news, research, map) works through the venue suffix,
so no feature needed market-specific code. **Consequences:** the catalogue roughly doubles (≈2,150 instruments); the
login quote refresh requests ≈2,200 symbols (≈70 s with Yahoo); constituent lists are as current as their Wikipedia
revisions (documented in market-data.md and limitations.md).

## D-40 Portfolios Overview cleanup; active portfolios can be deleted (2026-10-25)
**Context:** the owner asked for a calmer, more professional interface: every page title carried a sentence of explanation,
the portfolio cards had six buttons and different heights, and the converter repeated its rate basis twice. Deleting
required archiving first. **Decision:** the sidebar entry is **Portfolios Overview**; cards share one height (two
description lines reserved, `auto-rows-fr`) and offer Open, Refresh prices (`POST /portfolios/{id}/quotes/refresh`, open
positions only, cache window reused) and Delete (confirmation dialog, active or archived – replaces "archive before delete"
from D-32). What a page is for moves into an (i) tip beside the title (`PageHeader info`); visible
subtitles are kept for facts about the shown data and required caveats (in-sample estimates on Optimization history). The
converter's rate basis is in its title tip; the result line still names the rate's date. **Consequences:** one confirmed action
removes every record of the portfolio – holdings, ledger, transactions, proposals, Math and ML Optimizations (with model
artifacts), backtests, comparisons and research sessions (owner's request, 2026-10-25); shared instruments, prices, quotes
and FX rates are never touched. Refused (409) while one of its optimizations, backtests or comparisons is queued or running. The
portfolio Overview follows the same idea: its key figures form one story in three titled rows (`MetricGroup`: Value →
Performance → [portfolio vs benchmark and allocation] → Risk, basis in each row's tip, covered dates beside the title), charts follow, and every data note of the page
is collected at the end (Holdings likewise). Math and ML Optimization: the form starts with the equity universe as a list
(searchable and paged since D-48; name, remove, "Browse stocks" → Choose stocks page), no Configuration header; the results start with **Investable value**
(the portfolio's total value today) and Holdings · cash before expected return. **Optimization history** (formerly Run
history) sits above the form on both pages; choosing a run scrolls its results into view. Math Optimization adds views of
the stored run (`lib/run-charts.ts`, no new estimates): weight vs equal weight, weight by sector, expected return and
volatility per stock (in-sample) and the in-sample drawdown next to the in-sample cumulative return. The allocation table sits between the donut and the two weight charts.
Both pages: the trade proposal sits right under the key figures; the page ends with ONE folded box "What your result
means" (`StrategyInsights` with `sections`): the interpretation first – statements grouped into one paragraph per kind,
named in plain text ("Calculated from the data", "Estimates", "What it means", "Keep in mind") instead of badges, so every
statement stays labelled – then **Inputs & methodology** (how the run was set up and computed; ML: disclaimer, setup,
model versions, eligibility) and **Data notes** (only data problems; left out when there are none). The strategy comparison
uses the same paragraphs. ML Explainability has one folded box for the model's features and the per-prediction drivers
(`lib/ml-features.ts`: meaning, how to read it, why a model may use it – labelled a hypothesis – plus the catalogue formula);
a unit test keeps it in sync with `FeatureCatalog.cs`. The workspace header keeps only name, currency, badges, description and
actions; its figures live in the Value row and the valuation date beside the Value title, above the Holdings card. The Holdings
tab follows the Overview (before Math and ML Optimization); its currency exposure, search, sector filter and table use the
same 82 % card surface as its key figures.
Transactions is the last tab; its Executions, Orders and Cash (formerly Cash ledger) sub-tabs sit on the same card as Recorded. Optimization
runs: no pages – the latest runs scroll inside each list (about ten visible) with search and filters. Backtest: no
"Hypothetical results" banner (the caveat is in the title tip and in each result's folded "Data notes & methodology" box,
together with the data notes, the simulated settings and the methodology); the optimization is picked from an inline list
of all the portfolio's optimizations instead of a window; the custom-strategy form was removed – a backtest is always of a
stored optimization, so its settings are the ones that were optimized, compared and proposed (the API endpoint for ad-hoc
settings stays for scripts and tests). The duplicate settings line under a backtest's name was removed.
No decorative icons (the owner found them childish): buttons, navigation, badges, alerts, empty states and toasts are
text only; icon-only controls became text buttons (Table/Chart, Swap, Watch, Refresh, Show, More, theme name). Icons remain
only where they are the control itself: fold arrows, sort arrows, pager arrows, close/remove ×, the phone menu, loading
spinners and the delete bin. Explanations (`InfoTip`) have no ⓘ either: the title or label they explain is the trigger (hover or
keyboard focus), with no underline or other mark; where no label fits, a small "About" text is. Math and ML Optimizations can be deleted from the Optimization runs tab (bin + confirmation).
Navigation: the sidebar's group headings (Portfolios, Optimize, Test & compare) were dropped – spacing separates the
groups; the top bar and sidebar use Sora as well (chosen by the owner from nine rendered
options after Space Grotesk was rejected), and sidebar entries magnify like a
dock as the pointer approaches (up to 1.2×, the selected entry stays at 1.2×; off with reduced motion); the top-bar entries
do the same along the row (up to 1.14×). The currency
converter shows amount, from, swap, to and the converted amount in one line, with the rate used beneath it. On phones the
header keeps Selection and Account only (map and theme are on larger screens and under Account › Appearance).
Logo: a 4×4 correlation matrix with a gold diagonal (the risk model at the core of the optimizer), chosen by the owner
from nine rendered concepts; it replaces the "A over three bars" mark in the sidebar, sign-in pages, settings and favicon.
Name: the product is renamed **MatrixView** (the owner's spelling; after the covariance matrix and the logo); the wordmark reads
"MatrixView" only, the page title is "MatrixView - Portfolio Viewer", and the tagline "Portfolio Viewer" replaces the AMIR acronym.
The header shows the user's name without the role. Currency converter: the rate list and the chart follow the From box
(list = rates per one From unit, chart = To per From; clicking a row makes it To; To never equals From and falls back to
the first listed currency, so the chart is drawn without a click); the separate base and chart selectors
and the line under the calculator are gone – the rate used and its date stay in the result's tooltip, as every rate must
keep its date. The sidebar has no headings at all
("Optimizer workspace" and "Administration" removed); a rule separates the administration entries.

## D-39 Typography and readability over the map (2026-10-24)
**Context:** text placed directly on the background map (e.g. the market list of Portfolio Creation) became hard to read
where dots or highlighted countries ran through it, and the interface used one generic sans-serif. **Decision:** a
two-family type system served from the app (the CSP allows fonts from 'self' only): Sora (OFL, variable – a wide, confident
modern sans, chosen by the owner from seven rendered options after Cormorant Garamond and Source Serif 4 were rejected) as
display face for the wordmark (spaced capitals), page titles, portfolio names and section headings (`.heading-display`,
weight 600, −0.03 em); Geist stays for body text, labels, tables and all figures. Readability: the content column has a 70 % veil in the
page colour (no blur – it would be recomputed on every camera frame), text on it gets a soft halo, dense text next to the
map sits on a near-solid panel (`.map-surface`), cards stay 82 % opaque. **Consequences:** the map shows fully only behind
the header and at the page edges and faintly behind content; one more font file (Latin subset; other scripts load only when such characters appear).

## D-38 Background map: coloured countries and a camera that frames the selected markets (2026-10-24)
**Context:** the dotted map of D-37 looked washed out in the light theme and always showed the whole world, so selecting
stocks changed little. **Decision:** keep the hand-built SVG map (no map library, no tiles, no new dependency) but draw
Natural Earth 1:50m country shapes (simplified) as a fine dot grid without borders, with a cool palette per theme (map tokens in
`index.css`); the dot spacing follows the target zoom, so dots keep their size on screen and coastlines their detail. Markets come from the
canonical symbol (the server's `Markets.ForSymbol` convention, mirrored in `lib/markets.ts` and cached); unknown suffixes are
recorded, never guessed. The map shows the *listing exchange*, not the headquarters or revenue footprint (the catalogue does
not record those). The camera frames a fixed region per market (Europe for any European listing, the contiguous US, Japan,
…), the union for several markets, and the world for none; zoom 1–5, 10 % padding. It is one CSS transform with a native
transition (450–1400 ms by distance), applied imperatively after a 220 ms pause that combines rapid selections; a newer
target retargets a running move; reduced motion → no animation. Exchange markers are HTML elements moved with the same
transition, so they keep their size. Manual choices ("World view", one market) in the header control last until the
selection changes. Cards in the content area are 82 % opaque so the map and its moves show through (no backdrop blur – it would be
recomputed every frame). **Consequences:** a 269 KB (≈100 KB compressed) geometry chunk loaded after the page; the map has
one copy of the world (all supported
exchanges lie between −125° and 155°, so no frame crosses the antimeridian).

## D-37 Ten more markets; one Overview per portfolio; portfolio-scoped runs, backtests and comparisons; background map (2026-10-24)
**Context:** students asked for stocks and ETFs beyond the five markets; the portfolio workspace split its charts between
Overview and Performance (two cumulative-return charts and two allocation donuts), and "Optimization runs" left the
workspace for the global history. **Decision:** ten venues (CH, ES, IT, SE, DK, CA, AU, HK, IN, SG) chosen because
Wikipedia has a constituent table with tickers and the ECB publishes their currencies, so `FxService` converts them like
the earlier ones; one index benchmark each; small curated index-ETF universes per new market (checked against the price
provider, `type` column) instead of an unbounded ETF catalogue. Sectors where the source has none are assigned in the
builder and documented as approximate. Performance is merged into the Overview (each chart once, efficient frontier
directly under portfolio vs benchmark); Optimization runs, Backtest and Strategy comparison become tabs under
`/portfolios/:id/…` using the existing `portfolioId` list filters; inside a portfolio a custom backtest belongs to the
URL's portfolio (explicit, never the remembered one). A dotted world map (Natural Earth, public domain) is a decorative
background; it lights markets of the page and is hidden from assistive technology. **Consequences:** ~460 more
instruments (prices downloaded on demand as before); `/portfolios/:id/performance` and `/analytics` open the Overview;
the map is a 45 KB lazily loaded chunk.

## D-36 Optimizations belong to a portfolio; backtest and compare any of them (2026-10-24)
**Context:** the sidebar called the two optimization kinds "Optimize" and "Machine learning" in different groups;
backtests covered only hand-entered mean-variance settings, and a comparison was always one optimization run against one
ML experiment, without any portfolio relation (ML experiments were owner-scoped only). **Decision:** sidebar "Mathematical
Optimization" and "ML Optimization" next to each other before the history. An ML experiment records the portfolio it was
created for (explicit picker, its base currency); older experiments are linked explicitly by the owner, only to a
portfolio of the same currency – never inferred (two USD portfolios existed). A portfolio's optimizations are its
successful runs and linked experiments; a backtest can run any of them (`/backtests/from-strategy`; ML through
`BacktestEngine` with the ML decision rule), and a comparison takes any two of the same portfolio. Strategy settings are
frozen at submission. **Consequences:** additive nullable `PortfolioId` columns; the comparison request changed
(`portfolioId`, `strategyA`, `strategyB`); stored comparisons keep their old configuration and are read in the new shape;
custom backtests stay unlinked (no silent use of the remembered portfolio).

## D-35 Long FX histories: chunked background download; check rates only where they are used (2026-10-23)
**Context:** an ML experiment in USD with 8 years of prices excluded every EUR/GBP/JPY stock with 8 years of history
("749 of 2022 prices have no GBP→USD rate within four days"). Stored ECB rates started 2021-10-08; the API log showed the
one 8-year ECB request for GBP, JPY, USD timing out (10 s per attempt, 25 s per request) – the ECB answered that request in
17 s and single years in 2.6–20 s when measured directly. The fetch was cancelled with the request, so the history was never
stored, and the next run failed the same way. Independently, the experiment's benchmark (SPY) had prices only from
2021-10-13; the panel uses the benchmark's dates, so the 2018–2021 prices were never used, yet their missing rates excluded
the stocks. **Decision:** `FxDownloader` (singleton) downloads missing history in two-year chunks, newest-first backwards
and oldest-first forwards, storing each chunk as it arrives and only observations that continue the stored series (stored
rates of a currency stay one continuous range, so first/last date describe coverage); one download per provider, joined
by concurrent callers; it keeps running when a web request stops waiting (25 s), background jobs wait up to 5 min; ECB
attempt timeout 45 s. The ML loader restricts every series to the benchmark's stored span before conversion. The rule
itself is unchanged: rates at most 4 days old, never later rates, never filled; a stock with > 5 % unconvertible prices is
excluded – now with the cause (before the first stored rate / gaps / after the latest rate) and any download problem.
No Redis exists (D-33), so no cache could hide repaired rates. **Consequences:** a long history arrives with the first
analysis that needs it (or within minutes after an interactive request); experiments store a per-stock eligibility funnel
(`MlResultDocument.Eligibility`). Details in [currency.md](currency.md) and [machine-learning.md](machine-learning.md).

## D-34 Exchange rates: fetch the rate set, not single currencies; BGN history-only (2026-10-19)
**Context:** adding a currency in the converter took 6–7 s and up to 72 s in the development stack's logs: each added row
waited for a new board request that called the ECB inside the request (30 s attempt timeout, 3 retries); BGN (ECB series
ended 2025-12-31, Bulgaria in the euro since 2026-01-01) was "missing" forever and refetched with every other currency; a
range starting on a weekend was never "covered" and refetched hourly. **Decision:** the converter loads one board with every
currency per base; `FxService` fetches all published currencies for ranges ≤ 400 days in one request (0.2–1.2 s), per gap
otherwise, single-flight per provider, at most 25 s per request; coverage tolerates closures at the start; discontinued
currencies are provider metadata (`DiscontinuedCurrencies`) with history only, never a current rate, never EUR substituted.
Still no Redis (D-33): the bottleneck was provider calls inside requests, and PostgreSQL already stores the fetched rates.
**Consequences:** adding a currency makes no request (measured: row immediately; chart 6–21 ms, 0 ECB calls, vs. 2 ECB calls
per add before); the first board of a day costs one ECB request of ~1 s. Details in [currency.md](currency.md).

## D-33 Fix query shapes and blocking work before caching; no Redis (2026-10-19)
**Context:** a performance audit found every page waiting 2.4 s for the navigation's data status, news views blocked by
provider fetches (10 s) and per-stock queries (N+1). **Decision:** fix causes, not symptoms: one set-based query for
"instruments with prices" (`PriceQueryService.AssetIdsWithPricesAsync`; correlated `EXISTS` per instrument degraded to a
table scan per instrument), a compact `/market-data/summary` for the navigation, batched price queries with an
index-friendly LATERAL "latest N per asset" in Infrastructure (`IApplicationDbContext.LatestPricesPerAsset`), and
stored-articles-first news with a coalescing background refresher (`NewsRefreshWorker`, separate from the job queue so long
ML/backtest jobs cannot delay news). No Redis or other cache: one API instance, PostgreSQL already stores prices/news with
provenance, and every remaining read is 3–30 ms. A parallel efficient frontier was measured and reverted (median slower).
**Consequences:** measurements and how to repeat them in [performance.md](performance.md); revisit Redis together with
multi-instance deployment.

## D-32 Portfolios are independent workspaces addressed by URL (2026-10-17)
**Context:** the backend already kept portfolios per user, but the UI worked on one remembered portfolio, could show a run
of portfolio A under B, created portfolios only in Settings, had no manual transactions and deleted history in one step.
**Decision:** Overview lists all of the user's portfolios; each opens a workspace `/portfolios/:id/…` whose URL decides the
portfolio (remounted on switch); old URLs redirect. "Stock selection" became **Portfolio Creation** (details + universe +
review; nothing stored before Create). A typed, idempotent, append-only journal records buys, sells, deposits,
withdrawals, dividends and fees in time order; cash events are corrected by reversals, trades by opposite trades.
Portfolios were archived before they could be deleted (dropped in D-40). History is not snapshotted but rebuilt from ledger + stored prices
(deterministic, nothing redundant); deposits/withdrawals are external flows in the time-weighted return. Research sessions
may carry an owner-checked portfolio context. **Consequences:** additive migration only; no back-dated imports, no trade
reversal, no money-weighted or combined return; backtests/ML/comparisons stay per user. Details: [portfolios.md](portfolios.md).

## D-31 Primary areas in a top bar, Optimizer sections and administration in the sidebar (2026-10-17)
**Context:** the single sidebar mixed research tools, optimizer tools, data and settings. **Decision:** the header's second
row is the primary navigation, in this order: Optimizer, AI Research, Financial News, Watchlist, Market Data,
Strategy Guide, Glossary, Settings (the two learning pages moved up from the sidebar's Learn group the same day).
The left sidebar (a menu sheet below 1024 px) holds the Optimizer workspace – Workspace (overview, stock selection),
Optimize (optimize, history incl. reality checks), Test & compare (backtest, strategy comparison, machine learning),
Paper portfolio – and, for administrators only, the unchanged Administration group with Admin settings. One typed
model (`lib/navigation.ts`) drives both bars and the active state (most specific prefix wins). **Consequences:** no URL
changed; Optimizer links to the overview from other areas and does nothing inside its own workspace, so an open section
keeps its inputs; stock pages (`/stocks/:symbol`) count as Optimizer even when opened from the watchlist (changed by D-69: they highlight the area they were opened from); the
administration area has no primary item. Visibility stays cosmetic – the API enforces the `Administrator` policy.

## D-30 Data-provider names are shown to administrators only (2026-10-16)
Users see what kind of price they look at (delayed quote, last close, adjusted/raw, as-of and retrieval time,
SIMULATED) but not which vendor delivered it; administrators keep the full provenance. Backend texts are worded
generically so no screen leaks a name; structured source fields stay in the API for reproducibility. Licence-bound
attribution (news publishers, Wikipedia CC BY-SA) is unaffected.

## D-29 Brand, themes and skins are presentation only (2026-10-16)
**Context:** a recognizable identity and user-selectable themes were requested. **Decision:** AMIR = Allocation · Modelling ·
Investment · Research; an SVG mark driven by CSS variables (v2: geometric A over ascending gold bars, serif wordmark);
light/dark/system mode plus ten skins (Navy & Gold default; Navy and Midnight with a dark sidebar) that change only the
brand/primary/sidebar colours (semantic gain/loss/warn and chart series keep their meaning); the choice is stored in the browser and
applied before the first paint. **Consequences:** no server state; a cleared browser falls back to Graphite/system.

## D-28 Independent allocation validation (2026-10-16)
**Context:** the optimizer verifies its own solution, but with the same code that built the problem. **Decision:**
`AllocationValidator` (pure, separate code) re-checks every result against the user's constraints (bounds, invested share,
sector caps, holdings, minimum position, turnover, exclusions, finite numbers) before a run is accepted; a violation fails the
run with the reason. Nothing is relaxed automatically. **Consequences:** one more guard; agent and UI never see an
unchecked allocation.

## D-27 Reporting currency is a view; the portfolio currency is fixed (2026-10-16)
**Context:** "changing the base currency" must not corrupt holdings. **Decision:** the portfolio (account) currency holds
cash, cost basis and P&L and is fixed at creation; `?currency=` converts values for display only (positions at the price
date's rate, account amounts at today's rate, labelled). **Alternatives:** converting the account (a modelled exchange with
costs – not implemented). **Consequences:** no hidden rewrites of history; returns are measured in the account currency.

## D-26 FX via ECB reference rates, one convention, dated conversion, explicit gaps (2026-10-16)
**Context:** no FX existed; mixed-market portfolios were impossible and one path mixed currencies silently
([currency-audit.md](currency-audit.md)). **Decision:** daily ECB euro reference rates (official, free, since 1999) stored
as units per EUR; one internal convention (target units per one source unit); each price converted with the rate of its
date (≤ 4 days carry-forward); simulated prices with simulated rates; missing rates are errors, exclusions or null totals.
**Alternatives:** Yahoo FX tickers (unofficial), commercial intraday feeds (paid). **Consequences:** correct historical
returns including FX; daily granularity and asynchronous closes are documented approximations.

## D-25 Gemini as a second provider over plain REST (2026-10-15)
**Context:** the user's key is a Google Gemini key. **Decision:** `GeminiLanguageModel` calls `generateContent` with
`responseJsonSchema` through `IHttpClientFactory` (no SDK dependency), with the same failure mapping, redaction and
validation as the Anthropic provider; the validator now allows negated cautions ("does not guarantee") and rejects
leaked JSON field names. **Consequences:** both providers are interchangeable by configuration; the request shape is
covered by unit tests from a recorded response and by an opt-in live test.

## D-24 The model cannot change user data; saving is a separate confirmed request (2026-10-15) – removed with the assistant (D-63)
**Context:** an assistant that "does things" invites prompt injection into persistent actions. **Decision:** the only
writing tool (`save_research_run`) is `UserDataChange`; `ToolRunner` denies it unless the request carries
`Confirm = true`, which the UI sends only from a confirmation dialog. Model output can never trigger it.
**Consequences:** one extra click; denied attempts are visible in the activity log; no high-impact tools exist.

## D-23 Explanations are templates first; model narratives must pass a numeric validator (2026-10-15) – assistant removed (D-63); the validator lives on in Matrix Pilot
**Context:** explanations that contradict the numbers are worse than none. **Decision:** every hypothesis gets a
deterministic seven-section explanation from its computed values; a model narrative replaces it only if every number is
within 0.05 of a value in the evidence (or its rounding), every ticker belongs to the hypothesis and no forbidden promise
appears. Otherwise the template is shown with the reason. **Alternatives:** trusting the model; asking the model to
self-check (not verifiable). **Consequences:** the product is fully usable without a model; model text is
labelled; some correct but differently-rounded narratives are rejected (conservative).

## D-22 Hypotheses are unsaved evaluations; only a confirmed save creates a run (2026-10-15) – removed with the assistant (D-63)
**Context:** research explores many alternatives; persisting each as an optimization run would flood the history and
blur what the user chose. **Decision:** `OptimizationService.EvaluateAsync` and `RealityCheckService.AnalyzeAsync`
compute without saving; hypotheses live in the research session with their full inputs and a config hash (idempotency).
Saving re-evaluates with the stored inputs and links the run to the session. **Consequences:** reproducible, no
duplicates; the existing optimizer and reality-check pages work unchanged on saved runs.

## D-21 One deterministic orchestrator with bounded model calls, model off by default (2026-10-15) – removed with the assistant (D-63)
**Context:** the challenge asked for an agentic, explainable research platform; no model key is available and numbers
must never come from a model. **Decision:** a state machine (`ResearchAgent`) with five typed tools; a language model
is used for three schema-bound proposals (brief fields, unclear refinements, narratives) via `ILanguageModel`
(Anthropic official SDK, `claude-opus-5-5`), with deterministic fallbacks; `Agent:Llm:Provider = None` by default.
**Alternatives:** an autonomous tool-calling loop (non-deterministic, harder to bound and test); multi-agent designs
(no task needs them). **Consequences:** testable with a scripted mock; predictable cost; the "agent" cannot pursue
goals on its own – deliberate.

## D-20 Company descriptions from the catalogue's Wikipedia links (2026-10-15)
**Context:** the stock panel's description was always empty because nothing ever wrote one; Alpha Vantage `OVERVIEW` is
premium for the configured key and Yahoo profiles sit behind an anti-scraping crumb. **Decision:** record the company
article linked in the pinned constituent tables (`wiki` column) and fetch its lead section from the Wikimedia REST API
(CC BY-SA, attributed), cached per listing for 30 days. **Alternatives:** name search on Wikipedia/Wikidata (false
matches, e.g. "Apple"), licensed fundamentals vendors (not available). **Consequences:** reliable identity, no API key,
works for all five markets; encyclopedia text rather than issuer-written profiles; ~29 listings have no article.

## D-19 Reality check on the run's own window, re-solving instead of resampling (2026-10-15)
**Context:** users need to see how fragile an optimized allocation is. **Decision:** analyse the saved weights on the
run's stored window and price source; measure sensitivity by re-solving the same problem with one assumption changed
(covariance estimator, window halves, shrunk means, equal weight) and report turnover against the saved weights; label
every statement fact/estimate/interpretation/caution with documented thresholds. **Alternatives:** resampled
efficiency / bootstrap (more complete, slower, harder to explain – roadmap). **Consequences:** deterministic,
reproducible, testable; covers four assumption changes, not all estimation error.

## D-18 News linked to stocks only by provider tags (2026-10-15)
**Context:** ticker collisions (e.g. SAP ADR vs SAP.DE) and company names inside unrelated headlines make text matching
unreliable. **Decision:** link an article to a listing only when the provider tagged that exact canonical symbol.
**Consequences:** no false matches in watchlist news; recall is lower (untagged articles, sparse non-US coverage).

## D-17 News sources: Yahoo search + official central-bank RSS; images off by default (2026-10-15)
**Context:** Alpha Vantage `NEWS_SENTIMENT` is premium for the configured key (verified); licensed feeds are not
available. **Decision:** Yahoo Finance search (unofficial, same terms as Yahoo prices) for company news, official RSS of
the Fed, ECB, BoE and BoJ for macro news, a simulated provider for tests; store metadata and short provider summaries
only; show thumbnails only when `News:ShowImages` is enabled after rights are clarified. **Consequences:** real,
attributable news for a personal/educational deployment; a commercial launch needs licensed news (launch-readiness.md).

## D-16 On-demand news fetching with shared per-source state (2026-10-15)
**Context:** no reliable scheduler per user; providers have unpublished limits. **Decision:** fetch when a page needs a
source and the shared `NewsFetchStates` entry is older than 30 min (10 min after failures), single-flight per source,
at most five watched companies per request. **Consequences:** bounded outbound traffic regardless of users; the first
request after the window waits for the fetch (20 s timeout); no push notifications.

## D-15 Watchlist keyed by catalogue listing (2026-10-15)
**Context:** the same company trades on several venues. **Decision:** `WatchlistEntries (OwnerId, AssetId)` unique,
shared prices/news never copied. **Consequences:** duplicates prevented by the database; a delisted or renamed listing
keeps its row and shows "no price" until the catalogue is updated.

## D-14 Constituent lists from pinned Wikipedia revisions (2026-10-14)
**Context:** S&P 500, DAX (current and historical 30), CAC 40, FTSE 100 and Nikkei 225 constituents were needed with
sector and venue data; official index-provider files are licensed and not redistributable. **Decision:** build CSVs
from pinned Wikipedia revisions (CC BY-SA 4.0) with `tools/universe-builder`, record source/revision/licence per index
and stock, validate every symbol against Yahoo, never invent ISINs. **Consequences:** reproducible, attributable,
updatable without code (admin upload, override directory, re-run builder); lists are snapshots (survivorship bias);
quality depends on the Wikipedia tables (e.g. NTT listed twice → 224 Nikkei members).

## D-13 Canonical symbols = Yahoo symbols (2026-10-14)
**Context:** tickers collide across exchanges and providers use different suffixes. **Decision:** store one canonical
symbol per listing in Yahoo form (`SAP.DE`, `TSCO.L`, `7203.T`, `BRK-B`) and translate per provider
(`SymbolMapper`). **Consequences:** unique keys and readable symbols; Alpha Vantage needs `.DEX/.PAR/.LON` mapping
and cannot serve Tokyo; an earlier mapping bug that turned `SAP.DE` into `SAP-DE` is gone.

## D-12 Prices stored in ISO major units (2026-10-14)
**Context:** London prices arrive in pence. **Decision:** convert at the provider boundary (`CurrencyUnits`) and reject
implausible jumps (> 20×) on quote refresh. **Consequences:** all stored and displayed prices are in GBP/EUR/JPY/USD;
analyses never see mixed units.

## D-11 One currency per analysis, no FX (2026-10-14)
**Context:** the universe now spans USD, EUR, GBP and JPY; there is no FX data. **Decision:** reject mixed-currency
optimizations, ML experiments and comparisons with an explanation; switch the benchmark to the universe's index
benchmark when needed (with a visible note). **Consequences:** results are interpretable; cross-market portfolios are
out of scope until FX data is added.

## D-10 Shared server-side quote refresh, triggered by sign-in (2026-10-14)
**Context:** prices had to appear automatically after sign-in without every browser calling providers and without
re-downloading history. **Decision:** a de-duplicated background cycle (`QuoteRefreshService`) per sign-in / schedule /
admin request, Yahoo spark batches of 20, cached quotes reused for 15 minutes, synchronous page and single-stock
refreshes with a cooldown, incremental history check for tracked instruments only. **Consequences:** ~45 provider
requests refresh ~920 instruments in ~30 s; quota-limited providers (Alpha Vantage) refresh only tracked instruments
within half of the remaining daily budget.

## D-09 Yahoo stays the default provider; Alpha Vantage optional (2026-10-14)
**Context:** the configured Alpha Vantage key is a free key (25 requests/day, ~1/s, no Tokyo, no adjusted series).
**Decision:** keep Yahoo as default for quotes and history, support Alpha Vantage as an alternative with a client-side
daily quota. **Consequences:** coverage of all five markets; dependence on an unofficial endpoint (documented).

## D-08 Test data isolated by environment and reserved domain (2026-10-14)
**Context:** Playwright runs against the development stack had left 11 test accounts in the admin view.
**Decision:** e2e only on a disposable `po-e2e` stack (`scripts/e2e.sh`) enforced by `/api/v1/system/test-environment`;
test accounts under the reserved `.test` domain are hidden, excluded from admin metrics, refused in Production and
removable with `purge-test-data`. Rejected: an `IsTestData` column on every table (spoofable via the API and invasive).
**Consequences:** no test pollution of real databases; purge is auditable and safe by default (dry run, Production
refusal).

## D-07 Result interpretations generated in the frontend from stored numbers (2026-10-14)
**Context:** students need explanations of their actual results; explanations must never invent reasons.
**Decision:** pure functions (`lib/interpretation.ts`) derive labelled statements (Calculated / Estimate / What it means
/ Caution) from the run's stored outputs; strategy guides live in `lib/strategy-guide.ts` with computed worked
examples. **Consequences:** testable without a backend; no new API; content must be kept in sync with the code
(tests check structure and the worked-example math).

## D-06 Shared portfolio simulator (2026-10-13)
Classical backtests, ML backtests and strategy comparisons all run through `PortfolioSimulator`, verified
bit-identical to the previous backtester on nine configurations, so comparisons are fair by construction.

## D-05 ML engine separate from the optimizer (2026-10-13)
`PortfolioOptimizer.MachineLearning` has no I/O and must not use the mean-variance optimizer (architecture test).
ML portfolios use transparent construction rules; only the labelled hybrid strategy combines both.

## D-04 ML.NET trees + in-house linear models (2026-10-13)
LightGBM has no macOS arm64 binaries; ML.NET FastForest/FastTree are portable. Ridge and logistic regression are
implemented directly (closed form / IRLS) for exact, explainable contributions.

## D-03 Cookie sessions with administrator approval (2026-10-13)
ASP.NET Core Identity cookies (HttpOnly, SameSite=Strict) + antiforgery header; status checked on every request so
suspension is immediate. Rejected: JWT (no server-side revocation without extra state).

## D-02 PostgreSQL with separate owner and application roles (2026-10-13)
Migrations run as the owner in a one-shot `migrate` service; the API uses a DML-only role and refuses an outdated
schema. SQLite data can be imported with `tools/PortfolioOptimizer.DataMigration`.

## D-01 Stock selection is client memory only (2026-10-13)
Selecting stocks never writes to the server or browser storage; the universe is stored only as part of a submitted
run. Sign-out reloads the page so nothing carries over to the next user.
