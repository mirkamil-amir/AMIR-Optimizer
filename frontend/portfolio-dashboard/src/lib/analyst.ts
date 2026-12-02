import { countryOfSymbol, regionOf } from './markets'
import type { AnalystRatingChange, StockAnalyst } from './types'

/** The five rating levels in the source's order (1 = strong buy … 5 = strong sell). */
export const RATING_LEVELS = [
  { key: 'strongBuy', label: 'Strong buy' },
  { key: 'buy', label: 'Buy' },
  { key: 'hold', label: 'Hold' },
  { key: 'sell', label: 'Sell' },
  { key: 'strongSell', label: 'Strong sell' },
] as const

export type RatingLevel = (typeof RATING_LEVELS)[number]['key']

/** "strong_buy" → "Strong buy"; the source's own label of its average rating, unchanged in meaning. */
export function consensusLabel(key: string | null | undefined): string {
  if (!key) return '—'
  const words = key.replace(/_/g, ' ').trim()
  return words.charAt(0).toUpperCase() + words.slice(1)
}

const ACTIONS: Record<string, string> = {
  up: 'Upgrade',
  down: 'Downgrade',
  main: 'Maintained',
  init: 'Initiated',
  reit: 'Reiterated',
}

/** The source's action code as words ("up" → "Upgrade"); an unknown code is shown as given. */
export function actionLabel(action: string | null | undefined): string {
  if (!action) return '—'
  return ACTIONS[action] ?? action
}

/** "Hold → Buy", or just the new grade when there was none before. */
export function gradeChange(c: Pick<AnalystRatingChange, 'fromGrade' | 'toGrade'>): string {
  if (c.fromGrade && c.toGrade && c.fromGrade !== c.toGrade) return `${c.fromGrade} → ${c.toGrade}`
  return c.toGrade ?? c.fromGrade ?? '—'
}

/** "December 2026" for the first day of a month (ISO date). */
export function monthLabel(iso: string): string {
  const [y, m] = iso.split('-').map(Number)
  return new Date(Date.UTC(y, m - 1, 1)).toLocaleDateString('en-US', { month: 'long', year: 'numeric', timeZone: 'UTC' })
}

/** True when the ratings month is before the current calendar month (the latest month with ratings, AMIR-61). */
export function isEarlierMonth(iso: string, today: Date = new Date()): boolean {
  const [y, m] = iso.split('-').map(Number)
  return y * 12 + m < today.getUTCFullYear() * 12 + today.getUTCMonth() + 1
}

/** Share of each rating level in the month's total (0 when there are no ratings). */
export function ratingShares(r: NonNullable<StockAnalyst['ratings']>): Record<RatingLevel, number> {
  const total = r.total > 0 ? r.total : 0
  return Object.fromEntries(RATING_LEVELS.map((l) => [l.key, total ? r[l.key] / total : 0])) as Record<RatingLevel, number>
}

/** Explanation of the tab (its tooltip) and of every section; matches the server (AnalystService, YahooAnalystProvider). */
export const ANALYST_HINT =
  'Ratings, consensus and price targets of third-party analysts as published by the data source, refreshed daily – ' +
  'not a recommendation by Matrix and not investment advice. Matrix does not use them anywhere else.'

export const ANALYST_EXPLANATIONS = {
  ratings: 'How many analysts rate the stock at each level, as counted by the source. Only the latest month with ratings is shown, labelled with its month; when a month brings no ratings, the last ones stay.',
  consensus: 'The source\'s average of all ratings on a scale from 1 (strong buy) to 5 (strong sell), with its own label for that average.',
  targets: 'The share prices analysts give as their targets (usually for about twelve months ahead; the source does not say), in the listing\'s trading currency: average, median, lowest and highest.',
  changes: 'Upgrades, downgrades and other rating actions by named firms with their price targets, newest first. The source lists them mostly for US companies. A target of the last twelve months outside the source\'s current range of analyst targets is marked "below/above consensus range" – one firm\'s view as published, not a judgement.',
} as const

/** Rating changes older than this are not compared with today's consensus range (targets look about a year ahead). */
export const OUTLIER_WINDOW_DAYS = 365

export type TargetOutlier = 'below' | 'above'

/**
 * Whether a rating change's price target lies outside the source's current consensus range of targets (lowest to
 * highest, AMIR-63): a neutral marker of how far one firm's view sits from the others, never a judgement of who is right.
 * Only targets of the last {@link OUTLIER_WINDOW_DAYS} days in the same currency are compared; otherwise null.
 */
export function targetOutlier(
  c: Pick<AnalystRatingChange, 'priceTarget' | 'currency' | 'gradedAtUtc'>,
  targets: StockAnalyst['targets'],
  today: Date = new Date(),
): TargetOutlier | null {
  if (c.priceTarget === null || !targets || targets.low === null || targets.high === null) return null
  if (!c.currency || c.currency !== targets.currency) return null
  if (today.getTime() - new Date(c.gradedAtUtc).getTime() > OUTLIER_WINDOW_DAYS * 86_400_000) return null
  if (c.priceTarget < targets.low) return 'below'
  if (c.priceTarget > targets.high) return 'above'
  return null
}

/**
 * The rating changes to mark: each firm's latest price target only (a firm's earlier, replaced targets are not its
 * view any more), when {@link targetOutlier} places it outside the range. On 2026-12-02 this marked 698 of 8,184 firms'
 * standing targets (286 companies) instead of 4,303 of 24,990 targets when every change of the year was compared.
 */
export function outlierChanges<C extends Pick<AnalystRatingChange, 'firm' | 'priceTarget' | 'currency' | 'gradedAtUtc'>>(
  changes: C[],
  targets: StockAnalyst['targets'],
  today: Date = new Date(),
): Map<C, TargetOutlier> {
  const latest = new Map<string, C>()
  for (const c of changes) {
    if (c.priceTarget === null) continue
    const seen = latest.get(c.firm)
    if (!seen || c.gradedAtUtc > seen.gradedAtUtc) latest.set(c.firm, c)
  }
  const result = new Map<C, TargetOutlier>()
  for (const c of latest.values()) {
    const o = targetOutlier(c, targets, today)
    if (o) result.set(c, o)
  }
  return result
}

export const OUTLIER_LABEL: Record<TargetOutlier, string> = {
  below: 'below consensus range',
  above: 'above consensus range',
}

/**
 * Why a listing shows no rating changes (AMIR-64, owner 2026-12-02): the source lists them almost only for US companies,
 * so European listings (e.g. Allianz, ALV.DE: none at all) say so explicitly.
 */
export function noRatingChangesMessage(symbol: string): string {
  const country = countryOfSymbol(symbol)
  return country && regionOf(country) === 'Europe'
    ? 'No rating changes from the source: it lists them almost only for US companies, hardly ever for European listings.'
    : 'The source reports no rating changes for this listing.'
}
