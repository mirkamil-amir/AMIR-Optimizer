// Mirrors the backend DTOs (PortfolioOptimizer.Application.Dtos). Weights, rates and returns are fractions.

export type ObjectiveKind = 'MinimumVariance' | 'MaximumSharpe' | 'TargetReturn' | 'MaximumReturnForRisk' | 'EqualWeight'
export type CovarianceKind = 'Sample' | 'LedoitWolf'
export type RebalanceKind = 'None' | 'Monthly' | 'Quarterly'
export type JobStatus = 'Queued' | 'Running' | 'Succeeded' | 'PartiallySucceeded' | 'Failed' | 'Cancelled'
export type RunStatus = 'Succeeded' | 'Infeasible' | 'InvalidInput' | 'Failed'
export type ProposalStatus = 'Pending' | 'Executed' | 'Superseded' | 'Cancelled'
export type ProposalAction = 'Buy' | 'Sell' | 'Hold' | 'NoPrice'
export type OrderSide = 'Buy' | 'Sell'
export type OrderStatus = 'Filled' | 'PartiallyFilled' | 'Rejected'
export type DataFreshness = 'Fresh' | 'Stale' | 'Missing'

export interface PagedResult<T> {
  items: T[]
  page: number
  pageSize: number
  totalCount: number
  totalPages: number
}

export interface Metric {
  value: number | null
  unavailableReason: string | null
}

export interface Asset {
  id: number
  symbol: string
  name: string | null
  exchange: string | null
  currency: string
  assetType: 'Equity' | 'Etf'
  sector: string | null
  isEnabled: boolean
}

export interface PriceBar {
  date: string
  open: number | null
  high: number | null
  low: number | null
  close: number
  adjustedClose: number | null
  volume: number | null
  source: string
  isSimulated: boolean
  retrievedAtUtc: string
}

export interface ProviderStatus {
  name: string
  displayName: string
  isSimulated: boolean
  requiresApiKey: boolean
  isConfigured: boolean
  providesAdjustedClose: boolean
  rateLimit: string
  terms: string
}

export interface SyncLog {
  symbol: string
  success: boolean
  rowsReceived: number
  rowsInserted: number
  rowsUpdated: number
  rowsRejected: number
  duplicatesSkipped: number
  message: string | null
  completedAtUtc: string
}

export interface SyncJob {
  id: string
  status: JobStatus
  source: string
  symbols: string[]
  startDate: string
  endDate: string
  requestedAtUtc: string
  startedAtUtc: string | null
  completedAtUtc: string | null
  assetsTotal: number
  assetsCompleted: number
  assetsFailed: number
  message: string | null
  /** Empty in the market-data status (`logsIncluded` false); GET /market-data/jobs/{id} has them. */
  logs: SyncLog[]
  logsIncluded?: boolean
  /** Running or queued jobs in the status: symbols without a log yet. */
  pendingSymbols?: string[] | null
  /** Running jobs in the status: the symbol logged last. */
  lastSymbol?: string | null
}

/** A possible benchmark: an index or an ETF of the catalogue, never a single stock (D-86). Mirror of `BenchmarkDto`. */
export interface Benchmark {
  symbol: string
  name: string | null
  assetType: 'Etf' | 'Index'
  currency: string
  country: string | null
  /** What an ETF tracks ("NASDAQ-100"); null for indexes. */
  tracks: string | null
  /** Market lists it is the benchmark of ("DAX 40", "DAX 30 (historical)"). */
  benchmarkOf: string[]
  /** The application's default benchmark for new portfolios. */
  isDefault: boolean
  /** How many of the user's own portfolios use it. */
  myPortfolios: number
  hasPrices: boolean
  isEnabled: boolean
}

export interface AssetCoverage {
  assetId: number
  symbol: string
  name: string | null
  isEnabled: boolean
  source: string
  isSimulated: boolean
  observations: number
  firstDate: string | null
  lastDate: string | null
  hasAdjustedClose: boolean
  lastRetrievedAtUtc: string | null
  freshness: DataFreshness
  latestPrice: number | null
  latestPriceAsOfUtc: string | null
  lastSyncMessage: string | null
  lastSyncSuccess: boolean | null
  /** Trading currency of the instrument; latestPrice is in it. */
  currency: string
  assetType: 'Equity' | 'Etf' | 'Index'
}

/** Stored exchange rates of one currency (units per 1 EUR, the pivot of every conversion). */
export interface FxCoverage {
  currency: string
  source: string
  isSimulated: boolean
  observations: number
  firstDate: string
  lastDate: string
  latestUnitsPerEur: number
  lastRetrievedAtUtc: string
  freshness: DataFreshness
}

export interface MarketDataStatus {
  activeProvider: string
  activeProviderIsSimulated: boolean
  providers: ProviderStatus[]
  coverage: AssetCoverage[]
  recentJobs: SyncJob[]
  stalePriceDays: number
  generatedAtUtc: string
  currencies: FxCoverage[] | null
  /** An exchange-rate download of that source is running. */
  fxDownloadRunning: boolean
}

/** Result of starting an exchange-rate download (`started` false: nothing of the range was missing). */
export interface FxSync {
  started: boolean
  source: string
  currencies: string[]
  from: string
  to: string
}

export interface AppSettings {
  activeProvider: string
  defaultCurrency: string
  defaultRiskFreeRate: number
  defaultBenchmark: string
  stalePriceDays: number
  providers: ProviderStatus[]
  scheduledRefreshEnabled: boolean
  scheduledRefreshIntervalHours: number
}

export interface PortfolioSettings {
  universe: string[]
  lookbackDays: number
  objective: ObjectiveKind
  covarianceMethod: CovarianceKind
  riskFreeRate: number
  benchmarkSymbol: string
  minWeight: number
  maxWeight: number
  maxHoldings: number | null
  minPositionWeight: number | null
  cashReserve: number
  maxTurnover: number | null
  sectorLimits: Record<string, number>
  /** Maximum weight per market, currency and stock label (AMIR-66); label limits are left out of backtests. */
  countryLimits: Record<string, number>
  currencyLimits: Record<string, number>
  labelLimits: Record<string, number>
  /** Minimum weight per sector, market, currency and label (AMIR-66); with the limits above a range per group. */
  sectorMinimums: Record<string, number>
  countryMinimums: Record<string, number>
  currencyMinimums: Record<string, number>
  labelMinimums: Record<string, number>
  excludedSymbols: string[]
  targetReturn: number | null
  maxVolatility: number | null
  transactionCostBps: number
  minimumFee: number
  allowFractionalShares: boolean
  rebalanceFrequency: RebalanceKind
  rebalanceDriftThreshold: number
}

export interface PortfolioSummary {
  id: string
  name: string
  baseCurrency: string
  initialInvestment: number
  cashBalance: number
  /** Null when a position cannot be converted into the base currency (see valuationProblems). */
  marketValue: number | null
  totalValue: number | null
  holdings: number
  createdAtUtc: string
  updatedAtUtc: string
  valuationProblems?: string[] | null
  description: string | null
  status: PortfolioStatus
  archivedAtUtc: string | null
  /** Deposits − withdrawals, in the base currency. */
  netContributions: number
  /** Total value − net contributions; null when the portfolio cannot be valued. */
  profitLoss: number | null
  /** Latest stored price date among held positions. */
  valuationDate: string | null
  stalePositions: number
  usesSimulatedData: boolean
  latestOptimizationAtUtc: string | null
  lastTradeAtUtc: string | null
  /** The same figures in the overview's chosen currency (overview only). */
  inCurrency?: PortfolioInCurrency | null
}

/**
 * A portfolio's figures in a reporting currency (viewing only): today's value at the latest rates, every deposit and
 * withdrawal at the rate of its own date – so profit/loss includes the currency effect. Null amounts come with problems.
 */
export interface PortfolioInCurrency {
  currency: string
  totalValue: number | null
  marketValue: number | null
  cash: number | null
  netContributions: number | null
  profitLoss: number | null
  problems: string[]
}

export type PortfolioStatus = 'Active' | 'Archived'

/** The user's portfolios plus totals over the active ones (null – never partial – when one cannot be valued or converted). */
export interface PortfolioOverview {
  portfolios: PortfolioSummary[]
  currency: string
  totalValue: number | null
  totalNetContributions: number | null
  activePortfolios: number
  archivedPortfolios: number
  totalProblems: string[]
  methodology: string
}

export type PortfolioTransactionType = 'Buy' | 'Sell' | 'Deposit' | 'Withdrawal' | 'Dividend' | 'Fee'

export interface RecordTransactionRequest {
  type: PortfolioTransactionType
  symbol?: string
  quantity?: number
  price?: number
  amount?: number
  fee?: number
  /** yyyy-MM-dd; defaults to today on the server. */
  date?: string
  note?: string
}

