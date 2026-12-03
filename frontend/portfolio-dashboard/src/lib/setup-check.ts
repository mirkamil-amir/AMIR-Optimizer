import type { SetupFix } from './types'

/** Form fields a fix can change (the Math Optimization form works in percent). */
export type FixField =
  | 'maxWeight' | 'minWeight' | 'maxHoldings' | 'targetReturn' | 'maxVolatility' | 'riskFreeRate' | 'maxTurnover'
  | `${'sector' | 'country' | 'currency' | 'label'}${'Limits' | 'Minimums'}`

export type FixUpdate = { field: FixField; value: number | Record<string, number | undefined> }

const settingFields: Record<string, FixField> = {
  MaxWeight: 'maxWeight', MinWeight: 'minWeight', MaxHoldings: 'maxHoldings', TargetReturn: 'targetReturn',
  MaxVolatility: 'maxVolatility', RiskFreeRate: 'riskFreeRate', MaxTurnover: 'maxTurnover',
}

/** Percent with one decimal: 0.248 → 24.8. */
const percent = (fraction: number) => Math.round(fraction * 1000) / 10

/** The prefix of a kind's range fields: sectors, markets (Country), currencies, else a label dimension. */
const rangePrefix = (kind: string) => ({ sector: 'sector', country: 'country', currency: 'currency' } as const)[kind.toLowerCase() as 'sector'] ?? 'label'

/**
 * The form change a fix of the setup check stands for (AMIR-67), or null when it is not a form change (FetchPrices) or
 * unknown. A range end of 100 % (maximum) or 0 % (minimum) removes the limit. `ranges` are the form's current range records.
 */
export function fixUpdate(fix: SetupFix, ranges: Partial<Record<FixField, Record<string, number | undefined>>>): FixUpdate | null {
  const setting = settingFields[fix.target]
  if (setting) return { field: setting, value: setting === 'maxHoldings' ? Math.round(fix.value) : percent(fix.value) }
  const range = /^(Min|Max):(.+)$/.exec(fix.target)
  if (!range || !fix.group) return null
  const field = `${rangePrefix(range[2])}${range[1] === 'Min' ? 'Minimums' : 'Limits'}` as FixField
  const next = { ...(ranges[field] ?? {}) }
  const v = percent(fix.value)
  if ((range[1] === 'Max' && v >= 100) || (range[1] === 'Min' && v <= 0)) delete next[fix.group]
  else next[fix.group] = v
  return { field, value: next }
}
