import { useEffect, useState } from 'react'
import { Link, useLocation, useParams } from 'react-router'
import { Button } from '@/components/ui/button'
import { Card, CardContent } from '@/components/ui/card'
import { ErrorState, LoadingBlock, PageHeader } from '@/components/common'
import { QuoteProvenance, RefreshQuoteButton } from '@/components/stock-selection'
import { ChangeText, PriceHistoryCard, WatchToggle } from '@/components/watchlist'
import { CompanyNews } from '@/components/news'
import { CompanyOverview } from '@/components/company-overview'
import { StockDataCard, type StockDataTab } from '@/components/stock-data-card'
import { ValuationFacts } from '@/components/valuation-facts'
import { StockLabelsCard } from '@/components/stock-labels'
import { date, dateTime, money, num } from '@/lib/format'
import { useStock, useWatchlist } from '@/lib/queries'
import { useSelection } from '@/lib/selection'
import type { HistoryRange } from '@/lib/types'
import { countryOfSymbol } from '@/lib/markets'
import { useMapSignal } from '@/lib/world-map'
import { useChartHeight } from '@/lib/use-chart-height'
import { useStockLink } from '@/lib/stock-link'
import { isCompany, isInvestable, kindName } from '@/lib/instrument-kind'
import type { NavOriginState } from '@/lib/navigation'

/**
 * Security page (opened from Radar or Atlas) of a stock, an ETF or an index: latest price with provenance, one card with price history, accounting and analyst
 * data on tabs (AMIR-59, as in the stock-detail panel), company overview and company news – ETFs and indexes show what they
 * track and their price history only, and an index cannot be selected (AMIR-71).
 */
