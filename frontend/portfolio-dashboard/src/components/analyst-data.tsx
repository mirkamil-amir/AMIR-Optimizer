import { DataBadge, ErrorState, InfoTip } from '@/components/common'
import { SearchableTable, type Column } from '@/components/data-table'
import { Skeleton } from '@/components/ui/skeleton'
import {
  ANALYST_EXPLANATIONS, OUTLIER_LABEL, RATING_LEVELS, actionLabel, consensusLabel, gradeChange, isEarlierMonth, monthLabel,
  noRatingChangesMessage, ratingShares, outlierChanges, type TargetOutlier,
} from '@/lib/analyst'
import { date, money, num } from '@/lib/format'
import { useStockAnalyst } from '@/lib/queries'
import type { AnalystRatingChange, StockAnalyst } from '@/lib/types'
import { cn } from '@/lib/utils'

/**
 * Analyst data tab of the stock card (AMIR-59, D-70): the latest month's rating counts, the consensus, price targets and
 * rating changes, exactly as published by the source and refreshed daily. Third-party opinion – the disclaimer stays
 * visible above the figures; nothing here is computed by Matrix or used anywhere else.
 */
export function AnalystPanel({ symbol }: { symbol: string }) {
  const analyst = useStockAnalyst(symbol)
  // Only render data that belong to the stock currently shown.
  const a = analyst.data?.symbol === symbol ? analyst.data : undefined
  if (analyst.error) return <ErrorState error={analyst.error} onRetry={() => analyst.refetch()} />
  if (!a) {
    return (
      <div className="space-y-2" aria-busy="true" aria-label={`Loading the analyst data of ${symbol}`}>
        <Skeleton className="h-7 w-2/3" />
        <Skeleton className="h-40 w-full" />
      </div>
    )
  }
  if (a.status !== 'Available') return <Unavailable a={a} />
  return (
    <div className="space-y-4">
      <p className="text-xs text-muted-foreground">
        {a.disclaimer}
        {a.retrievedAtUtc && <> Retrieved {date(a.retrievedAtUtc)}.</>}
        {a.isSimulated && <> <DataBadge kind="simulated" /></>}
      </p>
      {a.message && <p className="text-xs text-warn">{a.message}</p>}
      <div className="grid gap-4 md:grid-cols-[minmax(0,1.2fr)_minmax(0,1fr)]">
        <Ratings a={a} />
        <div className="space-y-4">
          <Consensus a={a} />
          <Targets a={a} />
        </div>
      </div>
      <Changes a={a} />
    </div>
  )
}

function Heading({ label, tip }: { label: string; tip: string }) {
  return <h4 className="mb-2 text-xs font-medium text-muted-foreground"><InfoTip of={label}>{tip}</InfoTip></h4>
}

function Ratings({ a }: { a: StockAnalyst }) {
  const r = a.ratings
  if (!r) {
    return (
      <section aria-label="Ratings">
        <Heading label="Ratings" tip={ANALYST_EXPLANATIONS.ratings} />
        <p className="text-sm text-muted-foreground">The source reports no rating counts for this listing this month.</p>
      </section>
    )
  }
  const shares = ratingShares(r)
  return (
    <section aria-label="Ratings">
      <Heading label={`Ratings, ${monthLabel(r.month)}`} tip={ANALYST_EXPLANATIONS.ratings} />
      {isEarlierMonth(r.month) && (
        <p className="text-xs text-muted-foreground">The latest month with ratings; the source reports none since.</p>
      )}
      <table className="w-full text-sm">
        <caption className="sr-only">{`Analyst ratings, ${monthLabel(r.month)}: ${r.total} in total`}</caption>
        <tbody>
          {RATING_LEVELS.map((l) => (
            <tr key={l.key}>
              <th scope="row" className="w-24 py-1 pr-3 text-left font-normal whitespace-nowrap">{l.label}</th>
              <td className="py-1" aria-hidden>
                {/* One neutral colour: the bars show how many, not which level is better. */}
                <div className="h-2 rounded-full bg-muted">
                  <div className="h-2 rounded-full bg-foreground/55" style={{ width: `${shares[l.key] * 100}%` }} />
                </div>
              </td>
              <td className="w-10 py-1 pl-3 text-right tabular">{r[l.key]}</td>
            </tr>
          ))}
          <tr className="border-t">
            <th scope="row" className="py-1 pr-3 text-left font-normal text-muted-foreground">Total</th>
            <td />
            <td className="py-1 pl-3 text-right tabular text-muted-foreground">{r.total}</td>
          </tr>
        </tbody>
      </table>
    </section>
  )
}

function Consensus({ a }: { a: StockAnalyst }) {
  const c = a.consensus
  return (
    <section aria-label="Consensus">
      <Heading label="Consensus" tip={ANALYST_EXPLANATIONS.consensus} />
      {!c ? <p className="text-sm text-muted-foreground">No consensus reported.</p> : (
        <dl className="grid grid-cols-3 gap-x-4 text-sm">
          <Figure label="Label" value={consensusLabel(c.key)} />
          <Figure label="Average (1–5)" value={c.mean !== null ? num(c.mean, 2) : '—'} />
          <Figure label="Analysts" value={c.analystCount !== null ? String(c.analystCount) : '—'} />
        </dl>
      )}
    </section>
  )
}

