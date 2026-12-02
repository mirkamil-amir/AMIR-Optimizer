/**
 * The single navigation model of the application shell. Primary destinations form the top bar; the Optimizer
 * workspace's sections and the administration area form the left sidebar. Routes are defined in `main.tsx`; this file
 * only links to them. Visibility here is cosmetic – the API authorizes every request itself.
 */

export interface NavEntry {
  to: string
  label: string
  /** `to` matches only the exact path (needed for `/`); `match` prefixes still apply. */
  end?: boolean
  /** Further path prefixes that belong to this entry (e.g. detail pages reached from it); `*` matches one path segment. */
  match?: string[]
  /** The everyday name and what the page does, shown on hover/focus and given to screen readers as the description. */
  hint?: string
}

export interface NavSection { title: string; items: NavEntry[] }

export type PrimaryId = 'optimizer' | 'news' | 'watchlist' | 'market-data' | 'strategy-guide' | 'glossary' | 'settings'

export interface PrimaryEntry extends NavEntry { id: PrimaryId }

/**
 * Names of the Matrix's sections, shared by the sidebar and a portfolio's tab bar so one page has one name everywhere.
 * The names follow the brand; `hint` keeps the plain term (owner's choice, 2026-10-27).
 */
export const SECTION_NAMES = {
  view: { label: 'Lens', hint: 'Portfolios: all of your portfolios at a glance' },
  new: { label: 'Forge', hint: 'New portfolio: choose stocks and build a portfolio from them' },
  overview: { label: 'Core', hint: 'Overview: value, performance, holdings and positions of this portfolio' },
  math: { label: 'Solver', hint: 'Math Optimization: weights from a mean-variance optimizer' },
  ml: { label: 'Pattern', hint: 'ML Optimization: weights from a model that ranks stocks by patterns in past prices' },
  pilot: { label: 'Pilot', hint: 'Matrix Pilot: AI-managed experimental portfolio – an AI model manages this paper portfolio under your mandate' },
  history: { label: 'Trace', hint: 'History: every Math and ML Optimization run so far' },
  backtest: { label: 'Rewind', hint: 'Backtesting: replay an optimization on past prices' },
  comparison: { label: 'Arena', hint: 'Comparison: several optimizations side by side over the same period' },
  transactions: { label: 'Ledger', hint: 'Transactions: recorded bookings, proposals, executions, orders and cash' },
} as const

/**
 * Sub-tabs of a portfolio's Pilot tab (Matrix Pilot, docs/matrix-pilot.md, D-67), left to right, at
 * `/portfolios/:id/pilot/<path>`. Every portfolio's Matrix Pilot status is a column on Lens (no separate status page).
 */
export const PILOT_SECTIONS = [
  { path: 'performance', label: 'Performance', hint: 'The live record, its comparison with another portfolio and the scorecard of each decision' },
  { path: 'decisions', label: 'Decisions', hint: 'What the AI decided, its unconstrained idea, every step it took and the timeline of decisions' },
  { path: 'mandate', label: 'Mandate', hint: 'The limits the AI works within, their versions and the model connection' },
  { path: 'audit', label: 'Audit', hint: 'Every switch-on, kill switch, pause, resume, mandate change and decision outcome, with who caused it and why' },
] as const

export type PilotSectionPath = (typeof PILOT_SECTIONS)[number]['path']
/** The sub-tabs (each shows one portfolio). */
export type PilotPortfolioSection = PilotSectionPath

/** URL of a portfolio's Pilot sub-tab; without an id the current portfolio's (resolved by the page, like View). */
export function pilotPath(section: PilotSectionPath, portfolioId?: string): string {
  return portfolioId ? `/portfolios/${portfolioId}/pilot/${section}` : `/pilot/${section}`
}

/** Sections of the Optimizer workspace, shown in the left sidebar. */
export const optimizerSections: NavSection[] = [
  {
    title: 'Portfolios',
    items: [
      // The overview lists all of the user's portfolios; each portfolio's workspace (/portfolios/:id/…) belongs to it.
      { to: '/', ...SECTION_NAMES.view, end: true, match: ['/portfolios'] },
      { to: '/stocks', ...SECTION_NAMES.new },
    ],
  },
  {
    title: 'Optimize',
    items: [
      // Opens the optimizer of the most recently opened portfolio; inside a workspace its own optimizer is highlighted.
      { to: '/optimize', ...SECTION_NAMES.math, match: ['/portfolios/*/optimize'] },
      // Like Solver: the ML Optimization of the current portfolio (earlier /machine-learning URLs redirect).
      { to: '/ml-optimize', ...SECTION_NAMES.ml, match: ['/portfolios/*/ml-optimize', '/machine-learning'] },
      // Matrix Pilot of the current portfolio (D-67): the AI decides here, while Solver and Pattern only propose.
      { to: '/pilot', ...SECTION_NAMES.pilot, match: ['/portfolios/*/pilot', '/research'] },
      { to: '/history', ...SECTION_NAMES.history, match: ['/reality-check', '/portfolios/*/runs'] },
    ],
  },
  {
    title: 'Test & compare',
    items: [
      // All of the user's backtests and comparisons; a portfolio's own tabs (/portfolios/:id/backtest, …/comparison) belong here too.
      { to: '/backtest', ...SECTION_NAMES.backtest, match: ['/portfolios/*/backtest'] },
      { to: '/strategy-comparison', ...SECTION_NAMES.comparison, match: ['/portfolios/*/comparison'] },
    ],
  },
]