export function StockPage() {
  const { symbol = '' } = useParams()
  const detail = useStock(symbol)
  const selection = useSelection()
  const [range, setRange] = useState<HistoryRange>('1Y')
  // Kept here, above the loading state, so the chosen tab stays while stepping through the watchlist.
  const [dataTab, setDataTab] = useState<StockDataTab>('price')
  const chartHeight = useChartHeight()
  const s = detail.data?.stock
  // Opened from Atlas, the page leads back there (AMIR-71); otherwise to Radar as before.
  const navFrom = (useLocation().state as NavOriginState | null)?.navFrom
  const signal = useMapSignal()
  useEffect(() => { if (symbol) signal(countryOfSymbol(symbol), 'blink') }, [symbol, signal])

  if (detail.error) return <ErrorState error={detail.error} onRetry={() => detail.refetch()} />
  if (!s || !detail.data) return <LoadingBlock />
  // Stocks, ETFs and indexes share this page (AMIR-71): company parts only for stocks, selection never for an index.
  const company = isCompany(s.assetType)
  const investable = isInvestable(s.assetType)
  const fromAtlas = navFrom?.startsWith('/market-data') ?? false

  return (
    <div className="space-y-5">
      <div className="flex flex-wrap items-center justify-between gap-2">
        {fromAtlas
          ? <Button variant="ghost" size="sm" render={<Link to={navFrom!} />} className="-ml-2">Back to Atlas</Button>
          : <Button variant="ghost" size="sm" render={<Link to="/watchlist" />} className="-ml-2">Back to Radar</Button>}
        <WatchlistStepper symbol={s.symbol} />
      </div>
      <PageHeader
        title={`${s.name ?? s.symbol} · ${s.symbol}`}
        description={company
          ? [s.sector ?? 'Unclassified', s.industry, s.exchange, s.currency].filter(Boolean).join(' · ')
          : [kindName(s.assetType), s.tracks ? `tracks ${s.tracks}` : null, s.assetType === 'Index' ? null : s.exchange, s.currency].filter(Boolean).join(' · ')}
        actions={
          <>
            <RefreshQuoteButton symbol={s.symbol} size="sm" />
            <WatchToggle symbol={s.symbol} />
            {investable && (
              <Button size="sm" variant={selection.has(s.symbol) ? 'outline' : 'default'}
                onClick={() => selection.toggle({ symbol: s.symbol, name: s.name, sector: s.sector, currency: s.currency })}>
                {selection.has(s.symbol) ? 'Remove from selection' : 'Add to selection'}
              </Button>
            )}
          </>
        }
      />
      {s.assetType === 'Index' && (
        <p className="map-surface rounded-lg px-3 py-2 text-sm text-muted-foreground">
          An index measures a market; its values are index points in {s.currency}, not a price you can pay. It can be watched
          and used as a benchmark, but not bought or added to a portfolio.
        </p>
      )}

      <Card className="py-4">
        <CardContent className="flex flex-wrap items-end justify-between gap-4 px-4">
          <div>
            <div className="text-3xl font-semibold tabular">{s.quote.price === null ? 'No price available' : investable ? money(s.quote.price, s.quote.currency) : `${num(s.quote.price, 2)} points`}</div>
            {s.quote.changePercent !== null && (
              <div className="text-sm">
                <ChangeText value={s.quote.changePercent} /> <span className="text-muted-foreground">vs previous close
                  {s.quote.previousClose !== null && ` ${investable ? money(s.quote.previousClose, s.quote.currency) : num(s.quote.previousClose, 2)}`}
                  {s.quote.previousCloseDate && ` (${date(s.quote.previousCloseDate)})`}</span>
              </div>
            )}
            <div className="mt-1"><QuoteProvenance quote={s.quote} /></div>
          </div>
          <dl className="grid grid-cols-2 gap-x-6 gap-y-1 text-sm sm:grid-cols-3">
            <Item label="Price applies to" value={s.quote.asOfUtc ? dateTime(s.quote.asOfUtc) : date(s.quote.priceDate)} />
            <Item label="Retrieved" value={s.quote.retrievedAtUtc ? dateTime(s.quote.retrievedAtUtc) : '—'} />
            <Item label="Currency" value={s.currency} />
            {investable && <Item label="Listing (MIC)" value={[s.exchange, detail.data.mic].filter(Boolean).join(' · ') || '—'} />}
            {investable && <Item label="ISIN" value={detail.data.isin ?? 'Not provided by the source'} />}
            {!company && <Item label="Tracks" value={s.tracks ?? 'Not stated'} />}
            <Item label="Stored history" value={s.observations > 0 ? `${num(s.observations, 0)} days from ${date(s.firstDate)}` : 'None yet'} />
          </dl>
          {company && <ValuationFacts symbol={s.symbol} className="basis-full" />}
        </CardContent>
      </Card>

      {/* ETFs and indexes have no company accounts, analyst data, description or stock labels: their price history alone. */}
      {company ? (
        <StockDataCard symbol={s.symbol} tab={dataTab} onTabChange={setDataTab}
          priceHistory={<PriceHistoryCard symbol={s.symbol} range={range} onRangeChange={setRange} height={chartHeight} bare />} />
      ) : (
        <PriceHistoryCard symbol={s.symbol} range={range} onRangeChange={setRange} height={chartHeight} />
      )}

      {company && <StockLabelsCard symbol={s.symbol} />}

      {company && <CompanyOverview symbol={s.symbol} />}

      <CompanyNews symbol={s.symbol} />

      {detail.data.metadataSource && (
        <p className="text-xs text-muted-foreground">Classification and membership source: {detail.data.metadataSource}.</p>
      )}
    </div>
  )
}

function Item({ label, value }: { label: string; value: string }) {
  return (
    <div>
      <dt className="text-xs text-muted-foreground">{label}</dt>
      <dd className="tabular">{value}</dd>
    </div>
  )
}

/** Previous / next stock in watchlist order; shown only when this stock is on the watchlist. */
function WatchlistStepper({ symbol }: { symbol: string }) {
  const list = useWatchlist('1M')
  // Stepping through the watchlist keeps the area the first stock page was opened from (AMIR-55).
  const stockLink = useStockLink()
  const symbols = list.data?.items.map((i) => i.stock.symbol) ?? []
  const index = symbols.indexOf(symbol)
  if (index < 0 || symbols.length < 2) return null
  const previous = index > 0 ? symbols[index - 1] : null
  const next = index < symbols.length - 1 ? symbols[index + 1] : null
  return (
    <nav aria-label="Watchlist navigation" className="flex items-center gap-1.5">
      {previous
        ? <Button variant="outline" size="sm" render={<Link {...stockLink(previous)} />} aria-label={`Previous stock: ${previous}`}>{previous}</Button>
        : <Button variant="outline" size="sm" disabled aria-label="Previous stock">Previous</Button>}
      <span className="px-1 text-xs text-muted-foreground tabular" aria-live="polite">{index + 1} of {symbols.length}</span>
      {next
        ? <Button variant="outline" size="sm" render={<Link {...stockLink(next)} />} aria-label={`Next stock: ${next}`}>{next}</Button>
        : <Button variant="outline" size="sm" disabled aria-label="Next stock">Next</Button>}
    </nav>
  )
}
