import { describe, expect, it } from 'vitest'
import { STEP_STATE_TEXT, companyNames, modelCheck, stepProgress, weightChanges, workflowSteps } from './workflow'
import type { MlBacktest, MlExperiment } from './types'

const states = (s: ReturnType<typeof workflowSteps>) => s.map((x) => `${x.label}:${x.state}`)

describe('workflow steps (D-79, D-80)', () => {
  const setupTo = (s: string) => `/s?step=${s}`

  it('names seven steps and shows only In process, Done or Waiting', () => {
    const steps = workflowSteps({ kind: 'math', screen: 'model', setupTo })
    expect(states(steps)).toEqual(['Model Selection:current', 'Stock Review:todo', 'Mandate:todo', 'Solve:todo', 'Result:todo', 'Backtesting:todo', 'Save:todo'])
    expect(steps.map((s) => STEP_STATE_TEXT[s.state])).toEqual(['In process', 'Waiting', 'Waiting', 'Waiting', 'Waiting', 'Waiting', 'Waiting'])
    expect(workflowSteps({ kind: 'ml', screen: 'model', setupTo })[3].label).toBe('Learn')
    expect(steps.slice(0, 3).map((s) => s.to)).toEqual(['/s?step=model', '/s?step=stocks', '/s?step=mandate'])
  })

  it('the setup screens are done from left to right; Solve opens only after Validate', () => {
    const stocks = workflowSteps({ kind: 'math', screen: 'stocks', setupTo, solveTo: '/solve' })
    expect(states(stocks).slice(0, 3)).toEqual(['Model Selection:done', 'Stock Review:current', 'Mandate:todo'])
    expect(stocks[3].to).toBeUndefined()
    const validated = workflowSteps({ kind: 'math', screen: 'mandate', validated: true, setupTo, solveTo: '/solve' })
    expect(states(validated).slice(0, 4)).toEqual(['Model Selection:done', 'Stock Review:done', 'Mandate:done', 'Solve:todo'])
    expect(validated[3].to).toBe('/solve')
    // Pattern has no solve screen: Learn starts from the mandate.
    expect(workflowSteps({ kind: 'ml', screen: 'mandate', validated: true, setupTo, solveTo: '/solve' })[3].to).toBeUndefined()
  })

  it('solve screen: in process until stored, then Result opens the run', () => {
    const solving = workflowSteps({ kind: 'math', screen: 'solve', solving: true, setupTo })
    expect(states(solving).slice(3, 5)).toEqual(['Solve:current', 'Result:todo'])
    const solved = workflowSteps({ kind: 'math', screen: 'solve', status: 'Succeeded', setupTo, runTo: '/r/2' })
    expect(states(solved).slice(3, 5)).toEqual(['Solve:done', 'Result:todo'])
    expect(solved[4].to).toBe('/r/2')
    expect(solved[5].to).toBe('/r/2/backtest')
  })

  it('result and backtesting screens of a stored run', () => {
    const result = workflowSteps({ kind: 'math', screen: 'result', status: 'Succeeded', setupTo, runTo: '/r/1' })
    expect(states(result)).toEqual(['Model Selection:done', 'Stock Review:done', 'Mandate:done', 'Solve:done', 'Result:current', 'Backtesting:todo', 'Save:todo'])
    expect(result[5].to).toBe('/r/1/backtest')
    const infeasible = workflowSteps({ kind: 'math', screen: 'result', status: 'Infeasible', setupTo, runTo: '/r/1' })
    expect(infeasible[5].to).toBeUndefined()
    const backtest = workflowSteps({ kind: 'math', screen: 'backtest', status: 'Succeeded', setupTo, runTo: '/r/1' })
    expect(states(backtest).slice(4)).toEqual(['Result:done', 'Backtesting:current', 'Save:todo'])
    expect(backtest[4].to).toBe('/r/1')
    expect(backtest[6].to).toBe('/r/1/save')
  })

  it('Save (D-80): in process on its screen until the result is saved, then done everywhere', () => {
    const unsaved = workflowSteps({ kind: 'ml', screen: 'save', status: 'Succeeded', saved: false, setupTo, runTo: '/r/1' })
    expect(states(unsaved).slice(4)).toEqual(['Result:done', 'Backtesting:done', 'Save:current'])
    const saved = workflowSteps({ kind: 'ml', screen: 'save', status: 'Succeeded', saved: true, setupTo, runTo: '/r/1' })
    expect(states(saved).slice(6)).toEqual(['Save:done'])
    expect(stepProgress(saved)).toBe(1)
    expect(states(workflowSteps({ kind: 'math', screen: 'result', status: 'Succeeded', saved: true, setupTo, runTo: '/r/1' })).slice(6)).toEqual(['Save:done'])
    // A failed result cannot be saved: no link.
    expect(workflowSteps({ kind: 'math', screen: 'result', status: 'Infeasible', setupTo, runTo: '/r/1' })[6].to).toBeUndefined()
  })

  it('ML: learning is in process while the experiment runs', () => {
    const steps = workflowSteps({ kind: 'ml', screen: 'result', status: 'Running', setupTo })
    expect(states(steps).slice(3, 5)).toEqual(['Learn:current', 'Result:todo'])
  })

  it('the bar fills from left to right: done steps whole, the one in process half', () => {
    expect(stepProgress(workflowSteps({ kind: 'math', screen: 'model', setupTo }))).toBeCloseTo(0.5 / 7)
    expect(stepProgress(workflowSteps({ kind: 'math', screen: 'backtest', status: 'Succeeded', setupTo, runTo: '/r' }))).toBeCloseTo(5.5 / 7)
  })

  it('company names come first in charts, the ticker when the name is unknown', () => {
    const nameOf = companyNames([{ symbol: 'AAPL', name: 'Apple Inc.' }, { symbol: 'XYZ', name: null }])
    expect(nameOf('AAPL')).toBe('Apple Inc.')
    expect(nameOf('XYZ')).toBe('XYZ')
    expect(nameOf('MSFT')).toBe('MSFT')
  })
})

