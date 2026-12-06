import { useMemo, useState } from 'react'
import { Link, useParams } from 'react-router'
import { useStockLink } from '@/lib/stock-link'
import { useForm } from 'react-hook-form'
import { zodResolver } from '@hookform/resolvers/zod'
import { z } from 'zod'
import { toast } from 'sonner'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/ui/card'
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from '@/components/ui/dialog'
import { Input } from '@/components/ui/input'
import { Label } from '@/components/ui/label'
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@/components/ui/select'
import { Switch } from '@/components/ui/switch'
import { SearchableTable, type Column } from '@/components/data-table'
import { MatrixLoader, WorkingPanel } from '@/components/matrix-loader'
import { DataBadge, ErrorState, LoadingBlock, PageHeader } from '@/components/common'
import { errorMessage } from '@/lib/api'
import { useAuth } from '@/lib/auth'
import { cn } from '@/lib/utils'
import { useBenchmarks, useCreateAsset, useFxSync, useMarketStatus, useSync, useSyncJob, useUpdateAsset } from '@/lib/queries'
import type { AssetCoverage, DataFreshness, FxCoverage, SyncJob, SyncLog } from '@/lib/types'
import { date, dateTime, money, num, relativeTime } from '@/lib/format'
import { currencyName } from '@/lib/currency'
import { describeCatalogue, describeNotTracked, describeSymbols, notTrackedReason, notTrackedTotal, trackedTotal } from '@/lib/instrument-counts'

const historyOptions = [
  { value: '1', label: '1 year' },
  { value: '3', label: '3 years' },
  { value: '5', label: '5 years' },
  { value: '10', label: '10 years' },
  // Everything the provider has: Yahoo returns daily prices from the instrument's first trading day.
  { value: 'max', label: 'All available' },
]

/**
 * Start date of "All available": before any listing the providers have, so the provider's own first day decides. Yahoo
 * accepts dates before 1970 (negative Unix time): Altria comes back from 1962, a 1970 start would cut that off.
 */
const ALL_HISTORY_START = '1900-01-01'

