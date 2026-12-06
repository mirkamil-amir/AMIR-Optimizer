import { act, render, screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { createMemoryRouter, Link, RouterProvider } from 'react-router'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { TooltipProvider } from '@/components/ui/tooltip'
import { SelectionProvider } from '@/lib/selection'
import { useStockLink } from '@/lib/stock-link'
import type { CurrentUser } from '@/lib/types'
import { AppShell } from './app-shell'

const auth = vi.hoisted(() => ({ current: { user: null as CurrentUser | null, isAdministrator: false, canUsePilot: false, logout: async () => {} } }))
vi.mock('@/lib/auth', () => ({ useAuth: () => auth.current }))
const ctx = vi.hoisted(() => ({ current: { portfolios: [] as { id: string; name: string; status: string }[], portfolioId: undefined as string | undefined } }))
vi.mock('@/lib/portfolio-context', () => ({
  usePortfolioContext: () => ({ ...ctx.current, select: () => {} }),
  portfolioPath: (id: string, section?: string) => (section ? `/portfolios/${id}/${section}` : `/portfolios/${id}`),
}))
const summary = vi.hoisted(() => ({ current: undefined as undefined | Record<string, unknown> }))
const pilotStatus = {
  available: true, provider: 'Mock', model: 'test-script', reason: null, isTestScript: true, tools: [], access: 'Administrators', retentionDays: 180,
  usage: { date: '2026-12-06', messages: 3, messageLimit: 100, tokens: 1000, tokenLimit: 2000000, estimatedCost: null, costCurrency: 'USD' },
}
vi.mock('@/lib/queries', () => ({
  useMarketSummary: () => ({ data: summary.current }),
  usePilotStatus: () => ({ data: pilotStatus }),
  usePilotConversations: () => ({ data: [], isLoading: false }),
  usePilotConversation: () => ({ data: undefined, isLoading: false, isError: false }),
  useSendPilotMessage: () => ({ mutate: vi.fn(), isPending: false, isError: false }),
  useDeletePilotConversation: () => ({ mutate: vi.fn(), isPending: false }),
}))
vi.mock('@/components/theme-controls', () => ({ ThemeQuickToggle: () => null }))

const user = (isAdministrator: boolean): CurrentUser => ({
  id: '1', email: 'u@example.test', displayName: 'U', status: 'Approved', roles: isAdministrator ? ['Administrator'] : ['User'],
  isAdministrator, createdAtUtc: '2026-01-01T00:00:00Z', credentialResetPending: false,
})

const PAGES = ['/portfolios/:id', '/portfolios/:id/optimize', '/', '/learn', '/learn/glossary', '/learn/:strategyId', '/news', '/watchlist', '/market-data', '/settings', '/stocks', '/stocks/:symbol', '/backtest', '/optimize', '/admin/settings']

function renderAt(path: string) {
  const router = createMemoryRouter(
    [{ element: <AppShell />, children: PAGES.map((p) => ({ path: p, element: <p>page {p}</p> })) }],
    { initialEntries: [path] },
  )
  render(<TooltipProvider><SelectionProvider><RouterProvider router={router} /></SelectionProvider></TooltipProvider>)
  return router
}

const primary = () => screen.getByRole('navigation', { name: 'Primary' })
const optimizerNav = () => screen.getAllByRole('navigation', { name: 'Core sections' })[0]
const link = (nav: HTMLElement, name: string) => within(nav).getByRole('link', { name })

describe('application shell navigation', () => {
  beforeEach(() => {
    auth.current = { user: user(false), isAdministrator: false, canUsePilot: false, logout: async () => {} }
  })

  it('shows the seven primary destinations in order and marks the current one', () => {
    renderAt('/')
    expect(within(primary()).getAllByRole('link').map((a) => a.textContent)).toEqual(
      ['Core', 'Wire', 'Radar', 'Atlas', 'Codex', 'Lexicon', 'Settings'],
    )
    expect(link(primary(), 'Core')).toHaveAttribute('aria-current', 'page')
    expect(link(optimizerNav(), 'Lens')).toHaveAttribute('aria-current', 'page')
  })

  it('marks Optimizer as the area of a child section and highlights that section', () => {
    renderAt('/stocks/AAPL')
    expect(link(primary(), 'Core')).toHaveAttribute('aria-current', 'true')
    expect(link(optimizerNav(), 'Forge')).toHaveAttribute('aria-current', 'page')
    expect(link(primary(), 'Radar')).not.toHaveAttribute('aria-current')
  })

  it('opens each primary destination, and back/forward keep the active item in step', async () => {
    const router = renderAt('/backtest')
    for (const [name, path] of [['Wire', '/news'], ['Radar', '/watchlist'], ['Atlas', '/market-data'], ['Codex', '/learn'], ['Lexicon', '/learn/glossary'], ['Settings', '/settings']]) {
      await userEvent.click(link(primary(), name))
      expect(screen.getByText(`page ${path}`)).toBeInTheDocument()
      expect(link(primary(), name)).toHaveAttribute('aria-current', 'page')
      expect(link(primary(), 'Core')).not.toHaveAttribute('aria-current')
      expect(within(optimizerNav()).queryByRole('link', { current: 'page' })).toBeNull()
    }
    await userEvent.click(link(primary(), 'Core'))
    expect(screen.getByText('page /')).toBeInTheDocument()

    await act(() => router.navigate(-1))
    expect(link(primary(), 'Settings')).toHaveAttribute('aria-current', 'page')
    await act(() => router.navigate(1))
    expect(link(primary(), 'Core')).toHaveAttribute('aria-current', 'page')
  })

  it('keeps the open Optimizer section when Optimizer is selected again', async () => {
    const router = renderAt('/backtest')
    await userEvent.click(link(primary(), 'Core'))
    expect(router.state.location.pathname).toBe('/backtest')
    expect(screen.getByText('page /backtest')).toBeInTheDocument()
  })

  it('marks the strategy guide as the area of a single strategy page', () => {
    renderAt('/learn/max-sharpe')
    expect(link(primary(), 'Codex')).toHaveAttribute('aria-current', 'true')
    expect(link(primary(), 'Lexicon')).not.toHaveAttribute('aria-current')
  })

  it('does not list the moved destinations in the sidebar', () => {
    renderAt('/')
    for (const name of [/Financial news/i, /Watchlist/i, /Market data/i, /Strategy guide/i, /Glossary/i, /^Settings$/i]) {
      expect(within(optimizerNav()).queryByRole('link', { name })).toBeNull()
    }
  })

  it('shows no administration area to regular users', () => {
    renderAt('/')
    expect(screen.queryByRole('navigation', { name: 'Administration' })).toBeNull()
    expect(screen.queryByRole('link', { name: 'Admin settings' })).toBeNull()
  })

  it('keeps Admin settings in the sidebar administration area for administrators, not in the top bar', () => {
    auth.current = { user: user(true), isAdministrator: true, canUsePilot: true, logout: async () => {} }
    renderAt('/admin/settings')
    const admin = screen.getAllByRole('navigation', { name: 'Administration' })[0]
    expect(link(admin, 'Admin settings')).toHaveAttribute('aria-current', 'page')
    expect(within(primary()).queryByRole('link', { name: /admin/i })).toBeNull()
    expect(within(primary()).queryByRole('link', { current: 'page' })).toBeNull()
    expect(within(primary()).queryByRole('link', { current: true })).toBeNull()
  })
})

describe('a stock page highlights the area it was opened from (AMIR-55)', () => {
  beforeEach(() => {
    auth.current = { user: user(false), isAdministrator: false, canUsePilot: false, logout: async () => {} }
  })

  function StockLinkPage({ label }: { label: string }) {
    const stockLink = useStockLink()
    return <Link {...stockLink('ALV.DE')}>{label}</Link>
  }

  it('Allianz opened from Radar: only Radar glows, not View or Forge – also after stepping to the next stock', async () => {
    const router = createMemoryRouter(
      [{
        element: <AppShell />,
        children: [
          { path: '/watchlist', element: <StockLinkPage label="Allianz" /> },
          { path: '/stocks/:symbol', element: <StockLinkPage label="Next stock" /> },
        ],
      }],
      { initialEntries: ['/watchlist'] },
    )
    render(<TooltipProvider><SelectionProvider><RouterProvider router={router} /></SelectionProvider></TooltipProvider>)
    await userEvent.click(screen.getByRole('link', { name: 'Allianz' }))
    expect(router.state.location.pathname).toBe('/stocks/ALV.DE')
    const check = () => {
      expect(link(primary(), 'Radar')).toHaveAttribute('aria-current', 'true')
      expect(link(primary(), 'Core')).not.toHaveAttribute('aria-current')
      expect(within(optimizerNav()).queryByRole('link', { current: 'page' })).toBeNull()
    }
    check()
    await userEvent.click(screen.getByRole('link', { name: 'Next stock' })) // the stock page's own links keep the origin
    check()
  })
})

describe('portfolios in the sidebar (D-74)', () => {
  beforeEach(() => {
    auth.current = { user: user(false), isAdministrator: false, canUsePilot: false, logout: async () => {} }
    ctx.current = {
      portfolios: [{ id: 'a', name: 'Growth', status: 'Active' }, { id: 'b', name: 'Income', status: 'Active' }, { id: 'z', name: 'Old', status: 'Archived' }],
      portfolioId: 'a',
    }
  })
  afterEach(() => { ctx.current = { portfolios: [], portfolioId: undefined } })

  const portfoliosNav = () => screen.getAllByRole('navigation', { name: 'Your portfolios' })[0]

  it('lists Lens with the active portfolios below it, then Forge – no Solver, Pattern, Trace, Rewind or Arena', () => {
    renderAt('/')
    expect(within(optimizerNav()).getAllByRole('link').map((a) => a.textContent)).toEqual(['Lens', 'Growth', 'Income', 'Forge'])
    expect(within(portfoliosNav()).getAllByRole('link').map((a) => a.textContent)).toEqual(['Growth', 'Income'])
  })

  it('inside a portfolio marks the portfolio, not Lens, and switching keeps the open section', async () => {
    const router = renderAt('/portfolios/b/optimize')
    expect(link(portfoliosNav(), 'Income')).toHaveAttribute('aria-current', 'page')
    for (const name of ['Lens', 'Forge']) expect(link(optimizerNav(), name)).not.toHaveAttribute('aria-current')
    expect(link(primary(), 'Core')).toHaveAttribute('aria-current', 'true')
    expect(link(portfoliosNav(), 'Growth')).toHaveAttribute('href', '/portfolios/a/optimize')
    await userEvent.click(link(portfoliosNav(), 'Growth'))
    expect(router.state.location.pathname).toBe('/portfolios/a/optimize')
  })

  it('shows an archived portfolio only while it is open', () => {
    renderAt('/portfolios/z')
    expect(within(portfoliosNav()).getAllByRole('link').map((a) => a.textContent)).toEqual(['Growth', 'Income', 'Oldarchived'])
  })
})

describe('market data status in the sidebar', () => {
  afterEach(() => { summary.current = undefined })

  it('counts stale and no-data instruments apart, with the words of Atlas', () => {
    auth.current = { ...auth.current, user: user(false), isAdministrator: false, canUsePilot: false }
    summary.current = { activeProvider: 'Yahoo', activeProviderIsSimulated: false, fresh: 2300, stale: 4, missing: 1, lastRetrievedAtUtc: null, syncRunning: false, stalePriceDays: 5 }
    renderAt('/')
    expect(screen.getByText('4 stale')).toBeInTheDocument()
    expect(screen.getByText('1 no data')).toBeInTheDocument()
    expect(screen.queryByText('5 stale')).not.toBeInTheDocument()
  })
})

describe('Matrix Pilot panel (D-88)', () => {
  afterEach(() => sessionStorage.clear())

  it('is offered to administrators only', () => {
    auth.current = { user: user(false), isAdministrator: false, canUsePilot: false, logout: async () => {} }
    renderAt('/')
    expect(screen.queryByRole('button', { name: 'Pilot' })).toBeNull()
  })

  it('opens beside the page, says it is a test script, and closes with Close or Escape', async () => {
    auth.current = { user: user(true), isAdministrator: true, canUsePilot: true, logout: async () => {} }
    renderAt('/')
    const button = screen.getByRole('button', { name: 'Pilot' })
    expect(button).toHaveAttribute('aria-expanded', 'false')
    await userEvent.click(button)
    const panel = screen.getByRole('complementary', { name: 'Matrix Pilot' })
    expect(within(panel).getByText(/Test script – not an AI/)).toBeInTheDocument()
    // Today's use against the daily limits (AMIR-77); no cost without configured prices.
    expect(await within(panel).findByText('Today (UTC): 3 of 100 messages · 0 % of the daily budget')).toBeInTheDocument()
    expect(within(panel).getByRole('button', { name: 'What is in my portfolios?' })).toBeEnabled()
    expect(within(panel).getByLabelText('Message to Pilot')).toBeInTheDocument()
    expect(screen.getByText('page /')).toBeInTheDocument() // the page stays
    await userEvent.click(within(panel).getByRole('button', { name: 'Close' }))
    expect(screen.queryByRole('complementary', { name: 'Matrix Pilot' })).toBeNull()
    await userEvent.click(screen.getByRole('button', { name: 'Pilot' }))
    await userEvent.keyboard('{Escape}')
    expect(screen.queryByRole('complementary', { name: 'Matrix Pilot' })).toBeNull()
  })
})
