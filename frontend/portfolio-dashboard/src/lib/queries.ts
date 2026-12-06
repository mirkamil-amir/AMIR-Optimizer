import { keepPreviousData, useQueries, useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { api } from './api'
import { wordCase } from './format'
import type {
  OptimizationTrial, OptimizationCheck,
  AppSettings, Asset, AuditEvent, Backtest, BacktestRequest, Benchmark, BacktestSummary, CashEntry, CatalogueImportResult, HoldingsResponse,
  FxSync, MarketDataStatus, OptimizationRun, OptimizationRunSummary, Order, PagedResult, PaperTradeResult, Performance, Portfolio,
  PortfolioSettings, PortfolioSummary, PriceBar, Risk, RunStatus, Sector, StockAnalyst, StockDetail, StockFacets, StockLabels, StockLabelSummary, StockFinancials, StockFundamentals, StockListItem, StockTrend, SyncJob, TradeProposal,
  Transaction, UserAccountStatus, UserSummary, OneTimeCredential, MlCatalog, MlExperiment, MlExperimentRequest, MlExperimentSummary, MlBacktest,
  MlPredictionSet, StrategyComparison, StrategyComparisonRequest, StrategyComparisonSummary, Market, QuoteRefreshRun, QuoteRefreshResult,
  AdminOverview, HistoryRange, PriceHistory, Watchlist, WatchlistAddResult, NewsFeed, NewsFilters, EventComparison, RealityCheck, CompanyProfile,
  WireFeedName, WireQuery, WireResponses, NewsSourceStatus, PortfolioNews, WireClassificationHistory,
  FxInfo, FxRate, FxHistory, FxBoard,
  PortfolioActivity, PortfolioOverview, PortfolioTransaction, RecordTransactionRequest, MarketDataSummary, DataCheck, DataCheckRequest, DataDownload,
  PortfolioStrategy, StrategyBacktestRequest,
  Pilot, PilotCycleDetail, PilotCycleSummary, PilotComparison, PilotEvent, PilotFrequency, PilotHome, PilotMandate, PilotMandateVersion, PilotOverview,
  PilotScorecard, PilotModelCheck,
} from './types'

const V1 = '/api/v1'

export const keys = {
  portfolios: ['portfolios'] as const,
  portfolio: (id: string) => ['portfolio', id] as const,
  overview: (currency?: string) => ['portfolios', 'overview', currency ?? ''] as const,
  journal: (id: string, page: number) => ['journal', id, page] as const,
  holdings: (id: string, currency?: string) => ['holdings', id, currency ?? ''] as const,
  transactions: (id: string, page: number, symbol?: string) => ['transactions', id, page, symbol ?? ''] as const,
  orders: (id: string, page: number, proposalId?: string) => ['orders', id, page, proposalId ?? ''] as const,
  activity: (id: string, page: number) => ['activity', id, page] as const,
  cash: (id: string, page: number) => ['cash', id, page] as const,
  proposals: (id: string) => ['proposals', id] as const,
  runs: (id: string) => ['runs', id] as const,
  run: (id: string) => ['run', id] as const,
  performance: (id: string, from?: string, currency?: string) => ['performance', id, from ?? '', currency ?? ''] as const,
  risk: (id: string) => ['risk', id] as const,
  status: ['market-status'] as const,
  // Under the status key, so every invalidation of the status also refreshes the summary.
  summary: ['market-status', 'summary'] as const,
  assets: ['assets'] as const,
  prices: (symbol: string, from?: string) => ['prices', symbol, from ?? ''] as const,
  settings: ['settings'] as const,
  backtests: ['backtests'] as const,
  backtest: (id: string) => ['backtest', id] as const,
  job: (id: string) => ['job', id] as const,
  history: (page: number, portfolioId?: string, status?: string, pageSize = 25) => ['history', page, portfolioId ?? '', status ?? '', pageSize] as const,
  sectors: ['sectors'] as const,
  stocks: (params: string) => ['stocks', params] as const,
  stock: (symbol: string) => ['stock', symbol] as const,
  // Under the status key: a download or a new instrument changes which benchmarks have prices.
  benchmarks: ['market-status', 'benchmarks'] as const,
  users: (status?: string, search?: string, page = 1) => ['admin-users', status ?? '', search ?? '', page] as const,
  audit: (page: number, action?: string) => ['admin-audit', page, action ?? ''] as const,
}

// ---------------------------------------------------------------- portfolios

/** Names and descriptions in word case wherever a portfolio is shown (owner, 2026-12-05) – display only, see `wordCase`. */
const cased = <T extends { name: string; description?: string | null }>(p: T): T => ({ ...p, name: wordCase(p.name), description: wordCase(p.description) })

export const usePortfolios = () => useQuery({ queryKey: keys.portfolios, queryFn: async () => (await api.get<PortfolioSummary[]>(`${V1}/portfolios`)).map(cased) })

export const usePortfolio = (id?: string) =>
  useQuery({ queryKey: keys.portfolio(id ?? ''), queryFn: async () => cased(await api.get<Portfolio>(`${V1}/portfolios/${id}`)), enabled: !!id })

/** Holdings valued in the portfolio currency, or in `currency` (a reporting conversion that changes nothing). */
export const useHoldings = (id?: string, currency?: string) =>
  useQuery({
    queryKey: keys.holdings(id ?? '', currency),
    queryFn: () => api.get<HoldingsResponse>(`${V1}/portfolios/${id}/holdings${currency ? `?currency=${currency}` : ''}`),
    enabled: !!id,
    placeholderData: keepPreviousData,
  })

export const useTransactions = (id: string | undefined, page = 1, symbol?: string, pageSize = 25) =>
  useQuery({
    queryKey: keys.transactions(id ?? '', page, symbol),
    queryFn: () => api.get<PagedResult<Transaction>>(`${V1}/portfolios/${id}/transactions?page=${page}&pageSize=${pageSize}${symbol ? `&symbol=${symbol}` : ''}`),
    enabled: !!id,
    placeholderData: keepPreviousData,
  })

/** Simulated orders, newest first; with `proposalId` only that proposal's (its order outcome in the Proposals tab). */
export const useOrders = (id: string | undefined, page = 1, proposalId?: string) =>
  useQuery({
    queryKey: keys.orders(id ?? '', page, proposalId),
    queryFn: () => api.get<PagedResult<Order>>(`${V1}/portfolios/${id}/orders?page=${page}&pageSize=${proposalId ? 200 : 25}${proposalId ? `&proposalId=${proposalId}` : ''}`),
    enabled: !!id,
    placeholderData: keepPreviousData,
  })

/** Ledger › Transactions: everything that added to or took from the portfolio, newest first (D-66). */
export const usePortfolioActivity = (id: string | undefined, page = 1) =>
  useQuery({
    queryKey: keys.activity(id ?? '', page),
    queryFn: () => api.get<PagedResult<PortfolioActivity>>(`${V1}/portfolios/${id}/activity?page=${page}&pageSize=50`),
    enabled: !!id,
  })

export const useCashLedger = (id: string | undefined, page = 1) =>
  useQuery({
    queryKey: keys.cash(id ?? '', page),
    queryFn: () => api.get<PagedResult<CashEntry>>(`${V1}/portfolios/${id}/cash-ledger?page=${page}&pageSize=25`),
    enabled: !!id,
    placeholderData: keepPreviousData,
  })

export const useProposals = (id?: string) =>
  useQuery({
    queryKey: keys.proposals(id ?? ''),
    queryFn: () => api.get<PagedResult<TradeProposal>>(`${V1}/portfolios/${id}/trade-proposals?pageSize=20`),
    enabled: !!id,
  })

export const usePerformance = (id?: string, from?: string, currency?: string) =>
  useQuery({
    queryKey: keys.performance(id ?? '', from, currency),
    queryFn: () => {
      const q = new URLSearchParams()
      if (from) q.set('from', from)
      if (currency) q.set('currency', currency)
      return api.get<Performance>(`${V1}/portfolios/${id}/performance${q.size ? `?${q}` : ''}`)
    },
    enabled: !!id,
    placeholderData: keepPreviousData,
  })

export const useRisk = (id?: string) =>
  useQuery({ queryKey: keys.risk(id ?? ''), queryFn: () => api.get<Risk>(`${V1}/portfolios/${id}/risk`), enabled: !!id })

/** All of the user's portfolios with a total over the active ones in `currency` (default: application currency). */
export const usePortfolioOverview = (currency?: string) =>
  useQuery({
    queryKey: keys.overview(currency),
    queryFn: async () => {
      const o = await api.get<PortfolioOverview>(`${V1}/portfolios/overview${currency ? `?currency=${currency}` : ''}`)
      return { ...o, portfolios: o.portfolios.map(cased) }
    },
    placeholderData: keepPreviousData,
  })

export interface CreatePortfolioBody {
  name: string
  description?: string
  initialInvestment: number
  baseCurrency: string
  settings?: PortfolioSettings
  /** Working universe for the optimizer (not holdings). */
  universe?: string[]
  maxWeight?: number
}

export function useCreatePortfolio() {
  const qc = useQueryClient()
  return useMutation({
    mutationFn: (body: CreatePortfolioBody) => api.post<Portfolio>(`${V1}/portfolios`, body),
    onSuccess: () => qc.invalidateQueries({ queryKey: keys.portfolios }),
  })
}

/** Everything that depends on one portfolio's state – refreshed after a booking or lifecycle change. */
function invalidatePortfolio(qc: ReturnType<typeof useQueryClient>, id: string) {
  qc.invalidateQueries({ queryKey: keys.portfolios })
  for (const k of ['portfolio', 'holdings', 'transactions', 'orders', 'cash', 'proposals', 'performance', 'risk', 'journal', 'activity']) {
    qc.invalidateQueries({ queryKey: [k, id] })
  }
}

export function useUpdatePortfolioDetails(id: string) {
  const qc = useQueryClient()
  return useMutation({
    mutationFn: (body: { name: string; description?: string | null }) => api.put<Portfolio>(`${V1}/portfolios/${id}/details`, body),
    onSuccess: () => invalidatePortfolio(qc, id),
  })
}

export function useArchivePortfolio() {
  const qc = useQueryClient()
  return useMutation({
    mutationFn: ({ id, archive }: { id: string; archive: boolean }) => api.post<Portfolio>(`${V1}/portfolios/${id}/${archive ? 'archive' : 'restore'}`),
    onSuccess: (p) => invalidatePortfolio(qc, p.id),
  })
}

export const useJournal = (id?: string, page = 1, pageSize = 50) =>
  useQuery({
    queryKey: [...keys.journal(id ?? '', page), pageSize],
    queryFn: () => api.get<PagedResult<PortfolioTransaction>>(`${V1}/portfolios/${id}/journal?page=${page}&pageSize=${pageSize}`),
    enabled: !!id,
  })

/** Books a manual transaction. One idempotency key per submitted form, so a double click books once. */
export function useRecordTransaction(id: string) {
  const qc = useQueryClient()
  return useMutation({
    mutationFn: ({ body, idempotencyKey }: { body: RecordTransactionRequest; idempotencyKey: string }) =>
      api.post<PortfolioTransaction>(`${V1}/portfolios/${id}/journal`, body, { 'Idempotency-Key': idempotencyKey }),
    onSuccess: () => invalidatePortfolio(qc, id),
  })
}

export function useReverseTransaction(id: string) {
  const qc = useQueryClient()
  return useMutation({
    mutationFn: ({ transactionId, idempotencyKey }: { transactionId: string; idempotencyKey: string }) =>
      api.post<PortfolioTransaction>(`${V1}/portfolios/${id}/journal/${transactionId}/reverse`, {}, { 'Idempotency-Key': idempotencyKey }),
    onSuccess: () => invalidatePortfolio(qc, id),
  })
}

export function useUpdatePortfolio(id: string) {
  const qc = useQueryClient()
  return useMutation({
    mutationFn: (body: { name: string; settings: PortfolioSettings }) => api.put<Portfolio>(`${V1}/portfolios/${id}`, body),
    onSuccess: () => {
      qc.invalidateQueries({ queryKey: keys.portfolio(id) })
      qc.invalidateQueries({ queryKey: keys.portfolios })
    },
  })
}

export function useDeletePortfolio() {
  const qc = useQueryClient()
  return useMutation({
    mutationFn: (id: string) => api.delete<void>(`${V1}/portfolios/${id}`),
    onSuccess: () => qc.invalidateQueries({ queryKey: keys.portfolios }),
  })
}

/** Refreshes the quotes of one portfolio's open positions (the server reuses quotes inside its cache window). */
export function useRefreshPortfolioQuotes() {
  const qc = useQueryClient()
  return useMutation({
    mutationFn: (id: string) => api.post<QuoteRefreshResult>(`${V1}/portfolios/${id}/quotes/refresh`),
    onSuccess: (result, id) => {
      mergeRefreshedStocks(qc, result)
      invalidatePortfolio(qc, id)
    },
  })
}

// ---------------------------------------------------------------- optimization & trading

export const useRuns = (id?: string) =>
  useQuery({
    queryKey: keys.runs(id ?? ''),
    queryFn: () => api.get<PagedResult<OptimizationRunSummary>>(`${V1}/portfolios/${id}/optimization-runs?pageSize=20`),
    enabled: !!id,
  })

export const useRun = (runId?: string) =>
  useQuery({ queryKey: keys.run(runId ?? ''), queryFn: () => api.get<OptimizationRun>(`${V1}/optimization-runs/${runId}`), enabled: !!runId })

/** The setup check before a Math Optimization (AMIR-67): every problem with its fixes; stores nothing. */
export function useCheckOptimization(portfolioId: string) {
  return useMutation({
    // A newer check aborts the older request (the server stops between solves; AMIR-67, checks took 30–50 s when they piled up).
    mutationFn: ({ settings, signal }: { settings: PortfolioSettings; signal?: AbortSignal }) =>
      api.post<OptimizationCheck>(`${V1}/portfolios/${portfolioId}/optimization-check`, { settings }, undefined, signal),
  })
}

/** A trial optimization (D-76, Validate): the whole run on these settings, nothing stored; elapsedMs sizes Solve's progress estimate. */
export function useTrialOptimization(portfolioId: string) {
  return useMutation({
    mutationFn: ({ settings, signal }: { settings: PortfolioSettings; signal?: AbortSignal }) =>
      api.post<OptimizationTrial>(`${V1}/portfolios/${portfolioId}/optimization-trial`, { settings }, undefined, signal),
  })
}

/** Runs and stores an optimization. The settings are saved as portfolio defaults only when `persistSettings` is set. */
/**
 * Solve: the run is computed and held unsaved on the server (D-80) – nothing is stored, the portfolio's defaults do not
 * change – until `useSaveOptimization`.
 */
export function useRunOptimization(portfolioId: string) {
  const qc = useQueryClient()
  return useMutation({
    mutationFn: ({ settings, persistSettings }: { settings: PortfolioSettings; persistSettings: boolean }) =>
      api.post<OptimizationRun>(`${V1}/portfolios/${portfolioId}/optimization-runs`, { settings, persistSettings, frontierPoints: 30, draft: true }),
    onSuccess: (run) => qc.setQueryData(keys.run(run.id), run),
  })
}

/** Save (D-80): stores an unsaved run with its finished backtests (and its settings as defaults when chosen at Solve). */
export function useSaveOptimization(portfolioId: string) {
  const qc = useQueryClient()
  return useMutation({
    mutationFn: (runId: string) => api.post<OptimizationRun>(`${V1}/portfolios/${portfolioId}/optimization-runs/${runId}/save`, {}),
    onSuccess: (run) => {
      qc.setQueryData(keys.run(run.id), run)
      qc.invalidateQueries({ queryKey: keys.runs(portfolioId) })
      qc.invalidateQueries({ queryKey: keys.portfolio(portfolioId) })
      qc.invalidateQueries({ queryKey: ['history'] })
      qc.invalidateQueries({ queryKey: keys.backtests })
      qc.invalidateQueries({ queryKey: ['portfolio-strategies'] })
    },
  })
}

/** Optimization history of the signed-in user across portfolios. */
export const useOptimizationHistory = (page: number, portfolioId?: string, status?: RunStatus, pageSize = 25) =>
  useQuery({
    queryKey: keys.history(page, portfolioId, status, pageSize),
    queryFn: () => api.get<PagedResult<OptimizationRunSummary>>(
      `${V1}/optimization-runs?page=${page}&pageSize=${pageSize}${portfolioId ? `&portfolioId=${portfolioId}` : ''}${status ? `&status=${status}` : ''}`),
    placeholderData: keepPreviousData,
  })

export function useCreateProposal() {
  const qc = useQueryClient()
  return useMutation({
    mutationFn: (runId: string) => api.post<TradeProposal>(`${V1}/optimization-runs/${runId}/trade-proposals`),
    onSuccess: (p) => qc.invalidateQueries({ queryKey: keys.proposals(p.portfolioId) }),
  })
}

export function useRebalancePreview(portfolioId: string) {
  const qc = useQueryClient()
  return useMutation({
    mutationFn: (body: { optimizationRunId?: string; targetWeights?: Record<string, number> }) =>
      api.post<TradeProposal>(`${V1}/portfolios/${portfolioId}/rebalance-preview`, body),
    onSuccess: () => qc.invalidateQueries({ queryKey: keys.proposals(portfolioId) }),
  })
}

export function useExecuteProposal(portfolioId: string) {
  const qc = useQueryClient()
  return useMutation({
    mutationFn: ({ proposalId, idempotencyKey }: { proposalId: string; idempotencyKey: string }) =>
      api.post<PaperTradeResult>(`${V1}/portfolios/${portfolioId}/paper-trades`, { proposalId, confirm: true }, { 'Idempotency-Key': idempotencyKey }),
    onSuccess: () => {
      for (const k of ['holdings', 'transactions', 'orders', 'cash', 'proposals', 'performance', 'risk', 'portfolio', 'activity']) {
        qc.invalidateQueries({ queryKey: [k, portfolioId] })
      }
      qc.invalidateQueries({ queryKey: keys.portfolios })
    },
  })
}

// ---------------------------------------------------------------- market data & settings

export const useMarketStatus = (poll = false) =>
  useQuery({
    queryKey: keys.status,
    queryFn: () => api.get<MarketDataStatus>(`${V1}/market-data/status`),
    refetchInterval: (q) => (poll || q.state.data?.fxDownloadRunning || q.state.data?.recentJobs.some((j) => j.status === 'Queued' || j.status === 'Running') ? 2000 : 60_000),
  })

/** Compact data status (counts, latest retrieval, running download) for the navigation and dashboards. */
export const useMarketSummary = () =>
  useQuery({
    queryKey: keys.summary,
    queryFn: () => api.get<MarketDataSummary>(`${V1}/market-data/summary`),
    refetchInterval: (q) => (q.state.data?.syncRunning ? 2000 : 60_000),
  })

export const useAssets = () => useQuery({ queryKey: keys.assets, queryFn: () => api.get<Asset[]>(`${V1}/assets`) })

export const usePrices = (symbol?: string, from?: string) =>
  useQuery({
    queryKey: keys.prices(symbol ?? '', from),
    queryFn: () => api.get<PagedResult<PriceBar>>(`${V1}/assets/${encodeURIComponent(symbol!)}/prices?pageSize=5000${from ? `&from=${from}` : ''}`),
    enabled: !!symbol,
  })

export function useSync() {
  const qc = useQueryClient()
  return useMutation({
    mutationFn: (body: { symbols?: string[]; assetTypes?: ('Equity' | 'Etf' | 'Index')[]; startDate?: string; provider?: string; forceFullRefresh?: boolean; includeNotTracked?: boolean }) =>
      api.post<SyncJob>(`${V1}/market-data/sync`, body),
    onSuccess: () => qc.invalidateQueries({ queryKey: keys.status }),
  })
}

/** Downloads the missing exchange rates of every published currency since `startDate` (administrators; Market Data → Currencies). */
export function useFxSync() {
  const qc = useQueryClient()
  return useMutation({
    mutationFn: (body: { startDate?: string }) => api.post<FxSync>(`${V1}/fx/sync`, body),
    onSuccess: () => qc.invalidateQueries({ queryKey: keys.status }),
  })
}

/** Every possible benchmark – indexes and ETFs, never a single stock (D-86). */
export const useBenchmarks = () => useQuery({ queryKey: keys.benchmarks, queryFn: () => api.get<Benchmark[]>(`${V1}/benchmarks`), staleTime: 5 * 60_000 })

export function useCreateAsset() {
  const qc = useQueryClient()
  return useMutation({
    mutationFn: (body: { symbol: string; name?: string; currency?: string; assetType: 'Equity' | 'Etf' | 'Index'; sector?: string; tracks?: string }) =>
      api.post<Asset>(`${V1}/assets`, body),
    onSuccess: () => {
      qc.invalidateQueries({ queryKey: keys.assets })
      qc.invalidateQueries({ queryKey: keys.status })
    },
  })
}

export function useUpdateAsset() {
  const qc = useQueryClient()
  return useMutation({
    mutationFn: ({ symbol, ...body }: { symbol: string; isEnabled?: boolean; sector?: string }) => api.patch<Asset>(`${V1}/assets/${encodeURIComponent(symbol)}`, body),
    onSuccess: () => {
      qc.invalidateQueries({ queryKey: keys.assets })
      qc.invalidateQueries({ queryKey: keys.status })
    },
  })
}

export const useSettings = () => useQuery({ queryKey: keys.settings, queryFn: () => api.get<AppSettings>(`${V1}/settings`) })

export function useUpdateSettings() {
  const qc = useQueryClient()
  return useMutation({
    mutationFn: (body: { activeProvider: string; defaultCurrency: string; defaultRiskFreeRate: number; defaultBenchmark: string; stalePriceDays: number }) =>
      api.put<AppSettings>(`${V1}/settings`, body),
    onSuccess: () => qc.invalidateQueries(),
  })
}

// ---------------------------------------------------------------- backtests

/** The user's backtests; with `portfolioId` only those of that portfolio (its optimizations and custom backtests started in it). */
export const useBacktests = (portfolioId?: string) =>
  useQuery({
    queryKey: [...keys.backtests, portfolioId ?? ''],
    queryFn: () => api.get<PagedResult<BacktestSummary>>(`${V1}/backtests?pageSize=20${portfolioId ? `&portfolioId=${portfolioId}` : ''}`),
    refetchInterval: (q) => (q.state.data?.items.some((b) => b.status === 'Queued' || b.status === 'Running') ? 1500 : false),
  })

export const useBacktest = (id?: string) =>
  useQuery({
    queryKey: keys.backtest(id ?? ''),
    queryFn: () => api.get<Backtest>(`${V1}/backtests/${id}`),
    enabled: !!id,
    refetchInterval: (q) => (q.state.data && (q.state.data.status === 'Queued' || q.state.data.status === 'Running') ? 1000 : false),
  })

export function useCreateBacktest() {
  const qc = useQueryClient()
  return useMutation({
    mutationFn: (body: BacktestRequest) => api.post<Backtest>(`${V1}/backtests`, body),
    onSuccess: () => qc.invalidateQueries({ queryKey: keys.backtests }),
  })
}

/** Backtest of a stored optimization (mathematical run or ML experiment) of a portfolio. */
export function useCreateStrategyBacktest() {
  const qc = useQueryClient()
  return useMutation({
    mutationFn: (body: StrategyBacktestRequest) => api.post<Backtest>(`${V1}/backtests/from-strategy`, body),
    onSuccess: () => qc.invalidateQueries({ queryKey: keys.backtests }),
  })
}

/**
 * The portfolio's optimizations that can be backtested or compared (successful runs and linked ML experiments) – saved ones
 * only, unless `includeUnsaved` (the Backtesting step of an unsaved result, D-80).
 */
export const usePortfolioStrategies = (portfolioId: string | undefined, includeUnsaved = false) => useQuery({
  queryKey: ['portfolio-strategies', portfolioId, includeUnsaved],
  queryFn: () => api.get<PortfolioStrategy[]>(`${V1}/portfolios/${portfolioId}/strategies${includeUnsaved ? '?includeUnsaved=true' : ''}`),
  enabled: !!portfolioId,
})

// ---------------------------------------------------------------- stock discovery

export const useMarkets = () => useQuery({ queryKey: ['markets'], queryFn: () => api.get<Market[]>(`${V1}/markets`), staleTime: 60_000 })

export const useSectors = (filter: { country?: string; index?: string } = {}) => {
  const p = new URLSearchParams()
  if (filter.country) p.set('country', filter.country)
  if (filter.index) p.set('index', filter.index)
  const qs = p.toString()
  return useQuery({
    queryKey: [...keys.sectors, qs],
    queryFn: () => api.get<Sector[]>(`${V1}/sectors${qs ? `?${qs}` : ''}`),
    placeholderData: keepPreviousData,
  })
}

/** Every stock label with its definition, counted within the chosen markets/indices (AMIR-65). */
export const useStockLabelSummary = (filter: { country?: string; index?: string } = {}) => {
  const p = new URLSearchParams()
  if (filter.country) p.set('country', filter.country)
  if (filter.index) p.set('index', filter.index)
  const qs = p.toString()
  return useQuery({
    queryKey: ['stock-label-summary', qs] as const,
    queryFn: () => api.get<StockLabelSummary>(`${V1}/stocks/labels${qs ? `?${qs}` : ''}`),
    placeholderData: keepPreviousData,
    staleTime: 5 * 60_000,
  })
}

/** The labels of one stock with the numbers behind each (AMIR-65). */
export const useStockLabels = (symbol: string) =>
  useQuery({
    queryKey: ['stock-labels', symbol] as const,
    queryFn: ({ signal }) => api.get<StockLabels>(`${V1}/stocks/${encodeURIComponent(symbol)}/labels`, signal),
    staleTime: 5 * 60_000,
    enabled: !!symbol,
  })

export type StockSort = 'symbol' | 'name' | 'sector' | 'change' | 'change-desc'

export interface StockQuery {
  country?: string
  index?: string
  /** Any of these sectors (sent as one `sector` parameter each). */
  sectors?: string[]
  /** Stock labels (one `label` parameter each): any label of a dimension, every dimension named. */
  labels?: string[]
  search?: string
  symbols?: string[]
  withPrices?: boolean
  sort?: StockSort
  page?: number
  pageSize?: number
  /** Also find indexes (Radar's search, AMIR-71); every other list leaves them out. */
  includeIndexes?: boolean
}

function stockParams(q: StockQuery) {
  const p = new URLSearchParams()
  if (q.country) p.set('country', q.country)
  if (q.index) p.set('index', q.index)
  if (q.sort && q.sort !== 'symbol') p.set('sort', q.sort)
  q.sectors?.forEach((s) => p.append('sector', s))
  q.labels?.forEach((l) => p.append('label', l))
  if (q.search) p.set('search', q.search)
  if (q.symbols?.length) p.set('symbols', q.symbols.join(','))
  if (q.withPrices !== undefined) p.set('withPrices', String(q.withPrices))
  if (q.includeIndexes) p.set('includeIndexes', 'true')
  p.set('page', String(q.page ?? 1))
  p.set('pageSize', String(q.pageSize ?? 50))
  return p.toString()
}

/** Cross-filtered counts for the filter panel, for the same filters as the list (paging and sort do not matter). */
export const useStockFacets = (q: StockQuery) => {
  const params = stockParams({ ...q, sort: undefined, page: 1, pageSize: 50 })
  return useQuery({
    queryKey: ['stock-facets', params] as const,
    queryFn: ({ signal }) => api.get<StockFacets>(`${V1}/stocks/facets?${params}`, signal),
    placeholderData: keepPreviousData,
  })
}

export const useStocks = (q: StockQuery, enabled = true) => {
  const params = stockParams(q)
  return useQuery({
    queryKey: keys.stocks(params),
    queryFn: ({ signal }) => api.get<PagedResult<StockListItem>>(`${V1}/stocks?${params}`, signal),
    placeholderData: keepPreviousData,
    enabled,
  })
}

/**
 * The list entries of any number of named stocks: one request per 200 symbols (the API's page limit), so a universe of
 * 228 stocks gets every name and history count instead of only the first 200.
 */
export function useStocksBySymbols(symbols: string[]) {
  const chunks: string[][] = []
  for (let i = 0; i < symbols.length; i += 200) chunks.push(symbols.slice(i, i + 200))
  return useQueries({
    queries: chunks.map((chunk) => {
      const params = stockParams({ symbols: chunk, pageSize: 200 })
      return {
        queryKey: keys.stocks(params),
        queryFn: ({ signal }: { signal: AbortSignal }) => api.get<PagedResult<StockListItem>>(`${V1}/stocks?${params}`, signal),
      }
    }),
    combine: (results) => ({
      items: results.flatMap((r) => r.data?.items ?? []),
      isLoading: results.some((r) => r.isLoading),
    }),
  })
}

export const useStock = (symbol?: string) =>
  useQuery({
    queryKey: keys.stock(symbol ?? ''),
    queryFn: ({ signal }) => api.get<StockDetail>(`${V1}/stocks/${encodeURIComponent(symbol!)}`, signal),
    enabled: !!symbol,
  })

/**
 * Downloads price history for selected symbols (approved users: up to 50 named symbols) and waits for the background job,
 * so coverage warnings and stock lists update as soon as the history is stored.
 */
export function useFetchPrices() {
  const qc = useQueryClient()
  return useMutation({
    mutationFn: async (symbols: string[]) => {
      let job = await api.post<SyncJob>(`${V1}/market-data/sync`, { symbols })
      for (let i = 0; i < 120 && (job.status === 'Queued' || job.status === 'Running'); i++) {
        await new Promise((resolve) => setTimeout(resolve, 1500))
        job = await api.get<SyncJob>(`${V1}/market-data/jobs/${job.id}`)
      }
      return job
    },
    onSettled: () => {
      qc.invalidateQueries({ queryKey: keys.status })
      qc.invalidateQueries({ queryKey: ['stocks'] })
      qc.invalidateQueries({ queryKey: ['stock'] })
      qc.invalidateQueries({ queryKey: ['markets'] })
      qc.invalidateQueries({ queryKey: keys.assets })
    },
  })
}

/** Stored daily prices per symbol for a whole selection (any size; one request in the body). */
export const useHistoryCoverage = (symbols: string[]) =>
  useQuery({
    queryKey: ['history-coverage', [...symbols].sort().join(',')],
    queryFn: () => api.post<{ symbol: string; observations: number }[]>(`${V1}/stocks/history-coverage`, { symbols }),
    enabled: symbols.length > 0,
    placeholderData: keepPreviousData,
  })

/** Queues price-history downloads in jobs of at most 50 symbols (the per-request limit); returns the job ids at once. */
export function useStartPriceDownload() {
  return useMutation({
    mutationFn: async (symbols: string[]) => {
      const ids: string[] = []
      for (let i = 0; i < symbols.length; i += 50) ids.push((await api.post<SyncJob>(`${V1}/market-data/sync`, { symbols: symbols.slice(i, i + 50) })).id)
      return ids
    },
  })
}

/** The given download jobs, polled every 1.2 s while one of them is queued or running (shows progress per stock). */
export function useSyncJobs(ids: string[]) {
  return useQueries({
    queries: ids.map((id) => ({
      queryKey: ['sync-job', id],
      queryFn: () => api.get<SyncJob>(`${V1}/market-data/jobs/${id}`),
      refetchInterval: (q: { state: { data?: SyncJob } }) => (!q.state.data || q.state.data.status === 'Queued' || q.state.data.status === 'Running' ? 1200 : false),
    })),
  })
}

/** After downloads: lists, coverage and the stock pages pick up the new prices. */
export function useAfterPriceDownload() {
  const qc = useQueryClient()
  return () => {
    for (const key of [keys.status, ['stocks'], ['stock'], ['markets'], keys.assets, ['history-coverage']]) qc.invalidateQueries({ queryKey: key })
  }
}

/** Latest background quote refresh cycle (started at sign-in); polls while it is running. */
export const useQuoteRefreshCycle = () =>
  useQuery({
    queryKey: ['quote-refresh', 'latest'],
    queryFn: () => api.get<QuoteRefreshRun | undefined>(`${V1}/market-data/quote-refresh/latest`),
    refetchInterval: (q) => (q.state.data && (q.state.data.status === 'Queued' || q.state.data.status === 'Running') ? 3000 : false),
  })

/** Refreshes quotes for the given symbols through the backend; refreshed rows are written into cached stock lists. */
export function useRefreshQuotes() {
  const qc = useQueryClient()
  return useMutation({
    mutationFn: (body: { symbols: string[]; force?: boolean }) => api.post<QuoteRefreshResult>(`${V1}/stocks/quotes/refresh`, body),
    onSuccess: (result) => mergeRefreshedStocks(qc, result),
  })
}

/** Refreshes a single stock's quote now (server applies a short cooldown). */
export function useRefreshQuote() {
  const qc = useQueryClient()
  return useMutation({
    mutationFn: (symbol: string) => api.post<QuoteRefreshResult>(`${V1}/stocks/${encodeURIComponent(symbol)}/quote/refresh`),
    onSuccess: (result) => {
      mergeRefreshedStocks(qc, result)
      for (const s of result.stocks) qc.invalidateQueries({ queryKey: keys.stock(s.symbol) })
    },
  })
}

function mergeRefreshedStocks(qc: ReturnType<typeof useQueryClient>, result: QuoteRefreshResult) {
  const bySymbol = new Map(result.stocks.map((s) => [s.symbol, s]))
  qc.setQueriesData<PagedResult<StockListItem>>({ queryKey: ['stocks'] }, (old) =>
    old ? { ...old, items: old.items.map((s) => bySymbol.get(s.symbol) ?? s) } : old)
}

export const useSyncJob = (id?: string) =>
  useQuery({
    queryKey: keys.job(id ?? ''),
    queryFn: () => api.get<SyncJob>(`${V1}/market-data/jobs/${id}`),
    enabled: !!id,
    refetchInterval: (q) => (q.state.data && (q.state.data.status === 'Queued' || q.state.data.status === 'Running') ? 1000 : false),
  })

// ---------------------------------------------------------------- account & administration

export function useChangePassword() {
  return useMutation({
    mutationFn: (body: { currentPassword: string; newPassword: string }) => api.post<void>(`${V1}/auth/change-password`, body),
  })
}

export const useAdminUsers = (status?: UserAccountStatus, search?: string, page = 1, includeTestAccounts = false) =>
  useQuery({
    queryKey: [...keys.users(status, search, page), includeTestAccounts],
    queryFn: () => api.get<PagedResult<UserSummary>>(
      `${V1}/admin/users?page=${page}&pageSize=50${status ? `&status=${status}` : ''}${search ? `&search=${encodeURIComponent(search)}` : ''}` +
      `${includeTestAccounts ? '&includeTestAccounts=true' : ''}`),
    placeholderData: keepPreviousData,
  })

export const useAdminOverview = () =>
  useQuery({ queryKey: ['admin', 'overview'], queryFn: () => api.get<AdminOverview>(`${V1}/admin/overview`), refetchInterval: 15_000 })

export function useStartQuoteRefresh() {
  const qc = useQueryClient()
  return useMutation({
    mutationFn: () => api.post<QuoteRefreshRun>(`${V1}/admin/catalogue/quote-refresh`),
    onSuccess: () => {
      qc.invalidateQueries({ queryKey: ['admin', 'overview'] })
      qc.invalidateQueries({ queryKey: ['quote-refresh'] })
    },
  })
}

export function useSetUserStatus() {
  const qc = useQueryClient()
  return useMutation({
    mutationFn: ({ id, status, reason }: { id: string; status: UserAccountStatus; reason?: string }) =>
      api.put<UserSummary>(`${V1}/admin/users/${id}/status`, { status, reason }),
    onSuccess: () => {
      qc.invalidateQueries({ queryKey: ['admin-users'] })
      qc.invalidateQueries({ queryKey: ['admin-audit'] })
    },
  })
}

/** Resets a user's forgotten password; the response carries the one-time password, shown to the administrator once. */
export function useResetUserPassword() {
  const qc = useQueryClient()
  return useMutation({
    mutationFn: (id: string) => api.post<OneTimeCredential>(`${V1}/admin/users/${id}/reset-password`),
    onSuccess: () => {
      qc.invalidateQueries({ queryKey: ['admin-users'] })
      qc.invalidateQueries({ queryKey: ['admin-audit'] })
    },
  })
}

export function useSetUserRoles() {
  const qc = useQueryClient()
  return useMutation({
    mutationFn: ({ id, roles }: { id: string; roles: string[] }) => api.put<UserSummary>(`${V1}/admin/users/${id}/roles`, { roles }),
    onSuccess: () => {
      qc.invalidateQueries({ queryKey: ['admin-users'] })
      qc.invalidateQueries({ queryKey: ['admin-audit'] })
    },
  })
}

export const useAuditEvents = (page: number, action?: string) =>
  useQuery({
    queryKey: keys.audit(page, action),
    queryFn: () => api.get<PagedResult<AuditEvent>>(`${V1}/admin/audit-events?page=${page}&pageSize=50${action ? `&action=${action}` : ''}`),
    placeholderData: keepPreviousData,
  })

export function useImportCatalogue() {
  const qc = useQueryClient()
  return useMutation({
    mutationFn: (body: { csv: string; source: string; track: boolean; overwriteMetadata: boolean }) =>
      api.post<CatalogueImportResult>(`${V1}/admin/catalogue/import`, body),
    onSuccess: () => {
      qc.invalidateQueries({ queryKey: ['stocks'] })
      qc.invalidateQueries({ queryKey: keys.sectors })
    },
  })
}

// ---------------------------------------------------------------- machine learning

const isActive = (s?: string) => s === 'Queued' || s === 'Running'

export const useMlCatalog = () => useQuery({ queryKey: ['ml-catalog'], queryFn: () => api.get<MlCatalog>(`${V1}/ml/models`), staleTime: Infinity })

/** The user's ML experiments; `filter.portfolioId` = of one portfolio, `filter.unlinked` = those without a portfolio. */
export const useMlExperiments = (page = 1, filter: { portfolioId?: string; unlinked?: boolean; pageSize?: number } = {}) =>
  useQuery({
    queryKey: ['ml-experiments', page, filter.portfolioId ?? '', filter.unlinked ?? false, filter.pageSize ?? 20],
    queryFn: () => api.get<PagedResult<MlExperimentSummary>>(
      `${V1}/ml/experiments?page=${page}&pageSize=${filter.pageSize ?? 20}${filter.portfolioId ? `&portfolioId=${filter.portfolioId}` : ''}${filter.unlinked ? '&unlinked=true' : ''}`),
    placeholderData: keepPreviousData,
    refetchInterval: (q) => (q.state.data?.items.some((e) => isActive(e.status)) ? 2000 : false),
  })

export const useMlExperiment = (id?: string) =>
  useQuery({
    queryKey: ['ml-experiment', id ?? ''],
    queryFn: () => api.get<MlExperiment>(`${V1}/ml/experiments/${id}`),
    enabled: !!id,
    refetchInterval: (q) => (isActive(q.state.data?.summary.status) ? 1500 : false),
  })

export const useMlBacktest = (id?: string, enabled = true) =>
  useQuery({ queryKey: ['ml-backtest', id ?? ''], queryFn: () => api.get<MlBacktest>(`${V1}/ml/experiments/${id}/backtest`), enabled: !!id && enabled })

/** Learn: the experiment trains and is held unsaved on the server (D-80) until `useSaveMlExperiment`. */
export function useCreateMlExperiment() {
  return useMutation({
    mutationFn: (body: MlExperimentRequest) => api.post<MlExperiment>(`${V1}/ml/experiments`, { ...body, draft: true }),
  })
}

/** Save (D-80): writes a finished, unsaved ML Optimization (models, predictions, results) with its finished backtests. */
export function useSaveMlExperiment() {
  const qc = useQueryClient()
  return useMutation({
    mutationFn: (id: string) => api.post<MlExperiment>(`${V1}/ml/experiments/${id}/save`, {}),
    onSuccess: (e) => {
      qc.invalidateQueries({ queryKey: ['ml-experiment', e.summary.id] })
      qc.invalidateQueries({ queryKey: ['ml-experiments'] })
      qc.invalidateQueries({ queryKey: keys.backtests })
      qc.invalidateQueries({ queryKey: ['portfolio-strategies'] })
    },
  })
}

/** Links an ML experiment to one of the user's portfolios (null unlinks); the currencies must match. */
export function useAssignExperimentPortfolio(id: string) {
  const qc = useQueryClient()
  return useMutation({
    mutationFn: (portfolioId: string | null) => api.put<MlExperiment>(`${V1}/ml/experiments/${id}/portfolio`, { portfolioId }),
    onSuccess: () => {
      qc.invalidateQueries({ queryKey: ['ml-experiment', id] })
      qc.invalidateQueries({ queryKey: ['ml-experiments'] })
      qc.invalidateQueries({ queryKey: ['portfolio-strategies'] })
    },
  })
}

export function usePredictAgain(id: string) {
  const qc = useQueryClient()
  return useMutation({
    mutationFn: () => api.post<MlPredictionSet>(`${V1}/ml/experiments/${id}/predictions`),
    onSuccess: () => qc.invalidateQueries({ queryKey: ['ml-experiment', id] }),
  })
}

export function useDeleteMlExperiment() {
  const qc = useQueryClient()
  return useMutation({
    mutationFn: (id: string) => api.delete<void>(`${V1}/ml/experiments/${id}`),
    onSuccess: () => {
      qc.invalidateQueries({ queryKey: ['ml-experiments'] })
      qc.invalidateQueries({ queryKey: ['portfolio-strategies'] })
    },
  })
}

/** Deletes a Math Optimization (proposals made from it stay; backtests and comparisons keep their frozen settings). */
export function useDeleteOptimizationRun() {
  const qc = useQueryClient()
  return useMutation({
    mutationFn: (id: string) => api.delete<void>(`${V1}/optimization-runs/${id}`),
    onSuccess: () => {
      qc.invalidateQueries({ queryKey: ['history'] })
      qc.invalidateQueries({ queryKey: ['runs'] })
      qc.invalidateQueries({ queryKey: ['portfolio-strategies'] })
    },
  })
}

// ---------------------------------------------------------------- strategy comparison

export const useComparisons = (page = 1, portfolioId?: string) =>
  useQuery({
    queryKey: ['comparisons', page, portfolioId ?? ''],
    queryFn: () => api.get<PagedResult<StrategyComparisonSummary>>(
      `${V1}/strategy-comparisons?page=${page}&pageSize=20${portfolioId ? `&portfolioId=${portfolioId}` : ''}`),
    placeholderData: keepPreviousData,
    refetchInterval: (q) => (q.state.data?.items.some((e) => isActive(e.status)) ? 2000 : false),
  })

export const useComparison = (id?: string) =>
  useQuery({
    queryKey: ['comparison', id ?? ''],
    queryFn: () => api.get<StrategyComparison>(`${V1}/strategy-comparisons/${id}`),
    enabled: !!id,
    refetchInterval: (q) => (isActive(q.state.data?.summary.status) ? 1500 : false),
  })

export function useCreateComparison() {
  const qc = useQueryClient()
  return useMutation({
    mutationFn: (body: StrategyComparisonRequest) => api.post<StrategyComparison>(`${V1}/strategy-comparisons`, body),
    onSuccess: () => qc.invalidateQueries({ queryKey: ['comparisons'] }),
  })
}

export function useDeleteComparison() {
  const qc = useQueryClient()
  return useMutation({
    mutationFn: (id: string) => api.delete<void>(`${V1}/strategy-comparisons/${id}`),
    onSuccess: () => qc.invalidateQueries({ queryKey: ['comparisons'] }),
  })
}

// ---------------------------------------------------------------- watchlist & price history

/** Change and sparkline per stock over a range for one page of the stock list (at most 200 symbols, one request). */
export const useStockTrends = (symbols: string[], range: HistoryRange = '1M', enabled = true) =>
  useQuery({
    queryKey: ['stock-trends', range, symbols.join(',')] as const,
    queryFn: ({ signal }) => api.get<StockTrend[]>(`${V1}/stocks/trends?range=${range}&symbols=${encodeURIComponent(symbols.join(','))}`, signal),
    enabled: enabled && symbols.length > 0,
    staleTime: 5 * 60_000,
    placeholderData: keepPreviousData,
  })

/** Market cap, EBIT/EBITDA, ROIC, P/E, FCF, revenue and revenue growth for one page of the stock list; asks again every 2 s while figures are being fetched. */
export const useStockFundamentals = (symbols: string[], enabled = true) =>
  useQuery({
    queryKey: ['stock-fundamentals', symbols.join(',')] as const,
    queryFn: ({ signal }) => api.get<StockFundamentals[]>(`${V1}/stocks/fundamentals?symbols=${encodeURIComponent(symbols.join(','))}`, signal),
    enabled: enabled && symbols.length > 0,
    staleTime: 5 * 60_000,
    placeholderData: keepPreviousData,
    refetchInterval: (q) => (q.state.data?.some((f) => f.status === 'Pending') ? 2000 : false),
  })

/** Accounting card of one stock; asks again every 2 s while its figures are being fetched. */
export const useStockFinancials = (symbol: string) =>
  useQuery({
    queryKey: ['stock-financials', symbol] as const,
    queryFn: ({ signal }) => api.get<StockFinancials>(`${V1}/stocks/${encodeURIComponent(symbol)}/financials`, signal),
    staleTime: 5 * 60_000,
    refetchInterval: (q) => (q.state.data?.status === 'Pending' ? 2000 : false),
  })

/** Analyst data of one stock (AMIR-59); asks again every 2 s while the source is being asked in the background. */
export const useStockAnalyst = (symbol: string) =>
  useQuery({
    queryKey: ['stock-analyst', symbol] as const,
    queryFn: ({ signal }) => api.get<StockAnalyst>(`${V1}/stocks/${encodeURIComponent(symbol)}/analyst`, signal),
    staleTime: 5 * 60_000,
    refetchInterval: (q) => (q.state.data?.status === 'Pending' ? 2000 : false),
  })

export const useWatchlist = (range: HistoryRange = '1M') =>
  useQuery({
    queryKey: ['watchlist', range] as const,
    queryFn: () => api.get<Watchlist>(`${V1}/watchlist?range=${range}`),
    placeholderData: keepPreviousData,
  })

export function useAddToWatchlist() {
  const qc = useQueryClient()
  return useMutation({
    mutationFn: (symbol: string) => api.post<WatchlistAddResult>(`${V1}/watchlist`, { symbol }),
    onSuccess: () => qc.invalidateQueries({ queryKey: ['watchlist'] }),
  })
}

export function useRemoveFromWatchlist() {
  const qc = useQueryClient()
  return useMutation({
    mutationFn: (symbol: string) => api.delete<void>(`${V1}/watchlist/${encodeURIComponent(symbol)}`),
    onSuccess: () => qc.invalidateQueries({ queryKey: ['watchlist'] }),
  })
}

/**
 * Saves the caller's order of the watchlist (every watched symbol once). The new order shows at once in every cached
 * range; if saving fails it is rolled back and the list reloaded (e.g. 409 when another tab changed the list).
 */
export function useReorderWatchlist() {
  const qc = useQueryClient()
  return useMutation({
    mutationFn: (symbols: string[]) => api.put<void>(`${V1}/watchlist/order`, { symbols }),
    onMutate: async (symbols) => {
      await qc.cancelQueries({ queryKey: ['watchlist'] })
      const previous = qc.getQueriesData<Watchlist>({ queryKey: ['watchlist'] })
      const rank = new Map(symbols.map((s, i) => [s, i]))
      qc.setQueriesData<Watchlist>({ queryKey: ['watchlist'] }, (old) => old && ({
        ...old, items: [...old.items].sort((a, b) => (rank.get(a.stock.symbol) ?? 0) - (rank.get(b.stock.symbol) ?? 0)),
      }))
      return { previous }
    },
    onError: (_e, _symbols, context) => context?.previous.forEach(([key, data]) => qc.setQueryData(key, data)),
    onSettled: () => qc.invalidateQueries({ queryKey: ['watchlist'] }),
  })
}

/** Refreshes all watched stocks' quotes (the server reuses quotes inside its cache window). */
export function useRefreshWatchlist() {
  const qc = useQueryClient()
  return useMutation({
    mutationFn: () => api.post<QuoteRefreshResult>(`${V1}/watchlist/quotes/refresh`),
    onSuccess: (result) => {
      mergeRefreshedStocks(qc, result)
      qc.invalidateQueries({ queryKey: ['watchlist'] })
    },
  })
}

/** Query string for the news feed (pure; empty filters are omitted). */
export function newsParams(f: NewsFilters): string {
  const p = new URLSearchParams()
  for (const [k, v] of Object.entries(f)) {
    if (v === undefined || v === null || v === '' || v === false) continue
    p.set(k, String(v))
  }
  return p.toString()
}

export const useNews = (filters: NewsFilters, enabled = true) => {
  const params = newsParams(filters)
  return useQuery({
    queryKey: ['news', params] as const,
    queryFn: ({ signal }) => api.get<NewsFeed>(`${V1}/news?${params}`, signal),
    placeholderData: keepPreviousData,
    staleTime: 5 * 60_000,
    // While the server refreshes due sources in the background, check again shortly to show the new articles.
    refetchInterval: (q) => (q.state.data?.refreshing ? 3000 : false),
    enabled,
  })
}

/**
 * One Wire feed (`/news/latest|watchlist|companies|markets|macro`), each with its own server-side rules. Personal feeds
 * are computed per request for the signed-in user; the cache key carries every filter.
 */
export const useWireFeed = <F extends WireFeedName>(feed: F, query: WireQuery = {}, enabled = true) => {
  const params = newsParams(query as NewsFilters)
  return useQuery({
    queryKey: ['wire', feed, params] as const,
    queryFn: ({ signal }) => api.get<WireResponses[F]>(`${V1}/news/${feed}${params ? `?${params}` : ''}`, signal),
    placeholderData: keepPreviousData,
    staleTime: 2 * 60_000,
    // While the server refreshes due sources, check again – every 5 s keeps well inside the 60 requests per minute limit.
    refetchInterval: (q) => (q.state.data?.refreshing ? 5000 : false),
    enabled,
  })
}

/** Classification history of a story's reports, loaded only when the reader asks for it (it does not change often). */
export const useStoryClassifications = (storyId: string, enabled: boolean) =>
  useQuery({
    queryKey: ['wire-classifications', storyId] as const,
    queryFn: ({ signal }) => api.get<WireClassificationHistory>(`${V1}/news/stories/${storyId}/classifications`, signal),
    staleTime: 10 * 60_000,
    enabled,
  })

/** News about one portfolio's holdings and currencies, with each holding's weight from the current valuation. */
export const usePortfolioNews = (portfolioId: string | undefined, hours: number, cursor?: string) =>
  useQuery({
    queryKey: ['portfolio-news', portfolioId ?? '', hours, cursor ?? ''] as const,
    queryFn: ({ signal }) =>
      api.get<PortfolioNews>(`${V1}/portfolios/${portfolioId}/news?hours=${hours}${cursor ? `&cursor=${encodeURIComponent(cursor)}` : ''}`, signal),
    enabled: !!portfolioId,
    placeholderData: keepPreviousData,
    staleTime: 2 * 60_000,
    refetchInterval: (q) => (q.state.data?.refreshing ? 5000 : false),
  })

/** Configured news sources with provider names, terms and fetch status – shown to administrators only. */
export const useNewsSources = (enabled: boolean) =>
  useQuery({
    queryKey: ['news-sources'] as const,
    queryFn: ({ signal }) => api.get<NewsSourceStatus[]>(`${V1}/news/sources`, signal),
    staleTime: 60_000,
    enabled,
  })

export const useEventComparison = (articleId: string | undefined, symbol: string | undefined) =>
  useQuery({
    queryKey: ['news-event', articleId ?? '', symbol ?? ''] as const,
    queryFn: () => api.get<EventComparison>(`${V1}/news/${articleId}/price-movement?symbol=${encodeURIComponent(symbol!)}`),
    enabled: !!articleId && !!symbol,
  })

export const useRealityCheck = (runId: string | undefined) =>
  useQuery({
    queryKey: ['reality-check', runId ?? ''] as const,
    queryFn: () => api.get<RealityCheck>(`${V1}/optimization-runs/${runId}/reality-check`),
    enabled: !!runId,
    staleTime: 5 * 60_000,
  })

export const useStockHistory = (symbol: string | undefined, range: HistoryRange) =>
  useQuery({
    queryKey: ['stock-history', symbol ?? '', range] as const,
    queryFn: ({ signal }) => api.get<PriceHistory>(`${V1}/stocks/${encodeURIComponent(symbol!)}/history?range=${range}`, signal),
    enabled: !!symbol,
    // Keep the old chart only while switching ranges of the same stock – never show one stock's prices under another's name.
    placeholderData: (previous, previousQuery) => (previousQuery?.queryKey[1] === (symbol ?? '') ? previous : undefined),
  })

/** Company description (cached on the server; descriptions change rarely, so the browser keeps them for an hour). */
export const useCompanyProfile = (symbol: string | undefined) =>
  useQuery({
    queryKey: ['company-profile', symbol ?? ''] as const,
    queryFn: ({ signal }) => api.get<CompanyProfile>(`${V1}/stocks/${encodeURIComponent(symbol!)}/profile`, signal),
    enabled: !!symbol,
    staleTime: 60 * 60_000,
  })

// ---------------------------------------------------------------- exchange rates

/** The FX source, its convention and the currencies it can convert (changes rarely). */
export const useFxInfo = () =>
  useQuery({ queryKey: ['fx-info'] as const, queryFn: () => api.get<FxInfo>(`${V1}/fx/currencies`), staleTime: 60 * 60_000 })

/** Latest usable rate (units of `to` per one `from`); the query errors with the reason when none is available. */
export const useFxRate = (from: string | undefined, to: string | undefined) =>
  useQuery({
    queryKey: ['fx-rate', from ?? '', to ?? ''] as const,
    queryFn: () => api.get<FxRate>(`${V1}/fx/rate?from=${from}&to=${to}`),
    enabled: !!from && !!to && from !== to,
    staleTime: 15 * 60_000,
    retry: false,
  })

/** Published daily rates of a pair for charts; the previous pair stays visible while the next loads (superseded requests are aborted). */
export const useFxHistory = (from: string | undefined, to: string | undefined, days = 365) =>
  useQuery({
    queryKey: ['fx-history', from ?? '', to ?? '', days] as const,
    queryFn: ({ signal }) => api.get<FxHistory>(`${V1}/fx/history?from=${from}&to=${to}&days=${days}`, signal),
    enabled: !!from && !!to && from !== to,
    staleTime: 30 * 60_000,
    placeholderData: keepPreviousData,
  })

/** Latest reference rates of several currencies against `base`, with 1-day and 1-month changes (superseded requests are aborted). */
export const useFxBoard = (base: string | undefined, quotes: string[]) =>
  useQuery({
    queryKey: ['fx-board', base ?? '', quotes.join(',')] as const,
    queryFn: ({ signal }) => api.get<FxBoard>(`${V1}/fx/board?base=${base}&quotes=${quotes.join(',')}`, signal),
    enabled: !!base && quotes.length > 0,
    staleTime: 30 * 60_000,
  })

/** What an analysis would miss (stored prices and exchange rates); changes nothing. */
export const checkData = (request: DataCheckRequest) => api.post<DataCheck>(`${V1}/market-data/check`, request)

/** Queues price downloads and starts the exchange-rate download for what {@link checkData} reports as missing. */
export const downloadMissingData = (request: DataCheckRequest) => api.post<DataDownload>(`${V1}/market-data/download-missing`, request)

export const getSyncJob = (id: string) => api.get<SyncJob>(`${V1}/market-data/jobs/${id}`)

// ================================================================ Matrix Pilot

const pilotKey = (portfolioId: string) => ['pilot', portfolioId] as const

/** Refreshes while a cycle runs (the journal fills step by step), otherwise on demand. */
const whileRunning = (running: boolean | undefined) => (running ? 4000 : false)

export const usePilotHome = () => useQuery({ queryKey: ['pilots'] as const, queryFn: async () => {
  const h = await api.get<PilotHome>(`${V1}/pilots`)
  return { ...h, portfolios: h.portfolios.map((p) => ({ ...p, name: wordCase(p.name) })) }
} })

export const usePilot = (portfolioId: string | undefined) =>
  useQuery({
    queryKey: pilotKey(portfolioId ?? ''),
    queryFn: async () => {
      const o = await api.get<PilotOverview>(`${V1}/portfolios/${portfolioId}/pilot`)
      return { ...o, portfolioName: wordCase(o.portfolioName), pilot: o.pilot && { ...o.pilot, portfolioName: wordCase(o.pilot.portfolioName) } }
    },
    enabled: !!portfolioId,
    refetchInterval: (q) => whileRunning(q.state.data?.pilot?.displayStatus === 'RUNNING'),
  })

export const usePilotCycles = (portfolioId: string | undefined, enabled: boolean, running?: boolean) =>
  useQuery({
    queryKey: [...pilotKey(portfolioId ?? ''), 'cycles'] as const,
    queryFn: () => api.get<PagedResult<PilotCycleSummary>>(`${V1}/portfolios/${portfolioId}/pilot/cycles?pageSize=100`),
    enabled: !!portfolioId && enabled,
    refetchInterval: whileRunning(running),
  })

export const usePilotCycle = (portfolioId: string | undefined, cycleId: string | undefined, running?: boolean) =>
  useQuery({
    queryKey: [...pilotKey(portfolioId ?? ''), 'cycle', cycleId ?? ''] as const,
    queryFn: () => api.get<PilotCycleDetail>(`${V1}/portfolios/${portfolioId}/pilot/cycles/${cycleId}`),
    enabled: !!portfolioId && !!cycleId,
    refetchInterval: whileRunning(running),
  })

export const usePilotEvents = (portfolioId: string | undefined, enabled: boolean) =>
  useQuery({
    queryKey: [...pilotKey(portfolioId ?? ''), 'events'] as const,
    queryFn: () => api.get<PagedResult<PilotEvent>>(`${V1}/portfolios/${portfolioId}/pilot/events?pageSize=200`),
    enabled: !!portfolioId && enabled,
  })

export const usePilotMandates = (portfolioId: string | undefined, enabled: boolean) =>
  useQuery({
    queryKey: [...pilotKey(portfolioId ?? ''), 'mandates'] as const,
    queryFn: () => api.get<PilotMandateVersion[]>(`${V1}/portfolios/${portfolioId}/pilot/mandates`),
    enabled: !!portfolioId && enabled,
  })

/** `?a=1&b=2` from the defined values, or '' when there are none. */
function query(values: Record<string, string | undefined>): string {
  const p = new URLSearchParams()
  for (const [k, v] of Object.entries(values)) if (v) p.set(k, v)
  const s = p.toString()
  return s ? `?${s}` : ''
}

/** Live record vs another portfolio and the benchmark; `currency` is a reporting view (converted on the server, D-64). */
export const usePilotComparison = (portfolioId: string | undefined, other: string | undefined, enabled: boolean, currency?: string) =>
  useQuery({
    queryKey: [...pilotKey(portfolioId ?? ''), 'comparison', other ?? '', currency ?? ''] as const,
    queryFn: () => api.get<PilotComparison>(`${V1}/portfolios/${portfolioId}/pilot/comparison${query({ other, currency })}`),
    enabled: !!portfolioId && enabled,
  })

export const usePilotScorecard = (portfolioId: string | undefined, enabled: boolean, currency?: string) =>
  useQuery({
    queryKey: [...pilotKey(portfolioId ?? ''), 'scorecard', currency ?? ''] as const,
    queryFn: () => api.get<PilotScorecard>(`${V1}/portfolios/${portfolioId}/pilot/scorecard${query({ currency })}`),
    enabled: !!portfolioId && enabled,
  })

/** Every pilot action invalidates the pilot's queries (status, journal, events) and the list behind Lens and the header badge. */
function usePilotAction<TArgs, TResult>(portfolioId: string, call: (args: TArgs) => Promise<TResult>) {
  const qc = useQueryClient()
  return useMutation({
    mutationFn: call,
    onSettled: () => {
      qc.invalidateQueries({ queryKey: pilotKey(portfolioId) })
      qc.invalidateQueries({ queryKey: ['pilots'] })
    },
  })
}

export const useCreatePilot = (portfolioId: string) =>
  usePilotAction(portfolioId, (body: { mandate: PilotMandate; frequency: PilotFrequency; effort: string }) => api.post<Pilot>(`${V1}/portfolios/${portfolioId}/pilot`, body))
/** Switching on or resuming: the models the owner saw (`fallbacks` as `Provider:model;…`), checked against the configuration. */
export interface PilotConfirmBody { confirm: boolean; provider: string; model: string; fallbacks: string }
export const useEnablePilot = (portfolioId: string) =>
  usePilotAction(portfolioId, (body: PilotConfirmBody) => api.post<Pilot>(`${V1}/portfolios/${portfolioId}/pilot/enable`, body))
export const useResumePilot = (portfolioId: string) =>
  usePilotAction(portfolioId, (body: PilotConfirmBody) => api.post<Pilot>(`${V1}/portfolios/${portfolioId}/pilot/resume`, body))
export const useKillPilot = (portfolioId: string) =>
  usePilotAction(portfolioId, (reason: string) => api.post<Pilot>(`${V1}/portfolios/${portfolioId}/pilot/kill`, { reason }))
export const useDisablePilot = (portfolioId: string) =>
  usePilotAction(portfolioId, (reason: string) => api.post<Pilot>(`${V1}/portfolios/${portfolioId}/pilot/disable`, { reason }))
export const useUpdatePilotMandate = (portfolioId: string) =>
  usePilotAction(portfolioId, (body: { mandate: PilotMandate; frequency: PilotFrequency; effort: string; reason: string; confirm: boolean; adoptConfiguredModel: boolean }) =>
    api.put<Pilot>(`${V1}/portfolios/${portfolioId}/pilot/mandate`, body))
export const useRunPilot = (portfolioId: string) =>
  usePilotAction(portfolioId, () => api.post<PilotCycleSummary>(`${V1}/portfolios/${portfolioId}/pilot/run`, { confirm: true }))

/** One tiny call to the pilot's model (no portfolio data): is the key accepted? */
export const useCheckPilotModel = () => useMutation({ mutationFn: () => api.post<PilotModelCheck>(`${V1}/pilots/model-check`) })
