import { expect, test, type Page } from '@playwright/test'
import { ADMIN_STATE, acceptDownloadIfAsked, saveResult, validateAndSolve } from './helpers'

test.use({ storageState: ADMIN_STATE })

const sidebar = (page: Page) => page.getByRole('navigation', { name: 'Core sections' }).first()

async function runOptimization(page: Page, portfolioId: string, method: string, save = true) {
  await page.goto(`/portfolios/${portfolioId}/optimize`)
  await expect(page.getByRole('heading', { name: 'Math Optimization' })).toBeVisible()
  await page.getByRole('combobox', { name: 'Optimization method' }).click()
  await page.getByRole('option', { name: method }).click()
  await validateAndSolve(page)
  await expect(page).toHaveURL(new RegExp(`/portfolios/${portfolioId}/optimize/[0-9a-f-]{36}$`), { timeout: 120_000 })
  // Only successful runs can be backtested or compared.
  await expect(page.getByText('What your result means')).toBeVisible({ timeout: 30_000 })
  if (save) await saveResult(page)
}

/**
 * Both Review screens (D-76): every section on the page (no tabs) – secondary analyses folded with a summary and listed in
 * the jump bar (AMIR-68); what would change in figures above the allocation, its bars under the allocation table; no next
 * steps (they are on Trade); one folded reference box last, then Next.
 */
async function expectAllSectionsVisible(page: Page, sections: string[], screenshot: string) {
  await expect(page.getByRole('tab')).toHaveCount(0)
  await expect(page.getByRole('button', { name: /^What your result means/ })).toHaveAttribute('aria-expanded', 'false')
  for (const name of sections) await expect(page.getByRole('region', { name, exact: true })).toBeVisible()
  for (const name of sections) await expect(page.getByRole('navigation', { name: 'On this page' }).getByRole('link', { name, exact: true })).toBeVisible()
  await expect(page.getByRole('region', { name: 'Next steps' })).toHaveCount(0)
  await expect(page.getByText('The change', { exact: true })).toHaveCount(0)
  const change = await page.getByRole('group', { name: 'What would change' }).boundingBox()
  const allocation = await page.getByRole('region', { name: 'Allocation', exact: true }).boundingBox()
  const bars = await page.getByText('Change by stock', { exact: true }).boundingBox()
  const insights = await page.getByText('What your result means', { exact: true }).boundingBox()
  expect(change!.y).toBeLessThan(allocation!.y)
  expect(bars!.y).toBeGreaterThan(allocation!.y)
  expect(insights!.y).toBeGreaterThan(allocation!.y)
  // One reference box: interpretation (plain paragraphs, no badges) with inputs & methodology inside.
  const box = page.getByRole('button', { name: /^What your result means/ })
  await box.click()
  await expect(page.getByRole('region', { name: 'Inputs & methodology', exact: true })).toBeVisible()
  await expect(page.getByText('Calculated from the data.', { exact: true })).toBeVisible()
  await box.click()
  await expect(page.getByRole('link', { name: 'Next', exact: true })).toBeVisible()
  if (process.env.SCREENSHOT_DIR) await page.screenshot({ path: `${process.env.SCREENSHOT_DIR}/${screenshot}`, fullPage: true })
}

