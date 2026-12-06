import { expect, test, type Page } from '@playwright/test'
import { admin, approve, register, requireAdminCredentials, signIn, signOut, strongPassword, uniqueEmail } from './helpers'

// Journeys D (watchlist) and E (financial news) for a newly approved student, on the e2e stack's simulated data.
test.beforeAll(requireAdminCredentials)

async function newStudent(page: Page) {
  const email = uniqueEmail('watcher')
  await register(page, 'E2E Watcher', email)
  await signIn(page, admin.email, admin.password)
  await approve(page, email)
  await signOut(page)
  await signIn(page, email, strongPassword)
  return email
}

test('watchlist: add, inspect history and news, persist across sign-in, remove', async ({ page }) => {
  test.setTimeout(120_000)
  const email = await newStudent(page)

  await page.getByRole('navigation', { name: 'Primary' }).getByRole('link', { name: 'Radar' }).click()
  await expect(page.getByText('Your watchlist is empty')).toBeVisible()
  await page.getByLabel('Search stocks, ETFs and indexes to add').fill('Apple')
  await page.getByRole('listitem').filter({ hasText: 'AAPL' }).getByRole('button', { name: 'Add' }).click()
  await expect(page.getByText('AAPL added to your watchlist')).toBeVisible()
  const row = page.getByRole('link', { name: /\(AAPL\)$/ })
  await expect(row).toBeVisible()
  await expect(page.getByText(/of 100 slots used/)).toBeVisible()

  // Period change follows the selected range.
  await page.getByRole('radiogroup', { name: 'Change period' }).getByRole('radio', { name: '1Y' }).click()
  await expect(page.getByRole('img', { name: /AAPL .* over 1Y/ })).toBeVisible()

  // Security page: price with provenance, history ranges (1D honestly unsupported), company news and event comparison.
  await row.click()
  await expect(page).toHaveURL(/\/stocks\/AAPL$/)
  await expect(page.getByText(/SIMULATED/).first()).toBeVisible()
  const ranges = page.getByRole('radiogroup', { name: 'Time range' })
  await ranges.getByRole('radio', { name: '3M' }).click()
  await expect(page.getByText(/Change 3M:/)).toBeVisible()
  await ranges.getByRole('radio', { name: '1D' }).click()
  await expect(page.getByText(/Intraday prices are not stored/)).toBeVisible()

  await expect(page.getByRole('heading', { name: 'Company news' })).toBeVisible()
  const story = page.getByRole('article', { name: 'SIMULATED: Apple Inc. reports quarterly earnings' })
  await expect(story).toBeVisible()
  await expect(story.getByText(/also reported by Simulated Daily/)).toBeVisible()
  await story.getByRole('button', { name: /^Compare Apple.* price movement around this article$/ }).click()
  const dialog = page.getByRole('dialog')
  await expect(dialog.getByText(/Event and price-movement comparison · AAPL/)).toBeVisible()
  await expect(dialog.getByText(/Reference close \(before publication\)/)).toBeVisible()
  await expect(dialog.getByText(/not evidence that the article caused the move/)).toBeVisible()
  await page.keyboard.press('Escape')

  // Persistence across sign-out/sign-in.
  await signOut(page)
  await signIn(page, email, strongPassword)
  await page.goto('/watchlist')
  await expect(page.getByRole('link', { name: /\(AAPL\)$/ })).toBeVisible()

  await page.getByRole('button', { name: 'Remove AAPL from watchlist' }).click()
  await expect(page.getByText('Your watchlist is empty')).toBeVisible()
})

