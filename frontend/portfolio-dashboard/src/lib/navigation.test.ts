import { describe, expect, it } from 'vitest'
import {
  adminSection, crossPortfolioPages, navPath, optimizerSections, PILOT_SECTIONS, portfolioIdOfPath, portfolioSectionOfPath, sidebarName, sidebarPortfolios, pilotPath, primaryForPath, primaryNav, sidebarEntryForPath, sidebarSections,
} from './navigation'

const sidebarPaths = (admin: boolean) => sidebarSections(admin).flatMap((s) => s.items.map((i) => i.to))

describe('navigation model', () => {
  it('has exactly seven primary destinations in the required order (Pilot is a View section, D-67)', () => {
    expect(primaryNav.map((p) => p.label)).toEqual([
      'Core', 'Wire', 'Radar', 'Atlas', 'Codex', 'Lexicon', 'Settings',
    ])
    expect(primaryNav.map((p) => p.to)).toEqual(['/', '/news', '/watchlist', '/market-data', '/learn', '/learn/glossary', '/settings'])
  })

  it('does not repeat the moved destinations in the sidebar', () => {
    for (const admin of [false, true]) {
      for (const moved of ['/news', '/watchlist', '/market-data', '/learn', '/learn/glossary', '/settings']) expect(sidebarPaths(admin)).not.toContain(moved)
    }
  })

  it('keeps only Lens and Forge as fixed sidebar entries – portfolio sections are tabs (D-74)', () => {
    const optimizer = optimizerSections.flatMap((s) => s.items.map((i) => i.to))
    expect(optimizer).toEqual(['/', '/stocks'])
    // The lists across portfolios are linked from Lens instead.
    expect(crossPortfolioPages.map((e) => [e.label, e.to])).toEqual([['Trace', '/history'], ['Rewind', '/backtest'], ['Arena', '/strategy-comparison']])
    // Holdings, transactions and performance are sections of each portfolio's workspace, not global sidebar entries.
    expect(optimizerSections.flatMap((s) => s.items.map((i) => i.label))).toContain('Forge')
    expect(optimizerSections.flatMap((s) => s.items.map((i) => i.label))).not.toContain('Stock selection')
    expect(new Set(sidebarPaths(true)).size).toBe(sidebarPaths(true).length)
  })

  it('gives every branded top-bar area its plain name as hint and keeps Settings plain', () => {
    expect(primaryNav.map((p) => [p.label, p.hint?.split(':')[0]])).toEqual([
      ['Core', 'Portfolio workspace'], ['Wire', 'Financial News'], ['Radar', 'Watchlist'],
      ['Atlas', 'Market Data'], ['Codex', 'Strategy Guide'], ['Lexicon', 'Glossary'], ['Settings', undefined],
    ])
  })

  it('gives every branded Matrix entry its plain name as hint', () => {
    expect(optimizerSections.flatMap((s) => s.items.map((i) => [i.label, i.hint?.split(':')[0]]))).toEqual([
      ['Lens', 'Portfolios'], ['Forge', 'New portfolio'],
    ])
  })

  it('keeps Admin settings in the administration section, for administrators only', () => {
    expect(adminSection.items.map((i) => [i.label, i.to])).toEqual([
      ['Admin overview', '/admin'], ['Users', '/admin/users'], ['Admin settings', '/admin/settings'],
    ])
    expect(sidebarPaths(false).some((p) => p.startsWith('/admin'))).toBe(false)
    expect(sidebarSections(true).at(-1)).toBe(adminSection)
    expect(primaryNav.some((p) => p.to.startsWith('/admin'))).toBe(false)
  })

  it.each([
    ['/', 'optimizer'], ['/stocks', 'optimizer'], ['/stocks/AAPL', 'optimizer'], ['/optimize/12', 'optimizer'],
    ['/history', 'optimizer'], ['/reality-check/7', 'optimizer'], ['/machine-learning/3', 'optimizer'],
    ['/holdings', 'optimizer'], ['/portfolios/p1', 'optimizer'], ['/portfolios/p1/transactions', 'optimizer'], ['/pilot', 'optimizer'], ['/portfolios/p1/pilot/decisions', 'optimizer'], ['/news', 'news'],
    ['/watchlist', 'watchlist'], ['/market-data', 'market-data'], ['/market-data/currencies', 'market-data'], ['/learn', 'strategy-guide'], ['/learn/max-sharpe', 'strategy-guide'],
    ['/learn/glossary', 'glossary'], ['/settings', 'settings'], ['/settings/', 'settings'],
  ])('assigns %s to the %s area', (path, id) => {
    expect(primaryForPath(path)?.id).toBe(id)
  })

  it('assigns no primary area to the administration area or unknown paths', () => {
    for (const path of ['/admin', '/admin/settings', '/no-such-page', '/newsletter']) expect(primaryForPath(path)).toBeUndefined()
  })

  it.each([
    ['/', '/'], ['/stocks/MSFT', '/stocks'], ['/optimize/5', '/'], ['/reality-check/5', '/'], ['/backtest', '/'], ['/portfolios', '/'],
    ['/portfolios/p1', '/'], ['/portfolios/p1/holdings', '/'], ['/portfolios/p1/optimize', '/'], ['/portfolios/p1/optimize/r9', '/'],
    ['/portfoliosX', undefined],
    ['/learn', undefined], ['/learn/glossary', undefined], ['/news', undefined],
  ])('highlights the most specific sidebar entry for %s', (path, to) => {
    expect(sidebarEntryForPath(path, false)?.to).toBe(to)
  })

  it('highlights administration entries only for administrators', () => {
    expect(sidebarEntryForPath('/admin/settings', true)?.label).toBe('Admin settings')
    expect(sidebarEntryForPath('/admin', true)?.label).toBe('Admin overview')
    expect(sidebarEntryForPath('/admin/settings', false)).toBeUndefined()
  })
})