/** A manually recorded transaction (simulated bookkeeping – not evidence of a real trade). */
export interface PortfolioTransaction {
  id: string
  portfolioId: string
  type: PortfolioTransactionType
  symbol: string | null
  quantity: number | null
  /** Per share, in `currency` (the stock's trading currency). */
  price: number | null
  currency: string
  fxRate: number
  fxRateDate: string | null
  fxSource: string | null
  /** In the portfolio currency. */
  fees: number
  /** Signed cash effect in the portfolio currency. */
  cashAmount: number
  effectiveDate: string
  bookedAtUtc: string
  note: string | null
  executionId: string | null
  reversesId: string | null
  reversedById: string | null
  realizedPnl: number | null
  cashBalanceAfter: number
  idempotentReplay: boolean
}

export interface Portfolio {
  id: string
  name: string
  baseCurrency: string
  initialInvestment: number
  cashBalance: number
  settings: PortfolioSettings
  createdAtUtc: string
  updatedAtUtc: string
  version: number
  description: string | null
  status: PortfolioStatus
  archivedAtUtc: string | null
}

export interface Holding {
  assetId: number
  symbol: string
  name: string | null
  sector: string | null
  quantity: number
  averageCost: number
  costBasis: number
  latestPrice: number | null
  priceDate: string | null
  priceIsStale: boolean
  marketValue: number | null
  weight: number | null
  unrealizedPnl: number | null
  unrealizedReturn: number | null
  realizedPnl: number
  targetWeight: number | null
  weightDeviation: number | null
  dailyChange: number | null
  updatedAtUtc: string
  /** Trading currency; latestPrice is in it. Money amounts are in the valuation currency. */
  currency: string
  /** Valuation-currency units per unit of `currency` at the price date (null for the same currency). */
  fxRate: number | null
  fxRateDate: string | null
  valuationProblem: string | null
}

/** Share of value per currency (unhedged currency exposure). */
export interface CurrencyExposure {
  currency: string
  weight: number
  holdings: number
}

export interface Valuation {
  /** Null when a position cannot be converted (see valuationProblems): no partial total is shown. */
  marketValue: number | null
  cashBalance: number
  totalValue: number | null
  investedFraction: number
  totalCostBasis: number
  unrealizedPnl: number
  realizedPnl: number
  totalFees: number
  netContributions: number
  dailyChange: number | null
  dailyChangePercent: number | null
  totalReturn: number
  benchmarkReturn: number | null
  excessReturnVsBenchmark: number | null
  benchmarkSymbol: string
  valuationDate: string | null
  priceSource: string
  usesSimulatedData: boolean
  warnings: string[]
  /** Valuation (reporting) currency. */
  currency: string
  /** Currency of the paper account's cash, cost basis and returns. */
  accountCurrency: string
  accountToReportingRate: number | null
  fxSource: string | null
  currencyExposure: CurrencyExposure[] | null
  valuationProblems: string[] | null
}

export interface HoldingsResponse {
  summary: Valuation
  holdings: Holding[]
}

export interface Transaction {
  id: string
  orderId: string
  symbol: string
  side: OrderSide
  quantity: number
  price: number
  priceDate: string
  grossAmount: number
  fees: number
  netCashFlow: number
  realizedPnl: number | null
  executedAtUtc: string
  /** Currency of `price`; amounts are in the portfolio currency. */
  currency: string
  /** Portfolio-currency units per unit of `currency` of the simulated exchange. */
  fxRate: number
  fxRateDate: string | null
  fxSource: string | null
}

export interface CashEntry {
  id: string
  type: string
  amount: number
  balanceAfter: number
  timestampUtc: string
  description: string
}

export interface Order {
  id: string
  batchId: string
  proposalId: string
  symbol: string
  side: OrderSide
  requestedQuantity: number
  filledQuantity: number
  status: OrderStatus
  executionPrice: number | null
  createdAtUtc: string
  message: string | null
  currency: string
  fxRate: number | null
}

export interface Allocation {
  symbol: string
  name: string | null
  sector: string | null
  weight: number
  expectedReturn: number
  volatility: number
  riskContribution: number | null
  /** Trading currency of the stock (returns converted into the run currency); absent on older runs. */
  currency?: string | null
}

export interface FrontierPoint {
  expectedReturn: number
  volatility: number
  sharpeRatio: number | null
  weights: Record<string, number>
}

export interface ReferencePortfolio {
  name: string
  expectedReturn: number | null
  volatility: number | null
  sharpeRatio: number | null
  note: string | null
}

export interface AssetStatistics {
  symbol: string
  expectedReturn: number
  volatility: number
  sharpeRatio: number | null
  droppedObservations: number
  usesAdjustedClose: boolean
}

export interface RunAnalytics {
  frontier: FrontierPoint[]
  correlationSymbols: string[]
  correlation: number[][]
  assetStatistics: AssetStatistics[]
  references: ReferencePortfolio[]
  inSample: { dates: string[]; cumulativeReturns: Record<string, number[]> } | null
  covarianceShrinkage: number
  excludedForData: string[]
}

export interface OptimizationRunSummary {
  id: string
  portfolioId: string
  createdAtUtc: string
  objective: ObjectiveKind
  status: RunStatus
  message: string
  expectedReturn: number | null
  volatility: number | null
  sharpeRatio: number | null
  assetCount: number
  periodStart: string | null
  periodEnd: string | null
  priceSource: string
  usesSimulatedData: boolean
  /** Currency of every value of the run. */
  currency: string
}

export interface OptimizationRun extends Omit<OptimizationRunSummary, 'assetCount'> {
  /** False while unsaved (D-80): held in memory only until Save. */
  isSaved?: boolean
  symbols: string[]
  observations: number
  dataSnapshotHash: string
  settings: PortfolioSettings
  solverIterations: number
  solverCalls: number
  durationMs: number
  diagnostics: string[]
  allocation: Allocation[]
  analytics: RunAnalytics
  methodology: string
  /** FX source used to convert prices in other currencies (null when none were). */
  fxSource: string | null
  currencyExposure: CurrencyExposure[] | null
}

export interface ProposalLine {
  symbol: string
  companyName: string | null
  price: number | null
  priceDate: string | null
  priceIsStale: boolean
  targetWeight: number
  currentWeight: number
  resultingWeight: number
  currentQuantity: number
  targetValue: number
  targetQuantity: number
  orderQuantity: number
  action: ProposalAction
  estimatedTradeValue: number
  estimatedCost: number
  note: string | null
  /** Currency of `price`; values and costs are in the portfolio currency. */
  currency: string
  fxRate: number | null
  fxRateDate: string | null
}

export interface TradeProposal {
  id: string
  portfolioId: string
  optimizationRunId: string | null
  createdAtUtc: string
  status: ProposalStatus
  allowFractionalShares: boolean
  portfolioValue: number
  cashBefore: number
  estimatedCashAfter: number
  estimatedCosts: number
  totalBuys: number
  totalSells: number
  targetCashWeight: number
  resultingCashWeight: number
  notes: string[]
  lines: ProposalLine[]
}

export interface PaperTradeResult {
  batchId: string
  proposalId: string
  executedAtUtc: string
  idempotentReplay: boolean
  totalFees: number
  cashAfter: number
  orders: Order[]
  notes: string[]
}

export interface PeriodReturn {
  year: number
  month: number
  portfolio?: number | null
  benchmark: number | null
}

export interface Performance {
  portfolioId: string
  benchmarkSymbol: string
  from: string | null
  to: string | null
  /** `value` is cash + positions; `cash` its cash part (invested = value − cash). */
  series: { date: string; value: number; cumulativeReturn: number; benchmarkCumulativeReturn: number | null; drawdown: number; cash: number | null }[]
  totalReturn: Metric
  annualizedReturn: Metric
  annualizedVolatility: Metric
  sharpeRatio: Metric
  sortinoRatio: Metric
  maxDrawdown: Metric
  benchmarkReturn: Metric
  monthlyReturns: PeriodReturn[]
  methodology: string
  priceSource: string
  usesSimulatedData: boolean
  warnings: string[]
  currency: string
}

export interface Risk {
  portfolioId: string
  lookbackDays: number
  from: string | null
  to: string | null
  observations: number
  confidenceLevel: number
  annualizedVolatility: Metric
  valueAtRisk: Metric
  conditionalValueAtRisk: Metric
  beta: Metric
  trackingError: Metric
  informationRatio: Metric
  sharpeRatio: Metric
  maxDrawdown: Metric
  contributions: { symbol: string; weight: number; riskContribution: number | null; volatility: number }[]
  correlationSymbols: string[]
  correlation: number[][]
  methodology: string
  warnings: string[]
  currency: string
}

export interface BacktestRequest {
  name?: string
  universe: string[]
  startDate: string
  endDate: string
  initialCapital: number
  rebalanceFrequency: RebalanceKind
  objective: ObjectiveKind
  covarianceMethod: CovarianceKind
  lookbackDays: number
  transactionCostBps: number
  riskFreeRate: number
  benchmarkSymbol: string | null
  minWeight: number
  maxWeight: number
  cashReserve: number
  maxHoldings: number | null
  targetReturn: number | null
  maxVolatility: number | null
  /** Analysis currency; stocks in other currencies are converted with dated FX rates. */
  currency?: string | null
  portfolioId?: string | null
  /** Set by the server for a backtest of a stored optimization. */
  strategy?: StrategySnapshot | null
}