export function MarketDataPage() {
  const { data, isLoading, error, refetch } = useMarketStatus()
  // Provider names, terms and job sources are shown to administrators only.
  const { isAdministrator } = useAuth()
  const sync = useSync()
  const fxSync = useFxSync()
  const update = useUpdateAsset()
  const [years, setYears] = useState('5')
  const [addOpen, setAddOpen] = useState(false)
  const { section = '' } = useParams()
  // Jobs run one at a time: one may be running while others wait in the queue behind it.
  const active = data?.recentJobs.filter((j) => j.status === 'Queued' || j.status === 'Running') ?? []
  const running = active.find((j) => j.status === 'Running') ?? active[0]
  const queued = active.filter((j) => j !== running).length
  // Symbols still waiting for their download (not yet logged by their job, listed by the server): their row shows the loader.
  const downloading = new Set(active.flatMap((j) => j.pendingSymbols ?? []))
  const stocks = useMemo(() => (data?.coverage ?? []).filter((c) => c.assetType === 'Equity'), [data])
  const etfs = useMemo(() => (data?.coverage ?? []).filter((c) => c.assetType === 'Etf'), [data])
  const indexes = useMemo(() => (data?.coverage ?? []).filter((c) => c.assetType === 'Index'), [data])
  // What each ETF or index tracks (D-86).
  const benchmarks = useBenchmarks()
  const stockLink = useStockLink()
  const benchmarkOf = useMemo(() => new Map((benchmarks.data ?? []).map((b) => [b.symbol, b])), [benchmarks.data])
  const rowsOf = (path: string) => path === 'etfs' ? etfs : path === 'indexes' ? indexes : stocks
  const currencies = data?.currencies ?? []
  const current = SECTIONS.find((x) => x.path === section) ?? SECTIONS[0]

  // One set of columns for stocks, ETFs and indexes; the name first, the ticker under it (D-81). Names
  // stay on one line and the column is as wide as the longest of them ("Communication Services Select Sector SPDR ETF";
  // owner, 2026-12-06) – the table scrolls sideways when the page is narrower.
  const nameColumn: Column<AssetCoverage> = {
    key: 'symbol', header: 'Name', sortValue: (c) => (c.name ?? c.symbol).toLowerCase(),
    cell: (c) => (
      <div className="min-w-40">
        {/* The name opens the instrument's page with its price history (AMIR-71); "Back to Atlas" returns to this tab. */}
        <Link {...stockLink(c.symbol)} className="block w-fit font-medium hover:underline" aria-label={c.name ? `${c.name} (${c.symbol})` : c.symbol}>{c.name ?? c.symbol}</Link>
        <div className="text-xs text-muted-foreground">{c.symbol}</div>
      </div>
    ),
  }
  // What it tracks wraps onto at most two lines (the rest behind "…", whole text on hover); every cell is two lines high,
  // so all rows have the same height whether the text is short or long.
  const tracksColumn: Column<AssetCoverage> = {
    key: 'tracks', header: 'Tracks', sortValue: (c) => benchmarkOf.get(c.symbol)?.tracks ?? '',
    cell: (c) => {
      const tracks = benchmarkOf.get(c.symbol)?.tracks
      return (
        <span className="line-clamp-2 h-8 w-72 whitespace-normal text-xs leading-4" title={tracks ?? undefined}>
          {tracks ?? '—'}
        </span>
      )
    },
  }
  const columns: Column<AssetCoverage>[] = [
    {
      key: 'status', header: 'Status', sortValue: (c) => c.freshness,
      cell: (c) => c.observations === 0 && !c.isEnabled ? <DataBadge kind="missing" label="Not tracked" /> : freshnessBadge(c.freshness, c.isSimulated),
    },
    { key: 'obs', header: 'Observations', align: 'right', sortValue: (c) => c.observations, cell: (c) => c.observations.toLocaleString() },
    { key: 'range', header: 'Coverage', sortValue: (c) => c.firstDate, cell: (c) => c.firstDate ? <span className="text-xs">{date(c.firstDate)} – {date(c.lastDate)}</span> : '—' },
    { key: 'adj', header: 'Adj. close', cell: (c) => c.observations === 0 ? '—' : c.hasAdjustedClose ? <Badge variant="secondary">Yes</Badge> : <Badge variant="outline" className="text-warn" title="Returns exclude dividends">Raw only</Badge> },
    { key: 'px', header: 'Latest price', align: 'right', sortValue: (c) => c.latestPrice, cell: (c) => <span title={c.latestPriceAsOfUtc ? dateTime(c.latestPriceAsOfUtc) : undefined}>{c.currency ? money(c.latestPrice, c.currency) : num(c.latestPrice)}</span> },
    {
      // Prices are stored and shown in the instrument's trading currency, never converted here.
      key: 'cur', header: 'Original price currency', sortValue: (c) => c.currency,
      cell: (c) => <div><div className="font-medium">{c.currency}</div><div className="max-w-36 truncate text-xs text-muted-foreground">{currencyName(c.currency)}</div></div>,
    },
    {
      // When prices last arrived, and the outcome of the latest download when it failed (one column; "Retrieved" and
      // "Last sync" were two). Routine notes (e.g. a history refresh after a dividend) stay available as a tooltip.
      key: 'ret', header: 'Last download', sortValue: (c) => c.lastRetrievedAtUtc,
      cell: (c) => c.lastSyncSuccess === false
        ? <span className="text-xs text-loss" title={c.lastSyncMessage ?? ''}>Failed{c.lastRetrievedAtUtc ? ` (prices from ${relativeTime(c.lastRetrievedAtUtc)})` : ''}: {(c.lastSyncMessage ?? '').slice(0, 60)}</span>
        : <span className="text-xs text-muted-foreground" title={c.lastSyncMessage && c.lastSyncMessage !== 'Already up to date.' ? c.lastSyncMessage : undefined}>{relativeTime(c.lastRetrievedAtUtc)}</span>,
    },
    {
      key: 'enabled', header: 'Enabled',
      cell: (c) => (
        <span onClick={(e) => e.stopPropagation()} onKeyDown={(e) => e.stopPropagation()}>
          <Switch checked={c.isEnabled} aria-label={`${c.isEnabled ? 'Disable' : 'Enable'} ${c.symbol}`}
            onCheckedChange={(on) => update.mutate({ symbol: c.symbol, isEnabled: on }, { onError: (e) => toast.error(errorMessage(e)) })} />
        </span>
      ),
    },
    {
      key: 'act', header: '',
      cell: (c) => downloading.has(c.symbol)
        ? <MatrixLoader className="size-5 text-[var(--brand)] dark:text-[var(--brand-accent)]" label={`Downloading ${c.symbol}`} />
        : <Button size="xs" variant="ghost" disabled={!!running} onClick={(e) => { e.stopPropagation(); runSync([c.symbol], true) }}>{c.observations === 0 ? 'Download' : 'Refresh'}</Button>,
    },
  ]
  const stockColumns = [nameColumn, ...columns]
  const etfColumns = [nameColumn, tracksColumn, ...columns]
  const indexColumns = [nameColumn, tracksColumn, ...columns]

  function historyStart() {
    if (years === 'max') return ALL_HISTORY_START
    const start = new Date()
    start.setFullYear(start.getFullYear() - Number(years))
    return start.toISOString().slice(0, 10)
  }

  async function runSync(symbols?: string[], force = false, assetTypes?: ('Equity' | 'Etf' | 'Index')[], includeNotTracked = false) {
    try {
      const job = await sync.mutateAsync({ symbols, assetTypes, includeNotTracked, startDate: historyStart(), forceFullRefresh: force })
      const what = describeSymbols(job.symbols, data?.coverage ?? [])
      toast.success('Download queued', { description: isAdministrator ? `${what} from ${job.source}` : what })
    } catch (e) {
      toast.error('Could not start download', { description: errorMessage(e) })
    }
  }

  /** The sync of the open page: its tracked instruments, or every exchange rate (only what is missing is downloaded). */
  async function syncSection() {
    if (current.path === 'currencies') {
      try {
        const r = await fxSync.mutateAsync({ startDate: historyStart() })
        if (r.started) toast.success('Exchange-rate download started', { description: `${r.currencies.length} currencies since ${date(r.from)}` })
        else toast.info('Exchange rates are complete', { description: `Every rate since ${date(r.from)} is already stored.` })
      } catch (e) {
        toast.error('Could not start the exchange-rate download', { description: errorMessage(e) })
      }
    } else {
      // Download all (owner, 2026-12-06): every instrument of the tab up to the latest price – tracked ones refreshed,
      // never-downloaded ones fetched for the chosen history; one instrument alone is its row's button.
      await runSync(undefined, false, current.path === 'indexes' ? ['Index'] : current.path === 'etfs' ? ['Etf'] : ['Equity'], true)
    }
  }
  // What Download all covers: everything except instruments an administrator switched off.
  const downloadAllCount = current.path === 'currencies' ? currencies.length : rowsOf(current.path).filter((r) => notTrackedReason(r) !== 'switched-off').length
  const sectionBusy = current.path === 'currencies' ? !!data?.fxDownloadRunning || fxSync.isPending : !!running || sync.isPending

  if (isLoading) return <LoadingBlock height="h-96" />
  if (error || !data) return <ErrorState error={error} onRetry={() => refetch()} />

  return (
    <>
      <PageHeader
        title="Market data"
        description={<>{isAdministrator && <>Active source <strong>{data.activeProvider}</strong> · </>}Prices older than {data.stalePriceDays} business days are flagged stale.</>}
        actions={
          <>
            <Select value={years} onValueChange={(v) => setYears(String(v))} items={historyOptions}>
              <SelectTrigger className="w-32" aria-label="History length"><SelectValue /></SelectTrigger>
              <SelectContent>{historyOptions.map((o) => <SelectItem key={o.value} value={o.value}>{o.label}</SelectItem>)}</SelectContent>
            </Select>
            {/* Each page downloads all of its own data (administrators): every stock, ETF or index up to the latest price, or
                every exchange rate. One instrument alone: the Download/Refresh button in its row. */}
            {isAdministrator && (
              <Button onClick={syncSection} disabled={sectionBusy}
                title={current.path === 'currencies' ? 'Every exchange rate up to the latest published day'
                  : `Every ${current.syncLabel === 'ETFs' ? 'ETF' : current.syncLabel.replace(/s$/, '')} of this list up to the latest price – not tracked ones included (switched-off ones excluded). One alone: its row's button.`}>
                Download all {current.syncLabel} ({downloadAllCount.toLocaleString()})
              </Button>
            )}
            <Button variant="outline" onClick={() => setAddOpen(true)}>Add asset</Button>
          </>
        }
      />

      {data.activeProviderIsSimulated && (
        <div className="mb-4 flex items-center gap-2 rounded-lg border border-series-2/50 bg-series-2/10 px-3 py-2 text-sm">
          <DataBadge kind="simulated" /> Prices are synthetic, not real market data.{isAdministrator && ' Switch to a live provider in Administration › Settings.'}
        </div>
      )}

      {data.fxDownloadRunning && (
        <WorkingPanel className="mb-4" title="Downloading exchange rates…" detail="Missing daily reference rates, in two-year steps per currency; the list updates as they arrive." />
      )}

      {running && (
        <WorkingPanel className="mb-4"
          title={running.status === 'Queued' ? 'Download queued – waiting to start…' : 'Downloading price history…'}
          percent={running.status === 'Running' ? ((running.assetsCompleted + running.assetsFailed) / Math.max(1, running.assetsTotal)) * 100 : null}
          detail={[
            // Every type the job contains (the scheduled refresh takes all tracked stocks, ETFs and indexes), never just "stocks".
            `${(running.assetsCompleted + running.assetsFailed).toLocaleString()} of ${running.assetsTotal.toLocaleString()} tracked instruments (${describeSymbols(running.symbols, data.coverage)})`,
            isAdministrator ? `from ${running.source}` : null,
            running.lastSymbol ? `last: ${running.lastSymbol}` : null,
            running.assetsFailed ? `${running.assetsFailed} failed` : null,
            queued ? `${queued} more download${queued === 1 ? '' : 's'} waiting (downloads run one after another)` : null,
          ].filter(Boolean).join(' · ')} />
      )}

      <nav aria-label="Market data sections" className="nav-scroll -mx-1 mb-4 overflow-x-auto border-b">
        <ul className="flex min-w-max gap-0.5 px-1">
          {SECTIONS.map((x) => (
            <li key={x.path}>
              <Link to={x.path ? `/market-data/${x.path}` : '/market-data'} aria-current={x.path === current.path ? 'page' : undefined}
                className={cn(
                  'inline-flex border-b-2 px-3 py-2 text-sm whitespace-nowrap transition-colors focus-visible:rounded-t-md focus-visible:ring-2 focus-visible:ring-ring focus-visible:outline-none focus-visible:ring-inset',
                  x.path === current.path ? 'border-primary font-semibold text-foreground' : 'border-transparent text-muted-foreground hover:border-border hover:text-foreground',
                )}>
                {x.label}<span className="ml-1.5 text-xs text-muted-foreground tabular">{x.path === 'currencies' ? currencies.length.toLocaleString() : trackingLabel(rowsOf(x.path))}</span>
              </Link>
            </li>
          ))}
        </ul>
      </nav>

      {current.path !== 'currencies' && (
        <NotTrackedNote rows={rowsOf(current.path)} />
      )}

      {current.path === '' && (
        <SearchableTable key="stocks" label="stocks" hint={current.hint} rows={stocks} columns={stockColumns} rowKey={(c) => c.symbol} initialSort={{ key: 'symbol', dir: 'asc' }}
          matches={(c, q) => c.symbol.toLowerCase().includes(q) || (c.name ?? '').toLowerCase().includes(q) || c.currency.toLowerCase() === q}
          placeholder="Search name, ticker or currency" breakdown={catalogueLine(stocks)} />
      )}
      {current.path === 'etfs' && (
        <SearchableTable key="etfs" label="ETFs" hint={current.hint} rows={etfs} columns={etfColumns} rowKey={(c) => c.symbol} initialSort={{ key: 'symbol', dir: 'asc' }}
          matches={(c, q) => c.symbol.toLowerCase().includes(q) || (c.name ?? '').toLowerCase().includes(q) || c.currency.toLowerCase() === q || (benchmarkOf.get(c.symbol)?.tracks ?? '').toLowerCase().includes(q)}
          placeholder="Search name, ticker, currency or what it tracks" breakdown={catalogueLine(etfs)} />
      )}
      {current.path === 'indexes' && (
        <SearchableTable key="indexes" label="indexes" hint={current.hint} rows={indexes} columns={indexColumns} rowKey={(c) => c.symbol} initialSort={{ key: 'symbol', dir: 'asc' }}
          matches={(c, q) => c.symbol.toLowerCase().includes(q) || (c.name ?? '').toLowerCase().includes(q) || c.currency.toLowerCase() === q || (benchmarkOf.get(c.symbol)?.tracks ?? '').toLowerCase().includes(q)}
          placeholder="Search name, ticker, currency or what it tracks" breakdown={catalogueLine(indexes)} />
      )}
      {current.path === 'currencies' && (
        <SearchableTable key="currencies" label="currencies" hint={current.hint} rows={currencies} rowKey={(c) => c.currency} initialSort={{ key: 'currency', dir: 'asc' }}
          matches={(c, q) => c.currency.toLowerCase().includes(q)} placeholder="Search currency code, e.g. JPY"
          empty="No exchange rates stored yet. They are downloaded when an analysis or a trade needs a conversion."
          columns={[
    { key: 'currency', header: 'Currency', sortValue: (c) => c.currency, cell: (c) => <span className="font-medium">{c.currency}</span> },
    { key: 'status', header: 'Status', sortValue: (c) => c.freshness, cell: (c) => freshnessBadge(c.freshness, c.isSimulated) },
    { key: 'rate', header: '1 EUR =', align: 'right', sortValue: (c) => c.latestUnitsPerEur, cell: (c) => <span title={`Rate of ${date(c.lastDate)}`}>{num(c.latestUnitsPerEur, 4)} {c.currency}</span> },
    { key: 'obs', header: 'Observations', align: 'right', sortValue: (c) => c.observations, cell: (c) => c.observations.toLocaleString() },
    { key: 'range', header: 'Coverage', sortValue: (c) => c.firstDate, cell: (c) => <span className="text-xs">{date(c.firstDate)} – {date(c.lastDate)}</span> },
    { key: 'ret', header: 'Retrieved', sortValue: (c) => c.lastRetrievedAtUtc, cell: (c) => <span className="text-xs text-muted-foreground">{relativeTime(c.lastRetrievedAtUtc)}</span> },
    ...(isAdministrator ? [{ key: 'src', header: 'Source', cell: (c: FxCoverage) => <span className="text-xs">{c.source}</span> }] : []),
  ]} />
      )}

      <div className={cn('mt-6 grid gap-4', isAdministrator && 'lg:grid-cols-2')}>
        {isAdministrator && <Card>
          <CardHeader><CardTitle className="text-sm">Providers</CardTitle><CardDescription className="text-xs">API keys are configured on the server only and never sent to the browser.</CardDescription></CardHeader>
          <CardContent className="space-y-3 text-sm">
            {data.providers.map((p) => (
              <div key={p.name} className="rounded-md border p-3">
                <div className="flex items-center justify-between gap-2">
                  <span className="font-medium">{p.displayName}</span>
                  <span className="flex gap-1">
                    {p.name === data.activeProvider && <Badge>Active</Badge>}
                    {p.isSimulated && <DataBadge kind="simulated" />}
                    <Badge variant={p.isConfigured ? 'secondary' : 'outline'}>{p.isConfigured ? 'Configured' : p.requiresApiKey ? 'API key missing' : 'Disabled'}</Badge>
                  </span>
                </div>
                <p className="mt-1 text-xs text-muted-foreground">{p.rateLimit}</p>
                <p className="text-xs text-muted-foreground">{p.terms} {p.providesAdjustedClose ? 'Provides adjusted closes.' : 'Raw closes only.'}</p>
              </div>
            ))}
          </CardContent>
        </Card>}
        <Card>
          <CardHeader><CardTitle className="text-sm">Recent download jobs</CardTitle></CardHeader>
          <CardContent className="space-y-2 text-sm">
            {data.recentJobs.length === 0 && <p className="text-muted-foreground">No downloads yet.</p>}
            {data.recentJobs.map((j) => (
              <JobDetails key={j.id} job={j} label={`${isAdministrator ? `${j.source} · ` : ''}${describeSymbols(j.symbols, data.coverage)}`} />
            ))}
          </CardContent>
        </Card>
      </div>

      <AddAssetDialog open={addOpen} onOpenChange={setAddOpen} onAdded={(s) => runSync([s])} />
    </>
  )
}

