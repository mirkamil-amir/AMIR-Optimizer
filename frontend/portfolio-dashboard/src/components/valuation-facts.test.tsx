import { render, screen } from '@testing-library/react'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { TooltipProvider } from '@/components/ui/tooltip'
import type { StockFinancials } from '@/lib/types'
import { ValuationFacts } from './valuation-facts'

const financials = (symbol: string, status: StockFinancials['status'] = 'Available'): StockFinancials => ({
  symbol, status, annual: null, quarterly: null, usesFinancialMeasures: false, retrievedAtUtc: '2026-12-02T12:00:00Z', isSimulated: false, message: null,
  valuation: status !== 'Available' ? [] : [
    { key: 'MarketCap', label: 'Market cap', kind: 'amount', value: 2e10, currency: 'EUR', asOf: '2026-11-20' },
    { key: 'PeRatio', label: 'P/E', kind: 'multiple', value: 21.5, currency: null, asOf: '2026-11-21' },
  ],
})

let status: StockFinancials['status'] = 'Available'
const ok = (body: unknown) => new Response(JSON.stringify(body), { status: 200, headers: { 'Content-Type': 'application/json' } })
beforeEach(() => {
  status = 'Available'
  vi.stubGlobal('fetch', vi.fn((url: string) => Promise.resolve(ok(financials(decodeURIComponent(String(url).split('/stocks/')[1].split('/')[0]), status)))))
})
afterEach(() => vi.unstubAllGlobals())

function show() {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  return render(
    <QueryClientProvider client={client}><TooltipProvider>
      <dl aria-label="Facts"><div><dt>Price applies to</dt><dd>Dec 2, 2026</dd></div><ValuationFacts symbol="SAP.DE" /></dl>
    </TooltipProvider></QueryClientProvider>,
  )
}

describe('ValuationFacts (AMIR-60)', () => {
  it('adds the valuation figures to the facts beside the price, with their date', async () => {
    show()
    expect(await screen.findByText('€20B')).toBeInTheDocument()
    expect(screen.getByText('21.5×')).toBeInTheDocument()
    expect(screen.getByText('Market cap').closest('div[title]')).toHaveAttribute('title', 'As of Nov 20, 2026')
    expect(screen.getByText(/Valuation as published by the source, latest as of Nov 21, 2026/)).toBeInTheDocument()
  })

  it('adds nothing until the figures are available (or for ETFs and indices)', async () => {
    status = 'NotApplicable'
    show()
    await new Promise((r) => setTimeout(r, 50))
    expect(screen.queryByText(/Valuation as published/)).not.toBeInTheDocument()
    expect(screen.getByText('Price applies to')).toBeInTheDocument()
  })
})
