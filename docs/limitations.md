# Known limitations & future enhancements

## Scope
- Research and paper trading only. No broker connectivity; no real orders. Not investment advice.
- **No result in this application shows that a strategy is profitable.** All real-data ML experiments run during
  development (10 US large caps; 6 DAX stocks) had test-period ICs indistinguishable from zero (|t| < 1) and negative
  out-of-sample R²; in the comparisons, equal weight had the best Sharpe ratio. See
  [final-report.md](final-report.md) and [implementation-status.md](implementation-status.md).

## Portfolios
- Transactions are recorded in time order only: no back-dating before the latest booking and no import of historical
  transactions; trades cannot be reversed (record the opposite trade).
- Performance is time-weighted from the first booking; no money-weighted return and no combined return across portfolios
  (the overview shows value and P/L against net contributions only). Dividends count only when recorded.
- Backtests, ML experiments and strategy comparisons belong to the user, not to a portfolio.
- The AI assistant uses a portfolio's currency and save target, not its holdings.

## Data
- Yahoo Finance is an unofficial endpoint (personal, non-commercial use; may break or throttle without notice).
  Stooq is blocked by a bot challenge and not supported. Alpha Vantage was verified with the configured free key
  (US, Xetra, Paris, London quotes; 2026-10-14).
- The universes (S&P 500, DAX 40, DAX 30 historical, CAC 40, FTSE 100, Nikkei 225, SMI, IBEX 35, FTSE MIB, OMX
  Stockholm 30, OMX Copenhagen 25, S&P/TSX 60, S&P/ASX 50, Hang Seng, NIFTY 50, Straits Times and the twenty markets added
  2026-10-25, see market-data.md) are snapshots of Wikipedia
  constituent tables (CC BY-SA). There are **no point-in-time constituents** (the DAX 30 list is one fixed historical
  composition), so every backtest, ML evaluation and comparison is subject to **survivorship bias**. ISINs are provided
  only for the FTSE MIB. Cross-market sectors are an approximate mapping onto GICS-style groups; for the Straits Times
  Index and the Hang Seng "Commerce & Industry" members the sector is a maintainer assignment (the sources list none).
- Türkiye's BIST 100 file shows the members of August 2025 (Turkish Wikipedia, 96 of 100), not today's: quarterly
  rebalancings since then are missing until an administrator uploads a newer list. The BIST 30 is a benchmark only –
  no free member list exists (D-50).
- The index-ETF lists of twenty markets are curated (1–2 funds per market, checked 2026-10-24/25), not a complete
  ETF catalogue.
- Markets added 2026-10-25: several Wikipedia tables predate corporate events (the Mexican and Brazilian lists most of
  all); renamed members point to today's symbol and delisted ones are left out, but an index's current composition may
  differ. ATX, WIG20 and FTSE/JSE Top 40 tickers and the ISEQ 20, SSE 50 and LQ45 sectors are maintainer assignments.
  Hungary (BUX) and Iceland (OMX Iceland 15) have no benchmark – the price provider has no index history – and Poland
  and Thailand use a local index ETF as benchmark (WIG20 total return; SET50). The provider labels most BUX shares as
  funds and quotes Graphisoft Park (`GSPARK.BD`) with HUF although it trades in EUR: its quotes are refused (daily
  history arrives in EUR), as for the USD-traded Jardine listings in Singapore. The Philippines is not supported (no
  provider data). Wikipedia tables can lag index reviews (e.g. the ASX 50 table had 49 rows and listed a fund, removed).
- The background map shows where a security is listed (exchange), not its headquarters or revenue footprint. Outlines are
  Natural Earth 1:50m, simplified (≈0.07°); frames are fixed regions per market.
- Trading sessions of the newer markets are the regular continuous sessions without lunch breaks (Hong Kong, Singapore,
  Shanghai, Jakarta), weekday differences (Tel Aviv, Jakarta Fridays) or holiday calendars; they only label quote times.
- Alpha Vantage (configured free key): 25 requests/day, no Tokyo, no index levels – Yahoo remains the default.
- No FX conversion: each analysis uses stocks of one currency; paper portfolios need the stocks' currency.
- Quotes for all ~920 catalogue instruments are refreshed at sign-in; daily *history* is downloaded on demand (and
  automatically before ML experiments/comparisons), so most stocks have a current price but no history until used.
