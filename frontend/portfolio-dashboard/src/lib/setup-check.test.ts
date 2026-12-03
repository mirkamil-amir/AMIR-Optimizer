import { describe, expect, it } from 'vitest'
import { fixUpdate } from './setup-check'

const fix = (target: string, value: number, group: string | null = null) => ({ target, group, value, label: '' })

describe('fixUpdate (AMIR-67)', () => {
  it('turns a setting fix into the form field in percent', () => {
    expect(fixUpdate(fix('MaxWeight', 0.0725), {})).toEqual({ field: 'maxWeight', value: 7.3 })
    expect(fixUpdate(fix('TargetReturn', 0.117), {})).toEqual({ field: 'targetReturn', value: 11.7 })
    expect(fixUpdate(fix('MaxHoldings', 12.4), {})).toEqual({ field: 'maxHoldings', value: 12 })
  })

  it('sets one end of a range and keeps the other groups', () => {
    const u = fixUpdate(fix('Min:Country', 0.29, 'US'), { countryMinimums: { US: 38, DE: 10 } })
    expect(u).toEqual({ field: 'countryMinimums', value: { US: 29, DE: 10 } })
    expect(fixUpdate(fix('Max:Currency', 0.38, 'USD'), {})).toEqual({ field: 'currencyLimits', value: { USD: 38 } })
    expect(fixUpdate(fix('Max:Sector', 0.3, 'Energy'), {})).toEqual({ field: 'sectorLimits', value: { Energy: 30 } })
    expect(fixUpdate(fix('Min:Size', 0.1, 'Large cap'), {})).toEqual({ field: 'labelMinimums', value: { 'Large cap': 10 } })
  })

  it('removes a limit when the fix moves it to the edge', () => {
    expect(fixUpdate(fix('Max:Currency', 1, 'USD'), { currencyLimits: { USD: 29, EUR: 40 } })).toEqual({ field: 'currencyLimits', value: { EUR: 40 } })
    expect(fixUpdate(fix('Min:Country', 0, 'US'), { countryMinimums: { US: 38 } })).toEqual({ field: 'countryMinimums', value: {} })
  })

  it('is no form change for FetchPrices or an unknown target', () => {
    expect(fixUpdate(fix('FetchPrices', 0, 'SAP.DE,SIE.DE'), {})).toBeNull()
    expect(fixUpdate(fix('Something', 0.1), {})).toBeNull()
    expect(fixUpdate(fix('Min:Country', 0.1), {})).toBeNull() // a range end needs its group
  })
})