test('watchlist and Atlas: an index can be watched and opens its own page, not selectable (AMIR-71)', async ({ page }) => {
  test.setTimeout(120_000)
  await newStudent(page)

  // Radar finds the index by its ticker and says what it is.
  await page.goto('/watchlist')
  await page.getByLabel('Search stocks, ETFs and indexes to add').fill('GDAXI')
  const result = page.getByRole('listitem').filter({ hasText: '^GDAXI' })
  await expect(result.getByText(/^Index · /)).toBeVisible()
  await result.getByRole('button', { name: 'Add' }).click()
  await expect(page.getByText('^GDAXI added to your watchlist')).toBeVisible()

  // Its page: what it tracks, the price history, watchable, but never "Add to selection".
  await page.getByRole('link', { name: /\(\^GDAXI\)$/ }).click()
  await expect(page).toHaveURL(/\/stocks\/%5EGDAXI$/)
  await expect(page.getByText(/tracks DAX – /)).toBeVisible()
  await expect(page.getByText(/An index measures a market/)).toBeVisible()
  await expect(page.getByRole('button', { name: 'Add to selection' })).toHaveCount(0)
  await expect(page.getByRole('link', { name: 'Back to Radar' })).toBeVisible()

  // From Atlas the name opens the same page and leads back to the tab it came from.
  await page.goto('/market-data/indexes')
  await page.getByRole('link', { name: /\(\^GDAXI\)$/ }).click()
  await expect(page).toHaveURL(/\/stocks\/%5EGDAXI$/)
  await page.getByRole('link', { name: 'Back to Atlas' }).click()
  await expect(page).toHaveURL(/\/market-data\/indexes$/)
})


test('watchlist: a row opens the stock; previous/next step through the watchlist', async ({ page }) => {
  test.setTimeout(120_000)
  await newStudent(page)
  await page.getByRole('navigation', { name: 'Primary' }).getByRole('link', { name: 'Radar' }).click()
  for (const [term, symbol] of [['Apple', 'AAPL'], ['Microsoft', 'MSFT']]) {
    await page.getByLabel('Search stocks, ETFs and indexes to add').fill(term)
    await page.getByRole('listitem').filter({ hasText: symbol }).getByRole('button', { name: 'Add' }).click()
    await expect(page.getByText(`${symbol} added to your watchlist`)).toBeVisible()
  }
  await expect(page.getByRole('button', { name: 'Details', exact: true })).toHaveCount(0)
  const rows = page.locator('[data-testid^="watch-row-"]')
  await expect(rows).toHaveCount(2)
  const order = await rows.evaluateAll((els) => els.map((r) => r.getAttribute('data-testid')!.replace('watch-row-', '')))
  const [first, second] = order

  // The row's own controls keep their function and do not open the page.
  await page.getByRole('button', { name: `Refresh price of ${first}` }).click()
  await expect(page).toHaveURL(/\/watchlist$/)

  // A click on the row itself (its exchange/currency line) opens the stock page.
  await page.getByTestId(`watch-row-${first}`).getByText(/ · USD$/).first().click()
  await expect(page).toHaveURL(new RegExp(`/stocks/${first}$`))
  // Opened from Radar, only Radar is highlighted – not View and its Forge section (AMIR-55, D-69).
  const primary = page.getByRole('navigation', { name: 'Primary' })
  const onlyRadar = async () => {
    await expect(primary.getByRole('link', { name: 'Radar' })).toHaveAttribute('aria-current', 'true')
    await expect(primary.getByRole('link', { name: 'Core' })).not.toHaveAttribute('aria-current')
    await expect(page.getByRole('navigation', { name: 'Core sections' }).first().locator('[aria-current]')).toHaveCount(0)
  }
  await onlyRadar()
  const nav = page.getByRole('navigation', { name: 'Watchlist navigation' })
  await expect(nav.getByText('1 of 2')).toBeVisible()
  await expect(nav.getByRole('button', { name: 'Previous stock' })).toBeDisabled()
  // One card: price history first, accounting and analyst data on their tabs (AMIR-59; simulated figures). A US listing
  // also has rating changes.
  await expect(page.getByRole('tab', { name: 'Price history' })).toHaveAttribute('aria-selected', 'true')
  await page.getByRole('tab', { name: 'Accounting' }).click()
  await expect(page.getByRole('table', { name: new RegExp(`^Income statement of ${first}, fiscal years`) })).toBeVisible({ timeout: 30_000 })
  await page.getByRole('tab', { name: 'Analyst data' }).click()
  await expect(page.getByRole('table', { name: 'Analyst rating changes' }).getByText('Simulated Research')).toBeVisible({ timeout: 30_000 })
  await page.getByRole('tab', { name: 'Accounting' }).click() // the tab stays while stepping to the next stock

  await nav.getByRole('link', { name: `Next stock: ${second}` }).click()
  await expect(page).toHaveURL(new RegExp(`/stocks/${second}$`))
  // Name before ticker, as in the stock-detail panel (D-81): "Microsoft · MSFT".
  await expect(page.getByRole('heading', { name: new RegExp(`· ${second}$`) })).toBeVisible()
  await expect(nav.getByText('2 of 2')).toBeVisible()
  await onlyRadar() // stepping keeps the area
  await expect(page.getByRole('table', { name: new RegExp(`^Income statement of ${second}, fiscal years`) })).toBeVisible({ timeout: 30_000 })
  await page.reload()
  await onlyRadar() // and so does a reload
  await expect(nav.getByRole('button', { name: 'Next stock' })).toBeDisabled()
  // The chosen tab lives in the page, so a reload starts again on the price history.
  await expect(page.getByRole('tab', { name: 'Price history' })).toHaveAttribute('aria-selected', 'true')

  await nav.getByRole('link', { name: `Previous stock: ${first}` }).click()
  await expect(page).toHaveURL(new RegExp(`/stocks/${first}$`))
})

