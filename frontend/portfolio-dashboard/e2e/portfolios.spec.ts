import { expect, test, type Page } from '@playwright/test'
import { admin, approve, register, requireAdminCredentials, saveResult, signIn, signOut, strongPassword, uniqueEmail, validateAndSolve } from './helpers'

// Several independent portfolios per user: New portfolio, the overview, a workspace per portfolio, recorded
// transactions, isolation between portfolios and between users, deep links and narrow layouts.
test.beforeAll(requireAdminCredentials)

async function newStudent(page: Page, name: string) {
  const email = uniqueEmail('portfolios')
  await register(page, name, email)
  await signIn(page, admin.email, admin.password)
  await approve(page, email)
  await signOut(page)
  await signIn(page, email, strongPassword)
  return email
}

async function createPortfolio(page: Page, name: string, symbols: string[], description?: string) {
  await page.goto('/')
  await page.getByRole('link', { name: 'Forge a portfolio' }).first().click()
  await expect(page.getByRole('heading', { name: 'New portfolio' })).toBeVisible()
  await page.getByLabel('Name', { exact: true }).fill(name)
  if (description) await page.getByLabel('Description (optional)').fill(description)
  const search = page.getByLabel('Search company name or ticker')
  for (const s of symbols) {
    await search.fill(s)
    await page.getByRole('checkbox', { name: `Select ${s}` }).check()
  }
  await page.getByRole('button', { name: 'Forge portfolio' }).click()
  await expect(page).toHaveURL(/\/portfolios\/[0-9a-f-]{36}\?created=1$/)
  await expect(page.getByRole('heading', { level: 1, name })).toBeVisible()
  await expect(page.getByRole('region', { name: 'Next steps' })).toBeVisible()
  return page.url().match(/portfolios\/([0-9a-f-]{36})/)![1]
}

const sections = (page: Page) => page.getByRole('navigation', { name: 'Portfolio sections' })