/** Mathematical = a mean-variance optimization run; MachineLearning = an ML experiment. */
export type OptimizationKind = 'Mathematical' | 'MachineLearning'
export interface StrategyRef { kind: OptimizationKind; id: string }
/** A successful optimization of a portfolio that can be backtested or compared. */
export interface PortfolioStrategy {
  kind: OptimizationKind; id: string; label: string; detail: string; createdAtUtc: string; stocks: number; currency: string; usesSimulatedData: boolean
  universe: string[]; benchmarkSymbol: string
  /** Calendar days of prices a simulation needs before its start (lookback or ML training history). */
  historyDaysBeforeStart: number
}
/** Frozen settings of an optimization, copied when a backtest or comparison is submitted. */
export interface StrategySnapshot {
  kind: OptimizationKind
  sourceId: string
  label: string
  sourceCreatedAtUtc: string
  currency: string
  universe: string[]
  benchmarkSymbol: string
  mathSettings?: PortfolioSettings | null
  mathObjective?: string | null
  mlConfiguration?: MlExperimentRequest | null
  mlHyperparameters?: Record<string, number> | null
  mlFeatures?: string[] | null
  mlValidationEnd?: string | null
  mlTestStart?: string | null
  mlFeatureSetVersion?: string | null
}
export interface StrategyBacktestRequest {
  name?: string | null
  portfolioId: string
  strategy: StrategyRef
  startDate: string
  endDate: string
  initialCapital: number
  rebalanceFrequency: RebalanceKind
  transactionCostBps: number
}

export interface BacktestSeriesMetrics {
  name: string
  totalReturn: number
  annualizedReturn: Metric
  annualizedVolatility: Metric
  sharpeRatio: Metric
  sortinoRatio: Metric
  maxDrawdown: Metric
  totalTurnover: number
  totalTransactionCosts: number
}

export interface BacktestResult {
  dates: string[]
  values: Record<string, number[]>
  drawdowns: Record<string, number[]>
  metrics: BacktestSeriesMetrics[]
  rebalances: {
    signalDate: string
    executionDate: string
    weights: Record<string, number>
    eligibleSymbols: string[]
    turnover: number
    transactionCosts: number
    portfolioValue: number
    optimizationSucceeded: boolean
    message: string
  }[]
  monthlyReturns: { year: number; month: number; portfolio: number | null; benchmark: number | null }[]
  beta: Metric
  trackingError: Metric
  informationRatio: Metric
  warnings: string[]
  methodology: string
}

export interface BacktestSummary {
  id: string
  name: string
  status: JobStatus
  createdAtUtc: string
  completedAtUtc: string | null
  priceSource: string
  usesSimulatedData: boolean
  error: string | null
  portfolioId?: string | null
  strategyKind?: OptimizationKind | null
  strategyLabel?: string | null
  /** The backtested optimization (D-77). */
  strategyId?: string | null
  /** False while it belongs to an unsaved optimization (D-80). */
  isSaved?: boolean
}

export interface Backtest extends BacktestSummary {
  startedAtUtc: string | null
  config: BacktestRequest
  result: BacktestResult | null
}

// ---------------------------------------------------------------- identity & administration

export type UserAccountStatus = 'Pending' | 'Approved' | 'Rejected' | 'Suspended'

export interface CurrentUser {
  id: string
  email: string
  displayName: string
  status: UserAccountStatus
  roles: string[]
  isAdministrator: boolean
  createdAtUtc: string
  /** An administrator reset the password: the user must choose a new one before using the application. */
  credentialResetPending: boolean
}

export interface UserSummary {
  id: string
  email: string
  displayName: string
  status: UserAccountStatus
  roles: string[]
  createdAtUtc: string
  statusChangedAtUtc: string | null
  statusReason: string | null
  lastLoginAtUtc: string | null
  isLockedOut: boolean
  /** Automated-test account (reserved .test domain). */
  isTestAccount: boolean
  /** An administrator reset the password; the user has not chosen a new one yet. */
  credentialResetPending: boolean
}

/** An administrator's password reset: the one-time password, returned once. */
export interface OneTimeCredential {
  oneTimePassword: string
  message: string
}

export interface AdminOverview {
  accounts: { pending: number; approved: number; rejected: number; suspended: number; administrators: number; testAccounts: number }
  activity: {
    optimizationRuns: number
    optimizationRunsLast30Days: number
    mlExperiments: number
    mlExperimentsFailed: number
    mlExperimentsActive: number
    strategyComparisons: number
    backtests: number
    portfolios: number
  }
  recentRuns: { kind: string; id: string; name: string; status: string; ownerName: string; ownerEmail: string; createdAtUtc: string }[]
  marketData: {
    activeProvider: string
    providers: { name: string; displayName: string; isConfigured: boolean; requiresApiKey: boolean; isSimulated: boolean; rateLimit: string; remainingRequestsToday: number | null }[]
    indices: { code: string; name: string; members: number; withQuote: number; withQuoteToday: number; withHistory: number; verifiedOn: string | null }[]
    recentQuoteRefreshes: QuoteRefreshRun[]
    lastHistorySync: { id: string; status: string; requestedAtUtc: string; completedAtUtc: string | null; assetsTotal: number; assetsFailed: number; message: string | null } | null
  }
  generatedAtUtc: string
}

export interface AuditEvent {
  id: number
  timestampUtc: string
  actorUserId: string | null
  actorEmail: string | null
  action: string
  targetType: string | null
  targetId: string | null
  success: boolean
  details: string | null
  ipAddress: string | null
}

// ---------------------------------------------------------------- stock discovery

export type QuoteKind = 'None' | 'DelayedQuote' | 'LastClose'

export interface Sector {
  name: string
  stockCount: number
  withPriceData: number
}

/** Cross-filtered counts of the filter panel: each group applies every other filter but not its own ticks. */
export interface StockFacets {
  /** Stocks matching every filter. */
  total: number
  /** Stocks of all markets with the other filters (the "All markets" line). */
  marketTotal: number
  markets: FacetCount[]
  indices: FacetCount[]
  sectors: FacetCount[]
  labels: FacetCount[]
}

export interface FacetCount {
  key: string
  count: number
}

/** A stock label of the filter (AMIR-65) with its definition and how many stocks of the chosen markets carry it. */
export interface StockLabelCount {
  dimension: string
  dimensionName: string
  label: string
  definition: string
  count: number
}

export interface StockLabelSummary {
  computedAtUtc: string | null
  labels: StockLabelCount[]
}

/** One label dimension of one stock: its label (or null) and the explanation with the numbers it used. */
export interface StockLabel {
  dimension: string
  dimensionName: string
  method: string
  label: string | null
  definition: string | null
  value: number | null
  /** Percentile rank 0–1 in the market (Size: share of the market held by larger companies). */
  percentile: number | null
  peerGroup: string | null
  peerCount: number
  explanation: string
  asOf: string | null
  isSimulated: boolean
}

export interface StockLabels {
  symbol: string
  status: 'Available' | 'NotComputed' | 'NotApplicable'
  computedAtUtc: string | null
  dimensions: StockLabel[]
}

export interface MarketIndex {
  code: string
  name: string
  country: string
  currency: string
  benchmarkSymbol: string | null
  isHistorical: boolean
  description: string | null
  members: number
  membersWithPriceHistory: number
  membersWithQuotes: number
  source: string
  sourceUrl: string | null
  sourceRevision: string | null
  licence: string | null
  verifiedOn: string | null
}

export interface Market {
  country: string
  name: string
  indices: MarketIndex[]
  /** Stocks and ETFs of the market, each once (its listings plus members of its indices listed elsewhere). */
  instruments?: number
}

export interface QuoteRefreshRun {
  id: string
  trigger: string
  source: string
  status: JobStatus
  requestedAtUtc: string
  startedAtUtc: string | null
  completedAtUtc: string | null
  symbolsRequested: number
  updated: number
  unchanged: number
  failed: number
  message: string | null
  reused: boolean
}

export type QuoteRefreshOutcome = 'Updated' | 'Fresh' | 'Failed' | 'Unsupported' | 'NotFound'

export interface QuoteRefreshResult {
  items: { symbol: string; outcome: QuoteRefreshOutcome; message: string | null }[]
  stocks: StockListItem[]
}

export interface StockQuote {
  symbol: string
  price: number | null
  currency: string
  kind: QuoteKind
  priceDate: string | null
  asOfUtc: string | null
  previousClose: number | null
  previousCloseDate: string | null
  change: number | null
  changePercent: number | null
  provider: string | null
  retrievedAtUtc: string | null
  isSimulated: boolean
  isStale: boolean
  /** Retrieved longer ago than the server's cache window; a refresh may give a newer price. */
  isCached: boolean
  description: string
}