- Quotes are end-of-day or delayed, never real-time.
- No exchange holiday calendar, dividends not credited to the paper portfolio, splits after
  purchase not applied to paper holdings.
- Adjusted closes reflect adjustments known at download time (data vintage), not as originally published.

## Company descriptions
- From Wikipedia (CC BY-SA 4.0, attributed): encyclopedia text, not an issuer profile; it can lag corporate changes
  and is refreshed at most every 30 days. Listings without a linked article (about 330, AMIR-62) show the business
  summary of their Yahoo Finance profile instead: issuer-style text from an unofficial API (personal, non-commercial use,
  may stop working), in English only; a listing Yahoo has no summary for still shows "currently unavailable". The stock-detail panel navigates within the current page of the stock list (50 rows).

## Analyst data
- From the unofficial Yahoo quote-summary API, which needs a session cookie and crumb: it may stop working or change
  without notice (failures keep the earlier data with a note). Personal, non-commercial use only.
- Only one month of rating counts is kept – the latest with ratings, which can be a few months old for thinly covered
  companies (owner's choice, AMIR-61) – so no history of how opinions moved. Many smaller listings (e.g. Budapest,
  Istanbul, Seoul, Kuala Lumpur) have no analyst coverage at the source at all (about 120 of 2,221 companies on
  2026-12-02, plus 110 the source does not know); rating changes are
  kept from 2026-12-02 on as returned by the source, mostly for US companies only. The price-target horizon is not stated
  by the source. Third-party opinion, shown for information only and never used in any calculation (D-70).

## Company figures (fundamentals)
- From the unofficial Yahoo fundamentals API (personal, non-commercial use): at most four fiscal years and five quarters
  per request, no publication dates – fine for display, but any later use in backtests or ML must assume a reporting lag
  to avoid look-ahead. History is kept from 2026-11-25 on (AMIR-41), so older periods only accumulate from then;
  `FirstSeenAtUtc` is when Matrix first retrieved a value, not when it was published. Long history (≈ 10 years, with
  filing dates) would need SEC EDGAR (US companies only), which is not wired in.
- The accounting card shows amounts in the reporting currency only (no conversion), so companies reporting in different
  currencies are not directly comparable there; quarterly figures cover about five quarters, so quarterly revenue growth
  is against the previous quarter (seasonal swings included) rather than the same quarter a year earlier. Forward P/E is the source's analyst estimate.
- About 3.7 M stored values for the catalogue (≈ 0.9 GB estimated, from the 2026-11-25 probe) and four requests per
  listing; refreshed daily like before, although statements change quarterly.
- Amounts are converted into the list's price currency with the latest reference rate, also for past fiscal years (a
  comparison, not the rate of the period). Currencies without an ECB rate (e.g. GEL) stay unconverted, so those rows are
  not directly comparable. Columns are not sortable. P/E is the source's trailing figure and can lag the latest close.
- ROIC uses book invested capital (debt + equity, cash not deducted) and the effective tax rate; not meaningful for banks
  and insurers (shown as "—"). Market cap is the source's figure and can lag the latest close.

## Stock labels
- Labels compare a stock only with the index members Matrix covers in its market, not with the whole exchange: there is no
  Small cap label (index members are roughly the large and mid caps), and markets with fewer than 10 comparable stocks (the Netherlands) get no
  ranked labels. Thresholds (30 %/70 %, 70 % coverage, three profitable years) are conventions, documented in
  F-CLS-001..008; Style and Quality are simplified versions of the MSCI methods (no forward earnings, growth rates or
  earnings variability).
- Labels are current only: they are recomputed from today's figures and the history of labels is not kept, so they must
  not be used to judge past decisions (look-ahead). The source publishes no dates for its figures; a stale figure (older
  than the freshness limits) gives no label rather than an old one. A company without a dividends-paid figure gets no
  dividend label (absence is not read as zero).

## News
- Company news comes from Yahoo's unofficial search (personal, non-commercial use) and is linked to stocks only via
  Yahoo's own ticker tags: non-US coverage is sparse and untagged articles are missing. No summaries from that source.
