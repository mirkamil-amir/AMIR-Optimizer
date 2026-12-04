import type { Insight } from './interpretation'
import type { MlBacktest, MlExperiment } from './types'

/**
 * The steps under Solver's and Pattern's Optimizations sub-tab (D-79, D-80): Model Selection → Stock Review → Mandate →
 * Solve/Learn → Result → Backtesting → Save. Arena, Trade and Trace are sub-tabs beside Optimizations. Screens: Solver
 * `…/optimize` (model), `?step=stocks`, `?step=mandate` (Validate), `?step=solve`, `…/optimize/:runId` (result),
 * `…/:runId/backtest`, `…/:runId/save`; Pattern the same without a solve screen (Learn starts from its mandate). A result
 * and its backtests are held unsaved until Save (D-80). Each step shows only its state – In process, Done or Waiting
 * (owner, 2026-12-04) – and every state comes from stored data or the form.
 */
export type StepState = 'done' | 'current' | 'todo'

/** The only words a step shows (owner, 2026-12-04). */
export const STEP_STATE_TEXT: Record<StepState, string> = { done: 'Done', current: 'In process', todo: 'Waiting' }

export type StepId = 'model' | 'stocks' | 'mandate' | 'run' | 'result' | 'backtest' | 'save'

export interface WorkflowStep {
  id: StepId
  label: string
  state: StepState
  /** Where the step leads; none = not reachable yet. */
  to?: string
}

export type WorkflowKind = 'math' | 'ml'

const LABELS: Record<WorkflowKind, Record<StepId, string>> = {
  math: { model: 'Model Selection', stocks: 'Stock Review', mandate: 'Mandate', run: 'Solve', result: 'Result', backtest: 'Backtesting', save: 'Save' },
  ml: { model: 'Model Selection', stocks: 'Stock Review', mandate: 'Mandate', run: 'Learn', result: 'Result', backtest: 'Backtesting', save: 'Save' },
}

/** One screen per step; Pattern has no solve screen (Learn runs from its mandate screen). */
export type WorkflowScreen = 'model' | 'stocks' | 'mandate' | 'solve' | 'result' | 'backtest' | 'save'
export type SetupScreen = 'model' | 'stocks' | 'mandate'
const SETUP: SetupScreen[] = ['model', 'stocks', 'mandate']
export const isSetupScreen = (s: string | null | undefined): s is SetupScreen => SETUP.includes(s as SetupScreen)

export interface WorkflowInput {
  kind: WorkflowKind
  screen: WorkflowScreen
  /** Math: the mandate passed Validate (check and trial run) and nothing changed since, so Solve is open. */
  validated?: boolean
  /** Solve screen: a run is being solved now. */
  solving?: boolean
  /** The shown run's status (`Succeeded`, `Infeasible`, `Queued`, `Running`, …). */
  status?: string
  /** The shown run is saved (D-80); unsaved results are held in memory only. */
  saved?: boolean
  /** Route of each setup screen (keeps `?from=<run>`). */
  setupTo: (step: SetupScreen) => string
  solveTo?: string
  /** The shown run's result route; Backtesting appends `/backtest`, Save `/save`. */
  runTo?: string
}