export interface StockListItem {
  id: number
  symbol: string
  name: string | null
  sector: string | null
  industry: string | null
  exchange: string | null
  /** ISO country of the listing venue. */
  country: string | null
  /** Index codes the stock belongs to (SP500, DAX40, …). */
  indices: string[]
  currency: string
  assetType: 'Equity' | 'Etf' | 'Index'
  isTracked: boolean
  observations: number
  firstDate: string | null
  lastDate: string | null
  quote: StockQuote
  /** Labels (AMIR-65: Value, Large cap, Defensive, …) in dimension order; absent or empty before the first computation. */
  labels?: string[]
  /** What an ETF or index tracks ("S&P 500 Communication Services sector"); null for stocks. */
  tracks?: string | null
}

export interface StockDetail {
  stock: StockListItem
  metadataSource: string | null
  metadataUpdatedAtUtc: string | null
  hasAdjustedCloses: boolean
  dataSource: string
  isin: string | null
  mic: string | null
}

export interface CatalogueImportResult {
  rows: number
  inserted: number
  updated: number
  unchanged: number
  errors: string[]
}

// ---------------------------------------------------------------- machine learning

export type ModelFamily = 'RidgeRegression' | 'LogisticRegression' | 'RandomForest' | 'GradientBoosting'
export type PredictionTarget = 'ForwardReturn' | 'ForwardExcessReturn' | 'OutperformBenchmark' | 'ForwardVolatility'
export type WeightingMethod = 'EqualWeight' | 'RankWeighted' | 'InverseVolatility' | 'ScoreProportional'

export interface MlExperimentRequest {
  name?: string | null
  /** Keep the result unsaved until Save (D-80); the app always sends true. */
  draft?: boolean
  universe: string[]
  benchmarkSymbol: string
  /** Analysis currency; stocks in other currencies are converted with dated FX rates. */
  currency?: string | null
  /** Portfolio the experiment belongs to; its base currency is used. */
  portfolioId?: string | null
  modelFamily: ModelFamily
  target: PredictionTarget
  horizonDays: number
  historyYears: number
  features: string[]
  sampleStepDays: number
  trainFraction: number
  validationFraction: number
  embargoDays: number
  hyperparameters?: Record<string, number> | null
  seed: number
  topK: number
  weighting: WeightingMethod
  maxWeight: number
  cashReserve: number
  minimumScore?: number | null
  maxTurnover?: number | null
  sectorLimits: Record<string, number>
  rebalance: RebalanceKind
  retrainEveryRebalances: number
  trainingWindowDays?: number | null
  transactionCostBps: number
  initialCapital: number
  riskFreeRate: number
}

export interface NamedOption { value: string; label: string; description: string }

export interface MlCatalog {
  modelFamilies: { value: ModelFamily; label: string; description: string; supportedTargets: PredictionTarget[]; defaultSearchSpaceRegression: Record<string, number>[]; defaultSearchSpaceClassification: Record<string, number>[] }[]
  targets: NamedOption[]
  features: { name: string; group: string; definition: string; windowDays: number; requiresVolume: boolean; requiresBenchmark: boolean; requiresSectorPeers: boolean }[]
  featureSetVersion: string
  missingValuePolicy: string
  weightingMethods: NamedOption[]
  validationMethodology: string
  backtestMethodology: string
  maxUniverse: number
}

export interface MlExperimentSummary {
  id: string
  /** False while unsaved (D-80): held in memory only until Save. */
  isSaved?: boolean
  name: string
  status: JobStatus
  progressPercent: number
  progressMessage: string | null
  modelFamily: ModelFamily
  target: PredictionTarget
  horizonDays: number
  universeSize: number
  createdAtUtc: string
  completedAtUtc: string | null
  usesSimulatedData: boolean
  isExploratory: boolean
  testRankCorrelation: number | null
  testOutOfSampleR2: number | null
  testRocAuc: number | null
  backtestAnnualizedReturn: number | null
  error: string | null
  /** Portfolio the experiment belongs to (null: created before portfolios were recorded, until assigned). */
  portfolioId?: string | null
  currency?: string
  /** How predictions became weights (D-65); null for experiments listed without their configuration. */
  topK?: number | null
  weighting?: WeightingMethod | null
}

export interface RegressionMetrics { count: number; mae: number; rmse: number; outOfSampleR2: number | null; pooledRankCorrelation: number | null; directionalAccuracy: number | null }
export interface CalibrationBin { meanPredicted: number; observedFrequency: number; count: number }
export interface ClassificationMetrics {
  count: number; baseRate: number; meanPredicted: number; rocAuc: number | null; brier: number; baseRateBrier: number; brierSkillScore: number | null
  logLoss: number; accuracy: number; precision: number | null; recall: number | null; calibration: CalibrationBin[]
}
export interface RankingMetrics {
  datesEvaluated: number; topK: number; meanInformationCoefficient: number | null; informationCoefficientStdDev: number | null
  informationCoefficientTStat: number | null; nonOverlappingDates: number; topKMeanOutcome: number | null; universeMeanOutcome: number | null
  topKExcessOverUniverse: number | null; topKHitRate: number | null; topMinusBottomSpread: number | null; rankStability: number | null
}
export interface PeriodMetrics { period: string; regression: RegressionMetrics | null; classification: ClassificationMetrics | null; ranking: RankingMetrics }
export interface PeriodInfo { start: string; end: string; samples: number; decisionDates: number; purged: number }
export interface MlResults {
  targetDefinition: string
  featureNames: string[]
  trials: { hyperparameters: Record<string, number>; validationLoss: number; validationRankCorrelation: number | null }[]
  selectedHyperparameters: Record<string, number>
  trainMetrics: PeriodMetrics
  validationMetrics: PeriodMetrics
  testMetrics: PeriodMetrics
  baselines: { name: string; description: string; regression: RegressionMetrics | null; classification: ClassificationMetrics | null; ranking: RankingMetrics | null }[]
  permutationImportance: { feature: string; meanLossIncrease: number; stdDev: number }[]
  nativeExplanation: { method: string; values: { name: string; value: number }[]; interpretation: string }
  contributionMethod: string
  trainPeriod: PeriodInfo
  validationPeriod: PeriodInfo
  testPeriod: PeriodInfo
  totalSamples: number
  droppedSamples: number
  validationMethodology: string
  /** Per-stock path from stored prices to target weight; absent for experiments run before 2026-10-23. */
  eligibility?: AssetEligibility[] | null
}
export interface AssetEligibility {
  symbol: string
  storedPrices: number
  pricesInBenchmarkSpan: number
  pricesWithoutFx: number
  usablePrices: number
  samples: number | null
  labeledSamples: number | null
  droppedSamples: number | null
  rank: number | null
  targetWeight: number
  stage: string
  reason: string | null
}
export interface MlModelVersion {
  id: string; version: number; role: string; modelFamily: string; trainedFrom: string; trainedThrough: string; trainingSamples: number
  hyperparameters: Record<string, number>; featureNames: string[]; featureSetVersion: string; artifactSha256: string; artifactSizeBytes: number; createdAtUtc: string
}
export interface FeatureContribution { feature: string; featureValue: number | null; contribution: number }
export interface MlPrediction {
  symbol: string; name: string | null; sector: string | null; latestPrice: number | null; latestPriceDate: string | null
  predictedValue: number; score: number; rank: number; selected: boolean; targetWeight: number
  intervalLow: number | null; intervalHigh: number | null; drivers: FeatureContribution[]
  /** Trading currency of the stock; latestPrice is in it. */
  currency: string | null
}
export interface MlPredictionSet {
  id: string; modelVersionId: string; modelVersion: number; modelRole: string; modelTrainedThrough: string; asOfDate: string; createdAtUtc: string
  horizonDays: number; cashWeight: number; intervalMethod: string | null; notes: string[]; usesSimulatedData: boolean; predictions: MlPrediction[]
}
export interface MlExperiment {
  summary: MlExperimentSummary
  configuration: MlExperimentRequest
  featureSetVersion: string
  benchmarkSymbol: string
  symbols: string[]
  priceSource: string
  historyStart: string
  historyEnd: string
  dataSnapshotHash: string | null
  startedAtUtc: string | null
  durationMs: number | null
  warnings: string[]
  results: MlResults | null
  modelVersions: MlModelVersion[]
  latestPredictions: MlPredictionSet | null
  disclaimer: string
  currency: string
}

export interface StrategyPerformance {
  name: string; totalReturn: number; annualizedReturn: Metric; annualizedVolatility: Metric; sharpeRatio: Metric; sortinoRatio: Metric
  maxDrawdown: Metric; historicalVaR95: Metric; expectedShortfall95: Metric; totalTurnover: number; totalTransactionCosts: number
  transactionCostsFraction: number; rebalances: number; averageHoldings: number; averageMaxWeight: number; averageEffectiveHoldings: number
  excessAnnualizedReturn: Metric; beta: Metric; trackingError: Metric; informationRatio: Metric
}
export interface MlRebalanceRecord {
  signalDate: string; modelTrainedThrough: string; modelTrainingSamples: number; retrained: boolean; selected: string[]
  targetWeights: Record<string, number>; notes: string[]
}
export interface MlBacktest {
  dates: string[]
  values: Record<string, number[]>
  drawdowns: Record<string, number[]>
  performance: StrategyPerformance[]
  rebalances: MlRebalanceRecord[]
  monthlyReturns: { series: string; year: number; month: number; return: number }[]
  warnings: string[]
  methodology: string
}

