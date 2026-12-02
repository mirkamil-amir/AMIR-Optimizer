import { render, screen } from '@testing-library/react'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { TooltipProvider } from '@/components/ui/tooltip'
import { CompanyOverview } from './company-overview'

const ok = (body: unknown) => new Response(JSON.stringify(body), { status: 200, headers: { 'Content-Type': 'application/json' } })
const profile = (symbol: string, sourceName: string, sourceUrl: string, licence: string) => ({
  symbol, status: 'Available', description: `${symbol} engages in telecommunications and information technology.`, sourceName, sourceUrl,
  licence, language: 'en', retrievedAtUtc: '2026-12-02T12:00:00Z', isStale: false, isSimulated: false, message: null,
})
afterEach(() => vi.unstubAllGlobals())

function show(symbol: string, body: unknown) {
  vi.stubGlobal('fetch', vi.fn(() => Promise.resolve(ok(body))))
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  render(<QueryClientProvider client={client}><TooltipProvider><CompanyOverview symbol={symbol} /></TooltipProvider></QueryClientProvider>)
}

describe('CompanyOverview', () => {
  it('names and links a Yahoo Finance company profile (listings without an article, AMIR-62)', async () => {
    show('4IG.BD', profile('4IG.BD', 'Yahoo Finance', 'https://finance.yahoo.com/quote/4IG.BD/profile', '© Yahoo, personal non-commercial use'))
    expect(await screen.findByText(/4IG.BD engages in telecommunications/)).toBeInTheDocument()
    expect(screen.getByRole('link', { name: 'Yahoo Finance company profile' })).toHaveAttribute('href', 'https://finance.yahoo.com/quote/4IG.BD/profile')
    expect(screen.getByText('· © Yahoo, personal non-commercial use')).toBeInTheDocument()
  })

  it('keeps "article" for an encyclopedia source', async () => {
    show('SAP.DE', profile('SAP.DE', 'Wikipedia', 'https://en.wikipedia.org/wiki/SAP', 'CC BY-SA 4.0'))
    expect(await screen.findByRole('link', { name: 'Wikipedia article' })).toBeInTheDocument()
  })
})
