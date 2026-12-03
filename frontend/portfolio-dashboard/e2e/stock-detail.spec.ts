import { expect, test } from '@playwright/test'
import { ADMIN_STATE } from './helpers'

// Stock-detail panel opened from the stock list (e2e stack: simulated prices and simulated company profiles).
test.use({ storageState: ADMIN_STATE })

test('detail panel: large layout, Previous/Next/Close, ranges, description and selection kept', async ({ page }) => {
  await page.setViewportSize({ width: 1440, height: 900 })
  await page.goto('/stocks')
  const nav = page.getByRole('navigation', { name: 'Markets, indices, sectors and labels' }).first()
  await nav.getByRole('button', { name: 'Show Europe' }).click()
  await nav.getByRole('button', { name: 'Show Germany indices' }).click()
  await nav.getByRole('checkbox', { name: 'DAX 40' }).click()
  await expect(page.getByText(/^40 stocks$/)).toBeVisible()

  // A selection made before opening the panel must survive it.
  await page.getByRole('checkbox', { name: 'Select SAP.DE' }).check()

  const rows = page.getByRole('row').filter({ has: page.getByRole('checkbox', { name: /^Select / }) })
  const first = (await rows.first().getByRole('checkbox').getAttribute('aria-label'))!.replace('Select ', '')
  const second = (await rows.nth(1).getByRole('checkbox').getAttribute('aria-label'))!.replace('Select ', '')
  await rows.first().getByText(first, { exact: true }).click()

  const dialog = page.getByRole('dialog')
  await expect(dialog.getByRole('heading', { name: new RegExp(`· ${first.replace('.', '\\.')}$`) })).toBeVisible()
  await expect.poll(async () => (await dialog.boundingBox())!.width / 1440).toBeGreaterThan(0.6)
  const box = (await dialog.boundingBox())!
  expect(box.width / 1440).toBeGreaterThan(0.6)
  expect(box.width / 1440).toBeLessThan(0.75)
  expect(box.height / 900).toBeGreaterThan(0.8)
  expect(box.height / 900).toBeLessThanOrEqual(0.9)
  await expect(dialog.getByText(/^1 of 40 in the current list$/)).toBeVisible()
  await expect(dialog.getByRole('button', { name: 'Previous' })).toBeDisabled()
  await expect(dialog.getByText(/SIMULATED profile of /)).toBeVisible()
  // DAX stocks have no stored history on a fresh stack: the panel says so and offers the download.
  const download = dialog.getByRole('button', { name: 'Download price history' })
  if (await download.isVisible()) {
    await download.click()
    await expect(page.getByText(new RegExp(`Price history for ${first.replace('.', '\\.')} downloaded`))).toBeVisible({ timeout: 60_000 })
  }
  await expect(dialog.getByText(/Change 1Y:/)).toBeVisible()
  await dialog.getByRole('radiogroup', { name: 'Time range' }).getByRole('radio', { name: '3M' }).click()
  await expect(dialog.getByText(/Change 3M:/)).toBeVisible()

  // One card with three tabs (AMIR-59): accounting (e2e stack: simulated company figures, fetched in the background) …
  const tabs = dialog.getByRole('tablist', { name: new RegExp(`^Data of ${first.replace('.', '\\.')}$`) })
  await expect(tabs.getByRole('tab')).toHaveText(['Price history', 'Accounting', 'Analyst data'])
  await tabs.getByRole('tab', { name: 'Accounting' }).click()
  await expect(dialog.getByText(/Change 3M:/)).toBeHidden()
  const income = dialog.getByRole('table', { name: new RegExp(`^Income statement of ${first.replace('.', '\\.')}, fiscal years`) })
  await expect(income).toBeVisible({ timeout: 30_000 })
  await expect(income.getByRole('columnheader', { name: 'FY 2025' })).toBeVisible()
  await expect(income.getByRole('rowheader', { name: 'Revenue' })).toBeVisible()
  await expect(dialog.getByText('Reported in USD')).toBeVisible()
  await dialog.getByRole('radiogroup', { name: 'Statement' }).getByRole('radio', { name: 'Ratios' }).click()
  await expect(dialog.getByRole('table', { name: /^Ratios of / }).getByRole('rowheader', { name: 'Revenue growth' })).toBeVisible()
  await dialog.getByRole('radiogroup', { name: 'Periods' }).getByRole('radio', { name: 'Quarters' }).click()
  await expect(dialog.getByRole('table', { name: /quarters, newest first$/ })).toBeVisible()
  // … and analyst data (simulated): the latest month's ratings, consensus and targets with the disclaimer. The arrow keys
  // move between the tabs without switching the stock; a DAX listing has no rating changes.
  await tabs.getByRole('tab', { name: 'Accounting' }).focus()
  await page.keyboard.press('ArrowRight')
  await expect(tabs.getByRole('tab', { name: 'Analyst data' })).toHaveAttribute('aria-selected', 'true')
  await expect(dialog.getByRole('heading', { name: new RegExp(`· ${first.replace('.', '\\.')}$`) })).toBeVisible()
  await expect(dialog.getByText(/not a recommendation by Matrix/)).toBeVisible({ timeout: 30_000 })
  await expect(dialog.getByRole('table', { name: /^Analyst ratings, / })).toBeVisible()
  await expect(dialog.getByRole('region', { name: 'Price targets' })).toContainText('Average')
  await expect(dialog.getByText(/^No rating changes from the source: .*European listings/)).toBeVisible() // AMIR-64

  await dialog.getByRole('button', { name: 'Next' }).click()
  await expect(dialog.getByRole('heading', { name: new RegExp(`· ${second.replace('.', '\\.')}$`) })).toBeVisible()
  await expect(dialog.getByText(/^2 of 40 in the current list$/)).toBeVisible()
  await expect(dialog.getByText(new RegExp(`SIMULATED profile of `))).toBeVisible()
  await expect(dialog.getByRole('tab', { name: 'Analyst data' })).toHaveAttribute('aria-selected', 'true') // the tab stays

  await dialog.getByRole('button', { name: 'Previous' }).click()
  await expect(dialog.getByRole('heading', { name: new RegExp(`· ${first.replace('.', '\\.')}$`) })).toBeVisible()
  await dialog.getByRole('tab', { name: 'Price history' }).click()
  await expect(dialog.getByText(/Change 3M:/)).toBeVisible() // range kept while navigating

  await dialog.getByRole('button', { name: 'Close' }).click()
  await expect(dialog).toBeHidden()
  await expect(page.getByText(/^40 stocks$/)).toBeVisible()
  await expect(page.getByRole('checkbox', { name: 'Select SAP.DE' })).toBeChecked()

  // Escape also closes.
  await rows.nth(1).getByText(second, { exact: true }).click()
  await expect(dialog).toBeVisible()
  await page.keyboard.press('Escape')
  await expect(dialog).toBeHidden()
})

