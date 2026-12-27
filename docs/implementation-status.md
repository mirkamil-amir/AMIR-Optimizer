# Implementation status

## 2026-12-28: Background map on phones (AMIR-82)

* On a 375 px wide phone the whole world was a 148 px high strip with dots under 1 px apart and overlapping city names. Upright
  screens under 640 px now fill the height with map: markets that fit are framed, otherwise the part of the world with most of
  them (always the stock selected or opened last), Europe without a market; slightly fainter, city names for up to four lit
  markets. Land dots keep at least 3 px on small screens. `h-lvh` keeps the map still when a phone browser hides its address bar.
* Tests: `map-camera.test.ts` (four phone sizes, every market), `world-map.test.tsx`. Checked in emulated Chromium at 320 and
  375 px, light and dark, with mock data; desktop screenshots identical before and after. Not checked on a real phone.

## 2026-12-20: Exchanges ready in advance; a code is tried on its country's other exchange (D-91)

* Seen live: Pilot refused seven Taipei Exchange stocks because it typed `.TW` instead of `.TWO`. `Markets.ReadyVenues` adds
  twelve exchanges checked against Yahoo (second exchanges of Korea, China, India and Taiwan; Taiwan; Saudi Arabia, Qatar,
  Dubai, Kuwait, Chile, Argentina, Czechia), without constituent lists. `download_prices` retries a code without a price on
  the country's other exchange (`Markets.SiblingSymbols`, card fact "Found on the other exchange"); Kuwaiti fils are converted
  to dinars; the rate board takes up to 64 currencies; the frontend draws the new markets. Pilot's instructions name the
  two-exchange countries and say a web search never covers a whole market.
* Tests: `UniverseAndSymbolTests` (ready exchanges, siblings, fils), `PilotResearchTests.ACodeWithoutAPrice_IsTriedOnItsCountrysOtherExchange`,
  the new-exchange test now uses a simulated Cairo exchange, `markets.test.ts`.

## 2026-12-09: Pilot adds exchanges and their currencies by itself (AMIR-80, D-90)

* Asked live to download Taiwan stocks, Pilot could only say ".TW is not covered": Matrix knew 36 built-in exchanges and
  converted only with ECB rates (no TWD). Owner's request: Pilot downloads any exchange and its currency by itself.
* `download_prices` adds an unknown exchange from the price provider's description of the listing (Yahoo chart meta: name,
  currency, time zone, session) plus the country Pilot gives; the card shows it; confirming stores it (`AddedMarketVenues`,
  migration `AddedMarketVenues`), registers it (`Markets.Register`; `AddedVenueLoader` on start) and then the listings.
* Currencies the ECB does not publish: `YahooFxProvider` (daily EUR/xxx closes, source `YahooFx`); `FxService.SourceFor`
  picks one source per currency; conversion notes, the rate board and Atlas's currency list name it. Atlas lists added
  exchanges with instruments; the frontend places common new countries in their region.
* Tests: `AddedVenueTests` (Yahoo meta parsing, registration, market closes), `PilotResearchTests` (a simulated Saudi
  exchange added only on confirm, with SAR rates). Live: Yahoo describes 2330.TW (TWD, Asia/Taipei, 09:00–13:30) and 6488.TWO,
  and returns EUR/TWD closes (checked 2026-12-09).
* Found live: Yahoo symbols with an unknown suffix were sent as US share classes (2330.TW → 2330-TW), so the provider
  "could not describe" them – `SymbolMapper.ForYahoo` keeps a suffix of two or more letters; a listing the owner names in the
  chat needs no source page (`source` optional, "the owner's chat message"). After that, "Download prices for 2330.TW and
  2454.TW" gave the card in one tool call (new exchange .TW, TWD with Yahoo market closes).
* Found live: "Can you add TWD to the currency list" in an older chat got "I can't" from earlier answers there. Pilot now learns
  that a currency comes with its exchange (prepare a download card), never repeats an old "not covered" untried, and is told
  about cards still waiting in the owner's other chats (`WaitingCardsNoteAsync`).

## 2026-12-08: Matrix Pilot research – every data point, the web, downloads, the best portfolio (AMIR-79, D-89)

* `screen_stocks`: stocks by market, index, sectors, industry, labels and their values (market value in EUR, 12-1
  momentum, volatility, dividend yield), stored history and words in names, industries and stored descriptions; ranked, up to
  100 rows, each value dated. Every row also carries the company's reported figures (`FundamentalsService`: market cap,
  revenue and free cash flow in its own currency, ROE, ROIC, revenue growth, fiscal year end, status) – filters `minRoe`,
  `minRoic`, `minRevenueGrowth`, `positiveFreeCashFlow` and sorts `roe`, `roic`, `revenueGrowth` (at most 600 matches);
  Pilot's instructions say figures are stored and refreshed automatically, never "added" by hand (2026-12-20: Pilot had
  answered that it could not add them for Taiwan stocks whose figures were stored). `get_instrument` adds reported
  figures and the stored description with its source.
* `search_web` (`IWebSearch`, `OpenAiWebSearch`: Responses API `web_search`): names, tickers and facts with their sources,
  never prices; 4 per answer, tokens counted; web links in answers only when cited (`lib/pilot-text.ts`).
* `download_prices` card (+ `check_download`): Atlas's download after the owner's click; new listings – administrators only –
  checked with the price provider first, then added with their source and audited.
* `find_best_portfolio`: up to 8 draft variants backtested walk-forward on a selection period, ranked by Sharpe after costs,
  the winner checked on the last year next to equal weight; variants tried and the selection-bias warning in every result.
* Tool results may be 20,000 characters (was 12,000).
* Found in use: Pilot could not finish a 50-stock list – a misspelt `sector` was ignored (all sectors, 655 matches), "AI"
  matched inside words and a screen could not be paged. Unknown arguments are now refused for every tool, words match whole
  words, and `screen_stocks` pages with `offset`/`nextOffset`; `symbols` checks a web list in one call.
* Found in use: after a confirmed new portfolio, Pilot passed its id as `fromOptimizationId` ("not found" twice). A "not
  found" now says when an id is the user's portfolio (or a Math Optimization) and which argument takes it; `list_benchmarks`
  became a compact table with `country`/`query` filters (106 benchmarks had been cut off).
* Owner's decision (2026-12-09): administrators have no daily limit (`Pilot__LimitAdministrators`, default false) – the
  owner hit the 2 million token budget while testing; other users keep their limits, per-answer limits stay for all.
* Owner's request: when Pilot asks what to do next, choices on a card. `offer_choices` ends the answer; `ChoiceCard` in
  `pilot-panel.tsx` (single click or several ticked); the pick is the owner's own message. Found in use: the small model
  still wrote "If you want, I can …" as text – Matrix now asks it once to show such a question as a card
  (`AsksTheOwner`, `ChoicesNote`; a dashed note "Matrix asked Pilot to show its question as choices." in the chat).
* Tests: `PilotResearchTests` (7), `PilotAsksTheOwnerTests`, `OpenAiWebSearchTests` (3), `pilot-text.test.ts`, `app-shell.test.tsx` (choices).

## 2026-12-06 (6): Matrix Pilot waiting cards and a resizable panel (AMIR-78, D-88)

* Found in use: two "AI Portfolio" cards scrolled out of sight and the owner confirmed in words, which never counts.
* "Waiting for you" above the message box lists every waiting card with its buttons and "Show card".
* A newer card for the same thing (portfolio name, optimization, pair, proposal) marks the waiting one `Superseded`; every
  model request carries Matrix's note on the waiting cards, so Pilot names the button when the owner confirms in words.
* The panel's left edge resizes it (drag, arrow keys, double-click resets; 352–1,000 px; kept in `localStorage`,
  `lib/pilot-width.ts`).
* Long lists: `search_instruments` returns up to 100 stocks as a compact table; instructions favour sector/index searches
  and leave symbol checks to `create_portfolio`; 20 tool calls per answer (was 12) – asked for 50 AI stocks, Pilot had stopped
  at 27 after searching company by company. `list_markets` is compact with sector names; rows flag `shortHistory`; `create_portfolio`
  leaves out unknown symbols and shows them, and lists short-history stocks on the card from `PriceCoverage`.
* Tests: `PilotActionTests.ANewerCardForTheSameThing_ReplacesTheWaitingOne_AndPilotIsToldWhichCardsWait`,
  `app-shell.test.tsx`, `pilot-width.test.ts`, `e2e/pilot.spec.ts` (drag, waiting list),
  `PilotChatTests.LongSearches_ComeAsACompactTable_AndOneAnswerRunsAtMost20Tools`,
  `PilotActionTests.UnknownSymbols_AreLeftOutAndShownOnTheCard_NeverSilently`.

## 2026-12-06 (5): Matrix Pilot hardening (AMIR-77, D-88)

* One answer per user at a time (`PilotRuns`); `GET /api/v1/pilot/progress` (steps) and `POST /api/v1/pilot/stop`; the
  panel shows the steps and a Stop button. Stopped, failed or timed-out answers close every open tool call with a result.
* Daily message and token limits per user in `PilotUsage` (migration `PilotUsage`), today's use in status and under the
  input, `GET /api/v1/pilot/usage` for administrators with a cost estimate only from configured prices.
* `PilotMaintenance` + `PilotMaintenanceWorker`: retention (180 days), expired actions, usage kept 400 days; at start-up
  interrupted actions are marked failed with a note.
* `Pilot__Access` (`Administrators` default, `ApprovedUsers`) through the policy `PilotUser`; `/auth/me` → `canUsePilot`.
  Settings pass through compose (`PILOT_ACCESS`, `PILOT_DAILY_*`, `PILOT_RETENTION_DAYS`, `PILOT_*_PRICE_PER_MILLION`).
* Tests: `PilotHardeningTests` (4), `app-shell.test.tsx` (usage line), `e2e/pilot.spec.ts`.

## 2026-12-06 (4): Matrix Pilot acts after the owner's confirmation (AMIR-76, D-88)

* Five Act tools (`Application/Pilot/PilotActionTools.cs`) prepare – never perform – saving an optimization, creating a
  portfolio, an Arena comparison, a trade proposal and executing simulated trades; `get_comparison` reads a comparison.
  Each stores a `PilotAction` (table `PilotActions`, migration `PilotActions`) with a card written by Matrix.
* The owner confirms or declines with `POST /api/v1/pilot/actions/{id}/confirm|decline` (`PilotChatService.DecideAsync`):
  atomic claim, run once through `PilotActionRunner` with the app's services, Done/Failed, 24 h expiry; Matrix adds an
  `event` note that reaches the model as a system turn. Trades need two confirmations (proposal, execution).
* Frontend: `components/pilot-action-card.tsx` (facts, orders in a `SearchableTable`, Confirm/Decline, result link).
* Tests: `PilotActionTests` (4), `PilotChatTests` updated, `pilot-action-card.test.tsx`, `e2e/pilot.spec.ts` (confirm creates a
  portfolio).

## 2026-12-06 (3): Matrix Pilot runs optimizations, ML and backtests (AMIR-74, D-88)

* Seven analysis tools (`Application/Pilot/PilotAnalysisTools.cs`): check and run a Math Optimization (from a portfolio's
  settings or an earlier run, with the changes named), run and read an ML Optimization, backtest a draft, read a backtest,
  compare 2–6 backtests. Everything is an unsaved draft (D-80) – nothing is stored, the portfolio's settings never change;
  results carry an `openInApp` path shown as an "Open in Matrix" link so the owner can open and save them.
* Tools are `Read` or `Analyze` (`PilotToolKind`; status reports `kind` instead of `readOnly`). Background work is awaited
  within the answer's budget; allocations list the 40 largest positions; results state in-sample, out-of-sample with
  baselines, or hypothetical walk-forward. Domain and forbidden errors now reach the model as messages.
* Tests: `PilotChatTests` (11), `StrategyComparisonTests.Pilot_RunsAnMlOptimization_AndBacktestsIt_AsUnsavedDrafts`,
  `pilot-text.test.ts` (links only to app paths that occur in a tool result).