/** The three pages of Market Data; each lists its instruments with the same search and paging. */
const SECTIONS = [
  { path: '', syncLabel: 'stocks', label: 'Stocks', hint: 'Every stock of the catalogue – the same stocks as New portfolio. Not tracked: no prices downloaded yet. Download all fetches every stock up to the latest price; a row\'s button downloads or refreshes that stock alone.' },
  { path: 'etfs', syncLabel: 'ETFs', label: 'ETFs', hint: 'Exchange-traded funds: each tracks an index, a sector or a theme (Tracks). They can be held and are possible benchmarks.' },
  { path: 'indexes', syncLabel: 'indexes', label: 'Indexes', hint: 'Stock indices (e.g. ^GSPC, ^GDAXI) – possible benchmarks, not investable; their prices are index points in the currency of their market. Tracks says what each covers.' },
  { path: 'currencies', syncLabel: 'currencies', label: 'Currencies', hint: 'Daily reference exchange rates, stored as units per 1 EUR – the pivot of every conversion: any other pair is calculated from two of these rates of the same day. Missing history is downloaded when an analysis needs it.' },
] as const

/** The section tab's count: "1,899 tracked · 226 not tracked" (a zero "not tracked" is left out). */
function trackingLabel(rows: AssetCoverage[]) {
  const notTracked = notTrackedTotal(rows)
  return `${trackedTotal(rows).toLocaleString()} tracked${notTracked ? ` · ${notTracked.toLocaleString()} not tracked` : ''}`
}