describe('Pilot in View (D-67)', () => {
  it('is a portfolio tab, not a sidebar entry; /pilot still belongs to View (D-74)', () => {
    expect(optimizerSections.flatMap((s) => s.items.map((i) => i.label))).not.toContain('Pilot')
    expect(primaryForPath('/pilot')?.id).toBe('optimizer')
    expect(portfolioIdOfPath('/portfolios/p1/pilot/audit')).toBe('p1')
  })

  it('has the sub-tabs Performance, Decisions, Mandate and Audit inside the portfolio', () => {
    expect(PILOT_SECTIONS.map((s) => s.label)).toEqual(['Performance', 'Decisions', 'Mandate', 'Audit'])
    expect(PILOT_SECTIONS.map((s) => pilotPath(s.path, 'p1'))).toEqual([
      '/portfolios/p1/pilot/performance', '/portfolios/p1/pilot/decisions', '/portfolios/p1/pilot/mandate', '/portfolios/p1/pilot/audit',
    ])
    // Without a portfolio in the URL the sub-tab opens the current portfolio (resolved by the page, like View).
    expect(pilotPath('decisions')).toBe('/pilot/decisions')
  })
})

describe('stock pages highlight the area they were opened from (AMIR-55)', () => {
  const from = (navFrom: string) => ({ navFrom })

  it('opened from Radar: only Radar is highlighted, no View sidebar entry', () => {
    const path = navPath('/stocks/ALV.DE', from('/watchlist'))
    expect(primaryForPath(path)?.label).toBe('Radar')
    expect(sidebarEntryForPath(path, false)).toBeUndefined()
  })

  it.each([
    ['/news', 'Wire', undefined], ['/stocks', 'Core', '/stocks'], ['/portfolios/p1/holdings', 'Core', '/'],
  ])('opened from %s: %s', (origin, primary, sidebar) => {
    const path = navPath('/stocks/MSFT', from(origin))
    expect(primaryForPath(path)?.label).toBe(primary)
    expect(sidebarEntryForPath(path, false)?.to).toBe(sidebar)
  })

  it('opened directly (no state) it stays with Forge\'s stock list', () => {
    expect(navPath('/stocks/MSFT', null)).toBe('/stocks/MSFT')
    expect(navPath('/stocks/MSFT', undefined)).toBe('/stocks/MSFT')
    expect(sidebarEntryForPath(navPath('/stocks/MSFT', null), false)?.label).toBe('Forge')
  })

  it('ignores the origin on other pages and invalid origins', () => {
    expect(navPath('/watchlist', from('/news'))).toBe('/watchlist')
    expect(navPath('/stocks', from('/news'))).toBe('/stocks')
    expect(navPath('/stocks/MSFT', from('https://example.test'))).toBe('/stocks/MSFT')
    expect(navPath('/stocks/MSFT', from('/stocks/AAPL'))).toBe('/stocks/MSFT')
    expect(navPath('/stocks/MSFT', { navFrom: 42 })).toBe('/stocks/MSFT')
  })
})

describe('portfolios in the sidebar (D-74)', () => {
  const p = (id: string, status = 'Active') => ({ id, status })

  it('finds the portfolio and its section in a workspace path', () => {
    expect(portfolioIdOfPath('/portfolios/p1/optimize/r9')).toBe('p1')
    expect(portfolioIdOfPath('/portfolios')).toBeUndefined()
    expect(portfolioIdOfPath('/backtest')).toBeUndefined()
    expect(portfolioSectionOfPath('/portfolios/p1/optimize/r9')).toBe('optimize')
    expect(portfolioSectionOfPath('/portfolios/p1')).toBe('')
  })

  it('lists active portfolios, the most recently opened first, and counts the rest', () => {
    const list = ['a', 'b', 'c', 'd', 'e', 'f', 'g', 'h'].map((id) => p(id))
    const { shown, more } = sidebarPortfolios(list, undefined, 'c', 6)
    expect(shown.map((x) => x.id)).toEqual(['c', 'a', 'b', 'd', 'e', 'f'])
    expect(more).toBe(2)
  })

  it('always shows the open portfolio, even when archived or beyond the limit', () => {
    const list = [p('a'), p('b'), p('c'), p('x', 'Archived')]
    expect(sidebarPortfolios(list, 'x', 'a', 2).shown.map((x) => x.id)).toEqual(['a', 'x'])
    expect(sidebarPortfolios(list, 'c', 'a', 2).shown.map((x) => x.id)).toEqual(['a', 'c'])
    // Archived portfolios that are not open are left to Lens.
    expect(sidebarPortfolios(list, undefined, undefined, 6).shown.map((x) => x.id)).toEqual(['a', 'b', 'c'])
  })
})

describe('portfolio names in the sidebar (owner, 2026-12-04)', () => {
  it('always starts with a capital letter, the rest as stored', () => {
    expect(sidebarName('tech growth')).toBe('Tech growth')
    expect(sidebarName('über Fonds')).toBe('Über Fonds')
    expect(sidebarName('  demo')).toBe('Demo')
    expect(sidebarName('ETF mix')).toBe('ETF mix')
    expect(sidebarName('')).toBe('')
  })
})