// ---------------------------------------------------------------- strategy comparison

export type StrategyKind = 'Mathematical' | 'MachineLearning' | 'Hybrid' | 'EqualWeight' | 'Benchmark'
export type ComparisonUniverse = 'Intersection' | 'Union'

export interface StrategyComparisonRequest {
  name?: string | null
  portfolioId: string
  strategyA: StrategyRef
  strategyB: StrategyRef
  startDate?: string | null
  endDate?: string | null
  initialCapital: number
  benchmarkSymbol: string
  transactionCostBps: number
  rebalance: RebalanceKind
  universe: ComparisonUniverse
  includeHybrid: boolean
  riskFreeRate?: number | null
}

export interface ComparisonStrategy {
  key: string
  name: string
  kind: StrategyKind
  description: string
  values: number[]
  drawdowns: number[]
  rollingSharpe: (number | null)[]
  performance: StrategyPerformance
  monthlyReturns: { series: string; year: number; month: number; return: number }[]
  finalWeights: Record<string, number>
  averageWeights: Record<string, number>
  averageSectorExposure: Record<string, number>
  rebalances: { signalDate: string; executionDate: string; turnover: number; transactionCosts: number; holdings: number; succeeded: boolean; message: string }[]
}

export interface ComparisonResult {
  dates: string[]
  strategies: ComparisonStrategy[]
  overlaps: { strategyA: string; strategyB: string; commonHoldings: string[]; onlyA: string[]; onlyB: string[]; jaccardSimilarity: number; weightOverlap: number; averageWeightOverlap: number }[]
  universe: string[]
  universeNotes: string[]
  fairness: { isFair: boolean; sharedConventions: string[]; issues: string[] }
  rankingBySharpe: string[] | null
  rollingSharpeWindow: number
  methodology: string
  warnings: string[]
}

export interface StrategyComparisonSummary {
  id: string; name: string; status: JobStatus; progressPercent: number; progressMessage: string | null; createdAtUtc: string; completedAtUtc: string | null
  evaluationStart: string; evaluationEnd: string; optimizationRunId: string | null; mlExperimentId: string | null; usesSimulatedData: boolean
  isFair: boolean | null; error: string | null; portfolioId?: string | null; strategyLabels?: string[] | null
  /** The compared optimizations, A then B (D-77). */
  strategyIds?: string[] | null
}

export interface StrategyComparison {
  summary: StrategyComparisonSummary
  configuration: {
    request: StrategyComparisonRequest
    /** The two compared optimizations (also filled for comparisons stored before 2026-10-24). */
    strategies: StrategySnapshot[]
  }
  benchmarkSymbol: string
  priceSource: string
  dataSnapshotHash: string | null
  warnings: string[]
  result: ComparisonResult | null
  disclaimer: string
  /** Currency of both strategies, the benchmark and all results. */
  currency: string
}

// ---------------------------------------------------------------- watchlist & price history

export interface PricePoint {
  date: string
  price: number
}

export type HistoryRange = '1D' | '1M' | '3M' | '6M' | '1Y' | '5Y' | 'MAX'

/** Stored daily prices for a chart range. `change` is null (with `limitation`) when the stored history does not cover the range. */
export interface PriceHistory {
  symbol: string
  name: string | null
  currency: string
  exchange: string
  range: HistoryRange
  supported: boolean
  /** "Adjusted close" (splits and dividends) or "Close" (raw). */
  basis: string
  points: PricePoint[]
  baseDate: string | null
  basePrice: number | null
  endDate: string | null
  endPrice: number | null
  change: number | null
  availableFrom: string | null
  limitation: string | null
  source: string
  isSimulated: boolean
  lastRetrievedAtUtc: string | null
  supportedRanges: HistoryRange[]
}

/** A stock's change and sparkline over a range for the stock list (`GET /stocks/trends`, same calculation as the watchlist). */
export interface StockTrend {
  symbol: string
  period: PeriodChange
}

/** One reported-figure metric: an amount in `currency` or a fraction (ROIC, growth) for the period ending `asOf`; null with the reason otherwise. */
export interface FundamentalMetric {
  value: number | null
  currency: string | null
  asOf: string | null
  basis: string
  limitation: string | null
  /** Set when a growth rate is annualised over more than one fiscal year (the source skipped the year between). */
  spanYears?: number | null
}

/** Company figures of a stock for the stock list (`GET /stocks/fundamentals`); amounts in the company's reporting currency (the list converts them). */
export interface StockFundamentals {
  symbol: string
  status: 'Available' | 'Pending' | 'NotFound' | 'Error' | 'NotApplicable' | 'NotConfigured'
  marketCap: FundamentalMetric | null
  freeCashFlow: FundamentalMetric | null
  roic: FundamentalMetric | null
  revenueGrowth: FundamentalMetric | null
  ebit: FundamentalMetric | null
  ebitda: FundamentalMetric | null
  peRatio: FundamentalMetric | null
  revenue: FundamentalMetric | null
  /** Banks, insurers and other financials: pre-tax income, pre-provision operating profit and return on equity. */
  ebt: FundamentalMetric | null
  ppop: FundamentalMetric | null
  roe: FundamentalMetric | null
  /** Financials sector: the list shows EBT/PPOP instead of EBIT/EBITDA and ROE instead of ROIC. */
  usesFinancialMeasures: boolean
  retrievedAtUtc: string | null
  isSimulated: boolean
  message: string | null
}

/** One accounting-card row: a value per period (newest first), null where not reported or not computable, with the reason in `notes`. */
export interface FinancialRow {
  key: string
  label: string
  kind: 'amount' | 'perShare' | 'shares' | 'ratio' | 'multiple'
  currency: string | null
  values: (number | null)[]
  notes: (string | null)[]
}

export interface FinancialSection {
  key: 'income' | 'balance' | 'cashflow' | 'ratios'
  title: string
  rows: FinancialRow[]
}

/** Statement table of one period type ("FY" fiscal years, "Q" quarters), newest period first. */
export interface FinancialTable {
  periodType: 'FY' | 'Q'
  periodEnds: string[]
  sections: FinancialSection[]
}

export interface ValuationFigure {
  key: string
  label: string
  kind: 'amount' | 'multiple'
  value: number | null
  currency: string | null
  asOf: string | null
}

/** Accounting card of one stock (`GET /stocks/{symbol}/financials`); amounts in the company's reporting currency, not converted. */
export interface StockFinancials {
  symbol: string
  status: StockFundamentals['status']
  annual: FinancialTable | null
  quarterly: FinancialTable | null
  valuation: ValuationFigure[]
  usesFinancialMeasures: boolean
  retrievedAtUtc: string | null
  isSimulated: boolean
  message: string | null
}

/** Analyst data of one stock (`GET /stocks/{symbol}/analyst`, AMIR-59, D-70): third-party opinion, not a Matrix recommendation. */
export interface StockAnalyst {
  symbol: string
  status: StockFundamentals['status']
  /** Counts of the latest month only (`month` = its first day). */
  ratings: { month: string; strongBuy: number; buy: number; hold: number; sell: number; strongSell: number; total: number } | null
  /** The source's average rating (1 = strong buy … 5 = strong sell), its label and the number of analysts. */
  consensus: { mean: number | null; key: string | null; analystCount: number | null } | null
  /** Price targets in major units of `currency` (the listing's trading currency). */
  targets: { mean: number | null; median: number | null; low: number | null; high: number | null; currency: string | null } | null
  /** The most recent rating changes, newest first (`totalChanges` stored). */
  changes: AnalystRatingChange[]
  totalChanges: number
  retrievedAtUtc: string | null
  isSimulated: boolean
  message: string | null
  disclaimer: string
}

export interface AnalystRatingChange {
  gradedAtUtc: string
  firm: string
  fromGrade: string | null
  toGrade: string | null
  /** The source's code: up, down, main, init, reit. */
  action: string | null
  priceTargetAction: string | null
  priceTarget: number | null
  priorPriceTarget: number | null
  currency: string | null
}

export interface PeriodChange {
  range: HistoryRange
  change: number | null
  baseDate: string | null
  endDate: string | null
  basis: string
  limitation: string | null
  sparkline: PricePoint[]
}

export interface WatchlistItem {
  id: string
  addedAtUtc: string
  stock: StockListItem
  period: PeriodChange
}

export interface Watchlist {
  items: WatchlistItem[]
  range: HistoryRange
  maxEntries: number
  note: string
}

export interface WatchlistAddResult {
  item: WatchlistItem
  historyQueued: boolean
}

// ---------------------------------------------------------------- financial news