test('optimizations of one portfolio: Math and ML pages alike, backtest any optimization, compare math vs math', async ({ page }) => {
  test.setTimeout(300_000)
  // Sidebar: Lens with the portfolios below it, then Forge; a portfolio's sections are its tabs (D-74). Lens links the lists across portfolios.
  await page.goto('/')
  await expect(sidebar(page).getByRole('link').first()).toHaveText('Lens')
  await expect(sidebar(page).getByRole('link').last()).toHaveText('Forge')
  for (const tab of ['Solver', 'Pattern', 'Trace', 'Rewind', 'Arena']) await expect(sidebar(page).getByRole('link', { name: tab, exact: true })).toHaveCount(0)
  await expect(page.getByRole('region', { name: 'Across all portfolios' }).getByRole('link')).toHaveText(['Open Trace', 'Open Rewind', 'Open Arena'])

  // A portfolio with two mathematical optimizations.
  const name = `Strategies ${Date.now()}`
  await page.getByRole('link', { name: 'Forge a portfolio' }).first().click()
  await page.getByLabel('Name', { exact: true }).fill(name)
  const search = page.getByLabel('Search company name or ticker')
  for (const s of ['AAPL', 'MSFT', 'NVDA', 'JPM', 'XOM', 'JNJ']) {
    await search.fill(s)
    await page.getByRole('checkbox', { name: `Select ${s}` }).check()
  }
  await page.getByRole('button', { name: 'Forge portfolio' }).click()
  await expect(page).toHaveURL(/\/portfolios\/[0-9a-f-]{36}\?created=1$/)
  const portfolioId = page.url().match(/portfolios\/([0-9a-f-]{36})/)![1]
  await runOptimization(page, portfolioId, 'Minimum variance')
  // The second stays unsaved for now: a saved run opens only as a record in Trace (D-81), the steps belong to the unsaved one.
  await runOptimization(page, portfolioId, 'Equal weight', false)
  const eqResult = page.url()
  await expectAllSectionsVisible(page, ['Allocation', 'Efficient frontier', 'Correlation', 'Risk', 'In-sample figures'], 'math-optimization.png')
  await expect(page.getByText('Weight by sector', { exact: true })).toBeVisible()
  // Company names first (D-77): the allocation table shows the company above the ticker.
  await expect(page.getByRole('table', { name: 'Recommended allocation' }).getByRole('columnheader', { name: /Company/ })).toBeVisible()
  // Full screen adds a Watchlist column: each stock goes on (or off) the watchlist from there.
  await expect(page.getByRole('table', { name: 'Recommended allocation' }).getByRole('columnheader', { name: 'Watchlist' })).toHaveCount(0)
  await page.getByRole('region', { name: 'stocks in the allocation' }).getByRole('button', { name: 'Full screen' }).click()
  const full = page.getByRole('dialog', { name: 'Recommended allocation' })
  await expect(full.getByRole('columnheader', { name: 'Watchlist' })).toBeVisible()
  await full.getByRole('button', { name: 'Add JNJ to watchlist' }).click()
  await expect(full.getByRole('button', { name: 'Remove JNJ from watchlist' })).toBeVisible()
  await full.getByRole('button', { name: 'Remove JNJ from watchlist' }).click()
  await expect(full.getByRole('button', { name: 'Add JNJ to watchlist' })).toBeVisible()
  await page.keyboard.press('Escape')
  // Steps (D-79, D-80): the unsaved result is step 5 of seven; each step says only In process, Done or Waiting, Save waits.
  const steps = page.getByRole('navigation', { name: 'Steps' })
  const current = steps.locator('[aria-current="step"]')
  await expect(steps.getByRole('listitem')).toHaveCount(7)
  await expect(current).toContainText('Result')
  await expect(current).toContainText('In process')
  await expect(steps.getByRole('listitem').last()).toContainText('Waiting')
  await expect(steps).not.toContainText(/edit or start over|what would change/)
  await expect(steps.getByRole('progressbar', { name: 'Optimization progress' })).toBeVisible()
  const solverTabs = page.getByRole('navigation', { name: 'Solver sections' })
  await expect(solverTabs.getByRole('link')).toHaveText(['Optimizations', 'Arena', 'Trade', 'Trace'])
  // Model Selection, Stock Review and Mandate are three screens, filled with this run's settings; no earlier mandates.
  await steps.getByRole('link', { name: /Model Selection/ }).click()
  await expect(page).toHaveURL(new RegExp(`/portfolios/${portfolioId}/optimize\\?from=[0-9a-f-]{36}$`))
  await expect(current).toContainText('Model Selection')
  await expect(page.getByText('Model', { exact: true })).toBeVisible()
  await expect(page.getByRole('combobox', { name: 'Optimization method' })).toContainText('Equal weight')
  await expect(page.getByRole('list', { name: 'Earlier mandates' })).toHaveCount(0)
  // The Model card holds only the model (D-80); the portfolio's rules are on the Mandate screen.
  await expect(page.getByRole('combobox', { name: 'Benchmark' })).toHaveCount(0)
  await expect(page.getByLabel('Max weight per asset (%)')).toHaveCount(0)
  await page.getByRole('link', { name: 'Next', exact: true }).click()
  await expect(page).toHaveURL(/step=stocks/)
  await expect(page.getByRole('table', { name: 'Stocks in the universe' })).toBeVisible()
  await page.getByRole('link', { name: 'Next', exact: true }).click()
  await expect(page).toHaveURL(/step=mandate/)
  await expect(page.getByText('Mandate', { exact: true }).first()).toBeVisible()
  await expect(page.getByText('Restrictions', { exact: true })).toHaveCount(0)
  await expect(page.getByRole('combobox', { name: 'Benchmark' })).toBeVisible()
  await expect(page.getByLabel('Max weight per asset (%)')).toBeVisible()
  await expect(page.getByRole('button', { name: 'Validate', exact: true })).toBeVisible()
  await expect(page.getByRole('button', { name: 'Check setup' })).toHaveCount(0) // one button: Validate
  // Trace is Solver's own list: a row opens that run as a read-only record (D-81) – nothing runs from it.
  await solverTabs.getByRole('link', { name: 'Trace', exact: true }).click()
  await expect(page).toHaveURL(new RegExp(`/portfolios/${portfolioId}/optimize/trace$`))
  await expect(page.getByRole('table', { name: 'ML Optimizations of this portfolio' })).toHaveCount(0)
  await page.getByRole('table', { name: 'Math Optimizations of this portfolio' }).getByRole('row').filter({ hasText: 'Minimum variance' }).click()
  await expect(page).toHaveURL(new RegExp(`/portfolios/${portfolioId}/optimize/trace/[0-9a-f-]{36}$`))
  await expect(page.getByRole('heading', { level: 2, name: 'Minimum variance' })).toBeVisible()
  await expect(page.getByText('Saved record – read only')).toBeVisible()
  await expect(page.getByRole('link', { name: 'Next', exact: true })).toHaveCount(0)
  // The unsaved result: Result → Backtesting → Save (the last step) → Arena, each by Next; all on this optimization only.
  await page.goto(eqResult)
  await page.getByRole('link', { name: 'Next', exact: true }).click()
  await expect(page).toHaveURL(new RegExp(`/portfolios/${portfolioId}/optimize/[0-9a-f-]{36}/backtest$`))
  await expect(current).toContainText('Backtesting')
  await expect(page.getByRole('region', { name: 'Backtest an optimization' })).toContainText('Math · Equal Weight')
  await expect(page.getByRole('radiogroup', { name: 'Optimization' })).toHaveCount(0)
  await page.getByRole('link', { name: 'Next', exact: true }).click()
  await expect(page).toHaveURL(new RegExp(`/portfolios/${portfolioId}/optimize/[0-9a-f-]{36}/save$`))
  await page.getByRole('button', { name: 'Save Math Optimization' }).click()
  await expect(page.getByText('This Math Optimization is saved.')).toBeVisible({ timeout: 30_000 })
  await page.getByRole('link', { name: 'Next', exact: true }).click()
  await expect(page).toHaveURL(new RegExp(`/portfolios/${portfolioId}/optimize/[0-9a-f-]{36}/arena$`))
  await expect(solverTabs.locator('[aria-current="page"]')).toHaveText('Arena')
  await expect(steps).toHaveCount(0)
  // From Save the Arena form has this optimization as Strategy A (D-83).
  await expect(page.getByRole('combobox', { name: 'Strategy A' })).toContainText('Equal Weight')
  // Trade (D-84): a card to choose a saved optimization, then Create trade proposal; New trade proposal goes back.
  await solverTabs.getByRole('link', { name: 'Trade', exact: true }).click()
  await expect(page).toHaveURL(new RegExp(`/portfolios/${portfolioId}/optimize/trade$`))
  await expect(page.getByText('Create a trade proposal for an optimization')).toBeVisible()
  await expect(page.getByRole('button', { name: 'Create trade proposal' })).toBeDisabled()
  await page.getByRole('combobox', { name: 'Optimization' }).click()
  await page.getByRole('option', { name: /Minimum variance/ }).first().click()
  await page.getByRole('button', { name: 'Create trade proposal' }).click()
  await expect(page.getByRole('heading', { name: /^Trade proposal for Minimum variance/ })).toBeVisible({ timeout: 30_000 })
  await page.getByRole('button', { name: 'New trade proposal' }).click()
  await expect(page.getByText('Create a trade proposal for an optimization')).toBeVisible()
  if (process.env.SCREENSHOT_DIR) await page.screenshot({ path: `${process.env.SCREENSHOT_DIR}/math-trade.png`, fullPage: true })

  // ML Optimization: a tab of the same portfolio, same layout, the portfolio's universe by default.
  await page.getByRole('navigation', { name: 'Portfolio sections' }).getByRole('link', { name: 'Pattern', exact: true }).click()
  await expect(page).toHaveURL(new RegExp(`/portfolios/${portfolioId}/ml-optimize$`))
  await page.getByLabel('History (years)').fill('5')       // Model Selection
  await page.getByRole('navigation', { name: 'Steps' }).getByRole('link', { name: /Mandate/ }).click()
  await page.getByRole('button', { name: 'Learn patterns' }).click()
  await acceptDownloadIfAsked(page)
  await expect(page).toHaveURL(new RegExp(`/portfolios/${portfolioId}/ml-optimize/[0-9a-f-]{36}$`), { timeout: 120_000 })
  await expect(page.getByRole('region', { name: 'Allocation' })).toBeVisible({ timeout: 180_000 })
  await expectAllSectionsVisible(page, ['Model check', 'Allocation', 'Validation & test', 'Explainability'], 'ml-optimization.png')
  await expect(page.getByRole('navigation', { name: 'Steps' }).locator('[aria-current="step"]')).toContainText('Result')
  // Every feature of the model is explained in plain language – inside Explainability, folded since AMIR-68.
  await page.getByRole('button', { name: 'Explainability', exact: true }).click()
  await page.getByRole('button', { name: /^What the \d+ features mean/ }).click()
  await expect(page.getByRole('list', { name: 'Features of this model' }).getByRole('listitem').first()).toContainText('Why a model may use it')
  // Unsaved until Save (D-80): Trace does not list it yet.
  await expect(page.getByRole('navigation', { name: 'Steps' }).getByRole('listitem').last()).toContainText('Waiting')
  const mlResult = page.url()
  // Its Backtesting step names it at once (it waited for ever before the list included unsaved results).
  await page.goto(`${mlResult}/backtest`)
  await expect(page.getByRole('region', { name: 'Backtest an optimization' })).toContainText(/ML · /, { timeout: 15_000 })
  // The seven steps share one line.
  const items = page.getByRole('navigation', { name: 'Steps' }).getByRole('listitem')
  const tops = await Promise.all((await items.all()).map(async (li) => (await li.boundingBox())!.y))
  expect(new Set(tops).size).toBe(1)
  // The Arena opens on its form whatever the tab came from (D-83); only saved optimizations are offered there.
  await page.goto(`${mlResult}/arena`)
  await expect(page.getByRole('button', { name: 'Face off' })).toBeVisible()
  await page.goto(`/portfolios/${portfolioId}/ml-optimize/trace`)
  await expect(page.getByText('No ML Optimizations yet')).toBeVisible()
  await page.goto(mlResult)
  await saveResult(page)

  // Backtest: the box lists every optimization of the chosen portfolio; one is picked on its own (no custom strategy form).
  await page.goto('/')
  await page.getByRole('link', { name: 'Open Rewind' }).click()
  await expect(page.getByText('Custom strategy')).toHaveCount(0)
  const box = page.getByRole('region', { name: 'Backtest an optimization' })
  await box.getByRole('combobox', { name: 'Portfolio' }).click()
  await page.getByRole('option', { name: new RegExp(`^${name}`) }).click()
  const choices = box.getByRole('radiogroup', { name: 'Optimization' }).getByRole('radio')
  await expect(choices).toHaveCount(3)                                  // two Math runs and one ML Optimization
  await box.getByRole('button', { name: /^ML/ }).click()
  await expect(choices).toHaveCount(1)
  await box.getByRole('button', { name: /^All/ }).click()
  await choices.filter({ hasText: 'Minimum Variance' }).click()
  await expect(choices.filter({ hasText: 'Minimum Variance' })).toHaveAttribute('aria-checked', 'true')
  if (process.env.SCREENSHOT_DIR) await page.screenshot({ path: `${process.env.SCREENSHOT_DIR}/backtest-window.png` })
  await box.getByRole('button', { name: 'Rewind', exact: true }).click()
  await acceptDownloadIfAsked(page)
  await expect(page).toHaveURL(/\/backtest\/[0-9a-f-]{36}$/, { timeout: 120_000 })
  await expect(page.getByText(/Math: Minimum Variance/).first()).toBeVisible()
  // Monthly returns as the same grid as on View (D-85); the rebalance log folded until opened.
  await expect(page.getByText('Monthly returns', { exact: true })).toBeVisible({ timeout: 120_000 })
  const log = page.getByRole('button', { name: /^Rebalance log/ })
  await expect(log).toHaveAttribute('aria-expanded', 'false')
  await log.click()
  await expect(page.getByRole('table', { name: 'Rebalance log' })).toBeVisible()
  // Data notes, methodology and the hypothetical-results caveat share one folded box.
  await page.getByRole('button', { name: /^Data notes & methodology/ }).click()
  await expect(page.getByRole('region', { name: 'Methodology' })).toBeVisible()
  await expect(page.getByText(/survivorship bias/).first()).toBeVisible()
  if (process.env.SCREENSHOT_DIR) await page.screenshot({ path: `${process.env.SCREENSHOT_DIR}/backtest-result.png`, fullPage: true })

  // Comparison: two mathematical optimizations of the same portfolio (no hybrid – it needs one ML strategy).
  await page.goto('/')
  await page.getByRole('link', { name: 'Open Arena' }).click()
  await page.getByRole('combobox', { name: 'Portfolio' }).click()
  await page.getByRole('option', { name: new RegExp(`^${name}`) }).click()
  await page.getByRole('combobox', { name: 'Strategy A' }).click()
  await page.getByRole('option').filter({ hasText: 'Minimum Variance' }).click()
  await page.getByRole('combobox', { name: 'Strategy B' }).click()
  await page.getByRole('option').filter({ hasText: 'Equal Weight' }).click()
  await expect(page.getByRole('switch', { name: 'Add hybrid (ML screen + mean-variance)' })).toBeDisabled()
  if (process.env.SCREENSHOT_DIR) await page.screenshot({ path: `${process.env.SCREENSHOT_DIR}/comparison-form.png` })
  await page.getByRole('button', { name: 'Face off' }).click()
  await acceptDownloadIfAsked(page)
  await expect(page).toHaveURL(/\/strategy-comparison\/[0-9a-f-]{36}$/, { timeout: 120_000 })
  await expect(page.getByText(/^A: Minimum Variance/).first()).toBeVisible({ timeout: 180_000 })
  await expect(page.getByText(/^B: Equal Weight/).first()).toBeVisible()
  // Data notes are folded away until opened; the interpretation box is the last element of the page.
  for (const title of [/^Universe and data notes/, /^Strategies and methodology/, /^What the comparison shows/]) {
    const toggle = page.getByRole('button', { name: title })
    await expect(toggle).toHaveAttribute('aria-expanded', 'false')
    await toggle.click()
    await expect(toggle).toHaveAttribute('aria-expanded', 'true')
  }
  const notesBox = await page.getByRole('button', { name: /^Universe and data notes/ }).boundingBox()
  const insightsBox = await page.getByRole('button', { name: /^What the comparison shows/ }).boundingBox()
  expect(insightsBox!.y).toBeGreaterThan(notesBox!.y)
  await expect(page.getByText('Monthly returns', { exact: true })).toBeVisible()
  if (process.env.SCREENSHOT_DIR) await page.screenshot({ path: `${process.env.SCREENSHOT_DIR}/comparison-result.png`, fullPage: true })

  // No Rewind or Arena tab any more (D-77): the run's own Backtesting and Arena steps list its backtests and comparisons.
  const tabs = page.getByRole('navigation', { name: 'Portfolio sections' })
  await page.goto(`/portfolios/${portfolioId}`)
  await expect(tabs.getByRole('link')).toHaveText(['View', 'Solver', 'Pattern', 'Ledger'])
  const runList = (await (await page.request.get(`/api/v1/portfolios/${portfolioId}/optimization-runs?pageSize=20`)).json()) as { items: { id: string; objective: string }[] }
  const minVar = runList.items.find((r) => r.objective === 'MinimumVariance')!.id
  // A saved run is a read-only record in Trace (D-81): its Backtesting step leads there – saved backtests, no Rewind.
  await page.goto(`/portfolios/${portfolioId}/optimize/${minVar}/backtest`)
  await expect(page).toHaveURL(new RegExp(`/optimize/trace/${minVar}$`))
  await expect(page.getByText('Saved record – read only')).toBeVisible()
  await expect(page.getByRole('region', { name: 'Backtesting' }).getByText('Growth of capital (backtest)')).toBeVisible()   // full width, no list beside it (D-82)
  await expect(page.getByRole('button', { name: 'Rewind' })).toHaveCount(0)
  await expect(page.getByRole('link', { name: 'Edit mandate' })).toHaveCount(0)
  // Optimizations always starts a new optimization.
  await page.getByRole('navigation', { name: 'Solver sections' }).getByRole('link', { name: 'Optimizations' }).click()
  await expect(page).toHaveURL(new RegExp(`/portfolios/${portfolioId}/optimize$`))
  await page.goto(`/portfolios/${portfolioId}/optimize/${minVar}/arena`)
  // The Arena opens on its form (D-83): A and B are chosen first; an earlier comparison opens only when picked.
  await expect(page.getByRole('button', { name: 'Face off' })).toBeVisible()
  await expect(page.getByText(/^A: Minimum Variance/)).toHaveCount(0)
  await page.getByRole('combobox', { name: 'Or open an earlier comparison' }).click()
  await page.getByRole('option').first().click()
  await expect(page.getByRole('combobox', { name: 'Comparison' })).toBeVisible()
  await expect(page.getByText(/^A: Minimum Variance/).first()).toBeVisible({ timeout: 60_000 })
  await expect(page.getByRole('combobox', { name: 'Portfolio', exact: true })).toHaveCount(0)   // the portfolio is fixed here
  // Trace is a sub-tab of Solver and of Pattern (D-79), each with its own runs; the old URL leads to Solver's.
  await page.goto(`/portfolios/${portfolioId}/ml-optimize/trace`)
  await expect(page.getByRole('table', { name: 'ML Optimizations of this portfolio' }).getByRole('row')).toHaveCount(2)
  await expect(page.getByRole('table', { name: 'Math Optimizations of this portfolio' })).toHaveCount(0)
  await page.goto(`/portfolios/${portfolioId}/runs`)
  await expect(page).toHaveURL(new RegExp(`/portfolios/${portfolioId}/optimize/trace$`))
  await expect(page.getByRole('table', { name: 'Math Optimizations of this portfolio' }).getByRole('row')).toHaveCount(3)
  // Both lists are searchable and filterable in place (no pages).
  const mathRuns = page.getByRole('table', { name: 'Math Optimizations of this portfolio' }).getByRole('row')
  await page.getByRole('searchbox', { name: 'Search Math Optimizations' }).fill('minimum variance')
  await expect(mathRuns).toHaveCount(2)
  await page.getByRole('searchbox', { name: 'Search Math Optimizations' }).fill('')
  await page.getByRole('combobox', { name: 'Objective filter' }).click()
  await page.getByRole('option', { name: 'Equal weight', exact: true }).click()
  await expect(mathRuns).toHaveCount(2)
  await expect(page.getByRole('button', { name: 'Next page' })).toHaveCount(0)
  // A run is deleted with the bin in its row, after a confirmation.
  await page.getByRole('button', { name: /^Delete the Equal weight run of/ }).click()
  await page.getByRole('alertdialog').getByRole('button', { name: 'Delete' }).click()
  await expect(page.getByText('No matching runs')).toBeVisible()        // the filter still shows Equal weight only
  await page.getByRole('combobox', { name: 'Objective filter' }).click()
  await page.getByRole('option', { name: 'All objectives' }).click()
  await expect(mathRuns).toHaveCount(2)

  // Overview: the former Performance charts and the former Holdings page, each once; no efficient frontier any more.
  await tabs.getByRole('link', { name: 'View' }).click()
  await expect(tabs.getByRole('link', { name: 'Performance' })).toHaveCount(0)
  const vsBenchmark = await page.getByText('Growth of capital (recorded)', { exact: true }).boundingBox()
  const holdingsSection = page.getByRole('region', { name: 'Holdings', exact: true })
  await expect(holdingsSection).toBeVisible({ timeout: 30_000 })
  expect((await holdingsSection.boundingBox())!.y).toBeGreaterThan(vsBenchmark!.y)
  await expect(holdingsSection.getByRole('textbox', { name: 'Search holdings' })).toBeVisible()
  await expect(page.getByText(/^Efficient frontier/)).toHaveCount(0)
  await expect(tabs.getByRole('link', { name: 'Holdings' })).toHaveCount(0)
  for (const name of ['Value', 'Returns', 'Risk', 'Performance', 'Weights', 'Activity']) await expect(page.getByRole('region', { name, exact: true })).toBeVisible()
  // Summary first (AMIR-68): risk, history and older allocations folded; the jump bar lists and opens them.
  const jump = page.getByRole('navigation', { name: 'On this page' })
  await expect(page.getByRole('button', { name: 'Risk', exact: true })).toHaveAttribute('aria-expanded', 'false')
  await jump.getByRole('link', { name: 'Risk', exact: true }).click()
  await expect(page.getByRole('button', { name: 'Risk', exact: true })).toHaveAttribute('aria-expanded', 'true')
  await expect(page.getByText('Risk figures', { exact: true })).toBeVisible()        // this portfolio holds nothing: figures, no contribution chart
  // Background map: this US-only portfolio lights New York only; the portfolio list lights every exchange city.
  const map = page.getByTestId('world-map')
  await expect(map.locator('[data-country="US"]')).toHaveAttribute('data-state', 'lit')
  await expect(map.locator('[data-country="JP"]')).toHaveAttribute('data-state', 'idle')
  if (process.env.SCREENSHOT_DIR) await page.screenshot({ path: `${process.env.SCREENSHOT_DIR}/overview.png`, fullPage: true })
  await page.goto('/')
  await expect(map.locator('[data-state="lit"]')).toHaveCount(45)                    // every exchange city of the 45 markets (8 ready in advance, D-91)
})