test('detail panel: a company without a catalogue article is described by its ticker, full-screen on a phone', async ({ page }) => {
  await page.setViewportSize({ width: 390, height: 844 })
  await page.goto('/stocks')
  // PODD (Insulet) has no article link in the pinned S&P 500 table: its description comes from the listing's own profile
  // by ticker (AMIR-62; simulated on the e2e stack). The "currently unavailable" path is covered by CompanyProfileTests.
  await page.getByLabel('Search company name or ticker').fill('PODD')
  // On a phone the Ticker column is hidden and the ticker sits under the company as "PODD · NASDAQ" (AMIR-58).
  await page.getByRole('row', { name: /PODD/ }).getByText(/^PODD( · |$)/).first().click()
  const dialog = page.getByRole('dialog')
  await expect(dialog.getByText(/SIMULATED profile of PODD/)).toBeVisible()
  // Full screen once the opening animation has finished.
  await expect.poll(async () => (await dialog.boundingBox())!.width).toBeGreaterThanOrEqual(388)
  await expect(dialog.getByRole('button', { name: 'Next' })).toBeVisible()
  await expect(dialog.getByRole('button', { name: 'Close' })).toBeVisible()
  await dialog.getByRole('button', { name: 'Close' }).click()
  await expect(dialog).toBeHidden()
})