* Live (2026-12-06, development stack, `gpt-5.4-mini`, drafts only): "minimum-variance optimization + three-year backtest"
  (4 tool calls, 10 s) and "ML Optimization vs Math, backtest both, compare" (7 tool calls, 15 s); every figure matched its
  tool result and the caveats (in-sample, partly in-sample ML walk-forward, survivorship bias) were stated. Found and fixed:
  the model chose 0 bps costs unasked (now the portfolio's cost by default) and garbled one portfolio id in a link
  (the panel now links only paths that occur in a tool result; checked in the browser).

## 2026-12-06 (2): Matrix Pilot chat with read-only tools (AMIR-73, D-88)

* Header button "Pilot" (administrators) opens a docked chat panel that stays open across pages (`components/pilot-panel.tsx`):
  new chat, earlier chats, example questions, every tool call with its result under "Used: …", test script labelled.
* Server: `PilotController` (`/api/v1/pilot…`, `Policies.Administrator`), `PilotChatService` (tool loop: ≤ 6 model calls,
  ≤ 12 tool calls, 160 s), `PilotToolbox` (ten read-only tools over the owner-scoped services, news included),
  `IChatModel` with `OpenAiChatModel` (function tools) and `MockChatModel`; tables `PilotConversations`, `PilotMessages`
  (migration `PilotConversations`); settings `Pilot__*` (`PILOT_PROVIDER`, `PILOT_MODEL`, `OPENAI_API_KEY`).
* Tests: `PilotChatTests` (9), `OpenAiChatModelTests` (15), `pilot-text.test.ts`, `app-shell.test.tsx` (panel), `e2e/pilot.spec.ts`.
* Live (2026-12-06, development stack, `gpt-5.4-mini`): two real answers in about 5 s each – portfolios and holdings (2 tool
  calls), SAP price and news (5 tool calls; it recovered from "SAP" not found by searching, found SAP.DE); every figure
  matched its tool result. Closed positions are now left out of `get_portfolio` (counted instead).

## 2026-12-06: Old Matrix Pilot removed (AMIR-72, D-88)

* Removed: `Application/Pilot`, `MatrixPilotController`, `MatrixPilotWorker`, the domain types, mock script and model
  factory; the Pilot tab, its Lens row and header badge, `ActivitySource.MatrixPilot`, docs/matrix-pilot.md and the
  formulas F-PILOT-001 … 005. Migration `RemoveMatrixPilot` drops the five tables (backup taken first). Old `/pilot…`
  addresses redirect. Kept for the new chat copilot: `ILanguageModel` and its providers, `LlmRetry`, `BackgroundActor`.
* Tests: Pilot suites removed; navigation, workspace and e2e tab lists updated (View · Solver · Pattern · Ledger).

## 2026-12-04 (7): Save step – nothing stored until Save (D-80)

* `UnsavedResults` (Application/Common) holds unsaved runs, ML Optimizations (models in memory) and their backtests;
  `OptimizationService.SaveAsync`, `MlExperimentService.SaveAsync`, endpoints `…/save`; `isSaved` on run, experiment and
  backtest DTOs. Step 7 "Save" (`SaveStep`, `SaveFirst`); Arena and Trade need a saved optimization.
* Model card: method, covariance, lookback, risk-free rate; the portfolio's rules moved to the Mandate card.
* Backtest series "Buy & Hold" and "Equal Weight"; the equal-weight reference is plain 1/N without the mandate's rules
  (`PortfolioConstraints.EqualWeightReference`, F-BT-003 – with them it stayed in cash and showed zeros). Model card: method
  first, lookback third. Full-screen allocation and prediction tables have a Watchlist column (`fullScreenColumns`). Trade
  says "Nothing to trade" instead of a disabled button; an old tab reloads once when a page's code file is gone after a
  deploy (`lib/stale-bundle.ts`).
* Backtesting of an unsaved result: the step reads `strategies?includeUnsaved=true` (it waited for ever before). The step
  bar keeps all seven steps on one line (content-based widths; on phones the step in process with its name, the others numbered).
* Tests: `UnsavedResultsTests`, `StrategyComparisonTests.UnsavedOptimizations_StoreNothing_UntilSave_ThenWithTheirBacktests`,
  `workflow.test.ts`, e2e `saveResult`.

## 2026-12-04 (6): Solver and Pattern sub-tabs and six steps (D-79)

* Sub-tabs Optimizations · Arena · Trade · Trace (`OptimizerTabs`); steps Model Selection → Stock Review → Mandate →
  Solve/Learn → Result → Backtesting, each showing only In process / Done / Waiting with a filling bar (`stepProgress`).
* Arena and Trade pick one successful optimization (`OptimizationPicker`); Trace per tab (`HistoryPage kind`); the
  portfolio's Trace tab and Earlier mandates removed. Tests: `workflow.test.ts`, e2e optimizations, portfolios, missing-data.

## 2026-12-04 (5): Background jobs in three lanes (D-78)

* `BackgroundJobWorker` runs the data, training and analysis lanes side by side (`JobLane`, `JobLanes.Of`); a backtest or
  comparison no longer waits for a price download and uses the prices stored when it starts; an ML Optimization or
  comparison that queued its own download runs right after it in the data lane. Tests: `JobLaneTests`,
  `MachineLearningTests.MissingHistory_IsDownloadedBeforeTraining_AndReported`.

## 2026-12-04 (4): Mandate, Backtesting and Arena steps; company names first (AMIR-68, D-77)

* Steps Mandate · Solve/Learn · Review · Backtesting · Arena · Trade on Solver and Pattern; Next on every screen.
* Mandate card with Earlier mandates beside it (double click fills the form); "Edit stocks"; one Validate button.
* Backtesting/Arena screens reuse Rewind's and Arena's forms with the optimization fixed; `BacktestSummaryDto.StrategyId`
  and `StrategyComparisonSummaryDto.StrategyIds` list one optimization's own results. Rewind and Arena tabs removed.
* Company name first (bold) in the universe, allocation and proposal tables, and as chart labels on Review.

## 2026-12-04 (3): One screen per step – Validate, Solve, Review, Trade (AMIR-68, D-76)

* Solver setup: cards Setup (assumptions and method), Stocks, Restrictions (range bars), Validate (setup check + trial
  optimization, `POST /portfolios/{id}/optimization-trial`, nothing stored; Next lights up after a successful trial).
* Solve screen (`?step=solve`) with an estimated progress bar (labelled as an estimate) and Next to Review.
* Review: change figures without heading, "Change by stock" bars under the allocation, Next to Trade; Trade
  (`…/:id/trade`) holds Rewind, Arena and the trade proposal – same on Pattern. Correlation matrix as wide as its card.
* Limitation: the progress bar is not the solver's real progress (the request returns only when the run is stored).

## 2026-12-04 (2): Solver and Pattern as a work flow (AMIR-68, D-75)

* Step bar on both tabs (Set up → Solve / Learn → Review the change / Check the model → Test & act), states from stored data.
* Separate screens: setup (full width, earlier runs beside it, "Edit setup" of a result fills in its settings) and result.
* Result: The change (today's weights vs target, actions, turnover, cash), Pattern's Model check first; Next steps with
  Rewind and Arena preselected and the trade proposal; analyses below, folded.
* Solve waits for the setup check of the current values when it has not answered yet (pressed within the second after a
  change) and stops on a blocking finding; before, such a run failed as "infeasible" without the fix the check names. A
  failed run offers "Fix the setup" (its settings with the check); its data notes are folded, and stocks that lost the
  same number of dates share one note (`OptimizationService.DroppedObservationNotes`, was one line per stock).
* Tests: `workflow.test.ts` (steps, changes incl. unvalued holdings, model check); `optimizations.spec.ts` (steps, Edit
  setup, earlier runs, Rewind preselected).

## 2026-12-04: Shorter portfolio pages, one navigation layer per scope (AMIR-68, D-74)

* Names (owner): top bar **Core** (was View), first portfolio tab **View** (was Core); its sections News (was News about
  your holdings), Returns (summary figures), Performance (was Performance history), Weights (was Allocation over time).
  Sidebar: a heading-sized "Portfolios" label; portfolio names start with a capital there.
* Sidebar: Lens, Forge and the user's portfolios (active, most recent first, at most six, the open one always; a link keeps
  the open tab), then Administration. Solver … Arena are portfolio tabs only; Lens opens Trace, Rewind and Arena across
  portfolios. The header's portfolio dropdown is gone; on phones Record transaction is in More. `/portfolios` → Lens.
* Long tabs: a sticky jump bar of their sections; secondary sections folded with a one-line summary, open state kept per
  tab for the session. View: summary (Value, Returns, chart, allocation), Holdings, News (five, then "Show all"), then
  folded Risk (all eight ex-ante figures with risk contribution and correlation), Performance, Weights, then Activity;
  data notes folded with their count. Solver: frontier, correlation, risk contribution and the
  in-sample comparison folded; a sticky Solve bar with the setup status while the top Solve button is scrolled past.
  Pattern: validation details and explainability folded (the walk-forward backtest stays open). Pilot › Performance: one
  row of four tiles, the rest folded; paused and model-changed messages are "Action needed" notices (Open Mandate);
  methodology paragraphs under its tables behind a labelled tip.
* Charts: weight by sector as horizontal bars; allocation over time coloured by peak weight. Cut-off tab rows fade at the
  edge and scroll the open tab into view.
* Page height at 1440 px on the owner's demo portfolio: Core 5,240 → about 3,150 px (secondary sections folded, as they open by default).
* Tests: `navigation.test.ts`, `app-shell.test.tsx` (portfolios in the sidebar), `section-index.test.tsx` (jump bar,
  folding, remembered state, `Notice`), `scroll-edges.test.ts`; e2e `navigation`, `optimizations`, `portfolios`,
  `missing-data`, `pilot` specs updated.

## 2026-12-03 (3): Setup check before a Math Optimization (AMIR-67)

* `POST /api/v1/portfolios/{id}/optimization-check` runs the data steps of a run (prices, exchange rates, common window,
  estimates) and `MeanVarianceOptimizer.Check` instead of the solve: every problem at once, Blocked or Warning, each with
  computed fixes (weights, holdings, ranges per kind, nested ranges such as US ≥ 38 % inside USD ≤ 29 %, turnover, all
  limits together with the smallest change to the ranges that makes everything fit, target return / volatility limit / risk-free rate against what the
  limits allow, short histories with "Fetch prices", benchmark gaps, simulated prices). Owner-scoped, rate-limited on its own
  (120 a minute per user, `RateLimiting__SetupCheckPermitPerMinute`; it shared the 30 of Solve before and ran out while
  dragging), stores nothing; the run's own pre-checks use the same rules and still decide.
* Math Optimization page: Run card on top (risk-free rate, benchmark, costs, rebalancing, Solve), the stocks
  on their own card, the Optimization setup card with Enlarge (whole width), the history last. The form's instant checks
  block Solve at once; the server check runs a second after the last change (a newer change aborts the older check in the
  browser and on the server, between solves), and fixes apply only when clicked. The setup check sits in the Optimization
  setup card and starts as soon as a range bar is released. One "Make it fit" there fits every range: first each kind that
  cannot hold the share to invest (same points for every end), then the server's smallest change for a clash between kinds
  (the per-kind buttons are gone). Speed on the owner's 46-stock clash: 6.1 s and 15 solves → 0.43 s and 3 solves per check (one
  smallest-change solve instead of naming the clashing kinds, which stays as the fallback with capped iterations; the
  smallest-change solve at 1e-6); before, 10–15 outdated checks ran at once and each took 30–50 s.
* Solver: a Max Sharpe run on the owner's 46-stock setup failed after 100,000 iterations (adaptive ρ oscillated on the thin
  room left by about 40 ranges). The maximum-return solve now starts with a fixed ρ, and any solve that hits the limit is
  retried once with the other ρ rule; on the owner's data the run succeeds (1.6 s instead of failing after 5 s). The check no
  longer says Ready when such a solve does not settle: "Blocked · Solver". Each section of ranges has its own Make it fit
  (its own room, or its part of the clash change) next to the setup check's one for every section.
