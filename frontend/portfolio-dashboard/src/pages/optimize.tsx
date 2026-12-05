import { useEffect, useMemo, useRef, useState, type ComponentProps, type ReactNode } from 'react'
import { Link, Navigate, useNavigate, useParams, useSearchParams } from 'react-router'
import { Controller, useForm } from 'react-hook-form'
import { zodResolver } from '@hookform/resolvers/zod'
import { z } from 'zod'
import { toast } from 'sonner'
import { Alert, AlertDescription, AlertTitle } from '@/components/ui/alert'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import { Card, CardContent, CardHeader, CardTitle } from '@/components/ui/card'
import { Input } from '@/components/ui/input'
import { Label } from '@/components/ui/label'
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@/components/ui/select'
import { Separator } from '@/components/ui/separator'
import { Switch } from '@/components/ui/switch'
import {
  AllocationDonut, ChartCard, CorrelationHeatmap, FrontierChart, RiskContributionChart,
} from '@/components/charts'
import { SearchableTable } from '@/components/data-table'
import { UniverseField } from '@/components/universe-field'
import { SignedBarChart } from '@/components/analysis-charts'
import { drawdownFromCumulative, weightsBySector } from '@/lib/run-charts'
import { DataBadge, ErrorState, InfoTip, LoadingBlock, MetricCard, Notice, PageHeader, ResultSection, SectionIf, Warnings } from '@/components/common'
import { TradeForOptimization } from '@/components/proposal'
import { DataNotesList, StrategyInsights } from '@/components/strategy-insights'
import { interpretOptimization } from '@/lib/interpretation'
import { guideForObjective } from '@/lib/strategy-guide'
import { errorMessage } from '@/lib/api'
import { portfolioPath, usePortfolioContext } from '@/lib/portfolio-context'
import { useAssets, useCheckOptimization, useCreateProposal, useFetchPrices, useHoldings, useHistoryCoverage, usePortfolio, useRun, useRunOptimization, useRuns, useSaveOptimization, useStockLabelSummary, useStocks, useStocksBySymbols, useTrialOptimization } from '@/lib/queries'
import { countryNames } from '@/lib/markets'
import { GroupRanges, type RangeRow } from '@/components/group-ranges'
import { makeItFit, roomOf, type RangeGroup, type WeightRules } from '@/lib/group-limits'
import { useMissingDataGuard } from '@/components/missing-data-dialog'
import { lookbackStart } from '@/lib/data-check'
import { useSelection } from '@/lib/selection'
import { CurrencyExposureList } from '@/components/currency'
import type { Allocation, Asset, ObjectiveKind, OptimizationCheck, OptimizationRun, OptimizationTrial, Portfolio, SetupFix, PortfolioSettings, StockListItem, OptimizationRunSummary } from '@/lib/types'
import { date, dateTime, money, num, objectiveLabels, pct } from '@/lib/format'
import { ChangeChart, ChangeSummary, NextBar, OptimizerTabs, SaveStep, SolveProgress, WorkflowSteps, type OptimizerTab } from '@/components/workflow'
import { WatchToggle } from '@/components/watchlist'
import { SectionJumpBar } from '@/components/section-index'
import { weightChanges, workflowSteps, type WorkflowScreen } from '@/lib/workflow'
import { notesWithNames, useCompanyNames } from '@/lib/company-names'
import { InvestableValueCard, NoPortfolio } from './shared'
import { HistoryPage } from './history'
import { BacktestStep } from './backtest'
import { ArenaStep } from './strategy-comparison'
import { MatrixLoader } from '@/components/matrix-loader'
import { SetupCheckPanel } from '@/components/setup-check'
import { fixUpdate } from '@/lib/setup-check'
import { cn } from '@/lib/utils'

// ------------------------------------------------------------------ form schema (percent units in the UI)

const optionalNumber = z.number().finite().optional()

/** Mirror of `OptimizationService.MaxUniverse` (the server enforces it). */
const MAX_UNIVERSE = 500

const schema = z.object({
  universe: z.array(z.string()).min(1, 'Select at least one asset')
    .max(MAX_UNIVERSE, `A Math Optimization can use at most ${MAX_UNIVERSE} stocks – narrow the universe by market, index or sector.`),
  lookbackDays: z.number().int().min(60).max(5040),
  objective: z.enum(['MinimumVariance', 'MaximumSharpe', 'TargetReturn', 'MaximumReturnForRisk', 'EqualWeight']),
  covarianceMethod: z.enum(['Sample', 'LedoitWolf']),
  riskFreeRate: z.number().min(-5).max(25),
  benchmarkSymbol: z.string().min(1),
  minWeight: z.number().min(0).max(100),
  maxWeight: z.number().min(1).max(100),
  maxHoldings: z.number().int().min(1).max(500).optional(),
  minPositionWeight: optionalNumber,
  cashReserve: z.number().min(0).max(99),
  maxTurnover: optionalNumber,
  targetReturn: optionalNumber,
  maxVolatility: optionalNumber,
  transactionCostBps: z.number().min(0).max(500),
  minimumFee: z.number().min(0).max(1000),
  allowFractionalShares: z.boolean(),
  rebalanceFrequency: z.enum(['None', 'Monthly', 'Quarterly']),
  rebalanceDriftThreshold: z.number().min(0).max(100),
  sectorLimits: z.record(z.string(), z.number().min(0).max(100).optional()),
  countryLimits: z.record(z.string(), z.number().min(0).max(100).optional()),
  currencyLimits: z.record(z.string(), z.number().min(0).max(100).optional()),
  labelLimits: z.record(z.string(), z.number().min(0).max(100).optional()),
  sectorMinimums: z.record(z.string(), z.number().min(0).max(100).optional()),
  countryMinimums: z.record(z.string(), z.number().min(0).max(100).optional()),
  currencyMinimums: z.record(z.string(), z.number().min(0).max(100).optional()),
  labelMinimums: z.record(z.string(), z.number().min(0).max(100).optional()),
}).superRefine((v, ctx) => {
  if (v.minWeight > v.maxWeight) ctx.addIssue({ code: 'custom', path: ['minWeight'], message: 'Must not exceed the maximum weight' })
  if (v.objective === 'TargetReturn' && v.targetReturn === undefined) ctx.addIssue({ code: 'custom', path: ['targetReturn'], message: 'Required for the target-return objective' })
  if (v.objective === 'MaximumReturnForRisk' && (v.maxVolatility === undefined || v.maxVolatility <= 0)) ctx.addIssue({ code: 'custom', path: ['maxVolatility'], message: 'Required for the risk-limit objective' })
  if (v.minPositionWeight !== undefined && v.minPositionWeight > v.maxWeight) ctx.addIssue({ code: 'custom', path: ['minPositionWeight'], message: 'Must not exceed the maximum weight' })
})

type FormValues = z.infer<typeof schema>

/** One kind of range (sectors, markets, currencies, one label dimension) with its groups in the universe. */
type RangeField = 'sector' | 'country' | 'currency' | 'label'
interface RangeKind { id: string; title: string; noun: string; field: RangeField; groups: RangeRow[]; other: number }

// Group limits (AMIR-66) in the form as percentages; an empty field means no limit.
const toPercents = (m: Record<string, number> | undefined) => Object.fromEntries(Object.entries(m ?? {}).map(([k, v]) => [k, round(v * 100)]))
const toFractions = (m: Record<string, number | undefined>) =>
  Object.fromEntries(Object.entries(m).filter(([, x]) => x !== undefined && Number.isFinite(x)).map(([k, x]) => [k, x! / 100]))

/** "Germany 10–20 %, United States ≤ 40 %, GBP ≥ 5 %" or "none" – a run's ranges (fractions). */
const rangeText = (max: Record<string, number> | undefined, min: Record<string, number> | undefined, name: (k: string) => string = (k) => k) => {
  const keys = [...new Set([...Object.keys(max ?? {}), ...Object.keys(min ?? {})])].sort((a, b) => name(a).localeCompare(name(b)))
  const p = (v: number) => Math.round(v * 100)
  return keys.map((k) => {
    const lo = min?.[k]
    const hi = max?.[k]
    return lo !== undefined && hi !== undefined ? `${name(k)} ${p(lo)}–${p(hi)} %` : hi !== undefined ? `${name(k)} ≤ ${p(hi)} %` : `${name(k)} ≥ ${p(lo!)} %`
  }).join(', ') || 'none'
}

const toForm = (s: PortfolioSettings): FormValues => ({
  universe: s.universe,
  lookbackDays: s.lookbackDays,
  objective: s.objective,
  covarianceMethod: s.covarianceMethod,
  riskFreeRate: round(s.riskFreeRate * 100),
  benchmarkSymbol: s.benchmarkSymbol,
  minWeight: round(s.minWeight * 100),
  maxWeight: round(s.maxWeight * 100),
  maxHoldings: s.maxHoldings ?? undefined,
  minPositionWeight: s.minPositionWeight !== null ? round(s.minPositionWeight * 100) : undefined,
  cashReserve: round(s.cashReserve * 100),
  maxTurnover: s.maxTurnover !== null ? round(s.maxTurnover * 100) : undefined,
  targetReturn: s.targetReturn !== null ? round(s.targetReturn * 100) : undefined,
  maxVolatility: s.maxVolatility !== null ? round(s.maxVolatility * 100) : undefined,
  transactionCostBps: s.transactionCostBps,
  minimumFee: s.minimumFee,
  allowFractionalShares: s.allowFractionalShares,
  rebalanceFrequency: s.rebalanceFrequency,
  rebalanceDriftThreshold: round(s.rebalanceDriftThreshold * 100),
  sectorLimits: toPercents(s.sectorLimits),
  countryLimits: toPercents(s.countryLimits),
  currencyLimits: toPercents(s.currencyLimits),
  labelLimits: toPercents(s.labelLimits),
  sectorMinimums: toPercents(s.sectorMinimums),
  countryMinimums: toPercents(s.countryMinimums),
  currencyMinimums: toPercents(s.currencyMinimums),
  labelMinimums: toPercents(s.labelMinimums),
})

