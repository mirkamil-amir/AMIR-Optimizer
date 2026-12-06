import { render, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { MemoryRouter } from 'react-router'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import { PilotActionCard } from './pilot-action-card'
import type { PilotAction } from '@/lib/types'

const action = (over: Partial<PilotAction> = {}): PilotAction => ({
  id: 'a1', toolCallId: 'c1', kind: 'ExecuteTrades', title: 'Execute 1 simulated order(s) in “Growth”',
  details: {
    facts: [{ label: 'Buys', value: '1,000.00 USD' }],
    orders: [{ action: 'Buy', symbol: 'AAPL', company: 'Apple Inc.', quantity: 5, price: 200, priceCurrency: 'USD', priceDate: '2026-12-04', estimatedValue: 1000, estimatedCost: 1, valueCurrency: 'USD' }],
    note: 'Simulated paper trades, no real orders.',
  },
  confirmLabel: 'Execute simulated trades', status: 'Pending', resultText: null, openInApp: null, error: null,
  createdAtUtc: '2026-12-06T10:00:00Z', expiresAtUtc: '2026-12-07T10:00:00Z', decidedAtUtc: null, ...over,
})

const posted: string[] = []

beforeEach(() => {
  posted.length = 0
  vi.stubGlobal('ResizeObserver', class { observe() {} unobserve() {} disconnect() {} })
  vi.stubGlobal('fetch', vi.fn((url: string, init?: RequestInit) => {
    if (init?.method === 'POST') posted.push(String(url))
    const body = String(url).includes('/pilot/actions/')
      ? { id: 'conv', title: 't', createdAtUtc: '', updatedAtUtc: '', messages: [], actions: [action({ status: 'Done' })] }
      : {}
    return Promise.resolve(new Response(JSON.stringify(body), { status: 200, headers: { 'Content-Type': 'application/json' } }))
  }))
})

function renderCard(a: PilotAction) {
  const qc = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  return render(<QueryClientProvider client={qc}><MemoryRouter><PilotActionCard action={a} /></MemoryRouter></QueryClientProvider>)
}

describe('PilotActionCard', () => {
  it('shows what Matrix will do, with every order, and runs only on the owner’s click', async () => {
    renderCard(action())
    expect(screen.getByText('Waiting for your confirmation')).toBeInTheDocument()
    expect(screen.getByText('Apple Inc.')).toBeInTheDocument()
    expect(screen.getByText('Simulated paper trades, no real orders.')).toBeInTheDocument()
    expect(posted).toEqual([])

    await userEvent.click(screen.getByRole('button', { name: 'Execute simulated trades' }))
    await waitFor(() => expect(posted.some((u) => u.endsWith('/pilot/actions/a1/confirm'))).toBe(true))
  })

  it('declines without running', async () => {
    renderCard(action())
    await userEvent.click(screen.getByRole('button', { name: 'Decline' }))
    await waitFor(() => expect(posted.some((u) => u.endsWith('/pilot/actions/a1/decline'))).toBe(true))
    expect(posted.some((u) => u.endsWith('/confirm'))).toBe(false)
  })

  it('offers no buttons once decided, and links a done action into the app', () => {
    renderCard(action({ status: 'Done', resultText: 'Executed the simulated trades.', openInApp: '/portfolios/p1/transactions', decidedAtUtc: '2026-12-06T10:05:00Z' }))
    expect(screen.queryByRole('button', { name: 'Execute simulated trades' })).toBeNull()
    expect(screen.queryByRole('button', { name: 'Decline' })).toBeNull()
    expect(screen.getByRole('link', { name: 'Open in Matrix' })).toHaveAttribute('href', '/portfolios/p1/transactions')
  })

  it('cannot be confirmed while Pilot is still answering', () => {
    render(<QueryClientProvider client={new QueryClient()}><MemoryRouter><PilotActionCard action={action()} busy /></MemoryRouter></QueryClientProvider>)
    expect(screen.getByRole('button', { name: 'Execute simulated trades' })).toBeDisabled()
  })
})