/**
 * Why instruments of the open page are not tracked (lib/instrument-counts.ts › describeNotTracked); nothing when all are.
 * Download all (the page's main button) fetches them too; ones an administrator switched off stay off.
 */
function NotTrackedNote({ rows }: { rows: AssetCoverage[] }) {
  const text = describeNotTracked(rows)
  if (!text) return null
  return <p className="map-surface mb-3 rounded-lg px-3 py-2 text-sm text-muted-foreground">{text}</p>
}

/**
 * The count line of an instrument list: per type, tracked and not tracked (src/lib/instrument-counts.ts), then the
 * catalogue total and how many have stored prices – never one unexplained total.
 */
function catalogueLine(rows: AssetCoverage[]) {
  const withPrices = rows.filter((c) => c.observations > 0).length
  return `${describeCatalogue(rows)} · ${rows.length.toLocaleString()} in the catalogue, ${withPrices.toLocaleString()} with prices`
}

/** Freshness of the latest stored day (same rule for prices and exchange rates). */
function freshnessBadge(freshness: DataFreshness, simulated: boolean) {
  return freshness === 'Missing' ? <DataBadge kind="missing" /> : simulated ? <DataBadge kind="simulated" /> : freshness === 'Stale' ? <DataBadge kind="stale" /> : <DataBadge kind="live" label="Fresh" />
}