export function workflowSteps(i: WorkflowInput): WorkflowStep[] {
  const label = LABELS[i.kind]
  const s = i.status ?? ''
  const ok = s === 'Succeeded'
  const running = s === 'Queued' || s === 'Running'
  const at = SETUP.indexOf(i.screen as SetupScreen)
  const onSetup = at >= 0
  const setup = SETUP.map((id, k): WorkflowStep => ({
    id, label: label[id], to: i.setupTo(id),
    state: !onSetup || k < at || (id === 'mandate' && i.screen === 'mandate' && i.validated) ? 'done' : k === at ? 'current' : 'todo',
  }))
  const step = (id: StepId, state: StepState, to?: string): WorkflowStep => ({ id, label: label[id], state, to })
  const backtestTo = ok && i.runTo ? `${i.runTo}/backtest` : undefined
  const saveTo = ok && i.runTo ? `${i.runTo}/save` : undefined
  const save = step('save', i.saved && ok ? 'done' : i.screen === 'save' ? 'current' : 'todo', saveTo)
  if (onSetup)
    return [...setup, step('run', 'todo', i.kind === 'math' && i.validated ? i.solveTo : undefined), step('result', 'todo'), step('backtest', 'todo'), step('save', 'todo')]
  if (i.screen === 'solve')
    return [...setup, step('run', ok ? 'done' : 'current'), step('result', 'todo', s && i.runTo ? i.runTo : undefined), step('backtest', 'todo', backtestTo), step('save', 'todo', saveTo)]
  if (i.screen === 'result')
    return [...setup, step('run', running ? 'current' : 'done'), step('result', running ? 'todo' : 'current'), step('backtest', 'todo', backtestTo), save]
  if (i.screen === 'backtest')
    return [...setup, step('run', 'done'), step('result', 'done', i.runTo), step('backtest', 'current'), save]
  return [...setup, step('run', 'done'), step('result', 'done', i.runTo), step('backtest', 'done', backtestTo), save]
}

/** How far the steps are, 0…1, for the bar that fills from left to right: done steps count whole, the one in process half. */
export function stepProgress(steps: WorkflowStep[]): number {
  if (steps.length === 0) return 0
  const done = steps.filter((s) => s.state === 'done').length
  return Math.min(1, (done + (steps.some((s) => s.state === 'current') ? 0.5 : 0)) / steps.length)
}

// ------------------------------------------------------------------ what would change

export type ChangeAction = 'New' | 'Increase' | 'Reduce' | 'Exit' | 'Keep'

export interface WeightChange {
  symbol: string
  name: string | null
  /** Today's weight in the portfolio; null when the holding has no value (no price or exchange rate). */
  current: number | null
  target: number
  change: number | null
  action: ChangeAction | null
}

/** Below this a weight difference is "Keep" (0.05 percentage points: smaller than one share in most portfolios). */
export const KEEP_BELOW = 0.0005

/**
 * Today's weights next to the result's target weights, per stock (held, targeted or both), largest change first. Weights
 * only – the trade proposal turns them into whole shares at stored prices with costs. `turnover` is one-way
 * (Σ|change| / 2, cash included through the totals), null when a held position could not be valued.
 */
export function weightChanges(
  holdings: { symbol: string; name: string | null; quantity: number; weight: number | null }[],
  target: { symbol: string; name: string | null; weight: number }[],
): { rows: WeightChange[]; turnover: number | null; unvalued: string[]; cashNow: number | null; cashTarget: number } {
  const held = holdings.filter((h) => h.quantity > 0)
  const bySymbol = new Map<string, WeightChange>()
  for (const h of held) bySymbol.set(h.symbol, { symbol: h.symbol, name: h.name, current: h.weight ?? null, target: 0, change: null, action: null })
  for (const t of target.filter((x) => x.weight > 1e-9)) {
    const row = bySymbol.get(t.symbol) ?? { symbol: t.symbol, name: t.name, current: 0, target: 0, change: null, action: null }
    bySymbol.set(t.symbol, { ...row, name: row.name ?? t.name, target: t.weight })
  }
  const unvalued = held.filter((h) => h.weight === null).map((h) => h.symbol)
  const rows = [...bySymbol.values()].map((r) => {
    if (r.current === null) return r
    const change = r.target - r.current
    const action: ChangeAction = Math.abs(change) < KEEP_BELOW ? 'Keep' : r.current === 0 ? 'New' : r.target === 0 ? 'Exit' : change > 0 ? 'Increase' : 'Reduce'
    return { ...r, change, action }
  })
  rows.sort((a, b) => Math.abs(b.change ?? Infinity) - Math.abs(a.change ?? Infinity) || a.symbol.localeCompare(b.symbol))
  const investedNow = held.reduce((s, h) => s + (h.weight ?? 0), 0)
  const investedTarget = target.reduce((s, t) => s + Math.max(0, t.weight), 0)
  const cashNow = unvalued.length ? null : 1 - investedNow
  const cashTarget = 1 - investedTarget
  const turnover = unvalued.length ? null
    : (rows.reduce((s, r) => s + Math.abs(r.change ?? 0), 0) + Math.abs(cashTarget - (cashNow ?? 0))) / 2
  return { rows, turnover, unvalued, cashNow, cashTarget }
}

