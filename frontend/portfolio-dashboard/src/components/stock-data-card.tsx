import { useId, useRef, useState, type KeyboardEvent, type ReactNode } from 'react'
import { ACCOUNTING_HINT, AccountingCard } from '@/components/accounting-card'
import { AnalystPanel } from '@/components/analyst-data'
import { Card } from '@/components/ui/card'
import { PRICE_HISTORY_HINT } from '@/components/watchlist'
import { ANALYST_HINT } from '@/lib/analyst'
import { cn } from '@/lib/utils'

export type StockDataTab = 'price' | 'accounting' | 'analyst'

const TABS: { key: StockDataTab; label: string; hint: string }[] = [
  { key: 'price', label: 'Price history', hint: PRICE_HISTORY_HINT },
  { key: 'accounting', label: 'Accounting', hint: ACCOUNTING_HINT },
  { key: 'analyst', label: 'Analyst data', hint: ANALYST_HINT },
]

/**
 * One card for a stock's price history, accounting figures and analyst data (AMIR-59, owner 2026-12-02; before: price
 * history and accounting side by side). A tab bar on top chooses the panel; each tab's hint is its tooltip and
 * description. Only the chosen panel is rendered, so the analyst data are asked for when their tab is opened. The choice
 * stays while stepping through stocks.
 */
export function StockDataCard({ symbol, priceHistory, tab: controlled, onTabChange }: {
  symbol: string
  /** The price-history panel (its chart, or the download prompt when no prices are stored), rendered with `bare`. */
  priceHistory: ReactNode
  /** Controlled tab, for a parent that remounts the card per stock (the stock-detail panel keeps it like the time range). */
  tab?: StockDataTab
  onTabChange?: (tab: StockDataTab) => void
}) {
  const [own, setOwn] = useState<StockDataTab>('price')
  const tab = controlled ?? own
  const setTab = (t: StockDataTab) => { setOwn(t); onTabChange?.(t) }
  const id = useId()
  const refs = useRef<(HTMLButtonElement | null)[]>([])

  const onKeyDown = (e: KeyboardEvent<HTMLButtonElement>, index: number) => {
    const next = e.key === 'ArrowRight' ? index + 1 : e.key === 'ArrowLeft' ? index - 1 : e.key === 'Home' ? 0 : e.key === 'End' ? TABS.length - 1 : null
    if (next === null) return
    e.preventDefault()
    const i = (next + TABS.length) % TABS.length
    setTab(TABS[i].key)
    refs.current[i]?.focus()
  }

  return (
    <Card className="gap-3 pt-2">
      <div role="tablist" aria-label={`Data of ${symbol}`} className="flex flex-wrap gap-1 border-b px-(--card-spacing)">
        {TABS.map((t, i) => (
          <button key={t.key} ref={(el) => { refs.current[i] = el }} id={`${id}-${t.key}-tab`} role="tab" type="button"
            aria-selected={tab === t.key} aria-controls={`${id}-${t.key}-panel`} tabIndex={tab === t.key ? 0 : -1}
            title={t.hint} aria-description={t.hint}
            onClick={() => setTab(t.key)} onKeyDown={(e) => onKeyDown(e, i)}
            className={cn('-mb-px border-b-2 px-3 py-2 text-sm text-muted-foreground hover:text-foreground',
              tab === t.key ? 'border-foreground font-medium text-foreground' : 'border-transparent')}>
            {t.label}
          </button>
        ))}
      </div>
      <div role="tabpanel" id={`${id}-${tab}-panel`} aria-labelledby={`${id}-${tab}-tab`} className="min-w-0">
        {tab === 'price' ? priceHistory
          : tab === 'accounting' ? <AccountingCard symbol={symbol} bare />
            : <div className="px-(--card-spacing)"><AnalystPanel symbol={symbol} /></div>}
      </div>
    </Card>
  )
}