test('Math Optimization: market ranges set on the bars, too tight, made to fit and shown with the run (AMIR-66)', async ({ page }) => {
  test.setTimeout(180_000)
  await page.goto('/')
  await page.getByRole('link', { name: 'Forge a portfolio' }).first().click()
  await page.getByLabel('Name', { exact: true }).fill(`Country limits ${Date.now()}`)
  const search = page.getByLabel('Search company name or ticker')
  for (const s of ['AAPL', 'MSFT', 'SAP.DE', 'SIE.DE']) {
    await search.fill(s)
    await page.getByRole('checkbox', { name: `Select ${s}` }).check()
  }
  await page.getByRole('button', { name: 'Forge portfolio' }).click()
  await expect(page).toHaveURL(/\/portfolios\/[0-9a-f-]{36}\?created=1$/)
  const portfolioId = page.url().match(/portfolios\/([0-9a-f-]{36})/)![1]

  await page.goto(`/portfolios/${portfolioId}/optimize`)
  // Model Selection first; the ranges are on the Mandate screen (D-79), the form keeps the method on the way.
  await page.getByRole('combobox', { name: 'Optimization method' }).click()
  await page.getByRole('option', { name: 'Minimum variance' }).click()
  await page.getByRole('navigation', { name: 'Steps' }).getByRole('link', { name: /Mandate/ }).click()
  // Both markets at most 40 %: 80 % of the 99 % to invest – Validate is blocked until Make it fit raises both to 50 %.
  for (const market of ['United States', 'Germany']) {
    const end = page.getByRole('slider', { name: `${market} maximum` })
    await end.focus()
    for (let i = 0; i < 6; i++) await end.press('PageDown')
    await expect(end).toHaveAttribute('aria-valuenow', '40')
  }
  const markets = page.getByRole('region', { name: 'Markets limits' })
  await expect(markets.getByRole('status')).toContainText('19 points short')
  await expect(page.getByRole('button', { name: 'Validate', exact: true })).toBeDisabled()
  if (process.env.SCREENSHOT_DIR) await page.screenshot({ path: `${process.env.SCREENSHOT_DIR}/group-ranges.png`, fullPage: true })
  // The section's own Make it fit (the setup check has one for every section at once, AMIR-67).
  await expect(page.getByRole('region', { name: 'Setup check' }).getByRole('button', { name: 'Make it fit' })).toBeVisible()
  await markets.getByRole('button', { name: 'Make it fit' }).click()
  await expect(page.getByRole('slider', { name: 'Germany maximum' })).toHaveAttribute('aria-valuenow', '50')
  await expect(page.getByRole('button', { name: 'Validate', exact: true })).toBeEnabled()
  await validateAndSolve(page)
  await expect(page).toHaveURL(new RegExp(`/portfolios/${portfolioId}/optimize/[0-9a-f-]{36}$`), { timeout: 120_000 })
  await expect(page.getByText('What your result means')).toBeVisible({ timeout: 30_000 })
  await page.getByRole('button', { name: /^What your result means/ }).click()
  await expect(page.getByRole('region', { name: 'Inputs & methodology', exact: true })).toContainText('Germany ≤ 50 %, United States ≤ 50 %')
})