export type NewsCategory =
  | 'General' | 'Earnings' | 'CorporateTransaction' | 'RegulatoryLegal' | 'CentralBank' | 'Macroeconomic'
  | 'Geopolitical' | 'CommoditiesEnergy' | 'CurrenciesBonds' | 'MarketIndex'

export type NewsScope = 'Company' | 'Market' | 'Macro'

export interface NewsAsset {
  symbol: string
  name: string | null
  matchMethod: string
  onWatchlist: boolean
}

export interface NewsRelevance {
  level: 'Low' | 'Medium' | 'High'
  points: number
  reasons: string[]
  note: string
}

export interface NewsArticle {
  id: string
  headline: string
  publisher: string
  url: string
  publishedAtUtc: string
  retrievedAtUtc: string
  summary: string | null
  imageUrl: string | null
  imageCredit: string | null
  category: NewsCategory
  categoryBasis: string
  scope: NewsScope
  region: string | null
  isOfficialSource: boolean
  isSimulated: boolean
  provider: string
  assets: NewsAsset[]
  relevance: NewsRelevance
  alsoReportedBy: string[]
}

export interface NewsSourceStatus {
  key: string
  provider: string
  displayName: string
  isConfigured: boolean
  isOfficial: boolean
  isSimulated: boolean
  coverage: string
  terms: string
  lastAttemptUtc: string | null
  lastSuccessUtc: string | null
  lastArticleCount: number
  lastError: string | null
}

export interface NewsFeed {
  items: NewsArticle[]
  page: number
  pageSize: number
  totalCount: number
  sources: NewsSourceStatus[]
  imagesEnabled: boolean
  notes: string[]
  /** Due sources are being refreshed in the background; the stored articles are shown meanwhile. */
  refreshing: boolean
}

export interface NewsFilters {
  category?: NewsCategory
  scope?: NewsScope
  region?: string
  symbol?: string
  watchlist?: boolean
  from?: string
  to?: string
  publisher?: string
  search?: string
  page?: number
  pageSize?: number
}

// ---------------------------------------------------------------- Wire feeds (stories; docs/financial-news.md › Wire feeds)

export type WireFeedName = 'latest' | 'watchlist' | 'companies' | 'markets' | 'macro'
export type AttentionLevel = 'High' | 'Medium' | 'Low'
export type MarketArea = 'Equities' | 'Rates' | 'Fx' | 'Commodities' | 'Volatility'

export interface WireSourceItem {
  articleId: string
  publisher: string
  url: string
  publishedAtUtc: string
  isOfficial: boolean
}

export interface WireAsset {
  symbol: string
  name: string | null
  assetType: string
  currency: string
  onWatchlist: boolean
  held: boolean
}

/** Something other than a company a story concerns, linked by the provider's tag or the official source that published it. */
export interface WireEntity {
  key: string
  name: string
  kind: 'Index' | 'Rates' | 'Currency' | 'Commodity' | 'Volatility' | 'CentralBank' | 'StatisticsOffice'
  kindLabel: string
  region: string | null
  currency: string | null
}

/** Rule-based attention with every reason; never a prediction of a price move. */
export interface WireAttention {
  level: AttentionLevel
  points: number
  reasons: string[]
  note: string
}

/** One event reported by one or more articles; headline, link and publisher are the earliest report's. */
export interface WireStory {
  id: string
  headline: string
  url: string
  publisher: string
  firstPublishedAtUtc: string
  lastPublishedAtUtc: string
  scope: NewsScope
  eventType: string
  eventTypeLabel: string
  eventTypeBasis: string | null
  marketArea: MarketArea | null
  region: string | null
  isOfficial: boolean
  isSimulated: boolean
  summary: string | null
  articleCount: number
  sources: WireSourceItem[]
  assets: WireAsset[]
  attention: WireAttention
  /** Why a personal feed shows the story (My Watchlist); empty elsewhere. */
  why: string[]
  ruleVersion: number
  /** Indexes, rates, currencies, commodities, central banks and statistics offices the story is linked to. */
  entities: WireEntity[]
}

/** One classification of a report under one rules version (append-only history; the current one is what the feeds use). */
export interface WireClassification {
  ruleVersion: number
  category: string
  categoryLabel: string
  categoryBasis: string
  scope: NewsScope
  eventType: string | null
  eventTypeLabel: string | null
  eventTypeBasis: string | null
  marketArea: MarketArea | null
  processedAtUtc: string
  trigger: 'Ingest' | 'Reclassification' | 'Backfill'
  note: string | null
  isCurrent: boolean
}

export interface WireReportClassifications {
  articleId: string
  publisher: string
  publishedAtUtc: string
  /** Newest rules version first. */
  classifications: WireClassification[]
}

/** Classification history of a story's reports (`/news/stories/{id}/classifications`). */
export interface WireClassificationHistory {
  storyId: string
  currentRuleVersion: number
  reports: WireReportClassifications[]
  notes: string[]
}

export interface WireSourceStatus {
  group: string
  status: 'Fresh' | 'Delayed' | 'Unavailable'
  lastSuccessUtc: string | null
  problem: string | null
}

export interface WireFeed {
  feed: string
  stories: WireStory[]
  nextCursor: string | null
  asOfUtc: string
  windowHours: number
  sources: WireSourceStatus[]
  notes: string[]
  /** Due sources are being refreshed in the background; stored stories are shown meanwhile. */
  refreshing: boolean
}

export interface WireCompany {
  symbol: string
  name: string | null
  sector: string | null
  currency: string
  onWatchlist: boolean
  held: boolean
  curated: boolean
  storyCount: number
  newestAtUtc: string
  stories: WireStory[]
}

export interface WireCompanies {
  companies: WireCompany[]
  nextCursor: string | null
  asOfUtc: string
  windowHours: number
  sources: WireSourceStatus[]
  notes: string[]
  refreshing: boolean
}

export interface WireMarketSection {
  area: MarketArea
  label: string
  storyCount: number
  stories: WireStory[]
  nextCursor: string | null
}

export interface WireMarkets {
  sections: WireMarketSection[]
  asOfUtc: string
  windowHours: number
  sources: WireSourceStatus[]
  notes: string[]
  refreshing: boolean
}

export interface WireQuery {
  hours?: number
  region?: string
  attention?: AttentionLevel
  search?: string
  cursor?: string
  pageSize?: number
  area?: MarketArea
  eventType?: string
  /** Only stories linked to this entity key (Market-wide and Macroeconomic). */
  entity?: string
}

/** A fact from the current valuation: a holding's weight or the portfolio's share in a currency (fraction; null if not valued). */
export interface WireExposure {
  kind: 'Holding' | 'Currency'
  label: string
  weight: number | null
  basis: string
}

export interface PortfolioNewsItem {
  story: WireStory
  exposure: WireExposure[]
}

export interface PortfolioNews {
  portfolioId: string
  currency: string
  items: PortfolioNewsItem[]
  nextCursor: string | null
  asOfUtc: string
  windowHours: number
  sources: WireSourceStatus[]
  notes: string[]
  problems: string[]
  refreshing: boolean
}

/** Response type of each Wire feed. */
export interface WireResponses {
  latest: WireFeed
  watchlist: WireFeed
  companies: WireCompanies
  markets: WireMarkets
  macro: WireFeed
}

// ---------------------------------------------------------------- portfolio reality check

export interface RealityFinding {
  kind: 'Fact' | 'Estimate' | 'Interpretation' | 'Caution'
  topic: string
  text: string
  basis: string | null
}

export interface HistoricalCheck {
  label: string
  from: string
  to: string
  days: number
  cumulativeReturn: number
  annualizedVolatility: Metric
  maxDrawdown: Metric
  valueAtRisk95: Metric
  expectedShortfall95: Metric
  worstDay: number
  worst20DayReturn: number | null
  benchmarkSymbol: string | null
  benchmarkCumulativeReturn: number | null
  benchmarkMaxDrawdown: Metric | null
  beta: Metric | null
}

export interface SensitivityScenario {
  key: string
  name: string
  description: string
  status: string
  message: string | null
  turnover: number | null
  largestChange: number | null
  largestChangeSymbol: string | null
  holdings: number | null
  expectedReturn: number | null
  volatility: number | null
  weights: { symbol: string; weight: number; savedWeight: number }[]
}

export interface RealityCheck {
  runId: string
  objective: string
  runCreatedAtUtc: string
  currency: string
  windowStart: string
  windowEnd: string
  observations: number
  priceSource: string
  usesSimulatedData: boolean
  dataChangedSinceRun: boolean
  concentration: {
    holdings: number; largestWeight: number; largestSymbol: string; topThreeWeight: number; hhi: number; effectiveHoldings: number
    sectors: { sector: string; weight: number; holdings: number }[]
  }
  risk: {
    volatility: number; diversificationRatio: number; effectiveRiskContributors: number | null; averageCorrelation: number | null
    highestCorrelation: { a: string; b: string; correlation: number } | null
    averageCorrelationOnStressDays: number | null; stressDays: number
    contributions: { symbol: string; weight: number; riskShare: number; volatility: number }[]
  }
  inSample: HistoricalCheck
  outOfSample: HistoricalCheck | null
  outOfSampleUnavailableReason: string | null
  scenarios: SensitivityScenario[]
  costs: { costBps: number; buildCost: number; largestSwitchTurnover: number | null; switchCost: number | null; switchCostAtTripleBps: number | null; note: string }
  findings: RealityFinding[]
  nextSteps: string[]
  limitations: string[]
  methodology: string
  disclaimer: string
}

