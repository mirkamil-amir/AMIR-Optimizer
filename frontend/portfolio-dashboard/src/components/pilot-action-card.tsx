import { Link } from 'react-router'
import { Button } from '@/components/ui/button'
import { Notice } from '@/components/common'
import { SearchableTable, type Column } from '@/components/data-table'
import { WorkingPanel } from '@/components/matrix-loader'
import { errorMessage } from '@/lib/api'
import { date, dateTime, money, qty } from '@/lib/format'
import { useDecidePilotAction } from '@/lib/queries'
import type { PilotAction, PilotOrder } from '@/lib/types'

const ORDER_COLUMNS: Column<PilotOrder>[] = [
  { key: 'action', header: 'Order', cell: (o) => o.action, sortValue: (o) => o.action },
  {
    key: 'company', header: 'Company', sortValue: (o) => o.company ?? o.symbol,
    cell: (o) => (
      <span className="block min-w-0">
        <span className="block truncate">{o.company ?? o.symbol}</span>
        <span className="block text-[11px] text-muted-foreground">{o.symbol}</span>
      </span>
    ),
  },
  { key: 'quantity', header: 'Quantity', align: 'right', cell: (o) => qty(o.quantity), sortValue: (o) => o.quantity },
  {
    key: 'price', header: 'Price', align: 'right', sortValue: (o) => o.price,
    cell: (o) => (
      <span className="block whitespace-nowrap">
        {money(o.price, o.priceCurrency)}
        {o.priceDate && <span className="block text-[11px] text-muted-foreground">close {date(o.priceDate)}</span>}
      </span>
    ),
  },
  { key: 'value', header: 'Est. value', align: 'right', cell: (o) => money(o.estimatedValue, o.valueCurrency), sortValue: (o) => o.estimatedValue },
]

const STATUS_TEXT: Record<PilotAction['status'], string> = {
  Pending: 'Waiting for your confirmation',
  Running: 'Running…',
  Done: 'Done',
  Declined: 'Declined – nothing was done',
  Failed: 'Confirmed, but it failed',
  Expired: 'Expired – nothing was done; ask Pilot to prepare it again',
  Superseded: 'Replaced by a newer card – nothing was done',
}

/**
 * A change Pilot prepared (AMIR-76). The title, facts and orders come from Matrix, not from the model; nothing happens until
 * the owner presses the confirm button (its label says what it does). Text only – no icons.
 */
export function PilotActionCard({ action, busy }: { action: PilotAction; busy?: boolean }) {
  const decide = useDecidePilotAction()
  const pending = action.status === 'Pending'
  const { facts, orders, note } = action.details
  return (
    <section id={`pilot-action-${action.id}`} aria-label={`Action: ${action.title}`} className="scroll-mt-3 space-y-2 rounded-lg border border-primary/40 bg-card px-3 py-2 text-sm">
      <p className="text-[11px] font-medium uppercase tracking-wide text-muted-foreground">
        {STATUS_TEXT[action.status]}{action.decidedAtUtc && !pending ? ` · ${dateTime(action.decidedAtUtc)}` : ''}
      </p>
      <p className="font-semibold">{action.title}</p>
      {facts.length > 0 && (
        <dl className="grid grid-cols-[max-content_1fr] gap-x-3 gap-y-0.5 text-xs">
          {facts.map((f) => (
            <div key={f.label} className="contents">
              <dt className="text-muted-foreground">{f.label}</dt>
              <dd className="min-w-0 break-words">{f.value}</dd>
            </div>
          ))}
        </dl>
      )}
      {orders.length > 0 && (
        <SearchableTable label="Orders to execute" rows={orders} columns={ORDER_COLUMNS} rowKey={(o) => `${o.action}-${o.symbol}`}
          matches={(o, q) => `${o.symbol} ${o.company ?? ''}`.toLowerCase().includes(q.toLowerCase())} placeholder="Search orders"
          pageSize={25} maxRows={8} dense fullScreen="Orders to execute" />
      )}
      {note && <p className="text-xs text-muted-foreground">{note}</p>}
      <p className="text-[11px] text-muted-foreground">Prepared by Pilot · the details above come from Matrix</p>

      {pending && (
        <div className="flex flex-wrap gap-2">
          <Button size="sm" disabled={busy || decide.isPending} onClick={() => decide.mutate({ actionId: action.id, confirm: true })}>
            {action.confirmLabel}
          </Button>
          <Button size="sm" variant="outline" disabled={busy || decide.isPending} onClick={() => decide.mutate({ actionId: action.id, confirm: false })}>
            Decline
          </Button>
        </div>
      )}
      {decide.isPending && decide.variables?.confirm && <WorkingPanel title="Running the action" detail="Matrix runs it with your account." />}
      {decide.isError && <Notice level="warning" title="The action did not run">{errorMessage(decide.error)}</Notice>}
      {action.status === 'Done' && (
        <p className="text-xs">
          {action.resultText}{' '}
          {action.openInApp && <Link to={action.openInApp} className="font-medium text-primary underline underline-offset-2">Open in Matrix</Link>}
        </p>
      )}
      {action.status === 'Failed' && action.error && <Notice level="warning" title="It did not work">{action.error}</Notice>}
    </section>
  )
}