const assetSchema = z.object({
  symbol: z.string().trim().regex(/^[A-Za-z0-9.\-^=]{1,15}$/, 'Letters, digits, ".", "-", "^" or "=" (max 15)'),
  name: z.string().max(200).optional(),
  sector: z.string().max(100).optional(),
  assetType: z.enum(['Equity', 'Etf', 'Index']),
  tracks: z.string().max(120).optional(),
}).refine((v) => v.assetType !== 'Etf' || !!v.tracks?.trim(), { path: ['tracks'], message: 'State what the ETF tracks, e.g. NASDAQ-100.' })
type AssetForm = z.infer<typeof assetSchema>
const ASSET_TYPES = [{ value: 'Equity', label: 'Stock' }, { value: 'Etf', label: 'ETF' }, { value: 'Index', label: 'Index' }] as const

function AddAssetDialog({ open, onOpenChange, onAdded }: { open: boolean; onOpenChange: (o: boolean) => void; onAdded: (symbol: string) => void }) {
  const create = useCreateAsset()
  const { register, handleSubmit, reset, setValue, watch, formState: { errors } } = useForm<AssetForm>({ resolver: zodResolver(assetSchema), defaultValues: { assetType: 'Equity' } })
  const type = watch('assetType')
  const onSubmit = handleSubmit(async (v) => {
    try {
      const a = await create.mutateAsync({
        symbol: v.symbol.toUpperCase(), name: v.name || undefined, sector: v.assetType === 'Equity' ? v.sector || undefined : undefined, assetType: v.assetType,
        tracks: v.assetType !== 'Equity' && v.tracks?.trim() ? v.tracks.trim() : undefined,
      })
      toast.success(`${a.symbol} added`, { description: 'Downloading its price history…' })
      reset()
      onOpenChange(false)
      onAdded(a.symbol)
    } catch (e) {
      toast.error('Could not add asset', { description: errorMessage(e) })
    }
  })
  return (
    <Dialog open={open} onOpenChange={onOpenChange}>
      <DialogContent>
        <DialogHeader>
          <DialogTitle>Add asset to the universe</DialogTitle>
          <DialogDescription>
            Listings in any supported currency; prices stay in that currency and are converted for analyses. Prices are downloaded right after adding.
            Every ETF and index is a possible benchmark.
          </DialogDescription>
        </DialogHeader>
        <form onSubmit={onSubmit} className="space-y-3" noValidate id="add-asset">
          <div className="space-y-1.5">
            <Label htmlFor="sym">Symbol</Label>
            <Input id="sym" placeholder={type === 'Index' ? 'e.g. ^DJI' : type === 'Etf' ? 'e.g. QQQ' : 'e.g. COST'} autoFocus aria-invalid={!!errors.symbol} {...register('symbol')} />
            {errors.symbol && <p role="alert" className="text-xs text-destructive">{errors.symbol.message}</p>}
          </div>
          <div className="space-y-1.5">
            <Label>Type</Label>
            <Select value={type} onValueChange={(v) => setValue('assetType', v as AssetForm['assetType'])} items={[...ASSET_TYPES]}>
              <SelectTrigger className="w-full" aria-label="Asset type"><SelectValue /></SelectTrigger>
              <SelectContent>{ASSET_TYPES.map((t) => <SelectItem key={t.value} value={t.value}>{t.label}</SelectItem>)}</SelectContent>
            </Select>
          </div>
          <div className="space-y-1.5"><Label htmlFor="nm">Name (optional – filled from provider)</Label><Input id="nm" {...register('name')} /></div>
          {type !== 'Equity' && (
            <div className="space-y-1.5">
              <Label htmlFor="tracks">{type === 'Etf' ? 'Tracks' : 'Tracks (optional)'}</Label>
              <Input id="tracks" placeholder={type === 'Etf' ? 'e.g. S&P 500 Communication Services sector' : 'e.g. NASDAQ-100 – the 100 largest non-financial companies on Nasdaq'} aria-invalid={!!errors.tracks} {...register('tracks')} />
              {errors.tracks && <p role="alert" className="text-xs text-destructive">{errors.tracks.message}</p>}
            </div>
          )}
          {type === 'Equity' && <div className="space-y-1.5"><Label htmlFor="sec">Sector (optional, used for sector limits)</Label><Input id="sec" {...register('sector')} /></div>}
        </form>
        <DialogFooter>
          <Button type="submit" form="add-asset" disabled={create.isPending}>Add asset</Button>
        </DialogFooter>
      </DialogContent>
    </Dialog>
  )
}

