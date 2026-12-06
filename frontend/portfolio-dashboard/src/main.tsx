import { StrictMode, lazy } from 'react'
import { createRoot } from 'react-dom/client'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { Navigate, createBrowserRouter, RouterProvider } from 'react-router'
import { Toaster } from '@/components/ui/sonner'
import { TooltipProvider } from '@/components/ui/tooltip'
import { AppShell } from '@/components/app-shell'
import { IntroGate } from '@/components/globe-intro'
import { RequireAdministrator, RequireApprovedUser } from '@/components/route-guards'
import { ApiError } from '@/lib/api'
import { AuthProvider } from '@/lib/auth'
import { SelectionProvider } from '@/lib/selection'
import { installStaleBundleReload } from '@/lib/stale-bundle'
import { ThemeProvider } from '@/lib/theme'
import './index.css'

// Route-level code splitting keeps the initial bundle small.
const OverviewPage = lazy(() => import('@/pages/overview').then((m) => ({ default: m.OverviewPage })))
const PortfoliosPage = lazy(() => import('@/pages/portfolios').then((m) => ({ default: m.PortfoliosPage })))
const PortfolioWorkspace = lazy(() => import('@/pages/portfolio-workspace').then((m) => ({ default: m.PortfolioWorkspace })))
const ToCurrentPortfolio = lazy(() => import('@/pages/portfolio-workspace').then((m) => ({ default: m.ToCurrentPortfolio })))
const RunRedirect = lazy(() => import('@/pages/portfolio-workspace').then((m) => ({ default: m.RunRedirect })))
const OptimizePage = lazy(() => import('@/pages/optimize').then((m) => ({ default: m.OptimizePage })))
const ChooseStocksPage = lazy(() => import('@/pages/choose-stocks').then((m) => ({ default: m.ChooseStocksPage })))
const TradesPage = lazy(() => import('@/pages/trades').then((m) => ({ default: m.TradesPage })))
const BacktestPage = lazy(() => import('@/pages/backtest').then((m) => ({ default: m.BacktestPage })))
const MarketDataPage = lazy(() => import('@/pages/market-data').then((m) => ({ default: m.MarketDataPage })))
const SettingsPage = lazy(() => import('@/pages/settings').then((m) => ({ default: m.SettingsPage })))
const StocksPage = lazy(() => import('@/pages/stocks').then((m) => ({ default: m.StocksPage })))
const StockPage = lazy(() => import('@/pages/stock').then((m) => ({ default: m.StockPage })))
const WatchlistPage = lazy(() => import('@/pages/watchlist').then((m) => ({ default: m.WatchlistPage })))
const NewsPage = lazy(() => import('@/pages/news').then((m) => ({ default: m.NewsPage })))
const RealityCheckPage = lazy(() => import('@/pages/reality-check').then((m) => ({ default: m.RealityCheckPage })))
const HistoryPage = lazy(() => import('@/pages/history').then((m) => ({ default: m.HistoryPage })))
const MlOptimizePage = lazy(() => import('@/pages/machine-learning').then((m) => ({ default: m.MlOptimizePage })))
const ExperimentRedirect = lazy(() => import('@/pages/portfolio-workspace').then((m) => ({ default: m.ExperimentRedirect })))
const StrategyComparisonPage = lazy(() => import('@/pages/strategy-comparison').then((m) => ({ default: m.StrategyComparisonPage })))
const AdminUsersPage = lazy(() => import('@/pages/admin').then((m) => ({ default: m.AdminUsersPage })))
const AdminSettingsPage = lazy(() => import('@/pages/admin').then((m) => ({ default: m.AdminSettingsPage })))
const AdminOverviewPage = lazy(() => import('@/pages/admin-overview').then((m) => ({ default: m.AdminOverviewPage })))
const LearnIndexPage = lazy(() => import('@/pages/learn').then((m) => ({ default: m.LearnIndexPage })))
const StrategyGuidePage = lazy(() => import('@/pages/learn').then((m) => ({ default: m.StrategyGuidePage })))
const GlossaryPage = lazy(() => import('@/pages/learn').then((m) => ({ default: m.GlossaryPage })))
const LoginPage = lazy(() => import('@/pages/auth').then((m) => ({ default: m.LoginPage })))
const RegisterPage = lazy(() => import('@/pages/auth').then((m) => ({ default: m.RegisterPage })))
const AccountStatusPage = lazy(() => import('@/pages/auth').then((m) => ({ default: m.AccountStatusPage })))
const ChoosePasswordPage = lazy(() => import('@/pages/auth').then((m) => ({ default: m.ChoosePasswordPage })))
const NotFoundPage = lazy(() => import('@/pages/not-found').then((m) => ({ default: m.NotFoundPage })))

