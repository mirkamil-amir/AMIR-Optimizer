import { InfoTip } from '@/components/common'
import { date } from '@/lib/format'
import { financialValue, ROW_EXPLANATIONS } from '@/lib/financials'
import { useStockFinancials } from '@/lib/queries'
import { cn } from '@/lib/utils'

/**
 * The latest valuation figures of a stock (market cap, EV, P/E, forward P/E, P/B, P/S, EV/EBITDA) as their own line in
 * the price card of the stock page and in the stock-detail panel's key facts (AMIR-60, owner 2026-12-02; until then at
 * the bottom of the Accounting panel): a row below the other facts, labels a size larger than theirs, values bold.
 * Nothing is rendered until the company figures are available, nor for ETFs and indices.
 */
export function ValuationFacts({ symbol, className }: { symbol: string; className?: string }) {
  const financials = useStockFinancials(symbol)
  // Only figures that belong to the stock currently shown.
  const f = financials.data?.symbol === symbol ? financials.data : undefined
  if (!f || f.status !== 'Available' || f.valuation.length === 0) return null
  const latest = f.valuation.map((v) => v.asOf ?? '').sort().at(-1)
  return (
    <section aria-label="Valuation" className={cn('space-y-2 border-t pt-3', className)}>
      <dl className="flex flex-wrap gap-x-8 gap-y-3">
        {f.valuation.map((v) => (
          <div key={v.key} title={v.asOf ? `As of ${date(v.asOf)}` : undefined}>
            <dt className="text-sm text-muted-foreground">
              {ROW_EXPLANATIONS[v.key] ? <InfoTip of={v.label}>{ROW_EXPLANATIONS[v.key]}</InfoTip> : v.label}
            </dt>
            <dd className="text-lg font-semibold tabular">{financialValue(v.kind, v.value, v.currency)}</dd>
          </div>
        ))}
      </dl>
      <p className="text-xs text-muted-foreground">
        Valuation as published by the source{latest ? `, latest as of ${date(latest)}` : ''}; it can lag the latest price.
      </p>
    </section>
  )
}
