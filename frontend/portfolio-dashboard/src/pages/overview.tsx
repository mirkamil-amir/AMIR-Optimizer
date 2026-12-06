import { useMemo, useState } from 'react'
import { Link, useSearchParams } from 'react-router'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/ui/card'
import {
  AllocationDonut, ChartCard, CorrelationHeatmap, MonthlyReturnsCard, RiskContributionChart, TimeSeriesChart,
  WeightsOverTimeChart, timeSeriesTable,
} from '@/components/charts'
import { DataBadge, EmptyState, ErrorState, LoadingBlock, MetricCard, MetricGroup, MetricValue, ResultSection, Signed, Warnings } from '@/components/common'
import { CurrencyExposureList, ReportingCurrencySelect, ReportingNote, ValuationProblems } from '@/components/currency'
import { HoldingsTable } from '@/components/holdings-table'
import { PortfolioNewsSection } from '@/components/wire'
import { portfolioPath, usePortfolioContext } from '@/lib/portfolio-context'
import { useHoldings, useMarketSummary, useMlExperiments, usePerformance, useProposals, useRisk, useRuns, useTransactions } from '@/lib/queries'
import { date, dateTime, familyLabels, money, num, objectiveLabels, pct, qty, relativeTime } from '@/lib/format'
import { notesWithNames, useCompanyNames } from '@/lib/company-names'
import { NoPortfolio } from './shared'

const ranges = [
  { key: '1M', months: 1 },
  { key: '3M', months: 3 },
  { key: 'YTD', months: -1 },
  { key: '1Y', months: 12 },
  { key: 'All', months: 0 },
]

function rangeStart(key: string): string | undefined {
  const r = ranges.find((x) => x.key === key)
  if (!r || r.months === 0) return undefined
  const now = new Date()
  if (r.months === -1) return `${now.getUTCFullYear()}-01-01`
  const d = new Date(Date.UTC(now.getUTCFullYear(), now.getUTCMonth() - r.months, now.getUTCDate()))
  return d.toISOString().slice(0, 10)
}

/**
 * Overview of one portfolio – everything about its state and recorded history on one page (it replaced the separate
 * Performance section on 2026-10-24). Key figures first, as one story: Value → Performance → portfolio vs benchmark and
 * allocation → Risk; then the holdings (table and currency exposure; the Holdings tab was merged here on 2026-10-26), performance history, risk breakdown,
 * allocation over time and recent activity; all data notes last. Every chart appears once. Recorded history is not a backtest.
 */
