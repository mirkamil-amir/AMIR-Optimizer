import { Suspense, useEffect, useRef, useState } from 'react'
import { Link, Navigate, Outlet, useLocation, useParams } from 'react-router'
import { toast } from 'sonner'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import {
  AlertDialog, AlertDialogAction, AlertDialogCancel, AlertDialogContent, AlertDialogDescription, AlertDialogFooter, AlertDialogHeader, AlertDialogTitle,
} from '@/components/ui/alert-dialog'
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from '@/components/ui/dialog'
import {
  DropdownMenu, DropdownMenuContent, DropdownMenuItem, DropdownMenuSeparator, DropdownMenuTrigger,
} from '@/components/ui/dropdown-menu'
import { Input } from '@/components/ui/input'
import { Label } from '@/components/ui/label'
import { DataBadge, EmptyState, LoadingBlock } from '@/components/common'
import { TransactionDialog } from '@/components/transaction-form'
import { errorMessage } from '@/lib/api'
import { PortfolioScope, portfolioPath, usePortfolioContext } from '@/lib/portfolio-context'
import { countriesOf } from '@/lib/markets'
import { useArchivePortfolio, useHoldings, useMlExperiment, usePilotHome, usePortfolio, useRun, useUpdatePortfolioDetails } from '@/lib/queries'
import { useMapHighlight } from '@/lib/world-map'
import { SECTION_NAMES, pilotPath } from '@/lib/navigation'
import { NavHint } from '@/components/nav-hint'
import { useScrollRow } from '@/lib/scroll-edges'
import { SectionIndexProvider, SectionJumpBar } from '@/components/section-index'
import type { PortfolioSummary } from '@/lib/types'
import { cn } from '@/lib/utils'

/** Sections of one portfolio, in the order of the tab bar (named like the sidebar); every one stays inside `/portfolios/:id/…`. */
const SECTIONS = [
  { path: '', ...SECTION_NAMES.overview },
  { path: 'optimize', ...SECTION_NAMES.math },
  { path: 'ml-optimize', ...SECTION_NAMES.ml },
  { path: 'pilot', ...SECTION_NAMES.pilot },
  { path: 'transactions', ...SECTION_NAMES.transactions },
] as const

/** Name of the open tab for the section index: the tab, and a Pilot sub-tab ("core", "optimize", "pilot/decisions"). */
function sectionPageKey(pathname: string) {
  const rest = pathname.replace(/^\/portfolios\/[^/]+\/?/, '').split('/')
  return rest[0] === 'pilot' ? `pilot/${rest[1] ?? 'performance'}` : rest[0] || 'core'
}

/** The section of the current URL inside `/portfolios/:id/…` (run and experiment pages belong to their optimization section). */
function sectionOf(pathname: string, id: string) {
  const rest = pathname.slice(portfolioPath(id).length).replace(/^\/+/, '')
  return rest.split('/')[0] ?? ''
}

/**
 * Route element of `/portfolios/:portfolioId/*`: resolves the portfolio from the URL (never from browser memory), shows
 * who/what is being worked on and renders the section below it. Sections are remounted when the portfolio changes, so no
 * form state, selection of runs or proposal of one portfolio can appear under another.
 */
export function PortfolioWorkspace() {
  const { portfolioId = '' } = useParams()
  const { portfolios, isLoading, select } = usePortfolioContext()
  const portfolio = portfolios.find((p) => p.id === portfolioId)
  const { pathname } = useLocation()
  const pageKey = sectionPageKey(pathname)

  useEffect(() => {
    if (portfolio && portfolio.status === 'Active') select(portfolio.id)
  }, [portfolio, select])

  if (isLoading) return <LoadingBlock height="h-96" />
  if (!portfolio) {
    // Unknown, deleted or another user's id: the same safe answer (the server returns 404 for all of them).
    return (
      <EmptyState
        title="Portfolio not found"
        description="It may have been deleted, or the link does not belong to your account."
        action={<Button render={<Link to="/" />}>Back to Lens</Button>}
      />
    )
  }
  return (
    <PortfolioScope portfolioId={portfolio.id}>
      <WorkspaceHeader portfolio={portfolio} />
      {/* Long tabs list their sections in a sticky jump bar (AMIR-68); the index starts fresh on every tab and portfolio. */}
      <SectionIndexProvider key={`${portfolio.id}:${pageKey}`} pageKey={pageKey}>
        {/* Pilot places the bar below its own sub-tabs. */}
        {/* Pilot, Solver and Pattern place it themselves, under their sub-tabs or step bar (D-75). */}
        {!(pageKey.startsWith('pilot/') || pageKey === 'optimize' || pageKey === 'ml-optimize') && <SectionJumpBar />}
        <div key={portfolio.id}>
          <Suspense fallback={<LoadingBlock height="h-96" />}>
            <Outlet />
          </Suspense>
        </div>
      </SectionIndexProvider>
    </PortfolioScope>
  )
}

