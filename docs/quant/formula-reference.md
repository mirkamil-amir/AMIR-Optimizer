# Quantitative formula reference

The canonical list of every significant formula Matrix computes, with where it lives, how it is tested and what was
verified. `python3 scripts/quant/maintain.py validate` parses this file: each entry's metadata table must name existing
code symbols, tests and skills, and every file in the quantitative code paths
(`scripts/quant/manifest.json`) must be referenced by an entry or listed as formula-free. The generated index
[`formula-index.json`](formula-index.json) must be regenerated (`maintain.py index --write`) when an entry changes.

How to read an entry: **Status** uses the audit categories (see [audit](audit-2026-10-28.md#classification)); **Code** lists
`path#Symbol` (the symbol must appear in the file); **Tests** lists `Class.Method` (.NET) or a test file path; **Verified**
is the date of the last independent check. Conventions shared by all entries are in [Conventions](#conventions). All
quantities are fractions (0.05 = 5 %) unless stated otherwise.

## Conventions

* **Trading days per year:** $A = 252$ (`AnalyticsConventions.TradingDaysPerYear`), used for every annualization.
* **Returns:** daily simple returns of adjusted closes (total return) for statistics; raw closes for paper-portfolio
  valuation and simulated fills. A "daily" return spans consecutive observations of the date grid in use (intersection
  grid for estimation, union calendar for backtests), not necessarily consecutive calendar days.
* **Risk-free rate:** an annual user assumption $r_f$ (default 4 %), converted to a daily rate by simple division
  $r_f/A$ – not compounded; ex-ante figures use $r_f$ directly.
* **Sample statistics:** $n-1$ denominators (sample variance/covariance), except where an entry states otherwise
  (Sortino downside deviation, Ledoit–Wolf internals).
* **Currency:** every series that combines instruments is first converted into one analysis currency with dated ECB
  reference rates (F-FX-003); identity conversion when native = base.
* **Undefined values** are `MetricValue.Unavailable(reason)` / `null` with a reason – never NaN, ∞ or 0 as a stand-in.

---

## Returns and performance

### F-RET-001 · Simple daily return

| Field | Value |
|---|---|
| Status | Verified correct |
| Code | `src/PortfolioOptimizer.Optimization/Statistics/ReturnCalculator.cs#SimpleReturns` |
| Tests | `MetricsTests.SimpleReturns_AreComputedFromConsecutivePrices`; `MetricsTests.SimpleReturns_RejectNonPositivePrices` |
| Skills | quant-formulas |
| Verified | 2026-10-28 |

$r_t = P_t / P_{t-1} - 1$ for consecutive observations $P_{t-1}, P_t > 0$ of one series. Dimensionless, per observation
interval. Non-positive or non-finite prices throw (never skipped silently). Callers: every statistic below.

### F-RET-002 · Log return

| Field | Value |
|---|---|
| Status | Verified correct |
| Code | `src/PortfolioOptimizer.Optimization/Statistics/ReturnCalculator.cs#LogReturns` |
| Tests | `MetricsTests.LogReturns_SumToLogOfTotalGrowth` |
| Skills | quant-formulas |
| Verified | 2026-10-28 |

$\ell_t = \ln(P_t/P_{t-1})$. Implemented and tested but **not used by any analysis** (all statistics use simple returns);
kept for teaching. Using it for portfolio aggregation would be wrong ($\ell_p \ne \sum w_i \ell_i$).

### F-RET-003 · Cumulative return and wealth index

| Field | Value |
|---|---|
| Status | Verified correct |
| Code | `src/PortfolioOptimizer.Optimization/Statistics/ReturnCalculator.cs#CumulativeReturn`; `src/PortfolioOptimizer.Optimization/Statistics/ReturnCalculator.cs#WealthIndex` |
| Tests | `MetricsTests.CumulativeReturn_Compounds`; `DiversificationMathTests.History_DrawdownAndCumulativeReturn_ByHand` |
| Skills | quant-formulas |
| Verified | 2026-10-28 |

$R_{0,T} = \prod_{t=1}^{T}(1+r_t) - 1$; wealth index $W_0 = 1$, $W_t = W_{t-1}(1+r_t)$. Holding-period return of a value
series $V$ is $V_T/V_0 - 1$, identical when $r_t = V_t/V_{t-1}-1$.

### F-RET-004 · Return-matrix alignment and common window

| Field | Value |
|---|---|
| Status | Correct under documented assumptions |
| Code | `src/PortfolioOptimizer.Optimization/Statistics/ReturnMatrix.cs#Build`; `src/PortfolioOptimizer.Optimization/Statistics/CommonWindow.cs#Choose` |
| Tests | `MetricsTests.ReturnMatrix_AlignsOnCommonDates`; `CommonWindowTests.RecentListing_IsLeftOut_SoTheOthersKeepTheirWindow`; `CommonWindowTests.StaleHistory_IsLeftOut`; `CommonWindowTests.LeavesOutOnlyAsFewAssetsAsNeeded` |
| Skills | quant-formulas; optimization-backtesting |
| Verified | 2026-10-28 |

Dates = intersection of all assets' observation dates; returns are computed on that grid, so each row spans the same
interval for every asset and the sample covariance stays PSD (no pairwise-complete estimation, no forward fill).
Assumption: across markets with different holidays a "daily" return can span two sessions for some assets.
`CommonWindow` first drops assets whose prices end > 10 days before the latest, then the fewest most recent listings
needed for a target window (binary search, monotone). Exclusions are reported, never filled.

### F-PERF-001 · Annualized arithmetic mean return (expected return input)

| Field | Value |
|---|---|
| Status | Correct under documented assumptions |
| Code | `src/PortfolioOptimizer.Optimization/Statistics/PerformanceMetrics.cs#AnnualizedMeanReturn`; `src/PortfolioOptimizer.Optimization/Statistics/CovarianceEstimator.cs#Estimate` |
| Tests | `IndependentFormulaTests.SampleCovariance_IsSymmetricPsd_AndAnnualizedBy252`; `IndependentFormulaTests.ArithmeticAnnualReturn_IsAtLeastTheGeometric` |
| Skills | quant-formulas; optimization-backtesting |
| Verified | 2026-10-28 |

$\hat\mu_i = A \cdot \frac{1}{T}\sum_t r_{t,i}$. Annual units, arithmetic (exceeds the geometric rate by ≈ σ²/2). A
historical estimate with large sampling error (standard error ≈ σ/√years), labelled "not a forecast" in the UI.

### F-PERF-002 · Annualized geometric return (CAGR)

| Field | Value |
|---|---|
| Status | Potential defect requiring more evidence |
| Severity | Medium |
| Code | `src/PortfolioOptimizer.Optimization/Statistics/PerformanceMetrics.cs#AnnualizedReturn` |
| Tests | `MetricsTests.AnnualizedReturn_IsGeometric` |
| Skills | quant-formulas |
| Verified | 2026-10-28 |

$\text{CAGR} = \left(\prod_t (1+r_t)\right)^{A/n} - 1$, $n$ = number of returns. Time is counted in observations, not
calendar days: on a union calendar of several markets with more than 252 dates per year (e.g. Tel Aviv's Sunday sessions
before 2026 combined with Mon–Fri markets) the exponent overstates elapsed years and the CAGR is understated (risk R-01;
not measured on stored data yet). Unavailable for $n<2$ or total loss. Portfolio history shows it only from 20 returns.

### F-PERF-003 · Annualized volatility

| Field | Value |
|---|---|
| Status | Verified correct |
| Code | `src/PortfolioOptimizer.Optimization/Statistics/PerformanceMetrics.cs#AnnualizedVolatility`; `src/PortfolioOptimizer.Optimization/Statistics/Descriptive.cs#SampleVariance` |
| Tests | `MetricsTests.AnnualizedVolatility_UsesSampleStdAndSqrt252` |
| Skills | quant-formulas |
| Verified | 2026-10-28 |

$\sigma = \sqrt{A}\, s$, $s^2 = \frac{1}{n-1}\sum (r_t-\bar r)^2$. Square-root-of-time scaling assumes uncorrelated daily
returns (an assumption, not an identity). The factor assumes 252 observations a year (see R-01 for union calendars).

### F-PERF-004 · Sharpe ratio (realized)

| Field | Value |
|---|---|
| Status | Verified correct |
| Code | `src/PortfolioOptimizer.Optimization/Statistics/PerformanceMetrics.cs#SharpeRatio`; `src/PortfolioOptimizer.Optimization/Backtesting/StrategyMetrics.cs#RollingSharpe`; `src/PortfolioOptimizer.Optimization/AnalyticsConventions.cs#DailyRate` |
| Tests | `MetricsTests.Sharpe_MatchesManualCalculation`; `MetricsTests.Sharpe_WithZeroVolatility_IsUnavailable`; `IndependentFormulaTests.Sharpe_UsesSimpleDailyRiskFreeRate` |
| Skills | quant-formulas |
| Verified | 2026-10-28 |

$\text{SR} = \sqrt{A}\,\frac{\bar r - r_f/A}{s}$ – the period Sharpe ratio scaled by $\sqrt A$ (numerator × A, denominator
× √A: compatible units). Unavailable when $s < 10^{-14}$. Rolling version: same on a trailing window. Reference:
Sharpe (1994), "The Sharpe Ratio", *Journal of Portfolio Management* 21(1).

### F-PERF-005 · Ex-ante Sharpe ratio

| Field | Value |
|---|---|
| Status | Verified correct |
| Code | `src/PortfolioOptimizer.Optimization/Portfolio/PortfolioMath.cs#Sharpe` |
| Tests | `OptimizerTests.MaximumSharpe_InteriorSolution_MatchesTangencyPortfolio` |
| Skills | quant-formulas; optimization-backtesting |
| Verified | 2026-10-28 |

$(\mathbf w^\top\hat{\boldsymbol\mu} - r_f)/\sqrt{\mathbf w^\top\hat\Sigma\mathbf w}$ with annual inputs; null for σ ≤ 1e-12.
Cash ($1-\sum w$) earns 0, so the full $r_f$ hurdle applies to the invested part (conservative).

### F-PERF-006 · Sortino ratio

| Field | Value |
|---|---|
| Status | Correct under documented assumptions |
| Code | `src/PortfolioOptimizer.Optimization/Statistics/PerformanceMetrics.cs#SortinoRatio` |
| Tests | `MetricsTests.Sortino_UsesDownsideDeviationOnly` |
| Skills | quant-formulas |
| Verified | 2026-10-28 |

$\sqrt{A}\,(\bar r - m)/\text{DD}$, $m = r_f/A$, $\text{DD} = \sqrt{\frac1n\sum_t \min(0, r_t-m)^2}$ over **all** $n$
observations (Sortino & Price 1994 target semideviation; population denominator by convention). Unavailable with no
downside.

### F-PERF-007 · Tracking error

| Field | Value |
|---|---|
| Status | Verified correct |
| Code | `src/PortfolioOptimizer.Optimization/Statistics/PerformanceMetrics.cs#TrackingError` |
| Tests | `IndependentFormulaTests.TrackingErrorAndInformationRatio_ByHand` |
| Skills | quant-formulas |
| Verified | 2026-10-28 |

$\text{TE} = \sqrt{A}\, s(r^p_t - r^b_t)$ on aligned series (throws when lengths differ).

### F-PERF-008 · Information ratio

| Field | Value |
|---|---|
| Status | Verified correct |
| Code | `src/PortfolioOptimizer.Optimization/Statistics/PerformanceMetrics.cs#InformationRatio` |
| Tests | `IndependentFormulaTests.TrackingErrorAndInformationRatio_ByHand` |
| Skills | quant-formulas |
| Verified | 2026-10-28 |

$\text{IR} = A\cdot\overline{(r^p-r^b)}/\text{TE}$ (arithmetic active return; unavailable when TE ≈ 0).

### F-PERF-009 · Beta

| Field | Value |
|---|---|
| Status | Verified correct |
| Code | `src/PortfolioOptimizer.Optimization/Statistics/PerformanceMetrics.cs#Beta` |
| Tests | `MetricsTests.Beta_OfScaledBenchmark_IsScale` |
| Skills | quant-formulas |
| Verified | 2026-10-28 |

$\beta = \widehat{\text{cov}}(r^p, r^b)/\widehat{\text{var}}(r^b)$ (OLS slope with intercept, both $n-1$). Unavailable for a
constant benchmark. No significance test is reported.

### F-PERF-010 · Drawdown and maximum drawdown

| Field | Value |
|---|---|
| Status | Verified correct |
| Code | `src/PortfolioOptimizer.Optimization/Statistics/PerformanceMetrics.cs#DrawdownSeries`; `src/PortfolioOptimizer.Optimization/Statistics/PerformanceMetrics.cs#MaxDrawdown` |
| Tests | `MetricsTests.MaxDrawdown_FindsPeakToTrough` |
| Skills | quant-formulas |
| Verified | 2026-10-28 |

$\text{DD}_t = V_t/\max_{s\le t} V_s - 1 \le 0$; $\text{MDD} = \min_t \text{DD}_t$ (negative fraction). Needs ≥ 2 values.

### F-PERF-011 · Time-weighted return of a portfolio's recorded history

| Field | Value |
|---|---|
| Status | Correct under documented assumptions |
| Code | `src/PortfolioOptimizer.Application/Analytics/PortfolioAnalyticsService.cs#GetPerformanceAsync` |
| Tests | `MultiPortfolioTests.Performance_RemovesDepositsAndWithdrawals_ButCountsDividends`; `MultiCurrencyTests.Performance_UsesTheRateOfEachDay_AndMatchesTheHoldingsView` |
| Skills | portfolio-accounting; quant-formulas |
| Verified | 2026-10-28 |

$V_t = \text{cash}_t + \sum_i q_{i,t}\,P^{raw}_{i,t}\,X_{i\to base,t}$; $r_t = (V_t - F_t)/V_{t-1} - 1$ with external flows
$F_t$ (deposits +, withdrawals −) at the **end** of day $t$; chained by F-RET-003. Dividends and standalone fees are
returns, not flows. A day without a usable rate for a held position is skipped and its flow moves to the next valued
day (never valued with a guessed rate). Assumption: end-of-day flow timing (a flow-weighted Dietz split is not used).
Benchmark: adjusted closes (total return) while the portfolio receives only dividends the user records – the
comparison is biased against the portfolio by the dividend yield (documented in the methodology text).

### F-PERF-012 · Return on net contributions ("Total return" card)

| Field | Value |
|---|---|
| Status | Correct under documented assumptions |
| Code | `src/PortfolioOptimizer.Application/Analytics/PortfolioAnalyticsService.cs#GetHoldingsAsync` |
| Tests | — |
| Skills | portfolio-accounting |
| Verified | 2026-10-28 |

$V_{now}/C - 1$ with $C = \sum$ deposits − withdrawals (account currency); 0 when $C \le 0$. Not time-weighted: with
later deposits it differs from F-PERF-011, yet it is shown next to the benchmark's price return since the first trade
(risk R-05). The UI hint states the definition. Gap: no test pins this formula.

### F-PERF-013 · Calendar-month returns

| Field | Value |
|---|---|
| Status | Verified correct |
| Code | `src/PortfolioOptimizer.Optimization/Backtesting/StrategyMetrics.cs#MonthlyReturns`; `src/PortfolioOptimizer.Optimization/Backtesting/BacktestEngine.cs#MonthlyReturns`; `src/PortfolioOptimizer.Application/Analytics/PortfolioAnalyticsService.cs#MonthlyReturns` |
| Tests | `IndependentFormulaTests.MonthlyReturns_ChainToTheTotalReturn` |
| Skills | quant-formulas |
| Verified | 2026-10-28 |

$V_{\text{last of month}}/V_{\text{last of previous month}} - 1$ (first month from the first value), so monthly returns chain
to the total return. Three copies of the same rule exist (duplication, risk R-08).

### F-PERF-014 · Excess annualized return over the benchmark

| Field | Value |
|---|---|
| Status | Correct under documented assumptions |
| Code | `src/PortfolioOptimizer.Optimization/Backtesting/StrategyMetrics.cs#Compute` |
| Tests | `StrategyComparisonTests.MathematicalVsMl_UsesSharedConventions_AndRanksFairly` |
| Skills | quant-formulas; optimization-backtesting |
| Verified | 2026-10-28 |

$\text{CAGR}_p - \text{CAGR}_b$ on the same dates (a difference of geometric rates, not the CAGR of active returns).

---

## Risk and statistics

### F-RISK-001 · Historical Value at Risk

| Field | Value |
|---|---|
| Status | Verified correct |
| Code | `src/PortfolioOptimizer.Optimization/Statistics/PerformanceMetrics.cs#HistoricalVaR`; `src/PortfolioOptimizer.Optimization/Statistics/Descriptive.cs#Quantile` |
| Tests | `MetricsTests.HistoricalVaRAndCVaR_UseEmpiricalTail`; `MetricsTests.VaR_WithTooFewObservations_IsUnavailable`; `IndependentFormulaTests.HistoricalVaR_UsesType7Quantile` |
| Skills | quant-formulas |
| Verified | 2026-10-28 |

$\text{VaR}_c = -Q_{1-c}(r)$, one day, positive loss fraction; $Q$ = empirical quantile type 7 (Hyndman & Fan 1996,
"Sample Quantiles in Statistical Packages", *The American Statistician* 50(4)): $h=(n-1)p$, linear interpolation.
Requires $n \ge \lceil 1/(1-c)\rceil$ (20 for 95 %). Historical simulation; no parametric VaR is implemented.

### F-RISK-002 · Historical expected shortfall (CVaR)

| Field | Value |
|---|---|
| Status | Correct under documented assumptions |
| Code | `src/PortfolioOptimizer.Optimization/Statistics/PerformanceMetrics.cs#HistoricalCVaR` |
| Tests | `MetricsTests.HistoricalVaRAndCVaR_UseEmpiricalTail`; `IndependentFormulaTests.HistoricalVaR_UsesType7Quantile` |
| Skills | quant-formulas |
| Verified | 2026-10-28 |

$-\text{mean}\{r_t : r_t \le Q_{1-c}\}$. With an interpolated quantile the tail holds $\lfloor h\rfloor+1$ observations,
not exactly $(1-c)n$ (small-sample convention; Acerbi–Tasche weighting is not used).

### F-RISK-003 · Risk contributions (Euler allocation)

| Field | Value |
|---|---|
| Status | Verified correct |
| Code | `src/PortfolioOptimizer.Optimization/Portfolio/PortfolioMath.cs#RiskContributions` |
| Tests | `OptimizerTests.RiskContributions_SumToOne`; `IndependentFormulaTests.RiskContributions_SatisfyEulerIdentity_ForNumericalGradient` |
| Skills | quant-formulas; optimization-backtesting |
| Verified | 2026-10-28 |

$\text{RC}_i = w_i(\Sigma\mathbf w)_i/(\mathbf w^\top\Sigma\mathbf w)$, $\sum_i \text{RC}_i = 1$; $\text{RC}_i\,\sigma_p =
w_i\,\partial\sigma_p/\partial w_i$. Negative = diversifying. Null when variance < 1e-16.

### F-RISK-004 · Diversification ratio and effective risk contributors

| Field | Value |
|---|---|
| Status | Verified correct |
| Code | `src/PortfolioOptimizer.Optimization/Portfolio/DiversificationMath.cs#Risk` |
| Tests | `DiversificationMathTests.Risk_UncorrelatedPair_MatchesClosedForm`; `DiversificationMathTests.Risk_PerfectlyCorrelated_HasNoDiversificationBenefit` |
| Skills | optimization-backtesting |
| Verified | 2026-10-28 |

$\text{DR} = \sum_i w_i\sigma_i / \sigma_p \ge 1$ (Choueifaty & Coignard 2008); effective contributors $1/\sum \text{RC}_i^2$
(null if any share is negative). Average/highest pairwise correlation over held positions (w ≥ 0.5 %).

### F-RISK-005 · Concentration: HHI and effective holdings

| Field | Value |
|---|---|
| Status | Verified correct |
| Code | `src/PortfolioOptimizer.Optimization/Portfolio/DiversificationMath.cs#Concentration`; `src/PortfolioOptimizer.Optimization/Backtesting/StrategyMetrics.cs#Compute` |
| Tests | `DiversificationMathTests.Concentration_UsesInvestedWeights_HhiAndEffectiveHoldings`; `DiversificationMathTests.EqualWeights_HaveEffectiveHoldingsEqualToN` |
| Skills | optimization-backtesting |
| Verified | 2026-10-28 |

On invested weights normalized to 1: $\text{HHI} = \sum \tilde w_i^2$, effective holdings $1/\text{HHI}$; backtests use the
same quantity $(\sum w)^2/\sum w^2$ without normalizing first (identical).

### F-RISK-006 · Correlation under stress

| Field | Value |
|---|---|
| Status | Correct under documented assumptions |
| Code | `src/PortfolioOptimizer.Optimization/Portfolio/DiversificationMath.cs#CorrelationUnderStress` |
| Tests | `DiversificationMathTests.CorrelationUnderStress_DetectsCorrelationThatRisesOnBadDays`; `DiversificationMathTests.CorrelationUnderStress_NeedsEnoughData` |
| Skills | optimization-backtesting |
| Verified | 2026-10-28 |

Average pairwise Pearson correlation on all days vs. on the days in the worst decile of the equal-weight basket (≥ 40
days, ≥ 20 stress days). Conditioning on the basket's tail biases correlations upward by construction (a known
selection effect, labelled "Estimate" with a caution in the reality check).

### F-RISK-007 · Fixed-weight historical profile (worst day, worst 20 days)

| Field | Value |
|---|---|
| Status | Correct under documented assumptions |
| Code | `src/PortfolioOptimizer.Optimization/Portfolio/DiversificationMath.cs#History`; `src/PortfolioOptimizer.Optimization/Portfolio/DiversificationMath.cs#PortfolioReturns`; `src/PortfolioOptimizer.Application/Optimization/OptimizationService.cs#Cumulative` |
| Tests | `DiversificationMathTests.History_DrawdownAndCumulativeReturn_ByHand`; `DiversificationMathTests.CashReserve_EarnsNothing` |
| Skills | optimization-backtesting |
| Verified | 2026-10-28 |

$r^p_t = \sum_i w_i r_{t,i}$ (daily rebalanced to fixed weights; cash earns 0), worst rolling 20-observation return
$\min_t W_t/W_{t-20}-1$. In-sample when applied to the estimation window (labelled so).

### F-RISK-008 · Current-holdings risk (historical simulation)

| Field | Value |
|---|---|
| Status | Correct under documented assumptions |
| Code | `src/PortfolioOptimizer.Application/Analytics/PortfolioAnalyticsService.cs#GetRiskAsync` |
| Tests | `ApiTests.FullWorkflow_OptimizeProposeExecute_UpdatesHoldingsAndLedger` |
| Skills | portfolio-accounting; quant-formulas |
| Verified | 2026-10-28 |

Weights $w_i = \text{market value}_i/\text{total value}$ (cash at zero risk) applied to the trailing window's converted daily
returns, then F-PERF-003/004, F-RISK-001/002/003, F-PERF-007/008/009 and sample covariance. Holdings without history
are dropped from the weights (warning), so risk is understated by their share. Coverage: only a smoke call.

### F-COV-001 · Sample covariance (annualized)

| Field | Value |
|---|---|
| Status | Verified correct |
| Code | `src/PortfolioOptimizer.Optimization/Statistics/CovarianceEstimator.cs#Estimate`; `src/PortfolioOptimizer.Optimization/Statistics/Descriptive.cs#SampleCovariance` |
| Tests | `MetricsTests.SampleCovariance_MatchesManualCalculation`; `IndependentFormulaTests.SampleCovariance_IsSymmetricPsd_AndAnnualizedBy252` |
| Skills | quant-formulas; optimization-backtesting |
| Verified | 2026-10-28 |

$\hat\Sigma = \frac{A}{T-1}\,X_c^\top X_c$ on the T×N centered daily return matrix; symmetrized exactly; PSD by
construction (rank ≤ T−1, so singular when N ≥ T – the optimizer copes, Ledoit–Wolf is the default).

### F-COV-002 · Ledoit–Wolf shrinkage

| Field | Value |
|---|---|
| Status | Verified correct |
| Code | `src/PortfolioOptimizer.Optimization/Statistics/CovarianceEstimator.cs#LedoitWolf` |
| Tests | `MetricsTests.LedoitWolf_ShrinkageIsBoundedAndKeepsMatrixPositiveDefinite`; `IndependentFormulaTests.LedoitWolf_MatchesThePaperWithNormalizedNorm`; `LargeUniverseTests.LedoitWolf_EqualsTheDirectDayByDaySum` |
| Skills | quant-formulas; optimization-backtesting |
| Verified | 2026-11-25 |

Ledoit & Wolf (2004), "A well-conditioned estimator for large-dimensional covariance matrices", *J. Multivariate
Analysis* 88(2): $S = X_c^\top X_c/T$, $m = \text{tr}(S)/N$, $d^2 = \|S-mI\|^2$,
$\bar b^2 = \frac{1}{T^2}\sum_k \|x_kx_k^\top - S\|^2$, $\delta = \min(\bar b^2,d^2)/d^2$,
$\hat\Sigma = \frac{T}{T-1}\,A\,(\delta mI + (1-\delta)S)$. The code uses the plain Frobenius norm; the ratio δ is
invariant to the paper's 1/N normalization (checked). The $T/(T-1)$ rescaling (so δ = 0 equals F-COV-001) is an
implementation choice. Target: scaled identity (not constant correlation). $\bar b^2$ is summed element by element over
the symmetric matrix (diagonal once, upper triangle twice) without building $x_kx_k^\top - S$ per day (AMIR-44: 840 →
26 ms on 378 days × 228 stocks; results equal to the previous code within 3·10⁻¹⁵).

### F-COV-003 · Correlation from covariance

| Field | Value |
|---|---|
| Status | Verified correct |
| Code | `src/PortfolioOptimizer.Optimization/Statistics/CovarianceEstimator.cs#ToCorrelation` |
| Tests | `IndependentFormulaTests.SampleCovariance_IsSymmetricPsd_AndAnnualizedBy252` |
| Skills | quant-formulas |
| Verified | 2026-10-28 |

$\rho_{ij} = \Sigma_{ij}/\sqrt{\Sigma_{ii}\Sigma_{jj}}$ clamped to [−1, 1]; 0 for a zero-variance asset; diagonal 1.

---

## Portfolio construction and optimization

### F-OPT-001 · Portfolio expected return, variance and volatility

| Field | Value |
|---|---|
| Status | Verified correct |
| Code | `src/PortfolioOptimizer.Optimization/Portfolio/PortfolioMath.cs#ExpectedReturn`; `src/PortfolioOptimizer.Optimization/Portfolio/PortfolioMath.cs#Variance`; `src/PortfolioOptimizer.Optimization/Portfolio/PortfolioMath.cs#Volatility` |
| Tests | `OptimizerTests.MinimumVariance_TwoAssets_MatchesClosedForm`; `DiversificationMathTests.Risk_UncorrelatedPair_MatchesClosedForm` |
| Skills | optimization-backtesting |
| Verified | 2026-10-28 |

$\mu_p = \mathbf w^\top\boldsymbol\mu$, $\sigma_p^2 = \mathbf w^\top\Sigma\mathbf w$ (floored at 0 against rounding), over the
period of Σ (annual). Weights are fractions of total value; cash $1-\sum w$ has zero return and risk.

### F-OPT-002 · Minimum-variance QP and constraint set

| Field | Value |
|---|---|
| Status | Verified correct |
| Code | `src/PortfolioOptimizer.Optimization/Portfolio/MeanVarianceOptimizer.cs#SolveMinVariance`; `src/PortfolioOptimizer.Optimization/Portfolio/MeanVarianceOptimizer.cs#ProblemSpec`; `src/PortfolioOptimizer.Optimization/Portfolio/MeanVarianceOptimizer.cs#PreCheckFeasibility`; `src/PortfolioOptimizer.Optimization/Portfolio/SetupCheck.cs#Check`; `src/PortfolioOptimizer.Optimization/Portfolio/SetupCheck.cs#NestedFindings`; `src/PortfolioOptimizer.Optimization/Portfolio/SetupCheck.cs#SmallestChange`; `src/PortfolioOptimizer.Optimization/Portfolio/OptimizationModels.cs#PortfolioConstraints` |
| Tests | `OptimizerTests.MinimumVariance_InteriorSolution_MatchesAnalyticalGmv`; `OptimizerTests.SectorLimit_IsRespected`; `OptimizerTests.TurnoverLimit_IsRespectedAgainstCurrentWeights`; `OptimizerTests.TurnoverLimit_WithHeldAndUnheldAssets_BindsExactly_AndBeatsABruteForceSearch`; `OptimizerTests.TurnoverLimit_BelowWhatInvestingTheRestRequires_IsInfeasibleAtOnce`; `OptimizerTests.SectorCapAndTurnoverLimit_ThatCannotBothHold_AreInfeasibleAtOnce`; `OptimizerTests.MaxWeightAndTurnoverLimit_ThatCannotBothHold_AreInfeasibleAtOnce`; `OptimizerTests.TurnoverBound_NeverRejectsAFeasibleProblem`; `LargeUniverseTests.Universe120_EveryObjectiveAndConstraint_IsPinned_AndValid`; `OptimizerTests.MaxWeightTooSmall_IsInfeasibleWithExplanation`; `OptimizerTests.ConflictingSectorLimits_AreInfeasible`; `GroupLimitTests.Allocations_RespectEveryLimit_AndPassTheIndependentValidator`; `GroupLimitTests.ACountryLimitThatCannotAbsorbTheBudget_IsExplained`; `GroupLimitTests.LimitsThatConflictOnlyInCombination_AreReportedInfeasible`; `GroupLimitTests.ALimitOutsideZeroToOne_IsInvalidInput`; `GroupLimitTests.Validator_RejectsAnAllocationAboveAGroupLimit`; `GroupRangeTests.EveryCurrencyAt20Percent_CannotHoldTheBudget_AndTheMessageNamesThemAndTheGap`; `GroupRangeTests.AMinimum_IsMet_AndAMaximumStillBinds`; `GroupRangeTests.MinimumsAboveTheBudget_AreExplainedWithTheExcess`; `GroupRangeTests.AMinimumAboveWhatTheGroupCanHold_OrAboveItsMaximum_IsExplained`; `GroupRangeTests.ANestedClash_IsNamedWithItsGroups_BeforeSolving`; `SetupCheckTests.ReportsEveryStructuralProblemAtOnce_WithFixes`; `SetupCheckTests.ANestedRange_IsBlocked_WithBothFixes`; `SetupCheckTests.MinimumsOfSeveralGroupsInsideOne_AreAddedUp`; `SetupCheckTests.AClashTheRulesCannotSee_IsFoundBySolving_WithTheSmallestChange`; `SetupCheckTests.AClashBetweenKinds_GetsTheSmallestChange_ThatMakesItSolvable`; `SetupCheckOwnerCaseTests.TheOwnersSetup_IsBlocked_AndTheSmallestChange_MakesItSolvable`; `SetupCheckTests.ATargetAboveTheReachableReturn_IsBlocked_WithTheHighestReachableTarget`; `SetupCheckTests.AVolatilityLimitBelowTheMinimum_IsBlocked_WithTheLowestLimit`; `SetupCheckTests.MaximumSharpe_WithEveryReturnBelowTheRiskFreeRate_IsBlocked`; `SetupCheckTests.TheRunRefusesWhatTheCheckBlocks_WithTheSameMessage`; `GroupRangeTests.Validator_RejectsAWeightBelowAGroupMinimum` |
| Skills | optimization-backtesting |
| Verified | 2026-12-03 |

$\min \mathbf w^\top\Sigma\mathbf w$ s.t. $\sum w = 1-c$, $\ell_i \le w_i \le u_i$ (long only, $\ell \ge 0$), sector caps
$\sum_{i\in s} w_i \le \kappa_s$, group ranges (AMIR-66) $m_g \le \sum_{i\in g} w_i \le \kappa_g$ for any number of
sectors (minimums; their maximums are the sector caps),
markets (`Asset.Country`), trading currencies and stock labels – each kind partitions the stocks, but kinds overlap each other and
the sectors – turnover $\tfrac12\sum|w-w_0| \le \tau$ linearized with $t_i \ge \pm(w_i - w_{0,i})$ for
each held asset ($w_{0,i} > 0$) and $\sum_{\text{held}} t_i + \sum_{\text{not held}} w_i \le 2\tau$, since
$|w_i - 0| = w_i$ for $w_i \ge 0$ – the same feasible set as one $t_i$ per asset, without the degenerate rows of unheld
assets at zero that kept the solver's polish from ever succeeding (AMIR-48; docs/performance.md #22). Applied only when
some asset of the universe is held. Excluded and zero-variance assets fixed at 0.
Pre-checks: Σ lower bounds, Σ upper bounds, top-K capacity; then kind by kind (sectors with their caps and minimums, markets,
currencies, each label dimension): with disjoint groups one kind alone is feasible iff every $m_g \le \min(\kappa_g, \sum_{i\in g} u_i)$ and
$\sum_g \max(m_g, \sum_{i\in g}\ell_i) + \sum_{\text{free}}\ell_i \le 1-c \le \sum_g \min(\kappa_g, \sum_{i\in g} u_i) + \sum_{\text{free}} u_i$ –
the message names the groups and the percentage points missing or too many (the form shows the same check live,
`lib/group-limits.ts`). Then nested ranges (AMIR-67, `NestedFindings`): when every eligible stock of groups $A_1\dots A_m$ of one
kind is also in group $B$ of another kind, $\sum_j m_{A_j} \le \kappa_B$ must hold (a necessary condition, so a feasible problem is
never rejected; the message names the groups, fixes lower the minimum or raise the maximum). The setup check
(`MeanVarianceOptimizer.Check`, endpoint `optimization-check`) collects every one of these findings instead of the first, then –
only when none blocks – the turnover bound, one feasibility solve of all limits without the objective, and the objective:
target return ≤ the highest reachable expected return (max-return LP), volatility limit ≥ the minimum-variance volatility,
maximum Sharpe needs a reachable return above $r_f$; each with the computed fix (rounded to 0.1 point inward). When the limits clash, the smallest change to all ranges (`SmallestChange`; naming the clashing kinds by leaving each out is only the fallback when no change can be computed): $\min \sum_g (s^-_g + s^+_g)$ over $w$ and slacks, s.t. every other limit and $m_g - s^-_g \le \sum_{i\in g} w_i \le \kappa_g + s^+_g$, $0 \le s^-_g \le m_g$, $0 \le s^+_g \le 1-\kappa_g$ (plus $\varepsilon\lVert x\rVert^2$, $\varepsilon = 10^{-6}$, for the QP solver); changed ends rounded outward to whole percent and verified by one feasibility solve (one more point if needed), else no fix is offered. The run's
pre-checks use the same rules, so the check and the run cannot disagree. A conflict only between kinds is certified by the solver and then named: the limits are solved
again without the objective rows, then once without each kind; kinds whose removal makes the rest feasible are reported
(`DiagnoseConflict`, only after a failed solve); with a turnover limit, before every solve
of the holdings heuristic (F-OPT-008), the minimum turnover: since buys − sells = Σw − Σw₀,
$\tfrac12\sum|w-w_0| = \text{sells} + \tfrac12(1-c-\sum w_0)$ exactly with
$\text{sells} \ge \max(\sum_{i\in F} w_{0,i} + \text{smallest}_{H'-k}(w_0),\ \sum w_0 - (1-c))$ – $F$ the held assets
forced to 0, $H'$ the other held assets, $k$ the holdings limit (only a complete sale reduces the count). Above $\tau$
→ infeasible with the minimum turnover named, without a solve (AMIR-48; ADMM could not certify it within its iteration
limit). Every term is a lower bound, so a feasible problem is never rejected.
Second bound (AMIR-51, `MinimumMove`): with $v = \mathrm{clamp}(w_0, \ell, u)$, the smallest $\sum|w-w_0|$ over budget, bounds and
non-overlapping sector caps is at least $\sum|v-w_0| + \sum_s (\sum_{i\in s} v_i - \kappa_s)^+ + |(1-c) - S'|$, $S'$ = $\sum v$ minus the sector
excesses – each step is forced, and no unit of the budget step can undo one of the first two (buying is impossible where
they lowered a weight, selling where they raised one). The turnover bound is the larger of the two (half of this one).
Group limits only shrink the feasible set, so both bounds stay valid lower bounds with them (no longer tight).

With a volatility limit or a target return the remaining infeasibility is still decided by the solver.

### F-OPT-003 · Maximum Sharpe (homogenized QP)

| Field | Value |
|---|---|
| Status | Verified correct |
| Code | `src/PortfolioOptimizer.Optimization/Portfolio/MeanVarianceOptimizer.cs#SolveMaxSharpe` |
| Tests | `OptimizerTests.MaximumSharpe_InteriorSolution_MatchesTangencyPortfolio`; `OptimizerTests.MaximumSharpe_IsAtLeastAsGoodAsEveryFrontierPoint`; `OptimizerTests.MaxSharpe_WhenNoAssetBeatsRiskFree_IsInfeasible`; `OptimizerTests.MaxSharpe_WhenOnlyTheTurnoverLimitKeepsEveryPortfolioBelowRiskFree_IsInfeasibleWithTheMaximumReturn`; `IndependentFormulaTests.MaximumSharpe_WithCashReserve_BeatsEveryFeasibleMix` |
| Skills | optimization-backtesting |
| Verified | 2026-11-30 |

Cornuéjols & Tütüncü, *Optimization Methods in Finance* (2007), §8.2: with $y = w/\kappa$,
$\min y^\top\Sigma y$ s.t. $(\boldsymbol\mu - \tfrac{r_f}{1-c}\mathbf 1)^\top y = 1$, every row $\ell \le a^\top x \le u$ becomes
$\ell\kappa \le a^\top y \le u\kappa$, $\kappa \ge 0$; $w = y/\kappa$. Since $\sum w = 1-c$, the normalization equals
$\mu^\top w - r_f > 0$. Undefined (infeasible with explanation) when no feasible portfolio beats $r_f$, decided by the
maximum return (F-OPT-006). With a turnover limit that maximum is an LP far slower than the Sharpe problem, so the
Sharpe problem is solved first when the greedy bound without turnover rows exceeds $r_f$: a solution with
$\mu^\top w - r_f > 10^{-9}$ proves the maximum return exceeds it too, and the LP is skipped; otherwise the LP decides
as before (AMIR-48).

### F-OPT-004 · Target return

| Field | Value |
|---|---|
| Status | Verified correct |
| Code | `src/PortfolioOptimizer.Optimization/Portfolio/MeanVarianceOptimizer.cs#SolveObjective` |
| Tests | `OptimizerTests.TargetReturn_IsMetWithMinimumVariance`; `OptimizerTests.TargetReturn_AboveMaximumAchievable_IsInfeasibleWithExplanation` |
| Skills | optimization-backtesting |
| Verified | 2026-10-28 |

F-OPT-002 plus $\mu^\top w \ge R^*$, after checking $R^* \le \max \mu^\top w$ (F-OPT-006).

### F-OPT-005 · Maximum return for a volatility limit

| Field | Value |
|---|---|
| Status | Verified correct |
| Code | `src/PortfolioOptimizer.Optimization/Portfolio/MeanVarianceOptimizer.cs#SolveMaxReturnForRisk` |
| Tests | `OptimizerTests.MaxReturnForRisk_RespectsVolatilityLimitAndBinds`; `OptimizerTests.MaxReturnForRisk_BelowMinimumVolatility_IsInfeasible`; `LargeUniverseTests.Universe120_EveryObjectiveAndConstraint_IsPinned_AndValid` |
| Skills | optimization-backtesting |
| Verified | 2026-12-01 |

Bisection (≤ 60 steps, 1e-9 in return) on $R$ over $[\mu_{GMV}, \mu_{max}]$ of the min-variance frontier; valid because
$\sigma(R)$ is non-decreasing above the GMV return for convex feasible sets. Infeasible below the GMV volatility. Each
bisection solve starts from the previous one (AMIR-52; only the iteration count changes – the polish makes each solve
exact, the pinned σ ≤ 15 % case of `LargeUniverseTests` is unchanged to 1e-9).

### F-OPT-006 · Maximum expected return (greedy LP)

| Field | Value |
|---|---|
| Status | Verified correct |
| Code | `src/PortfolioOptimizer.Optimization/Portfolio/MeanVarianceOptimizer.cs#GreedyMaxReturn`; `src/PortfolioOptimizer.Optimization/Portfolio/MeanVarianceOptimizer.cs#SolveMaxReturn` |
| Tests | `OptimizerTests.MaximumReturn_IsTheExactLinearProgramOptimum_WithBoundsAndSectorCaps`; `OptimizerTests.MaximumReturn_WithATurnoverLimit_IsTheGreedyPortfolio_WhenItMeetsTheLimit`; `GroupLimitTests.MaximumReturn_WithOverlappingSectorAndCountryLimits_IsTheLinearProgramOptimum`; `GroupLimitTests.MaximumReturn_KeepsTheExactGreedyOptimum_WhenTheGroupLimitDoesNotBind`; `GroupRangeTests.MaximumReturn_WithAMinimum_IsTheLinearProgramOptimum`; `SetupCheckTests.TheMaximumReturnSolve_StartsWithAFixedRho_AndRetriesAdaptively_WhenItDoesNotSettle` |
| Skills | optimization-backtesting |
| Verified | 2026-12-03 |

Start at lower bounds, fill the budget in descending μ up to asset and (disjoint) sector caps – optimal for this
laminar structure. With turnover rows the greedy portfolio solves the problem without them; if it also meets the
turnover limit it is feasible and therefore optimal for the full problem (AMIR-48). Group limits (AMIR-66) overlap the
sectors, so greedy ignores them by the same argument: its portfolio is accepted only when it meets every group range (minimum and maximum)
(hand-checked: A, B US ≤ 30 %, Tech B, C ≤ 50 % → C 40 %, B 10 %, A 20 %, D 30 %, μ = 10.7 %). Otherwise – the limit binds – a QP
with $\epsilon\,w^\top\Sigma w$ ($\epsilon = 10^{-6}$) is used, solved with a fixed ρ first (AMIR-67: adaptive ρ oscillated on the owner's
46-stock setup with about 40 ranges – 100,000 iterations at residuals ~10⁻⁴ – while a fixed ρ reached 10⁻⁹ in 14,080 iterations,
the same objective to 10⁻⁴); the pinned results of `LargeUniverseTests` are unchanged at 10⁻⁹.

### F-OPT-007 · Equal-weight reference

| Field | Value |
|---|---|
| Status | Correct under documented assumptions |
| Code | `src/PortfolioOptimizer.Optimization/Portfolio/MeanVarianceOptimizer.cs#EqualWeights` |
| Tests | `OptimizerTests.CashReserve_ReducesInvestedFraction` |
| Skills | optimization-backtesting |
| Verified | 2026-10-28 |

$w_i = (1-c)/N_{eligible}$. Not repaired to meet caps: if 1/N violates a bound or sector cap the run reports
"infeasible" (the rule is fixed by definition). Max-holdings/min-position limits do not apply to it.

### F-OPT-008 · Cardinality heuristic (max holdings, minimum position)

| Field | Value |
|---|---|
| Status | Correct under documented assumptions |
| Code | `src/PortfolioOptimizer.Optimization/Portfolio/MeanVarianceOptimizer.cs#Optimize`; `src/PortfolioOptimizer.Optimization/Portfolio/MeanVarianceOptimizer.cs#TurnoverConflict` |
| Tests | `OptimizerTests.MaxHoldings_LimitsPositionCount`; `OptimizerTests.HoldingsAndTurnoverLimits_ThatCannotBothHold_AreInfeasibleAtOnce_WithTheMinimumTurnover` |
| Skills | optimization-backtesting |
| Verified | 2026-11-30 |

Non-convex: solve, remove the smallest offending position (lower bound 0 only), re-solve, ≤ N rounds. Feasible, not
globally optimal (MIQP not implemented); each removal is a diagnostic. With a turnover limit, every round first checks
the minimum turnover the holdings limit and the removed positions force (F-OPT-002): a conflict ends the run as
infeasible with that minimum instead of a solve (AMIR-48). Because removal is greedy, a conflict found after removals
says so ("after removing positions …"); another choice of removals is not searched.

### F-OPT-009 · Efficient frontier

| Field | Value |
|---|---|
| Status | Verified correct |
| Code | `src/PortfolioOptimizer.Optimization/Portfolio/MeanVarianceOptimizer.cs#EfficientFrontier` |
| Tests | `OptimizerTests.EfficientFrontier_IsMonotone`; `LargeUniverseTests.Universe120_MaxSharpeAndFrontier_ArePinned_AndEveryPointIsValid` |
| Skills | optimization-backtesting |
| Verified | 2026-12-01 |

Min-variance portfolios for evenly spaced targets in $[\mu_{GMV}, \mu_{max}]$ (warm-started, looser ADMM tolerance then
polish); points that do not converge are left out (display only). The interior points are solved in 4 parallel chains of
consecutive targets, each warm-started within its chain (AMIR-52; a fixed number, so the points never depend on the
machine; pinned frontier of `LargeUniverseTests` unchanged to 1e-9).

### F-OPT-010 · Weight cleaning, verification and independent validation

| Field | Value |
|---|---|
| Status | Defect confirmed – fixed |
| Severity | Low |
| Code | `src/PortfolioOptimizer.Optimization/Portfolio/MeanVarianceOptimizer.cs#Clean`; `src/PortfolioOptimizer.Optimization/Portfolio/MeanVarianceOptimizer.cs#Verify`; `src/PortfolioOptimizer.Optimization/Portfolio/AllocationValidator.cs#Validate` |
| Tests | `AllocationValidatorTests.ViolatingCandidates_AreRejected_NotRepaired`; `AllocationValidatorTests.TheOptimizersOwnResults_PassIndependentValidation`; `AllocationValidatorTests.TurnoverLimit_WithoutHoldingsInTheUniverse_IsNotApplied_LikeTheOptimizer` |
| Skills | optimization-backtesting |
| Verified | 2026-10-28 |

Clean: $|w| < 10^{-8} \to 0$, clamp to bounds, rescale to $1-c$ when within 1e-5. Verify (tolerance 1e-6) and the separate
`AllocationValidator` reject – never repair – violations. **Q-02 (fixed):** the validator applied the turnover limit
when the current weights were all zero (holdings only outside the universe) while the optimizer, by design, did not:
every such run failed validation. Both now apply it only when an asset of the universe is held. Open (R-07): the
1e-5 rescaling window and `SolvedInaccurate` solutions (residuals ≤ 1e-5, accepted when polishing fails) exceed the 1e-6
verification tolerance, so such a solve near a cap fails the run instead of being cleaned (fails safe); not observed
with polished solutions (~1e-9).

### F-OPT-011 · QP solver (ADMM / OSQP)

| Field | Value |
|---|---|
| Status | Correct under documented assumptions |
| Code | `src/PortfolioOptimizer.Optimization/Solvers/AdmmQpSolver.cs#Solve`; `src/PortfolioOptimizer.Optimization/Solvers/QuadraticProgram.cs#QuadraticProgram` |
| Tests | `OptimizerTests.QpSolver_SolvesSimpleBoxProblem`; `OptimizerTests.QpSolver_DetectsInfeasibleConstraints`; `OptimizerTests.HighlyCorrelatedAssets_ProduceValidWeights`; `LargeUniverseTests.Universe120_MaxSharpeAndFrontier_ArePinned_AndEveryPointIsValid`; `LargeUniverseTests.Universe120_EveryObjectiveAndConstraint_IsPinned_AndValid`; `OptimizerTests.QpSolver_PolishWithBoundsAndBudget_GivesTheClosedFormAndMultipliers`; `OptimizerTests.QpSolver_VariablePinnedTwice_AndEveryVariablePinned_StillSolve`; `SetupCheckTests.TheMaximumReturnSolve_StartsWithAFixedRho_AndRetriesAdaptively_WhenItDoesNotSettle`; `SetupCheckTests.ASolveThatNeverSettles_FailsTheRun_AndTheCheckSaysSoBeforehand` |
| Skills | optimization-backtesting |
| Verified | 2026-11-30 |

$\min \tfrac12 x^\top Px + q^\top x$ s.t. $l \le Ax \le u$; Stellato et al. (2020), "OSQP: an operator splitting solver for
quadratic programs", *Math. Programming Computation* 12: dense KKT with Cholesky, α = 1.6, adaptive ρ, infeasibility
certificates, active-set polish. The solver internals were not re-derived in this audit (tests check results against
closed forms and an independent validator). Speed-ups without a change of the algorithm or its results (bit-identical
weights, statistics and frontiers on a real 228-stock universe and the pinned 120-stock universe): an early polish whose
active set already failed in the same solve is not tried again – its outcome is a function of the active set (AMIR-44);
the iteration's products A·x and Aᵀ·v use a sparse copy of A when at most a quarter of its entries are non-zero – the
same non-zero terms in the same order (AMIR-45). The polish solves the KKT system with the weights pinned by active
bound rows eliminated (x_j = b/c; multipliers of those rows from stationarity) – algebraically the full system's
solution, of the size of the free weights; results within 3·10⁻¹⁵ of the full system on the real universe, the pins
unchanged; closed-form test incl. multipliers (AMIR-46). Every objective and constraint type (minimum variance, maximum
Sharpe with Ledoit–Wolf and sample covariance, target return, maximum return for a volatility limit, max holdings/minimum
position, sector caps, turnover limit, equal weight) compared with the code before AMIR-44 on the real 228-stock universe
and the seeded 120-stock universe: weights within 5.4·10⁻¹³, the same iteration counts and frontier points; the seeded
results are pinned to 1e-9 (AMIR-47). See docs/performance.md #17, #19, #20 and #21. A solve that reaches the iteration limit is
retried once with the other ρ rule – fixed instead of adaptive, or adaptive after a fixed start (`MeanVarianceOptimizer.SolveRows`,
AMIR-67); the retry's result is verified like any other, and a solve that settles neither way still fails the run.

---

## Backtesting and strategy comparison

### F-BT-001 · Signal dates and point-in-time estimation

| Field | Value |
|---|---|
| Status | Defect confirmed – fixed |
| Severity | Medium |
| Code | `src/PortfolioOptimizer.Optimization/Backtesting/BacktestEngine.cs#Signal`; `src/PortfolioOptimizer.Optimization/Backtesting/PortfolioSimulator.cs#SignalIndices`; `src/PortfolioOptimizer.Optimization/Backtesting/PortfolioSimulator.cs#StaleAfterDays` |
| Tests | `BacktestTests.Backtest_HasNoLookAheadBias`; `BacktestTests.Backtest_ExcludesAssetsWithoutFullLookback`; `ExchangeCalendarTests.SignalOnAHoliday_KeepsTheClosedMarketInTheOptimization` |
| Skills | optimization-backtesting |
| Verified | 2026-10-28 |

Signals at the first calendar day and each last trading day of a month/quarter of the union calendar; estimation on
the last $L+1$ observations dated ≤ s (F-PERF-001, F-COV-002) of assets with a full lookback. **Q-01b (fixed):** an asset
whose exchange was closed on s was dropped from the optimization (and then sold); it now uses its latest close ≤ s
unless that is more than `StaleAfterDays` = 10 calendar days old.

### F-BT-002 · Execution, costs and valuation

| Field | Value |
|---|---|
| Status | Defect confirmed – fixed |
| Severity | High |
| Code | `src/PortfolioOptimizer.Optimization/Backtesting/PortfolioSimulator.cs#Run`; `src/PortfolioOptimizer.Optimization/Backtesting/PortfolioSimulator.cs#MaxExecutionDelayDays` |
| Tests | `BacktestTests.Backtest_ProducesConsistentSeriesAndMetrics`; `ExchangeCalendarTests.ExecutionOnAHoliday_WaitsForTheExchange_InsteadOfSellingIntoCash`; `ExchangeCalendarTests.LongClosure_TradesAroundTheClosedExchange_KeepingItsPositionAndNeverBorrowing`; `ExchangeCalendarTests.StoppedPrices_AreTreatedAsNoLongerTrading_AndSoldAtTheLastPrice`; `ValidationAndLeakageTests.Experiment_TransactionCostsAreAppliedToEveryStrategy` |
| Skills | optimization-backtesting |
| Verified | 2026-10-28 |

At the close of the execution day $e > s$: $V = \text{cash} + \sum q_iP_i$; costs $C = b\sum_i |\,\text{scale}\cdot(V-C)\,w_i - q_iP_i|$
(fixed point, 3 passes, $b$ = bps/10⁴); $q_i = \text{scale}(V-C)w_i/P_i$; cash = residual ≥ 0. **Q-01 (fixed, high):** on a
day when one exchange is closed (union calendar of several markets – e.g. 1 May in Europe while the US trades) the old
code sold that market's positions at the previous close and kept the money in cash until the next rebalance. Now the
rebalance waits up to 5 trading days for all involved assets to trade; afterwards closed positions keep their units
(nothing trades on a closed exchange), the others are scaled to fit (`scale` ≤ 1). Measured on a two-market
fixture: the old rule left 50 % in cash for May and ended May at 111,724 instead of 114,394 (see audit). Prices
missing for > 10 days count as "no longer trading" (sold at the last price). Valuation carries the last price forward.

### F-BT-003 · Benchmark and buy-and-hold series

| Field | Value |
|---|---|
| Status | Verified correct |
| Code | `src/PortfolioOptimizer.Optimization/Backtesting/BacktestEngine.cs#BenchmarkSeries`; `src/PortfolioOptimizer.Optimization/Backtesting/StrategyMetrics.cs#BuyAndHold`; `src/PortfolioOptimizer.Optimization/Portfolio/OptimizationModels.cs#EqualWeightReference` |
| Tests | `BacktestTests.Backtest_ProducesConsistentSeriesAndMetrics`; `BacktestTests.BuyAndHold_HasSingleAllocation`; `BacktestTests.EqualWeightBaseline_Invests_EvenWhenTheMandateRulesOut1OverN` |
| Skills | optimization-backtesting |
| Verified | 2026-10-28 |

$V_t = K\,P_{b,t}/P_{b,0}$ with the last price carried forward on dates without one; omitted with a warning when the
benchmark has no price on the first date.
Reference series "Buy & Hold" (the strategy's first allocation, never rebalanced) and "Equal Weight" (1/N of the stocks with
a full lookback window on the first day, never rebalanced; same costs, cash reserve and exclusions, none of the mandate's
weight, holdings, sector or group rules – with them 1/N is often infeasible and the reference stayed in cash until
2026-12-04). The Result page's equal-weight reference portfolio uses the same constraints.

### F-BT-004 · One-way turnover and implementation cost estimate

| Field | Value |
|---|---|
| Status | Verified correct |
| Code | `src/PortfolioOptimizer.Optimization/Statistics/PerformanceMetrics.cs#Turnover`; `src/PortfolioOptimizer.Application/Analytics/RealityCheckService.cs#AnalyzeAsync` |
| Tests | `MetricsTests.Turnover_IsHalfSumOfAbsoluteChanges`; `RealityCheckTests.Report_IsConsistentWithTheRun_AndLabelsEveryFinding` |
| Skills | optimization-backtesting |
| Verified | 2026-10-28 |

$T = \tfrac12\sum_i|w_i' - w_i|$; proportional cost of a rebalance ≈ $2T\cdot b$ of value (sell T, buy T), consistent with
F-BT-002's $b\sum|\Delta|$.

### F-BT-005 · Strategy statistics shared by backtests and comparisons

| Field | Value |
|---|---|
| Status | Verified correct |
| Code | `src/PortfolioOptimizer.Optimization/Backtesting/StrategyMetrics.cs#Compute`; `src/PortfolioOptimizer.Optimization/Backtesting/StrategyMetrics.cs#DailyReturns`; `src/PortfolioOptimizer.Application/Comparisons/StrategyComparisonEngine.cs#Run` |
| Tests | `StrategyComparisonTests.MathematicalVsMl_UsesSharedConventions_AndRanksFairly`; `StrategyComparisonTests.MathematicalVsMathematical_AndMlVsMl_AreComparable` |
| Skills | optimization-backtesting |
| Verified | 2026-10-28 |

Every strategy of a comparison runs through the same simulator, calendar, costs and F-PERF/F-RISK functions; VaR/ES only
from 20 returns. Daily returns of a value series are 0 when the previous value is ≤ 0.

---

## Market data and currencies

### F-FX-001 · Rate convention, inverse and cross rates

| Field | Value |
|---|---|
| Status | Verified correct |
| Code | `src/PortfolioOptimizer.Application/Fx/FxTable.cs#TryRate`; `src/PortfolioOptimizer.Application/Fx/FxTable.cs#FxQuote` |
| Tests | `FxTableTests.Convention_IsTargetUnitsPerSourceUnit`; `FxTableTests.DirectAndInverse_AreConsistent`; `FxTableTests.CrossRates_GoThroughTheEuro_AndChainExactly`; `FxTableTests.Identity_IsOneByDefinition` |
| Skills | market-data-fx |
| Verified | 2026-10-28 |

ECB publishes units per EUR $e_X$. $\text{rate}(A\to B, d) = e_B(d)/e_A(d)$ = units of B per unit of A, so
$\text{amount}_B = \text{amount}_A\times\text{rate}$; inverse and triangular consistency hold exactly (same observations).

### F-FX-002 · Dated rate and carry-forward policy

| Field | Value |
|---|---|
| Status | Correct under documented assumptions |
| Code | `src/PortfolioOptimizer.Application/Fx/FxTable.cs#Leg`; `src/PortfolioOptimizer.Application/Fx/FxTable.cs#DefaultMaxCarryForwardDays` |
| Tests | `FxTableTests.Weekend_UsesThePreviousObservation_AndSaysSo`; `FxTableTests.MissingOrTooOldRates_AreUnavailable_NeverOne`; `FxTableTests.CrossRate_ReportsTheOlderLeg` |
| Skills | market-data-fx |
| Verified | 2026-10-28 |

Latest observation on or before $d$, at most 4 calendar days old; otherwise unavailable (never 1.0 or today's rate).
Assumption: the ECB fixing (~16:00 CET) of day $d$ is used for closes of day $d$ – for Asian markets that close before
16:00 CET the rate is published hours after the close (a small intraday timing mismatch, documented in limitations).

### F-FX-003 · Price series conversion and FX return identity

| Field | Value |
|---|---|
| Status | Verified correct |
| Code | `src/PortfolioOptimizer.Application/Fx/FxService.cs#Convert`; `src/PortfolioOptimizer.Application/Fx/FxService.cs#MaxDroppedShare` |
| Tests | `CurrencyConverterTests.UsdStock_InEurPortfolio_UsesTheRateOfEachDate_NotTodays`; `CurrencyConverterTests.BaseReturn_EqualsLocalReturnTimesFxReturn`; `CurrencyConverterTests.PointsWithoutRates_AreDroppedAndCounted_NotFilled`; `CurrencyConverterTests.SameCurrency_IsReturnedUnchanged_SoConversionCannotHappenTwice`; `MultiCurrencyTests.HistoricalConversion_UsesStoredDatedRates_NotTodaysRate` |
| Skills | market-data-fx |
| Verified | 2026-10-28 |

$P^{base}_t = P^{native}_t\cdot\text{rate}(native\to base, t)$, hence $1+r^{base} = (1+r^{native})(1+r^{fx})$. Points
without a rate are dropped and counted by cause; a symbol with > 5 % dropped is excluded with the reason.

### F-MD-001 · Price normalization at ingestion

| Field | Value |
|---|---|
| Status | Correct under documented assumptions |
| Code | `src/PortfolioOptimizer.Application/MarketData/PriceNormalizer.cs#Normalize` |
| Tests | `PriceNormalizerTests.RejectsInvalidRows_AndCollapsesDuplicates`; `PriceNormalizerTests.RoundsRawPricesToFourDecimals` |
| Skills | market-data-fx |
| Verified | 2026-10-28 |

Rejects missing/non-positive/non-finite closes, invalid adjusted closes, high < low and future dates; duplicate dates
collapse (last wins); raw prices rounded to 4 decimals, adjusted closes to 6. Assumption: 6 decimals limit the relative
precision of very small back-adjusted prices (e.g. an adjusted close of 0.05 → ±1e-5 relative, ≈ 0.1 bp on a daily
return). Adjustments themselves come from the provider; the app does not compute split/dividend factors.

### F-MD-002 · Price-history range change

| Field | Value |
|---|---|
| Status | Verified correct |
| Code | `src/PortfolioOptimizer.Application/MarketData/PriceHistory.cs#PriceHistory`; `src/PortfolioOptimizer.Application/MarketData/PriceHistory.cs#Downsample`; `src/PortfolioOptimizer.Application/MarketData/StockDiscoveryService.cs#GetTrendsAsync` |
| Tests | `PriceHistoryTests.OneMonth_UsesLastObservationOnOrBeforeTheStart_AsBase`; `PriceHistoryTests.AdjustedCloses_AreUsed_SoASplitIsNotALoss`; `PriceHistoryTests.MissingAdjustedClose_FallsBackToRawCloses_ForTheWholeSlice_AndSaysSo`; `PriceHistoryTests.Sparkline_KeepsFirstAndLastObservation`; `PriceHistoryTests.FreshDefaultDownload_AlwaysHasA5YearChange`; `WatchlistTests.StockTrends_MatchTheWatchlist_ForOnePageOfStocks` |
| Skills | market-data-fx |
| Verified | 2026-11-04 |

$P_{end}/P_{base} - 1$ with base = last bar on or before end − range, one price kind for the whole slice. The same slice
serves the stock chart, the watchlist and the stock list's trend columns (`GET /stocks/trends`); their sparklines are the
slice's points downsampled evenly to at most 60, always keeping the first and last observation (display only – the
change uses the full slice). The stock list's change equals the watchlist's for the same stock and range (tested).
Downloads start at `DefaultDownloadStart` = today − years − 1 month (sync default, scheduled refresh, watchlist): the
base of 5Y lies on or before (last bar − 5 years), which a download starting exactly five years back never contained
(fixed 2026-11-04; seen first on the BIST 100). The formula itself is unchanged.

### F-MD-003 · Event price comparison (news)

| Field | Value |
|---|---|
| Status | Correct under documented assumptions |
| Code | `src/PortfolioOptimizer.Application/News/EventPriceComparison.cs#Compute` |
| Tests | `EventPriceComparisonTests.DuringTheSession_ReferenceIsThePreviousClose`; `EventPriceComparisonTests.AfterTheClose_ReferenceIsThatDaysClose`; `EventPriceComparisonTests.MissingBenchmarkDate_GivesNoDifference_InsteadOfASubstitute` |
| Skills | market-data-fx |
| Verified | 2026-10-28 |

Stock change $P_{t+h}/P_{ref}-1$ minus benchmark change on the same dates, reference = last close before publication
(regular session hours, no holiday calendar). A market-adjusted difference, not an abnormal return; no causal claim.

### F-FUN-001 · Market capitalization (stock list "CAP")

| Field | Value |
|---|---|
| Status | Correct under documented assumptions |
| Code | `src/PortfolioOptimizer.Application/MarketData/FundamentalMetrics.cs#MarketCap` |
| Tests | `FundamentalsTests.MarketCap_IsTheLatestTrailingValue_WithItsDateAndCurrency` |
| Skills | market-data-fx |
| Verified | 2026-11-23 |

Latest trailing market capitalization published by the source (price × shares outstanding, computed by the source), with
its as-of date and currency; not recomputed from our prices and not converted. Assumption: the source's date can lag the
latest close by days or weeks (shown on hover).

### F-FUN-002 · Free cash flow (stock list "FCF")

| Field | Value |
|---|---|
| Status | Correct under documented assumptions |
| Code | `src/PortfolioOptimizer.Application/MarketData/FundamentalMetrics.cs#FreeCashFlow` |
| Tests | `FundamentalsTests.FreeCashFlow_IsTheLatestFiscalYear` |
| Skills | market-data-fx |
| Verified | 2026-11-23 |

Reported free cash flow of the latest fiscal year ($CFO - \text{CapEx}$ as defined by the source), in the reporting
currency (which can differ from the trading currency, e.g. GEL for a London listing). For banks and insurers the figure is
reported but not comparable with industrial companies.

### F-FUN-003 · Revenue growth (stock list)

| Field | Value |
|---|---|
| Status | Correct under documented assumptions |
| Code | `src/PortfolioOptimizer.Application/MarketData/FundamentalMetrics.cs#RevenueGrowth` |
| Tests | `FundamentalsTests.RevenueGrowth_IsLatestOverPreviousYearMinusOne`; `FundamentalsTests.RevenueGrowth_NeedsConsecutiveYears_InOneCurrency_WithPositiveBase`; `FundamentalsTests.RevenueGrowth_SkippedYear_FallsBackToTwoYearAnnualisedGrowth` |
| Skills | market-data-fx |
| Verified | 2026-11-23 |

$g = R_{FY} / R_{FY-1} - 1$ for the latest fiscal year and the one before (year ends 300–430 days apart, same currency,
$R_{FY-1} > 0$). When the source skips the year before but reports the one two years earlier (665–795 days, same currency,
$R_{FY-2} > 0$, $R_{FY} \ge 0$): $g = \sqrt{R_{FY}/R_{FY-2}} - 1$ per year, shown as "… p.a. (2 yrs)" with both year ends
on hover (17 of 2,221 companies on 2026-11-23, mostly June/September year ends). Otherwise null with the reason.
Nominal growth in the reporting currency (includes inflation, acquisitions).

### F-FUN-004 · Return on invested capital (stock list "ROIC")

| Field | Value |
|---|---|
| Status | Correct under documented assumptions |
| Code | `src/PortfolioOptimizer.Application/MarketData/FundamentalMetrics.cs#Roic`; `src/PortfolioOptimizer.Application/MarketData/FundamentalMetrics.cs#RoicAt` |
| Tests | `FundamentalsTests.Roic_UsesEffectiveTaxRate_AndAverageInvestedCapital`; `FundamentalsTests.Roic_WithoutPreviousYear_UsesYearEndCapital`; `FundamentalsTests.Roic_PreTaxLoss_AssumesNoTax_AndTaxRateIsClamped`; `FundamentalsTests.Roic_Bank_WithoutEbit_IsUnavailableWithReason`; `FundamentalsTests.Roic_NonPositiveCapital_OrMissingTax_IsUnavailable` |
| Skills | market-data-fx |
| Verified | 2026-11-23 |

$\text{ROIC} = \text{EBIT}(1-t) / \overline{IC}$ for the latest fiscal year with EBIT and year-end invested capital;
$t = \text{tax provision}/\text{pre-tax income}$ clamped to $[0,1]$ ($t = 0$ when pre-tax income $\le 0$);
$\overline{IC}$ = mean of invested capital (debt + equity, as reported by the source) at the previous and this year end,
or the year-end value alone when the previous one is missing; $\overline{IC} \le 0$ → null. No EBIT (banks, insurers) →
null with the reason. Assumptions: book values, cash not deducted from invested capital, effective rather than marginal tax rate.

### F-FUN-005 · Reported figures of the latest fiscal year (stock list "Revenue", "EBIT/EBITDA")

| Field | Value |
|---|---|
| Status | Correct under documented assumptions |
| Code | `src/PortfolioOptimizer.Application/MarketData/FundamentalMetrics.cs#LatestFiscalYear` |
| Tests | `FundamentalsTests.ReportedFigures_AreTheLatestFiscalYear_AsPublished` |
| Skills | market-data-fx |
| Verified | 2026-11-23 |

Revenue, EBIT and EBITDA of the latest fiscal year exactly as published by the source, with period end and reporting
currency; nothing is computed. Banks and insurers report no EBIT/EBITDA → null with the reason.

### F-FUN-006 · Price/earnings ratio (stock list "PE")

| Field | Value |
|---|---|
| Status | Correct under documented assumptions |
| Code | `src/PortfolioOptimizer.Application/MarketData/FundamentalMetrics.cs#PeRatio` |
| Tests | `FundamentalsTests.PeRatio_IsTheLatestTrailingValue_AndNotShownForLosses` |
| Skills | market-data-fx |
| Verified | 2026-11-23 |

Latest trailing $P/E = P / \text{EPS}_{TTM}$ as published by the source on its as-of date (not recomputed from our
prices); $P/E \le 0$ or missing (losses) → null with the reason.

### F-FUN-007 · EBT and pre-provision operating profit of financials (stock list "EBIT/EBITDA" column)

| Field | Value |
|---|---|
| Status | Correct under documented assumptions |
| Code | `src/PortfolioOptimizer.Application/MarketData/FundamentalMetrics.cs#Ppop`; `src/PortfolioOptimizer.Application/MarketData/FundamentalMetrics.cs#LatestFiscalYear` |
| Tests | `FundamentalsTests.Bank_Ebt_IsPreTaxIncome_AndPpop_IsOperatingRevenueMinusNonInterestExpense` |
| Skills | market-data-fx |
| Verified | 2026-11-23 |

For Financials-sector companies (banks, insurers, exchanges; `FundamentalsService.IsFinancial`) the column shows
EBT = reported pre-tax income and $\text{PPOP} = \text{operating revenue} - \text{non-interest expense}$ of the latest
fiscal year with both inputs in one currency, labelled "EBT …/PPOP …". For banks interest is an operating cost, so EBT plays
the role of EBIT and PPOP (profit before loan-loss provisions) that of EBITDA. Insurers and non-bank financials often report
no non-interest expense → PPOP null with the reason.

### F-FUN-008 · Return on equity of financials (stock list "ROIC" column)

| Field | Value |
|---|---|
| Status | Correct under documented assumptions |
| Code | `src/PortfolioOptimizer.Application/MarketData/FundamentalMetrics.cs#Roe`; `src/PortfolioOptimizer.Application/MarketData/FundamentalMetrics.cs#RoeAt` |
| Tests | `FundamentalsTests.Roe_IsNetIncomeOverAverageEquity` |
| Skills | market-data-fx |
| Verified | 2026-11-23 |

$\text{ROE} = \text{net income} / \overline{E}$, $\overline{E}$ = mean of shareholders' equity at the previous and this
fiscal-year end (the year-end value alone when the previous one is missing); $\overline{E} \le 0$ → null. Shown as "ROE …"
for Financials-sector companies instead of ROIC (debt is their raw material, so invested capital is not meaningful).
Net income includes minority interests as reported by the source.

### F-FUN-009 · Margins per period (accounting card)

| Field | Value |
|---|---|
| Status | Correct under documented assumptions |
| Code | `src/PortfolioOptimizer.Application/MarketData/FinancialStatements.cs#Ratios` |
| Tests | `FinancialStatementsTests.Ratios_PerYear_HandComputed`; `FinancialStatementsTests.Ratios_AreNullWithANote_WhenNotMeaningful` |
| Skills | market-data-fx |
| Verified | 2026-11-25 |

Gross, EBIT, net and FCF margin of each fiscal year or quarter: $m = X_p / R_p$ with $X$ = gross profit, EBIT, net
income or free cash flow and $R$ = revenue of the same period. Null with a note when an input is missing, the two are
reported in different currencies, or $R_p \le 0$. Banks and insurers: net and pre-tax margin only (F-FUN-017), with their own ratios (F-FUN-013, 015–018).

### F-FUN-010 · Revenue growth per period (accounting card)

| Field | Value |
|---|---|
| Status | Correct under documented assumptions |
| Code | `src/PortfolioOptimizer.Application/MarketData/FinancialStatements.cs#Ratios` |
| Tests | `FinancialStatementsTests.Ratios_PerYear_HandComputed`; `FinancialStatementsTests.Quarters_OneGrowthRow_AgainstThePreviousQuarter_NoAnnualReturns` |
| Skills | market-data-fx |
| Verified | 2026-11-25 |

One "Revenue growth" row per view. Fiscal years: $g_p = R_p / R_{p-1} - 1$ against the fiscal year ending 300–430 days
earlier. Quarters: $g_p = R_p / R_{p-1q} - 1$ against the previous quarter (ending 60–120 days earlier) – the source keeps
only about five quarters, so a year-earlier quarter would exist for the newest one only; quarter-on-quarter growth
includes seasonal swings and is not annualised. Null without the earlier period, with different currencies, or with an
earlier revenue ≤ 0. Unlike F-FUN-003 there is no two-year fallback.

### F-FUN-014 · ROE and ROIC of a quarter (accounting card)

| Field | Value |
|---|---|
| Status | Correct under documented assumptions |
| Code | `src/PortfolioOptimizer.Application/MarketData/FinancialStatements.cs#Ratios` |
| Tests | `FinancialStatementsTests.Quarters_RoeAndRoic_AreTheQuarterOwnReturn_NotAnnualised` |
| Skills | market-data-fx |
| Verified | 2026-11-25 |

The quarter's own return, **not annualised** (annual returns are in the Years view, F-FUN-004/008):
$\text{ROE}_q = \text{net income}_q / \overline{E}$ and $\text{ROIC}_q = \text{EBIT}_q (1 - t_q) / \overline{IC}$, with
$\overline{X}$ = mean of the previous quarter end (60–120 days earlier) and this quarter end, or the quarter-end value
alone; $t_q$ = tax provision ÷ pre-tax income of the quarter clamped to [0, 1] (0 for a pre-tax loss). Null with the
reason when capital ≤ 0, the tax inputs are missing or the currencies differ. ROIC not for financials.

### F-FUN-011 · Debt/equity per period (accounting card)

| Field | Value |
|---|---|
| Status | Correct under documented assumptions |
| Code | `src/PortfolioOptimizer.Application/MarketData/FinancialStatements.cs#Ratios` |
| Tests | `FinancialStatementsTests.Ratios_PerYear_HandComputed`; `FinancialStatementsTests.Ratios_AreNullWithANote_WhenNotMeaningful` |
| Skills | market-data-fx |
| Verified | 2026-11-25 |

$D/E = \text{total debt}_p / \text{shareholders' equity}_p$ at the period end, shown as a multiple ("0.5×"). Null with a
note when equity ≤ 0. Total debt as reported (may include leases). Not shown for banks and insurers since AMIR-56 (borrowing is their raw material; equity/assets instead, F-FUN-017).

### F-FUN-012 · Current ratio per period (accounting card)

| Field | Value |
|---|---|
| Status | Correct under documented assumptions |
| Code | `src/PortfolioOptimizer.Application/MarketData/FinancialStatements.cs#Ratios` |
| Tests | `FinancialStatementsTests.Ratios_PerYear_HandComputed` |
| Skills | market-data-fx |
| Verified | 2026-11-25 |

$\text{current assets}_p / \text{current liabilities}_p$ at the period end, as a multiple; null when liabilities ≤ 0.
Not shown for banks and insurers (their balance sheets are not split into current and non-current).

### F-FUN-013 · Cost/income of financials (accounting card)

| Field | Value |
|---|---|
| Status | Correct under documented assumptions |
| Code | `src/PortfolioOptimizer.Application/MarketData/FinancialStatements.cs#Ratios` |
| Tests | `FinancialStatementsTests.Financials_ShowBankLines_CostIncome_AndNoRoic` |
| Skills | market-data-fx |
| Verified | 2026-11-25 |

$\text{non-interest expense}_p / \text{operating revenue}_p$ for Financials-sector companies; null when operating
revenue ≤ 0 or not reported. Banks only since AMIR-56: insurers (policyholder claims reported) get claims/revenue and expenses/revenue instead (F-FUN-018). Per fiscal year the card also shows ROE (F-FUN-008, `RoeAt`) and, for
non-financials, ROIC (F-FUN-004, `RoicAt`) of every year, with the same formulas as the stock list.

### F-FUN-015 · ROTE and ROA of financials per period (accounting card)

| Field | Value |
|---|---|
| Status | Correct under documented assumptions |
| Code | `src/PortfolioOptimizer.Application/MarketData/FinancialStatements.cs#Ratios` |
| Tests | `FinancialStatementsTests.Bank_Ratios_HandComputed_WithoutDebtEquity`; `FinancialStatementsTests.FinancialRatios_NotMeaningful_HaveANote_AndQuartersShowNoPayout` |
| Skills | market-data-fx |
| Verified | 2026-12-02 |

For Financials-sector companies (AMIR-56): $\text{ROTE}_p = \text{net income to common shareholders}_p / \overline{TBV}$ and
$\text{ROA}_p = \text{net income}_p / \overline{A}$, with $\overline{X}$ = mean of the previous period end (fiscal years
300–430 days earlier, quarters 60–120 days) and this one, or the period-end value alone – the averaging of F-FUN-008/014.
TBV = tangible book value (equity without goodwill and other intangibles), $A$ = total assets. Quarters: the quarter's own
return, not annualised. Null with the reason when the average capital ≤ 0; null when an input is missing or the currencies
differ. ROTE uses income to common shareholders because tangible book value belongs to them; ROA uses net income as
reported (incl. minority interests), like ROE.

### F-FUN-016 · Payout ratio and shareholder return of financials (accounting card)

| Field | Value |
|---|---|
| Status | Correct under documented assumptions |
| Code | `src/PortfolioOptimizer.Application/MarketData/FinancialStatements.cs#Ratios` |
| Tests | `FinancialStatementsTests.Bank_Ratios_HandComputed_WithoutDebtEquity`; `FinancialStatementsTests.FinancialRatios_NotMeaningful_HaveANote_AndQuartersShowNoPayout` |
| Skills | market-data-fx |
| Verified | 2026-12-02 |

Fiscal years only: $\text{payout}_y = |D_y| / NI^{c}_y$ and $\text{shareholder return}_y = (|D_y| + |B_y|) / NI^{c}_y$ with
$D$ = dividends paid and $B$ = share buybacks from the cash-flow statement (reported as outflows, i.e. negative – the
absolute amounts are used) and $NI^c$ = net income to common shareholders. Null with a note when $NI^c \le 0$; shareholder
return null when no buybacks are reported for the year. Cash paid in a year against that year's income (dividends usually
relate to the previous year's profit). Quarters show neither: dividends are paid once or twice a year.

### F-FUN-017 · Pre-tax margin, equity/assets and net interest share of financials (accounting card)

| Field | Value |
|---|---|
| Status | Correct under documented assumptions |
| Code | `src/PortfolioOptimizer.Application/MarketData/FinancialStatements.cs#Ratios` |
| Tests | `FinancialStatementsTests.Bank_Ratios_HandComputed_WithoutDebtEquity`; `FinancialStatementsTests.Insurer_GetsClaimsAndExpensesOverRevenue_NotTheBankRatios` |
| Skills | market-data-fx |
| Verified | 2026-12-02 |

Per period: pre-tax margin = pre-tax income ÷ revenue; equity/assets = shareholders' equity ÷ total assets at the period
end (a simple capital buffer, not a regulatory ratio such as CET1 or Solvency II, which the source does not provide);
banks only (no policyholder claims reported): net interest share = net interest income ÷ revenue. Null when the
denominator ≤ 0, an input is missing or the currencies differ. Debt/equity (F-FUN-011) is not shown for financials.

### F-FUN-018 · Claims and expenses over revenue of insurers (accounting card)

| Field | Value |
|---|---|
| Status | Correct under documented assumptions |
| Code | `src/PortfolioOptimizer.Application/MarketData/FinancialStatements.cs#Ratios` |
| Tests | `FinancialStatementsTests.Insurer_GetsClaimsAndExpensesOverRevenue_NotTheBankRatios` |
| Skills | market-data-fx |
| Verified | 2026-12-02 |

For Financials-sector companies that report policyholder benefits and claims in any period (insurers; no bank in the
catalogue reports it – 90 of 367 financials did on 2026-12-02): claims/revenue = net policyholder benefits and claims ÷
revenue and expenses/revenue = total expenses ÷ revenue, per period. **Approximations, not the industry ratios:** the loss
and combined ratio divide by earned premiums, which the source does not provide; revenue also contains investment income,
so both read lower than the official ratios, and changes in accounting (IFRS 17 from 2023) shift them. Insurers get no
cost/income or net interest share (their net interest income may be negative).

### F-CLS-001 · Percentile rank within a market (stock labels)

| Field | Value |
|---|---|
| Status | Correct under documented assumptions |
| Code | `src/PortfolioOptimizer.Application/MarketData/StockClassifier.cs#PercentileRanks` |
| Tests | `StockClassifierTests.PercentileRanks_AreZeroToOne_WithTiesAveraged`; `StockClassifierTests.PeersAreTheSameMarketOnly`; `StockClassifierTests.FewerThanTenPeers_GiveNoRankedLabel` |
| Skills | market-data-fx |
| Verified | 2026-12-03 |

$p_i = (\bar r_i - 1)/(n - 1)$ with $\bar r_i$ the 1-based ascending rank of the value among the $n$ stocks of the same
market (ISO country of the listing) that have it, ties sharing their average rank: 0 for the lowest, 1 for the highest.
A ranked label needs $n \ge 10$ (`StockClassifier.MinPeers`); $p \ge 0.7$ is the top, $p \le 0.3$ the bottom 30 %
(Fama–French breakpoints). Peers are the index members Matrix covers, not the whole market.

### F-CLS-002 · 12-1 momentum and one-year volatility (stock labels)

| Field | Value |
|---|---|
| Status | Correct under documented assumptions |
| Code | `src/PortfolioOptimizer.Application/MarketData/StockClassifier.cs#Momentum12To1`; `src/PortfolioOptimizer.Application/MarketData/StockClassifier.cs#AnnualizedVolatility` |
| Tests | `StockClassifierTests.Momentum_IsTwelveMinusOneReturn`; `StockClassifierTests.Volatility_IsSampleStandardDeviationOfTheLastYear_Annualized` |
| Skills | market-data-fx |
| Verified | 2026-12-03 |

From the last 253 stored adjusted closes of the active source in the trading currency (t = last):
momentum $= P_{t-21}/P_{t-252} - 1$ (Jegadeesh–Titman, skipping the last month); volatility = sample standard deviation
(n − 1) of the 252 daily simple returns × √252 (`PerformanceMetrics.AnnualizedVolatility`). Null with fewer than 253
closes, a missing adjusted close, a close ≤ 0, or a last close older than 10 days (`StockLabelService.MaxPriceAgeDays`).
Local currency, unhedged: within one market the peers mostly share it.

### F-CLS-003 · Size by cumulative market coverage (Large/Mid cap)

| Field | Value |
|---|---|
| Status | Correct under documented assumptions |
| Code | `src/PortfolioOptimizer.Application/MarketData/StockClassifier.cs#SizeLabels` |
| Tests | `StockClassifierTests.Size_IsLargeUpTo70PercentCoverage_OtherwiseMid` |
| Skills | market-data-fx |
| Verified | 2026-12-03 |

Latest reported market capitalization (≤ 90 days old), converted to EUR with the dated rate of its as-of date
(`FxService`, F-FX-003). Within a market, sorted descending, $s_i$ = share of the market's total held by larger companies:
$s_i < 0.70$ → Large, else Mid (MSCI's 70 % cumulative coverage for large caps). No Small cap: Matrix covers index
members only, roughly MSCI's large and mid caps (owner, 2026-12-03 – the 85 % cut-off had called 1,313 of 2,221 index
members Small cap).

### F-CLS-004 · Style score (Value/Blend/Growth)

| Field | Value |
|---|---|
| Status | Correct under documented assumptions |
| Code | `src/PortfolioOptimizer.Application/MarketData/StockClassifier.cs#StyleLabels`; `src/PortfolioOptimizer.Application/MarketData/StockLabelService.cs#EarningsYield` |
| Tests | `StockClassifierTests.Style_RanksTheAverageOfValueRatios_Top30Value_Bottom30Growth`; `StockLabelTests.Recompute_LabelsTheMarket_FilterCountsAndStockPage` |
| Skills | market-data-fx |
| Verified | 2026-12-03 |

B/P = 1/(P/B), E/P = 1/(P/E), S/P = 1/(P/S) from the source's latest trailing ratios (≤ 90 days old, > 0); a loss over
the trailing twelve months (no P/E published, net income ≤ 0) counts as E/P = 0. Each is ranked within the market
(F-CLS-001, ≥ 10 peers); the score is the mean of a stock's ranks (at least two of three), ranked again: top 30 % Value,
bottom 30 % Growth, otherwise Blend. Simplified from MSCI's value/growth method (no forward earnings or growth rates).

### F-CLS-005 · Momentum and volatility labels

| Field | Value |
|---|---|
| Status | Correct under documented assumptions |
| Code | `src/PortfolioOptimizer.Application/MarketData/StockClassifier.cs#SingleRank` |
| Tests | `StockClassifierTests.PeersAreTheSameMarketOnly` |
| Skills | market-data-fx |
| Verified | 2026-12-03 |

F-CLS-002 ranked within the market: top 30 % High momentum / High volatility, bottom 30 % Low momentum / Low volatility,
the middle no label.

### F-CLS-006 · Quality score

| Field | Value |
|---|---|
| Status | Correct under documented assumptions |
| Code | `src/PortfolioOptimizer.Application/MarketData/StockClassifier.cs#QualityLabels`; `src/PortfolioOptimizer.Application/MarketData/StockLabelService.cs#DebtToEquity` |
| Tests | `StockClassifierTests.Quality_CombinesReturnOnEquityAndLowDebt_FinancialsUseReturnOnEquityOnly` |
| Skills | market-data-fx |
| Verified | 2026-12-03 |

Return on equity of the latest fiscal year (F-FUN-008, ending ≤ 550 days ago) and debt/equity = total debt ÷
shareholders' equity at the latest fiscal-year end with both (equity > 0, one currency). Score = mean of the rank of ROE
and the rank of −debt/equity (non-financials with debt/equity), or the ROE rank alone (financials, or no debt figure);
ranked again: top 30 % High quality, bottom 30 % Low quality. Simplified from MSCI Quality (no earnings variability).

### F-CLS-007 · Dividend yield label

| Field | Value |
|---|---|
| Status | Correct under documented assumptions |
| Code | `src/PortfolioOptimizer.Application/MarketData/StockLabelService.cs#DividendYield`; `src/PortfolioOptimizer.Application/MarketData/StockClassifier.cs#DividendLabels` |
| Tests | `StockClassifierTests.Dividend_ZeroIsNoDividend_PayersAreRankedAmongThemselves`; `StockLabelTests.Recompute_LabelsTheMarket_FilterCountsAndStockPage` |
| Skills | market-data-fx |
| Verified | 2026-12-03 |

Yield = −(cash dividends paid, trailing twelve months ending ≤ 400 days ago; an outflow in the cash-flow statement) ÷
market capitalization, both in EUR at their own dates. A reported 0 → No dividend; positive yields are ranked among the
market's payers (≥ 10): top 30 % High dividend. No dividends-paid figure → no label (absence is not read as zero); a
positive (inflow) figure is not used.

### F-CLS-008 · Cycle and blue chip

| Field | Value |
|---|---|
| Status | Correct under documented assumptions |
| Code | `src/PortfolioOptimizer.Application/MarketData/StockClassifier.cs#CycleOf`; `src/PortfolioOptimizer.Application/MarketData/StockClassifier.cs#BlueChipLabel` |
| Tests | `StockClassifierTests.Cycle_FollowsMorningstarSuperSectors`; `StockClassifierTests.BlueChip_IsLargeCapProfitableInThreeYears` |
| Skills | market-data-fx |
| Verified | 2026-12-03 |

Cycle from the GICS sector by Morningstar's super-sectors: Cyclical (Materials, Consumer Discretionary, Financials, Real
Estate), Sensitive (Communication Services, Energy, Industrials, Information Technology), Defensive (Consumer Staples,
Health Care, Utilities). Blue chip = Large cap (F-CLS-003) and net income > 0 in each of the last three reported fiscal
years (the latest ending ≤ 550 days ago). A convention of Matrix; "blue chip" has no standard definition.

---

## Portfolio accounting and trading

### F-TRD-001 · Trade proposal sizing

| Field | Value |
|---|---|
| Status | Verified correct |
| Code | `src/PortfolioOptimizer.Application/Trading/TradeProposalCalculator.cs#Compute`; `src/PortfolioOptimizer.Application/Trading/TradeProposalCalculator.cs#MaxAffordable` |
| Tests | `TradeProposalCalculatorTests.WholeShares_AreFlooredAndCashIsConsistent`; `TradeProposalCalculatorTests.Fees_NeverCauseNegativeCash`; `TradeProposalCalculatorTests.Sells_FundBuys_AndExitedPositionsAreSold`; `TradeProposalCalculatorTests.DriftThreshold_SkipsSmallRebalances`; `TradeProposalCalculatorTests.MissingPrice_IsReportedAndNotTraded` |
| Skills | portfolio-accounting |
| Verified | 2026-10-28 |

$V = \text{cash} + \sum q_iP_iX_i$ (priced assets only); target $q_i^* = \lfloor V w_i/(P_iX_i)\rfloor$ (or 4 decimals); sells
first, buys by descending target value, each capped at the largest affordable quantity
$q \le \min\left(\frac{\text{cash}}{P(1+b)}, \frac{\text{cash}-f_{min}}{P}\right)$, then decremented until it fits.

### F-TRD-002 · Fee model

| Field | Value |
|---|---|
| Status | Verified correct |
| Code | `src/PortfolioOptimizer.Domain/Portfolio.cs#TransactionCostModel` |
| Tests | `TradeProposalCalculatorTests.MinimumFee_Applies` |
| Skills | portfolio-accounting |
| Verified | 2026-10-28 |

$f = \max(\text{round}_2(|\text{value}|\cdot b), f_{min})$ for a positive trade value, else 0.

### F-TRD-003 · Weighted-average cost and realized P&L

| Field | Value |
|---|---|
| Status | Verified correct |
| Code | `src/PortfolioOptimizer.Domain/Portfolio.cs#AverageCost`; `src/PortfolioOptimizer.Domain/Portfolio.cs#RealizedPnl` |
| Tests | `PortfolioAccountingTests.Buy_CapitalizesFeesIntoAverageCost`; `PortfolioAccountingTests.PartialSell_RealizesPnlAndKeepsAverageCost`; `PortfolioAccountingTests.FullSell_ResetsAverageCost_AndIncrementsVersion`; `PortfolioCashTests.Amounts_AreRoundedToStoredPrecision_SoTheLedgerReconciles` |
| Skills | portfolio-accounting |
| Verified | 2026-10-28 |

Buy: $\bar c' = (q\bar c + q_bP + f)/(q+q_b)$ (fees capitalized). Sell: realized $= q_sP - f - q_s\bar c$, $\bar c$ unchanged,
reset to 0 when flat. Money rounded to the stored precision before it changes cash.

### F-TRD-004 · Current valuation

| Field | Value |
|---|---|
| Status | Correct under documented assumptions |
| Code | `src/PortfolioOptimizer.Application/Portfolios/PortfolioValuationService.cs#ValueAsync` |
| Tests | `MultiCurrencyTests.ChangingTheReportingCurrency_RecalculatesValues_WithoutChangingHoldings`; `MultiPortfolioTests.Overview_ConvertsPortfoliosInOtherCurrencies_WithADatedRate`; `MissingFxTests` |
| Skills | portfolio-accounting; market-data-fx |
| Verified | 2026-10-28 |

$V = \text{cash}\cdot X_{base\to ccy}(\text{today}) + \sum_i q_iP_i\,X_{i\to ccy}(d_i)$ with each position's latest price $P_i$
dated $d_i$ and the rate of that date. A missing **rate** makes the market value and total `null` (problem listed); a
holding with **no price at all** is left out of the market value with a warning (the total is then understated – the
warning is the only signal, risk R-06). Stale prices are flagged, not excluded.

---

## Machine learning

### F-ML-001 · Features

| Field | Value |
|---|---|
| Status | Verified correct |
| Code | `src/PortfolioOptimizer.MachineLearning/Features/FeatureEngine.cs#FeatureEngine`; `src/PortfolioOptimizer.MachineLearning/Features/FeatureCatalog.cs#FeatureCatalog` |
| Tests | `FeatureAndLabelTests.Momentum_MovingAverage_AndDrawdown_MatchHandComputation`; `FeatureAndLabelTests.BetaAndCorrelation_AreOneForAScaledCopyOfTheBenchmark`; `FeatureAndLabelTests.SectorRelativeMomentum_UsesSameDatePeerMedian`; `FeatureAndLabelTests.Features_NeverUseFutureObservations`; `FeatureAndLabelTests.Features_AreMissing_UntilTheWindowIsComplete` |
| Skills | ml-pipeline |
| Verified | 2026-10-28 |

20 features (`FeatureCatalog.All`, version `features-2026.10-v1`): k-day returns, 12-1 momentum $P_{t-21}/P_{t-252}-1$,
SMA gaps, annualized vol/downside vol (√252), drawdown from the 126-day high, max daily return, beta/correlation to the
benchmark (126 days, $n-1$), relative/log dollar volume, sector-relative momentum (same-date peer median, ≥ 3), market
trend/vol. Every value at $t$ reads indices ≤ $t$; windows need ≥ 90 % valid returns. Variance uses the one-pass
formula $(\sum r^2 - n\bar r^2)/(n-1)$, numerically adequate for daily returns (|mean| ≪ sd).

### F-ML-002 · Labels

| Field | Value |
|---|---|
| Status | Verified correct |
| Code | `src/PortfolioOptimizer.MachineLearning/Labels/Targets.cs#Compute`; `src/PortfolioOptimizer.MachineLearning/Labels/Targets.cs#Describe`; `src/PortfolioOptimizer.MachineLearning/Data/Dataset.cs#Build` |
| Tests | `FeatureAndLabelTests.Labels_UseExactlyTheNextHorizon_AndAreMissingBeyondTheData`; `FeatureAndLabelTests.Dataset_RecordsLabelAvailability_AndKeepsTheLatestDateUnlabeled` |
| Skills | ml-pipeline |
| Verified | 2026-10-28 |

$y = P_{t+h}/P_t - 1$; excess: minus $B_{t+h}/B_t - 1$; outperform: $\mathbb 1[\text{stock} > \text{bench}]$; forward vol:
√252 × sample sd of returns $t+1..t+h$. Label available at index $t+h$. The benchmark has a price on every panel date
(the calendar is the benchmark's), so the binary label is never formed from a missing benchmark.

### F-ML-003 · Panel alignment and short-gap forward fill

| Field | Value |
|---|---|
| Status | Potential defect requiring more evidence |
| Severity | Low |
| Code | `src/PortfolioOptimizer.MachineLearning/Data/MarketPanel.cs#Build` |
| Tests | `FeatureAndLabelTests.Panel_ForwardFillsShortGapsOnly_AndNeverBackfills` |
| Skills | ml-pipeline |
| Verified | 2026-10-28 |

Benchmark calendar; interior gaps ≤ 5 days filled with the previous close. The fill **values** are past information, but
whether a gap counts as "interior" depends on a later observation existing: a stock that stops trading keeps NaN, one
that resumes is filled – sample availability inside a gap uses future knowledge (risk R-03). Impact is limited to
decision dates inside ≤ 5-day gaps; changing it alters past experiments and needs a `FeatureCatalog.Version` bump.

### F-ML-004 · Chronological split with purging and embargo

| Field | Value |
|---|---|
| Status | Verified correct |
| Code | `src/PortfolioOptimizer.MachineLearning/Validation/ChronologicalSplitter.cs#Split`; `src/PortfolioOptimizer.MachineLearning/Validation/ChronologicalSplitter.cs#TrainAndValidation`; `src/PortfolioOptimizer.MachineLearning/Models/ModelContracts.cs#FeaturePreprocessor` |
| Tests | `ValidationAndLeakageTests.Split_IsChronological_WithPurgedBoundaries`; `ValidationAndLeakageTests.ModelSelection_DoesNotDependOnTheTestPeriod`; `ValidationAndLeakageTests.Preprocessing_IsFittedOnTrainingRowsOnly` |
| Skills | ml-pipeline |
| Verified | 2026-10-28 |

Decision dates split 60/20/20 by time; a sample stays in an earlier period only if $t+h <$ next period start − embargo
(López de Prado 2018, *Advances in Financial Machine Learning*, ch. 7). One evaluation on the untouched test period.
Preprocessing (`FeaturePreprocessor`): training-set median imputation, then z-scores with training means and $n-1$
standard deviations (0 for a constant column) – fitted on the rows a model is trained on only.

### F-ML-005 · Models: ridge, logistic regression and tree ensembles

| Field | Value |
|---|---|
| Status | Verified correct |
| Code | `src/PortfolioOptimizer.MachineLearning/Models/LinearModels.cs#RidgeRegressionTrainer`; `src/PortfolioOptimizer.MachineLearning/Models/LinearModels.cs#LogisticRegressionTrainer`; `src/PortfolioOptimizer.MachineLearning/Models/TreeModels.cs#RandomForestTrainer`; `src/PortfolioOptimizer.MachineLearning/Models/TreeModels.cs#GradientBoostingTrainer` |
| Tests | `ModelTests.Ridge_WithTinyPenalty_RecoversAnExactLinearRelationship`; `ModelTests.Ridge_ShrinksCoefficientsAsPenaltyGrows`; `ModelTests.Logistic_RecoversDirectionAndProducesProbabilities`; `ModelTests.TreeModels_LearnNonLinearSignal_AndRoundTripThroughArtifacts`; `ModelTests.Trainers_AreDeterministicForASeed` |
| Skills | ml-pipeline |
| Verified | 2026-10-28 |

Ridge on training-standardized features: $(Z^\top Z + \lambda nI)\beta = Z^\top(y-\bar y)$, intercept $\bar y$
(minimizes $\frac1n\|y-\bar y-Z\beta\|^2 + \lambda\|\beta\|^2$). Logistic: Newton/IRLS on
$\ell(\beta) - \tfrac{\lambda n}{2}\|\beta_{1..m}\|^2$, Hessian $X^\top WX + \lambda n I$, no line search (penalty keeps it
well-posed). Tree models (ML.NET FastForest/FastTree) are not re-derived here; covered by determinism/round-trip tests.

### F-ML-006 · Regression, classification and ranking metrics

| Field | Value |
|---|---|
| Status | Verified correct |
| Code | `src/PortfolioOptimizer.MachineLearning/Evaluation/Metrics.cs#Regression`; `src/PortfolioOptimizer.MachineLearning/Evaluation/Metrics.cs#Classification`; `src/PortfolioOptimizer.MachineLearning/Evaluation/Metrics.cs#Ranking`; `src/PortfolioOptimizer.MachineLearning/Evaluation/Metrics.cs#RocAuc`; `src/PortfolioOptimizer.MachineLearning/Evaluation/Metrics.cs#Spearman` |
| Tests | `ModelTests.OutOfSampleR2_IsRelativeToTheTrainingMean`; `ModelTests.Auc_Brier_AndCalibration_MatchDefinitions`; `ModelTests.Auc_WithMoreThan46kPositives_DoesNotOverflow`; `ModelTests.Spearman_HandlesTiesAndMonotoneTransforms`; `ModelTests.Ranking_TopKAndSpread_UseRealizedOutcomes` |
| Skills | ml-pipeline |
| Verified | 2026-10-28 |

OOS $R^2 = 1 - \sum(\hat y-y)^2/\sum(\bar y_{train}-y)^2$ (Campbell & Thompson 2008, *RFS* 21(4)); AUC = Mann–Whitney
$(\sum \text{rank}_+ - n_+(n_++1)/2)/(n_+n_-)$ with average ranks (computed in `double`: $n_+(n_++1)$ overflowed `int` above
~46,000 positives, `ModelTests.Auc_WithMoreThan46kPositives_DoesNotOverflow`); Brier and skill vs. the training base rate; log loss
clipped at 1e-12; decile calibration. Ranking: per-date Spearman IC on the realized forward **excess** return for every
target; t-statistic $\bar{IC}\sqrt{k}/s_{IC}$ on dates ≥ h apart (overlap would overstate it). No multiple-testing
correction across experiments (documented limitation).

### F-ML-007 · ML portfolio construction

| Field | Value |
|---|---|
| Status | Verified correct |
| Code | `src/PortfolioOptimizer.MachineLearning/Strategy/PortfolioConstruction.cs#Build`; `src/PortfolioOptimizer.MachineLearning/Strategy/PortfolioConstruction.cs#ApplyCaps` |
| Tests | `ModelTests.TopK_EqualWeight_SelectsHighestScores`; `ModelTests.RankAndInverseVolatilityWeighting_FollowTheirRules`; `ModelTests.Caps_AreRespected_AndExcessIsRedistributedOrHeldInCash`; `ModelTests.SectorLimits_AreEnforced`; `ModelTests.ThresholdAndTurnoverLimit_AreApplied`; `ValidationAndLeakageTests.TopKCoveringEveryStock_IsReported_BecauseTheRankingCannotChooseThen` |
| Skills | ml-pipeline |
| Verified | 2026-11-15 |

Rank → threshold → top K → equal / rank $(K-i)$ / $1/\sigma_{63}$ / score − min + 10 % spread → iterative capping (excess to
uncapped names, remainder in cash) → turnover limit by $w = w_0 + \alpha(w^* - w_0)$, $\alpha = \tau/T$. Never uses the
mean-variance optimizer (architecture test). Default weighting of a request: rank $(K-i)$ (D-65; the engine's own default
stays equal). If $K \ge n$ usable stocks, every stock is held and the result warns that the ranking cannot change the holdings.

### F-ML-008 · Walk-forward training cutoff and ML backtest

| Field | Value |
|---|---|
| Status | Correct under documented assumptions |
| Code | `src/PortfolioOptimizer.MachineLearning/Backtesting/MlStrategy.cs#Decide`; `src/PortfolioOptimizer.MachineLearning/Backtesting/MlStrategy.cs#EqualWeightRule`; `src/PortfolioOptimizer.MachineLearning/Training/ExperimentEngine.cs#RunBacktest` |
| Tests | `ValidationAndLeakageTests.WalkForwardBacktest_DecisionsUseOnlyPastData`; `ValidationAndLeakageTests.OnARandomWalk_NoModelShowsOutOfSampleSkill`; `ValidationAndLeakageTests.WithAPlantedSignal_ModelsFindItOutOfSample` |
| Skills | ml-pipeline |
| Verified | 2026-10-28 |

At signal $t$: train (if due) on samples with $t' + h \le t$; score features at $t$; F-ML-007; F-BT-002 executes.
Assumption: the equal-weight baseline counts a stock as eligible once it has a price (its feature vector may be all
missing), while the ML strategy needs ≤ 30 % missing features – the baseline can hold new listings earlier (risk R-04).

### F-ML-009 · Permutation importance

| Field | Value |
|---|---|
| Status | Correct under documented assumptions |
| Code | `src/PortfolioOptimizer.MachineLearning/Explainability/PermutationImportance.cs#Compute` |
| Tests | `ValidationAndLeakageTests.WithAPlantedSignal_ModelsFindItOutOfSample` |
| Skills | ml-pipeline |
| Verified | 2026-10-28 |

Increase in test-period loss when one feature column is shuffled (3 repeats, seeded). Correlated features share or mask
importance (documented).

---

## Education content

### F-EDU-001 · Two-asset worked examples

| Field | Value |
|---|---|
| Status | Verified correct |
| Code | `frontend/portfolio-dashboard/src/lib/worked-examples.ts#minimumVariance`; `frontend/portfolio-dashboard/src/lib/worked-examples.ts#maximumSharpe` |
| Tests | `frontend/portfolio-dashboard/src/lib/worked-examples.test.ts` |
| Skills | quant-formulas |
| Verified | 2026-10-28 |

Two-asset GMV $w_A = (\sigma_B^2-\rho\sigma_A\sigma_B)/(\sigma_A^2+\sigma_B^2-2\rho\sigma_A\sigma_B)$; tangency
$w \propto \Sigma^{-1}(\mu - r_f)$ normalized; both clipped to [0, 1]. Illustrative constants, not market data.

### F-EDU-002 · Interactive guide figures (sample data)

| Field | Value |
|---|---|
| Status | Correct under documented assumptions |
| Code | `frontend/portfolio-dashboard/src/lib/guide-demos.ts#gmvMix`; `frontend/portfolio-dashboard/src/lib/guide-demos.ts#tangencyMix`; `frontend/portfolio-dashboard/src/lib/guide-demos.ts#targetReturnMix`; `frontend/portfolio-dashboard/src/lib/guide-demos.ts#maxReturnForRiskMix`; `frontend/portfolio-dashboard/src/lib/guide-demos.ts#equalWeightVolatility`; `frontend/portfolio-dashboard/src/lib/guide-demos.ts#constructWeights`; `frontend/portfolio-dashboard/src/lib/guide-demos.ts#ridgeShrink` |
| Tests | `frontend/portfolio-dashboard/src/lib/guide-demos.test.ts` |
| Skills | quant-formulas |
| Verified | 2026-11-01 |

The Codex figures recompute F-EDU-001 for slider values (correlation, $\mu_B$, target return, volatility limit; the
starting values reproduce the worked examples exactly – tested). Equal weight: $\sigma_p = \sigma\sqrt{\rho + (1-\rho)/N}$
for $N$ stocks with equal $\sigma$ and pairwise $\rho$. Scores → weights follows F-ML-007 (equal, rank $K-i$, score −
lowest selected + 10 % spread, iterative capping, rest in cash) without sector caps, cash reserve or turnover limit.
Ridge: $\beta/(1+\lambda)$, exact only for uncorrelated standardized features with the app's $\lambda n$ penalty (the
figure says so). Tree, boosting and cost figures use seeded sample data. Sample data only – never stored prices or user
data; every figure is labelled "Sample data – not market data".

---

## Matrix Pilot

Figures the platform computes for Matrix Pilot (docs/matrix-pilot.md). Every series ends at the cycle's decision date and
is converted to the portfolio currency first (F-FX-003); the model receives these values and never computes its own.

### F-PILOT-001 · Trailing metrics of a listing

| Field | Value |
|---|---|
| Status | Correct under documented assumptions |
| Code | `src/PortfolioOptimizer.Application/Pilot/PilotAnalytics.cs#Compute` |
| Tests | `PilotMetricsAndArgsTests.TrailingMetrics_UseTheRightWindows`; `MatrixPilotTests.ToolSeries_EndAtTheDecisionDate` |
| Skills | quant-formulas |
| Verified | 2026-11-13 |

Trailing return over $n$ observations $R_n = P_T/P_{T-n}-1$ for $n = 21, 63, 126, 252$ (≈ 1, 3, 6, 12 months; null when
fewer than $n+1$ prices); 12-month volatility = annualized sample volatility of the last 252 daily simple returns
(F-PERF-003), 12-month maximum drawdown over the last 253 prices; return per volatility $R_{252}/\sigma_{12m}$
(null when $\sigma = 0$). Adjusted closes in the portfolio currency, ≥ 61 prices for volatility and drawdown.
Backward-looking descriptions, labelled as such to the model.

### F-PILOT-002 · Risk of a candidate allocation

| Field | Value |
|---|---|
| Status | Correct under documented assumptions |
| Code | `src/PortfolioOptimizer.Application/Pilot/PilotAnalytics.cs#AnalyzeAsync`; `src/PortfolioOptimizer.Application/Pilot/PilotAnalytics.cs#Exposures` |
| Tests | `MatrixPilotTests.ToolSeries_EndAtTheDecisionDate`; `MatrixPilotTests.EndToEnd_ConfirmedActivation_AiDecides_ValidatorPasses_TradesBooked_JournalAndLiveRecord` |
| Skills | quant-formulas, optimization-backtesting |
| Verified | 2026-11-13 |

Weights $w$ are fractions of the whole portfolio (the rest is cash at 0 %). Returns aligned on common dates
(`ReturnMatrix`), Ledoit–Wolf covariance (F-COV-002), ex-ante volatility (F-OPT-001), risk shares and diversification ratio
(`DiversificationMath.Risk`), effective holdings (F-RISK-005), historical profile of the fixed weights (F-RISK-007:
VaR/ES 95 %, maximum drawdown, worst day, worst 20 days), stress correlation (F-RISK-006), beta (F-PERF-009) of the daily portfolio
returns to the benchmark's on matching dates (≥ 30 pairs). Sector/currency/country exposure = sums of weights by the
listing's attribute. In-sample, over the stated window; not a forecast.

### F-PILOT-003 · Trade estimate and turnover of a decision

| Field | Value |
|---|---|
| Status | Correct under documented assumptions |
| Code | `src/PortfolioOptimizer.Application/Pilot/PilotAnalytics.cs#EstimateTradesAsync`; `src/PortfolioOptimizer.Application/Trading/TradingService.cs#PreviewAsync`; `src/PortfolioOptimizer.Application/Pilot/PilotDecisionValidator.cs#Validate` |
| Tests | `PilotDecisionValidatorTests.TurnoverRiskAndMinimumTrade_AreEnforced`; `MatrixPilotTests.MandateViolation_IsBlocked_AiProposalKeptNextToTheLimit_NothingTraded` |
| Skills | portfolio-accounting |
| Verified | 2026-11-13 |

Orders from the same calculator as a real proposal (F-TRD-001, fees F-TRD-002). Estimated turnover of the orders
$\tau = (\sum \text{buys} + \sum \text{sells}) / (2V)$; the mandate's turnover limit is checked by `AllocationValidator` on
weights, $\tfrac12\sum_i |w_i - w_{0,i}|$ over targets ∪ current holdings, once the portfolio holds positions (as for the
optimizer). Minimum trade: every non-zero order value ≥ the mandate's minimum, else the decision is blocked.

### F-PILOT-004 · Live-record evaluation measures

| Field | Value |
|---|---|
| Status | Correct under documented assumptions |
| Code | `src/PortfolioOptimizer.Application/Pilot/PilotService.cs#EvaluateAsync`; `src/PortfolioOptimizer.Application/Pilot/PilotService.cs#HitRateAsync`; `src/PortfolioOptimizer.Application/Pilot/PilotService.cs#Forward`; `src/PortfolioOptimizer.Application/Pilot/PilotService.cs#LiveForward` |
| Tests | `PilotMetricsAndArgsTests.ForwardMoves_StartAtTheDecisionClose_AndStayBlankUntilThePeriodHasPassed`; `PilotMetricsAndArgsTests.LiveForward_IsTheChangeOfTheWealthIndex_NotADifferenceOfReturns`; `MatrixPilotTests.EndToEnd_ConfirmedActivation_AiDecides_ValidatorPasses_TradesBooked_JournalAndLiveRecord`; `MatrixPilotTests.ReportingCurrency_ConvertsTheLiveRecordAndScorecard_AndSaysSo` |
| Skills | quant-formulas |
| Verified | 2026-11-15 |

Cost drag = Σ fees of the pilot's bookings / baseline portfolio value. Turnover sum = Σ estimated turnover (F-PILOT-003)
of executed rebalances. Forward move of a holding after $n$ trading days $P_{i+n}/P_i - 1$ from the last close on or
before the decision date; of the live portfolio $(1+R_{i+n})/(1+R_i)-1$ on the time-weighted wealth index (F-PERF-011).
Hit rate (1 month) = share of target holdings of executed decisions with a positive 21-day move, counted only when the
period has passed (sample size shown). Measured after each decision and never fed back into it; a short record says
little (sample size is shown next to every rate). Currency: prices and the wealth index are in the portfolio currency, or in
a reporting currency requested for the scorecard and live record (`?currency=`), converted with the dated rate of each
price date (`FxService`, F-PERF-011's conversion) – returns then include currency moves and the response says so; fees
and cost drag stay in the portfolio currency.

### F-PILOT-005 · Hypothetical move of fixed weights (mandate targets vs unconstrained portfolio)

| Field | Value |
|---|---|
| Status | Correct under documented assumptions |
| Code | `src/PortfolioOptimizer.Application/Pilot/PilotService.cs#Hypothetical`; `src/PortfolioOptimizer.Application/Pilot/PilotEngine.cs#CompareAsync` |
| Tests | `PilotMetricsAndArgsTests.Hypothetical_IsTheWeightedMoveOfFixedWeights_CashEarnsNothing_AndBlankUntilEveryHoldingHasData`; `MatrixPilotTests.UnconstrainedPortfolio_MayIgnoreEveryLimit_IsComparedAndNeverTraded` |
| Skills | quant-formulas |
| Verified | 2026-11-13 |

$R_n = \sum_i w_i\,(P_{i,t+n}/P_{i,t} - 1)$ with $t$ the last close of listing $i$ on or before the decision date, $n$ trading
days of that listing, cash at 0 % (buy-and-hold of the weights, no costs, no rebalancing); null until the period has
passed for every holding. Used identically for the AI's mandate targets and its unconstrained portfolio, so the two are
comparable; it is hypothetical (the unconstrained portfolio is never traded, and the live portfolio differs from its
targets by rounding, drift threshold and costs). Comparison at decision time: both portfolios' risk with F-PILOT-002 on
the same window, trailing 12-month return $\sum_i w_i R_{252,i}$ (F-PILOT-001), overlap $\sum_s \min(w_s, v_s)$.

---

## Categories audited and not implemented

| Category | State |
|---|---|
| Parametric (Gaussian) VaR, Cornish–Fisher, Monte Carlo VaR | Not implemented (historical simulation only) |
| Factor models, factor exposures, regression-based attribution | Not implemented |
| Black–Litterman, robust or resampled optimization | Not implemented |
| Short selling, leverage, borrowing costs | Not applicable (rejected by validation) |
| Country/currency constraints in the optimizer | Implemented (AMIR-66, group ranges incl. labels and sector minimums; F-OPT-001) |
| Confidence intervals / bootstrap for strategy metrics | Not implemented (limitations) |
| Split/dividend adjustment computation | Not applicable (provider-adjusted closes are stored) |
| Exchange holiday calendars | Not implemented (missing prices are read as closures, F-BT-002) |
| Outlier winsorization of returns | Not implemented (ML imputes missing features with training medians only) |
| Cache layer (e.g. Redis) | Not applicable – none exists by design ([performance](../performance.md)) |