test('two independent portfolios: create, optimize, record, switch, reload, isolate', async ({ page }) => {
  test.setTimeout(180_000)
  await newStudent(page, 'E2E Portfolio Owner')
  // From here on no script errors; the only failed request allowed is the deliberately refused withdrawal (422).
  const errors: string[] = []
  page.on('pageerror', (e) => errors.push(e.message))
  page.on('console', (m) => { if (m.type() === 'error' && !/status of 422/.test(m.text())) errors.push(m.text()) })
  await page.goto('/')
  await expect(page.getByRole('heading', { name: 'My portfolios' })).toBeVisible()
  await expect(page.getByText('No portfolios yet')).toBeVisible()

  // Abandoning New portfolio stores nothing.
  await page.goto('/stocks')
  await page.getByLabel('Name', { exact: true }).fill('Never created')
  await page.goto('/')
  await expect(page.getByText('No portfolios yet')).toBeVisible()

  const a = await createPortfolio(page, 'Core A', ['AAPL', 'MSFT', 'JPM', 'XOM'], 'Long-term diversified')
  // The temporary selection was used for A and cleared.
  await expect(page.getByRole('link', { name: 'New portfolio: 0 stocks selected' })).toBeVisible()
  const b = await createPortfolio(page, 'Tech B', ['NVDA', 'GOOGL', 'AMZN'])
  expect(a).not.toBe(b)

  // The overview lists both, each with its own figures, and the honest total.
  await page.goto('/')
  const cards = page.getByRole('region', { name: 'Active portfolios' })
  await expect(cards.getByRole('link', { name: 'Core A', exact: true })).toBeVisible()
  await expect(cards.getByRole('link', { name: 'Tech B', exact: true })).toBeVisible()
  await expect(cards.getByText('Long-term diversified')).toBeVisible()
  await expect(page.getByRole('region', { name: 'Totals across active portfolios' })).toContainText('Across 2 active portfolios')

  // Portfolio A: optimize with its own universe.
  await page.getByRole('link', { name: 'Open Core A' }).click()
  await page.getByRole('navigation', { name: 'Portfolio sections' }).getByRole('link', { name: 'Solver', exact: true }).click()
  await expect(page).toHaveURL(new RegExp(`/portfolios/${a}/optimize$`))
  await expect(page.getByRole('heading', { level: 1, name: 'Core A' })).toBeVisible()
  await page.getByRole('combobox', { name: 'Optimization method' }).click()
  await page.getByRole('option', { name: 'Minimum variance' }).click()
  await validateAndSolve(page)
  await expect(page.getByText('What your result means')).toBeVisible({ timeout: 30_000 })
  await expect(page).toHaveURL(new RegExp(`/portfolios/${a}/optimize/[0-9a-f-]{36}$`))
  const runUrl = page.url()
  const allocation = page.getByRole('table', { name: 'Recommended allocation' })
  await expect(allocation).not.toContainText('NVDA')
  await saveResult(page)   // Trace lists saved runs only (D-80); the saved run is then a record in Trace (D-81)
  // An optimization changes no holdings (the Overview's holdings may show target weights, but no position is held).
  const held = async (id: string) => ((await (await page.request.get(`/api/v1/portfolios/${id}/holdings`)).json()) as { holdings: { symbol: string; quantity: number }[] })
    .holdings.filter((h) => h.quantity > 0).map((h) => h.symbol)
  expect(await held(a)).toEqual([])
  await sections(page).getByRole('link', { name: 'View' }).click()

  // Record a deposit and a buy in A.
  await page.getByRole('button', { name: 'Record transaction' }).click()
  const dialog = page.getByRole('dialog')
  await expect(dialog).toContainText('Core A')
  await dialog.getByRole('combobox', { name: 'Transaction type' }).click()
  await page.getByRole('option', { name: 'Deposit cash' }).click()
  await dialog.getByLabel(/^Amount/).fill('500')
  await dialog.getByRole('button', { name: 'Record' }).click()
  await expect(page.getByText(/Deposit cash recorded in “Core A”/)).toBeVisible()

  await page.getByRole('button', { name: 'Record transaction' }).click()
  await dialog.getByLabel('Stock').fill('AAPL')
  await dialog.getByRole('button', { name: 'Use it' }).click()
  await dialog.getByLabel('Shares').fill('3')
  await dialog.getByRole('button', { name: 'Record' }).click()
  await expect(page.getByText(/Buy recorded in “Core A”/)).toBeVisible()
  await expect(page.getByRole('row', { name: /AAPL/ }).first()).toBeVisible()
  expect(await held(a)).toEqual(['AAPL'])

  // News about the holdings, after them: each story states the holding's weight (simulated articles are 12 and 40 days old).
  const holdingNews = page.getByRole('region', { name: 'News', exact: true })
  await expect(holdingNews).toBeVisible()
  await holdingNews.getByRole('button', { name: '90 days' }).click()
  await expect(holdingNews.getByRole('article', { name: /SIMULATED: Apple/ }).first()).toBeVisible({ timeout: 30_000 })
  // The holding's weight sits on its tag, named by the company (AMIR-36, D-81): "Apple Inc. 12.3%".
  await expect(holdingNews.getByRole('link', { name: /^Apple/ }).first()).toHaveText(/^Apple.*\d+\.\d%$/)

  // Invalid bookings are explained and change nothing.
  await page.getByRole('button', { name: 'Record transaction' }).click()
  await dialog.getByRole('combobox', { name: 'Transaction type' }).click()
  await page.getByRole('option', { name: 'Withdraw cash' }).click()
  await dialog.getByLabel(/^Amount/).fill('100000000')
  await dialog.getByRole('button', { name: 'Record' }).click()
  await expect(dialog.getByRole('alert')).toContainText(/Insufficient cash/)
  await dialog.getByRole('button', { name: 'Cancel' }).click()

  await sections(page).getByRole('link', { name: 'Ledger' }).click()
  // Ledger › Transactions: everything that went in or out, once each, with where it came from (D-66).
  const transactions = page.getByRole('table', { name: 'Transactions' })
  await expect(transactions.getByRole('row')).toHaveCount(4) // header + starting cash + deposit + buy
  await expect(transactions.getByRole('row', { name: /Buy Apple.*AAPL/ })).toContainText('By hand')
  await expect(transactions.getByRole('row', { name: /Deposit/ }).filter({ hasText: 'Starting cash' })).toHaveCount(1)
  await expect(page.getByRole('tab')).toHaveText(['Transactions', 'Proposals', 'Cash'])

  // Switch to B: nothing of A appears (holdings, recorded transactions, runs).
  // Portfolios are switched in the sidebar (D-74); the open section is kept.
  await page.getByRole('navigation', { name: 'Your portfolios' }).first().getByRole('link', { name: 'Tech B', exact: true }).click()
  await expect(page).toHaveURL(new RegExp(`/portfolios/${b}/transactions$`))
  await expect(page.getByRole('heading', { level: 1, name: 'Tech B' })).toBeVisible()
  await expect(page.getByRole('table', { name: 'Transactions' }).getByRole('row')).toHaveCount(2) // header + its starting cash
  await expect(page.getByRole('table', { name: 'Transactions' })).not.toContainText('AAPL')
  await sections(page).getByRole('link', { name: 'View' }).click()
  await expect(page.getByRole('region', { name: 'Holdings', exact: true })).toBeVisible()
  await expect(page.getByRole('row', { name: /AAPL/ })).toHaveCount(0)
  expect(await held(b)).toEqual([])
  await expect(page.getByRole('region', { name: 'News', exact: true })).toHaveCount(0) // nothing held, nothing shown
  await sections(page).getByRole('link', { name: 'Solver', exact: true }).click()
  // B has no run of its own: Model Selection in process, Result waiting and not reachable, no earlier mandates (D-79).
  const steps = page.getByRole('navigation', { name: 'Steps' })
  await expect(steps.locator('[aria-current="step"]')).toContainText('Model Selection')
  await expect(steps.getByRole('link', { name: /Result/ })).toHaveCount(0)
  await expect(page.getByRole('list', { name: 'Earlier mandates' })).toHaveCount(0)

  // Back to A: its run and history are still there; Solver's Trace lists only its own runs and stays inside it.
  await page.goto(runUrl)
  await expect(page.getByText('What your result means')).toBeVisible({ timeout: 30_000 })
  await page.getByRole('navigation', { name: 'Solver sections' }).getByRole('link', { name: 'Trace', exact: true }).click()
  await expect(page).toHaveURL(new RegExp(`/portfolios/${a}/optimize/trace$`))
  await expect(page.getByRole('heading', { level: 1, name: 'Core A' })).toBeVisible()
  await expect(page.getByRole('combobox', { name: 'Portfolio filter' })).toHaveCount(0)
  await expect(page.getByRole('table', { name: 'Math Optimizations of this portfolio' }).getByRole('row')).toHaveCount(2)

  // A deep link survives a reload; back/forward keep the portfolio. The former Holdings URL opens the Overview.
  await page.goto(`/portfolios/${a}/holdings`)
  await expect(page).toHaveURL(new RegExp(`/portfolios/${a}$`))
  await page.reload()
  await expect(page.getByRole('heading', { level: 1, name: 'Core A' })).toBeVisible()
  await expect(page.getByRole('row', { name: /AAPL/ }).first()).toBeVisible()
  await page.goto(`/portfolios/${b}`)
  await page.goBack()
  await expect(page.getByRole('heading', { level: 1, name: 'Core A' })).toBeVisible()

  // Archive B: still listed (archived), read-only; restore brings it back.
  await page.goto(`/portfolios/${b}`)
  await page.getByRole('button', { name: 'More portfolio actions' }).click()
  await page.getByRole('menuitem', { name: 'Archive' }).click()
  await page.getByRole('alertdialog').getByRole('button', { name: 'Archive' }).click()
  await expect(page.getByText(/archived: its history is read-only/i)).toBeVisible()
  await expect(page.getByRole('button', { name: 'Record transaction' })).toHaveCount(0)
  await page.goto('/')
  const archivedList = page.getByRole('region', { name: 'Archived portfolios' })
  await expect(archivedList).toContainText('Tech B')
  await archivedList.getByRole('button', { name: 'Restore Tech B' }).click()
  await expect(page.getByRole('region', { name: 'Archived portfolios' })).toHaveCount(0)

  // An active portfolio can be deleted from its card after a confirmation.
  await cards.getByRole('button', { name: 'Delete Tech B' }).click()
  await page.getByRole('alertdialog').getByRole('button', { name: 'Delete permanently' }).click()
  await expect(cards.getByRole('link', { name: 'Tech B', exact: true })).toHaveCount(0)
  await expect(cards.getByRole('link', { name: 'Core A', exact: true })).toBeVisible()

  expect(errors).toEqual([])
  await signOut(page)

  // Another user: sees none of these portfolios and cannot open them by URL; the server returns 404.
  await newStudent(page, 'E2E Other User')
  await page.goto('/')
  await expect(page.getByText('No portfolios yet')).toBeVisible()
  await page.goto(`/portfolios/${a}`)
  await expect(page.getByText('Portfolio not found')).toBeVisible()
  await expect(page.getByText('Core A')).toHaveCount(0)
  expect((await page.request.get(`/api/v1/portfolios/${a}`)).status()).toBe(404)
  expect((await page.request.get(`/api/v1/portfolios/${a}/journal`)).status()).toBe(404)
})