function WorkspaceHeader({ portfolio }: { portfolio: PortfolioSummary }) {
  const { pathname } = useLocation()
  const tabsRef = useRef<HTMLElement>(null)
  const details = usePortfolio(portfolio.id)
  const holdings = useHoldings(portfolio.id)
  // The background map highlights and frames the markets of the portfolio's holdings – or, while it holds nothing yet, of
  // the stocks it may invest in (its working universe). Recomputed when holdings change or another portfolio opens.
  // Choosing stocks (Math/ML Optimization › Choose stocks) is about the new selection, so there the map follows only the
  // selection, as on New portfolio: otherwise the portfolio's markets stay lit and framed, and a ticked stock neither
  // moves the camera nor lights its market.
  const choosingStocks = /\/stocks\/?$/.test(pathname)
  const held = (holdings.data?.holdings ?? []).filter((h) => h.quantity > 0).map((h) => h.symbol)
  useMapHighlight('portfolio', choosingStocks ? [] : countriesOf(held.length > 0 ? held : details.data?.settings.universe ?? []))
  const archive = useArchivePortfolio()
  const [recording, setRecording] = useState(false)
  const [editing, setEditing] = useState(false)
  const [confirmArchive, setConfirmArchive] = useState(false)
  const section = sectionOf(pathname, portfolio.id)
  const archived = portfolio.status === 'Archived'
  const ccy = portfolio.baseCurrency
  // The open tab scrolls into view on phones; a cut-off tab row fades at its edge.
  useScrollRow(tabsRef, section)

  async function toggleArchive() {
    try {
      await archive.mutateAsync({ id: portfolio.id, archive: !archived })
      toast.success(archived ? `“${portfolio.name}” restored` : `“${portfolio.name}” archived`, {
        description: archived ? 'It accepts transactions and runs again.' : 'Its history stays available; it accepts no changes until restored.',
      })
    } catch (e) {
      toast.error('Could not change the portfolio', { description: errorMessage(e) })
    }
    setConfirmArchive(false)
  }

  return (
    <section aria-label="Current portfolio" className="mb-6 space-y-4">
      <div className="flex flex-wrap items-start justify-between gap-3">
        <div className="min-w-0 space-y-1">
          <div className="flex flex-wrap items-center gap-2">
            <h1 className="heading-display truncate text-[1.8rem]">{portfolio.name}</h1>
            <Badge variant="outline" className="tabular">{ccy}</Badge>
            {archived && <Badge variant="secondary">Archived</Badge>}
            {portfolio.usesSimulatedData && <DataBadge kind="simulated" />}
            <PilotBadge portfolioId={portfolio.id} />
          </div>
          {portfolio.description && <p className="text-sm text-muted-foreground">{portfolio.description}</p>}
        </div>

        {/* Portfolios are switched in the sidebar (D-74). On phones Record transaction moves into More, so the tabs start higher. */}
        <div className="flex items-center gap-2">
          {!archived && <Button className="hidden sm:inline-flex" onClick={() => setRecording(true)}>Record transaction</Button>}
          <DropdownMenu>
            <DropdownMenuTrigger render={<Button variant="outline" aria-label="More portfolio actions" />}>More</DropdownMenuTrigger>
            <DropdownMenuContent align="end" className="w-56">
              {!archived && <DropdownMenuItem className="sm:hidden" onClick={() => setRecording(true)}>Record transaction</DropdownMenuItem>}
              <DropdownMenuItem onClick={() => setEditing(true)}>Rename or describe</DropdownMenuItem>
              <DropdownMenuSeparator />
              <DropdownMenuItem onClick={() => (archived ? void toggleArchive() : setConfirmArchive(true))}>
                {archived ? <>Restore</> : <>Archive</>}
              </DropdownMenuItem>
            </DropdownMenuContent>
          </DropdownMenu>
        </div>
      </div>

      {(portfolio.valuationProblems?.length ?? 0) > 0 && (
        <p role="status" className="text-xs text-warn">Value unavailable: {portfolio.valuationProblems!.join(' ')}</p>
      )}
      {portfolio.stalePositions > 0 && (
        <p role="status" className="text-xs text-warn">{portfolio.stalePositions} position{portfolio.stalePositions === 1 ? ' has a' : 's have'} stale prices; values may be out of date.</p>
      )}
      {archived && (
        <p role="status" className="rounded-md border bg-muted/50 px-3 py-2 text-sm">
          This portfolio is archived: its history is read-only. Restore it to record transactions or run optimizations.
        </p>
      )}

      <nav ref={tabsRef} aria-label="Portfolio sections" className="nav-scroll -mx-1 overflow-x-auto border-b">
        <ul className="flex min-w-max gap-0.5 px-1">
          {SECTIONS.map((s) => {
            const active = section === s.path
            return (
              <li key={s.path}>
                <NavHint hint={s.hint} side="bottom">
                  <Link
                    to={portfolioPath(portfolio.id, s.path || undefined)}
                    aria-current={active ? 'page' : undefined}
                    aria-description={s.hint}
                    className={cn(
                      'inline-flex border-b-2 px-3 py-2 text-sm whitespace-nowrap transition-colors focus-visible:rounded-t-md focus-visible:ring-2 focus-visible:ring-ring focus-visible:outline-none focus-visible:ring-inset',
                      active ? 'border-primary font-semibold text-foreground' : 'border-transparent text-muted-foreground hover:border-border hover:text-foreground',
                    )}
                  >
                    {s.label}
                  </Link>
                </NavHint>
              </li>
            )
          })}
        </ul>
      </nav>

      <TransactionDialog
        open={recording}
        onOpenChange={setRecording}
        portfolioId={portfolio.id}
        portfolioName={portfolio.name}
        currency={ccy}
        symbols={details.data?.settings.universe ?? []}
      />
      {editing && <DetailsDialog portfolio={portfolio} onClose={() => setEditing(false)} />}
      <AlertDialog open={confirmArchive} onOpenChange={setConfirmArchive}>
        <AlertDialogContent>
          <AlertDialogHeader>
            <AlertDialogTitle>Archive “{portfolio.name}”?</AlertDialogTitle>
            <AlertDialogDescription>
              Its holdings, transactions and optimization runs stay available to read. While archived it accepts no transactions, runs or
              proposals, and pending proposals are cancelled. You can restore it at any time.
            </AlertDialogDescription>
          </AlertDialogHeader>
          <AlertDialogFooter>
            <AlertDialogCancel>Cancel</AlertDialogCancel>
            <AlertDialogAction onClick={() => void toggleArchive()}>Archive</AlertDialogAction>
          </AlertDialogFooter>
        </AlertDialogContent>
      </AlertDialog>
    </section>
  )
}

