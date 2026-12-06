import { describe, expect, it, vi } from 'vitest'
import { render, screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { BenchmarkSelect } from './benchmark-select'
import type { Benchmark } from '@/lib/types'

const bench = (b: Partial<Benchmark> & Pick<Benchmark, 'symbol' | 'assetType'>): Benchmark => ({
  name: null, currency: 'USD', country: 'US', tracks: null, benchmarkOf: [], isDefault: false, myPortfolios: 0, hasPrices: true, isEnabled: true, ...b,
})
const list: Benchmark[] = [
  bench({ symbol: '^GDAXI', name: 'DAX index (performance)', assetType: 'Index', currency: 'EUR', benchmarkOf: ['DAX 40'] }),
  bench({ symbol: '^DJI', name: 'Dow Jones Industrial Average', assetType: 'Index', hasPrices: false }),
  bench({ symbol: 'QQQ', name: 'Invesco QQQ Trust', assetType: 'Etf', tracks: 'NASDAQ-100' }),
  bench({ symbol: 'SPY', name: 'SPDR S&P 500 ETF Trust', assetType: 'Etf', tracks: 'S&P 500', benchmarkOf: ['S&P 500'], isDefault: true }),
]
vi.mock('@/lib/queries', () => ({ useBenchmarks: () => ({ data: list, isLoading: false }) }))

describe('BenchmarkSelect', () => {
  it('shows the chosen benchmark name first, then ticker and currency', () => {
    render(<BenchmarkSelect value="SPY" onChange={() => {}} />)
    expect(screen.getByRole('combobox', { name: 'Benchmark' })).toHaveTextContent('SPDR S&P 500 ETF Trust · SPY · USD')
  })

  it('lists indexes and ETFs in groups, searchable by what they track, and returns the ticker', async () => {
    const onChange = vi.fn()
    render(<BenchmarkSelect value="SPY" onChange={onChange} />)
    await userEvent.click(screen.getByRole('combobox', { name: 'Benchmark' }))
    expect(await screen.findByText('Market indexes')).toBeInTheDocument()
    expect(screen.getByText('ETFs')).toBeInTheDocument()
    expect(screen.getByText(/no prices yet/)).toBeInTheDocument()
    await userEvent.type(screen.getByPlaceholderText(/Search name, ticker/), 'nasdaq')
    expect(screen.queryByText('DAX index (performance) · ^GDAXI · EUR')).not.toBeInTheDocument()
    await userEvent.click(screen.getByText('Invesco QQQ Trust · QQQ · USD'))
    expect(onChange).toHaveBeenCalledWith('QQQ')
  })

  it('keeps a stored single stock visible and marked, so it can be replaced', async () => {
    render(<BenchmarkSelect value="AAPL" onChange={() => {}} />)
    expect(screen.getByRole('combobox', { name: 'Benchmark' })).toHaveTextContent('AAPL')
    await userEvent.click(screen.getByRole('combobox', { name: 'Benchmark' }))
    expect(await screen.findByText(/Not an index or ETF/)).toBeInTheDocument()
  })
})