const fromForm = (v: FormValues, excluded: string[]): PortfolioSettings => ({
  universe: v.universe,
  lookbackDays: v.lookbackDays,
  objective: v.objective,
  covarianceMethod: v.covarianceMethod,
  riskFreeRate: v.riskFreeRate / 100,
  benchmarkSymbol: v.benchmarkSymbol,
  minWeight: v.minWeight / 100,
  maxWeight: v.maxWeight / 100,
  maxHoldings: v.maxHoldings ?? null,
  minPositionWeight: v.minPositionWeight !== undefined ? v.minPositionWeight / 100 : null,
  cashReserve: v.cashReserve / 100,
  maxTurnover: v.maxTurnover !== undefined ? v.maxTurnover / 100 : null,
  sectorLimits: toFractions(v.sectorLimits),
  countryLimits: toFractions(v.countryLimits),
  currencyLimits: toFractions(v.currencyLimits),
  labelLimits: toFractions(v.labelLimits),
  sectorMinimums: toFractions(v.sectorMinimums),
  countryMinimums: toFractions(v.countryMinimums),
  currencyMinimums: toFractions(v.currencyMinimums),
  labelMinimums: toFractions(v.labelMinimums),
  excludedSymbols: excluded,
  targetReturn: v.targetReturn !== undefined ? v.targetReturn / 100 : null,
  maxVolatility: v.maxVolatility !== undefined ? v.maxVolatility / 100 : null,
  transactionCostBps: v.transactionCostBps,
  minimumFee: v.minimumFee,
  allowFractionalShares: v.allowFractionalShares,
  rebalanceFrequency: v.rebalanceFrequency,
  rebalanceDriftThreshold: v.rebalanceDriftThreshold / 100,
})

function round(x: number) {
  return Math.round(x * 1e6) / 1e6
}

const num_ = { setValueAs: (v: unknown) => (v === '' || v === null || v === undefined ? undefined : Number(v)) }

const lookbacks = [
  { value: 252, label: '1 year (252 days)' },
  { value: 504, label: '2 years (504 days)' },
  { value: 756, label: '3 years (756 days)' },
  { value: 1260, label: '5 years (1,260 days)' },
]

// ------------------------------------------------------------------ page

/** `?a=1&b=2` from the given values (empty ones left out), or nothing. */
const query = (values: Record<string, string | undefined>) => {
  const s = new URLSearchParams(Object.entries(values).filter((e): e is [string, string] => !!e[1])).toString()
  return s ? `?${s}` : ''
}

/** The screen of a Solver URL without a run: `?step=stocks|mandate|solve`, else Model Selection. */
const setupScreen = (step: string | null): 'model' | 'stocks' | 'mandate' | 'solve' =>
  step === 'stocks' || step === 'mandate' || step === 'solve' ? step : 'model'

export function OptimizePage({ stage }: { stage?: 'backtest' | 'save' | 'arena' | 'trade' | 'trace' | 'record' }) {
  const { runId } = useParams()
  const { portfolioId, isLoading } = usePortfolioContext()
  const runs = useRuns(portfolioId)
  const run = useRun(runId)
  const [searchParams] = useSearchParams()
  const [flow, setFlow] = useState<FlowState>({ check: null, validated: false, solving: false, solved: null })

  if (!isLoading && !portfolioId) return <NoPortfolio />
  // A run always opens inside its own portfolio (a link with another portfolio's id must not mix the two).
  if (portfolioId && run.data && run.data.portfolioId !== portfolioId) return <Navigate to={portfolioPath(run.data.portfolioId, `optimize/${run.data.id}`)} replace />

  // Sub-tabs (D-79): Optimizations – the steps, one screen each: Model Selection (…/optimize, `?from=<run>` starts from
  // that run's mandate), Stock Review (`?step=stocks`), Mandate (`?step=mandate`, Validate), Solve (`?step=solve`; the
  // same form kept in memory), Result (…/optimize/:runId), Backtesting (…/:runId/backtest) – then Arena and Trade of one
  // successful optimization (…/:runId/arena|trade) and Trace (…/optimize/trace).
  const path = (rest: string) => (portfolioId ? portfolioPath(portfolioId, rest) : '#')
  const from = searchParams.get('from') ?? undefined
  // A saved optimization is a record (owner, 2026-12-05, D-81): it opens from Trace (…/optimize/trace/:runId), read-only –
  // Optimizations always starts a new one, and its Result and Backtesting steps are only for the unsaved result in progress.
  const tab: OptimizerTab = stage === 'arena' || stage === 'trade' || stage === 'trace' ? stage : stage === 'record' ? 'trace' : 'optimizations'
  const savedRun = !!runId && !!run.data && run.data.isSaved !== false
  const succeeded = (runs.data?.items ?? []).filter((r) => r.status === 'Succeeded')
  const links: Record<OptimizerTab, string> = {
    optimizations: path(runId && run.data?.isSaved === false ? `optimize/${runId}` : 'optimize'),
    // The Arena opens on its form (D-83): nothing is preselected from the tab.
    arena: path('optimize/arena'),
    // Trade opens on its card (D-84): the optimization is chosen there.
    trade: path('optimize/trade'),
    trace: path('optimize/trace'),
  }
  const screen: WorkflowScreen = runId ? (stage === 'backtest' || stage === 'save' ? stage : 'result') : setupScreen(searchParams.get('step'))
  const fromId = runId ?? from
  const stepTo = (step: 'model' | 'stocks' | 'mandate' | 'solve') => path(`optimize${query({ from: fromId, step: step === 'model' ? undefined : step })}`)
  const shownRun = runId ?? flow.solved?.id
  const steps = workflowSteps({
    kind: 'math', screen, validated: flow.validated, solving: flow.solving,
    status: runId ? run.data?.status : flow.solved?.status, saved: runId ? run.data?.isSaved !== false : false,
    setupTo: stepTo, solveTo: stepTo('solve'), runTo: shownRun ? path(`optimize/${shownRun}`) : undefined,
  })

  let body: ReactNode
  if (stage === 'record') {
    body = run.isLoading ? <LoadingBlock height="h-96" /> : run.error ? <ErrorState error={run.error} /> : run.data && (
      run.data.isSaved === false ? <Navigate to={path(`optimize/${run.data.id}`)} replace /> : <RunRecord run={run.data} />
    )
  } else if (tab === 'trace') body = <HistoryPage kind="math" />
  else if (savedRun && tab === 'optimizations' && stage !== 'save') body = <Navigate to={path(`optimize/trace/${runId}`)} replace />
  else if (tab === 'arena' && portfolioId)
    // From Save (…/:runId/arena) the optimization just saved is Strategy A; both stay changeable.
    body = <ArenaStep portfolioId={portfolioId} preselectA={savedRun && run.data?.status === 'Succeeded' ? `Mathematical:${runId}` : undefined} />
  else if (tab === 'trade' && portfolioId)
    // Saved, successful optimizations only (D-80); from a run's link (…/:runId/trade) it is preselected.
    body = runs.isLoading ? <LoadingBlock height="h-96" /> : (
      <MathTrade runs={succeeded} preselect={savedRun && run.data?.status === 'Succeeded' ? runId : undefined} />
    )
  else if (runId) {
    body = run.isLoading ? <LoadingBlock height="h-96" /> : run.error ? <ErrorState error={run.error} /> : run.data && <RunScreen run={run.data} stage={screen} />
  } else if (portfolioId) {
    body = <ConfigForm portfolioId={portfolioId} fromRunId={from} screen={screen as 'model' | 'stocks' | 'mandate' | 'solve'}
      onState={setFlow} stepTo={stepTo} />
  }

  return (
    <>
      <PageHeader
        level={2}
        titleHidden
        title="Math Optimization"
        info="Optimizations: choose the model, review the stocks, write and validate the mandate, solve a mean-variance optimization, read the result and backtest it. Arena faces an optimization against another one, Trade prepares a simulated trade proposal, Trace lists every run. A result never changes holdings by itself."
      />
      <div className="space-y-4">
        <OptimizerTabs active={tab} links={links} label="Solver sections" />
        {tab === 'optimizations' && <WorkflowSteps steps={steps} />}
        <SectionJumpBar />
        {body}
      </div>
    </>
  )
}

/**
 * The screens of a run (D-79, D-80): Result, Backtesting and Save under Optimizations, then Arena and Trade (saved runs
 * only – an unsaved one is held in memory until Save).
 */
function RunScreen({ run, stage }: { run: OptimizationRun; stage: WorkflowScreen }) {
  const base = portfolioPath(run.portfolioId, `optimize/${run.id}`)
  const strategy = `Mathematical:${run.id}`
  const save = useSaveOptimization(run.portfolioId)
  if (stage === 'result') return <RunResults run={run} />
  if (run.status !== 'Succeeded') return <Navigate to={base} replace />
  if (stage === 'backtest')
    return <div className="space-y-4"><RunHeader run={run} /><BacktestStep portfolioId={run.portfolioId} strategy={strategy}
      after={<NextBar to={`${base}/save`} text="Save this optimization with its backtests." />} /></div>
  if (stage === 'save')
    return <div className="space-y-4"><RunHeader run={run} /><SaveStep kind="math" saved={run.isSaved !== false} pending={save.isPending}
      error={save.error} onSave={() => save.mutate(run.id)} arenaTo={`${base}/arena`} tradeTo={`${base}/trade`}
      recordTo={portfolioPath(run.portfolioId, `optimize/trace/${run.id}`)} /></div>
  return <Navigate to={base} replace />
}

type SetupState = 'ready' | 'blocked' | 'checking' | 'data' | null
type FormScreen = 'model' | 'stocks' | 'mandate' | 'solve'

function ConfigForm({ portfolioId, fromRunId, screen, onState, stepTo }: {
  portfolioId: string; fromRunId?: string; screen: FormScreen
  onState: (s: FlowState) => void; stepTo: (step: FormScreen) => string
}) {
  const portfolio = usePortfolio(portfolioId)
  const assets = useAssets()
  const from = useRun(fromRunId)
  if (!portfolio.data || !assets.data || (fromRunId && from.isLoading)) return <LoadingBlock height="h-[640px]" />
  // "Edit mandate" of a result starts from that run's own settings (only a run of this portfolio); otherwise the portfolio's.
  const initial = from.data && from.data.portfolioId === portfolioId ? from.data.settings : portfolio.data.settings
  // Mount the form only once its data exists so every input is controlled from the first render. The key leaves out the
  // screen, so the form survives the way through the steps and back.
  return <ConfigFormInner key={`${portfolio.data.id}:${fromRunId ?? ''}`} portfolio={portfolio.data} assets={assets.data} initial={initial}
    screen={screen} onState={onState} stepTo={stepTo} />
}

/** What the page's step bar needs from the form (D-76). */
export interface FlowState { check: SetupState; validated: boolean; solving: boolean; solved: { id: string; status: string } | null }

