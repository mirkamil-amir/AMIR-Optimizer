import { useEffect, useState } from 'react'
import { Link } from 'react-router'
import { Button } from '@/components/ui/button'
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@/components/ui/select'
import { Card, CardContent } from '@/components/ui/card'
import { ChartCard } from '@/components/charts'
import { SignedBarChart } from '@/components/analysis-charts'
import { MetricCard, Notice, ResultSection } from '@/components/common'
import { pct } from '@/lib/format'
import { errorMessage } from '@/lib/api'
import { STEP_STATE_TEXT, stepProgress, type ModelCheckItem, type WeightChange, type WorkflowStep } from '@/lib/workflow'
import { cn } from '@/lib/utils'

/**
 * The steps under Optimizations (D-78): where the user is and what is done. Each step shows its name and one of three
 * states – In process, Done, Waiting (owner, 2026-12-04) – and a bar under the steps fills from left to right as the
 * optimization goes on. Each reachable step is a link; the number is the step's content, not decoration.
 */
export function WorkflowSteps({ steps }: { steps: WorkflowStep[] }) {
  const progress = stepProgress(steps)
  // Every step on one line at every width (owner, 2026-12-04). From `sm` up each step starts from its own content width and the
  // rest is shared (flex: auto), so long names get more room; on phones the step in process shows its name and state, the others only
  // their number (name and state stay for screen readers and as the tooltip).
  return (
    <nav aria-label="Steps" className="map-surface overflow-hidden rounded-xl border bg-card/80">
      <ol className="flex gap-1 p-1.5">
        {steps.map((s, i) => {
          const current = s.state === 'current'
          const body = (
            <>
              <span className={cn('flex size-6 shrink-0 items-center justify-center rounded-full border text-xs font-semibold tabular sm:size-5 sm:text-[11px]',
                current && 'border-primary bg-primary text-primary-foreground',
                s.state === 'done' && 'border-primary/50 bg-primary/15 text-primary',
                s.state === 'todo' && 'text-muted-foreground')}>{i + 1}</span>
              <span className={cn('min-w-0', !current && 'sr-only sm:not-sr-only')}>
                <span className={cn('block truncate text-xs font-medium lg:text-sm', s.state === 'todo' && 'text-muted-foreground')}>{s.label}</span>
                <span className={cn('block truncate text-[11px] lg:text-xs', current ? 'text-primary' : 'text-muted-foreground')}>{STEP_STATE_TEXT[s.state]}</span>
              </span>
            </>
          )
          const cls = cn('flex min-w-0 items-center gap-1.5 rounded-lg px-1.5 py-2 lg:gap-2 lg:px-2',
            s.state === 'done' && 'bg-primary/5', current && 'bg-primary/10 ring-1 ring-primary/40')
          return (
            <li key={s.id} aria-current={current ? 'step' : undefined} title={`${s.label}: ${STEP_STATE_TEXT[s.state]}`}
              className={cn('min-w-0 sm:flex-auto', current ? 'flex-1' : 'flex-none')}>
              {s.to && s.state !== 'current'
                ? <Link to={s.to} className={cn(cls, 'hover:bg-muted focus-visible:ring-2 focus-visible:ring-ring focus-visible:outline-none')}>{body}</Link>
                : <div className={cls}>{body}</div>}
            </li>
          )
        })}
      </ol>
      <div role="progressbar" aria-label="Optimization progress" aria-valuemin={0} aria-valuemax={100} aria-valuenow={Math.round(progress * 100)} className="h-1 bg-muted">
        <div className="h-full bg-primary transition-[width] duration-500 ease-out" style={{ width: `${progress * 100}%` }} />
      </div>
    </nav>
  )
}

export type OptimizerTab = 'optimizations' | 'arena' | 'trade' | 'trace'

/**
 * The sub-tabs of Solver and Pattern (D-78): Optimizations (the steps), Arena and Trade of one optimization, and Trace
 * (this tab's own runs). Styled like Pilot's sub-tabs.
 */
export function OptimizerTabs({ active, links, label }: { active: OptimizerTab; links: Record<OptimizerTab, string>; label: string }) {
  const tabs: { id: OptimizerTab; text: string }[] = [
    { id: 'optimizations', text: 'Optimizations' }, { id: 'arena', text: 'Arena' }, { id: 'trade', text: 'Trade' }, { id: 'trace', text: 'Trace' },
  ]
  return (
    <nav aria-label={label} className="nav-scroll max-w-full overflow-x-auto overflow-y-hidden">
      <ul className="flex w-max items-center gap-1 rounded-lg bg-muted p-[3px]">
        {tabs.map((t) => (
          <li key={t.id}>
            <Link to={links[t.id]} aria-current={t.id === active ? 'page' : undefined}
              className={cn('inline-flex rounded-md px-3 py-1 text-sm whitespace-nowrap transition-colors focus-visible:ring-2 focus-visible:ring-ring focus-visible:outline-none',
                t.id === active ? 'bg-background font-medium text-foreground shadow-sm' : 'text-muted-foreground hover:text-foreground')}>
              {t.text}
            </Link>
          </li>
        ))}
      </ul>
    </nav>
  )
}

