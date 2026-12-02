import { describe, expect, it } from 'vitest'
import { ANALYST_HINT, actionLabel, consensusLabel, gradeChange, isEarlierMonth, monthLabel, ratingShares } from './analyst'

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
