import { render, screen } from '@testing-library/react'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { TooltipProvider } from '@/components/ui/tooltip'
import type { StockLabel, StockLabels } from '@/lib/types'
import { StockLabelsCard } from './stock-labels'

const dimension = (d: Partial<StockLabel>): StockLabel => ({
  dimension: 'Style', dimensionName: 'Style', method: 'Average percentile rank of value ratios.', label: null, definition: null,
  value: null, percentile: null, peerGroup: 'DE', peerCount: 40, explanation: '', asOf: '2026-11-28', isSimulated: false, ...d,
})

let body: StockLabels
const ok = (b: unknown) => new Response(JSON.stringify(b), { status: 200, headers: { 'Content-Type': 'application/json' } })
beforeEach(() => {
  body = {
    symbol: 'SAP.DE', status: 'Available', computedAtUtc: '2026-12-03T06:00:00Z', dimensions: [
      dimension({ label: 'Growth', definition: 'Among the most expensive 30 %.', explanation: 'Cheaper than 12 % of 40 stocks of the DE market.' }),
      dimension({ dimension: 'Size', dimensionName: 'Size', label: 'Large cap', explanation: 'Larger companies hold 0 %.' }),
      dimension({ dimension: 'Momentum', dimensionName: 'Momentum', explanation: '12-1 return 8 % is higher than that of 55 % of 40 stocks.' }),
    ],
  }
  vi.stubGlobal('fetch', vi.fn(() => Promise.resolve(ok(body))))
})
afterEach(() => vi.unstubAllGlobals())

function show() {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  return render(<QueryClientProvider client={client}><TooltipProvider><StockLabelsCard symbol="SAP.DE" /></TooltipProvider></QueryClientProvider>)
}

describe('StockLabelsCard (AMIR-65)', () => {
  it('lists the labels, then every dimension with the numbers behind it', async () => {
    show()
    const chips = await screen.findByLabelText('Labels of this stock')
    expect(chips).toHaveTextContent('Growth')
    expect(chips).toHaveTextContent('Large cap')
    expect(chips).not.toHaveTextContent('Momentum')
    expect(screen.getByText(/Cheaper than 12 % of 40 stocks of the DE market\. Data as of Nov 28, 2026\./)).toBeInTheDocument()
    // A dimension without a label says so and still explains why.
    expect(screen.getByText('No label')).toBeInTheDocument()
    expect(screen.getByText(/higher than that of 55 %/)).toBeInTheDocument()
    expect(screen.getByText(/not a forecast or a recommendation/)).toBeInTheDocument()
  })

  it('says when nothing is computed yet, and shows nothing for ETFs', async () => {
    body = { symbol: 'SAP.DE', status: 'NotComputed', computedAtUtc: null, dimensions: [] }
    show()
    expect(await screen.findByText(/Not computed yet/)).toBeInTheDocument()
  })

  it('renders nothing for an ETF', async () => {
    body = { symbol: 'SAP.DE', status: 'NotApplicable', computedAtUtc: null, dimensions: [] }
    const { container } = show()
    await new Promise((r) => setTimeout(r, 20))
    expect(container).toBeEmptyDOMElement()
  })
})