test('financial news: five feeds with their own rules, stories, sources and attribution', async ({ page }) => {
  await newStudent(page)
  await page.getByRole('navigation', { name: 'Primary' }).getByRole('link', { name: 'Wire' }).click()
  await expect(page.getByRole('heading', { name: 'Financial news' })).toBeVisible()

  // Each tab asks its own endpoint (not one query with another label).
  const asked = (feed: string) => page.waitForResponse((r) => r.url().includes(`/api/v1/news/${feed}`) && r.status() === 200)
  const macroResponse = asked('macro')
  await page.getByRole('tab', { name: 'Macroeconomic' }).click()
  await macroResponse
  const macro = page.getByRole('article', { name: 'SIMULATED: Central bank leaves interest rates unchanged' })
  await expect(macro).toBeVisible()
  await expect(macro.getByText('Official source')).toBeVisible()
  await expect(macro.getByText(/(Low|Medium|High) attention/)).toBeVisible()
  await expect(macro.getByText('rate decision')).toBeVisible()

  // Original article opens in a new tab with safe rel attributes.
  const link = page.getByRole('link', { name: /SIMULATED: Central bank leaves interest rates unchanged/ })
  await expect(link).toHaveAttribute('target', '_blank')
  await expect(link).toHaveAttribute('rel', /noopener/)

  // The side panels: freshness per source group (no provider names) and benchmarks with stored prices.
  await expect(page.getByRole('complementary', { name: 'Market context' }).getByText('Sources')).toBeVisible()
  await expect(page.getByRole('region', { name: 'Benchmarks' })).toBeVisible()

  // Watchlist view is empty until a stock is watched; Market-wide is grouped by area.
  const watchResponse = asked('watchlist')
  await page.getByRole('tab', { name: 'My watchlist' }).click()
  await watchResponse
  await expect(page.getByText('No news about your watched stocks yet')).toBeVisible()
  const marketsResponse = asked('markets')
  await page.getByRole('tab', { name: 'Market-wide' }).click()
  await marketsResponse
  for (const area of ['Equities', 'Rates', 'Currencies', 'Commodities', 'Volatility'])
    await expect(page.getByRole('heading', { name: area, exact: true })).toBeVisible()

  // How the feed works is disclosed; the news-source table (provider names, fetch status) is for administrators.
  await page.getByText('How this feed works and limitations').click()
  await expect(page.getByText(/A story groups reports of the same event/)).toBeVisible()
  await expect(page.getByRole('columnheader', { name: 'Last fetched' })).toHaveCount(0)
})
