import { describe, expect, it } from 'vitest'
import { countriesOf, countryOfSymbol, regionOf, sectorAndIndices, unresolvedSymbols, venues } from './markets'

describe('markets', () => {
  it('finds the market of a symbol from its venue suffix or index symbol', () => {
    expect(countryOfSymbol('AAPL')).toBe('US')
    expect(countryOfSymbol('BRK-B')).toBe('US')
    expect(countryOfSymbol('SAP.DE')).toBe('DE')
    expect(countryOfSymbol('NOVN.SW')).toBe('CH')
    expect(countryOfSymbol('0005.HK')).toBe('HK')
    expect(countryOfSymbol('M&M.NS')).toBe('IN')
    expect(countryOfSymbol('rci-b.to')).toBe('CA')
    expect(countryOfSymbol('^HSI')).toBe('HK')
    expect(countryOfSymbol('FTSEMIB.MI')).toBe('IT')
    // The twenty markets added later, including symbols with digits, series letters and '&'.
    expect(countryOfSymbol('005930.KS')).toBe('KR')
    expect(countryOfSymbol('600519.SS')).toBe('CN')
    expect(countryOfSymbol('PETR4.SA')).toBe('BR')
    expect(countryOfSymbol('PE&OLES.MX')).toBe('MX')
    expect(countryOfSymbol('NPN.JO')).toBe('ZA')
    expect(countryOfSymbol('ALPHA.AT')).toBe('GR')
    expect(countryOfSymbol('R-LQ45X.JK')).toBe('ID')
    expect(countryOfSymbol('^J200.JO')).toBe('ZA')
    expect(countryOfSymbol('^BVSP')).toBe('BR')
    expect(countryOfSymbol('OSEBX.OL')).toBe('NO')
  })

  it('never guesses a market for an unknown venue or index', () => {
    expect(countryOfSymbol('ABC.XX')).toBeNull()
    expect(countryOfSymbol('^UNKNOWN')).toBeNull()
    expect(unresolvedSymbols.has('ABC.XX')).toBe(true)
    expect(countriesOf(['ABC.XX', 'SAP.DE', 'SAP.DE', 'MC.PA'])).toEqual(['DE', 'FR'])
  })

  it('lists distinct markets in venue order', () => {
    expect(countriesOf(['D05.SI', 'MSFT', 'AAPL', 'SAP.DE', 'BHP.AX'])).toEqual(['US', 'DE', 'AU', 'SG'])
    expect(countriesOf([])).toEqual([])
  })

  it('has one exchange city with valid coordinates per market', () => {
    expect(new Set(venues.map((v) => v.country)).size).toBe(venues.length)
    expect(venues).toHaveLength(45)
    for (const v of venues) {
      expect(v.lat).toBeGreaterThan(-58)
      expect(v.lat).toBeLessThan(84)
      expect(Math.abs(v.lon)).toBeLessThanOrEqual(180)
    }
  })

  it('knows the exchanges made ready in advance, and puts second exchanges in their country', () => {
    expect(countryOfSymbol('2330.TW')).toBe('TW')
    expect(countryOfSymbol('8299.TWO')).toBe('TW')
    expect(countryOfSymbol('247540.KQ')).toBe('KR')
    expect(countryOfSymbol('000858.SZ')).toBe('CN')
    expect(countryOfSymbol('RELIANCE.BO')).toBe('IN')
    expect(countryOfSymbol('2222.SR')).toBe('SA')
    expect(countryOfSymbol('CEZ.PR')).toBe('CZ')
    expect(countryOfSymbol('GGAL.BA')).toBe('AR')
    expect(countriesOf(['8299.TWO', '2330.TW'])).toEqual(['TW'])
    expect([regionOf('SA'), regionOf('CL'), regionOf('CZ'), regionOf('TW')]).toEqual(['Middle East & Africa', 'Americas', 'Europe', 'Asia-Pacific'])
  })

  it('places Borsa İstanbul and its indices in Türkiye, in the Europe region', () => {
    expect(countryOfSymbol('THYAO.IS')).toBe('TR')
    expect(countryOfSymbol('XU100.IS')).toBe('TR')
    expect(countryOfSymbol('XU030.IS')).toBe('TR')
    expect(regionOf('TR')).toBe('Europe')
  })
})

describe('sectorAndIndices', () => {
  const markets = [{ indices: [{ code: 'DAX40', name: 'DAX 40' }, { code: 'SX5E', name: 'Euro Stoxx 50' }] }]
  it('names the sector and every index, falls back to the code and to "Unclassified"', () => {
    expect(sectorAndIndices('Industrials', ['DAX40', 'SX5E'], markets)).toBe('Industrials · DAX 40, Euro Stoxx 50')
    expect(sectorAndIndices('Industrials', [], markets)).toBe('Industrials')
    expect(sectorAndIndices(null, ['NEW1'], markets)).toBe('Unclassified · NEW1')
  })
})
