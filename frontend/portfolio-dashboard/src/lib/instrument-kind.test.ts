import { describe, expect, it } from 'vitest'
import { isCompany, isInvestable, kindAndTracks, kindName } from './instrument-kind'

describe('instrument kinds (AMIR-71)', () => {
  it('names the kind and says what an ETF or index tracks', () => {
    expect(kindName('Etf')).toBe('ETF')
    expect(kindAndTracks({ assetType: 'Etf', tracks: 'S&P 500 Communication Services sector' })).toBe('ETF · S&P 500 Communication Services sector')
    expect(kindAndTracks({ assetType: 'Index', tracks: null })).toBe('Index')
    expect(kindAndTracks({ assetType: 'Equity', tracks: null })).toBeNull()
  })

  it('treats only stocks as companies and never an index as investable', () => {
    expect(isCompany('Equity')).toBe(true)
    expect(isCompany('Etf')).toBe(false)
    expect(isInvestable('Etf')).toBe(true)
    expect(isInvestable('Index')).toBe(false)
  })
})