- Official feeds: the Fed, ECB, Bank of England and Bank of Japan; statistics releases of BEA, ONS (economic titles only)
  and Eurostat. Not covered: BLS (blocks automated clients), Japan's statistics bureau (no feed), non-US issuer
  disclosures, licensed newswires. Alpha Vantage news is premium for the configured key.
- SEC EDGAR filings are off until the operator's contact is configured and have not been checked against the live
  service yet. Release figures (actual, previous) are not extracted; no source provides forecasts.
- Yahoo tags many single-stock articles with an index as well; such articles count as company news, so the Market-wide
  supply depends on articles tagged only with market instruments.
- The scheduled company set covers held, watched and curated listings only (curated list empty until chosen), so Company
  News and the company part of Latest show only the viewer's own listings until a curated list exists.
- The Company news section of a stock page still lists the articles tagged with that listing from the article feed,
  whoever's interest caused them to be fetched (it shows only the stock being looked at).
- Market stories reach Latest when fresh and tagged with two or more market instruments; single-instrument market news
  stays in Market-wide. Articles stored before 2026-11-08 have no stored provider tags and cannot earn that point.
- Story grouping is a word-overlap rule: differently worded reports of one event can stay separate, and two events
  about one company with similar headlines within 36 hours can be merged. Not evaluated against a labelled sample.
- Latest shows at most two stories per company per page; further ones of that page are skipped there (Company News
  shows them).
- Categories and event types from keywords are unevaluated; the relevance indicator is unvalidated and never a price
  prediction. Articles stored before 2026-11-08 are reclassified under rules version 2 without their provider tags (not
  stored then), so their scope and market area rest on linked listings and category only; each history row says so.
  Stories are not regrouped after a reclassification.
- Central-bank rate decisions are recognised by each bank's usual decision-release title (rules version 3, checked against
  the feed items of 2026-07 to 2026-11): a renamed title or a decision announced under another title is missed.
- Entity links (indexes, rates, currencies, commodities, central banks, statistics offices) come from a reviewed list:
  provider tags not on it stay unlinked, articles stored before 2026-11-08 have only source links (no stored tags), and
  simulated items are never linked to real institutions.
- Images are off by default (rights unverified). No notifications.
- Event comparisons use daily closes, regular session hours and no holiday calendar; they cannot show causation.

## Currencies
* Daily ECB reference rates (≈16:00 CET); market closes are not simultaneous with them; no intraday FX, spreads or FX costs.
* One cash balance per portfolio in its currency; no multi-currency cash, hedging or forwards; the portfolio currency is
  fixed after creation (a reporting currency can be chosen per view).