const LOG_COLUMNS: Column<SyncLog>[] = [
  { key: 'symbol', header: 'Symbol', sortValue: (l) => l.symbol, cell: (l) => <span className={l.success ? 'font-medium' : 'font-medium text-loss'} title={l.message ?? ''}>{l.symbol}</span> },
  { key: 'rcvd', header: 'Rcvd', align: 'right', sortValue: (l) => l.rowsReceived, cell: (l) => num(l.rowsReceived, 0) },
  { key: 'new', header: 'New', align: 'right', sortValue: (l) => l.rowsInserted, cell: (l) => num(l.rowsInserted, 0) },
  { key: 'upd', header: 'Upd', align: 'right', sortValue: (l) => l.rowsUpdated, cell: (l) => num(l.rowsUpdated, 0) },
  { key: 'rej', header: 'Rejected', align: 'right', sortValue: (l) => l.rowsRejected, cell: (l) => num(l.rowsRejected, 0) },
  { key: 'dup', header: 'Dupl.', align: 'right', sortValue: (l) => l.duplicatesSkipped, cell: (l) => num(l.duplicatesSkipped, 0) },
  { key: 'msg', header: 'Message', cell: (l) => <span className={cn('block max-w-72 truncate text-xs', l.success ? 'text-muted-foreground' : 'text-loss')} title={l.message ?? ''}>{l.message}</span> },
]