/** Arena and Trade work on one optimization: which one, chosen from this tab's successful optimizations. */
export function OptimizationPicker({ items, value, onChange, label = 'Optimization', placeholder }: {
  items: { id: string; label: string }[]; value: string | null; onChange: (id: string) => void; placeholder?: string
  /** What is picked (the Arena picks a comparison with it, D-82). */
  label?: string
}) {
  return (
    <div className="flex min-w-0 flex-wrap items-center gap-2 text-sm">
      <span className="text-muted-foreground">{label}</span>
      <Select value={value} onValueChange={(v) => v && onChange(String(v))} items={items.map((i) => ({ value: i.id, label: i.label }))}>
        <SelectTrigger className="w-96 max-w-full" aria-label={label}><SelectValue placeholder={placeholder} /></SelectTrigger>
        <SelectContent>{items.map((i) => <SelectItem key={i.id} value={i.id}>{i.label}</SelectItem>)}</SelectContent>
      </Select>
    </div>
  )
}

const signedPct = (v: number | null) => (v === null ? '—' : `${v > 0 ? '+' : ''}${pct(v, 1)}`)
type Changes = { rows: WeightChange[]; turnover: number | null; unvalued: string[]; cashNow: number | null; cashTarget: number }

/**
 * What would change, in figures – the top of Result (D-76: no heading above it, owner). Weights only: the trade proposal
 * (Trade) turns them into whole shares at the latest stored prices, after costs.
 */
export function ChangeSummary({ changes }: { changes: Changes }) {
  const { rows, turnover, unvalued, cashNow, cashTarget } = changes
  const count = (a: WeightChange['action']) => rows.filter((r) => r.action === a).length
  return (
    <div className="space-y-3" role="group" aria-label="What would change">
      <div className="grid grid-cols-2 gap-3 md:grid-cols-4">
        <MetricCard label="New · exit" value={`${count('New')} · ${count('Exit')}`} sub="positions opened · closed"
          hint="Compared with today's holdings of this portfolio. Nothing changes until you confirm a trade proposal under Trade." />
        <MetricCard label="Increase · reduce" value={`${count('Increase')} · ${count('Reduce')}`} sub={`${count('Keep')} kept as they are`} />
        <MetricCard label="Turnover" value={turnover === null ? '—' : pct(turnover, 1)} sub="one-way, of total value"
          hint="Half the sum of all weight changes, cash included: the share of the portfolio that would be traded. Costs follow from the trade proposal." />
        <MetricCard label="Cash" value={`${cashNow === null ? '—' : pct(cashNow, 1)} → ${pct(cashTarget, 1)}`} sub="now → target" />
      </div>
      {unvalued.length > 0 && (
        <Notice level="warning" title="Some holdings have no value today">
          {unvalued.join(', ')} could not be valued (no stored price or exchange rate), so their change and the turnover are not shown.
        </Notice>
      )}
    </div>
  )
}

/** The change of each stock's weight as bars (D-76, under the allocation); the card's table view lists now, target and change. */
export function ChangeChart({ changes }: { changes: Changes }) {
  const rows = changes.rows.filter((r) => r.change !== null)
  if (rows.length === 0) return null
  return (
    <ChartCard title="Change by stock" description="Target weight minus today's weight, largest change first – before whole shares and costs"
      table={{ columns: ['Company', 'Symbol', 'Now', 'Target', 'Change', 'Action'],
        rows: changes.rows.map((r) => [r.name ?? r.symbol, r.symbol, r.current === null ? '—' : pct(r.current, 1), pct(r.target, 1), signedPct(r.change), r.action ?? 'not valued']) }}>
      <SignedBarChart items={rows.map((r) => ({ name: r.name ?? r.symbol, value: r.change! }))} format={(v) => signedPct(v)} labelWidth={168} />
    </ChartCard>
  )
}

/**
 * Progress of a Solve (D-76). The server answers only when the run is stored, so the bar is an estimate: it fills over the
 * time the validation's trial run took (plus storing) and waits at 95 % until the answer arrives – said under the bar.
 */
