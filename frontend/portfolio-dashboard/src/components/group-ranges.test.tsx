import { fireEvent, render, screen } from '@testing-library/react'
import { describe, expect, it, vi } from 'vitest'
import { GroupRanges } from './group-ranges'
import type { RangeGroup } from '@/lib/group-limits'

const rules = { minWeight: 0, maxWeight: 35, invested: 99 }
const currencies = (max?: number): RangeGroup[] => [
  { key: 'EUR', name: 'EUR', stocks: 19, max },
  { key: 'USD', name: 'USD', stocks: 16, max },
  { key: 'GBP', name: 'GBP', stocks: 7, max },
  { key: 'CHF', name: 'CHF', stocks: 4, max },
]

describe('GroupRanges', () => {
  it('shows a two-ended bar per group and says when the kind cannot hold the share to invest', () => {
    const onChange = vi.fn()
    render(<GroupRanges title="Currencies" noun="currencies" groups={currencies(20)} otherStocks={0} rules={rules} onChange={onChange} />)
    expect(screen.getByRole('slider', { name: 'USD minimum' })).toBeInTheDocument()
    expect(screen.getByRole('slider', { name: 'USD maximum' })).toHaveAttribute('aria-valuenow', '20')
    expect(screen.getByRole('status')).toHaveTextContent('The currencies can hold at most 80 % of the 99 % to invest – 19 points short.')
    // The page decides whether a section can be fitted (its own room, or its part of a clash): no button without onFit.
    expect(screen.queryByRole('button', { name: 'Make it fit' })).toBeNull()
    expect(onChange).not.toHaveBeenCalled()
  })

  it('shows the own Make it fit of a section when the page gives one', () => {
    const onFit = vi.fn()
    render(<GroupRanges title="Currencies" noun="currencies" groups={currencies(20)} otherStocks={0} rules={rules} onChange={vi.fn()} onFit={onFit} />)
    fireEvent.click(screen.getByRole('button', { name: 'Make it fit' }))
    expect(onFit).toHaveBeenCalledTimes(1)
  })

  it('moves one end with the keyboard and reports open ends as no limit', () => {
    const onChange = vi.fn()
    const onCommit = vi.fn()
    render(<GroupRanges title="Currencies" noun="currencies" groups={currencies()} otherStocks={0} rules={rules} onChange={onChange} onCommit={onCommit} />)
    expect(screen.getByRole('status')).toHaveTextContent('No limits.')
    expect(screen.queryByRole('button', { name: 'Make it fit' })).toBeNull()
    expect(screen.getAllByText('Any')).toHaveLength(4)
    fireEvent.keyDown(screen.getByRole('slider', { name: 'USD maximum' }), { key: 'ArrowLeft' })
    expect(onChange).toHaveBeenLastCalledWith(currencies().map((g) => (g.key === 'USD' ? { ...g, min: undefined, max: 99 } : g)))
    expect(onCommit).toHaveBeenCalled() // a key press is a release: the setup check starts
  })

  it('names a group whose minimum its stocks cannot hold', () => {
    render(<GroupRanges title="Markets" noun="markets" groups={[{ key: 'NL', name: 'Netherlands', stocks: 1, min: 50 }]} otherStocks={5} rules={rules} onChange={vi.fn()} />)
    expect(screen.getByRole('status')).toHaveTextContent('Netherlands needs at least 50 % but can hold at most 35 %.')
    expect(screen.getByText(/1 stock · up to 35 %/)).toBeInTheDocument()
  })
})
