import { expect, test } from '@playwright/test'
import { ADMIN_STATE, createPortfolio, openAsRecent } from './helpers'

test.use({ storageState: ADMIN_STATE })

test('missing prices and rates: the experiment asks, cancel starts nothing, download and continue starts it', async ({ page }) => {
  // Its own portfolio (two workers share the database), opened until remembered, so it heads the sidebar's list (D-74).
  const portfolioId = await createPortfolio(page, `Missing data ${Date.now()}`)
  await openAsRecent(page, portfolioId)
  await page.goto('/stocks')
  const search = page.getByLabel('Search company name or ticker')
  for (const symbol of ['AAPL', 'MSFT', 'NVDA', 'JPM', 'SAP.DE']) {
    await search.fill(symbol)
    await page.getByRole('checkbox', { name: `Select ${symbol}` }).check()
  }
  // Client-side navigation keeps the in-memory selection.
  // The most recently opened portfolio – this one – heads the sidebar's list (D-74); its Pattern tab.
  await page.getByRole('navigation', { name: 'Your portfolios' }).first().getByRole('link').first().click()
  await page.getByRole('navigation', { name: 'Portfolio sections' }).getByRole('link', { name: 'Pattern', exact: true }).click()
  await expect(page.getByRole('heading', { name: 'ML Optimization', exact: true })).toBeVisible()
  // Three screens (D-79): Model Selection, Stock Review, Mandate – the form keeps its values between them.
  const steps = page.getByRole('navigation', { name: 'Steps' })
  await page.getByLabel('History (years)').fill('15')                      // Model Selection: older than anything stored
  await steps.getByRole('link', { name: /Stock Review/ }).click()
  await page.getByRole('button', { name: /^Use stock selection/ }).click()  // like Math Optimization: the portfolio's universe unless replaced
  await steps.getByRole('link', { name: /Mandate/ }).click()

  const start = page.getByRole('button', { name: 'Learn patterns' })
  await start.click()
  const dialog = page.getByRole('dialog', { name: 'Data missing for this analysis' })
  await expect(dialog).toBeVisible()
  await expect(dialog.getByText('Prices (')).toBeVisible()
  await expect(dialog.getByText(/the analysis needs them from/).first()).toBeVisible()
  if (process.env.SCREENSHOT_DIR) await page.screenshot({ path: `${process.env.SCREENSHOT_DIR}/missing-data-dialog.png` })

  await dialog.getByRole('button', { name: 'Cancel' }).click()
  await expect(dialog).toBeHidden()
  await expect(page).toHaveURL(new RegExp(`/portfolios/${portfolioId}/ml-optimize\\?step=mandate$`))  // nothing was started

  await start.click()
  await expect(dialog).toBeVisible()
  await dialog.getByRole('button', { name: 'Download and continue' }).click()
  await expect(page).toHaveURL(/\/portfolios\/[0-9a-f-]{36}\/ml-optimize\/[0-9a-f-]{36}$/, { timeout: 180_000 })
})