export function SolveProgress({ estimateMs, done }: { estimateMs: number | null; done: boolean }) {
  const [elapsed, setElapsed] = useState(0)
  useEffect(() => {
    if (done) return
    const start = performance.now()
    const id = window.setInterval(() => setElapsed(performance.now() - start), 100)
    return () => window.clearInterval(id)
  }, [done])
  const expected = Math.max(800, (estimateMs ?? 3000) * 1.2)
  const value = done ? 100 : Math.min(95, (elapsed / expected) * 100)
  return (
    <div className="space-y-1.5">
      <div role="progressbar" aria-label="Solving" aria-valuemin={0} aria-valuemax={100} aria-valuenow={Math.round(value)}
        className="h-2.5 overflow-hidden rounded-full bg-muted">
        <div className="h-full rounded-full bg-primary transition-[width] duration-150 ease-linear" style={{ width: `${value}%` }} />
      </div>
      <p className="text-xs text-muted-foreground tabular">
        {done ? 'Solved and stored.'
          : `${(elapsed / 1000).toFixed(1)} s · estimated ${(expected / 1000).toFixed(1)} s from the validation run${value >= 95 ? ' – almost there' : ''}`}
      </p>
    </div>
  )
}

/** The out-of-sample check of an ML Optimization (Pattern's review step), each line labelled fact / estimate / caution. */
export function ModelCheckSection({ items, loading }: { items: ModelCheckItem[]; loading?: boolean }) {
  return (
    <ResultSection title="Model check" hint="Only numbers from the untouched test period and the walk-forward backtest. They describe one sample and are not a forecast or a recommendation.">
      <Card>
        <CardContent className="divide-y py-1">
          {items.map((i) => (
            <div key={i.label} className="grid gap-1 py-2.5 text-sm sm:grid-cols-[13rem_minmax(0,1fr)] sm:gap-4">
              <div>
                <div className="font-medium">{i.label}</div>
                <div className="text-[11px] tracking-wide text-muted-foreground uppercase">{i.kind}</div>
              </div>
              <div>
                <div className={cn('tabular font-medium', i.tone === 'good' && 'text-gain', i.tone === 'weak' && 'text-warn')}>{i.value}</div>
                <div className="text-muted-foreground">{i.reading}</div>
              </div>
            </div>
          ))}
          {loading && <p className="py-2.5 text-sm text-muted-foreground">Loading the walk-forward backtest…</p>}
        </CardContent>
      </Card>
    </ResultSection>
  )
}

/** The way to the next step at the end of a screen (D-76): one highlighted Next button with a line on where it leads. */
export function NextBar({ to, text }: { to: string; text: string }) {
  return (
    <div className="map-surface flex flex-wrap items-center justify-end gap-3 rounded-xl border bg-card/80 p-3">
      <span className="text-sm text-muted-foreground">{text}</span>
      <Button render={<Link to={to} />}>Next</Button>
    </div>
  )
}

/**
 * Save, the last step of Optimizations (D-80): a result and its backtests are held unsaved on the server – for at most
 * 24 hours, and lost when the server restarts – until Save stores them. Only saved optimizations appear in Trace and can
 * go to the Arena or Trade.
 */
export function SaveStep({ kind, saved, pending, error, onSave, arenaTo, tradeTo, recordTo }: {
  kind: 'math' | 'ml'; saved: boolean; pending: boolean; error: unknown; onSave: () => void; arenaTo: string
  /** Trade with this optimization preselected (D-84). */
  tradeTo: string
  /** Its read-only record in Trace (D-81). */
  recordTo: string
}) {
  const what = kind === 'math' ? 'Math Optimization' : 'ML Optimization'
  if (saved)
    return (
      <div className="space-y-4">
        <Card><CardContent className="space-y-2 p-4 text-sm">
          <p className="font-medium">This {what} is saved.</p>
          <p className="text-muted-foreground">It is listed in Trace with its backtests – opened from there it is a read-only record – and can be faced in the Arena or turned into a trade proposal. A new optimization starts under Optimizations.</p>
          <div className="flex flex-wrap gap-2">
            <Button size="sm" variant="outline" render={<Link to={recordTo} />}>Open in Trace</Button>
            <Button size="sm" variant="outline" render={<Link to={tradeTo} />}>Create a trade proposal</Button>
          </div>
        </CardContent></Card>
        <NextBar to={arenaTo} text="Face this optimization against another one in the Arena." />
      </div>
    )
  return (
    <Card><CardContent className="space-y-3 p-4 text-sm">
      <p className="font-medium">Not saved yet</p>
      <p className="text-muted-foreground">
        The result{kind === 'ml' ? ', its trained models' : ''} and its backtests are held on the server for at most 24 hours
        and are lost when the server restarts. Nothing is stored until you save it. Saving lists it in Trace and opens the
        Arena and Trade for it.
      </p>
      {error != null && <Notice level="warning" title="Could not save">{errorMessage(error)}</Notice>}
      <div className="flex justify-end">
        <Button onClick={onSave} disabled={pending}>{pending ? 'Saving…' : `Save ${what}`}</Button>
      </div>
    </CardContent></Card>
  )
}