test('Math Optimization: the setup check blocks a nested clash, Apply fixes it, then Solve (AMIR-67)', async ({ page }) => {
  test.setTimeout(180_000)
  await page.goto('/')
  await page.getByRole('link', { name: 'Forge a portfolio' }).first().click()
  await page.getByLabel('Name', { exact: true }).fill(`Setup check ${Date.now()}`)
  const search = page.getByLabel('Search company name or ticker')
  for (const s of ['AAPL', 'MSFT', 'SAP.DE', 'SIE.DE']) {
    await search.fill(s)
    await page.getByRole('checkbox', { name: `Select ${s}` }).check()
  }
  await page.getByRole('button', { name: 'Forge portfolio' }).click()
  await expect(page).toHaveURL(/\/portfolios\/[0-9a-f-]{36}\?created=1$/)
  const portfolioId = page.url().match(/portfolios\/([0-9a-f-]{36})/)![1]

  await page.goto(`/portfolios/${portfolioId}/optimize`)
  // Minimum variance: the clash below is about limits, not returns – with simulated prices Maximum Sharpe can be undefined
  // (no allowed portfolio above the risk-free rate), which would block the check for another reason.
  await page.getByRole('combobox', { name: 'Optimization method' }).click()
  await page.getByRole('option', { name: 'Minimum variance' }).click()
  // Layout (D-79): the Mandate screen holds the ranges (card "Mandate"), then Validate – no Solve there, no model fields.
  await page.getByRole('navigation', { name: 'Steps' }).getByRole('link', { name: /Mandate/ }).click()
  await expect(page).toHaveURL(/step=mandate/)
  await expect(page.getByRole('button', { name: 'Validate', exact: true })).toBeVisible()
  const card = (name: string) => page.getByText(name, { exact: true }).first().boundingBox().then((b) => b!.y)
  expect(await card('Mandate')).toBeLessThan(await card('Validate'))
  await expect(page.getByRole('combobox', { name: 'Optimization method' })).toHaveCount(0)
  await expect(page.getByRole('button', { name: 'Solve', exact: true })).toHaveCount(0)
  const solve = page.getByRole('button', { name: 'Validate', exact: true })
  // A fresh stack has no prices for the German stocks: the check leaves them out and offers to fetch them.
  const check = page.getByRole('region', { name: 'Setup check' })
  const fetch = check.getByRole('button', { name: /^Fetch prices for/ })
  await expect(check.getByRole('status')).not.toHaveText(/Not checked yet|Checking|Changed/, { timeout: 30_000 })
  if (await fetch.count() > 0) {
    await fetch.click()
    await expect(fetch).toBeHidden({ timeout: 60_000 })
  }
  // United States at least 60 % while USD (all US stocks) is at most 40 %: each kind fits alone, together they cannot.
  const us = page.getByRole('slider', { name: 'United States minimum' })
  await us.focus()
  for (let i = 0; i < 6; i++) await us.press('PageUp')
  await expect(us).toHaveAttribute('aria-valuenow', '60')
  const usd = page.getByRole('slider', { name: 'USD maximum' })
  await usd.focus()
  for (let i = 0; i < 6; i++) await usd.press('PageDown')
  await expect(usd).toHaveAttribute('aria-valuenow', '40')

  await expect(check.getByRole('status')).toHaveText('Blocked', { timeout: 30_000 })
  await expect(check).toContainText('needs at least 60')
  await expect(solve).toBeDisabled()
  if (process.env.SCREENSHOT_DIR) await page.screenshot({ path: `${process.env.SCREENSHOT_DIR}/setup-check.png`, fullPage: true })
  // The fix changes the form only when clicked: the minimum goes down to what USD allows.
  await check.getByRole('button', { name: /^Apply: country US at least 40/ }).click()
  await expect(us).toHaveAttribute('aria-valuenow', '40')
  await expect(check.getByRole('status')).toHaveText(/^Ready/, { timeout: 30_000 })
  await expect(solve).toBeEnabled()
  await validateAndSolve(page)
  await expect(page).toHaveURL(new RegExp(`/portfolios/${portfolioId}/optimize/[0-9a-f-]{36}$`), { timeout: 120_000 })
  await expect(page.getByText('What your result means')).toBeVisible({ timeout: 30_000 })
})