function Targets({ a }: { a: StockAnalyst }) {
  const t = a.targets
  const m = (v: number | null | undefined) => (v === null || v === undefined || !t?.currency ? '—' : money(v, t.currency))
  return (
    <section aria-label="Price targets">
      <Heading label="Price targets" tip={ANALYST_EXPLANATIONS.targets} />
      {!t ? <p className="text-sm text-muted-foreground">No price targets reported.</p> : (
        <dl className="grid grid-cols-2 gap-x-4 gap-y-2 text-sm sm:grid-cols-4">
          <Figure label="Average" value={m(t.mean)} />
          <Figure label="Median" value={m(t.median)} />
          <Figure label="Lowest" value={m(t.low)} />
          <Figure label="Highest" value={m(t.high)} />
        </dl>
      )}
    </section>
  )
}

function Figure({ label, value }: { label: string; value: string }) {
  return (
    <div>
      <dt className="text-xs text-muted-foreground">{label}</dt>
      <dd className="tabular">{value}</dd>
    </div>
  )
}

/** Neutral marker for a price target outside the source's current consensus range (AMIR-63). */
function OutlierTag({ c, o, targets }: { c: AnalystRatingChange; o: TargetOutlier | undefined; targets: StockAnalyst['targets'] }) {
  if (!o || !targets || targets.low === null || targets.high === null || !c.currency) return null
  const range = `${money(targets.low, c.currency)} – ${money(targets.high, c.currency)}`
  return (
    <span className="ml-1.5 rounded border px-1 text-[11px] text-muted-foreground"
      title={`Outside the source's current range of analyst price targets (${range}). One firm's view, shown as published – not a judgement of who is right.`}>
      {OUTLIER_LABEL[o]}
    </span>
  )
}

function Changes({ a }: { a: StockAnalyst }) {
  const target = (v: number | null, c: AnalystRatingChange) => (v === null || !c.currency ? '—' : money(v, c.currency))
  const marked = outlierChanges(a.changes, a.targets) // each firm's latest target only
  const outliers = marked.size
  const columns: Column<AnalystRatingChange>[] = [
    { key: 'date', header: 'Date', sortValue: (c) => c.gradedAtUtc, cell: (c) => <span className="whitespace-nowrap">{date(c.gradedAtUtc)}</span> },
    { key: 'firm', header: 'Firm', sortValue: (c) => c.firm, cell: (c) => <span className="block max-w-48 truncate" title={c.firm}>{c.firm}</span> },
    { key: 'action', header: 'Action', sortValue: (c) => actionLabel(c.action), cell: (c) => actionLabel(c.action) },
    { key: 'rating', header: 'Rating', cell: (c) => <span className="whitespace-nowrap">{gradeChange(c)}</span> },
    {
      key: 'target', header: 'Price target', align: 'right', sortValue: (c) => c.priceTarget,
      cell: (c) => (
        <span className="whitespace-nowrap tabular" title={c.priceTargetAction ?? undefined}>
          {c.priorPriceTarget !== null && c.priorPriceTarget !== c.priceTarget && <span className="text-muted-foreground">{target(c.priorPriceTarget, c)} → </span>}
          {target(c.priceTarget, c)}
          <OutlierTag c={c} o={marked.get(c)} targets={a.targets} />
        </span>
      ),
    },
  ]
  return (
    <section aria-label="Rating changes" className="border-t pt-3">
      <Heading label="Rating changes" tip={ANALYST_EXPLANATIONS.changes} />
      {a.changes.length === 0 ? (
        <p className="text-sm text-muted-foreground">{noRatingChangesMessage(a.symbol)}</p>
      ) : (
        <>
          <SearchableTable label="rating changes" caption="Analyst rating changes" rows={a.changes} columns={columns}
            rowKey={(c) => `${c.gradedAtUtc}|${c.firm}`} initialSort={{ key: 'date', dir: 'desc' }}
            matches={(c, q) => [c.firm, c.fromGrade, c.toGrade, actionLabel(c.action)].some((s) => s?.toLowerCase().includes(q))}
            placeholder="Search firm or rating" pageSize={25} maxRows={8} dense />
          {outliers > 0 && (
            <p className="mt-2 text-xs text-muted-foreground">
              {outliers === 1 ? 'One firm' : `${outliers} firms`} {outliers === 1 ? 'has' : 'have'} a latest price target (of the last twelve months) outside the
              source's current range of analyst targets (marked in the table).
            </p>
          )}
          {a.totalChanges > a.changes.length && (
            <p className={cn('mt-2 text-xs text-muted-foreground')}>Showing the {a.changes.length} most recent of {a.totalChanges} stored rating changes.</p>
          )}
        </>
      )}
    </section>
  )
}

function Unavailable({ a }: { a: StockAnalyst }) {
  if (a.status === 'Pending') return <p className="text-sm text-muted-foreground" role="status">Analyst data are being retrieved…</p>
  return (
    <div className={cn('rounded-md border border-dashed p-3 text-sm', a.status === 'Error' && 'border-warn/50')} role="status">
      <p className="font-medium">
        {a.status === 'NotApplicable' ? 'No analyst data for ETFs and indices.' : 'Analyst data are unavailable.'}
      </p>
      {a.message && a.status !== 'NotApplicable' && <p className="text-xs text-muted-foreground">{a.message}</p>}
    </div>
  )
}
