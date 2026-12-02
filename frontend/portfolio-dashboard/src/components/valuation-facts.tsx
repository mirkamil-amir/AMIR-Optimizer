import { InfoTip } from '@/components/common'
import { date } from '@/lib/format'
import { financialValue, ROW_EXPLANATIONS } from '@/lib/financials'
import { useStockFinancials } from '@/lib/queries'

/**
 * The latest valuation figures of a stock (market cap, EV, P/E, forward P/E, P/B, P/S, EV/EBITDA) as items of the facts
 * list beside its price – the stock page's price card and the stock-detail panel's key facts (AMIR-60, owner 2026-12-02;
 * until then at the bottom of the Accounting panel). Goes inside a `<dl>` and uses its style (small grey label, value
 * below). Nothing is rendered until the company figures are available, nor for ETFs and indices.
 */
export function ValuationFacts({ symbol }: { symbol: string }) {
  const financials = useStockFinancials(symbol)
  // Only figures that belong to the stock currently shown.
  const f = financials.data?.symbol === symbol ? financials.data : undefined
  if (!f || f.status !== 'Available' || f.valuation.length === 0) return null
  const latest = f.valuation.map((v) => v.asOf ?? '').sort().at(-1)
  return (
    <>
      {f.valuation.map((v) => (
        <div key={v.key} title={v.asOf ? `As of ${date(v.asOf)}` : undefined}>
          <dt className="text-xs text-muted-foreground">
            {ROW_EXPLANATIONS[v.key] ? <InfoTip of={v.label}>{ROW_EXPLANATIONS[v.key]}</InfoTip> : v.label}
          </dt>
          <dd className="tabular">{financialValue(v.kind, v.value, v.currency)}</dd>
        </div>
      ))}
      <div className="col-span-full">
        <dt className="sr-only">Valuation source</dt>
        <dd className="text-xs text-muted-foreground">
          Valuation as published by the source{latest ? `, latest as of ${date(latest)}` : ''}; it can lag the latest price.
        </dd>
      </div>
    </>
  )
}
