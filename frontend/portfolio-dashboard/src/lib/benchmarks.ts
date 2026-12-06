import type { Benchmark } from './types'

/**
 * Benchmarks (D-86): every index and ETF of the catalogue, never a single stock. Names come first, the ticker after
 * (D-81). The server enforces the rule; these helpers only label.
 */

/** "NASDAQ-100 index" – the name, or the ticker when the catalogue has none. */
export const benchmarkName = (b: Pick<Benchmark, 'symbol' | 'name'>) => b.name ?? b.symbol

/** What the instrument is used for: the markets it is the benchmark of, the default, and the user's own portfolios. */
export function usedFor(b: Benchmark): string {
  const parts: string[] = []
  if (b.benchmarkOf.length > 0) parts.push(`Benchmark of ${b.benchmarkOf.join(', ')}`)
  else parts.push(b.assetType === 'Index' ? 'Benchmark – no member list in Matrix' : 'Benchmark choice')
  if (b.isDefault) parts.push('default for new portfolios')
  if (b.myPortfolios > 0) parts.push(`used by ${b.myPortfolios} of your portfolios`)
  return parts.join(' · ')
}

/** The picker's groups, in order. */
export const BENCHMARK_GROUPS = [
  { type: 'Index', label: 'Market indexes' },
  { type: 'Etf', label: 'ETFs' },
] as const
