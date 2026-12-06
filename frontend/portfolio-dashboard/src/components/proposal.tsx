import { useState, type ReactNode } from 'react'
import { useNavigate } from 'react-router'
import { toast } from 'sonner'
import {
  AlertDialog, AlertDialogAction, AlertDialogCancel, AlertDialogContent, AlertDialogDescription, AlertDialogFooter,
  AlertDialogHeader, AlertDialogTitle,
} from '@/components/ui/alert-dialog'
import { Alert, AlertDescription, AlertTitle } from '@/components/ui/alert'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/ui/card'
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@/components/ui/select'
import { SearchableTable, type Column } from '@/components/data-table'
import { MetricCard, Notice } from '@/components/common'
import { convertedPrice } from '@/lib/currency'
import { ConvertedPriceCell, OriginalPriceCell } from '@/components/currency'
import { errorMessage } from '@/lib/api'
import { useExecuteProposal } from '@/lib/queries'
import { MatrixLoader } from '@/components/matrix-loader'
import type { ProposalLine, TradeProposal } from '@/lib/types'
import { dateTime, money, pct, qty } from '@/lib/format'

const actionStyle: Record<string, string> = {
  Buy: 'border-gain/40 text-gain',
  Sell: 'border-loss/40 text-loss',
  Hold: 'text-muted-foreground',
  NoPrice: 'border-warn/50 text-warn',
}

export function ProposalStatusBadge({ status }: { status: TradeProposal['status'] }) {
  const cls = status === 'Pending' ? 'border-series-1/50 text-foreground' : status === 'Executed' ? 'border-gain/40 text-gain' : 'text-muted-foreground'
  return <Badge variant="outline" className={cls}>{status === 'Pending' ? 'Proposed (not executed)' : status}</Badge>
}

/**
 * Solver's and Pattern's Trade (owner, 2026-12-05, D-84): first a card to choose a saved optimization and create its trade
 * proposal; then the proposal across the width with Recalculate and New trade proposal (back to the card). `value` is the
 * chosen optimization, kept by the page (Pattern needs the chosen experiment's predictions to create one).
 */
export function TradeForOptimization({ items, value, onChange, ready = true, currency, description, onCreate }: {
  items: { id: string; label: string }[]
  value: string | null
  onChange: (id: string | null) => void
  /** False while what the chosen optimization needs to create a proposal is still loading. */
  ready?: boolean
  currency: string
  description: ReactNode
  onCreate: (id: string) => Promise<TradeProposal>
}) {
  const [created, setCreated] = useState<{ id: string; proposal: TradeProposal } | null>(null)
  const [pending, setPending] = useState(false)
  const chosen = items.find((i) => i.id === value)
  async function create(id: string) {
    setPending(true)
    try {
      setCreated({ id, proposal: await onCreate(id) })
    } catch (e) {
      toast.error('Could not create trade proposal', { description: errorMessage(e) })
    }
    setPending(false)
  }

  if (created) {
    const label = items.find((i) => i.id === created.id)?.label ?? 'this optimization'
    return (
      <div className="space-y-4">
        <div className="flex flex-wrap items-center justify-between gap-2">
          <h2 className="text-lg font-semibold">Trade proposal for {label}</h2>
          <div className="flex gap-2">
            <Button variant="outline" size="sm" disabled={pending} onClick={() => create(created.id)}>{pending && <MatrixLoader />} Recalculate</Button>
            <Button variant="outline" size="sm" onClick={() => setCreated(null)}>New trade proposal</Button>
          </div>
        </div>
        <TradeProposalView proposal={created.proposal} currency={currency} />
      </div>
    )
  }
  return (
    <Card>
      <CardHeader>
        <CardTitle className="text-sm">Create a trade proposal for an optimization</CardTitle>
        <CardDescription className="text-xs">{description}</CardDescription>
      </CardHeader>
      <CardContent className="space-y-4">
        {items.length === 0 ? (
          <p className="text-sm text-muted-foreground">No saved optimization yet: solve one under Optimizations and save it.</p>
        ) : (
          <div className="flex flex-wrap items-end gap-3">
            <div className="min-w-0 flex-1 space-y-1.5">
              <span className="text-xs font-medium">Optimization</span>
              <Select value={value} onValueChange={(v) => onChange(v ? String(v) : null)} items={items.map((i) => ({ value: i.id, label: i.label }))}>
                <SelectTrigger className="w-full" aria-label="Optimization"><SelectValue placeholder="Choose an optimization" /></SelectTrigger>
                <SelectContent>{items.map((i) => <SelectItem key={i.id} value={i.id}>{i.label}</SelectItem>)}</SelectContent>
              </Select>
            </div>
            <Button disabled={!chosen || !ready || pending} onClick={() => value && create(value)}>
              {pending && <MatrixLoader />} Create trade proposal
            </Button>
          </div>
        )}
      </CardContent>
    </Card>
  )
}