// ------------------------------------------------------------------ model check (Pattern)

export interface ModelCheckItem {
  label: string
  value: string
  /** One plain sentence on what the number says – only what it supports. */
  reading: string
  kind: Insight['kind']
  /** good = supports using the model, weak = does not, none = no judgement. */
  tone: 'good' | 'weak' | 'none'
}

const f3 = (v: number) => v.toFixed(3)
const pc = (v: number) => `${v >= 0 ? '+' : ''}${(v * 100).toFixed(1)} %`

/**
 * The out-of-sample check of an ML Optimization, from stored test-period numbers only (same thresholds as
 * `interpretMlExperiment`: |t| ≥ 2 for the IC, the momentum-style baseline's IC, the walk-forward backtest against equal
 * weight). It states what the numbers show; it never says to use or trade the model.
 */
export function modelCheck(e: MlExperiment, backtest?: MlBacktest): ModelCheckItem[] {
  const r = e.results
  if (!r) return []
  const out: ModelCheckItem[] = []
  const rank = r.testMetrics.ranking
  if (rank.meanInformationCoefficient !== null) {
    const t = rank.informationCoefficientTStat
    const clear = t !== null && Math.abs(t) >= 2
    out.push({
      label: 'Ranking skill (test period)', value: `IC ${f3(rank.meanInformationCoefficient)}${t !== null ? ` · t ${t.toFixed(2)}` : ''}`, kind: 'estimate',
      tone: clear && rank.meanInformationCoefficient > 0 ? 'good' : 'weak',
      reading: clear ? (rank.meanInformationCoefficient > 0 ? 'Distinguishable from zero on this sample.' : 'Ranked worse than chance on this sample.') : 'Not distinguishable from zero – no evidence of ranking skill.',
    })
    const base = r.baselines.find((b) => b.ranking?.meanInformationCoefficient != null)
    const baseIc = base?.ranking?.meanInformationCoefficient
    if (base && baseIc != null) {
      const beat = rank.meanInformationCoefficient > baseIc
      out.push({ label: 'Against a simple rule', value: `${base.name}: IC ${f3(baseIc)}`, kind: 'fact', tone: beat ? 'good' : 'weak',
        reading: beat ? 'The model ranked better than this rule on the same dates.' : 'The model did not beat this rule on the same dates.' })
    }
  }
  const ml = backtest?.performance.find((x) => x.name.toLowerCase().startsWith('ml'))
  const eq = backtest?.performance.find((x) => x.name.toLowerCase().startsWith('equal'))
  if (ml && eq) {
    const beat = ml.totalReturn > eq.totalReturn
    out.push({ label: 'Walk-forward backtest', value: `${pc(ml.totalReturn)} vs equal weight ${pc(eq.totalReturn)}`, kind: 'fact', tone: beat ? 'good' : 'weak',
      reading: `${beat ? 'Ahead of' : 'Behind'} equal weight after costs over the test period – hypothetical, one sample.` })
  }
  if (e.summary.isExploratory)
    out.push({ label: 'Sample size', value: 'Exploratory', kind: 'caution', tone: 'weak', reading: 'Too few independent test periods for robust conclusions.' })
  return out
}

// ------------------------------------------------------------------ company names first

/**
 * Company name of a ticker, for chart labels (owner, 2026-12-04, D-77: always the company name before the ticker); the
 * ticker when the name is unknown. Tables keep the ticker beside the name.
 */
export function companyNames(rows: { symbol: string; name?: string | null }[]): (symbol: string) => string {
  const names = new Map(rows.filter((r) => r.name).map((r) => [r.symbol, r.name!]))
  return (symbol) => names.get(symbol) ?? symbol
}