/**
 * One recent download job. The status lists jobs without their per-instrument logs (a job of ~2,150 instruments has as many);
 * the log is loaded only when the job is opened, and shown paged.
 */
function JobDetails({ job, label }: { job: SyncJob; label: string }) {
  const [open, setOpen] = useState(false)
  const detail = useSyncJob(open ? job.id : undefined)
  return (
    <details className="rounded-md border px-3 py-2" onToggle={(e) => setOpen(e.currentTarget.open)}>
      <summary className="flex cursor-pointer items-center justify-between gap-2">
        <span>{label}</span>
        <span className="flex items-center gap-2 text-xs text-muted-foreground">{dateTime(job.requestedAtUtc)}<Badge variant={job.status === 'Failed' ? 'destructive' : job.status === 'Succeeded' ? 'secondary' : 'outline'}>{job.status}</Badge></span>
      </summary>
      <p className="mt-1 text-xs text-muted-foreground">{job.message}</p>
      {open && (detail.isLoading ? <MatrixLoader label="Loading the download log" />
        : detail.error ? <ErrorState error={detail.error} onRetry={() => detail.refetch()} />
        : detail.data && (
          <div className="mt-2 min-w-0">
            <SearchableTable caption="Download log" label="instruments" rows={detail.data.logs} columns={LOG_COLUMNS} rowKey={(l) => l.symbol}
              initialSort={{ key: 'symbol', dir: 'asc' }} matches={(l, q) => l.symbol.toLowerCase().includes(q) || (l.message ?? '').toLowerCase().includes(q)}
              placeholder="Search symbol or message" pageSize={25} maxRows={10} dense empty="No instrument finished yet." />
          </div>
        ))}
    </details>
  )
}
