import { render, screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { TooltipProvider } from '@/components/ui/tooltip'
import type { StockAnalyst, StockFinancials } from '@/lib/types'
import { StockDataCard } from './stock-data-card'

const analyst = (symbol: string): StockAnalyst => ({
  symbol, status: 'Available', retrievedAtUtc: '2026-12-02T18:00:00Z', isSimulated: false, message: null,
  disclaimer: 'Opinions of third-party analysts as published by the data source – not a recommendation by Matrix and not investment advice.',
  ratings: { month: '2026-12-01', strongBuy: 6, buy: 20, hold: 12, sell: 3, strongSell: 3, total: 44 },
  consensus: { mean: 2.15909, key: 'buy', analystCount: 38 },
  targets: { mean: 347.36, median: 350, low: 250, high: 425, currency: 'USD' },
  changes: [
    { gradedAtUtc: '2026-11-11T10:00:00Z', firm: 'China Renaissance', fromGrade: 'Hold', toGrade: 'Buy', action: 'up', priceTargetAction: 'Announces', priceTarget: 425, priorPriceTarget: null, currency: 'USD' },
    { gradedAtUtc: '2026-11-04T10:00:00Z', firm: 'Bernstein', fromGrade: 'Buy', toGrade: 'Buy', action: 'main', priceTargetAction: 'Raises', priceTarget: 380, priorPriceTarget: 370, currency: 'USD' },
    // A recent target far below the range: marked as outside the consensus range (AMIR-63; dated relative to today).
    { gradedAtUtc: new Date(Date.now() - 5 * 86_400_000).toISOString(), firm: 'GLJ Research', fromGrade: 'Sell', toGrade: 'Sell', action: 'reit', priceTargetAction: 'Maintains', priceTarget: 24.86, priorPriceTarget: 24.86, currency: 'USD' },
  ],
  totalChanges: 971,
})

const financials = (symbol: string): StockFinancials => ({
  symbol, status: 'Pending', annual: null, quarterly: null, valuation: [], usesFinancialMeasures: false,
  retrievedAtUtc: null, isSimulated: false, message: null,
})

const ok = (body: unknown) => new Response(JSON.stringify(body), { status: 200, headers: { 'Content-Type': 'application/json' } })
let requests: string[] = []

beforeEach(() => {
  requests = []
  vi.stubGlobal('fetch', vi.fn((url: string) => {
    const u = String(url)
    requests.push(u)
    const symbol = decodeURIComponent(u.split('/stocks/')[1].split('/')[0])
    return Promise.resolve(ok(u.includes('/analyst') ? analyst(symbol) : financials(symbol)))
  }))
})
afterEach(() => vi.unstubAllGlobals())

function show() {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  return render(
    <QueryClientProvider client={client}><TooltipProvider>
      <StockDataCard symbol="AAPL" priceHistory={<p>chart of AAPL</p>} />
    </TooltipProvider></QueryClientProvider>,
  )
}

describe('StockDataCard (AMIR-59)', () => {
  it('shows one panel at a time, price history first, and asks for analyst data only when their tab opens', async () => {
    show()
    const tabs = screen.getByRole('tablist', { name: 'Data of AAPL' })
    expect(within(tabs).getAllByRole('tab').map((t) => t.textContent)).toEqual(['Price history', 'Accounting', 'Analyst data'])
    expect(screen.getByRole('tab', { name: 'Price history' })).toHaveAttribute('aria-selected', 'true')
    expect(screen.getByText('chart of AAPL')).toBeInTheDocument()
    expect(requests.some((r) => r.includes('/analyst'))).toBe(false)

    await userEvent.click(screen.getByRole('tab', { name: 'Accounting' }))
    expect(screen.queryByText('chart of AAPL')).not.toBeInTheDocument()
    expect(await screen.findByText(/Company figures are being retrieved/)).toBeInTheDocument()
  })

  it('shows the latest ratings, consensus, price targets and rating changes with the disclaimer', async () => {
    show()
    await userEvent.click(screen.getByRole('tab', { name: 'Analyst data' }))
    expect(await screen.findByText(/not a recommendation by Matrix/)).toBeInTheDocument()

    const ratings = screen.getByRole('table', { name: /Analyst ratings, December 2026: 44 in total/ })
    expect(within(ratings).getByRole('rowheader', { name: 'Strong buy' }).closest('tr')).toHaveTextContent('6')
    expect(within(ratings).getByRole('rowheader', { name: 'Hold' }).closest('tr')).toHaveTextContent('12')

    const consensus = screen.getByRole('region', { name: 'Consensus' })
    expect(consensus).toHaveTextContent('Buy')
    expect(consensus).toHaveTextContent('2.16')
    expect(consensus).toHaveTextContent('38')
    const targets = screen.getByRole('region', { name: 'Price targets' })
    expect(targets).toHaveTextContent('$347.36')
    expect(targets).toHaveTextContent('$250.00')
    expect(targets).toHaveTextContent('$425.00')

    const changes = screen.getByRole('table', { name: 'Analyst rating changes' })
    expect(within(changes).getByText('China Renaissance').closest('tr')).toHaveTextContent('Upgrade')
    expect(within(changes).getByText('China Renaissance').closest('tr')).toHaveTextContent('Hold → Buy')
    expect(within(changes).getByText('Bernstein').closest('tr')).toHaveTextContent('$370.00 → $380.00')
    expect(screen.getByText(/Showing the 3 most recent of 971/)).toBeInTheDocument()
    // Only the target outside the source's range is marked, with the range on hover (AMIR-63).
    const tag = within(changes).getByText('below consensus range')
    expect(tag.closest('tr')).toHaveTextContent('GLJ Research')
    expect(tag).toHaveAttribute('title', expect.stringContaining('$250.00 – $425.00'))
    expect(within(changes).getAllByText(/consensus range/)).toHaveLength(1)
    expect(screen.getByText(/One firm has a latest price target \(of the last twelve months\) outside/)).toBeInTheDocument()
  })

  it('moves between tabs with the arrow keys', async () => {
    show()
    screen.getByRole('tab', { name: 'Price history' }).focus()
    await userEvent.keyboard('{ArrowRight}')
    expect(screen.getByRole('tab', { name: 'Accounting' })).toHaveAttribute('aria-selected', 'true')
    expect(screen.getByRole('tab', { name: 'Accounting' })).toHaveFocus()
    await userEvent.keyboard('{End}')
    expect(screen.getByRole('tab', { name: 'Analyst data' })).toHaveAttribute('aria-selected', 'true')
    await userEvent.keyboard('{ArrowRight}')
    expect(screen.getByRole('tab', { name: 'Price history' })).toHaveAttribute('aria-selected', 'true')
  })
})