function ConfigFormInner({ portfolio: portfolioData, assets: assetList, initial, screen, onState, stepTo }: {
  portfolio: Portfolio; assets: Asset[]; initial: PortfolioSettings; screen: FormScreen
  onState: (s: FlowState) => void; stepTo: (step: FormScreen) => string
}) {
  const wide = true
  const portfolioId = portfolioData.id
  const portfolio = { data: portfolioData }
  const assets = { data: assetList }
  const runMutation = useRunOptimization(portfolioId)
  const trialMutation = useTrialOptimization(portfolioId)
  const navigate = useNavigate()
  const selection = useSelection()
  const [searchParams] = useSearchParams()
  const fromSelection = searchParams.get('from') === 'selection' && selection.count > 0
  // Saving settings as the portfolio's defaults is opt-in: a run always stores its own inputs, the selection is not stored otherwise.
  const [persistSettings, setPersistSettings] = useState(false)
  const fetchPrices = useFetchPrices()

  const missingData = useMissingDataGuard()
  const form = useForm<FormValues>({
    resolver: zodResolver(schema),
    mode: 'onBlur',
    defaultValues: { ...toForm(initial), ...(fromSelection ? { universe: selection.symbols } : {}) },
  })
  const { register, control, handleSubmit, watch, setValue, formState: { errors } } = form

  const objective = watch('objective')
  const watchedUniverse = watch('universe') ?? []
  const benchmark = watch('benchmarkSymbol')
  // Stored prices of the benchmark only (not the full per-instrument status of every stock, ~1.2 MB): a benchmark outside
  // the universe without any stored price gets a warning.
  const benchmarkOutside = benchmark && !watchedUniverse.includes(benchmark) ? benchmark.trim().toUpperCase() : null
  const benchmarkCoverage = useHistoryCoverage(benchmarkOutside ? [benchmarkOutside] : [])
  const benchmarkMissing = !!benchmarkOutside && benchmarkCoverage.data?.find((c) => c.symbol === benchmarkOutside)?.observations === 0
  const enabledAssets = (assets.data ?? []).filter((a) => a.isEnabled)
  const universeStocks = useStocks({ symbols: watchedUniverse, pageSize: 200 }, watchedUniverse.length > 0)
  const insufficient = (universeStocks.data?.items ?? []).filter((s) => s.observations < 61).map((s) => s.symbol)
  // Ranges per sector, market, currency and label (AMIR-66): one bar per group of the universe, kind by kind, each kind
  // checked against the share to invest like the server's pre-check (lib/group-limits.ts). One request per 200 stocks.
  const universeGroups = useStocksBySymbols(watchedUniverse)
  const labelCatalogue = useStockLabelSummary()
  const rangeRules: WeightRules = {
    minWeight: Number(watch('minWeight')) || 0,
    maxWeight: Number(watch('maxWeight')) || 100,
    invested: 100 - (Number(watch('cashReserve')) || 0),
  }
  const rangeValues = {
    sectorLimits: watch('sectorLimits'), sectorMinimums: watch('sectorMinimums'), countryLimits: watch('countryLimits'),
    countryMinimums: watch('countryMinimums'), currencyLimits: watch('currencyLimits'), currencyMinimums: watch('currencyMinimums'),
    labelLimits: watch('labelLimits'), labelMinimums: watch('labelMinimums'),
  }
  const rangeKinds = useMemo<RangeKind[]>(() => {
    const stocks = universeGroups.items
    if (stocks.length === 0) return []
    const kind = (id: string, title: string, noun: string, field: RangeField, keyOf: (s: StockListItem) => string | null | undefined,
      order: (a: string, b: string) => number, nameOf: (k: string) => string = (k) => k, hintOf?: (k: string) => string | undefined): RangeKind => {
      const counts = new Map<string, number>()
      let other = 0
      for (const s of stocks) {
        const k = keyOf(s)
        if (k) counts.set(k, (counts.get(k) ?? 0) + 1)
        else other++
      }
      const max = rangeValues[`${field}Limits`] ?? {}
      const min = rangeValues[`${field}Minimums`] ?? {}
      const groups = [...counts.keys()].sort(order).map((k) => ({
        key: k, name: nameOf(k), stocks: counts.get(k)!, hint: hintOf?.(k),
        max: Number.isFinite(max[k]) && max[k]! < 100 ? max[k] : undefined, min: Number.isFinite(min[k]) && min[k]! > 0 ? min[k] : undefined,
      }))
      return { id, title, noun, field, groups, other }
    }
    const alpha = (a: string, b: string) => a.localeCompare(b)
    const kinds = [
      kind('sector', 'Sectors', 'sectors', 'sector', (s) => s.sector, alpha),
      kind('country', 'Markets', 'markets', 'country', (s) => s.country, (a, b) => (countryNames[a] ?? a).localeCompare(countryNames[b] ?? b), (k) => countryNames[k] ?? k),
      kind('currency', 'Currencies', 'currencies', 'currency', (s) => s.currency, alpha),
    ]
    const catalogue = labelCatalogue.data?.labels ?? []
    for (const dimension of [...new Set(catalogue.map((l) => l.dimensionName))]) {
      const labels = catalogue.filter((l) => l.dimensionName === dimension)
      const names = labels.map((l) => l.label)
      kinds.push(kind(`label-${dimension}`, `${dimension} labels`, `${dimension} labels`, 'label', (s) => s.labels?.find((l) => names.includes(l)),
        (a, b) => names.indexOf(a) - names.indexOf(b), (k) => k, (k) => labels.find((l) => l.label === k)?.definition))
    }
    // A kind with one group and no other stocks cannot be limited usefully (it holds everything).
    return kinds.filter((k) => k.groups.length > 1 || (k.groups.length === 1 && k.other > 0))
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [universeGroups.items, labelCatalogue.data, JSON.stringify(rangeValues)])
  const rangeProblems = rangeKinds.filter((k) => !roomOf(k.groups, k.other, rangeRules).fits).map((k) => k.title.toLowerCase())
  // Sets the ranges of one or more kinds; label dimensions share one field, so each kind builds on the previous one.
  const setRanges = (changes: [RangeKind, RangeGroup[]][]) => {
    const ranges: Record<string, Record<string, number | undefined>> = {}
    for (const [k, groups] of changes) {
      for (const end of ['Limits', 'Minimums'] as const) {
        const field = `${k.field}${end}` as const
        const next: Record<string, number | undefined> = { ...(ranges[field] ?? rangeValues[field] ?? {}) }
        for (const g of groups) {
          const v = end === 'Limits' ? g.max : g.min
          if (v === undefined) delete next[g.key]
          else next[g.key] = v
        }
        ranges[field] = next
      }
    }
    for (const [field, next] of Object.entries(ranges)) setValue(field as keyof typeof rangeValues, next, { shouldDirty: true })
  }
  // Missing prices or exchange rates for the lookback window are offered for download first – by Validate and by Solve.
  const dataNeeded = (values: FormValues) => ({
    symbols: values.universe, benchmarkSymbol: values.benchmarkSymbol || null, from: lookbackStart(new Date(), values.lookbackDays),
    currency: portfolio.data.baseCurrency,
  })

  // Validate (D-76): every check of the setup, then a trial optimization of exactly these settings (nothing stored). Only a
  // successful trial opens Solve; any change afterwards needs a new Validate (the result belongs to the settings' key).
  const [validation, setValidation] = useState<{ key: string; trial: OptimizationTrial } | null>(null)
  const [validating, setValidating] = useState(false)
  const onValidate = handleSubmit((values) => missingData.guard(dataNeeded(values), () => validate(values)))
  const validate = async (values: FormValues) => {
    const key = checkKey
    if (!key) return
    setValidating(true)
    try {
      const result = await runCheck()
      // A check that left stocks out for missing prices judged a smaller universe: the trial run on the downloaded prices decides.
      if (result && result.excluded.length === 0 && !result.findings.some((f) => f.area === 'Data')
        && result.findings.some((f) => f.severity === 'Blocked')) {
        toast.warning('The setup check blocks this setup', { description: 'Validate names every problem and the smallest change that makes the limits fit.' })
        return
      }
      const trial = await trialMutation.mutateAsync({ settings: fromForm(values, excludedFor(values.universe)) })
      setValidation({ key, trial })
      if (trial.status === 'Succeeded') toast.success('Setup validated', { description: 'The trial optimization succeeded – press Next to solve.' })
    } catch (e) {
      toast.error('Validation failed', { description: errorMessage(e) })
    } finally {
      setValidating(false)
    }
  }

  // Solve (D-76): on its own screen, only for a validated setup; the result is stored and Next opens it (Result).
  const [solved, setSolved] = useState<OptimizationRunSummaryLike | null>(null)
  const onSubmit = handleSubmit((values) => missingData.guard(dataNeeded(values), () => run(values)))
  const run = async (values: FormValues) => {
    setSolved(null)
    try {
      const result = await runMutation.mutateAsync({ settings: fromForm(values, excludedFor(values.universe)), persistSettings })
      setSolved({ id: result.id, status: result.status, message: result.message, expectedReturn: result.expectedReturn, volatility: result.volatility, sharpeRatio: result.sharpeRatio })
      if (result.status === 'Succeeded') toast.success('Optimization succeeded', { description: `Expected return ${pct(result.expectedReturn)} · volatility ${pct(result.volatility)}` })
      else toast.warning(`Optimization ${result.status.toLowerCase()}`, { description: result.message })
    } catch (e) {
      toast.error('Optimization request failed', { description: errorMessage(e) })
    }
  }

  // The setup check (AMIR-67): instant checks of the form, then the server's check of the whole setup with the stored
  // prices about a second after the last change. An older answer never replaces a newer one; the run repeats every check.
  const checkMutation = useCheckOptimization(portfolioId)
  const allValues = watch()
  const parsed = schema.safeParse(allValues)
  const excludedFor = (universe: string[]) => portfolio.data.settings.excludedSymbols.filter((s) => universe.includes(s))
  const checkSettings = parsed.success ? fromForm(parsed.data, excludedFor(parsed.data.universe)) : null
  const checkKey = checkSettings ? JSON.stringify(checkSettings) : null
  const localProblems = [
    ...(parsed.success ? [] : parsed.error.issues.map((i) => `${fieldLabels[String(i.path[0])] ?? String(i.path[0])}: ${i.message}`)),
    ...rangeProblems.map((k) => `The ${k} limits cannot hold the share to invest – see the note under their bars.`),
  ]
  const [checked, setChecked] = useState<{ key: string; result: OptimizationCheck } | null>(null)
  const [checkError, setCheckError] = useState<string>()
  const [checking, setChecking] = useState(false)
  const latestCheck = useRef(0)
  const inFlight = useRef<AbortController | null>(null)
  const fitAfterCheck = useRef(false)
  const [fitting, setFitting] = useState(false)
  const runCheck = async (): Promise<OptimizationCheck | undefined> => {
    if (!checkSettings || !checkKey) return undefined
    const id = ++latestCheck.current
    inFlight.current?.abort()
    const controller = new AbortController()
    inFlight.current = controller
    setChecking(true)
    try {
      const result = await checkMutation.mutateAsync({ settings: checkSettings, signal: controller.signal })
      if (id === latestCheck.current) {
        setChecked({ key: checkKey, result })
        setCheckError(undefined)
        // Make it fit, second step: the change the server computed for a clash between kinds.
        if (fitAfterCheck.current) {
          fitAfterCheck.current = false
          const fixes = fixesToFit(result)
          if (fixes.length > 0) { applyFixes(fixes); checkNow() }
        }
        return result
      }
    } catch (e) {
      if (id === latestCheck.current && !controller.signal.aborted) setCheckError(errorMessage(e))
    } finally {
      if (id === latestCheck.current) { setChecking(false); if (!fitAfterCheck.current) setFitting(false) }
    }
  }
  // The check starts when a bar is released (checkNow), otherwise one second after the last change of another field.
  const [commits, setCommits] = useState(0)
  const soon = useRef(false)
  const checkNow = () => { soon.current = true; setCommits((c) => c + 1) }
  const autoCheck = checkKey !== null && localProblems.length === 0
  useEffect(() => {
    if (!autoCheck || checked?.key === checkKey) return
    // 0.3 s after a release lets a burst of key presses become one check (12 at once hit the rate limit).
    const t = setTimeout(() => { soon.current = false; void runCheck() }, soon.current ? 300 : 1000)
    return () => clearTimeout(t)
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [checkKey, autoCheck, commits])
  // A check of settings that changed since is outdated: stop it at once (also when the page closes).
  useEffect(() => () => inFlight.current?.abort(), [checkKey])
  const stale = !checked || checked.key !== checkKey
  // Missing data never disables Solve: Solve offers to download missing prices and rates first (useMissingDataGuard).
  const fresh = checked && !stale ? checked.result : undefined
  const checkBlocked = !!fresh?.findings.some((f) => f.severity === 'Blocked' && f.area !== 'Data')
  const dataBlocked = !!fresh && !fresh.canRun && !checkBlocked
  const applyFix = async (fix: SetupFix) => {
    if (fix.target === 'FetchPrices') {
      const symbols = (fix.group ?? '').split(',').filter(Boolean)
      try {
        const job = await fetchPrices.mutateAsync(symbols)
        if (job.assetsFailed === 0) toast.success('Price history downloaded', { description: `${job.assetsCompleted} stock(s). The setup is checked again.` })
        else toast.warning(`Price history: ${job.assetsCompleted} downloaded, ${job.assetsFailed} failed`, { description: job.message ?? undefined })
        setTimeout(() => { universeStocks.refetch(); void runCheck() }, 5000)
      } catch (e) {
        toast.error('Could not queue the download', { description: errorMessage(e) })
      }
      return
    }
    const update = fixUpdate(fix, rangeValues)
    if (update) setValue(update.field, update.value as never, { shouldDirty: true, shouldValidate: true })
  }
  // Several range fixes at once (a clash of limits): each builds on the ranges the previous one set.
  const applyFixes = (fixes: SetupFix[]) => {
    const ranges: Partial<Record<string, Record<string, number | undefined>>> = { ...rangeValues }
    for (const fix of fixes) {
      const update = fixUpdate(fix, ranges)
      if (!update) continue
      if (typeof update.value === 'object') ranges[update.field] = update.value
      setValue(update.field, update.value as never, { shouldDirty: true, shouldValidate: true })
    }
  }
  // Make it fit (AMIR-67, owner 2026-12-03): one button for every range. First each kind that cannot hold the share to
  // invest (makeItFit, moving its ends by the same points); then the check answers at once and the smallest change it
  // computed for a clash between kinds is applied (for a nested range: its minimum comes down).
  const fixesToFit = (r?: OptimizationCheck) => (r?.findings ?? [])
    .filter((x) => x.severity === 'Blocked' && (x.area === 'Limits' || x.area === 'Ranges') && x.fixes.length > 0)
    .flatMap((x) => (x.area === 'Limits' ? x.fixes : x.fixes.slice(0, 1)))
  const unfit = rangeKinds.filter((k) => !roomOf(k.groups, k.other, rangeRules).fits)
  const fittable = unfit.filter((k) => roomOf(makeItFit(k.groups, k.other, rangeRules), k.other, rangeRules).fits)
  const canFit = fittable.length > 0 || (unfit.length === 0 && fixesToFit(fresh).length > 0)
  const fitAll = () => {
    if (fittable.length > 0) {
      setRanges(fittable.map((k) => [k, makeItFit(k.groups, k.other, rangeRules)]))
      fitAfterCheck.current = fittable.length === unfit.length && parsed.success
      setFitting(fitAfterCheck.current)
    } else applyFixes(fixesToFit(fresh))
    checkNow()
  }
  // Make it fit for one section (owner, 2026-12-03): its own room first; otherwise its part of the change the setup check
  // computed for a clash (fixes whose field and group belong to this kind). The check then runs again at once.
  const fitOf = (k: RangeKind): (() => void) | undefined => {
    if (fittable.includes(k)) return () => { setRanges([[k, makeItFit(k.groups, k.other, rangeRules)]]); checkNow() }
    if (unfit.length > 0) return undefined
    const mine = fixesToFit(fresh).filter((x) => x.group !== null && k.groups.some((g) => g.key === x.group) && fixUpdate(x, {})?.field.startsWith(k.field))
    return mine.length > 0 ? () => { applyFixes(mine); checkNow() } : undefined
  }

  const shownTrial = validation && validation.key === checkKey ? validation.trial : null
  const validated = shownTrial?.status === 'Succeeded'
  const validateDisabled = validating || missingData.checking || localProblems.length > 0 || checkBlocked
  const solving = runMutation.isPending || missingData.checking
  // The step bar above the form shows the same state (D-75, D-76).
  const setupState: SetupState = localProblems.length > 0 || checkBlocked ? 'blocked' : checking || stale ? 'checking' : dataBlocked ? 'data' : fresh ? 'ready' : null
  const solvedRef = solved ? { id: solved.id, status: solved.status } : null
  useEffect(() => { onState({ check: setupState, validated, solving, solved: solvedRef }) },
    // eslint-disable-next-line react-hooks/exhaustive-deps -- solvedRef is rebuilt every render; its id and status decide
    [onState, setupState, validated, solving, solvedRef?.id, solvedRef?.status])
  // The way between the steps (D-79): Next of Mandate opens Solve, Back of Solve returns to the Mandate.
  const onNext = () => { navigate(stepTo('solve')); window.scrollTo({ top: 0 }) }
  const onBack = () => { navigate(stepTo('mandate')); window.scrollTo({ top: 0 }) }
  const restrictionCount = rangeKinds.reduce((n, k) => n + k.groups.filter((g) => g.min !== undefined || g.max !== undefined).length, 0)

  return (
    <>
    {/* One form for every screen, so the mandate stays as it is on the way through the steps: Enter validates on the
        Mandate screen and solves on the Solve screen. */}
    <form onSubmit={(e) => { if (screen === 'solve') void onSubmit(e); else if (screen === 'mandate') void onValidate(e); else e.preventDefault() }} className="space-y-4" noValidate aria-label="Math Optimization setup">
      {/* Model Selection (owner, 2026-12-04, D-79/D-80): only the model – method, estimators, lookback and the risk-free
          rate it uses; every rule of the portfolio is on the Mandate screen. */}
      {screen === 'model' && (
      <>
      <Card>
        <CardHeader><CardTitle className="text-sm">Model</CardTitle></CardHeader>
        <CardContent className="space-y-4">
          <div className={cn('grid grid-cols-2 gap-3', wide && 'md:grid-cols-4')}>
            <Field label="Optimization method">
              <Controller control={control} name="objective" render={({ field }) => (
                <Select value={field.value} onValueChange={(v) => field.onChange(v as ObjectiveKind)} items={Object.entries(objectiveLabels).map(([value, label]) => ({ value, label }))}>
                  <SelectTrigger className="w-full" aria-label="Optimization method"><SelectValue /></SelectTrigger>
                  <SelectContent>{Object.entries(objectiveLabels).map(([k, l]) => <SelectItem key={k} value={k}>{l}</SelectItem>)}</SelectContent>
                </Select>
              )} />
            </Field>
            <Field label="Covariance" hint="Ledoit–Wolf shrinkage stabilizes the covariance matrix for small samples; Sample uses the plain estimator.">
              <Controller control={control} name="covarianceMethod" render={({ field }) => (
                <Select value={field.value} onValueChange={(v) => field.onChange(v)} items={[{ value: 'LedoitWolf', label: 'Ledoit–Wolf' }, { value: 'Sample', label: 'Sample' }]}>
                  <SelectTrigger className="w-full" aria-label="Covariance estimator"><SelectValue /></SelectTrigger>
                  <SelectContent><SelectItem value="LedoitWolf">Ledoit–Wolf</SelectItem><SelectItem value="Sample">Sample</SelectItem></SelectContent>
                </Select>
              )} />
            </Field>
            <Field label="Lookback period" hint="Trailing window of daily returns used to estimate expected returns and covariances.">
              <Controller control={control} name="lookbackDays" render={({ field }) => (
                <Select value={field.value} onValueChange={(v) => field.onChange(Number(v))} items={lookbacks}>
                  <SelectTrigger className="w-full" aria-label="Lookback period"><SelectValue /></SelectTrigger>
                  <SelectContent>{lookbacks.map((l) => <SelectItem key={l.value} value={l.value}>{l.label}</SelectItem>)}</SelectContent>
                </Select>
              )} />
            </Field>
            {objective === 'TargetReturn' && (
              <NumField label="Target expected return (% p.a.)" error={errors.targetReturn?.message} {...register('targetReturn', num_)} step="0.5" />
            )}
            {objective === 'MaximumReturnForRisk' && (
              <NumField label="Volatility limit (% p.a.)" error={errors.maxVolatility?.message} {...register('maxVolatility', num_)} step="0.5" />
            )}
            <NumField label="Risk-free rate (% p.a.)" error={errors.riskFreeRate?.message} {...register('riskFreeRate', num_)} step="0.05" hint="Assumption used for Sharpe ratios – not observed market data." />
          </div>
        </CardContent>
      </Card>
      <NextBar to={stepTo('stocks')} text="Review the stocks of the universe." />
      </>
      )}

      {/* Stock Review: the equity universe on its own screen. */}
      {screen === 'stocks' && (
      <>
      <Card>
        <CardContent className="space-y-2">
          <Controller
            control={control}
            name="universe"
            render={({ field }) => (
              <UniverseField symbols={field.value ?? []} onChange={(v) => setValue('universe', v, { shouldDirty: true, shouldValidate: true })}
                browseTo={portfolioPath(portfolioId, 'optimize/stocks')} />
            )}
          />
          {errors.universe && <FieldError msg={errors.universe.message} />}
          {insufficient.length > 0 && (
            <div className="space-y-1.5 rounded-md border border-warn/40 p-2 text-xs">
              <p className="text-warn">{insufficient.join(', ')}: fewer than 61 stored prices – excluded from the optimization until prices are fetched.</p>
              <Button type="button" size="xs" variant="outline" disabled={fetchPrices.isPending}
                onClick={() => { void applyFix({ target: 'FetchPrices', group: insufficient.slice(0, 50).join(','), value: 0, label: 'Fetch prices' }) }}>
                {fetchPrices.isPending && <MatrixLoader />} Fetch prices
              </Button>
            </div>
          )}
        </CardContent>
      </Card>
      <NextBar to={stepTo('mandate')} text="Write the mandate and validate it." />
      </>
      )}

      {/* Mandate (owner, 2026-12-04, D-79/D-80): the portfolio's rules – benchmark, costs, rebalancing, position limits – and
          the ranges per sector, market, currency and label, then Validate. */}
      {screen === 'mandate' && (
      <>
        <Card>
          <CardHeader><CardTitle className="text-sm">Mandate</CardTitle></CardHeader>
          <CardContent className="space-y-4">
            <div className={cn('grid grid-cols-2 gap-3', wide && 'md:grid-cols-4')}>
              <Field label="Benchmark">
                <Controller control={control} name="benchmarkSymbol" render={({ field }) => (
                  <Select value={field.value} onValueChange={(v) => field.onChange(String(v))} items={enabledAssets.map((a) => ({ value: a.symbol, label: a.symbol }))}>
                    <SelectTrigger className="w-full" aria-label="Benchmark"><SelectValue /></SelectTrigger>
                    <SelectContent>{enabledAssets.map((a) => <SelectItem key={a.symbol} value={a.symbol}>{a.symbol}</SelectItem>)}</SelectContent>
                  </Select>
                )} />
              </Field>
              <NumField label="Transaction cost (bps)" error={errors.transactionCostBps?.message} {...register('transactionCostBps', num_)} />
              <NumField label="Minimum fee per order" error={errors.minimumFee?.message} {...register('minimumFee', num_)} step="0.5" />
              <Field label="Rebalancing">
                <Controller control={control} name="rebalanceFrequency" render={({ field }) => (
                  <Select value={field.value} onValueChange={(v) => field.onChange(v)} items={[{ value: 'None', label: 'Manual' }, { value: 'Monthly', label: 'Monthly' }, { value: 'Quarterly', label: 'Quarterly' }]}>
                    <SelectTrigger className="w-full" aria-label="Rebalancing frequency"><SelectValue /></SelectTrigger>
                    <SelectContent><SelectItem value="None">Manual</SelectItem><SelectItem value="Monthly">Monthly</SelectItem><SelectItem value="Quarterly">Quarterly</SelectItem></SelectContent>
                  </Select>
                )} />
              </Field>
              <NumField label="Drift threshold (%)" {...register('rebalanceDriftThreshold', num_)} step="0.5" hint="During rebalancing, positions within this weight drift of target are not traded." />
            </div>
            <Separator />
            <div className={cn('grid grid-cols-2 gap-3', wide && 'md:grid-cols-3')}>
              <NumField label="Max weight per asset (%)" error={errors.maxWeight?.message} {...register('maxWeight', num_)} />
              <NumField label="Min weight per asset (%)" error={errors.minWeight?.message} {...register('minWeight', num_)} hint="Applied to every asset in the universe (forces inclusion if > 0)." />
              <NumField label="Max number of holdings" error={errors.maxHoldings?.message} {...register('maxHoldings', num_)} placeholder="No limit" hint="Heuristic: the smallest positions are removed and the problem re-solved until the limit is met." />
              <NumField label="Min position size (%)" error={errors.minPositionWeight?.message} {...register('minPositionWeight', num_)} placeholder="None" hint="Positions smaller than this are removed (heuristic) rather than held as dust." />
              <NumField label="Cash reserve (%)" error={errors.cashReserve?.message} {...register('cashReserve', num_)} />
              <NumField label="Max turnover (%)" error={errors.maxTurnover?.message} {...register('maxTurnover', num_)} placeholder="No limit" hint="One-way turnover ½Σ|w − w₀| versus current holdings. Ignored when the portfolio holds only cash." />
            </div>
            <div className="flex flex-wrap items-center gap-x-5 gap-y-2">
              <div className="flex items-center gap-2">
                <Controller control={control} name="allowFractionalShares" render={({ field }) => (
                  <Switch id="fractional" checked={field.value} onCheckedChange={field.onChange} />
                )} />
                <Label htmlFor="fractional" className="font-normal">Allow fractional shares</Label>
              </div>
              <div className="flex items-center gap-2">
                <Switch id="persist" checked={persistSettings} onCheckedChange={setPersistSettings} />
                <Label htmlFor="persist" className="font-normal">Save these settings as the portfolio's defaults</Label>
                <InfoTip>Every saved run keeps its own inputs. Turn this on to also make this universe and these rules the portfolio's defaults – applied when you save the result.</InfoTip>
              </div>
            </div>
            {benchmarkMissing && (
              <p className="text-xs text-warn">The benchmark has no price data – synchronize it in Atlas (Market Data).</p>
            )}
            <Separator />
            <div className="flex items-center justify-between">
              <h3 className="text-sm font-medium">Group ranges</h3>
              <span className="text-xs text-muted-foreground tabular">{restrictionCount === 0 ? 'none set' : `${restrictionCount} set`}</span>
            </div>
            <p className="text-xs text-muted-foreground">
              Optional limits per sector, market, currency and label. Drag the two ends of a bar to set the smallest and the
              largest share of a group; both ends at the edges mean no limit. Limits of different kinds overlap freely. Labels
              describe today&apos;s figures, so backtests and comparisons leave label limits out – they would look ahead.
            </p>
            {rangeKinds.length === 0 && <p className="text-sm text-muted-foreground">Ranges appear once the universe has stocks of more than one sector, market, currency or label.</p>}
            <div className={cn('grid gap-4', wide && 'lg:grid-cols-2')}>
              {rangeKinds.map((k) => (
                <GroupRanges key={k.id} title={k.title} noun={k.noun} groups={k.groups} otherStocks={k.other} rules={rangeRules}
                  onChange={(groups) => setRanges([[k, groups]])} onCommit={checkNow} onFit={fitOf(k)} />
              ))}
            </div>
          </CardContent>
        </Card>

      {/* Validate (owner, 2026-12-04, D-76): every check, then a trial optimization; only then Next opens Solve. */}
      <Card>
        <CardHeader><CardTitle className="text-sm">Validate</CardTitle></CardHeader>
        <CardContent className="space-y-4">
          <SetupCheckPanel check={checked?.result} stale={stale} checking={checking} error={checkError} localProblems={localProblems}
            onFix={(f) => { void applyFix(f) }} onFit={canFit ? fitAll : undefined} fitting={fitting} />
          {shownTrial && (shownTrial.status === 'Succeeded' ? (
            <Notice level="note" title="Trial optimization succeeded">
              Expected return {pct(shownTrial.expectedReturn)} · volatility {pct(shownTrial.volatility)} · Sharpe {num(shownTrial.sharpeRatio)} ·{' '}
              {shownTrial.holdings} holdings of {shownTrial.stocks} · {(shownTrial.elapsedMs / 1000).toFixed(1)} s. Nothing was stored – Solve runs it again and stores it.
            </Notice>
          ) : (
            <Notice level="warning" title={`The trial optimization ended ${shownTrial.status.toLowerCase()}`}>{shownTrial.message}</Notice>
          ))}
          <div className="flex flex-wrap items-center gap-2">
            <Button type="button" variant={validated ? 'outline' : 'default'} disabled={validateDisabled} onClick={() => { void onValidate() }}>
              {(validating || missingData.checking) && <MatrixLoader />}
              {validating ? 'Validating…' : 'Validate'}
            </Button>
            <Button type="button" variant={validated ? 'default' : 'outline'} disabled={!validated} onClick={onNext}
              className={cn(validated && 'ring-2 ring-primary/40 ring-offset-2 ring-offset-background')}>
              Next
            </Button>
            <span className="text-xs text-muted-foreground">
              {validated ? 'Validated – Next opens Solve.'
                : localProblems.length > 0 || checkBlocked ? 'Fix what the setup check names, then validate.'
                : 'Runs every check and a trial optimization of this setup; nothing is stored. A change afterwards needs a new Validate.'}
            </span>
          </div>
        </CardContent>
      </Card>
      </>
      )}

      {screen === 'solve' && (
        <SolvePanel values={allValues} validated={validated} trial={shownTrial} solving={solving} solved={solved}
          onBack={onBack} onResult={(id) => navigate(portfolioPath(portfolioId, `optimize/${id}`))} />
      )}
    </form>
    {missingData.dialog}
    </>
  )
}

/** What the Solve screen needs to know about a stored run. */
interface OptimizationRunSummaryLike {
  id: string; status: string; message: string | null; expectedReturn: number | null; volatility: number | null; sharpeRatio: number | null
}

/**
 * The Solve screen (D-76): what will be solved, the Solve button, an estimated progress bar while it runs, then Next to
 * Result. Open only for a validated setup – a direct link or a reload asks for Validate first.
 */
function SolvePanel({ values, validated, trial, solving, solved, onBack, onResult }: {
  values: Partial<FormValues>; validated: boolean; trial: OptimizationTrial | null; solving: boolean
  solved: OptimizationRunSummaryLike | null; onBack: () => void; onResult: (id: string) => void
}) {
  if (!validated && !solved && !solving)
    return (
      <Card>
        <CardHeader><CardTitle className="text-sm">Solve</CardTitle></CardHeader>
        <CardContent className="space-y-3">
          <Notice level="action" title="Validate the setup first" action={<Button type="button" size="sm" variant="outline" onClick={onBack}>Back to mandate</Button>}>
            Solve opens after a successful Validate of the current setup (every check and a trial optimization).
          </Notice>
        </CardContent>
      </Card>
    )
  const limits = (['sector', 'country', 'currency', 'label'] as const)
    .map((k) => Object.keys(values[`${k}Limits` as const] ?? {}).length + Object.keys(values[`${k}Minimums` as const] ?? {}).length)
    .reduce((a, b) => a + b, 0)
  const facts: [string, string][] = [
    ['Method', values.objective ? objectiveLabels[values.objective] : '—'],
    ['Stocks', String(values.universe?.length ?? 0)],
    ['Lookback', lookbacks.find((l) => l.value === values.lookbackDays)?.label ?? `${values.lookbackDays} days`],
    ['Covariance', values.covarianceMethod === 'LedoitWolf' ? 'Ledoit–Wolf' : 'Sample'],
    ['Risk-free rate', `${values.riskFreeRate ?? 0} %`],
    ['Max weight', `${values.maxWeight ?? '—'} %`],
    ['Cash reserve', `${values.cashReserve ?? 0} %`],
    ['Restrictions', limits === 0 ? 'none' : `${limits} range ends`],
  ]
  const ok = solved?.status === 'Succeeded'
  return (
    <Card>
      <CardHeader><CardTitle className="text-sm">Solve</CardTitle></CardHeader>
      <CardContent className="space-y-4">
        <dl className="grid grid-cols-2 gap-x-6 gap-y-2 text-sm md:grid-cols-4">
          {facts.map(([k, v]) => (
            <div key={k}><dt className="text-xs text-muted-foreground">{k}</dt><dd className="font-medium tabular">{v}</dd></div>
          ))}
        </dl>
        {trial && (
          <p className="text-xs text-muted-foreground">
            Validated: the trial optimization gave an expected return of {pct(trial.expectedReturn)} at a volatility of {pct(trial.volatility)} in {(trial.elapsedMs / 1000).toFixed(1)} s.
          </p>
        )}
        <div className="flex flex-wrap items-center gap-2">
          <Button type="submit" disabled={solving || !validated}>
            {solving && <MatrixLoader />}
            {solving ? 'Solving…' : solved ? 'Solve again' : 'Solve'}
          </Button>
          <Button type="button" variant="outline" onClick={onBack} disabled={solving}>Back to mandate</Button>
          {solved && (
            <Button type="button" onClick={() => onResult(solved.id)} className={cn(ok && 'ring-2 ring-primary/40 ring-offset-2 ring-offset-background')}>
              Next
            </Button>
          )}
        </div>
        {(solving || solved) && <SolveProgress estimateMs={trial?.elapsedMs ?? null} done={!solving && !!solved} />}
        {solved && (ok ? (
          <Notice level="note" title="Optimization stored">
            Expected return {pct(solved.expectedReturn)} · volatility {pct(solved.volatility)} · Sharpe {num(solved.sharpeRatio)}. Next opens the result.
          </Notice>
        ) : (
          <Notice level="warning" title={`The optimization ended ${solved.status.toLowerCase()}`}>
            {solved.message} Next shows the stored run; Back to mandate changes it.
          </Notice>
        ))}
      </CardContent>
    </Card>
  )
}

/** Names of the form fields in the setup check's instant findings. */
const fieldLabels: Record<string, string> = {
  universe: 'Stocks', lookbackDays: 'Lookback period', riskFreeRate: 'Risk-free rate', benchmarkSymbol: 'Benchmark',
  minWeight: 'Min weight per asset', maxWeight: 'Max weight per asset', maxHoldings: 'Max number of holdings',
  minPositionWeight: 'Min position size', cashReserve: 'Cash reserve', maxTurnover: 'Max turnover', targetReturn: 'Target expected return',
  maxVolatility: 'Volatility limit', transactionCostBps: 'Transaction cost', minimumFee: 'Minimum fee per order',
  rebalanceDriftThreshold: 'Drift threshold',
}

function Field({ label, hint, children }: { label: string; hint?: string; children: ReactNode }) {
  return (
    <div className="space-y-1.5">
      <Label className="flex items-center gap-1 text-xs"><InfoTip of={label}>{hint}</InfoTip></Label>
      {children}
    </div>
  )
}

function NumField({ label, hint, error, ...props }: { label: string; hint?: string; error?: string } & ComponentProps<'input'>) {
  const id = `f-${props.name}`
  return (
    <div className="space-y-1.5">
      <Label htmlFor={id} className="flex items-center gap-1 text-xs"><InfoTip of={label}>{hint}</InfoTip></Label>
      <Input id={id} type="number" inputMode="decimal" step="any" aria-invalid={!!error} aria-describedby={error ? `${id}-err` : undefined} {...props} />
      {error && <FieldError id={`${id}-err`} msg={error} />}
    </div>
  )
}

function FieldError({ msg, id }: { msg?: string; id?: string }) {
  return <p id={id} role="alert" className="text-xs text-destructive">{msg}</p>
}

// ------------------------------------------------------------------ results

/** Result (D-76, D-79): what would change, the allocation and its change by stock, the analyses; Next opens Backtesting. */
function RunResults({ run, readOnly = false }: { run: OptimizationRun; readOnly?: boolean }) {
  const holdings = useHoldings(run.portfolioId)
  const changes = holdings.data ? weightChanges(holdings.data.holdings, run.allocation) : null
  const ok = run.status === 'Succeeded'
  const a = run.analytics
  const allocation = run.allocation.filter((x) => x.weight > 1e-6)
  const cashWeight = 1 - run.allocation.reduce((s, x) => s + x.weight, 0)
  // More views of the same stored run (reshaped, no new estimates).
  const sectors = weightsBySector(run.allocation)
  // Company names first everywhere (owner, 2026-12-04, D-77); the ticker stays in the tables and tooltips.
  const nameOf = useCompanyNames([...run.symbols, ...a.excludedForData], run.allocation)
  const dataNotes = [
    ...(a.excludedForData.length ? [`Excluded for missing or too short price history: ${a.excludedForData.map(nameOf).join(', ')}.`] : []),
    ...notesWithNames(run.diagnostics, [...run.symbols, ...a.excludedForData], nameOf),
  ]
  // In-sample figures only, no charts (D-85): the curves would repeat Backtesting with numbers the optimizer already saw.
  const inSample = Object.entries(a.inSample?.cumulativeReturns ?? {}).map(([name, values]) => {
    const last = [...values].reverse().find((v) => v != null)
    const dd = drawdownFromCumulative(values).filter((v): v is number => v != null)
    return { name, total: last ?? null, maxDrawdown: dd.length ? Math.min(...dd) : null }
  })

  return (
    <div className="space-y-4">
      {!readOnly && <RunHeader run={run} />}

      {!ok && (
        <Alert variant="destructive">
          <AlertTitle>{run.status === 'Infeasible' ? 'The constraints cannot all be satisfied' : 'Optimization did not produce an allocation'}</AlertTitle>
          <AlertDescription>
            <p>{run.message}</p>
            {/* The way back (D-75): the setup of this run, where the setup check names the smallest change that fits. Not
                from a saved record in Trace (D-81). */}
            {!readOnly && (
              <>
                <p className="mt-2">Edit mandate opens this run&apos;s mandate again; Validate there names the smallest change that makes every limit fit.</p>
                <Button size="sm" variant="outline" className="mt-2" render={<Link to={portfolioPath(run.portfolioId, `optimize?from=${run.id}&step=mandate`)} />}>Fix the mandate</Button>
              </>
            )}
          </AlertDescription>
        </Alert>
      )}
      {/* Notes about the data stay below the message, folded – they rarely explain why a run failed. */}
      {!ok && run.diagnostics.length > 0 && <Warnings items={notesWithNames(run.diagnostics, run.symbols, nameOf)} title="Data notes" collapsible />}

      {/* In a saved record (D-81) the key figures and the change sit under a "Result" heading after Model Selection,
          Stock Review and Mandate. */}
      {ok && <SectionIf on={readOnly} title="Result">
      {ok && (
        <div className="grid grid-cols-2 gap-3 md:grid-cols-3 2xl:grid-cols-5">
          <InvestableValueCard portfolioId={run.portfolioId} />
          <MetricCard label="Holdings · cash" value={`${allocation.length} · ${pct(cashWeight, 1)}`} sub={`${date(run.periodStart)} – ${date(run.periodEnd)} · ${run.observations} days`} />
          <MetricCard label="Expected return" value={pct(run.expectedReturn)} sub="Annualized historical mean" hint="Arithmetic mean of daily returns × 252 over the estimation window. A historical estimate, not a forecast." />
          <MetricCard label="Volatility" value={pct(run.volatility)} sub="Annualized" hint="sqrt(wᵀΣw) with Σ the annualized covariance matrix." />
          <MetricCard label="Sharpe ratio" value={num(run.sharpeRatio)} sub={`rf = ${pct(run.settings.riskFreeRate)}`} hint="(Expected return − risk-free rate) / volatility." />
        </div>
      )}

      {/* What would change against today's holdings, without a heading (owner, 2026-12-04, D-76); per stock under the allocation. */}
      {ok && (changes ? <ChangeSummary changes={changes} /> : holdings.error ? <ErrorState error={holdings.error} /> : <LoadingBlock height="h-28" />)}
      </SectionIf>}

      {/* Results are sections, never tabs; the same order as ML Optimization. The allocation is open, the analyses behind it are
          folded with a one-line summary and listed in the jump bar (AMIR-68). */}
      {ok && (
        <ResultSection title="Allocation">
          <Card>
            <CardContent className="pt-2">
              <AllocationDonut items={[...allocation.map((x) => ({ name: nameOf(x.symbol), value: x.weight })), ...(cashWeight > 1e-6 ? [{ name: 'Cash', value: cashWeight }] : [])]} />
            </CardContent>
          </Card>
          <AllocationTable rows={run.allocation} currency={run.currency} />
          {changes && <ChangeChart changes={changes} />}
          <ChartCard title="Weight by sector" description="Sum of the optimized weights per sector (cash excluded)"
            table={{ columns: ['Sector', 'Weight'], rows: sectors.map((x) => [x.sector, pct(x.weight, 1)]) }}>
            {/* Horizontal bars, so long sector names stay readable (AMIR-68). */}
            <SignedBarChart items={sectors.map((x) => ({ name: x.sector, value: x.weight }))} format={(v) => pct(v, 1)} signed={false} labelWidth={164} />
          </ChartCard>
          {run.currencyExposure && run.currencyExposure.length > 1 && (
            <Card>
              <CardContent className="space-y-2 pt-2">
                <h3 className="text-sm font-semibold">Currency exposure</h3>
                <CurrencyExposureList items={run.currencyExposure} />
                <p className="text-xs text-muted-foreground">
                  Share of the allocation by trading currency. Returns and risk above are measured in {run.currency} and include these currencies&apos; movements against {run.currency} (unhedged).
                </p>
              </CardContent>
            </Card>
          )}
        </ResultSection>
      )}

      {a.frontier.length > 0 && (
        <ResultSection title="Efficient frontier" collapsible summary={`${a.frontier.length} portfolios · annualized`}
          hint="Each point is the lowest-volatility portfolio for a given expected return. Grey dots are the individual assets; squares are reference portfolios.">
          <ChartCard
            title="Efficient frontier" titleHidden
            description={`Minimum-variance portfolios for ${a.frontier.length} target returns under the same constraints · annualized, ${date(run.periodStart)} – ${date(run.periodEnd)}`}
            legend={[{ name: 'Efficient frontier', color: 'var(--series-1)' }, { name: 'Selected portfolio', color: 'var(--series-2)' }, { name: 'Reference portfolios', color: 'var(--series-3)' }, { name: 'Individual assets', color: 'var(--chart-axis)' }]}
            table={{ columns: ['Expected return', 'Volatility', 'Sharpe'], rows: a.frontier.map((p) => [pct(p.expectedReturn), pct(p.volatility), num(p.sharpeRatio)]) }}
          >
            <FrontierChart
              frontier={a.frontier}
              assets={a.assetStatistics.map((s) => ({ symbol: nameOf(s.symbol), volatility: s.volatility, expectedReturn: s.expectedReturn }))}
              selected={ok ? { volatility: run.volatility!, expectedReturn: run.expectedReturn!, sharpeRatio: run.sharpeRatio } : undefined}
              references={a.references}
            />
          </ChartCard>
        </ResultSection>
      )}

      {a.correlationSymbols.length > 0 && (
        <ResultSection title="Correlation" collapsible summary={`${a.correlationSymbols.length} × ${a.correlationSymbols.length} daily returns`}>
          <ChartCard title="Correlation of daily returns" description={`Optimization universe, estimation window ${date(run.periodStart)} – ${date(run.periodEnd)}`}
            table={{ columns: ['', ...a.correlationSymbols.map(nameOf)], rows: a.correlation.map((r, i) => [nameOf(a.correlationSymbols[i]), ...r.map((v) => v.toFixed(3))]) }}>
            <CorrelationHeatmap symbols={a.correlationSymbols.map(nameOf)} matrix={a.correlation} />
          </ChartCard>
        </ResultSection>
      )}

      {ok && (
        <ResultSection title="Risk" collapsible summary={`${allocation.length} holding${allocation.length === 1 ? '' : 's'}`}>
          <ChartCard
            title="Risk contribution by holding"
            description="Weight vs share of portfolio variance: wᵢ(Σw)ᵢ / wᵀΣw"
            legend={[{ name: 'Weight', color: 'var(--series-1)' }, { name: 'Risk contribution', color: 'var(--series-2)' }]}
            table={{ columns: ['Company', 'Symbol', 'Weight', 'Risk contribution'], rows: allocation.map((x) => [nameOf(x.symbol), x.symbol, pct(x.weight), pct(x.riskContribution)]) }}
          >
            {/* Fixed height, scrolls with many holdings so the chart never pushes the page down. */}
            <div className="max-h-[22rem] overflow-y-auto" tabIndex={0} role="region" aria-label="Risk contribution by holding, scrollable">
              <RiskContributionChart labelWidth={150} items={allocation.map((x) => ({ symbol: nameOf(x.symbol), weight: x.weight, risk: x.riskContribution }))} />
            </div>
          </ChartCard>
        </ResultSection>
      )}

      {a.references.length > 0 && (
        <ResultSection title="In-sample figures" collapsible summary="in-sample – not a backtest">
          {a.inSample && (
            <Card>
              <CardContent className="space-y-2 pt-2">
                <p className="text-xs text-muted-foreground">
                  Constant weights applied to the estimation window {date(a.inSample.dates[0])} – {date(a.inSample.dates[a.inSample.dates.length - 1])}.
                  In-sample results are optimistic by construction – not a backtest or forecast. The out-of-sample curves are under Backtesting.
                </p>
                <table className="w-full text-sm tabular" aria-label="In-sample figures">
                  <thead><tr className="text-xs text-muted-foreground"><th className="py-1 text-left font-medium">Portfolio</th><th className="py-1 text-right font-medium">Total return</th><th className="py-1 text-right font-medium">Max drawdown</th></tr></thead>
                  <tbody>{inSample.map((s) => (
                    <tr key={s.name} className="border-t"><td className="py-1">{s.name}</td><td className="py-1 text-right">{s.total == null ? '–' : pct(s.total)}</td><td className="py-1 text-right">{s.maxDrawdown == null ? '–' : pct(s.maxDrawdown)}</td></tr>
                  ))}</tbody>
                </table>
              </CardContent>
            </Card>
          )}
        </ResultSection>
      )}

      {/* One reference box, last: what the numbers mean → how the run was computed → notes about its data. */}
      <StrategyInsights insights={interpretOptimization(run)} guideId={guideForObjective(run.objective)} sections={[
        { title: 'Inputs & methodology', content: (
          <div className="space-y-4">
            <p className="leading-relaxed text-muted-foreground">{run.methodology}</p>
            <dl className="grid grid-cols-1 gap-x-6 gap-y-2 sm:grid-cols-2">
              <Def k="Run ID" v={<code className="text-xs">{run.id}</code>} />
              <Def k="Prices" v={run.usesSimulatedData ? 'Simulated' : 'Stored daily closes'} />
              <Def k="Analysis currency" v={run.fxSource ? `${run.currency} – other currencies converted with the reference rate of each date` : `${run.currency} (no conversion needed)`} />
              <Def k="Estimation window" v={`${date(run.periodStart)} – ${date(run.periodEnd)} (${run.observations} daily returns)`} />
              <Def k="Data snapshot hash" v={<code className="text-xs">{run.dataSnapshotHash || '—'}</code>} />
              <Def k="Universe" v={run.symbols.map(nameOf).join(', ') || '—'} />
              <Def k="Covariance" v={`${run.settings.covarianceMethod}${run.settings.covarianceMethod === 'LedoitWolf' ? ` (shrinkage ${pct(a.covarianceShrinkage, 1)})` : ''}`} />
              <Def k="Weights" v={`min ${pct(run.settings.minWeight, 0)} · max ${pct(run.settings.maxWeight, 0)} · cash ${pct(run.settings.cashReserve, 1)}`} />
              <Def k="Holdings / min position" v={`${run.settings.maxHoldings ?? 'no limit'} / ${run.settings.minPositionWeight !== null ? pct(run.settings.minPositionWeight) : 'none'}`} />
              <Def k="Turnover limit" v={run.settings.maxTurnover !== null ? pct(run.settings.maxTurnover) : 'none'} />
              <Def k="Sector limits" v={rangeText(run.settings.sectorLimits, run.settings.sectorMinimums)} />
              <Def k="Market limits" v={rangeText(run.settings.countryLimits, run.settings.countryMinimums, (k) => countryNames[k] ?? k)} />
              <Def k="Currency limits" v={rangeText(run.settings.currencyLimits, run.settings.currencyMinimums)} />
              <Def k="Label limits" v={rangeText(run.settings.labelLimits, run.settings.labelMinimums)} />
              <Def k="Risk-free rate · benchmark" v={`${pct(run.settings.riskFreeRate)} · ${run.settings.benchmarkSymbol}`} />
              <Def k="Solver" v={`${run.solverCalls} QP solve(s), ${run.solverIterations} ADMM iterations, ${num(run.durationMs, 0)} ms`} />
            </dl>
          </div>
        ) },
        { title: 'Data notes', content: dataNotes.length ? <DataNotesList items={dataNotes} /> : null },
      ]} />
      {/* The way on (owner, 2026-12-04): Next opens Trade. */}
      {ok && !readOnly && <NextBar to={portfolioPath(run.portfolioId, `optimize/${run.id}/backtest`)} text="Backtest this optimization on past prices." />}
    </div>
  )
}

/**
 * A saved Math Optimization in Trace (owner, 2026-12-05, D-81): a read-only record of every step – Model Selection, Stock
 * Review, Mandate, Result and the backtests saved with it. Nothing is solved, validated, edited or backtested from here; a
 * new optimization starts under Optimizations.
 */
function RunRecord({ run }: { run: OptimizationRun }) {
  const s = run.settings
  const a = run.analytics
  const ok = run.status === 'Succeeded'
  const nameOf = useCompanyNames([...run.symbols, ...a.excludedForData, ...s.excludedSymbols, s.benchmarkSymbol], run.allocation)
  const bySymbol = new Map(run.allocation.map((x) => [x.symbol, x]))
  const excluded = new Set(a.excludedForData)
  const stocks = [...new Set([...run.symbols, ...a.excludedForData])].map((symbol) => ({
    symbol, name: nameOf(symbol), sector: bySymbol.get(symbol)?.sector ?? null, currency: bySymbol.get(symbol)?.currency ?? null,
    used: !excluded.has(symbol),
  }))
  const percent = (v: number | null) => (v === null ? 'none' : pct(v))
  return (
    <div className="space-y-6">
      <div className="space-y-3">
        <div className="flex flex-wrap items-center gap-2">
          <h2 className="text-lg font-semibold">{objectiveLabels[run.objective]}</h2>
          <Badge variant="secondary">Saved</Badge>
          {!ok && <Badge variant="destructive">{run.status}</Badge>}
          {run.usesSimulatedData && <DataBadge kind="simulated" />}
          <div className="ml-auto flex flex-wrap items-center gap-2">
            <Badge variant="outline">In {run.currency}{run.fxSource ? ' · FX converted' : ''}</Badge>
            <span className="text-xs text-muted-foreground tabular">{dateTime(run.createdAtUtc)}</span>
            <Button size="sm" variant="outline" render={<Link to={portfolioPath(run.portfolioId, 'optimize/trace')} />}>Back to Trace</Button>
          </div>
        </div>
        <Notice level="note" title="Saved record – read only">
          What was chosen in each step, the result and the backtests saved with it. To optimize again, start a new optimization under Optimizations.
        </Notice>
      </div>

      <ResultSection title="Model Selection">
        <dl className="grid grid-cols-1 gap-x-6 gap-y-2 text-sm sm:grid-cols-2 lg:grid-cols-3">
          <Def k="Method" v={objectiveLabels[s.objective]} />
          {s.targetReturn !== null && <Def k="Target expected return" v={pct(s.targetReturn)} />}
          {s.maxVolatility !== null && <Def k="Volatility limit" v={pct(s.maxVolatility)} />}
          <Def k="Covariance" v={`${s.covarianceMethod === 'LedoitWolf' ? 'Ledoit–Wolf' : 'Sample'}${s.covarianceMethod === 'LedoitWolf' ? ` (shrinkage ${pct(a.covarianceShrinkage, 1)})` : ''}`} />
          <Def k="Lookback period" v={lookbacks.find((l) => l.value === s.lookbackDays)?.label ?? `${s.lookbackDays} days`} />
          <Def k="Risk-free rate" v={pct(s.riskFreeRate)} />
          <Def k="Estimation window" v={`${date(run.periodStart)} – ${date(run.periodEnd)} (${run.observations} daily returns)`} />
        </dl>
      </ResultSection>

      <ResultSection title="Stock Review" collapsible
        summary={`${stocks.length} stocks${excluded.size ? ` · ${excluded.size} excluded for missing data` : ''}${s.excludedSymbols.length ? ` · ${s.excludedSymbols.length} left out by you` : ''}`}>
        <SearchableTable
          label="stocks of this optimization"
          caption="Stocks reviewed"
          rows={stocks}
          rowKey={(r) => r.symbol}
          initialSort={{ key: 'n', dir: 'asc' }}
          dense pageSize={25} maxRows={12}
          placeholder="Search company name, symbol or sector"
          matches={(r, q) => r.symbol.toLowerCase().includes(q) || r.name.toLowerCase().includes(q) || (r.sector ?? '').toLowerCase().includes(q)}
          columns={[
            { key: 'n', header: 'Company', sortValue: (r) => r.name, cell: (r) => <div><div className="font-semibold">{r.name}</div>{r.name !== r.symbol && <div className="text-xs text-muted-foreground">{r.symbol}</div>}</div> },
            { key: 'sec', header: 'Sector', sortValue: (r) => r.sector ?? '', cell: (r) => <span className="text-xs">{r.sector ?? '—'}</span> },
            { key: 'ccy', header: 'Trades in', sortValue: (r) => r.currency ?? '', cell: (r) => <span className="text-xs">{r.currency ?? '—'}</span> },
            { key: 'u', header: 'Used', sortValue: (r) => (r.used ? 1 : 0), cell: (r) => (r.used ? <span className="text-xs">Yes</span> : <span className="text-xs text-warn">Excluded – missing or too short price history</span>) },
          ]}
        />
        {s.excludedSymbols.length > 0 && (
          <p className="text-xs text-muted-foreground">Left out by you in Stock Review: {s.excludedSymbols.map(nameOf).join(', ')}.</p>
        )}
      </ResultSection>

      <ResultSection title="Mandate">
        <dl className="grid grid-cols-1 gap-x-6 gap-y-2 text-sm sm:grid-cols-2 lg:grid-cols-3">
          <Def k="Benchmark" v={nameOf(s.benchmarkSymbol)} />
          <Def k="Transaction cost · minimum fee" v={`${num(s.transactionCostBps, 0)} bps · ${money(s.minimumFee, run.currency)}`} />
          <Def k="Rebalancing" v={`${s.rebalanceFrequency}${s.rebalanceDriftThreshold > 0 ? ` · drift threshold ${pct(s.rebalanceDriftThreshold, 1)}` : ''}`} />
          <Def k="Weight per asset" v={`min ${pct(s.minWeight, 0)} · max ${pct(s.maxWeight, 0)}`} />
          <Def k="Max number of holdings" v={s.maxHoldings ?? 'no limit'} />
          <Def k="Min position size" v={percent(s.minPositionWeight)} />
          <Def k="Cash reserve" v={pct(s.cashReserve, 1)} />
          <Def k="Max turnover" v={percent(s.maxTurnover)} />
          <Def k="Fractional shares" v={s.allowFractionalShares ? 'Allowed' : 'Whole shares only'} />
          <Def k="Sector ranges" v={rangeText(s.sectorLimits, s.sectorMinimums)} />
          <Def k="Market ranges" v={rangeText(s.countryLimits, s.countryMinimums, (k) => countryNames[k] ?? k)} />
          <Def k="Currency ranges" v={rangeText(s.currencyLimits, s.currencyMinimums)} />
          <Def k="Label ranges" v={rangeText(s.labelLimits, s.labelMinimums)} />
        </dl>
      </ResultSection>

      <RunResults run={run} readOnly />

      {ok && (
        <ResultSection title="Backtesting">
          <BacktestStep portfolioId={run.portfolioId} strategy={`Mathematical:${run.id}`} readOnly />
        </ResultSection>
      )}
    </div>
  )
}

/** The title row of a run, the same on Result, Backtesting, Arena and Trade: method, data badges, currency, date, reality check, Edit mandate. */
function RunHeader({ run }: { run: OptimizationRun }) {
  const ok = run.status === 'Succeeded'
  return (
    <div className="flex flex-wrap items-center gap-2">
      {/* Like ML Optimization: the status only when it is not a success; currency and date on the right. */}
      <h2 className="text-lg font-semibold">{objectiveLabels[run.objective]}</h2>
      {!ok && <Badge variant="destructive">{run.status}</Badge>}
      {run.usesSimulatedData && <DataBadge kind="simulated" />}
      <div className="ml-auto flex flex-wrap items-center gap-2">
        <Badge variant="outline" title={run.fxSource ? `Prices in other currencies converted to ${run.currency} with the reference rate of each date` : `All prices in ${run.currency}`}>
          In {run.currency}{run.fxSource ? ' · FX converted' : ''}
        </Badge>
        <span className="text-xs text-muted-foreground tabular">{dateTime(run.createdAtUtc)}</span>
        {ok && (
          <Button size="sm" variant="outline" render={<Link to={`/reality-check/${run.id}`} />}>
            Portfolio reality check
          </Button>
        )}
        {/* Back to step 1 with this run's settings (D-75). */}
        <Button size="sm" variant="outline" render={<Link to={portfolioPath(run.portfolioId, `optimize?from=${run.id}&step=mandate`)} />}>Edit mandate</Button>
      </div>
    </div>
  )
}

/** Trade (D-84): choose a saved Math Optimization, then create its trade proposal (simulated; nothing is booked until confirmed). */
function MathTrade({ runs, preselect }: { runs: OptimizationRunSummary[]; preselect?: string }) {
  const { portfolio } = usePortfolioContext()
  const createProposal = useCreateProposal()
  // The user's choice, else the run the link came from.
  const [choice, setChoice] = useState<string | null>(null)
  return (
    <TradeForOptimization
      items={runs.map((r) => ({ id: r.id, label: `${objectiveLabels[r.objective]} · ${dateTime(r.createdAtUtc)}` }))}
      value={choice ?? preselect ?? null} onChange={setChoice}
      currency={portfolio?.baseCurrency ?? 'USD'}
      description="Translate the optimization's target weights into whole-share orders at the latest stored prices, after costs. Nothing is executed until you confirm."
      onCreate={(id) => createProposal.mutateAsync(id)} />
  )
}

/** Every stock of the universe with its weight – searchable and paged, since a universe can hold hundreds of stocks. */
function AllocationTable({ rows, currency }: { rows: Allocation[]; currency: string }) {
  const invested = rows.filter((r) => r.weight > 1e-6).length
  return (
    <SearchableTable
      label="stocks in the allocation"
      caption="Recommended allocation"
      rows={rows}
      rowKey={(r) => r.symbol}
      initialSort={{ key: 'w', dir: 'desc' }}
      dense pageSize={25} maxRows={12} fullScreen="Recommended allocation"
      fullScreenColumns={[{ key: 'watch', header: 'Watchlist', cell: (r) => <WatchToggle symbol={r.symbol} size="icon-xs" /> }]}
      placeholder="Search company name, symbol, sector or currency"
      matches={(r, q) => r.symbol.toLowerCase().includes(q) || (r.name ?? '').toLowerCase().includes(q) || (r.sector ?? '').toLowerCase().includes(q) || (r.currency ?? '').toLowerCase() === q}
      breakdown={`${rows.length.toLocaleString()} stocks in the universe · ${invested.toLocaleString()} with a weight · ${(rows.length - invested).toLocaleString()} at 0 %`}
      columns={[
        { key: 's', header: 'Company', sortValue: (r) => r.name ?? r.symbol, cell: (r) => <div><div className="font-semibold">{r.name ?? r.symbol}</div><div className="text-xs text-muted-foreground">{r.symbol}</div></div> },
        { key: 'sec', header: 'Sector', sortValue: (r) => r.sector, cell: (r) => <span className="text-xs">{r.sector ?? '—'}</span> },
        {
          key: 'ccy', header: 'Trades in', sortValue: (r) => r.currency ?? '',
          cell: (r) => <span className={r.currency && r.currency !== currency ? 'text-xs font-medium' : 'text-xs text-muted-foreground'} title={r.currency && r.currency !== currency ? `Returns converted from ${r.currency} to ${currency}` : undefined}>{r.currency ?? '—'}</span>,
        },
        { key: 'w', header: 'Weight', align: 'right', sortValue: (r) => r.weight, cell: (r) => <span className={r.weight > 1e-6 ? 'font-medium' : 'text-muted-foreground'}>{pct(r.weight)}</span> },
        { key: 'mu', header: `Exp. return (${currency})`, align: 'right', sortValue: (r) => r.expectedReturn, cell: (r) => pct(r.expectedReturn) },
        { key: 'vol', header: 'Volatility', align: 'right', sortValue: (r) => r.volatility, cell: (r) => pct(r.volatility) },
        { key: 'rc', header: 'Risk contrib.', align: 'right', sortValue: (r) => r.riskContribution, cell: (r) => pct(r.riskContribution) },
      ]}
    />
  )
}

function Def({ k, v }: { k: string; v: ReactNode }) {
  return (
    <div>
      <dt className="text-xs text-muted-foreground">{k}</dt>
      <dd className="mt-0.5">{v}</dd>
    </div>
  )
}