function DetailsDialog({ portfolio, onClose }: { portfolio: PortfolioSummary; onClose: () => void }) {
  const update = useUpdatePortfolioDetails(portfolio.id)
  const [name, setName] = useState(portfolio.name)
  const [description, setDescription] = useState(portfolio.description ?? '')
  const [error, setError] = useState<string | null>(null)
  async function save(e: React.FormEvent) {
    e.preventDefault()
    if (!name.trim()) return setError('Enter a name.')
    try {
      await update.mutateAsync({ name: name.trim(), description: description.trim() || null })
      toast.success('Portfolio updated')
      onClose()
    } catch (err) {
      setError(errorMessage(err))
    }
  }
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent className="sm:max-w-md">
        <form onSubmit={save} className="space-y-4" noValidate>
          <DialogHeader>
            <DialogTitle>Rename or describe</DialogTitle>
            <DialogDescription>Changes only the name and description – not holdings, settings or history.</DialogDescription>
          </DialogHeader>
          <div className="space-y-1.5">
            <Label htmlFor="pf-name">Name</Label>
            <Input id="pf-name" maxLength={100} value={name} onChange={(e) => setName(e.target.value)} aria-invalid={!name.trim()} />
          </div>
          <div className="space-y-1.5">
            <Label htmlFor="pf-desc">Description (optional)</Label>
            <Input id="pf-desc" maxLength={500} value={description} onChange={(e) => setDescription(e.target.value)} />
          </div>
          {error && <p role="alert" className="text-sm text-destructive">{error}</p>}
          <DialogFooter>
            <Button type="button" variant="outline" onClick={onClose}>Cancel</Button>
            <Button type="submit" disabled={update.isPending}>Save</Button>
          </DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  )
}