/** Administration stays in the sidebar, below the View sections, for administrators only. */
export const adminSection: NavSection = {
  title: 'Administration',
  items: [
    { to: '/admin', label: 'Admin overview', end: true },
    { to: '/admin/users', label: 'Users' },
    { to: '/admin/settings', label: 'Admin settings' },
  ],
}

const optimizerEntries = optimizerSections.flatMap((s) => s.items)

/** Top navigation, in this order (branded like the sidebar, D-47; Settings stays plain). Optimizer owns every route of its sidebar sections. */
export const primaryNav: PrimaryEntry[] = [
  {
    id: 'optimizer', to: '/', label: 'View', hint: 'Portfolio workspace: build, optimize, backtest and compare your portfolios', end: true,
    // Earlier portfolio-less URLs (/holdings, /trades, /analytics) redirect into a portfolio workspace.
    match: [...optimizerEntries.flatMap((e) => [...(e.end ? [] : [e.to]), ...(e.match ?? [])]), '/holdings', '/trades', '/analytics'],
  },
  { id: 'news', to: '/news', label: 'Wire', hint: 'Financial News: articles from news providers, linked to stocks by the providers\' own tags' },
  { id: 'watchlist', to: '/watchlist', label: 'Radar', hint: 'Watchlist: stocks you follow without holding them' },
  { id: 'market-data', to: '/market-data', label: 'Atlas', hint: 'Market Data: stocks, ETFs, indexes and exchange rates of 35 markets' },
  // Strategy pages (/learn/:strategyId) belong to the guide; the longer /learn/glossary wins for the glossary.
  { id: 'strategy-guide', to: '/learn', label: 'Codex', hint: 'Strategy Guide: how each optimization strategy and model works' },
  { id: 'glossary', to: '/learn/glossary', label: 'Lexicon', hint: 'Glossary: the terms used in the app, explained' },
  { id: 'settings', to: '/settings', label: 'Settings' },
]

/** Sidebar sections for the current user: View sections, plus Administration for administrators. */
export function sidebarSections(isAdministrator: boolean): NavSection[] {
  return isAdministrator ? [...optimizerSections, adminSection] : optimizerSections
}

/** Length of the longest prefix of `entry` that matches `pathname`, or -1. */
function matchLength(pathname: string, entry: NavEntry): number {
  const path = pathname.length > 1 ? pathname.replace(/\/+$/, '') : pathname
  if (path === entry.to) return entry.to.length
  let best = -1
  for (const prefix of [...(entry.end ? [] : [entry.to]), ...(entry.match ?? [])]) {
    if (prefixMatches(path, prefix) && prefix.length > best) best = prefix.length
  }
  return best
}

/** Whether `prefix` (segments, `*` = any one segment) is the start of `path` at a segment boundary. */
function prefixMatches(path: string, prefix: string): boolean {
  const p = path.split('/')
  const q = prefix.split('/')
  if (q.length > p.length) return false
  return q.every((seg, i) => seg === '*' ? p[i] !== '' : seg === p[i])
}

/** The entry that owns `pathname` (most specific match wins), or undefined. */
export function activeEntry<T extends NavEntry>(pathname: string, entries: T[]): T | undefined {
  let found: T | undefined
  let best = -1
  for (const entry of entries) {
    const n = matchLength(pathname, entry)
    if (n > best) { best = n; found = entry }
  }
  return found
}

/** The top-level area of `pathname`; undefined for the administration area and unknown paths. */
export function primaryForPath(pathname: string): PrimaryEntry | undefined {
  return activeEntry(pathname, primaryNav)
}

/** The highlighted sidebar entry for `pathname`. */
export function sidebarEntryForPath(pathname: string, isAdministrator: boolean): NavEntry | undefined {
  return activeEntry(pathname, sidebarSections(isAdministrator).flatMap((s) => s.items))
}

/** Router state of a link to a stock page: the path of the area it was opened from (AMIR-55). */
export interface NavOriginState { navFrom?: string }

const STOCK_PAGE = /^\/stocks\/[^/]+\/?$/

/**
 * The path whose area the top bar and sidebar highlight. A stock page is shared by several areas (Radar, Wire, Forge's
 * stock list, a portfolio), so it highlights the area it was opened from (`NavOriginState.navFrom`); opened directly
 * (typed or bookmarked, no state) it belongs to Forge's stock list, its address.
 */
export function navPath(pathname: string, state: unknown): string {
  const from = (state as NavOriginState | null | undefined)?.navFrom
  return STOCK_PAGE.test(pathname) && typeof from === 'string' && from.startsWith('/') && !STOCK_PAGE.test(from) ? from : pathname
}