* Rates older than 4 days are not used: around long market closures values can be "not available" until new rates arrive.
* BGN is history-only (ECB rates until 2025-12-31; Bulgaria uses the euro since 2026-01-01): no current BGN conversions or BGN portfolios.
* A provider failure blocks re-fetching the same two-year chunk for an hour; until then stored rates are used (a timeout of
  the caller's wait does not – the download continues in the background, D-35).
* A web request waits at most 25 s for a long rate history: the first interactive analysis needing years of new rates may
  exclude stocks with a note; a later run (or any background job, which waits up to 5 min) has them.
* Backtests: when an exchange is closed on the execution day (a holiday on that market only), the rebalance waits up to
  5 trading days for it; after a longer closure its stocks keep their units until the next rebalance. Execution prices
  are then up to a week later than the signal (still no look-ahead: the decision is fixed at the signal close). There
  is no exchange holiday calendar: a missing price for up to 10 days is read as a closure, a longer gap as "no longer
  trading" (the position is sold at its last price, which overstates what a delisting would return).
* The missing-data dialog covers ML experiments, backtests (custom and of an optimization), optimizations and strategy
  comparisons.
* Comparisons take exactly two optimizations, both of one portfolio. ML experiments created before 2026-10-24 have no
  portfolio until the owner links them (same currency only); unlinked experiments cannot be backtested from the Backtest
  page or compared. Custom backtests are not linked to a portfolio. A stock whose latest price stays old after a download
  (e.g. delisted) is offered again on the next check.
* ML experiments use only the benchmark's stored span. Missing benchmark history is downloaded only when it has fewer than
  300 prices, so a benchmark with 5 stored years limits an 8-year experiment to 5 years (the experiment says so); fetch
  older benchmark prices to use the full period.
* No Swiss market in the catalogue yet (CHF portfolios work; CHF stocks cannot be selected).
* Monitoring (scheduled reviews, alerts) is not implemented; review and rebalance are user-triggered.

## Matrix Pilot

* **No real model has run a cycle yet.** All automated tests use a scripted model; the e2e stack uses a deterministic
  test script (labelled "test script – not an AI"). The quality of real model decisions, cost per cycle and latency are
  unmeasured until a provider key is configured (`MatrixPilot:Provider`/`Model` or `Agent:Llm`).
* **Providers:** the Anthropic provider has not been exercised against the live API (no key available; it compiles
  against the official SDK and is covered by mock-based tests). The Gemini provider answered live with `gemini-3.8-flash`
  on a free-tier key in 9–36 s and the free tier rate-limits bursts (HTTP 429) – for a pilot a failed call fails the
  cycle unless a fallback model takes over (D-68), so a paid tier is still the reliable choice. The weekly live smoke
  test checks one structured Gemini answer.
* **OpenAI-compatible providers:** OpenAI answered one structured call live with `gpt-5.4-mini` on 2026-11-21
  (`LiveOpenAiSmokeTests`, opt-in); a full Pilot cycle on it has not run yet. Groq, OpenRouter, Mistral and Cerebras are
  untested against the live APIs (no keys; covered by tests on synthetic payloads in the documented shape). Whether a given free model follows the JSON
  schema, and whether its free quota fits a cycle of ~280 000 input tokens, is unknown until it runs – the model check
  only proves that the key and model id are accepted. Endpoints are fixed in `OpenAiCompatibleLanguageModel.Endpoints`.
* **Fallback attribution:** one model decides each cycle, but a pilot's live record can mix decisions of several models;
  the Decisions table names the model of each, the scorecard does not split by model.
* **Data the AI does not have:** fundamentals, valuation ratios, earnings, factor exposures, macro series and transaction
  cost models beyond the portfolio's bps + minimum fee do not exist in the platform; the tools say so rather than
  approximate. News reaches the model only as counts by event type (no text, by design).
* **Tool errors do not end a cycle:** a tool the model called with bad arguments returns its error to the model, which
  may decide on the remaining evidence (journaled). Failures of the platform's own steps (observation, the decision's
  risk and trade calculation, validation, booking) end the cycle without a trade.
* **Fit loop:** a proposal is sent back at most five times; the model may still not find a fitting portfolio (BLOCKED,
  nothing traded). Revisions cost model calls (about 6–20 per cycle).
* **Unconstrained portfolio:** hypothetical only – never traded, compared with fixed weights and no costs (F-PILOT-005);
  its catalogue is every listing with stored prices in the last 10 days (no FX check in the screen; series without a rate
  are left out of its risk figures).
* **Execution differences:** the portfolio's drift threshold and whole-share setting apply as for any proposal, so held
  weights can differ from the AI's proposal by rounding; both are stored and shown.
* **Drawdown pause** is checked at the start of each cycle (not intraday) and was not exercised end-to-end (needs a real
  loss in the live record); the check itself is a single comparison with the mandate threshold.
* **Point in time:** prices and news are filtered by date; fundamentals and revised macro data do not exist, so their
  revisions are not an issue yet. Provider history revisions (a corrected past close) are stored over the old value, so a
  decision's inputs are reproducible from the journal (results as given to the model, hash of the full result), not by
  re-querying the price table.
* **No notifications:** the platform has no notification channel; status changes, failures and pauses are visible in
  a portfolio's Pilot tab (Decisions timeline, Audit) and on Lens only.
* **No model comparison view yet:** two pilots on two portfolios with different models are recorded apart (model per
  cycle) and can be compared through the live record, but there is no side-by-side "Model A vs Model B" page.
* **Redis / caching:** none (by design, see performance.md); a cycle reads at most ~500 listings × 253 prices per screen.
* A cycle holds one worker; cycles of different pilots run one after another (fine for a few pilots; a busy multi-user
  deployment would need parallel workers with the same lease rules).