const queryClient = new QueryClient({
  defaultOptions: {
    queries: {
      staleTime: 30_000,
      refetchOnWindowFocus: false,
      retry: (count, error) => !(error instanceof ApiError && error.status >= 400 && error.status < 500) && count < 2,
    },
  },
})

const router = createBrowserRouter([
  { path: '/login', element: <LoginPage /> },
  { path: '/register', element: <RegisterPage /> },
  { path: '/account', element: <AccountStatusPage /> },
  { path: '/choose-password', element: <ChoosePasswordPage /> },
  {
    // Everything below requires an approved account; the server enforces the same rules on every request.
    element: <RequireApprovedUser />,
    children: [
      {
        element: <AppShell />,
        children: [
          // Overview: all of the user's portfolios. Each portfolio has its own workspace with its id in the URL.
          { path: '/', element: <PortfoliosPage /> },
          // Lens lives at /; the plural path some people type or bookmark leads there too (AMIR-68).
          { path: '/portfolios', element: <Navigate to="/" replace /> },
          {
            path: '/portfolios/:portfolioId',
            element: <PortfolioWorkspace />,
            children: [
              { index: true, element: <OverviewPage /> },
              { path: 'optimize', element: <OptimizePage /> },
              // The stock list of New portfolio without the creation form, to choose an optimization's universe.
              { path: 'optimize/stocks', element: <ChooseStocksPage section="optimize" /> },
              { path: 'ml-optimize/stocks', element: <ChooseStocksPage section="ml-optimize" /> },
              // Solver's sub-tabs (D-79): Arena and Trade open the latest successful optimization, Trace its runs.
              { path: 'optimize/arena', element: <OptimizePage stage="arena" /> },
              { path: 'optimize/trade', element: <OptimizePage stage="trade" /> },
              { path: 'optimize/trace', element: <OptimizePage stage="trace" /> },
              { path: 'optimize/trace/:runId', element: <OptimizePage stage="record" /> },
              { path: 'optimize/:runId', element: <OptimizePage /> },
              { path: 'optimize/:runId/backtest', element: <OptimizePage stage="backtest" /> },
              { path: 'optimize/:runId/save', element: <OptimizePage stage="save" /> },
              { path: 'optimize/:runId/arena', element: <OptimizePage stage="arena" /> },
              { path: 'optimize/:runId/trade', element: <OptimizePage stage="trade" /> },
              { path: 'ml-optimize', element: <MlOptimizePage /> },
              { path: 'ml-optimize/arena', element: <MlOptimizePage stage="arena" /> },
              { path: 'ml-optimize/trade', element: <MlOptimizePage stage="trade" /> },
              { path: 'ml-optimize/trace', element: <MlOptimizePage stage="trace" /> },
              { path: 'ml-optimize/trace/:experimentId', element: <MlOptimizePage stage="record" /> },
              { path: 'ml-optimize/:experimentId', element: <MlOptimizePage /> },
              { path: 'ml-optimize/:experimentId/backtest', element: <MlOptimizePage stage="backtest" /> },
              { path: 'ml-optimize/:experimentId/save', element: <MlOptimizePage stage="save" /> },
              { path: 'ml-optimize/:experimentId/arena', element: <MlOptimizePage stage="arena" /> },
              { path: 'ml-optimize/:experimentId/trade', element: <MlOptimizePage stage="trade" /> },
              // The old Matrix Pilot tab was removed (D-88): its addresses open the portfolio's View.
              { path: 'pilot', element: <Navigate to=".." relative="path" replace /> },
              { path: 'pilot/:section', element: <Navigate to="../.." relative="path" replace /> },
              { path: 'transactions', element: <TradesPage /> },
              // Trace moved under Solver and Pattern (D-79).
              { path: 'runs', element: <Navigate to="../optimize/trace" relative="path" replace /> },
              { path: 'backtest', element: <BacktestPage /> },
              { path: 'backtest/:backtestId', element: <BacktestPage /> },
              { path: 'comparison', element: <StrategyComparisonPage /> },
              { path: 'comparison/:comparisonId', element: <StrategyComparisonPage /> },
              // Performance (value, returns, risk, allocation, efficient frontier) is part of the Overview since 2026-10-24.
              { path: 'performance', element: <Navigate to=".." relative="path" replace /> },
              // Holdings (cards, currency exposure, positions table) are part of the Overview since 2026-10-26.
              { path: 'holdings', element: <Navigate to=".." relative="path" replace /> },
            ],
          },
          // The old Matrix Pilot pages were removed (D-88); their addresses open Lens.
          { path: '/pilot', element: <Navigate to="/" replace /> },
          { path: '/pilot/*', element: <Navigate to="/" replace /> },
          { path: '/research/*', element: <Navigate to="/" replace /> },
          { path: '/stocks', element: <StocksPage /> },
          { path: '/stocks/:symbol', element: <StockPage /> },
          { path: '/watchlist', element: <WatchlistPage /> },
          { path: '/news', element: <NewsPage /> },
          // Earlier portfolio-less URLs keep working: they open the section of the right portfolio.
          { path: '/holdings', element: <ToCurrentPortfolio section="" /> },
          { path: '/optimize', element: <ToCurrentPortfolio section="optimize" /> },
          { path: '/optimize/:runId', element: <RunRedirect /> },
          { path: '/history', element: <HistoryPage /> },
          { path: '/reality-check/:runId', element: <RealityCheckPage /> },
          // ML Optimization belongs to a portfolio like Math Optimization; earlier URLs open it inside the right portfolio.
          { path: '/ml-optimize', element: <ToCurrentPortfolio section="ml-optimize" /> },
          { path: '/machine-learning', element: <ToCurrentPortfolio section="ml-optimize" /> },
          { path: '/machine-learning/:experimentId', element: <ExperimentRedirect /> },
          { path: '/strategy-comparison', element: <StrategyComparisonPage /> },
          { path: '/strategy-comparison/:comparisonId', element: <StrategyComparisonPage /> },
          { path: '/trades', element: <ToCurrentPortfolio section="transactions" /> },
          { path: '/analytics', element: <ToCurrentPortfolio section="" /> },
          { path: '/backtest', element: <BacktestPage /> },
          { path: '/backtest/:backtestId', element: <BacktestPage /> },
          { path: '/market-data', element: <MarketDataPage /> },
          // Market Data pages: Stocks (above), ETFs, Indexes and Currencies – one shared search-and-paging table.
          { path: '/market-data/:section', element: <MarketDataPage /> },
          { path: '/settings', element: <SettingsPage /> },
          { path: '/learn', element: <LearnIndexPage /> },
          { path: '/learn/glossary', element: <GlossaryPage /> },
          { path: '/learn/:strategyId', element: <StrategyGuidePage /> },
          {
            element: <RequireAdministrator />,
            children: [
              { path: '/admin', element: <AdminOverviewPage /> },
              { path: '/admin/users', element: <AdminUsersPage /> },
              { path: '/admin/settings', element: <AdminSettingsPage /> },
            ],
          },
          { path: '*', element: <NotFoundPage /> },
        ],
      },
    ],
  },
])

installStaleBundleReload()

createRoot(document.getElementById('root')!).render(
  <StrictMode>
    <ThemeProvider>
    <QueryClientProvider client={queryClient}>
      <TooltipProvider delay={200}>
        <AuthProvider>
          <IntroGate>
            <SelectionProvider>
              <RouterProvider router={router} />
            </SelectionProvider>
          </IntroGate>
        </AuthProvider>
      </TooltipProvider>
      {/* Bottom left: the actions of a page (Next, Save, Review & execute) are on the right, and a toast pauses while the
          pointer is over it – at the bottom right it hid Next (2026-12-04). */}
      <Toaster richColors position="bottom-left" />
    </QueryClientProvider>
    </ThemeProvider>
  </StrictMode>,
)
