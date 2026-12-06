import { describe, expect, it } from 'vitest'
import { usedFor } from './benchmarks'
import type { Benchmark } from './types'

const b = (x: Partial<Benchmark>): Benchmark => ({
  symbol: 'X', name: null, assetType: 'Index', currency: 'USD', country: 'US', tracks: null, benchmarkOf: [], isDefault: false,
  myPortfolios: 0, hasPrices: true, isEnabled: true, ...x,
})

describe('usedFor', () => {
  it('names the markets, the default and the user\'s own portfolios', () => {
    expect(usedFor(b({ benchmarkOf: ['S&P 500'], isDefault: true, myPortfolios: 3, assetType: 'Etf' })))
      .toBe('Benchmark of S&P 500 · default for new portfolios · used by 3 of your portfolios')
    expect(usedFor(b({ benchmarkOf: ['DAX 40', 'DAX 30 (historical)'] }))).toBe('Benchmark of DAX 40, DAX 30 (historical)')
  })

  it('says when an index has no member list, and an ETF is a benchmark choice', () => {
    expect(usedFor(b({}))).toBe('Benchmark – no member list in Matrix')
    expect(usedFor(b({ assetType: 'Etf' }))).toBe('Benchmark choice')
  })
})