## Quant & ML
- Ranges per sector, market, currency and label (AMIR-66): the form's live check covers each kind alone (exact); the setup
  check (AMIR-67) adds nested ranges (a group whose stocks all lie in another group), any other clash between kinds is found
  by the solver and named afterwards (a re-solve that does not converge counts as "does not fit", so the named kinds can be
  too many). The setup check is guidance: prices can arrive between the check and Solve, and the holdings count and the
  minimum position size are only checked while solving (heuristic). It exists for Math Optimization only, not yet for ML
  Optimization. Group sizes in the form count the universe, not stocks later excluded for short
  history. Label ranges use today's labels and are left out of backtests and comparisons; ML Optimization's portfolio rule
  has sector limits only.
- Open quantitative risks are tracked in the [quant audit's risk register](quant/audit-2026-10-28.md#remaining-risk-register),
  notably: annualization assumes 252 observations a year, which a union calendar with Sunday sessions (Tel Aviv before
  2026) exceeds; the Overview "Total return" (on net contributions) is shown next to the benchmark's price return.
- Large universes optimize on the stocks that share a common window: recent listings and stocks whose prices stopped
  are left out (listed in the run's diagnostics), not modelled with shorter histories. At most 500 stocks per Math
  Optimization.
- The Portfolio Reality Check tests four assumption changes; it is not a full resampling/bootstrap analysis, and its
  out-of-sample section appears only once ≥ 20 trading days exist after the run's window.
- Expected returns for mean-variance are historical means. No Black–Litterman, factor models or robust optimization.
- Max-holdings / minimum-position constraints use a greedy heuristic, not mixed-integer optimization. No shorting
  or leverage. Proportional costs only (no market impact, no bid/ask model).
- ML features are price/volume based only; there are no fundamentals, earnings, news or alternative data.
- Test periods are short (20% of the history) and universes small, so metric uncertainty is large. The IC t-statistic
  uses non-overlapping dates, but nothing corrects for **multiple testing** across experiments a user may run.
- Hyperparameter grids are small and fixed per family; no nested cross-validation.
- Tree explanations (occlusion, split gain) are approximations; correlated features share or mask importance.
- Models are trained in-process and sequentially; large universes (hundreds of stocks × long histories) make
  experiments slow. Dense covariance math suits tens to a few hundred assets.

## Engineering
- One in-process background worker with three lanes (data, training, analysis) side by side, each sequential: a
  download can still wait behind the scheduled refresh, and an analysis started during a download uses the prices stored
  so far (the latest day may be missing for some stocks until the download finishes); a crash marks running jobs failed
  (queued ones resume).
  Multiple API instances would each run a worker; a shared queue is not implemented.
- Unsaved optimization results (D-80) live in the API process's memory: they are lost on a restart or after 24 hours, at
  most 40 per user are kept (the oldest goes), and with several API instances a request may reach one that does not hold
  the result. An unsaved ML Optimization keeps its model files in memory until Save.
- Model artifacts are stored on a local volume, not object storage.
- No e-mail confirmation, self-service password reset by e-mail or multi-factor authentication; an administrator resets
  forgotten passwords (one-time password, D-57).
- The backup/restore procedure in [deployment](deployment.md) is documented but was not rehearsed end to end.
- Playwright and integration (PostgreSQL) tests are not wired into CI; the `quant-maintenance` workflow (added
  2026-10-28, not yet run on GitHub) runs the knowledge checks and the .NET unit + ML suites only.
- macOS: when the repository lives in an iCloud-synced folder (`~/Desktop`, `~/Documents`), iCloud can offload
  `node_modules` files, making Node tooling extremely slow or time out. Keep the repository outside synced folders.

## Future enhancements
- Point-in-time constituent data and delisted securities from a licensed vendor; fundamentals.
- Nested/rolling cross-validation, multiple-testing adjustments, confidence intervals for strategy metrics
  (block bootstrap).
- Dividends and splits in the paper portfolio; FX conversion; holiday calendars.
- Shared job queue and object storage for horizontal scaling; OpenID Connect and MFA.
- CI for integration (Testcontainers) and Playwright tests (unit + ML run in `quant-maintenance`).