export function OverviewPage() {
  const { portfolioId, portfolio, isLoading } = usePortfolioContext()
  const [params] = useSearchParams()
  const created = params.get('created') === '1'
  const [range, setRange] = useState('All')
  // Reporting currency: converts the whole page for viewing; the portfolio currency stays its accounting currency.
  const [reporting, setReporting] = useState<string>()
  const holdings = useHoldings(portfolioId, reporting)
  const perf = usePerformance(portfolioId, rangeStart(range), reporting)
  const risk = useRisk(portfolioId)
  const proposals = useProposals(portfolioId)
  const tx = useTransactions(portfolioId, 1, undefined, 6)
  const status = useMarketSummary()

  const weightHistory = useMemo(() => (proposals.data?.items ?? [])
    .filter((p) => p.status === 'Executed')
    .sort((a, b) => a.createdAtUtc.localeCompare(b.createdAtUtc))
    .map((p) => ({ date: p.createdAtUtc.slice(0, 10), weights: Object.fromEntries(p.lines.filter((l) => l.resultingWeight > 0).map((l) => [l.symbol, l.resultingWeight])) })),
  [proposals.data])
  // Company names before tickers in every chart, list and note of the page (owner, 2026-12-05, D-81).
  const known = useMemo(() => [
    ...(holdings.data?.holdings ?? []),
    ...(proposals.data?.items ?? []).flatMap((p) => p.lines.map((l) => ({ symbol: l.symbol, name: l.companyName }))),
  ], [holdings.data, proposals.data])
  const tickers = [...(risk.data?.correlationSymbols ?? []), ...(risk.data?.contributions ?? []).map((c) => c.symbol), ...(tx.data?.items ?? []).map((t) => t.symbol)]
  const nameOf = useCompanyNames(tickers, known)
  const noteSymbols = [...tickers, ...known.map((k) => k.symbol)]

  if (!isLoading && !portfolioId) return <NoPortfolio />
  const id = portfolioId ?? ''
  const s = holdings.data?.summary
  const account = portfolio?.baseCurrency ?? 'USD'
  const ccy = s?.currency ?? reporting ?? account
  const hasHoldings = (holdings.data?.holdings ?? []).some((h) => h.quantity > 0)
  const p = perf.data
  const hasSeries = !!p && p.series.length > 1
  const dates = p?.series.map((x) => x.date) ?? []

  return (
    <>
      {/* One vertical rhythm (1.25 rem) from the heading through the key figures and charts below. */}
      <div className="mb-5 flex flex-wrap items-center justify-between gap-2">
        {/* The tab above already says Overview: the heading is for screen readers only. */}
        <h2 className="sr-only">Overview</h2>
        <div className="flex flex-wrap items-center gap-2">
          {s?.usesSimulatedData && <DataBadge kind="simulated" />}
          <ReportingCurrencySelect value={reporting} accountCurrency={account} onChange={setReporting} />
          <div className="flex items-center gap-1 rounded-lg border bg-background p-0.5" role="group" aria-label="Date range">
            {ranges.map((r) => (
              <Button key={r.key} size="sm" variant={range === r.key ? 'secondary' : 'ghost'} aria-pressed={range === r.key} onClick={() => setRange(r.key)}>{r.key}</Button>
            ))}
          </div>
        </div>
      </div>
      {created && <NextSteps id={id} />}

      {holdings.error && <ErrorState error={holdings.error} onRetry={() => holdings.refetch()} />}
      {perf.error && <ErrorState error={perf.error} />}

      {/* Summary first (AMIR-68): what the portfolio is worth → what it has earned → its path and allocation. Today's risk,
          the recorded history and older allocations follow as folded sections, listed in the jump bar. */}
      <ResultSection title="Summary" titleHidden>
      <div className="space-y-5">
        <MetricGroup title="Value" columns={5}
          period={portfolio && (portfolio.valuationDate ? `Valued at stored prices of ${date(portfolio.valuationDate)}`
            : portfolio.holdings === 0 ? 'Cash only – no positions to value' : 'Not valued')}
          hint="Today's state of the portfolio at the latest stored prices, converted into the portfolio currency at the rate of each price date.">
          <MetricCard label="Total value" loading={!s} value={s?.totalValue === null ? 'Not available' : money(s?.totalValue, ccy)} sub={`Net contributions ${money(s?.netContributions, ccy)}`}
            hint="Market value of all simulated holdings at the latest price (converted into the portfolio currency at the rate of the price date) plus cash." />
          <MetricCard label="Daily change" loading={!s} tone="signed" numeric={s?.dailyChange} value={money(s?.dailyChange, ccy, { signed: true })}
            sub={s?.dailyChangePercent !== null && s?.dailyChangePercent !== undefined ? pct(s.dailyChangePercent, 2, true) : 'No prior close'}
            hint="Change of held positions between the last two daily closes. Shares bought at the last close are excluded." />
          <MetricCard label="Cash · invested" loading={!s} value={money(s?.cashBalance, ccy)} sub={`${pct(s?.investedFraction, 1)} invested (${money(s?.marketValue, ccy, { compact: true })})`} hint="Uninvested simulated cash and the share of total value held in equities." />
          <MetricCard label="Unrealized P&L" loading={!s} tone="signed" numeric={s?.unrealizedPnl} value={money(s?.unrealizedPnl, ccy, { signed: true })}
            sub={`Cost basis ${money(s?.totalCostBasis, ccy)}`} hint="Market value − cost basis. Cost basis: weighted-average cost of the open positions including buy commissions." />
          <MetricCard label="Holdings" loading={!portfolio} value={String(portfolio?.holdings ?? '—')} sub={`Stock${portfolio?.holdings === 1 ? '' : 's'} held`}
            hint="Number of open positions (stocks and ETFs with a quantity above zero)." />
        </MetricGroup>

        <MetricGroup title="Returns" period={p?.from ? `${date(p.from)} – ${date(p.to)}` : undefined}
          hint={<>Recorded history of this portfolio since its first trade, for the date range above – not a backtest. {p?.methodology}</>}>
          <MetricCard label="Total return" loading={!s} tone="signed" numeric={s?.totalReturn} value={pct(s?.totalReturn, 2, true)}
            sub={s?.benchmarkReturn !== null && s?.benchmarkReturn !== undefined ? <>vs {s.benchmarkSymbol} {pct(s.benchmarkReturn, 2, true)}</> : 'Since first contribution'}
            hint="(Total value − net contributions) / net contributions, since the first contribution. Includes fees and realized P&L; dividends are not credited to the paper portfolio." />
          <MetricCard label="Time-weighted return" loading={perf.isLoading} value={<MetricValue metric={p?.totalReturn} format={(v) => pct(v, 2, true)} />} sub="Selected range" hint="Time-weighted cumulative return over the selected range; deposits and withdrawals do not count as returns." />
          <MetricCard label="Annualized return" loading={perf.isLoading} value={<MetricValue metric={p?.annualizedReturn} format={(v) => pct(v)} />} hint="Geometric (CAGR), requires at least 20 daily returns." />
          <MetricCard label="Realized P&L" loading={!s} tone="signed" numeric={s?.realizedPnl} value={money(s?.realizedPnl, ccy, { signed: true })}
            sub={`Fees ${money(s?.totalFees, ccy)}`} hint="Gains and losses locked in by sales (against the weighted-average cost), and the fees paid." />
          <MetricCard label="Volatility (realized)" loading={perf.isLoading} value={<MetricValue metric={p?.annualizedVolatility} format={(v) => pct(v)} />} hint="Sample standard deviation of daily returns × √252." />
          <MetricCard label="Sharpe (realized)" loading={perf.isLoading} value={<MetricValue metric={p?.sharpeRatio} format={(v) => num(v)} />} hint="(Mean daily return − rf/252) / σ × √252." />
          <MetricCard label="Sortino" loading={perf.isLoading} value={<MetricValue metric={p?.sortinoRatio} format={(v) => num(v)} />} hint="Like Sharpe, but divides by downside deviation below the daily risk-free rate." />
          <MetricCard label="Max drawdown (realized)" loading={perf.isLoading} value={<MetricValue metric={p?.maxDrawdown} format={(v) => pct(v)} />} hint="Largest peak-to-trough decline of the value index." />
        </MetricGroup>

        {/* The recorded path of the portfolio sits between its performance figures and today's risk. */}
        <div className="grid gap-4 lg:grid-cols-3">
          <div className="lg:col-span-2">
            {perf.isLoading ? <LoadingBlock height="h-80" /> : hasSeries ? (
              <ChartCard
                title="Growth of capital (recorded)"
                description={`Cumulative time-weighted return against the benchmark, ${date(p!.from)} – ${date(p!.to)}`}
                hint={p!.methodology}
                legend={[{ name: 'Portfolio', color: 'var(--series-1)' }, { name: p!.benchmarkSymbol, color: 'var(--series-2)', dashed: true }]}
                table={timeSeriesTable(dates, [
                  { name: 'Portfolio', values: p!.series.map((x) => x.cumulativeReturn) },
                  { name: p!.benchmarkSymbol, values: p!.series.map((x) => x.benchmarkCumulativeReturn) },
                ], (v) => pct(v))}
              >
                <TimeSeriesChart
                  dates={dates}
                  series={[
                    { name: 'Portfolio', values: p!.series.map((x) => x.cumulativeReturn) },
                    { name: p!.benchmarkSymbol, values: p!.series.map((x) => x.benchmarkCumulativeReturn), dashed: true },
                  ]}
                  format={(v) => pct(v, 1)}
                  zeroLine
                />
              </ChartCard>
            ) : (
              <Card className="h-full">
                <CardHeader><CardTitle className="text-sm">Growth of capital (recorded)</CardTitle></CardHeader>
                <CardContent>
                  <EmptyState
                    title={hasHoldings ? 'Performance history is just starting' : 'No simulated trades yet'}
                    description={hasHoldings
                      ? 'Realized performance accumulates with each new daily close after your first simulated execution. Meanwhile, Solver shows an optimization’s in-sample performance and backtests it (Backtesting step).'
                      : 'Optimize the portfolio and confirm the simulated purchases, or record your own transactions, to start tracking performance.'}
                    action={<Button variant="outline" render={<Link to={portfolioPath(id, 'optimize')} />}>Open Solver</Button>}
                  />
                </CardContent>
              </Card>
            )}
          </div>

          <Card>
            <CardHeader><CardTitle className="text-sm">Allocation</CardTitle></CardHeader>
            <CardContent>
              {!holdings.data ? <LoadingBlock /> : (
                <AllocationDonut
                  items={[
                    ...holdings.data.holdings.filter((h) => (h.weight ?? 0) > 0).map((h) => ({ name: h.name ?? h.symbol, value: h.weight! })),
                    { name: 'Cash', value: (s?.totalValue ?? 0) > 0 ? s!.cashBalance / s!.totalValue! : 1 },
                  ]}
                  height={180}
                  centerLabel={<><span className="text-xs text-muted-foreground">Invested</span><span className="text-lg font-semibold">{pct(s?.investedFraction, 0)}</span></>}
                />
              )}
            </CardContent>
          </Card>
        </div>
      </div>
      </ResultSection>

      {s?.totalValue === null && <div className="mt-5"><ValuationProblems problems={notesWithNames(s?.valuationProblems, noteSymbols, nameOf)} /></div>}

      {s && <div className="mt-5"><ReportingNote currency={s.currency} accountCurrency={s.accountCurrency} rate={s.accountToReportingRate} /></div>}

      <div className="mt-8">
        <ResultSection title="Holdings" hint={`Positions valued at the latest stored price in ${ccy}; prices stay in each stock's own currency. Select a row for its price history, risk contribution and transactions.`}>
          {s?.currencyExposure && s.currencyExposure.length > 1 && (
            <div className="rounded-xl border bg-card p-4">
              <h4 className="mb-2 text-sm font-semibold">Currency exposure</h4>
              <CurrencyExposureList items={s.currencyExposure} />
              <p className="mt-2 text-xs text-muted-foreground">Share of total value by the currency the holdings trade in. Positions are unhedged: their value in {ccy} moves with the exchange rate.</p>
            </div>
          )}
          <HoldingsTable data={holdings.data} loading={holdings.isLoading} currency={ccy} account={account} portfolioId={id} />
        </ResultSection>
      </div>

      {/* News about what the portfolio holds, right after the holdings it concerns (shown once there are holdings). */}
      {hasHoldings && <div className="mt-8"><PortfolioNewsSection portfolioId={id} /></div>}

      <div className="mt-8 space-y-8">
        <ResultSection title="Risk" collapsible
          summary={risk.data?.annualizedVolatility.value != null ? `volatility ${pct(risk.data.annualizedVolatility.value)} · beta ${num(risk.data.beta.value)}` : undefined}
          hint={<>Ex-ante: today's weights applied to past daily returns (historical simulation), which holdings drive that risk and how they move together. {risk.data?.methodology}</>}>
        <MetricGroup title="Risk figures" period={risk.data ? `${date(risk.data.from)} – ${date(risk.data.to)} · ${risk.data.observations} days` : undefined}
          hint={<>Ex-ante: today's weights applied to past daily returns (historical simulation). {risk.data?.methodology}</>}>
          <MetricCard label="Volatility (ex-ante)" loading={risk.isLoading} value={<MetricValue metric={risk.data?.annualizedVolatility} format={(v) => pct(v)} />}
            hint="Annualized standard deviation of daily returns of the current weights applied to the last 252 trading days (historical simulation)." />
          <MetricCard label="Sharpe ratio (ex-ante)" loading={risk.isLoading} value={<MetricValue metric={risk.data?.sharpeRatio} format={(v) => num(v)} />}
            hint="(Annualized mean daily return − risk-free rate) / annualized volatility of the current weights over the trailing window." />
          <MetricCard label="Max drawdown (ex-ante)" loading={risk.isLoading} value={<MetricValue metric={risk.data?.maxDrawdown} format={(v) => pct(v)} />}
            hint="Largest peak-to-trough decline of the current weights over the trailing window." />
          <MetricCard label="Beta vs benchmark" loading={risk.isLoading} value={<MetricValue metric={risk.data?.beta} format={(v) => num(v)} />} hint="Covariance with benchmark returns / benchmark variance." />
          <MetricCard label={`1-day VaR ${pct(risk.data?.confidenceLevel, 0)}`} loading={risk.isLoading} value={<MetricValue metric={risk.data?.valueAtRisk} format={(v) => pct(v)} />}
            sub={risk.data?.valueAtRisk.value != null && s?.totalValue != null ? `≈ ${money(risk.data.valueAtRisk.value * s.totalValue, ccy, { decimals: 0 })}` : undefined}
            hint="Historical one-day loss not exceeded with the stated confidence, using the current weights on past returns." />
          <MetricCard label={`1-day CVaR ${pct(risk.data?.confidenceLevel, 0)}`} loading={risk.isLoading} value={<MetricValue metric={risk.data?.conditionalValueAtRisk} format={(v) => pct(v)} />} hint="Expected shortfall: average loss on the days beyond the VaR threshold." />
          <MetricCard label="Tracking error" loading={risk.isLoading} value={<MetricValue metric={risk.data?.trackingError} format={(v) => pct(v)} />} hint="Annualized volatility of the return difference to the benchmark." />
          <MetricCard label="Information ratio" loading={risk.isLoading} value={<MetricValue metric={risk.data?.informationRatio} format={(v) => num(v)} />} hint="Annualized active return / tracking error." />
        </MetricGroup>
          {risk.isLoading ? <LoadingBlock /> : risk.data && (
            <>
              {risk.data.contributions.length === 0 && <p className="text-sm text-muted-foreground">Appears once the portfolio holds positions.</p>}
              {risk.data.contributions.length > 0 && (
                <div className="grid gap-4 lg:grid-cols-2">
                  <ChartCard title="Risk contribution by holding" description="Weight vs share of portfolio variance"
                    legend={[{ name: 'Weight', color: 'var(--series-1)' }, { name: 'Risk contribution', color: 'var(--series-2)' }]}
                    table={{ columns: ['Company', 'Symbol', 'Weight', 'Risk contribution', 'Volatility'], rows: risk.data.contributions.map((c) => [nameOf(c.symbol), c.symbol, pct(c.weight), pct(c.riskContribution), pct(c.volatility)]) }}>
                    <RiskContributionChart labelWidth={150} items={risk.data.contributions.map((c) => ({ symbol: nameOf(c.symbol), weight: c.weight, risk: c.riskContribution }))} />
                  </ChartCard>
                  {/* A correlation needs two holdings; one alone would be a single 1.00 cell. */}
                  {risk.data.correlationSymbols.length > 1 && (
                    <ChartCard title="Correlation of daily returns" description={`Current holdings, ${date(risk.data.from)} – ${date(risk.data.to)}`}>
                      <CorrelationHeatmap symbols={risk.data.correlationSymbols.map(nameOf)} matrix={risk.data.correlation} />
                    </ChartCard>
                  )}
                </div>
              )}
            </>
          )}
        </ResultSection>

        <ResultSection title="Performance" collapsible
          summary={hasSeries ? `${date(p!.from)} – ${date(p!.to)} · value, drawdown, monthly returns` : undefined}
          hint="Recorded value, drawdown and monthly returns of this portfolio for the date range above. Not a backtest.">
          {perf.isLoading ? <LoadingBlock height="h-64" /> : !hasSeries ? (
            <p className="rounded-lg border border-dashed px-4 py-6 text-center text-sm text-muted-foreground">
              Charts of value, drawdown and monthly returns appear once the portfolio has at least two daily closes after its first simulated execution.
            </p>
          ) : (
            <>
              <div className="grid gap-4 lg:grid-cols-2">
                <ChartCard title="Portfolio value and cash" description={`${ccy}, daily close, ${date(p!.from)} – ${date(p!.to)}. Invested = value − cash. Deposits and withdrawals move the value but are not returns.`}
                  legend={[{ name: 'Total value', color: 'var(--series-1)' }, { name: 'Cash', color: 'var(--series-2)', dashed: true }]}
                  table={timeSeriesTable(dates, [
                    { name: 'Total value', values: p!.series.map((x) => x.value) },
                    { name: 'Cash', values: p!.series.map((x) => x.cash) },
                  ], (v) => money(v, ccy))}>
                  <TimeSeriesChart dates={dates} format={(v) => money(v, ccy, { compact: true })}
                    series={[{ name: 'Total value', values: p!.series.map((x) => x.value) }, { name: 'Cash', values: p!.series.map((x) => x.cash), dashed: true }]} />
                </ChartCard>
                <ChartCard title="Drawdown" description="Decline from running peak, %"
                  table={timeSeriesTable(dates, [{ name: 'Drawdown', values: p!.series.map((x) => x.drawdown) }], (v) => pct(v))}>
                  <TimeSeriesChart dates={dates} series={[{ name: 'Drawdown', values: p!.series.map((x) => x.drawdown), color: 'var(--series-8)' }]} format={(v) => pct(v, 0)} area yDomain={['dataMin', 0]} />
                </ChartCard>
              </div>
              <MonthlyReturnsCard series={[{ name: 'Portfolio', items: p!.monthlyReturns.map((m) => ({ year: m.year, month: m.month, value: m.portfolio ?? null })) }]} />
            </>
          )}
        </ResultSection>

        <ResultSection title="Weights" collapsible
          summary={weightHistory.length > 0 ? `${weightHistory.length} recorded execution${weightHistory.length === 1 ? '' : 's'}` : undefined}
          hint="Weights recorded at each confirmed execution; the current allocation is in Summary.">
          <Card>
            <CardHeader><CardTitle className="text-sm">Weights over time</CardTitle><CardDescription className="text-xs">Actual weights after each confirmed execution, from the ledger</CardDescription></CardHeader>
            <CardContent>
              {weightHistory.length === 0 ? <p className="text-sm text-muted-foreground">Appears after the first simulated execution. Weights are recorded at each execution.</p>
                : weightHistory.length === 1 ? <p className="text-sm text-muted-foreground">One execution so far ({weightHistory[0].date}); history builds up with each rebalance.</p>
                : <WeightsOverTimeChart points={weightHistory} nameOf={nameOf} />}
            </CardContent>
          </Card>
        </ResultSection>
      </div>

      <div className="mt-8">
      <ResultSection title="Activity" hint="The latest optimization runs and simulated transactions of this portfolio, and how fresh the stored prices are.">
      <div className="grid gap-4 lg:grid-cols-3">
        <RecentOptimizations portfolioId={id} />

        <Card>
          <CardHeader className="flex flex-row items-center justify-between">
            <CardTitle className="text-sm">Recent simulated transactions</CardTitle>
            <Button variant="link" size="sm" render={<Link to={portfolioPath(id, 'transactions')} />}>Ledger</Button>
          </CardHeader>
          <CardContent>
            {tx.data?.items.length === 0 && <p className="text-sm text-muted-foreground">No executions yet.</p>}
            <ul className="divide-y text-sm">
              {tx.data?.items.map((t) => (
                <li key={t.id} className="flex items-center justify-between py-1.5">
                  <span className="flex items-center gap-2">
                    <Badge variant="outline" className={t.side === 'Buy' ? 'text-gain' : 'text-loss'}>{t.side}</Badge>
                    <span className="max-w-40 truncate font-medium" title={t.symbol}>{nameOf(t.symbol)}</span>
                    <span className="tabular text-muted-foreground">{qty(t.quantity)} @ {money(t.price, t.currency)}</span>
                  </span>
                  <Signed value={t.netCashFlow}>{money(t.netCashFlow, ccy, { signed: true })}</Signed>
                </li>
              ))}
            </ul>
          </CardContent>
        </Card>

        <Card>
          <CardHeader className="flex flex-row items-center justify-between">
            <CardTitle className="text-sm">Data freshness</CardTitle>
            <Button variant="link" size="sm" render={<Link to="/market-data" />}>Details</Button>
          </CardHeader>
          <CardContent className="space-y-2 text-sm">
            {status.data && (
              <>
                {status.data.activeProviderIsSimulated && (
                  <div className="flex items-center justify-between">
                    <span>Prices</span>
                    <DataBadge kind="simulated" />
                  </div>
                )}
                {(['Fresh', 'Stale', 'Missing'] as const).map((f) => {
                  const n = { Fresh: status.data.fresh, Stale: status.data.stale, Missing: status.data.missing }[f]
                  return (
                    <div key={f} className="flex items-center justify-between">
                      <span className="text-muted-foreground">{f}</span>
                      <span className="tabular">{n} asset{n === 1 ? '' : 's'}</span>
                    </div>
                  )
                })}
                <div className="flex items-center justify-between">
                  <span className="text-muted-foreground">Last download</span>
                  <span>{relativeTime(status.data.lastRetrievedAtUtc)}</span>
                </div>
              </>
            )}
          </CardContent>
        </Card>
      </div>
      </ResultSection>
      </div>

      {/* All data notes of the page in one place, at the end; folded with their count (a note, not an action – AMIR-68). */}
      <div className="mt-8 space-y-3">
        {s?.totalValue !== null && <ValuationProblems problems={notesWithNames(s?.valuationProblems, noteSymbols, nameOf)} />}
        <Warnings collapsible items={notesWithNames([...new Set([...(s?.warnings.filter((w) => !s.valuationProblems?.includes(w) && !w.startsWith('Reporting view')) ?? []), ...(p?.warnings ?? []), ...(risk.data?.warnings ?? [])])], noteSymbols, nameOf)} />
      </div>
    </>
  )
}

/** Shown once after New portfolio: what to do next with the new (still cash-only) portfolio. */
function NextSteps({ id }: { id: string }) {
  return (
    <section aria-label="Next steps" className="mb-5 rounded-xl border border-primary/30 bg-primary/5 p-4">
      <h3 className="flex items-center gap-2 text-sm font-semibold">Portfolio created – it holds only simulated cash so far</h3>
      <ol className="mt-2 list-decimal space-y-1 pl-5 text-sm text-muted-foreground">
        <li><Link className="underline underline-offset-4" to={portfolioPath(id, 'optimize')}>Run an optimization</Link> on the stocks you chose, then review and confirm the simulated purchases.</li>
        <li>Or record your own buys, deposits and dividends with <span className="font-medium text-foreground">Record transaction</span> above.</li>
        <li>Follow its value, cash, returns and risk on this Overview once the first purchases are executed.</li>
      </ol>
    </section>
  )
}

/**
 * The portfolio's latest saved optimizations of both kinds (owner, 2026-12-05): Solver's Math and Pattern's ML Optimizations
 * in one list, newest first, each opening its read-only record in its own Trace (D-81). Math rows show the optimizer's
 * estimates, ML rows the test-period figures – neither is recorded performance.
 */
function RecentOptimizations({ portfolioId }: { portfolioId: string }) {
  const runs = useRuns(portfolioId)
  const experiments = useMlExperiments(1, { portfolioId, pageSize: 5 })
  type Row = { kind: 'Math' | 'ML'; id: string; at: string; title: string; ok: boolean; status: string; detail: string | null; to: string }
  const rows: Row[] = [
    // The run list holds stored runs only; an unsaved result lives in memory until Save (D-80).
    ...(runs.data?.items ?? []).map((r): Row => ({
      kind: 'Math', id: r.id, at: r.createdAtUtc, title: objectiveLabels[r.objective], ok: r.status === 'Succeeded', status: r.status,
      detail: r.status === 'Succeeded' ? `estimate: E[r] ${pct(r.expectedReturn, 1)} · σ ${pct(r.volatility, 1)} · SR ${num(r.sharpeRatio)}` : null,
      to: portfolioPath(portfolioId, `optimize/trace/${r.id}`),
    })),
    ...(experiments.data?.items ?? []).filter((x) => x.isSaved !== false).map((x): Row => ({
      kind: 'ML', id: x.id, at: x.createdAtUtc, title: `${familyLabels[x.modelFamily]} · ${x.horizonDays}d`, ok: x.status === 'Succeeded', status: x.status,
      detail: x.status === 'Succeeded'
        ? ['test period:', x.testRankCorrelation != null ? `IC ${num(x.testRankCorrelation)}` : null, x.backtestAnnualizedReturn != null ? `walk-forward ${pct(x.backtestAnnualizedReturn, 1)} p.a.` : null].filter(Boolean).join(' ')
        : null,
      to: portfolioPath(portfolioId, `ml-optimize/trace/${x.id}`),
    })),
  ].sort((a, b) => b.at.localeCompare(a.at)).slice(0, 5)
  const loading = runs.isLoading || experiments.isLoading
  return (
    <Card>
      <CardHeader className="flex flex-row items-center justify-between gap-2">
        <CardTitle className="text-sm">Recent optimizations</CardTitle>
        <div className="flex">
          <Button variant="link" size="sm" render={<Link to={portfolioPath(portfolioId, 'optimize/trace')} />}>Solver Trace</Button>
          <Button variant="link" size="sm" render={<Link to={portfolioPath(portfolioId, 'ml-optimize/trace')} />}>Pattern Trace</Button>
        </div>
      </CardHeader>
      <CardContent className="space-y-2">
        {loading && <LoadingBlock height="h-24" />}
        {!loading && rows.length === 0 && <p className="text-sm text-muted-foreground">No saved optimizations yet.</p>}
        {rows.map((r) => (
          <Link key={`${r.kind}:${r.id}`} to={r.to} className="block rounded-md border px-3 py-2 text-sm hover:bg-muted/60">
            <div className="flex items-center justify-between gap-2">
              <span className="flex min-w-0 items-center gap-1.5">
                <Badge variant="outline">{r.kind}</Badge>
                <span className="truncate font-medium">{r.title}</span>
              </span>
              <Badge variant={r.ok ? 'secondary' : 'destructive'}>{r.status}</Badge>
            </div>
            <div className="mt-0.5 flex flex-wrap justify-between gap-x-2 text-xs text-muted-foreground tabular">
              <span>{dateTime(r.at)}</span>
              {r.detail && <span>{r.detail}</span>}
            </div>
          </Link>
        ))}
      </CardContent>
    </Card>
  )
}