/**
 * Old portfolio-less URLs (`/optimize`, `/holdings`, `/trades`, `/analytics`) and bookmarks: open the same section of the
 * most recently opened portfolio, or the portfolio list when there is none.
 */
export function ToCurrentPortfolio({ section }: { section: string }) {
  const { portfolioId, isLoading } = usePortfolioContext()
  const { search } = useLocation()
  if (isLoading) return <LoadingBlock height="h-96" />
  return <Navigate to={portfolioId ? `${portfolioPath(portfolioId, section)}${search}` : '/'} replace />
}

/**
 * `/machine-learning/:experimentId` (earlier URL): open the experiment inside its portfolio's ML Optimization; an
 * experiment without a portfolio opens in the current portfolio, where it can be linked.
 */
export function ExperimentRedirect() {
  const { experimentId = '' } = useParams()
  const experiment = useMlExperiment(experimentId)
  const { portfolioId, isLoading } = usePortfolioContext()
  if (experiment.error) {
    return (
      <EmptyState title="ML experiment not found"
        description="It may have been deleted, or the link does not belong to your account."
        action={<Button render={<Link to="/ml-optimize" />}>Open Pattern</Button>} />
    )
  }
  if (!experiment.data || isLoading) return <LoadingBlock height="h-96" />
  const target = experiment.data.summary.portfolioId ?? portfolioId
  return <Navigate to={target ? portfolioPath(target, `ml-optimize/${experimentId}`) : '/'} replace />
}

/** `/optimize/:runId`: a run belongs to exactly one portfolio – open it inside that portfolio's workspace. */
export function RunRedirect() {
  const { runId = '' } = useParams()
  const run = useRun(runId)
  if (run.error) {
    return (
      <EmptyState title="Optimization run not found"
        description="It may have been deleted with its portfolio, or the link does not belong to your account."
        action={<Button render={<Link to="/history" />}>Open Trace</Button>} />
    )
  }
  if (!run.data) return <LoadingBlock height="h-96" />
  return <Navigate to={portfolioPath(run.data.portfolioId, `optimize/${run.data.id}`)} replace />
}

/**
 * While a portfolio has a Matrix Pilot, every tab says so next to its name – the AI books trades on its own here – and
 * the badge leads to the Pilot tab with its kill switch (D-67).
 */
function PilotBadge({ portfolioId }: { portfolioId: string }) {
  const home = usePilotHome()
  const row = home.data?.portfolios.find((p) => p.portfolioId === portfolioId)
  if (!row?.pilotStatus) return null
  const status = row.running ? 'RUNNING' : row.pilotStatus === 'KillSwitched' ? 'KILL SWITCH' : row.pilotStatus.toUpperCase()
  const active = status === 'ACTIVE' || status === 'RUNNING'
  return (
    <Link to={pilotPath('performance', portfolioId)} title="AI-managed experimental portfolio – open its Pilot tab"
      className={cn('rounded-md border px-2 py-0.5 text-xs font-semibold hover:bg-muted', active ? 'border-gain/50 text-gain' : status === 'DISABLED' ? 'text-muted-foreground' : 'border-warn/50 text-warn')}>
      Matrix Pilot {status}
    </Link>
  )
}