export interface EventHorizon {
  tradingDays: number
  date: string | null
  stockChange: number | null
  benchmarkChange: number | null
  difference: number | null
  limitation: string | null
}

export interface EventComparison {
  articleId: string
  headline: string
  symbol: string
  currency: string
  benchmarkSymbol: string | null
  basis: string
  source: string
  isSimulated: boolean
  publishedAtUtc: string
  publishedLocal: string
  timing: string
  referenceDate: string | null
  referencePrice: number | null
  horizons: EventHorizon[]
  overlappingArticles: NewsArticle[]
  limitations: string[]
  disclaimer: string
}

// ---------------------------------------------------------------- company profile

export type CompanyProfileStatus = 'Available' | 'NotFound' | 'NoReference' | 'Error' | 'NotConfigured'

/** Company description with its source; `description` is null unless `status` is Available (never invented). */
export interface CompanyProfile {
  symbol: string
  status: CompanyProfileStatus
  description: string | null
  sourceName: string | null
  sourceUrl: string | null
  licence: string | null
  language: string | null
  retrievedAtUtc: string | null
  /** An earlier description shown because the latest refresh failed. */
  isStale: boolean
  isSimulated: boolean
  message: string | null
}

// ---------------------------------------------------------------- exchange rates

export interface FxInfo {
  source: string
  description: string
  isSimulated: boolean
  currencies: string[]
  convention: string
  maxCarryForwardDays: number
  /** No longer published (e.g. BGN since the euro changeover): history up to lastRateDate only, no current rate. */
  discontinued: FxDiscontinued[]
}

export interface FxDiscontinued {
  currency: string
  lastRateDate: string
  note: string
}

export interface FxRate {
  from: string
  to: string
  /** Units of `to` per one unit of `from`. */
  rate: number
  observationDate: string
  carriedForwardDays: number
  source: string
  isSimulated: boolean
  note: string
}

export interface FxHistory {
  from: string
  to: string
  source: string
  isSimulated: boolean
  /** Published rates only (business days); units of `to` per one `from`. */
  points: { date: string; rate: number }[]
  note: string
}

export interface FxBoardRow {
  quote: string
  /** Units of `quote` per one unit of the board's base currency. */
  rate: number | null
  observationDate: string | null
  change1D: number | null
  change1M: number | null
  problem: string | null
}

export interface FxBoard {
  base: string
  source: string
  isSimulated: boolean
  rows: FxBoardRow[]
  note: string
}

/** Compact data status for the navigation (see MarketDataStatus for the per-instrument detail). */
export interface MarketDataSummary {
  activeProvider: string
  activeProviderIsSimulated: boolean
  /** Tracked instruments by freshness of their last stored close. */
  fresh: number
  stale: number
  missing: number
  lastRetrievedAtUtc: string | null
  syncRunning: boolean
  stalePriceDays: number
  asOfUtc: string
}

/** The data an analysis will use; checked before it starts (POST /market-data/check). */
export interface DataCheckRequest {
  symbols: string[]
  benchmarkSymbol?: string | null
  from: string
  to?: string | null
  currency?: string | null
}
export interface MissingPrice {
  symbol: string
  storedFrom: string | null
  storedTo: string | null
  storedPrices: number
  needsOlder: boolean
  needsRecent: boolean
  olderUnavailable: boolean
  downloadable: boolean
  explanation: string
}
export interface MissingRate {
  currency: string
  storedFrom: string | null
  storedTo: string | null
  missingFrom: string
  missingTo: string
  downloadable: boolean
  explanation: string
}
export interface DataCheck {
  currency: string
  from: string
  to: string
  complete: boolean
  downloadable: boolean
  downloading: boolean
  prices: MissingPrice[]
  rates: MissingRate[]
  notes: string[]
}
export interface DataDownload { syncJobIds: string[]; priceSymbols: string[]; currencies: string[] }

// ================================================================ Matrix Pilot (Pilot, docs/matrix-pilot.md)

export type PilotStatus = 'Disabled' | 'Active' | 'Paused' | 'KillSwitched'
export type PilotFrequency = 'Daily' | 'Weekly' | 'Monthly'
export type PilotPhase = 'Queued' | 'Observe' | 'Research' | 'Construct' | 'Critique' | 'Finalize' | 'Validate' | 'Execute' | 'Journal' | 'Complete'
export type PilotOutcome = 'Pending' | 'Rebalanced' | 'NoTrade' | 'Skipped' | 'Blocked' | 'Failed' | 'PausedByDrawdown'
export type PilotStepKind = 'Observation' | 'AiDecision' | 'ToolCall' | 'Calculation' | 'Validation' | 'Execution' | 'Outcome'

export interface PilotMandate {
  universe: string[]
  indexes: string[]
  excludedSymbols: string[]
  maxPositionWeight: number
  minPositionWeight: number
  minHoldings: number
  maxHoldings: number
  minCashWeight: number
  maxCashWeight: number
  maxTurnover: number
  minTradeValue: number
  sectorLimits: Record<string, number>
  currencyLimits: Record<string, number>
  countryLimits: Record<string, number>
  maxVolatility?: number | null
  drawdownPauseThreshold: number
  benchmark?: string | null
}

/** One fallback model of Matrix Pilot (used only while no model of a cycle has answered). */
export interface PilotFallbackModel { provider: string; model: string; available: boolean }

/** The configured models: `available` = at least one model of the list can be called. */
export interface PilotModel { provider: string; model: string; available: boolean; isTestModel: boolean; fallbacks: PilotFallbackModel[] }

export interface PilotPortfolioRow {
  portfolioId: string; name: string; baseCurrency: string; status: string; pilotStatus: PilotStatus | null; running: boolean
  lastDecisionAtUtc: string | null; nextDecisionAtUtc: string | null
}

export interface PilotHome { configuredModel: PilotModel; portfolios: PilotPortfolioRow[] }

export interface PilotPositionSnapshot { symbol: string; quantity: number; value?: number | null; weight?: number | null; priceDate?: string | null }

export interface PilotBaseline {
  atUtc: string; asOfDate: string; currency: string; portfolioValue: number; cash: number; positions: PilotPositionSnapshot[]
  benchmark: string; benchmarkLevel?: number | null; benchmarkDate?: string | null; note: string
}

export interface PilotEvaluation {
  cycles: number; rebalanced: number; noTrade: number; skipped: number; blocked: number; failed: number; pausedByDrawdown: number
  tradesBooked: number; fees: number; costDragPct: number | null; turnoverSum: number; averageTurnoverPerRebalance: number | null
  toolCalls: number; toolFailures: number; deniedToolRequests: number; inputTokens: number; outputTokens: number
  averageDaysBetweenDecisions: number | null; hitRate1M: number | null; hitRateSample: number
  fitRevisions: number; decisionsThatFittedFirstTime: number; unconstrainedPortfolios: number
}

export interface PilotCycleSummary {
  id: string; cycleKey: string; trigger: string; asOfUtc: string; createdAtUtc: string; completedAtUtc: string | null
  phase: PilotPhase; outcome: PilotOutcome; outcomeLabel: string; outcomeReason: string | null
  action: string | null; approach: string | null; confidence: string | null; targets: number; tradesBooked: number
  modelCalls: number; toolCalls: number; totalMs: number; provider: string; model: string; mandateVersion: number
}

export interface Pilot {
  id: string; portfolioId: string; portfolioName: string; baseCurrency: string; status: PilotStatus; displayStatus: string
  runningPhase: PilotPhase | null; frequency: PilotFrequency; mandateVersion: number; mandate: PilotMandate
  provider: string; model: string; fallbacks: PilotFallbackModel[]; effort: string; modelMatchesConfiguration: boolean
  createdAtUtc: string; enabledAtUtc: string | null; lastDecisionAtUtc: string | null; lastSuccessfulDecisionAtUtc: string | null
  nextDecisionAtUtc: string | null; pausedAtUtc: string | null; pauseReason: string | null; consecutiveFailures: number
  baseline: PilotBaseline | null; evaluation: PilotEvaluation; latestCycle: PilotCycleSummary | null; latestDecision: PilotCycleSummary | null
}

export interface PilotOverview {
  portfolioId: string; portfolioName: string; baseCurrency: string; portfolioActive: boolean; configuredModel: PilotModel
  pilot: Pilot | null; suggestedMandate: PilotMandate; label: string
}

export interface PilotFreshness { item: string; fresh: boolean; asOf?: string | null; detail: string }