export function TradeProposalView({ proposal, currency, allowExecute = true }: { proposal: TradeProposal; currency: string; allowExecute?: boolean }) {
  const [confirmOpen, setConfirmOpen] = useState(false)
  // One idempotency key per proposal view: a double click or network retry can never execute twice.
  const [idempotencyKey] = useState(() => crypto.randomUUID())
  const execute = useExecuteProposal(proposal.portfolioId)
  const navigate = useNavigate()
  const trades = proposal.lines.filter((l) => l.action === 'Buy' || l.action === 'Sell')

  const columns: Column<ProposalLine>[] = [
    {
      // Company name first and bold, the ticker under it (owner, 2026-12-04, D-77).
      key: 'symbol', header: 'Company', sortValue: (l) => l.companyName ?? l.symbol,
      cell: (l) => (
        <div>
          <div className="max-w-48 truncate font-semibold">{l.companyName ?? l.symbol}</div>
          <div className="text-xs text-muted-foreground">{l.symbol}</div>
        </div>
      ),
    },
    { key: 'action', header: 'Action', sortValue: (l) => l.action, cell: (l) => <Badge variant="outline" className={actionStyle[l.action]}>{l.action === 'NoPrice' ? 'No price' : l.action}</Badge> },
    {
      key: 'price', header: `Price (${currency})`, align: 'right', sortValue: (l) => convertedPrice(l.price, l.currency, currency, l.fxRate),
      cell: (l) => <ConvertedPriceCell price={l.price} from={l.currency} to={currency} rate={l.fxRate} rateDate={l.fxRateDate} />,
    },
    {
      key: 'orig', header: 'Original price', align: 'right', sortValue: (l) => l.price,
      cell: (l) => <OriginalPriceCell price={l.price} currency={l.currency || currency} priceDate={l.priceDate} stale={l.priceIsStale} />,
    },
    { key: 'tw', header: 'Target wt', align: 'right', sortValue: (l) => l.targetWeight, cell: (l) => pct(l.targetWeight) },
    { key: 'cw', header: 'Current wt', align: 'right', sortValue: (l) => l.currentWeight, cell: (l) => pct(l.currentWeight) },
    { key: 'tv', header: 'Target value', align: 'right', sortValue: (l) => l.targetValue, cell: (l) => money(l.targetValue, currency) },
    { key: 'cq', header: 'Current qty', align: 'right', sortValue: (l) => l.currentQuantity, cell: (l) => qty(l.currentQuantity) },
    { key: 'tq', header: 'Target qty', align: 'right', sortValue: (l) => l.targetQuantity, cell: (l) => qty(l.targetQuantity) },
    { key: 'oq', header: 'Order qty', align: 'right', sortValue: (l) => l.orderQuantity, cell: (l) => <span className="font-medium">{l.orderQuantity > 0 ? `${l.action === 'Sell' ? '−' : '+'}${qty(l.orderQuantity)}` : '—'}</span> },
    { key: 'val', header: 'Trade value', align: 'right', sortValue: (l) => l.estimatedTradeValue, cell: (l) => money(l.estimatedTradeValue, currency) },
    { key: 'cost', header: 'Est. cost', align: 'right', sortValue: (l) => l.estimatedCost, cell: (l) => money(l.estimatedCost, currency) },
    { key: 'rw', header: 'Resulting wt', align: 'right', sortValue: (l) => l.resultingWeight, cell: (l) => pct(l.resultingWeight) },
  ]

  async function onConfirm() {
    try {
      const result = await execute.mutateAsync({ proposalId: proposal.id, idempotencyKey })
      const filled = result.orders.filter((o) => o.status !== 'Rejected').length
      toast.success(`Simulated execution complete: ${filled} order${filled === 1 ? '' : 's'} filled`, {
        description: `Fees ${money(result.totalFees, currency)} · cash after ${money(result.cashAfter, currency)}`,
      })
      result.notes.forEach((n) => toast.info(n))
      setConfirmOpen(false)
      navigate(`/portfolios/${proposal.portfolioId}`)
    } catch (e) {
      toast.error('Simulated execution failed', { description: errorMessage(e) })
      setConfirmOpen(false)
    }
  }

  return (
    <div className="space-y-4">
      <div className="flex flex-wrap items-center gap-2 text-sm">
        <ProposalStatusBadge status={proposal.status} />
        <span className="text-muted-foreground">Created {dateTime(proposal.createdAtUtc)} · {proposal.allowFractionalShares ? 'fractional shares' : 'whole shares'}</span>
      </div>

      <div className="grid grid-cols-2 gap-3 md:grid-cols-5">
        <MetricCard label="Portfolio value" value={money(proposal.portfolioValue, currency)} />
        <MetricCard label="Buys" value={money(proposal.totalBuys, currency)} sub={`${proposal.lines.filter((l) => l.action === 'Buy').length} orders`} />
        <MetricCard label="Sells" value={money(proposal.totalSells, currency)} sub={`${proposal.lines.filter((l) => l.action === 'Sell').length} orders`} />
        <MetricCard label="Estimated costs" value={money(proposal.estimatedCosts, currency)} />
        <MetricCard label="Cash after trades" value={money(proposal.estimatedCashAfter, currency)} sub={`${pct(proposal.resultingCashWeight)} vs ${pct(proposal.targetCashWeight)} target`} />
      </div>

      {proposal.notes.length > 0 && (
        <Alert>
          <AlertTitle>Why the result deviates from target weights</AlertTitle>
          <AlertDescription>
            <ul className="list-disc space-y-0.5 pl-4">{proposal.notes.map((n) => <li key={n}>{n}</li>)}</ul>
          </AlertDescription>
        </Alert>
      )}

      <ProposalLines lines={proposal.lines} columns={columns} />
      {proposal.lines.some((l) => l.note) && (
        <ul className="space-y-0.5 text-xs text-muted-foreground">
          {proposal.lines.filter((l) => l.note).map((l) => <li key={l.symbol}><span className="font-medium text-foreground">{l.symbol}:</span> {l.note}</li>)}
        </ul>
      )}

      {/* No order to place: say why instead of a disabled button (owner, 2026-12-04: "Review & execute is not working"). */}
      {allowExecute && proposal.status === 'Pending' && trades.length === 0 && (
        <Notice level="note" title="Nothing to trade">
          The holdings already match this optimization{proposal.lines.some((l) => l.action === 'NoPrice') ? ', apart from stocks without a stored price,' : ''} –
          every difference is within the drift threshold or smaller than one share{proposal.allowFractionalShares ? ' unit' : ''}. Nothing needs to be executed.
        </Notice>
      )}
      {allowExecute && proposal.status === 'Pending' && trades.length > 0 && (
        <div className="flex flex-col gap-3 rounded-lg border bg-muted/40 p-4 sm:flex-row sm:items-center sm:justify-between">
          <div className="flex items-start gap-2 text-sm">
            <span>This is a <strong>proposal</strong>. Nothing has been bought. Executing creates <strong>simulated</strong> orders in the paper portfolio at the latest stored prices – no real orders are sent.</span>
          </div>
          <Button disabled={trades.length === 0 || execute.isPending} onClick={() => setConfirmOpen(true)}>
            Review & execute ({trades.length})
          </Button>
        </div>
      )}

      <AlertDialog open={confirmOpen} onOpenChange={setConfirmOpen}>
        <AlertDialogContent className="data-[size=default]:max-w-[calc(100%-2rem)] data-[size=default]:sm:max-w-lg">
          <AlertDialogHeader>
            <AlertDialogTitle>Execute {trades.length} simulated trade{trades.length === 1 ? '' : 's'}?</AlertDialogTitle>
            <AlertDialogDescription>
              Paper trading only. Holdings and cash of the simulated portfolio will be updated and recorded in the immutable ledger.
            </AlertDialogDescription>
          </AlertDialogHeader>
          <div className="max-h-56 overflow-y-auto rounded-md border text-sm">
            <table className="w-full tabular">
              <tbody>
                {trades.map((l) => (
                  <tr key={l.symbol} className="border-b last:border-0">
                    <td className="px-3 py-1.5"><Badge variant="outline" className={actionStyle[l.action]}>{l.action}</Badge></td>
                    <td className="px-3 py-1.5"><span className="font-semibold">{l.companyName ?? l.symbol}</span> <span className="text-xs text-muted-foreground">{l.symbol}</span></td>
                    <td className="px-3 py-1.5 text-right">{qty(l.orderQuantity)} × {money(l.price, l.currency || currency)}{l.fxRate !== null && l.fxRate !== 1 && <> × {l.fxRate.toPrecision(5)}</>}</td>
                    <td className="px-3 py-1.5 text-right">{money(l.estimatedTradeValue, currency)}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
          <div className="flex justify-between text-sm">
            <span className="text-muted-foreground">Estimated costs</span><span className="tabular">{money(proposal.estimatedCosts, currency)}</span>
          </div>
          <div className="flex justify-between text-sm">
            <span className="text-muted-foreground">Estimated cash after</span><span className="tabular font-medium">{money(proposal.estimatedCashAfter, currency)}</span>
          </div>
          <AlertDialogFooter>
            <AlertDialogCancel disabled={execute.isPending}>Cancel</AlertDialogCancel>
            <AlertDialogAction disabled={execute.isPending} onClick={onConfirm}>
              {execute.isPending ? 'Executing…' : 'Confirm simulated execution'}
            </AlertDialogAction>
          </AlertDialogFooter>
        </AlertDialogContent>
      </AlertDialog>
    </div>
  )
}

/** The proposal's positions as the app's standard long list: search, about ten rows under a fixed header, full screen. */
function ProposalLines({ lines, columns }: { lines: ProposalLine[]; columns: Column<ProposalLine>[] }) {
  return (
    <SearchableTable label="positions" caption="Proposed trades" rows={lines} columns={columns} rowKey={(l) => l.symbol} dense maxRows={10} fullScreen="Proposed trades"
      placeholder="Search company or symbol" matches={(l, q) => l.symbol.toLowerCase().includes(q) || (l.companyName ?? '').toLowerCase().includes(q)} />
  )
}