describe('what would change (D-75)', () => {
  const holdings = [
    { symbol: 'AAPL', name: 'Apple', quantity: 10, weight: 0.3 },
    { symbol: 'MSFT', name: 'Microsoft', quantity: 5, weight: 0.2 },
    { symbol: 'OLD', name: null, quantity: 0, weight: 0 }, // closed position: not held
  ]

  it('compares today with the target per stock, largest change first, with one-way turnover', () => {
    const r = weightChanges(holdings, [
      { symbol: 'AAPL', name: 'Apple', weight: 0.3 },
      { symbol: 'NVDA', name: 'Nvidia', weight: 0.4 },
      { symbol: 'MSFT', name: 'Microsoft', weight: 0.0 },
    ])
    expect(r.rows.map((x) => [x.symbol, x.action])).toEqual([['NVDA', 'New'], ['MSFT', 'Exit'], ['AAPL', 'Keep']])
    expect(r.cashNow).toBeCloseTo(0.5)
    expect(r.cashTarget).toBeCloseTo(0.3)
    // |+0.4| + |−0.2| + |0| + cash |−0.2| = 0.8 → one-way 0.4
    expect(r.turnover).toBeCloseTo(0.4)
  })

  it('names increases and reductions; a tiny difference is kept', () => {
    const r = weightChanges(holdings, [{ symbol: 'AAPL', name: 'Apple', weight: 0.35 }, { symbol: 'MSFT', name: 'Microsoft', weight: 0.1003 }])
    expect(Object.fromEntries(r.rows.map((x) => [x.symbol, x.action]))).toEqual({ AAPL: 'Increase', MSFT: 'Reduce' })
    const same = weightChanges(holdings, [{ symbol: 'AAPL', name: 'Apple', weight: 0.3002 }, { symbol: 'MSFT', name: 'Microsoft', weight: 0.2 }])
    expect(same.rows.every((x) => x.action === 'Keep')).toBe(true)
  })

  it('never guesses a holding without a value: no change, no turnover, no cash now', () => {
    const r = weightChanges([{ symbol: 'SAP.DE', name: 'SAP', quantity: 3, weight: null }], [{ symbol: 'SAP.DE', name: 'SAP', weight: 0.5 }])
    expect(r.rows[0]).toMatchObject({ current: null, change: null, action: null })
    expect(r.turnover).toBeNull()
    expect(r.cashNow).toBeNull()
    expect(r.unvalued).toEqual(['SAP.DE'])
  })
})

function experiment(ic: number | null, t: number | null, baseIc: number | null, exploratory = false): MlExperiment {
  return {
    summary: { isExploratory: exploratory },
    results: {
      testMetrics: { ranking: { meanInformationCoefficient: ic, informationCoefficientTStat: t } },
      baselines: baseIc === null ? [] : [{ name: 'Momentum 12-1', ranking: { meanInformationCoefficient: baseIc } }],
    },
  } as unknown as MlExperiment
}

const perf = (name: string, totalReturn: number) => ({ name, totalReturn })

describe('model check (D-75)', () => {
  it('calls a clear positive IC skill, and says when a simple rule did better', () => {
    const items = modelCheck(experiment(0.05, 2.4, 0.07))
    expect(items[0]).toMatchObject({ kind: 'estimate', tone: 'good', reading: 'Distinguishable from zero on this sample.' })
    expect(items[1]).toMatchObject({ kind: 'fact', tone: 'weak', reading: 'The model did not beat this rule on the same dates.' })
  })

  it('an IC with |t| < 2 is no evidence of skill', () => {
    expect(modelCheck(experiment(0.04, 1.1, null))[0]).toMatchObject({ tone: 'weak', reading: 'Not distinguishable from zero – no evidence of ranking skill.' })
  })

  it('compares the walk-forward backtest with equal weight and flags exploratory samples', () => {
    const bt = { performance: [perf('ML strategy', 0.12), perf('Equal weight', 0.15)] } as unknown as MlBacktest
    const items = modelCheck(experiment(0.02, 0.5, null, true), bt)
    expect(items.map((i) => i.label)).toEqual(['Ranking skill (test period)', 'Walk-forward backtest', 'Sample size'])
    expect(items[1]).toMatchObject({ value: '+12.0 % vs equal weight +15.0 %', tone: 'weak' })
    expect(items[2]).toMatchObject({ kind: 'caution', value: 'Exploratory' })
  })
})
