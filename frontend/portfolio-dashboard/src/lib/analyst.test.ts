import { describe, expect, it } from 'vitest'
import { ANALYST_HINT, actionLabel, consensusLabel, gradeChange, isEarlierMonth, monthLabel, noRatingChangesMessage, outlierChanges, ratingShares, targetOutlier } from './analyst'

describe('analyst labels (AMIR-59)', () => {
  it('words the source\'s codes without changing their meaning', () => {
    expect(consensusLabel('strong_buy')).toBe('Strong buy')
    expect(consensusLabel('underperform')).toBe('Underperform')
    expect(consensusLabel(null)).toBe('—')
    expect(actionLabel('up')).toBe('Upgrade')
    expect(actionLabel('init')).toBe('Initiated')
    expect(actionLabel('xyz')).toBe('xyz')
    expect(gradeChange({ fromGrade: 'Hold', toGrade: 'Buy' })).toBe('Hold → Buy')
    expect(gradeChange({ fromGrade: 'Buy', toGrade: 'Buy' })).toBe('Buy')
    expect(gradeChange({ fromGrade: null, toGrade: 'Hold' })).toBe('Hold')
    expect(monthLabel('2026-12-01')).toBe('December 2026')
    const today = new Date(Date.UTC(2026, 11, 2))
    expect(isEarlierMonth('2026-12-01', today)).toBe(false)
    expect(isEarlierMonth('2026-10-01', today)).toBe(true)
    expect(isEarlierMonth('2025-12-01', today)).toBe(true)
  })

  it('computes each level\'s share of the month\'s total', () => {
    const s = ratingShares({ month: '2026-12-01', strongBuy: 6, buy: 20, hold: 12, sell: 3, strongSell: 3, total: 44 })
    expect(s.buy).toBeCloseTo(20 / 44, 12)
    expect(Object.values(s).reduce((a, b) => a + b, 0)).toBeCloseTo(1, 12)
    expect(ratingShares({ month: '2026-12-01', strongBuy: 0, buy: 0, hold: 0, sell: 0, strongSell: 0, total: 0 }).hold).toBe(0)
  })

  it('says it is not a recommendation by Matrix', () => {
    expect(ANALYST_HINT).toMatch(/not a recommendation by Matrix/)
  })
})

describe('targetOutlier (AMIR-63)', () => {
  const targets = { mean: 421.98, median: 443.5, low: 128.11, high: 600, currency: 'USD' }
  const today = new Date(Date.UTC(2026, 11, 2))
  const change = (priceTarget: number | null, gradedAtUtc = '2026-12-01T12:00:00Z', currency: string | null = 'USD') => ({ priceTarget, gradedAtUtc, currency })

  it('marks recent targets below or above the consensus range, not those inside it', () => {
    expect(targetOutlier(change(24.86), targets, today)).toBe('below') // GLJ Research on TSLA
    expect(targetOutlier(change(650), targets, today)).toBe('above')
    expect(targetOutlier(change(430), targets, today)).toBeNull()
    expect(targetOutlier(change(128.11), targets, today)).toBeNull() // the range's own ends are inside
    expect(targetOutlier(change(600), targets, today)).toBeNull()
  })

  it('compares nothing older than twelve months, without a target or range, or in another currency', () => {
    expect(targetOutlier(change(24.86, '2025-11-01T12:00:00Z'), targets, today)).toBeNull()
    expect(targetOutlier(change(null), targets, today)).toBeNull()
    expect(targetOutlier(change(24.86), null, today)).toBeNull()
    expect(targetOutlier(change(24.86), { ...targets, low: null }, today)).toBeNull()
    expect(targetOutlier(change(24.86, undefined, 'EUR'), targets, today)).toBeNull()
  })
})

describe('outlierChanges (AMIR-63)', () => {
  const targets = { mean: 420, median: 440, low: 128.11, high: 600, currency: 'USD' }
  const today = new Date(Date.UTC(2026, 11, 2))
  const c = (firm: string, gradedAtUtc: string, priceTarget: number | null) => ({ firm, gradedAtUtc, priceTarget, currency: 'USD' })

  it("marks only each firm's latest target, not targets it has replaced since", () => {
    const glj = c('GLJ Research', '2026-12-01T12:00:00Z', 24.86)
    const gljOld = c('GLJ Research', '2026-03-12T12:00:00Z', 25.28)
    const ubsOld = c('UBS', '2026-02-01T12:00:00Z', 110) // below today's range, but replaced …
    const ubs = c('UBS', '2026-11-24T12:00:00Z', 430) // … by a target inside it
    const noTarget = c('Mizuho', '2026-11-30T12:00:00Z', null)
    const marked = outlierChanges([ubs, glj, gljOld, ubsOld, noTarget], targets, today)
    expect([...marked.entries()]).toEqual([[glj, 'below']])
  })
})

describe('noRatingChangesMessage (AMIR-64)', () => {
  it('says so explicitly for European listings', () => {
    expect(noRatingChangesMessage('ALV.DE')).toMatch(/^No rating changes from the source: .*European listings/)
    expect(noRatingChangesMessage('HSBA.L')).toMatch(/^No rating changes from the source/)
    expect(noRatingChangesMessage('NESN.SW')).toMatch(/^No rating changes from the source/)
  })
  it('keeps the general message elsewhere', () => {
    expect(noRatingChangesMessage('7203.T')).toBe('The source reports no rating changes for this listing.')
    expect(noRatingChangesMessage('AAPL')).toBe('The source reports no rating changes for this listing.')
  })
})
