import { describe, expect, it } from 'vitest'
import { describeRoom, makeItFit, roomOf, type RangeGroup } from './group-limits'

const rules = { minWeight: 0, maxWeight: 35, invested: 99 }
// The owner's universe of 2026-12-03: 19 EUR, 16 USD, 7 GBP, 4 CHF stocks.
const currencies = (max?: number, min?: number): RangeGroup[] => [
  { key: 'EUR', name: 'EUR', stocks: 19, max, min },
  { key: 'USD', name: 'USD', stocks: 16, max, min },
  { key: 'GBP', name: 'GBP', stocks: 7, max, min },
  { key: 'CHF', name: 'CHF', stocks: 4, max, min },
]

describe('roomOf', () => {
  it('finds the owner\'s case: four currencies at 20 % hold 80 % of 99 %', () => {
    const r = roomOf(currencies(20), 0, rules)
    expect(r).toMatchObject({ high: 80, shortfall: 19, fits: false })
    expect(describeRoom(r, 'currencies')).toBe('The currencies can hold at most 80 % of the 99 % to invest – 19 points short.')
  })

  it('counts stocks outside the limited groups at their maximum weight', () => {
    // USD ≤ 40 %; the other 30 stocks can take 30 × 35 % (capped at 100 %).
    const groups = currencies().map((g) => (g.key === 'USD' ? { ...g, max: 40 } : g))
    expect(roomOf(groups, 0, rules)).toMatchObject({ high: 140, fits: true, limited: true })
  })

  it('limits a group to what its stocks can hold', () => {
    // One stock at most 35 %: a maximum of 80 % holds only 35 %; a minimum of 50 % cannot be met.
    const r = roomOf([{ key: 'X', name: 'Exotic', stocks: 1, min: 50, max: 80 }], 2, rules)
    expect(r.overfull).toEqual({ name: 'Exotic', min: 50, holds: 35 })
    expect(r.fits).toBe(false)
  })

  it('finds minimums above the invested share', () => {
    const r = roomOf(currencies(undefined, 30), 0, rules)
    expect(r).toMatchObject({ low: 120, excess: 21, fits: false })
  })

  it('applies the minimum weight per asset to every stock', () => {
    // 10 stocks at ≥ 5 % each = 50 % at least, even without group minimums.
    const r = roomOf([{ key: 'A', name: 'A', stocks: 4, max: 10 }], 6, { minWeight: 5, maxWeight: 35, invested: 99 })
    expect(r.low).toBe(50)
    expect(r.high).toBe(110)
  })
})

describe('makeItFit', () => {
  it('raises every maximum by the same points until the room reaches the invested share', () => {
    const fixed = makeItFit(currencies(20), 0, rules)
    expect(fixed.map((g) => g.max)).toEqual([25, 25, 25, 25])
    expect(roomOf(fixed, 0, rules).fits).toBe(true)
  })

  it('lowers every minimum by the same points when they add up to too much', () => {
    const fixed = makeItFit(currencies(undefined, 30), 0, rules)
    expect(fixed.map((g) => g.min)).toEqual([24, 24, 24, 24])
    expect(roomOf(fixed, 0, rules).fits).toBe(true)
  })

  it('brings a minimum down to what its group can hold', () => {
    const fixed = makeItFit([{ key: 'X', name: 'Exotic', stocks: 1, min: 50 }], 5, rules)
    expect(fixed[0].min).toBe(35)
  })

  it('leaves groups without a maximum alone and changes nothing that already fits', () => {
    const groups = currencies().map((g) => (g.key === 'USD' ? { ...g, max: 40 } : g))
    expect(makeItFit(groups, 0, rules)).toEqual(groups)
  })
})