* Not yet in ML Optimization (its own limits: top K × max weight, history, training data).
* Tests: `SetupCheckTests`, `SetupCheckOwnerCaseTests` (the owner's 46-stock setup: blocked, fixed, solved and validated), `GroupRangeTests.ANestedClash_IsNamedWithItsGroups_BeforeSolving`, `MultiCurrencyTests`
  (endpoint: owner only, nothing stored, the owner's US-vs-USD case blocked with both fixes), `AuthTests`,
  `setup-check.test.ts`, `setup-check.test.tsx`.

## 2026-12-03 (2): Ranges per sector, market, currency and label in Math Optimization (AMIR-66, D-73)

* Math Optimization takes a minimum and a maximum weight per sector, market, trading currency and stock label, set with a
  two-ended bar per group (`components/group-ranges.tsx`, Base UI slider, keyboard and drag). Each kind shows its room
  against the share to invest (`lib/group-limits.ts`, the server's rule); Solve waits until every kind fits; "Make it fit"
  moves all limited ends of a kind by the same points. Solver rows, independent validator check, room pre-check per kind
  with the groups and points named; a clash between kinds is named by re-solving without each kind.
* Backtests and comparisons apply market and currency limits; label limits are left out with a note (today's labels
  would look ahead). Not in ML Optimization's portfolio rule or the Reality Check's findings (only its re-solves).
* Tests: `GroupLimitTests`, `GroupRangeTests` (hand-computed LP optima, the owner's four-currency case, minimums, named
  clash), `MultiCurrencyTests` (API, validation), `group-limits.test.ts`, `group-ranges.test.tsx`, e2e `optimizations.spec.ts`
  (two markets at 40 % → blocked → Make it fit → solved, ranges in the run inputs).

## 2026-12-03: Stock labels – style, size, momentum and more (AMIR-65, D-72)

* Every listed company gets labels in eight dimensions (Value/Blend/Growth, Large/Mid cap, High/Low momentum,
  Low/High volatility, High/Low quality, High dividend/No dividend, Cyclical/Sensitive/Defensive, Blue chip), ranked
  within its own market from stored prices and company figures (`StockClassifier`, `StockLabelService`, F-CLS-001..008),
  stored in `StockClassifications` and recomputed every 12 hours. Choose stocks filters by label and shows a Labels
  column; the stock page and the stock-detail panel explain every label with its numbers. Not used by any optimization yet
  (style limits in Math Optimization: AMIR-66). Tests: `StockClassifierTests`, `StockLabelTests`, `stock-labels.test.tsx`,
  `universe-nav.test.tsx`.
* The filter panel's counts are cross-filtered (`GET /stocks/facets`, `StockDiscoveryService.GetFacetsAsync`): each group
  counts the stocks with every other filter applied, so they narrow as filters are ticked; empty entries are dimmed.

## 2026-12-02 (6): "No rating changes from the source" for European listings (AMIR-64)

* European listings without rating changes say "No rating changes from the source: it lists them almost only for US
  companies, hardly ever for European listings" (`noRatingChangesMessage`); others keep the general message. Tests:
  `analyst.test.ts`, e2e `stock-detail.spec.ts`.

## 2026-12-02 (5): Outlier price targets marked in the rating changes (AMIR-63)

* Each firm's latest price target (last twelve months) outside the source's current consensus range is tagged
  "below/above consensus range" (range on hover, count under the table; `targetOutlier`). Tests: `analyst.test.ts`,
  `stock-data-card.test.tsx`.

## 2026-12-02 (4): Yahoo Finance descriptions for listings without an article (AMIR-62, D-71)

* About 330 companies without a Wikipedia article in the catalogue (e.g. 4IG.BD) get the business summary of their Yahoo
  Finance profile, by ticker (`YahooProfileProvider`, reference `yahoo:<SYMBOL>`, `ICompanyProfileProvider.Supports`),
  sharing the analyst provider's session and throttle (`YahooAnalystProvider.GetQuoteSummaryAsync`). Shown as "Yahoo
  Finance company profile". Tests: `CompanyProfileProviderTests` (Yahoo parsing, one source per reference),
  `CompanyProfileTests` (a listing without an article is described by ticker), `company-overview.test.tsx`.

## 2026-12-02 (3): Analyst ratings from the latest month with ratings (AMIR-61)

* Ratings come from the latest month with ratings (current month, else up to three months back), labelled with that
  month; a refresh without ratings keeps the last stored ones. The source's placeholder label without analysts (4IG.BD:
  "strong_buy", average 0) is dropped, and such listings show "no analyst coverage". Tests: `AnalystProviderTests`
  (month fallback, placeholder, kept counts), `AnalystDataTests.StoredPlaceholder_WithoutAnalysts_IsReportedAsUnavailable`,
  `analyst.test.ts`.

## 2026-12-02 (2): Valuation figures beside the price (AMIR-60)

* Market cap, EV, P/E, forward P/E, P/B, P/S and EV/EBITDA moved from the bottom of the Accounting panel to their own
  line right under the price (stock page price card, stock-detail panel header), larger labels and bold values (`ValuationFacts`); nothing shown for ETFs,
  indices or before the figures arrive. Tests: `valuation-facts.test.tsx`, `accounting-card.test.tsx`.

## 2026-12-02: One stock card with price history, accounting and analyst data (AMIR-59, D-70)

* The stock-detail panel and the stock page show one card with tabs Price history · Accounting · Analyst data
  (`StockDataCard`) instead of two cards side by side; the draggable edge (`SplitRow`) is gone.
* Analyst data from Yahoo's quote summary: the latest month's rating counts, consensus, price targets and rating changes,
  labelled third-party opinion, refreshed daily on the company-figure worker (`AnalystService`, `YahooAnalystProvider`,
  tables `AnalystSnapshots`, `AnalystRatingChanges`, `GET /stocks/{symbol}/analyst`).
* Tests: `AnalystProviderTests` (parsing, pence, snapshot), `AnalystDataTests` (integration: background fetch, unavailable
  paths, daily refresh, rating changes once, sign-in), `stock-data-card.test.tsx`, `analyst.test.ts`, e2e
  `stock-detail.spec.ts` and `research.spec.ts` (tabs, analyst data).

## 2026-11-20: Matrix Pilot fallback models (AMIR-38, D-68)

* `MATRIX_PILOT_FALLBACKS` names ordered fallback models; a cycle moves on only while no model has answered, so one model
  decides (recorded on the cycle, "Model" column in Decisions, "Model fallback" journal steps). The owner confirms the
  list (`MatrixPilot.FallbackModels`, migration `PilotFallbackModels`); the model check lists every model.
* New OpenAI-compatible client for Groq, OpenRouter, Mistral, Cerebras and OpenAI; one key per provider.
* Retries wait 5/15/45 s or the provider's own delay (429/5xx only); Gemini's thinking budget is fixed per effort, so
  answers are no longer cut off by thinking.
* Tests: `MatrixPilotFallbackTests` (5), `LlmRetryTests`, `OpenAiCompatibleLanguageModelTests`, Gemini budget and quota
  tests, `pilot-models.test.ts`. Live: one structured OpenAI call with `gpt-5.4-mini` passed (2026-11-21); Groq,
  OpenRouter, Mistral and Cerebras not run live (no keys) – see limitations.

## 2026-11-15 (6): Matrix Pilot in View (AMIR-37, D-67)

* Pilot is a portfolio tab after Pattern (`/portfolios/:id/pilot/{performance,decisions,mandate,audit}`) and a sidebar entry
  after Pattern; the top bar has no Pilot entry. Status and controls sit next to the sub-tabs; View's header shows a
  "Matrix Pilot <STATUS>" badge on every tab while a pilot exists. Lens cards show each portfolio's pilot status (the Pilot
  Status page is gone). `/pilot`, `/pilot/<sub-tab>` open the current portfolio's Pilot; old URLs redirect.
* Tests: `navigation.test.ts` (sidebar order, sub-tab URLs), `portfolio-workspace.test.tsx` (tab list, header badge),
  `app-shell.test.tsx`, `navigation.spec.ts` (seven top-bar entries), `pilot.spec.ts` (tab, sub-tabs, Lens row, sidebar, badge).

## 2026-11-15 (5): condensed holdings news, readable lists, one Ledger list (AMIR-36, D-66)

* Core › News about your holdings: each held stock's tag shows its weight (currencies as tags with their share), no
  "Why you see this" line; Compare buttons side by side; shorter rows (`StoryRow exposure`, tested).
* Every `SearchableTable` has a card background (82 % over the map), so Solver's allocation and Pattern's predictions
  with their weights are readable like the cards around them.
* Ledger has three sub-tabs (D-66): **Transactions** – every buy and sell (by hand, proposal or Matrix Pilot) and every
  deposit, withdrawal, dividend and standalone fee, once each with its source (`GET …/activity`, `PortfolioActivityService`,
  `MultiPortfolioTests.Activity_ListsEverythingThatChangedThePortfolio_OnceEach_WithItsSource`) – **Proposals** (with each
  executed proposal's order outcome, `…/orders?proposalId=`) and **Cash**. Recorded, Executions and Orders are merged.

## 2026-11-15 (4): start-up globe never draws a negative radius (AMIR-35)

* While the sign-in globe mounts or unmounts its canvas can be 0 × 0 (radius 0); the 1 px edge ring was then drawn with
  radius −0.5 and the browser threw ("radius provided (-0.5) is negative" – a flaky e2e failure on CI). The globe now draws
  nothing without a size, and the ring radius is clamped (`insideRingRadius` in `lib/globe.ts`, tested).

## 2026-11-15 (3): ML weighting made visible (AMIR-34, D-65)

* Default weighting of an ML Optimization is now rank-weighted (request and form); equal weight stays available.
* Top K ≥ number of stocks: warning on the form and in the stored result (`ExperimentEngine`); the results caution names
  the weighting correctly. History rows and results show "top K of N · <weighting>" (`MlExperimentSummaryDto.TopK/Weighting`).
* Tests: `ValidationAndLeakageTests.TopKCoveringEveryStock_IsReported_BecauseTheRankingCannotChooseThen`,
  `MachineLearningTests` (default and summary), `interpretation.test.ts`, `format.test.ts`.

## 2026-11-15 (2): Pilot – portfolio header and five sub-sections (AMIR-32, D-64)

* Top bar "AI Probe" is now **Pilot**. Above the tab line: the portfolio header in View's style (name, currency, status)
  with the portfolio box and the controls. Tabs "Pilot sections": **Performance** (default; reporting-currency box),
  **Decisions**, **Mandate**, **Audit** – one portfolio each (`/pilot/:portfolioId/<section>`, the current portfolio like
  View when none is given) – and **Pilot Status** (`/pilot/status`, information only). No page title; the "At a glance"
  and "AI decision" headings are for screen readers only (`ResultSection titleHidden`).
* API: `GET …/pilot/comparison` and `…/pilot/scorecard` take an optional `currency` (reporting view, dated rates).
* Mandate form without free text: indexes, sector/country/currency limits by checkbox, allowed and excluded stocks in the
  Forge stock chooser (own selection), benchmark from a list, frequency and effort as toggles (`lib/mandate.ts` + tests).
* Redirects: `/research`, `/research/pilot` → `/pilot`; `/research/pilot/:id` and `/pilot/:id` → that portfolio's Performance.
* Tests: `MatrixPilotTests.ReportingCurrency_ConvertsTheLiveRecordAndScorecard_AndSaysSo`, `navigation.test.ts`,
  `navigation.spec.ts`, `pilot.spec.ts` (header, all five tabs, EUR view, Pilot Status without links).

## 2026-11-15: research assistant removed (AMIR-31, D-63)

* Removed: AI Probe › Research assistant – `Application/Research` (agent, tools, brief/refinement rules, interpretation),
  `ResearchController` (`/api/v1/research…`), `ResearchSession`/`ResearchEvent`, the research page, its hooks and types,
  `ResearchAgentTests`, `ResearchRulesTests`, `research-agent.spec.ts`, docs `agentic-architecture.md` and
  `agent-evaluation.md`. Migration `RemoveResearchAssistant` drops `ResearchSessions` and `ResearchEvents` (development
  database backed up first: 4 sessions, 69 events).
* Kept because other features use them: the language-model providers and `Agent:Llm` settings (Matrix Pilot),
  `NarrativeValidator` + `InterpretationSection` (moved to `Application/Pilot`, tests to `UnitTests/Pilot`), the
  optimization run the assistant once saved (an ordinary Math Optimization) and its audit entry, `OptimizationService.
  EvaluateAsync` and `RealityCheckService.AnalyzeAsync`. The live Gemini smoke test now checks one structured answer.
* AI Probe opens Matrix Pilot directly (no sub-tabs); `/research` and old session links redirect to `/research/pilot`;
  the portfolio menu no longer offers "Research for this portfolio". The threat model covers Matrix Pilot only.

## 2026-11-14: the thinking logo – a cube of balls (AMIR-29, D-62)

* The mark stays the 3 × 3 grid of dots, now the front of a 3 × 3 × 3 cube of 27 equal balls (`lib/cube.ts`): the 18
  balls behind hide exactly behind the front nine. One colour (`--mark-ink`); the favicon is unchanged.
* The logo is the thinking indicator: while any `MatrixLoader` or `WorkingPanel` is on screen (a work register in
  `lib/cube-animator.ts`) it opens into a round ball like the start-up globe – the outer balls on a sphere, the far side
  fainter – and tumbles over two axes while its layers twist (R U R′ U′, one twist per 420 ms). When the last work ends
  it finishes the twist, undoes its twists (or completes the cycle, whichever is shorter), comes to rest on a quarter
  turn and closes into the grid within 2 s (`lib/thinking-mark.ts`, a pure state machine). On arrival it thinks once for
  0.7 s. Loaders show the same small tumbling ball, so a busy button shows even with the logo out of sight. One
  animation-frame loop for all marks, stopped when all rest; frames written as attributes, never React state. Reduced
  motion: the logo stays the grid, loaders a still ball. Replaces the dot wave and the dots' fly-in (D-58, D-59).
* Explored with the owner on standalone example pages first: a coloured sticker cube (too close to the commercial
  puzzle), a ball cube from the corner (reads as a flat hexagon), three motions (steady spin, tumble, fast twists).
  Chosen: round, tumbling, flat at rest.
* Checked in the browser (dev server, sign-in page): the logo arrives as the tumbling ball and settles into the nine
  dots (radius 11); screenshots mid-arrival and at rest. The signed-in shell was not checked in a browser (no test
  account on the development stack).
* Tested: Vitest `cube.test.ts` (5: the grid at rest, the favicon, the round ball inside the box, twists keep the
  sphere, a quarter turn gives the same grid), `thinking-mark.test.ts` (4: rests, opens and moves, returns exactly to
  the grid within 2 s for 54 start/stop timings, reopens while closing), `brand.test.tsx` (5: name and grid, one-time
  arrival, thinks while work runs and returns when it ends, the loader tumbles, hidden without a label).

## 2026-11-13: Matrix Pilot – rules first, fit loop, unconstrained portfolio (AMIR-28, D-61)

* Each cycle: the AI restates the mandate first (RULES), researches the market, tests candidates with `check_allocation`,
  decides; breaches go back to it with proposed and allowed values until the portfolio fits (≤ 5 revisions, else BLOCKED).
  Holding a portfolio that breaks the mandate counts as a breach.
* The AI also builds its own unconstrained portfolio (any listing, weight, country; justified; never traded); the platform
  compares both (risk, drawdown, concentration, country/sector mix, rules broken) and the scorecard tracks both
  hypothetically 1 week / 1 month later.
* Fixed on the way: the optimizer tool passed an invalid frontier size; model check before activation; retries of failed
  periods; Gemini's invalid-key answer.

## 2026-11-13: Matrix Pilot – AI-managed experimental portfolio (AMIR-28, D-60)

* AI Probe has two parts: Research assistant and **Matrix Pilot** (`/research/pilot`, control room per portfolio). A
  language model manages one paper portfolio: it researches with 13 platform tools (portfolio state, mandate, universe,
  earlier decisions, news counts, existing Math/ML Optimizations, screening, security metrics, correlations, portfolio
  risk, optimizer, trade estimate), decides holdings and weights or holds, and is challenged by a second reviewer call.
  The platform validates the decision against the owner's versioned mandate, books it through the existing proposal and
  ledger (simulated), journals every step and measures a forward-only live record from the activation baseline.
* Controls: confirmed activation and resume, kill switch (also stops a running cycle before booking), one decision per
  period, a lease per portfolio, fail closed (no fallback to rules), pause after a drawdown breach or three failures,
  owner-only mandate changes with versions, model fixed per pilot (`MatrixPilot:Provider`/`Model` or the shared model).
* Live record vs another portfolio and the benchmark in the control room and in the portfolio's Arena tab; decision
  scorecard (1 day / 1 week / 1 month after each decision); evaluation counts by outcome.
* Shared code: background jobs can act for a stored owner (`BackgroundActor`); `TradingService.PreviewAsync` /
  `CreateForTargetsAsync`; `OptimizationService.EvaluateAsync(asOf)`; `LlmRequest` effort and timeout; own queue and
  worker (`MatrixPilotWorker`). Migration `MatrixPilot` (five tables, additive).
* Tested: unit 37 (`PilotUnitTests`), integration 20 (`MatrixPilotTests`, scripted model), Playwright `pilot.spec.ts`
  (set up → confirm → decision → journal → refused second run → kill switch → audit → Arena live record) on the e2e stack;
  full suites: unit 546, ML 42, integration 193/194 (the failure, `MultiPortfolioTests.Performance_RemovesDeposits…`,
  fails identically on unmodified main – a date-dependent tolerance, not this change), Vitest 286, build, lint.
* Not yet done: a cycle with a real model (no key on this machine), notifications (no channel exists), a side-by-side
  model comparison page. See [limitations](limitations.md#matrix-pilot).

## 2026-11-11: new mark – a 3 × 3 grid of dots; the dot wave for work (AMIR-25, D-58, D-59)

* The logo is a 3 × 3 grid of equal round dots – the thinking animation's dots at rest (chosen from the logo canvas,
  concept A, after Qarluq-sign variants). It appears in the app's top-left corner only and on the landing pages
  (sign-in and the Enter intro, white above the name), plus the favicon (no frame: navy dots on light tab bars, white on
  dark ones). No frame: on light surfaces the
  skin's brand colour, on dark ones the light text colour (`--mark-ink`). Its nine dots fly in once, each on its own axis,
  then it stays still – no glow, no movement while the app works.
* Work in progress shows the dot wave (`MatrixLoader`, `WorkingPanel`): the same 3 × 3 dots with light sweeping
  diagonally, pure CSS. The Settings skin preview no longer shows the logo.
* Checked in the browser: the sidebar in Navy & Gold (light), Ocean (light and dark); the sign-in page during the arrival
  (0.45 s) and after it; the dot wave at 16 and 36 px, light and dark, at four moments of its cycle.
* Tested: Vitest `logo-dots.test.ts` (3: the grid, the diagonal order, the favicon), `logo-motion.test.ts` (4: nothing
  before a dot starts and the finished mark at the end, one axis per dot, individual flights in both directions,
  deterministic), `brand.test.tsx` (6: name, the 3 × 3 grid, no frame and a one-time arrival, still while work runs, the
  dot wave's diagonal delays, hidden without a label).

## 2026-11-11: administrator password reset (AMIR-24, D-57)

* Sign-in page: "Forgot your password?" explains that an administrator resets it. Admin › Users: "Reset password" on
  every other account issues a one-time password, shown once with Copy; the row shows "Awaiting new password" until it
  is replaced. A user signing in with it lands on "Choose a new password" and reaches nothing else first (server-side
  check in `ApprovedAccountHandler`). The reset lifts a lockout and ends other sessions; audited without the value.
* Tested: integration `AuthTests` (2 new: reset with lockout, old password refused, data refused until the new password,
  audit without the value; only administrators, not for their own account, unknown user 404), unit
  `OneTimeCredentialsTests` (policy, no look-alikes, no repeats in 500), Vitest route guard (2 new cases), e2e
  `auth.spec.ts` (the whole journey in the browser, on the disposable stack).
* Not done: self-service reset by e-mail (needs an e-mail provider).

## 2026-11-10: start-up globe (AMIR-22, D-56)

* A dotted globe turning with arcs between exchange cities. The sign-in page is the globe screen (sign-in panel beside
  the globe, below it on narrow screens); after sign-in it grows and fades into the app. Signed-in users see it once per
  browser session until they choose Enter (owner, 2026-11-10: no time limit). Still frame with reduced motion; Settings › Appearance › "Globe intro at start". Own canvas drawing (`lib/globe.ts`), no new dependency.
* Tested: Vitest `globe.test.ts` (6: outline sampling, every exchange city on land, projection, arcs), `intro.test.ts` (4),
  `globe-intro.test.tsx` (4); e2e `intro.spec.ts` (sign in on the globe, then the Enter intro); screenshots of the sign-in
  globe at 1440, 1280, 820, 390 and 360 px (no horizontal overflow) and of the intro with reduced motion.
* Not changed: the registration and account-status pages keep the light card layout.

## 2026-11-10: central-bank rate decisions from their release titles (AMIR-20, D-55)

* Classification rules version 3: the Fed, ECB, Bank of England and Bank of Japan decision releases are rate decisions
  by their own release titles (whole-title patterns, only from that bank's official feed); under version 2 none of the
  real ones was, so My Watchlist and portfolio news never showed a rate decision. Stored articles are reclassified by
  the scheduled run and keep their version 2 row in the history.
* Fix (AMIR-18): the "provider tags were not stored" note is written only for articles retrieved before tags were stored
  (2026-11-08 21:50 UTC), not for later official releases that never have tags.
* Tested: `CentralBankDecisionTests` (16: the real titles in the stored data, near misses, wrong feed), the reclassified
  Fed decision reaching a USD watcher's My Watchlist (`NewsClassificationHistoryTests`).

## 2026-11-10: links to indexes, rates, currencies, commodities and institutions (AMIR-19, D-54; Wire plan PR 5, part B)

* `NewsEntities`: reviewed list of 40 entities (14 indexes, 4 Treasury yields, 6 currency entities, 8 commodities, the VIX,
  4 central banks, 3 statistics offices); links only from provider tags and official sources; simulated items get tag
  links only.
* `NewsArticleEntities`, `NewsStoryEntities` (migration `NewsEntityLinks`); linked on ingest, stories take the union;
  the scheduled run links stored articles of an older list version and removes stale links.
* My Watchlist and portfolio news find rate decisions through the central-bank link; Market-wide and Macroeconomic take
  `entity=`; story rows show entity labels linking to that filter.
* Tested: `NewsEntitiesTests` (12), `NewsEntityLinkingTests`, `WireFeedTests` (+2), Vitest `wire-story-row` (+1).

## 2026-11-10: classification history (AMIR-18, D-53; Wire plan PR 5, part A)

* `NewsArticleClassifications`: one append-only row per article and rules version (result, basis, time, trigger, note);
  written when an article is stored; the migration `NewsClassificationHistory` copied every stored article's
  classification into it and recovered what official sources and SEC filings stated about themselves.
* Articles of an older rules version are reclassified by the scheduled run from their stored inputs
  (`NewsTaxonomy.ClassifyArticle`, shared with ingest); their stories take the lead report's classification again
  without regrouping. Version 1 articles have no stored tags; each row notes it.
* Wire: a story's reports → "Classification history" (`GET /api/v1/news/stories/{id}/classifications`, visible stories only).
* Tested: `NewsClassificationHistoryTests` (4), `ArticleClassificationTests` (11), Vitest `wire-classification-history`.
* Not yet: links to non-stock entities (indices outside the catalogue, currencies, commodities, central banks; part B,
  AMIR-19).

## 2026-11-08: news about your holdings on the portfolio Overview (AMIR-17)

* `GET /api/v1/portfolios/{id}/news` (owner-scoped, 404 for others): stories about the portfolio's holdings and the
  rate decisions of the currencies it holds, each with the holding's weight or currency share from the valuation.
* Overview section after Holdings (7/30/90 days, paging, "Why you see this" with the weight, Compare). Tested:
  `WireFeedTests` (USD and EUR portfolios, cross-user, anonymous), `MultiPortfolioTests` cross-user list, e2e
  `portfolios.spec.ts`.

## 2026-11-08: the Wire page on the five story feeds (AMIR-16)

* `/news` shows Latest, My watchlist, Company news, Market-wide and Macroeconomic from their own endpoints; dense story
  rows with time in UTC, event type and basis, publishers and every report on demand, "Why you see this", attention
  with reasons; company blocks; market areas; side panels for source freshness and benchmark closes.
* Feeds refresh due sources on request like the article feed did (`refreshing`, re-checked every 5 s).
* Checked: Vitest 266, e2e 35 (journey E asserts each tab calls its own endpoint), screenshots light, dark and 390 px
  (no horizontal overflow) on the disposable stack.
* Owner's decisions: others' interests stay hidden; market stories with two or more instruments get +1 attention
  (story rules version 2, provider tags stored per article, migration `NewsProviderTags`).
* Not yet: portfolio news on the Overview (plan PR 4); the curated company list awaits the owner.

## 2026-11-08: Wire story layer and five feed contracts (AMIR-15, D-52)

* Story layer: reports of one event are grouped (36 h, same subject and event type, half the headline words, or the same
  headline); every report and when it joined is kept. Attention High/Medium/Low from documented points.
* Five endpoints with their own rules: `/news/latest`, `/watchlist`, `/companies`, `/markets`, `/macro`; keyset paging;
  source freshness per group. Contract, privacy and paging tests (`WireFeedTests`, 8).
* Stories linked only to listings other users follow are hidden by default (`News:Feeds:HideOthersInterests`).
* Measured on 100,000 stories: medians 9–41 ms per feed (`WireBenchmarkTests`).
* Not yet: the Wire page still uses `/news` (plan PR 3); classification history table and non-stock entity links
  moved to PR 5.

## 2026-11-08: Wire news sources and scheduled fetching (AMIR-14, D-51)

* Root cause of identical Latest / My Watchlist / Company News: company news was fetched only for the viewer's
  watchlist (1,216 of 1,226 company stories were about the 11 watched stocks; page 1 of Latest was 20 of 20).
* New sources: BEA, ONS (economic releases) and Eurostat statistics releases; Yahoo news for 16 market instruments;
  SEC EDGAR filings (off until the operator's contact is set; not yet checked live).
* `NewsScheduleWorker` fetches all feeds and the scheduled company set (held, watched by anyone, curated) every 10 min,
  companies every 2 h, at most 60 per run.
* Classification rules version 2 (`NewsTaxonomy`): instrument kinds of tags, scope, market area, event type; stored
  with `RuleVersion` and `ProcessedAtUtc` (migration `NewsTaxonomyV2`, additive).
* Not yet: the five feed contracts, story layer and new Wire page (plan PR 2–3); curated company list (owner's choice).

## 2026-11-06: faster integration tests (AMIR-11)

* Test databases are copies of one template that the API start-up migrates and seeds once per run, instead of migrating
  and importing the index catalogue for each test (~1.7 s each).
* 12 of 22 classes share one database per class (`SharedApi`) with the price download done once; tests still use their
  own users. Classes that change or count global state keep a database per test (docs/testing.md).
* Local suite, 152 tests: 4 min 04 s → 1 min 04 s.
* Known: `MultiCurrencyTests.HistoricalConversion_UsesStoredDatedRates_NotTodaysRate` looks up the rate of each price
  date exactly, without the documented ≤ 4-day carry-forward, so it fails when a price for today exists before today's
  rate; it keeps a database per test for that reason.

## 2026-11-05: code-quality findings of code scanning (AMIR-9)

* The 129 open CodeQL findings on main (none security-relevant) are addressed in code; no formula changed:
  nullable values read after a visible check (9), `Path.Join` instead of `Path.Combine` (18), filters and projections in
  loop headers (20), nested loops indented as nested (11), summaries on documented members (15), disposed HTTP messages,
  clients and documents (17), explicit SQL parameters `{0}` instead of interpolation (3), integer comparison of 0/1 labels
  and `CompareTo` for exact rank ties (4), `TryGetValue` instead of `ContainsKey` + indexer (2), the solver's polish step
  split into named steps, the test-data purge query split into two conditions, and small cleanups.
* Last-resort handlers (jobs, best-effort side tasks, solver fallbacks) now catch with
  `ExceptionFilters.IsRecoverable`: fatal runtime errors (out of memory, …) end the process instead of being logged as an
  ordinary failure.

## 2026-11-04: the 5-year chart after a fresh download (AMIR-10)

* Downloads started exactly five years before today, but the 5Y chart ends at the last stored day (yesterday) and needs a
  price from five years before that – one day short, so every newly downloaded stock showed "—" for 5 years (seen on the
  BIST 100). Downloads now start one month earlier (`PriceHistory.DefaultDownloadStart`: sync default, scheduled refresh,
  watchlist); the next sync fills the month for histories already stored. Test:
  `PriceHistoryTests.FreshDefaultDownload_AlwaysHasA5YearChange`.

## 2026-11-03: Türkiye – BIST 100 stocks, BIST 30 benchmark (AMIR-9, D-50)

* New market Türkiye (Borsa İstanbul, `.IS`, TRY, 10:00–18:00 Istanbul): venue and session (`Markets.cs`), research brief
  (`BriefInterpreter`, `lib/research.ts`), map city Istanbul with its own frame (`lib/markets.ts`, Europe region).
* BIST 100: 96 members from the pinned Turkish Wikipedia list (August 2025), built by `tools/universe-builder`
  (`bist100`, sub-sector mapping, four ticker changes) and checked with the provider; benchmark `XU100.IS`. BIST 30
  (`XU030.IS`) is a benchmark only. Details and the reasons: market-data.md › Türkiye.
* Tests: universe file, symbol mapping, session, BIST 30 benchmark-only, research brief (unit); markets list and BIST 100
  provenance (integration); map venues (frontend).

## 2026-11-03: several markets, indices and sectors at once; filters in full screen (AMIR-8)

* Choose stocks: the market/index/sector list became checkboxes (`UniverseNav`, helpers in `lib/universe-scope.ts`).
  Any number of regions, markets, indices and sectors can be ticked; a partly chosen region or market shows a dash;
  "Find a market or index" filters the list. Full screen now shows the same filters on the left (folded above the list
  on narrow windows), sharing one state with the page.
* API: `/stocks` and `/sectors` take several comma-separated `country` and `index` values (a stock in any of them
  matches – markets and indices are alternatives now, no longer combined with AND) and a repeated `sector` parameter.
  `StockDiscoveryTests.Stocks_SeveralMarketsIndicesAndSectors_Combine` covers it.
* Map on Math/ML Optimization › Choose stocks: the workspace kept the portfolio's markets lit and framed there, so a
  ticked stock neither moved the camera nor lit its market (only a faint ripple). On those pages the map now follows only
  the selection, as on New portfolio (`WorkspaceHeader`; `portfolio-workspace.test.tsx`).

## 2026-11-03: code scanning security alerts

* Log forging (7 alerts): request path, method, exception messages and audit targets are logged through `LogText.Clean`
  (control characters escaped, long values cut). Four third-party actions in `container-images.yml` are pinned to commit
  SHAs. ROC-AUC computes $n_+(n_++1)$ in `double` (it overflowed above ~46,000 positives and returned e.g. 4,296).
* `LogText.Clean` escapes through `Regex.Replace`: CodeQL only accepts `String.Replace/Remove` or `Regex.Replace` as a
  log-forging sanitizer and kept reporting the earlier hand-written escape loop (same output).
* The two "cleartext storage of sensitive information" alerts flagged the audit action *name* `PasswordChanged`, not a
  password. The constant is now `AuditActions.SignInDetailsChanged`; its stored value `auth.password_changed` is unchanged.
* The remaining notes are code quality, not security.

## 2026-11-03: a 200-row page of the stock list refreshes its prices

* The quote refresh accepted at most 100 symbols (request validation and `QuoteRefresh:PageRefreshMaxSymbols`), so on a
  200-row page (the list's maximum) both the Refresh button and the automatic refresh of old quotes failed with 400. Both
  limits are 200 now; `MarketDataRefreshTests` refreshes 200 symbols and rejects 201.

## 2026-11-02: Atlas fast during downloads (stored price coverage)

* The market-data status counted prices per instrument over every price (1.3–4.9 s) and carried ~21k download-log rows
  every 2 s while a job ran. Now it reads `PriceCoverage` (migration `PriceCoverage`; kept by every upsert, rebuilt on
  start) and lists jobs without logs; Atlas loads a job's log when it is opened, paged. See performance.md #13.

## 2026-11-02: navigation and stock lists fast again on a large price table

* With 13.8M stored prices the sidebar summary (every page, every minute) took 2.4 s and "instruments with prices" (stock
  list, markets, sectors, universes, admin overview) 1.0 s: both read every price. Now index lookups per instrument
  (46 ms) and a new index `(Source, RetrievedAtUtc)` for the latest retrieval (1 ms; migration `PriceRetrievalIndex`,
  94 MB). Measured as SQL on the development data; see [performance.md](performance.md) #11.
* Still reading every price: the full `/market-data/status` (Atlas, Math Optimization; 1.3 s) – performance.md › Remaining work.

## 2026-11-01: the app is called Matrix; new logo that moves while calculating (D-49)

* Top bar: the portfolio workspace entry is **View** (was Matrix); the sidebar's sections are "View sections".
* Atlas: the Stocks & ETFs and Indexes tabs show tracked and not tracked ("1,899 tracked · … not tracked"), and a note
  above the list says why they are not tracked – never downloaded (listed from an index's members), a download brought
  no prices, or switched off by an administrator (`describeNotTracked` in `lib/instrument-counts.ts`, tested).
  Administrators download all of them (without prices) in one job from that note.
* Atlas list: new "Original price currency" column (trading currency code and name); "Retrieved" and "Last sync" merged
  into "Last download" (time of the newest prices, or the failure reason). "Last sync" was nearly always "—": the status
  read only the newest 500 sync-log rows of ~50,000, so most instruments had no result – now the latest attempt per
  instrument (integration test with 600 newer logs). History length gains **All available** (from 1900, the provider's
  first day decides; Yahoo has e.g. Altria from 1962).

* Name: **Matrix** (was MatrixView) – wordmark, tab title, favicon title, the home link's label ("Matrix – home").
* Logo: an M glowing through an 11 × 11 dot matrix with gold diagonals (`components/brand.tsx`, geometry in
  `lib/logo-dots.ts`, favicon generated from it). Still by default; while any `MatrixLoader` or `WorkingPanel` is shown the
  shell's logo and the indicators move (surf, stones, four tornadoes, slow twinkle – `lib/logo-motion.ts`) at 20 frames
  per second via one shared ticker (`lib/logo-animator.ts`), paused for hidden tabs and marks out of view; reduced motion
  gets a gentle pulse. The skin preview in Settings stays still. Tests: `logo-dots.test.ts`, `logo-motion.test.ts`,
  `brand.test.tsx`.

## 2026-10-31: watchlist in your own order

* Radar's watchlist can be reordered by drag and drop (handle per row; pointer events, so mouse, pen and touch) or with
  the arrow keys / Home / End on the focused handle (announced to screen readers). The order is stored per owner
  (`WatchlistEntries.Position`, migration `WatchlistOrder` keeps every existing list in its old oldest-first order) via
  `PUT /api/v1/watchlist/order` – the full list once, 409 if it changed meanwhile, 400 for duplicates; integration-tested
  incl. another user and anonymous. The list scrolls in its own box and is paged (25 by default); dragging near the
  box's edge scrolls it. Reorder math in `lib/reorder.ts`, the component in `components/sortable-list.tsx`.
* Stock list full screen: "Price history" now follows "5 years".
* Formula reference: F-MD-002 covers the sparkline downsampling and the stock list's trends (same slice as the
  watchlist, tested); new F-EDU-002 for the Codex figures. Reviewing it found the "scores to weights" figure and the ML
  guide's formula used score − min of all stocks; both now follow the app (score − lowest selected + 10 % spread).
* Watchlist rows show sector and index membership ("Industrials · DAX 40, Euro Stoxx 50"; index names from the catalogue,
  `sectorAndIndices` in `lib/markets.ts`) in their own column, on phones under the exchange line.
* Watchlist rows share one set of columns (CSS subgrid): prices, changes and sectors line up across rows and every
  column is as wide as its longest content within its limits; the list measures its own width and shows the columns by
  priority (period change, then sector/indices; their text moves under the exchange when hidden) and stacks the rows when
  even the essentials do not fit. Long names are cut with "…" (full name on hover); the chart stretches to its column.
  `useElementWidth` moved to `lib/use-element-width.ts`, shared with the stock chooser.
* The stock chooser's pinned tick box and Ticker look like every other column at rest; they turn opaque (with a divider)
  only while the table is scrolled sideways (`data-scrolled-x` on the `DataTable` scroll box).

## 2026-10-31: Forge stock list in the portfolio currency

* New portfolio (Forge): the portfolio currency is page state shared by the form and the stock list – a "Prices in"
  picker in the list changes the form's currency and vice versa. The list adds "Price (<currency>)" (shared
  `ConvertedPriceCell`, latest reference rates from `GET /fx/board` for the page's trading currencies, "—" without a
  rate) next to "Original price" (the quote with change, kind and time), scrolls under a fixed header and opens in
  Full screen with the same search, filters and pager. Choose stocks of Math/ML Optimization shows the same column in
  the portfolio's fixed currency (no picker).
* The stock list adds a "1 month" column – change and sparkline as on the watchlist, from `GET /stocks/trends` (one
  request per page, same calculation as the watchlist, integration-tested against it). Full screen replaces it with
  "3 months" and "Max" (all stored history, range `MAX`; both loaded only while it is open; no 1-month or 1-year column
  there, owner 2026-11-23).
* Company-figure columns **Revenue**, **Revenue growth**, **CAP** (market capitalization), **EBIT/EBITDA**, **ROIC**,
  **PE** and **FCF**, in this order after the charts (2026-11-23, AMIR-40): `GET /stocks/fundamentals`, figures fetched in the background from the Yahoo
  fundamentals time series and stored in `FundamentalFacts`; amounts shown in the list's price currency (latest rate), "—"
  with the reason when a metric is not meaningful. Inline they join as width allows; Full screen shows them next to the
  charts. The "Price history" column was folded into "Max": the years of stored prices ("5.0 years available", days and
  span on hover, "too short" below 61 prices). See market-data.md › Company figures.
* Stock list "Sector/Industry" column right after Company (2026-11-23): the GICS-style sector with the source's own
  industry under it (e.g. Information Technology / Semiconductors); the Company cell shows only the name.
* Ratios for banks and insurers (2026-12-02, AMIR-56): ROTE, ROA, pre-tax margin, equity/assets, payout and shareholder
  return for every financial company; net interest share for banks; claims/revenue and expenses/revenue (approximations)
  for insurers; no debt/equity for financials. Allianz: 4 → 11 rows. See market-data.md › Company figures.
* Accounting card on the stock page opened from Radar (2026-11-25, AMIR-42): the same card and draggable edge as in the
  stock-detail panel, beside the price history; overview and news below.
* Accounting card in the stock-detail panel (2026-11-25, AMIR-41): beside the price history, years or quarters of income
  statement, balance sheet, cash flow and ratios plus valuation, from `GET /stocks/{symbol}/financials`; company overview
  and key facts moved under the two cards. See market-data.md › Company figures.
* Company figures written as changes only (2026-12-01, AMIR-53): unchanged figures are no longer rewritten on every
  refresh; periods the source stops returning are marked `MissingSinceUtc`; identical weekly statements are skipped by
  fingerprint; "last confirmed" stays derivable. Existing dead rows are only reclaimed by a `VACUUM FULL` (not run). See
  market-data.md › Company figures.
* Company-figure history and every concept (2026-11-25, AMIR-41): refreshes keep stored figures (restatements superseded,
  old periods kept, `FirstSeenAtUtc`); every Yahoo statement concept for fiscal years, quarters and trailing twelve months
  (four requests per listing). The stock list reads only its 13 concepts. See market-data.md › Company figures.
* Company figures for the whole catalogue (2026-11-23): a scheduled background run fetches every company (≈ 10 minutes
  after start, then daily refreshes); pages someone is looking at go first. Cells show "…" while a page loads instead of "—".
* Financials in the company-figure columns (2026-11-23): EBT/PPOP instead of EBIT/EBITDA and ROE instead of ROIC,
  labelled in the cell ("EBT $9.7B/PPOP $11.8B", "ROE 8.8%"), with the reason on hover.
* Revenue growth when the source skips the previous fiscal year (2026-11-23): annualised growth over the last two reported
  years, marked "p.a. (2 yrs)" (F-FUN-003); the remaining "—" are zero/negative bases, currency changes in the source data
  and one company without figures.
* Columns adapt to the list's real width and content: each sizes itself from its content between a minimum and a
  maximum (text wraps, numbers never), and the list shows as many columns as fit its measured width in priority order
  (`lib/column-fit.ts`: tick box, Ticker and both prices always; then 1 month, Company, Sector, Index – in full screen
  the longer trends and Price history before Sector and Index). If the drawn table still overflows, the lowest-priority
  column is dropped until it fits; width changes under 24 px are ignored so an appearing scrollbar cannot flip the
  column set. The name moves under the Ticker when Company is hidden; a note says how many columns are hidden (inline:
  "… in Full screen"). Sparklines stretch to their column (`Sparkline fluid`). The tick box and Ticker stay pinned while
  the table scrolls sideways; phones fold the full-screen filters behind "Filters", hide the upper pager and fit the
  normal view at 390 px (tighter padding, the rate line may wrap). Checked with sample data at 390, 1100, 1440, 1680,
  1920 and 2560 px, inline and in full screen: no sideways scrolling, stable column sets.

## 2026-10-31: holdings laid out like the trade proposal

* The positions list on the Overview (Core) uses the proposal's layout: `SearchableTable` with search, sector filter and
  "Show closed & target-only" (`toolbar`), about ten rows under a fixed header, Full screen; "Price (<currency>)" with
  only the rate underneath and "Original price" with its close date and stale flag – the same cells as Proposed trades.

## 2026-10-31: Codex guides as reading pages

* A strategy guide (`/learn/:id`) is one article instead of twelve folded boxes: the same 12 topics as headings in
  reading order (what, objective, theory, steps, worked example, mathematics, inputs, when to use, reading the
  portfolio, your own results, advantages and limitations, caveats), on a `.map-surface` panel at reading width, with
  family and reading time, the objective, takeaway and caveats as callouts, "Read next" and previous/next within the
  family. Wide screens: an "On this page" column follows the reader and marks the current section; phones: contents
  above the text. Checked with screenshots at 1440 and 390 px (API mocked, no account).
* Every guide has one or two interactive figures (`components/guide-figures.tsx`) under "The theory" and/or "Worked
  example": the two-stock curve with correlation, tangency line, target return or volatility limit; volatility by weight;
  1/N diversification; scores → weights with top K, rule and cap; walk-forward timeline; trading-cost drag; ridge
  shrinkage; the logistic curve; forest averaging; boosting with training vs. test error. Sliders change the example,
  "Play" animates it (not offered with reduced motion), charts are drawn at their real width so text stays readable on
  phones. All figures use sample data from `lib/guide-demos.ts` (fixed values or generated from a fixed seed, unit-tested,
  reproducing the worked examples) and say "Sample data – not market data"; they never read stored prices, the API or
  user data.

## 2026-10-29: long lists and the correlation matrix (D-48)

* Solver and Pattern: the equity universe, the allocation, the stock predictions and the stock eligibility are
  searchable, sortable, paged lists (`SearchableTable`, shared with Atlas; 25 rows per page, fixed header, first/last);
  each states what it counts ("228 stocks in the universe · 33 with a weight · 195 at 0 %"). Searching never submits the
  optimization form.
* The universe list now gets every stock's name and history beyond 200 stocks (requests of 200 symbols).
* Correlation matrix: scroll bars, pull with the mouse, row and column symbols pinned, Full screen view; only visible
  cells are drawn – opening a 228-stock matrix in full screen went from 5.9 s to 0.2 s (measured in Chromium on the
  development stack).
* Checked: Vitest 211 passed (new: SearchableTable, PannableArea, matrix window, heatmap), type check, lint, build;
  screenshots of a stored 228-stock run and a 24-stock ML Optimization at 1440 px and 390 px (no horizontal scroll).
  `./scripts/e2e.sh` not run for this change; `portfolios.spec.ts` was updated for the universe table.

## 2026-10-28: quantitative audit, formula reference, maintenance tooling

* Backtests across markets with different holidays (audit Q-01/Q-01b, [quant audit](quant/audit-2026-10-28.md)): an
  execution day on which one exchange is closed no longer sells that market's positions into cash until the next
  rebalance – the rebalance waits up to 5 trading days, then trades around still-closed positions; a signal date on a
  holiday of one exchange keeps its stocks in the optimization (latest close ≤ signal). Changes results of multi-market
  backtests, comparisons and ML walk-forward backtests when they are re-run (stored results keep their numbers).
* The independent allocation validator applies the turnover limit under the same rule as the optimizer (only when an
  asset of the universe is held); before, such runs failed validation (Q-02).
* [Formula reference](quant/formula-reference.md): 65 entries mapped to code symbols, tests and skills, each with a
  verification status; [subsystem inventory](quant/subsystem-inventory.md); remaining-risk register in the audit.
* `scripts/quant/maintain.py` (validate, index, check-skills, review-changes, audit, test-quant, full-check) and the
  `quant-maintenance` GitHub Actions workflow (added, not yet run on GitHub). Seven subsystem skills added
  (`quant-formulas`, `optimization-backtesting`, `market-data-fx`, `ml-pipeline`, `portfolio-accounting`,
  `platform-architecture`, `maintain-knowledge`); `ship-change`, `ml-experiment`, `run-app` updated.

## 2026-10-26: MatrixView; per-portfolio currency view

* 2026-10-27: branded navigation (D-47) – sidebar Lens · Forge · Solver · Pattern · Trace · Rewind · Arena, portfolio tabs
  Core · Solver · Pattern · Trace · Rewind · Arena · Ledger, each with its plain name as tooltip and screen-reader
  description; Ledger's "Cash ledger" sub-tab is "Cash". Lens shows its title "My portfolios" again, with Forge a portfolio on
  the same row; the totals' currency sits in their heading line ("Across 3 active portfolios in USD"). Main buttons echo their tab: Forge portfolio, Solve, Learn patterns,
  Rewind, Face off; links between sections read Open Solver/Pattern/Trace/Rewind/Arena/Lens/Forge; money, deletion, data
  and account actions keep literal labels. Top bar: Matrix · AI Probe · Wire · Radar · Atlas · Codex · Lexicon · Settings
  with plain-name tips; links to these areas read Open Lexicon, Back to Codex, Open Codex, Back to Radar.
* 2026-10-27: navigation labels shortened – Math, ML, History (sidebar and portfolio tab, formerly Optimization history /
  Optimization runs), Backtesting, Comparison; the title repeating a tab (and "My portfolios" on View) is screen-reader only;
  the workspace header lost its "My portfolios" link (sidebar View); the app is just "MatrixView" (no tagline).
* Renamed: the app MaTrix → **MatrixView**; top bar Optimizer → **Viewer**; sidebar Portfolios Overview → **View**,
  Portfolio Creation → **New** (page heading "New portfolio"). Older entries below keep the names of their time.
* My portfolios: the currency box converts every card, not only the total – value, invested, cash, net contributions and
  profit/loss (`PortfolioSummaryDto.InCurrency`). Today's value at the latest rates (Holdings reporting conversion); each
  deposit/withdrawal at the rate of its own date, so P&L includes the currency effect. The total is the sum of the cards
  (before: contributions at today's rate, which hid the currency effect).

## 2026-10-26: Holdings merged into the Overview

* The Holdings tab is gone; the Overview has its parts once each: reporting currency (whole page), cost basis (in the
  Unrealized P&L card), currency exposure, the positions table (search, sector, closed/target-only, side panel per stock)
  (`components/holdings-table.tsx`). `/portfolios/:id/holdings` and `/holdings` open the Overview; a simulated execution
  opens it too. The Overview's efficient frontier (latest Math Optimization) was removed – it stays on the run's page.
* Market data: the coverage table has a search box (symbol, name, currency), pages of 50 sorted rows (`DataTable pageSize`)
  and scrolls inside a fixed height (about 15 rows, header stays); its price chart was removed. Downloads show the MatrixView
  loader (`WorkingPanel`: progress, last stock, queued downloads) and a loader on each row still waiting for its prices.
* Market data has three pages – `/market-data` (Stocks & ETFs), `/market-data/indexes`, `/market-data/currencies` – with
  the same list: search, rows per page, first/previous/next/last (`RangePager`, shared with the stock chooser, inside
  `DataTable pageSize`), a box that scrolls under a fixed header; downloads, providers and jobs stay below on each page.
  Each page has its own sync (administrators): tracked stocks & ETFs or tracked indexes (`SyncRequest.AssetTypes`), or every
  exchange rate (`POST /fx/sync`; `MarketDataStatusDto.FxDownloadRunning` shows the MatrixView loader while rates arrive).
* Market data lists the whole catalogue (not only tracked instruments) in three boxes: Stocks & ETFs (search, pages;
  untracked ones are "Not tracked" with Download), Indexes, and Currencies (stored ECB rates per currency: 1 EUR = …,
  coverage, freshness; `MarketDataStatusDto.Currencies`). The stock chooser's market counts are distinct instruments
  (`MarketDto.Instruments`: listings plus members of its indices), so "All markets" equals "All sectors" – before it summed
  current index members and missed SPY (no index) and four stocks only in the historical DAX 30.
  Latest prices show each instrument's own trading currency (`AssetCoverageDto.Currency`; also `MlPredictionDto.Currency`
  on ML Optimization) – they were all labelled USD before.

## 2026-10-25 (4): large optimizations, faster downloads (D-43)

* Optimizer: exact maximum return (greedy LP), warm-started capped frontier, early polish, OSQP-style check interval.
  230 stocks via the API: ~2 min (504) → 10–11 s; benchmark frontier 154 s → 6.9 s. New test: exact max return with
  bounds and sector caps, frontier ending at it.
* Downloads: 8 requests/s, 8 in flight; DbContext released per symbol: 100 five-year symbols 33.6 s → 17.6 s.
* Stock list without the per-row Refresh button.
* Verified: `./scripts/test.sh` (after restarting the Podman machine, which had stopped with 5 GB free on the Mac;
  `fstrim` returned it to 17 GB), Vitest 187, Playwright 35; timings on the development and the e2e stack.

## 2026-10-25 (3): faster downloads, stock chooser for 35 markets (D-42)

* Sync jobs: start-spaced throttle with up to 4 Yahoo requests in flight, parallel download / sequential storage, quotes
  batched after the job; pre-listing periods are empty, not failures (5326.KL, AADI.JK now succeed). Measured: 100 stocks ×
  5 years 62 s → 36 s (≈1.4 s → 0.36 s per stock vs. the earlier jobs).
* Portfolio Creation and the optimizations' stock choice: markets grouped by region (folding, region as a filter, API
  `country=DE,FR`), filter chips with Clear all, "Selected only", pager with rows per page, position and first/last.
* Verified: `./scripts/test.sh` (unit incl. throttle and pre-listing tests, ML, integration incl. region filter), Vitest
  187, Playwright 35; downloads timed on the development stack; screenshot of the chooser.

## 2026-10-25 (2): twenty more markets (D-41)

* Norway, Finland, Belgium, Portugal, Ireland, Austria, Poland, Hungary, Greece, Iceland, Israel, South Korea, China,
  Malaysia, Thailand, Brazil, Indonesia, Mexico, South Africa, New Zealand: 791 stocks (20 index universes) and 14 index
  ETFs (10 markets); venues, time zones, sessions, benchmarks (18), foreign-currency listings, research-brief markets and
  names, map cities and frames. Builder: retries when Wikipedia throttles, tables whose class follows other attributes or
  that have a title row, ticker changes and delistings recorded in the script.
* Verified: every symbol and benchmark against the price provider (currency, at least a year of daily prices); on the
  development stack the 30 new universe files imported with 0 issues, the login quote refresh covered 2,188 symbols
  (2,130 updated; failures: four known provider quirks and stale quotes), a year of prices for one stock per new market
  and every benchmark downloaded, agorot and cents converted. `./scripts/test.sh`, Vitest 183, Playwright 35.
* Not done: point-in-time constituents (as before); holiday calendars; the Philippines (no provider data).

## 2026-10-25: MatrixView – UI polish, deletable optimizations, new brand (D-40)

* Brand: renamed **MatrixView** (page title "MatrixView - Portfolio Viewer"); logo = 4×4 correlation matrix with a gold diagonal
  (chosen from nine concepts), also the favicon. Navigation (top bar and sidebar) in Sora (chosen from nine fonts); entries
  magnify near the pointer like a dock (`lib/nav-zoom.ts`), the selected one stays enlarged. Sidebar without headings.
* No decorative icons anywhere; explanations open from their label (no ⓘ, no underline). Header shows the name only.
* Portfolio tabs: Overview · Math Optimization · ML Optimization · Optimization runs · Backtest · Strategy
  comparison · Transactions. Optimization runs: scrolling lists with search and filters; Math and ML Optimizations can be
  deleted (bin + confirmation; `DELETE /api/v1/optimization-runs/{id}`, integration-tested incl. cross-user and archived).
* Math/ML Optimization: one "What your result means" box (paragraphs by kind, inputs & methodology, data notes); ML feature
  guide in plain language, checked against `FeatureCatalog.cs`. Backtest: inline choice of any optimization, no custom
  strategy form, one "Data notes & methodology" box.
* Currency converter: one calculator line; list and chart follow From (chart = To per From, drawn without a click); To
  never equals From; the rate and its date in the result's tooltip.
* Verified: `./scripts/test.sh` (unit, ML, integration) earlier in this change set; Vitest 183; Playwright 35 on the
  disposable stack; screenshots of sidebar, header, converter, backtest and overview.

## 2026-10-24 (8): typography and contrast (D-39)

* Sora for the wordmark, page titles, portfolio names and section headings (chosen from seven rendered options); Geist
  for everything else.
* Readability over the map: veil behind the content column, halo for text directly on it, near-solid panel for the
  Portfolio Creation market/sector list; buttons and badges excluded from the halo. Checked in light and dark screenshots.

## 2026-10-24 (7): background map – cool palette and selection-aware camera (D-38)

* Map: dotted Natural Earth 1:50m countries (incl. Hong Kong and Singapore) on an ice-blue ocean (navy/slate/cyan in dark
  mode); dot spacing follows the zoom so coastlines stay precise; no country borders; selected markets with teal dots,
  the focused market (last selected or opened stock) with larger, stronger dots, a bold label and a double-ring marker.
  Exchange cities as markers; labels only for highlighted markets. Content cards are 82 % opaque so the map shows through.
* Camera: frames the highlighted markets plus the focused one – one market → its region, several → their combined extent,
  none → world; smooth CSS transition timed by distance, rapid selections combined (220 ms), resizes re-framed instantly,
  reduced motion respected. Header globe control: markets in view as text, "Fit selected markets", "World view", one market.
* Portfolio workspace frames its holdings (its universe while it holds nothing); stock selection, opened stocks and the
  portfolio list feed the same state. Camera positions never enter React state.
* Verified: Vitest (camera framing, zoom limits, rapid selections, interruption, manual view, resize, reduced motion,
  cleanup), browser screenshots in light and dark at 1440, 820 and 390 px (no console errors, no horizontal overflow).
  Frame rate was not measured.

## 2026-10-24 (6): ten more markets, one Overview, portfolio tabs, world map (D-37)

* Markets: Switzerland (SMI), Spain (IBEX 35), Italy (FTSE MIB), Sweden (OMX Stockholm 30), Denmark (OMX Copenhagen 25),
  Canada (S&P/TSX 60), Australia (S&P/ASX 50), Hong Kong (Hang Seng), India (NIFTY 50), Singapore (Straits Times) – 423
  stocks from pinned Wikipedia revisions plus 18 index ETFs (curated); all 441 symbols and their currencies were checked
  against the price provider on 2026-10-24 (three SGX listings trade in USD and are recorded so). Venues, sessions, index
  benchmarks, Alpha Vantage `.TRT` for Toronto, research-brief markets; symbols may contain `&` (`M&M.NS`).
* Portfolio workspace: tabs Overview · Math Optimization · ML Optimization · Optimization runs ·
  Backtest · Strategy comparison · Transactions. Performance merged into the Overview (date range, efficient frontier right under portfolio
  vs benchmark, recorded performance, risk, allocation over time – duplicates removed). Optimization runs (Math and ML),
  Backtest and Strategy comparison stay inside the portfolio and list only its work; the portfolio is fixed there.
* Background world map: dotted Natural Earth land, exchange cities; lit for the open portfolio's holdings and universe,
  all cities on "My portfolios", the selection's markets; a selected stock's city ripples, an opened stock's city blinks
  (reduced motion respected).
* Not done: prices of the new markets are not downloaded in advance (on demand, as for every market); the development
  database receives the new universes on the next API start.

## 2026-10-24 (5): foldable reference boxes; backtest monthly line chart and currency

* Shared `Collapsible` (button with `aria-expanded`, closed by default): comparison – "Strategies and methodology",
  "Universe and data notes", "What the comparison shows" (Holdings overlap now next to Risk vs return, Turnover full width);
  backtest – "Rebalance log" (new "Invested" column: sum of target weights, or "held" when the previous holdings were kept)
  and "Data notes"; Math and ML Optimization – "What your result means" (the "How this strategy works" button stays in the
  title row), "Inputs & methodology", ML data notes.
* Backtest monthly returns: line chart of strategy and benchmark. Fixed: backtest amounts were always labelled USD; they now
  use the backtest's analysis currency.

## 2026-10-24 (4): Strategy comparison layout

* Drawdown, average allocation by stock and average sector exposure use the full page width (sector names no longer
  shortened); risk vs return and turnover side by side; monthly returns as one line chart of all strategies (table view
  lists every month); "Universe and data notes" folded by default and complete when opened (`Warnings collapsible`);
  "What the comparison shows" with "How this strategy works" at the bottom. `optimizations.spec.ts` checks the order and
  the folded notes.

## 2026-10-24 (3): Math and ML Optimization side by side in each portfolio

* Renamed "Mathematical Optimization" → "Math Optimization". ML Optimization moved into the portfolio workspace
  (`/portfolios/:id/ml-optimize[/:experimentId]`, tab next to Math Optimization); `/ml-optimize` and the earlier
  `/machine-learning[/:id]` URLs redirect. Both pages share one layout: Optimization history, then the form (equity universe
  list with Browse stocks → Choose stocks page, "Use stock selection", Clear; Run optimization / Run ML optimization) on
  the left; header with badges, currency and date on the right, five headline metrics starting with Investable value, every result section visible at once (`ResultSection`, no tabs), the trade proposal card
  (Create trade proposal / Recalculate; `TradeProposalCard`, its title folds the proposal away to a one-line summary of orders, buys and sells); Math Optimization's allocation shows the donut, table and weight by sector (full width), the risk-contribution chart scrolls inside a fixed height, and the reference portfolios appear as squares in the efficient frontier and as curves in the in-sample charts, and "What your result means" with "How this strategy works" last.
* Experiments without a portfolio are no longer listed on the ML Optimization page (card removed 2026-10-25, owner's
  request); one opened by its link (`/machine-learning/:id` opens it in the current portfolio) can still be linked there
  (`ExperimentPortfolio`, same currency only), and `GET /ml/experiments?unlinked=true` remains. ML trade proposals always
  target the portfolio in the URL. Selection tray: "Math Optimization in …" and "ML Optimization in …".
* Tests: Playwright `optimizations.spec.ts` checks both pages (no tabs, named sections visible, interpretation below the
  proposal) and a backtest window with two Math runs and one ML Optimization; other specs updated for names and URLs.

## 2026-10-24 (2): Mathematical / ML Optimization, backtest and compare any optimization of a portfolio (D-36)

* Sidebar: Mathematical (since renamed Math) Optimization, ML Optimization, Optimization history; Test & compare: Backtest, Strategy
  comparison. Workspace tab and page titles renamed accordingly.
* ML experiments record their portfolio (form picker; `PUT /ml/experiments/{id}/portfolio` links older ones of the same
  currency). `GET /portfolios/{id}/strategies`; `POST /backtests/from-strategy` (window on the Backtest page; ML strategies
  run walk-forward through `BacktestEngine`); comparisons of any two optimizations of one portfolio (math/math, ML/ML,
  math/ML; hybrid only for math + ML). Migration `StrategiesPerPortfolio` (nullable `PortfolioId` on three tables).
* Tests: `StrategyComparisonTests` rewritten (math vs ML, math vs math, ML vs ML, same-portfolio and cross-user 404s,
  linking with currency check, backtests of a run and an experiment incl. the in-sample warning, frozen settings after
  deletion); Vitest `strategies.test.ts`; Playwright `optimizations.spec.ts` (sidebar order, backtest window, math vs math
  comparison). Note: with simulated prices a Maximum Sharpe run can be infeasible and is then not offered (only successful
  optimizations are listed).

## 2026-10-24: ask before an analysis when prices or exchange rates are missing

* `DataReadinessService` + `POST /market-data/check` / `download-missing`; dialog (`useMissingDataGuard`) in the ML
  experiment, backtest and optimization forms: download and continue / continue without / cancel. Details in
  [market-data.md](market-data.md#daily-history).
* Tests: `DataReadinessTests` (missing older prices, benchmark without prices and USD rates reported, downloaded on request
  as an approved user, then complete; second download does nothing; anonymous 401; validation), Vitest `data-check.test.ts`,
  Playwright `missing-data.spec.ts` (dialog shown for 15 years of history; cancel starts nothing; download and continue
  starts the experiment).

## 2026-10-23: long FX histories and ML stock eligibility (D-35)

* **Reported:** an 8-year ML experiment in USD (19 stocks) excluded 7 EUR/GBP/JPY stocks ("749 of 2022 prices have no
  GBP→USD rate within 4 days").
* **Root cause 1 – history never downloaded:** stored ECB rates began 2021-10-08; every missing date was in one leading run
  2018-10-23 → 2021-10-07 (no interior gaps, no weekend/holiday pattern, quote direction and date keys correct). The API log
  shows the single 8-year ECB request for GBP, JPY, USD hitting the 10 s attempt timeout twice and the 25 s request bound
  ("FX provider ECB did not answer within 25 s"); measured directly, the ECB needed 17 s for it (2.6–20 s for one year). The
  fetch was cancelled with the request, so the next run failed the same way. No Redis exists (D-33): no cache was involved.
* **Root cause 2 – rates checked on unused dates:** the benchmark SPY had prices only from 2021-10-13; the ML panel uses the
  benchmark's dates, so the stocks' 2018–2021 prices were never used, yet their missing rates excluded the stocks
  (within SPY's span all 15 non-USD stocks had 0 prices without a rate).
* **Fixes:** `FxDownloader` (two-year chunks, stored as they arrive, contiguous per currency, single flight, continues after
  the request stops waiting; background jobs wait up to 5 min; ECB attempt timeout 45 s); `GapsAsync` returns head and tail
  gaps instead of refetching the stored middle; exclusion reasons name the cause (`FxMissing`) and download problems;
  `MlDataLoader` converts only the benchmark's span; per-stock eligibility funnel stored with each experiment and shown in the
  "Setup" tab; non-finite ML scores are reported instead of silently dropped. The 4-day carry-forward and the 5 % exclusion
  rule are unchanged.
* **Measured on the development database (2026-10-23):** before – USD/GBP/JPY from 2021-10-08 (1,292 rates each); 720–758
  prices without a rate for 6952.T, 7751.T, ABF.L, ANTO.L, BAYN.DE, BEI.DE, BVI.PA. After deploying and one history request
  per pair (6.9 s and 6.7 s, 4 ECB chunk requests of 2.3–4.3 s) – USD/GBP/JPY from 2018-10-08 (2,060 each, largest step
  5 days); 0 prices without a rate for all 15 non-USD stocks of the experiment. The experiment itself was not re-run on the
  development stack (runs are created only on the e2e stack); the selection audit of the stored run found the bottleneck
  in data eligibility: 12 of 19 stocks eligible, top 10 selected at 10 % each, fully invested – not the model or caps.
* **Tests:** unit (chunk plan, contiguity filter, exact/beyond 4-day age, no later rate, cause classification, reported case),
  ML (invalid scores), integration `FxHistoryTests` (chunked download kept on failure and resumed; download continues after
  the request stops waiting and is visible at once; ML experiment waits for rates and checks only the benchmark span –
  verified to fail with either fix removed), eligibility funnel in `MachineLearningTests`.

## 2026-10-19 (2): currency converter speed, layout and BGN (D-34)

* Root causes (from the API logs): every added currency waited for a new `/fx/board` request that called the ECB inside the
  request (6–7 s; 20–72 s with ECB timeouts and retries); BGN's ended series was refetched with every addition; ranges starting
  on a weekend never counted as stored. No Redis exists (D-33) – it was not involved.
* Fixes: one board per base with every currency (adding/removing is local state), full rate set per ECB request for ranges
  ≤ 400 days, single-flight fetch, 25 s bound, closure-tolerant coverage, BGN history-only with an explanation.
* Chart follows the list height (capped list scrolls, with a hint), stays visible while updating, error/retry state, day labels on
  short ranges; currency drop-downs open as plain lists (no off-screen options near the page bottom).
* Measured (real ECB, empty database, replaying each version's requests): per added currency 2 ECB calls → 0; chart of an
  added currency 24–789 ms → 6–21 ms; e2e at 1440/1100/768/390 px: 1 board request per page, no overflow, no console errors.

## 2026-10-19: performance (D-33)

* Navigation data status and Portfolio Creation's markets/sectors: 2.4 s → 11–25 ms (set-based query instead of a per-instrument
  `EXISTS`); compact `/market-data/summary` for the sidebar; pages settle in 0.6–1.1 s instead of 3.1–4.1 s.
* News: stored articles first, due sources refreshed in the background (first view after the refresh window 10.1 s → 0.2 s).
* Batched price queries (risk 45 → 24 SQL commands, holdings 30 → 16, reality check 30 → 12, optimization 26 → 17).
* No Redis (decision matrix in [performance.md](performance.md)); parallel efficient frontier tried and reverted.
* Fix found by the e2e run: "Record transaction" sent the browser's date by default; with the Podman VM clock ~3 h behind
  the host, deposits were refused as "in the future". The form now sends a date only when the user picks one (Vitest).
* Verified: unit 251 (+8 skipped), ML 40, integration 122 (incl. `DataAccessEfficiencyTests`: batched = per-asset reference,
  summary = status, unchanged coverage counts, background news refresh once for concurrent viewers, failures recorded not served),
  Vitest 138, e2e 32; before/after on the development stack (read-only).
* Open: optimization analytics (efficient frontier) is ~95 % of a run.
* Test stalls of ~16 min (one integration run, two e2e runs) were the Mac entering "Maintenance Sleep" (pmset log: 990–1046 s);
  unattended runs now use `caffeinate -ims` (see testing.md).

## 2026-10-17 (2): multi-portfolio workspaces (D-32)

* Overview = My portfolios (all of the user's portfolios, totals only when every one can be valued); Portfolio Creation
  replaces Stock selection; per-portfolio workspace `/portfolios/:id/…` with header, switcher and sections; old URLs redirect.
* Manual transactions (journal): buy, sell, deposit, withdrawal, dividend, fee – atomic, idempotent, in time order, with
  reversal of cash events; archive/restore, delete only when archived; research sessions with a portfolio context.
* Fixes: deposits/withdrawals on non-trading days are no longer dropped from performance; a run opened under another
  portfolio's URL now opens in its own portfolio (it showed the other portfolio's currency and run list).
* Verified: backend unit 251 (+8 skipped), ML 40, integration 117 (incl. `MultiPortfolioTests`, 10); Vitest 136; e2e 32 on the
  disposable stack (incl. `portfolios.spec.ts`); migration rehearsed twice on a copy of the development database.
* Open: no trade reversal or imports, no money-weighted/combined return, backtests/ML/comparisons not portfolio-bound,
  AI questions about holdings – see [portfolios.md](portfolios.md#status).

## 2026-10-17: primary top navigation (D-31)

* Top bar: Optimizer · AI Research · Financial News · Watchlist · Market Data · Strategy Guide · Glossary · Settings
  (Strategy Guide and Glossary moved up in a follow-up; single strategy pages keep Strategy Guide active); the sidebar
  holds the Optimizer sections (Workspace, Optimize, Test & compare, Paper portfolio) and, unchanged, Administration with Admin settings.
  One model in `lib/navigation.ts`; no route changed; active state follows the URL (stock pages, reality checks and
  strategy guides now highlight their section). Narrow screens: the bar scrolls horizontally, the sidebar is a menu sheet.
* Fix: the theme pre-paint script moved from inline to `public/theme-init.js` – the container CSP (`script-src 'self'`)
  had blocked it, so saved themes were applied only after React started.
* Verified: Vitest 117 (incl. `navigation.test.ts`, `app-shell.test.tsx`), e2e 30 on the disposable stack (incl.
  `navigation.spec.ts`: order, every area, sidebar sections, back/forward, reloads, 1440/820/390 px, keyboard, regular
  user without admin area and HTTP 403 from admin APIs, no console errors), screenshots at 1440/1024/820/390 px.
* Limitation: a stock page opened from the watchlist shows Optimizer as the active area. Fixed 2026-12-02 (AMIR-55, D-69):
  it highlights the area it was opened from.

## 2026-10-16 (3): brand v2, ten skins, converter base selection

* Converter only on the overview; its base ("1 USD =") is selectable among all published currencies – board, chart and the
  calculator default (base → portfolio currency) follow it.
* New mark and serif wordmark; ten skins with themed sidebars (Navy & Gold default); old "forest" choice maps to Emerald.
* Verified: Vitest 80, e2e 25 (incl. base selection, dark Burgundy persisting), screenshots of Navy light/dark, Midnight,
  Burgundy, Emerald dark, sign-in and the appearance picker.

## 2026-10-16 (2): currency converter, AMIR brand and themes

* Converter card (rates board, pair chart, calculator) on the overview and stock-selection pages, backed by
  `/fx/history` and `/fx/board`; labelled reference rates with dates, never "live".
* Brand: Matrix (formerly MatrixView, AMIR Optimizer); SVG mark (a 3 × 3 grid of dots, the front of a cube of 27 balls that tumbles while the app works, D-62) in the sidebar, sign-in pages, favicon, tab title.
* Light / dark / system mode and five colour skins; header toggle and Settings → Appearance; persisted per browser.
* Verified by unit, integration, Vitest and e2e tests and by screenshots (light, dark Ocean, Violet).

## 2026-10-16: multi-currency portfolios (FX service, dated conversion, independent validation)

* **Root causes** ([currency-audit.md](currency-audit.md)): no FX capability existed, so analyses rejected mixed selections
  and only default-currency portfolios could be created; the run → proposal → execution path and backtests had no currency
  check at all (EUR prices could be spent as USD cash); silent `?? "USD"` / first-asset defaults; the admin "add asset"
  dialog hard-coded USD; native prices were formatted with the portfolio currency in holdings, proposals and trades.
* **Implemented and tested:** `FxRates` + ECB and simulated providers; `FxService` (one convention, inverse/cross, 4-day
  carry-forward, typed unavailability, upsert, throttle); conversion in optimizer, reality check, backtests, ML, strategy
  comparison and research hypotheses; `PortfolioValuationService`; portfolios in any supported currency; simulated exchange
  on trades with stored rate/date/source; reporting currency for holdings and performance; FX API; listing currency from
  the venue; `AllocationValidator` before any run is accepted; UI for all of it; migration with backfill.
* **Verified:** see [testing.md](testing.md#results-2026-10-16-multi-currency-portfolios); migration on a copy of the real
  database; live ECB call. The user's existing data has no mixed-currency trades (read-only check: 9 USD executions in a
  USD portfolio; one EUR run on the USD portfolio without trades).
* **Mission phases 4–5 mapped to existing components** (no new agents): orchestrator = `ResearchAgent` (state machine,
  budgets, bounded steps); research = `search_investable_universe` / company context; risk = reality-check review + flags;
  optimization = deterministic `OptimizationService`; validation = `AllocationValidator` + reality check (sensitivity,
  out-of-sample) + `NarrativeValidator`; reporting = `InterpretationService`. Infeasible results are not retried by relaxing
  constraints; the user confirms suggested changes. Execution stays paper-only behind confirmation, idempotency keys and
  audit; there is no broker integration.
* **Not implemented:** scheduled portfolio reviews / alerts (monitoring), multi-currency cash, hedging, FX costs, changing a
  portfolio's currency, a Swiss market in the catalogue, live ECB use in the running app (verified only by the live test).

## 2026-10-15 (3): AI research assistant (agentic workflow, first vertical slice)

* **Delivered:** `/research` start page and workspace; `ResearchAgent` state machine with five typed tools through
  `ToolRunner` (ownership, confirmation, budgets, timeouts, events); brief with stated vs assumed fields and the one
  blocking question; transparent universe screen with reasons; hypotheses from the real optimizer + reality-check review
  (unsaved until confirmed); deterministic flags, suggestions and 7-section interpretation; refinement proposed then
  confirmed; comparison; confirmed, idempotent save as a normal optimization run; activity log and budget; optional
  language model (`Agent:Llm:Provider`, Anthropic SDK) with quote/allow-list/numeric validation and deterministic
  fallbacks. Docs: agentic-architecture.md (removed 2026-11-15), [threat-model.md](threat-model.md),
  agent-evaluation.md (removed 2026-11-15), decisions D-21–D-24, launch blockers in launch-readiness.md.
* **Verified:** 15 evaluation cases + journey (integration, real PostgreSQL), rule/validator unit tests, Vitest, e2e
  journey of 17 steps on the disposable stack, desktop/phone screenshots reviewed. Bugs found by the tests and fixed:
  "equal weighting" not recognised; infeasible per-stock caps were proposable; tool failures were not persisted in the
  activity log; company context accepted symbols outside the session; candidate table buried the shortlist under
  excluded rows; lowercase hypothesis labels.
* **Not verified:** live Anthropic calls (no key); explanation quality with users; German phrasing.
* **Known gaps:** no in-workflow history download, backtest/ML tools, or monitoring step (roadmap §0); sessions are kept
  until the user deletes them (no retention policy).

## 2026-10-15 (2): stock-detail panel and company descriptions

* **Panel too small – root cause:** the stock browser opened a right-hand `Sheet` limited to `sm:max-w-xl` (576 px) with a
  fixed 220 px chart. Replaced by `components/stock-detail-dialog.tsx`: a centered dialog of `min(68vw, 1280px)` ×
  `min(88vh, 960px)` from 1024 px, 94 % × 92 % on tablets, full screen on phones; one scroll area; chart height follows the
  viewport (240–520 px). Measured in Chromium: 1440×900 → 979×792 (68.0 % × 88.0 %); 1920×1080 → 1280×950 (66.7 % × 88.0 %);
  768×1024 → 722×942; 390×844 → full screen.
* **Navigation:** labelled Previous / Next / Close buttons, "n of N in the current list", ←/→ keys, Escape and outside
  click close; order = the list as displayed (server-side filters, sort, current page); no wraparound (buttons disabled at
  the ends and for a stock that left the list); the selection and filters are untouched. The panel body is keyed by
  symbol and every query checks the symbol of its data, so a slow response for the previous stock cannot appear.
* **Description empty – root cause:** `Asset.Description` was never written by any import or provider (code
  inspection: no code path assigns it; the seed CSVs have no description column), so the panel only ever showed
  "No company description…". Fixed with catalogue article
  references + Wikipedia summaries + a profile cache (see [market-data.md](market-data.md#company-descriptions)).
* **Bugs found by the new tests and fixed:** a first failed profile fetch was reported as "Available" (enum default);
  cached simulated text would have been served by the real provider after switching sources.
* **Verified:** unit (Wikipedia parsing, references, CSV import, Max range), integration (`CompanyProfileTests`: cache,
  not found, error + retry window, no reference, source switch, auth), Vitest (`stock-detail-dialog.test.tsx`: open, size
  classes, Previous/Next/boundaries, Close/Escape, filtered list, fallback, independent failures, stale response), e2e
  (`stock-detail.spec.ts` on the disposable stack), opt-in live smoke (real Wikipedia for AAPL, SAP, Toyota via de→en), and
  a browser check of real descriptions (local API with Wikipedia enabled on the disposable e2e database).

## Pass of 2026-10-15: watchlist, financial news, reality check

### Baseline (before changes, branch `worktree-master-challenge` from `main` 4b4d563)

* **Broken:** a clean checkout did not build (25 errors). `.gitignore` contained `data/`, which macOS matches
  case-insensitively, so `src/PortfolioOptimizer.MachineLearning/Data/{Dataset,MarketPanel}.cs` were never committed.
  The same latent risk existed in `.dockerignore` (`**/data`). Fixed first (both rules anchored to the API's runtime folder).
* **Working (re-verified):** after that fix 104 unit, 40 ML, 55 integration, 50 Vitest tests passed; lint 0 errors; build OK.
* **Missing:** watchlist, financial news, per-stock price history ranges, event/price comparison, a user-facing
  robustness analysis of optimization results, a security page per stock.
* **Not verifiable here:** licensed data, deployment beyond the local stack, real users.
* **Environment issue found:** `podman compose --build` hung because Docker Desktop's credential helper
  (`credsStore: desktop`) blocks when Docker Desktop is not running; worked around with an empty `DOCKER_CONFIG`
  (documented in testing.md and AGENTS.md; the user's global config was not changed).

### Implemented and verified

| Area | What | Evidence |
|---|---|---|
| Watchlist | owner-scoped entries (unique per listing), add/remove/list, bulk + single refresh, period change, sparkline, history download on add | `WatchlistTests` (6), `PriceHistoryTests` (7), e2e journey D incl. persistence across sign-in |
| Price history | `/stocks/{symbol}/history` 1M–5Y, adjusted/raw basis never mixed, gaps reported, 1D honestly unsupported | unit + integration tests; screenshots desktop/mobile |
| Stock page | `/stocks/:symbol`: price + provenance, chart, company news, watch/select actions | e2e journey D |
| Financial news | Yahoo company news (provider tags only), Fed/ECB/BoE/BoJ RSS, shared storage, URL dedup + syndication merge, keyword categories with basis, relevance points with reasons, filters (view, category, market, dates, publisher, search, watchlist, symbol), source status, images off by default | `NewsRulesTests`, `NewsTests`, `NewsProviderFailureTests`, live smoke (real Yahoo + 4 feeds parsed on 2026-10-15), e2e journey E |
| Event comparison | reference close before publication in exchange time, +1/+5/+20 trading days vs benchmark on identical dates, overlapping-news caveat, no causal claim | `EventPriceComparisonTests` (hand-built NY series), `NewsTests` |
| Reality check | concentration, risk shares, diversification ratio, stress correlation, in/out-of-sample, sensitivity re-solves, costs, labelled findings, next steps, limitations | `DiversificationMathTests` (closed forms), `RealityCheckTests` (volatility equals the run's to 1e-6, ownership), e2e journey F |
| Docs | watchlist, financial-news, portfolio-reality-check, roadmap, launch-readiness (incl. regulatory questions), decisions D-15…D-19, AGENTS working rules | this docs set |

### Journeys exercised (e2e stack, simulated data)

A registration/approval/sign-in, B stock selection and refresh, C optimization with interpretation, D watchlist
(add → history ranges incl. 1D message → company news → event comparison → sign-out/in → remove), E news (views,
official source, attribution, link target, watchlist empty state, source disclosure), F reality check, H admin overview
and "Admin Investor" label. Additional screenshot review at 1440 px and 390 px found and fixed: cramped price-history
header on phones, unlabeled date filters, "Stock selection" highlighted on stock pages, missing quote provenance on phone
watchlist rows, squeezed sensitivity table, "35.4 %" vs "35.4%" formatting.

### Data safety

No command in this pass wrote to the development database: all tests used per-class Testcontainers databases or the
disposable e2e stack. The two new migrations only add tables and indexes; they apply on the next `migrate`.

### Known gaps

Unofficial company-news source (personal use), sparse non-US news, no licensed disclosure feeds, unevaluated keyword
classifier, no notifications, no holiday calendars, reality-check sensitivity limited to four assumption changes,
out-of-sample section empty until 20 trading days after a run. See limitations.md and roadmap.md.

## Pass of 2026-10-14

Audit, fixes and remaining work of the 2026-10-14 "audit, repair, enhancement and QA" pass. The earlier platform
upgrade (PostgreSQL, authentication, ML, comparisons) is described in [audit.md](audit.md) (baseline before that
upgrade) and [final-report.md](final-report.md).

## 1. Baseline audit (2026-10-14, before this pass)

Runtime checked in the browser (Vite dev server + compose API/PostgreSQL), database inspected directly, providers
probed with the configured key.

**Working:** sign-in and administrator approval; owner-scoped portfolios, optimization runs, backtests, ML experiments
and comparisons; S&P 500 catalogue browsing with temporary selection; mean-variance optimizer with five objectives;
ML engine (four model families, purged chronological validation, explainability, walk-forward backtests); strategy
comparison on a shared simulator; 153 backend tests, 31 frontend unit tests, 9 e2e tests passing.

**Confirmed bugs (with reproduction):**

| # | Bug | Reproduction | Status |
|---|---|---|---|
| B1 | Test accounts in the administrator view | Run Playwright against the dev stack → Users shows `applicant-…@e2e.test` accounts (11 found in the dev DB, plus 64 audit events) | **Fixed**: purged; e2e isolated; `.test` accounts hidden and purgeable |
| B2 | Stock prices not loaded automatically | Sign in, open Stock discovery → only the 11 tracked stocks have prices; others "No prices yet" until a manual history download | **Fixed**: sign-in refresh cycle + page refresh |
| B3 | International symbols would break | `YahooFinanceProvider.ToYahooSymbol("SAP.DE")` → `SAP-DE` (replaced every dot) | **Fixed**: `SymbolMapper` |
| B4 | Alpha Vantage assumes USD | `AlphaVantageProvider` hard-coded `"USD"` for every series/quote; London quotes are in pence | **Fixed**: venue currency, pence conversion, unsupported markets reported |
| B5 | London prices in pence | Yahoo returns `GBp`; the asset would be rejected (currency mismatch) or shown 100× too high | **Fixed**: `CurrencyUnits` |
| B6 | No per-stock refresh | — | **Fixed**: refresh icon per row and in the detail panel |
| B7 | Yahoo batch occasionally rejected (HTTP 400) | Repeated sign-ins → one batch of 20 Tokyo stocks failed while the same request succeeded seconds later | **Fixed**: retry once, then per-symbol fallback (unit-tested) |
| B8 | ML experiment on a non-US selection failed | DAX stocks + default benchmark SPY → mixed currencies; with ^GDAXI → "benchmark has 0 stored prices" | **Fixed**: currency rule with automatic benchmark switch; missing history downloaded before the job |
| B9 | Coverage warning stale after "Fetch prices" | Fetch prices for new stocks → Optimize page still says "fewer than 61 prices" | **Fixed**: fetch waits for the job and refreshes all stock data |
| B10 | `purge-test-data` hung in a container on refusal | `podman compose run --rm migrate purge-test-data` (Production) → unhandled exception, container never exits | **Fixed**: exit code 1 with message |
| B11 | Mobile stock page unusable | 390 px wide: filters fill the first screen, price column off-screen | **Fixed**: collapsible filter, compact table |

**Missing functionality (now implemented):** DAX 40/DAX 30/CAC 40/FTSE 100/Nikkei 225 universes; market → index →
sector navigation; quote provenance (delayed/close/cached/stale/unavailable); strategy explanations and result
interpretations; glossary; personalized header ("Admin Investor"); admin overview with market-data health.

**Security / data-integrity concerns found:** test data in the real database (B1); e2e runs could target any stack;
nothing exposed secrets (verified: key never in responses, logs redact it).

## 2. Database cleanup performed

* Environment: Development compose stack, database `portfolio` (verified before deleting).
* Backup taken first: `~/Desktop/CODE/PortfolioOptimizer-backups/portfolio-before-test-purge-20261014-201528.dump`.
* Removed (one transaction, audited as `admin.test_data_purged`): 11 accounts `applicant-*@e2e.test` (they owned no
  data) and 64 audit events (54 performed by them, 10 approvals of them). A second dry run found 0.
* Kept as ambiguous/genuine: the administrator's runs from 13–14 Oct (1 optimization, 2 backtests, ML experiments
  including the evaluation runs cited in the final report, 1 comparison, 1 paper trade) and the administrator's
  sign-in audit events (some caused by test runs, indistinguishable from real sign-ins).
* Also removed: 2 duplicate instruments (`BRK.B`, `BF.B`) created minutes earlier by the first universe import, before
  the symbol convention was fixed (no prices, no references).

## 3. Definition of done

| Criterion | Status | Evidence |
|---|---|---|
| Prices load automatically after sign-in | Done | sign-in cycle refreshed 914/916 instruments in 29 s (2 delisted); integration test `SignIn_StartsOneSharedRefreshCycle…`; e2e `stock selection loads prices automatically` |
| Working refresh control per stock | Done | row Refresh button + detail button; integration + e2e tests |
| US, DE, FR, UK, JP universes from maintainable sources | Done | 503 / 40 + 30 historical / 40 / 100 / 224; builder script, admin upload, override directory |
| Availability, timestamps, currencies, caching, provider limits shown correctly | Done | quote states; admin overview; [market-data.md](market-data.md) |
| Test artifacts removed and hidden from administrators | Done | section 2; admin list/overview exclude `.test` |
| Tests cannot pollute genuine data | Done | `scripts/e2e.sh` + environment guard (verified it refuses the dev stack); per-class integration databases |
| Explanations + interpretations for every mathematical strategy | Done | 5 guides; `interpretOptimization` |
| Explanations + validation + interpretation for every ML strategy | Done | 4 model guides + portfolio construction; `interpretMlExperiment` |
| Comparison explains math vs ML vs equal weight vs benchmark | Done | guide + `interpretComparison` |
| User name top-left; administrator "Admin Investor" | Done | header; unit + e2e tests |
| Browser review with fixes | Done | journeys below |
| Tests executed and recorded | Done | [testing.md](testing.md#results-2026-10-14) |
| Docs + `AGENTS.md` describe the real system | Done | this docs set |
| No secrets exposed | Done | key only server-side; admin shows "Key configured"; tests assert no secrets in overview |
| No unsupported claims | Done | quotes never "live"; ML results reported with t-statistics and baselines |

## 4. User journeys reviewed in the browser

Sign-in page → personalized header → stock selection loading cached prices then refreshing → market/index/sector
filtering (DAX 40 vs DAX 30 historical, Japan search "Toyota") → single refresh → detail panel → selection of six DAX
stocks → history download → optimization (EUR, max Sharpe) with interpretation → ML experiment on the same stocks
(benchmark switched to ^GDAXI, history downloaded first) with interpretation → strategy comparison (equal weight won;
interpretation states it) → strategy guide and glossary → admin overview → mobile layout (390 px). Issues found and
fixed: B7–B11, ticker-first sort putting Tokyo codes first (default now company name), inconsistent "All markets"
count, cut-off admin table, Vite failing on the symlinked `node_modules`.

## 5. Known limitations and open items

* No point-in-time index membership (survivorship bias); ISINs unavailable from the sources.
* Yahoo is unofficial; Alpha Vantage free tier cannot cover the catalogue (25 requests/day) and has no Tokyo data.
* No FX conversion: analyses are single-currency; paper portfolios need the stocks' currency.
* Sector mapping across classification schemes is approximate.
* No CI pipeline; e2e needs Podman/Docker locally.
* Backup/restore procedure documented but not rehearsed end to end.
* The repository sits in an iCloud-synced folder; see [testing.md](testing.md#macos-note-icloud-and-node_modules).
