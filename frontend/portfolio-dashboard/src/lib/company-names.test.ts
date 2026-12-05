import { describe, expect, it } from 'vitest'
import { namesFrom, notesWithNames, withCompanyNames } from './company-names'

const names: Record<string, string> = { AAPL: 'Apple Inc.', T: 'AT&T Inc.', 'SAP.DE': 'SAP SE', A: 'Agilent Technologies', BRK: 'Berkshire' }
const nameOf = (s: string) => names[s] ?? s

describe('company names', () => {
  it('reads names from rows that carry them, case-insensitively by ticker', () => {
    const map = namesFrom([{ symbol: 'aapl', name: 'Apple Inc.' }, { symbol: 'XYZ', name: null }, { symbol: null, name: 'Nobody' }])
    expect(map.get('AAPL')).toBe('Apple Inc.')
    expect(map.has('XYZ')).toBe(false)
  })

  it('replaces whole tickers in a note, never parts of words or longer tickers', () => {
    expect(withCompanyNames('Excluded for missing history: AAPL, SAP.DE.', ['AAPL', 'SAP.DE'], nameOf)).toBe('Excluded for missing history: Apple Inc., SAP SE.')
    expect(withCompanyNames('AAPLX and BRK.B moved', ['AAPL', 'BRK'], nameOf)).toBe('AAPLX and BRK.B moved')
  })

  it('replaces a one-letter ticker only where it stands like a ticker', () => {
    expect(withCompanyNames('T: no price on 2026-12-01', ['T'], nameOf)).toBe('AT&T Inc.: no price on 2026-12-01')
    expect(withCompanyNames('A stock without prices was skipped (A)', ['A'], nameOf)).toBe('A stock without prices was skipped (Agilent Technologies)')
    expect(withCompanyNames('Held: AAPL, T', ['AAPL', 'T'], nameOf)).toBe('Held: Apple Inc., AT&T Inc.')
  })

  it('leaves notes without known names unchanged', () => {
    expect(notesWithNames(['XYZ has no rate'], ['XYZ'], nameOf)).toEqual(['XYZ has no rate'])
    expect(notesWithNames(undefined, ['AAPL'], nameOf)).toEqual([])
  })
})
