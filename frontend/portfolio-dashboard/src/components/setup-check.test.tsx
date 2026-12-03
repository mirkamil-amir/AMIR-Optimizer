import { fireEvent, render, screen } from '@testing-library/react'
import { describe, expect, it, vi } from 'vitest'
import type { OptimizationCheck } from '@/lib/types'
import { SetupCheckPanel } from './setup-check'

const check = (over: Partial<OptimizationCheck> = {}): OptimizationCheck => ({
  canRun: false,
  findings: [{
    severity: 'Blocked', area: 'Ranges',
    message: 'United States must hold at least 38 %, but its stocks are all in USD, which may hold at most 29 %.',
    fixes: [{ target: 'Min:Country', group: 'US', value: 0.29, label: 'United States at least 29 %' }],
  }],
  stocks: 12, usable: 11, excluded: ['NEWCO'], periodStart: '2025-12-01', periodEnd: '2026-12-01', observations: 251,
  currency: 'EUR', checkedAtUtc: '2026-12-03T19:30:00Z', ...over,
})

function show(props: Partial<Parameters<typeof SetupCheckPanel>[0]> = {}) {
  const onFix = vi.fn()
  const onCheck = vi.fn()
  render(<SetupCheckPanel check={check()} stale={false} checking={false} localProblems={[]} onCheck={onCheck} onFix={onFix} {...props} />)
  return { onFix, onCheck }
}

describe('SetupCheckPanel (AMIR-67)', () => {
  it('lists a blocked finding with its fix and applies the fix only when clicked', () => {
    const { onFix } = show()
    expect(screen.getByRole('status')).toHaveTextContent('Blocked')
    expect(screen.getByText(/11 of 12 stocks usable/)).toBeInTheDocument()
    expect(screen.getByText(/at least 38 %/)).toBeInTheDocument()
    expect(onFix).not.toHaveBeenCalled()
    fireEvent.click(screen.getByRole('button', { name: 'Apply: United States at least 29 %' }))
    expect(onFix).toHaveBeenCalledWith(expect.objectContaining({ target: 'Min:Country', group: 'US', value: 0.29 }))
  })

  it('says Ready when nothing is found, and hides an outdated result', () => {
    show({ check: check({ canRun: true, findings: [] }) })
    expect(screen.getByRole('status')).toHaveTextContent(/^Ready$/)
  })

  it('does not show findings of a check older than the form', () => {
    show({ stale: true })
    expect(screen.getByRole('status')).toHaveTextContent('Changed since the last check')
    expect(screen.queryByText(/at least 38 %/)).not.toBeInTheDocument()
  })

  it('shows the instant problems of the form as blocked, and offers a manual check', () => {
    const { onCheck } = show({ check: undefined, localProblems: ['Max weight per asset: Must not be below the minimum'] })
    expect(screen.getByRole('status')).toHaveTextContent('Blocked')
    expect(screen.getByText(/Must not be below the minimum/)).toBeInTheDocument()
    fireEvent.click(screen.getByRole('button', { name: 'Check setup' }))
    expect(onCheck).toHaveBeenCalled()
  })

  it('offers fetching prices as its own action, not as "Apply"', () => {
    show({ check: check({ canRun: true, findings: [{ severity: 'Warning', area: 'Data', message: '2 stock(s) have too little stored history', fixes: [{ target: 'FetchPrices', group: 'SAP.DE,SIE.DE', value: 0, label: 'Fetch prices for 2 stock(s)' }] }] }) })
    expect(screen.getByRole('status')).toHaveTextContent('Ready, with notes')
    expect(screen.getByRole('button', { name: 'Fetch prices for 2 stock(s)' })).toBeInTheDocument()
  })

  it('offers one Make it fit for every range at once, only when something can be fitted', () => {
    const onFit = vi.fn()
    const fixes = [
      { target: 'Min:Country', group: 'DE', value: 0.08, label: 'country DE at least 8 %' },
      { target: 'Min:Sector', group: 'Energy', value: 0.12, label: 'sector Energy at least 12 %' },
    ]
    const { rerender } = render(<SetupCheckPanel check={check({ findings: [{ severity: 'Blocked', area: 'Limits', message: 'These limits cannot all hold together.', fixes }] })}
      stale={false} checking={false} localProblems={[]} onCheck={vi.fn()} onFix={vi.fn()} onFit={onFit} />)
    fireEvent.click(screen.getByRole('button', { name: 'Make it fit' }))
    expect(onFit).toHaveBeenCalledTimes(1)
    expect(screen.queryByRole('button', { name: /^Apply all/ })).toBeNull()
    rerender(<SetupCheckPanel check={check({ canRun: true, findings: [] })} stale={false} checking={false} localProblems={[]} onCheck={vi.fn()} onFix={vi.fn()} />)
    expect(screen.queryByRole('button', { name: 'Make it fit' })).toBeNull()
  })
})
