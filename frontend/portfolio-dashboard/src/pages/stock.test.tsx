import { render, screen } from '@testing-library/react'
import { createMemoryRouter, RouterProvider } from 'react-router'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import type { StockDetail, StockListItem } from '@/lib/types'
import { StockPage } from './stock'

// The page's own decisions are under test (AMIR-71); its data cards are stubbed so each shows up by name.
const detail = vi.hoisted(() => ({ current: null as unknown }))
vi.mock('@/lib/queries', () => ({
  useStock: () => ({ data: detail.current, error: null, refetch: () => {} }),
  useWatchlist: () => ({ data: { items: [] } }),
}))
vi.mock('@/lib/selection', () => ({ useSelection: () => ({ has: () => false, toggle: () => {} }) }))
vi.mock('@/lib/world-map', () => ({ useMapSignal: () => () => {} }))
vi.mock('@/components/stock-selection', () => ({ QuoteProvenance: () => null, RefreshQuoteButton: () => null }))
vi.mock('@/components/watchlist', () => ({
  ChangeText: () => null, WatchToggle: () => <button type="button">Watch</button>,
  PriceHistoryCard: () => <div>Price history card</div>,
}))
vi.mock('@/components/stock-data-card', () => ({ StockDataCard: () => <div>Stock data card</div> }))
vi.mock('@/components/stock-labels', () => ({ StockLabelsCard: () => <div>Stock labels</div> }))
vi.mock('@/components/company-overview', () => ({ CompanyOverview: () => <div>Company overview</div> }))
vi.mock('@/components/valuation-facts', () => ({ ValuationFacts: () => <div>Valuation facts</div> }))
vi.mock('@/components/news', () => ({ CompanyNews: () => <div>News</div> }))

function item(over: Partial<StockListItem>): StockDetail {
  const stock: StockListItem = {
    id: 1, symbol: 'AAPL', name: 'Apple', sector: 'Information Technology', industry: null, exchange: 'Nasdaq', country: 'US',
    indices: [], currency: 'USD', assetType: 'Equity', isTracked: true, observations: 500, firstDate: '2024-01-02', lastDate: '2026-12-04',
    quote: {
      symbol: 'AAPL', price: 100, currency: 'USD', kind: 'LastClose', priceDate: '2026-12-04', asOfUtc: null, previousClose: null,
      previousCloseDate: null, change: null, changePercent: null, provider: null, retrievedAtUtc: null, isSimulated: false, isStale: false,
      isCached: false, description: '',
    },
    tracks: null,
    ...over,
  }
  return { stock, metadataSource: null, metadataUpdatedAtUtc: null, hasAdjustedCloses: true, dataSource: 'Mock', isin: null, mic: null }
}

function renderPage(state?: unknown) {
  const router = createMemoryRouter([{ path: '/stocks/:symbol', element: <StockPage /> }, { path: '*', element: null }],
    { initialEntries: [{ pathname: '/stocks/X', state }] })
  render(<RouterProvider router={router} />)
}

describe('the instrument page by kind (AMIR-71)', () => {
  beforeEach(() => { detail.current = null })

  it('shows a stock with its company cards and selection', () => {
    detail.current = item({})
    renderPage()
    expect(screen.getByText('Stock data card')).toBeInTheDocument()
    expect(screen.getByText('Company overview')).toBeInTheDocument()
    expect(screen.getByRole('button', { name: 'Add to selection' })).toBeInTheDocument()
    expect(screen.getByRole('link', { name: 'Back to Radar' })).toBeInTheDocument()
  })

  it('shows an ETF with what it tracks and its price history, selectable, without company cards', () => {
    detail.current = item({ symbol: 'XLC', name: 'Communication Services Select Sector SPDR ETF', assetType: 'Etf', sector: null,
      tracks: 'S&P 500 Communication Services sector' })
    renderPage({ navFrom: '/market-data/etfs' })
    expect(screen.getAllByText(/S&P 500 Communication Services sector/).length).toBeGreaterThan(0)
    expect(screen.getByText('Price history card')).toBeInTheDocument()
    expect(screen.queryByText('Stock data card')).not.toBeInTheDocument()
    expect(screen.queryByText('Company overview')).not.toBeInTheDocument()
    expect(screen.getByRole('button', { name: 'Add to selection' })).toBeInTheDocument()
    expect(screen.getByRole('link', { name: 'Back to Atlas' })).toHaveAttribute('href', '/market-data/etfs')
  })

  it('shows an index in points, watchable but never selectable', () => {
    detail.current = item({ symbol: '^GDAXI', name: 'DAX', assetType: 'Index', sector: null, currency: 'EUR',
      tracks: 'DAX – the 40 largest companies on the Frankfurt Stock Exchange (dividends reinvested)' })
    renderPage({ navFrom: '/market-data/indexes' })
    expect(screen.getByText('100.00 points')).toBeInTheDocument()
    expect(screen.getByText(/not bought or added to a portfolio/)).toBeInTheDocument()
    expect(screen.getByRole('button', { name: 'Watch' })).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Add to selection' })).not.toBeInTheDocument()
    expect(screen.queryByText('ISIN')).not.toBeInTheDocument()
  })
})