test('overview and workspace fit narrow screens', async ({ page }) => {
  test.setTimeout(120_000)
  await newStudent(page, 'E2E Narrow')
  const id = await createPortfolio(page, 'Phone portfolio', ['AAPL', 'MSFT'])
  for (const [width, height] of [[820, 1180], [390, 844]] as const) {
    await page.setViewportSize({ width, height })
    for (const path of ['/', `/portfolios/${id}`, `/portfolios/${id}/transactions`, '/stocks']) {
      await page.goto(path)
      await expect(page.locator('main h1').first()).toBeVisible()
      expect(await page.evaluate(() => document.documentElement.scrollWidth), `${path} at ${width}px`).toBeLessThanOrEqual(width)
    }
    // Every section of the workspace is reachable (the tab bar scrolls when narrow).
    await page.goto(`/portfolios/${id}`)
    for (const name of ['View', 'Solver', 'Pattern', 'Pilot', 'Ledger']) {
      const link = sections(page).getByRole('link', { name, exact: true })
      await link.scrollIntoViewIfNeeded()
      await expect(link).toBeInViewport()
    }
  }
})

test('Math Optimization: choose its stocks on the stock list and come back', async ({ page }) => {
  test.setTimeout(120_000)
  await newStudent(page, 'E2E Universe Chooser')
  const id = await createPortfolio(page, 'Chooser', ['AAPL', 'MSFT'])
  await sections(page).getByRole('link', { name: 'Solver', exact: true }).click()
  // The universe is the Stock Review step (D-79).
  await page.getByRole('navigation', { name: 'Steps' }).getByRole('link', { name: /Stock Review/ }).click()
  const universe = page.getByRole('table', { name: 'Stocks in the universe' })
  await expect(universe.getByRole('button', { name: /^Remove / })).toHaveCount(2)
  await expect(page.getByText('Configuration', { exact: true })).toHaveCount(0)

  // Edit stocks: the New portfolio list without the creation form, starting with the two stocks.
  await page.getByRole('link', { name: 'Edit stocks' }).click()
  await expect(page).toHaveURL(new RegExp(`/portfolios/${id}/optimize/stocks$`))
  await expect(page.getByRole('heading', { name: 'Choose stocks' })).toBeVisible()
  await expect(page.getByRole('region', { name: 'New portfolio' })).toHaveCount(0)
  await expect(page.getByRole('list', { name: 'Selected tickers' })).toContainText('AAPL')
  await expect(page.getByRole('list', { name: 'Selected tickers' })).toContainText('MSFT')
  await page.getByLabel('Search company name or ticker').fill('NVDA')
  await page.getByRole('checkbox', { name: 'Select NVDA' }).check()
  await page.getByRole('button', { name: 'Use 3 stocks' }).click()
  await expect(page).toHaveURL(new RegExp(`/portfolios/${id}/optimize\\?from=selection&step=stocks$`))
  await expect(universe.getByRole('button', { name: /^Remove / })).toHaveCount(3)
  await expect(universe).toContainText('NVDA')

  // Back without using: the optimization is unchanged.
  await page.getByRole('link', { name: 'Edit stocks' }).click()
  await page.getByRole('link', { name: 'Back to Math Optimization' }).click()
  await expect(page).toHaveURL(new RegExp(`/portfolios/${id}/optimize\\?step=stocks$`))
})