export interface PilotObservation {
  asOfUtc: string; asOfDate: string; currency: string; portfolioValue: number | null; cash: number; holdings: PilotPositionSnapshot[]
  investableCount: number; freshness: PilotFreshness[]; liveDrawdown: number | null; liveReturn: number | null; pricesSimulated: boolean; notes: string[]
}

export interface PilotTarget { symbol: string; weight: number; role: string; thesis: string; whyNow: string; risks: string; invalidation: string }

export interface PilotDecision {
  action: string
  strategy: { approach: string; components: string[]; reason: string }
  targets: PilotTarget[]
  cashWeight: number
  rejected: { symbol: string; reason: string }[]
  rationale: string[]
  keyRisks: string[]
  invalidationConditions: string[]
  expectedHoldingDays: number
  confidence: string
  evidenceSteps: number[]
  critiqueResponse?: string | null
  mandateRequests: string[]
}

export interface PilotCritique { concerns: { area: string; severity: string; detail: string }[]; recommendation: string; summary: string }

export interface PilotCheck { name: string; passed: boolean; detail: string }
export interface PilotViolation { rule: string; detail: string; symbol?: string | null; proposed?: number | null; allowed?: number | null }

export interface PilotRiskSummary {
  volatility: number | null; effectiveHoldings: number | null; largestWeight: number | null; largestSymbol: string | null
  sectors: Record<string, number>; currencies: Record<string, number>; countries: Record<string, number>
  valueAtRisk95: number | null; maxDrawdown: number | null; observations: number; window: string
}

export interface PilotTradeLine { symbol: string; action: string; quantity: number; value: number; currentWeight: number; targetWeight: number; note?: string | null }

export interface PilotTradeEstimate {
  buys: number; sells: number; buyValue: number; sellValue: number; costs: number; turnover: number; lines: PilotTradeLine[]; notes: string[]
}

export interface PilotValidation { passed: boolean; checks: PilotCheck[]; violations: PilotViolation[]; risk: PilotRiskSummary | null; trades: PilotTradeEstimate | null }

export interface PilotExecuted {
  weights: { symbol: string; proposedWeight: number; executedWeight: number; quantity: number }[]
  cashWeight: number; portfolioValue: number; notes: string[]
}

export interface PilotStep {
  sequence: number; atUtc: string; kind: PilotStepKind; category: string; name: string; status: string; durationMs: number
  summary: string; inputJson: string | null; outputJson: string | null; outputHash: string | null
}

export interface PilotCycleDetail {
  summary: PilotCycleSummary; correlationId: string; modelReported: string | null; effort: string
  promptVersion: string; toolsVersion: string; schemaVersion: string; inputTokens: number; outputTokens: number
  dataMs: number; toolMs: number; modelMs: number; validationMs: number; executionMs: number
  observation: PilotObservation | null; decision: PilotDecision | null; critique: PilotCritique | null; validation: PilotValidation | null
  executed: PilotExecuted | null; proposalId: string | null; tradeBatchId: string | null; fees: number
  narrative: { key: string; title: string; paragraphs: string[] }[]; narrativeSource: string | null; steps: PilotStep[]
  initialDecision: PilotDecision | null; fitRevisions: number; unconstrained: PilotShadow | null; comparison: PilotPortfolioComparison | null
}

export interface PilotShadow {
  approach: string; targets: PilotTarget[]; cashWeight: number; justification: string[]; differencesFromMandate: string[]; keyRisks: string[]
  confidence: string; problems: string[]
}

export interface PilotPortfolioFigures {
  label: string; holdings: number; cashWeight: number; risk: PilotRiskSummary | null; diversificationRatio: number | null
  averageCorrelation: number | null; expectedShortfall95: number | null; worst20Days: number | null; betaToBenchmark: number | null
  trailingReturn12M: number | null; weights: { symbol: string; weight: number; sector: string | null; currency: string | null; country: string | null }[]
}

export interface PilotPortfolioComparison {
  mandate: PilotPortfolioFigures; unconstrained: PilotPortfolioFigures; rulesUnconstrainedBreaks: PilotViolation[]; sharedSymbols: string[]
  weightOverlap: number; narrative: { key: string; title: string; paragraphs: string[] }[]; narrativeSource: string; basis: string
}

export interface PilotEvent {
  id: number; atUtc: string; actor: 'Owner' | 'MatrixPilot' | 'System'; action: string; previousStatus: PilotStatus | null
  newStatus: PilotStatus | null; reason: string | null; cycleId: string | null; correlationId: string | null
}

export interface PilotMandateVersion { version: number; createdAtUtc: string; reason: string | null; changes: { field: string; before: string; after: string }[]; mandate: PilotMandate }

export interface PilotComparisonSeries {
  key: string; label: string; portfolioId: string | null; from: string | null; to: string | null
  points: { date: string; cumulativeReturn: number; drawdown: number }[]
  totalReturn: Metric; annualizedReturn: Metric; volatility: Metric; sharpe: Metric; sortino: Metric; maxDrawdown: Metric
  trades: number; fees: number; cashWeight: number | null; holdings: number; largestWeight: number | null; warnings: string[]
}

export interface PilotComparison {
  pilotPortfolioId: string; currency: string; baselineAtUtc: string | null; start: string | null
  pilot: PilotComparisonSeries; other: PilotComparisonSeries | null; benchmark: PilotComparisonSeries | null
  monthly: { month: string; pilot: number | null; other: number | null; benchmark: number | null }[]
  evaluation: PilotEvaluation; timeline: { atUtc: string; kind: string; text: string; cycleId: string | null }[]
  methodology: string; warnings: string[]
}

export interface PilotScorecard {
  rows: {
    cycleId: string; decidedAtUtc: string; action: string; outcome: string; approach: string; confidence: string; expectedHoldingDays: number
    targets: { symbol: string; weight: number; thesis: string; entryPrice: number | null; after1D: number | null; after1W: number | null; after1M: number | null }[]
    portfolioAfter1D: number | null; portfolioAfter1W: number | null; portfolioAfter1M: number | null; benchmarkAfter1M: number | null
    fitRevisions: number; mandateTargetsAfter1W: number | null; mandateTargetsAfter1M: number | null
    unconstrainedAfter1W: number | null; unconstrainedAfter1M: number | null
  }[]
  methodology: string
}

export interface PilotModelCheck {
  provider: string; model: string; ok: boolean
  status: 'ok' | 'not_configured' | 'key_rejected' | 'model_not_found' | 'rate_limited' | 'timeout' | 'unavailable' | 'provider_error'
  message: string; latencyMs: number | null; modelReported: string | null; checkedAtUtc: string
  /** Each fallback model's own check, in order. */
  fallbacks: PilotModelCheck[]
  /** At least one model of the list answered. */
  usable: boolean
}

/** Where a Ledger › Transactions row came from (D-66). */
export type ActivitySource = 'BookedByHand' | 'TradeProposal' | 'MatrixPilot' | 'StartingCash' | 'System'

/**
 * One row of Ledger › Transactions: a buy or sell (its fees and settlement included) or a cash flow from outside or
 * income. `amount` is the signed cash effect in the portfolio currency (+ in, − out); price and quantity are in `currency`.
 */
export interface PortfolioActivity {
  id: string
  kind: 'Buy' | 'Sell' | 'Deposit' | 'Withdrawal' | 'Dividend' | 'Fee' | 'Reversal'
  atUtc: string
  effectiveDate: string
  symbol: string | null
  quantity: number | null
  price: number | null
  currency: string
  fxRate: number
  amount: number
  fees: number
  realizedPnl: number | null
  source: ActivitySource
  proposalId: string | null
  journalId: string | null
  canReverse: boolean
  reversed: boolean
  reversal: boolean
  note: string | null
}

/**
 * A change that resolves a setup-check finding (AMIR-67), applied only when the user chooses it. Target: a setting
 * (MaxWeight, MinWeight, MaxHoldings, TargetReturn, MaxVolatility, RiskFreeRate, MaxTurnover), FetchPrices (group = symbols,
 * comma-separated) or a range end "Min:<kind>" / "Max:<kind>" with its group. Value: a fraction, a count for MaxHoldings.
 */
export interface SetupFix { target: string; group: string | null; value: number; label: string }
export interface SetupFinding { severity: 'Blocked' | 'Warning'; area: string; message: string; fixes: SetupFix[] }
export interface OptimizationCheck {
  canRun: boolean
  findings: SetupFinding[]
  stocks: number
  usable: number
  excluded: string[]
  periodStart: string | null
  periodEnd: string | null
  observations: number
  currency: string
  checkedAtUtc: string
}

/** A trial optimization (D-76): the whole run on the setup, nothing stored. Mirrors `OptimizationTrialDto`. */
export interface OptimizationTrial {
  status: string
  message: string | null
  expectedReturn: number | null
  volatility: number | null
  sharpeRatio: number | null
  holdings: number
  stocks: number
  /** Server time of the trial run; Solve's progress bar is an estimate from it. */
  elapsedMs: number
  checkedAtUtc: string
}
