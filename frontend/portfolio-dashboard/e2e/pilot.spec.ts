import { expect, test, type Page } from '@playwright/test'
import { validateAndSolve, admin, approve, register, requireAdminCredentials, signIn, signOut, strongPassword, uniqueEmail } from './helpers'

// Matrix Pilot on the e2e stack (docs/matrix-pilot.md). The stack runs the pilot with the deterministic test script
// (MATRIX_PILOT_PROVIDER=Mock – labelled as a test model, not an AI) and no scheduler; everything else is the production
// path: mandate, confirmed activation, a decision cycle with real tools, validation, simulated booking, journal, kill
// switch, audit trail and the live record in the portfolio's Arena tab.
test.beforeAll(requireAdminCredentials)

async function newStudent(page: Page) {
  const email = uniqueEmail('pilot')
  await register(page, 'E2E Pilot Owner', email)
  await signIn(page, admin.email, admin.password)
  await approve(page, email)
  await signOut(page)
  await signIn(page, email, strongPassword)
}

async function createPortfolio(page: Page, name: string, symbols: string[]) {
  await page.goto('/')
  await page.getByRole('link', { name: 'Forge a portfolio' }).first().click()
  await page.getByLabel('Name', { exact: true }).fill(name)
  const search = page.getByLabel('Search company name or ticker')
  for (const s of symbols) {
    await search.fill(s)
    await page.getByRole('checkbox', { name: `Select ${s}`, exact: true }).check()
  }
  await page.getByRole('button', { name: 'Forge portfolio' }).click()
  await expect(page).toHaveURL(/\/portfolios\/[0-9a-f-]{36}\?created=1$/)
  return page.url().match(/portfolios\/([0-9a-f-]{36})/)![1]
}

test('Matrix Pilot: set up, confirm, decide, book, inspect, kill switch, live record', async ({ page }) => {
  test.setTimeout(240_000)
  await newStudent(page)
  // From here on (signed in) no script errors – as in portfolios.spec.ts.
  const errors: string[] = []
  page.on('pageerror', (e) => errors.push(e.message))
  const id = await createPortfolio(page, 'Pilot E2E', ['AAPL', 'MSFT', 'JPM', 'PG', 'KO', 'JNJ'])

  // Make sure the universe has stored history (the stack downloads simulated prices on request).
  await page.getByRole('navigation', { name: 'Portfolio sections' }).getByRole('link', { name: 'Solver', exact: true }).click()
  // Minimum variance: with simulated prices Maximum Sharpe can be undefined, and Validate stops it (D-76).
  await page.getByRole('combobox', { name: 'Optimization method' }).click()
  await page.getByRole('option', { name: 'Minimum variance' }).click()
  await validateAndSolve(page)
  await expect(page.getByText('What your result means')).toBeVisible({ timeout: 60_000 })

  // Pilot is a tab of the portfolio in View, right after Pattern (D-67) – not in the top bar any more. It opens on
  // Performance; this portfolio has no pilot yet.
  const tabs = page.getByRole('navigation', { name: 'Portfolio sections' })
  await expect(tabs.getByRole('link')).toHaveText(['View', 'Solver', 'Pattern', 'Pilot', 'Ledger'])
  await expect(page.getByRole('navigation', { name: 'Primary' }).getByRole('link', { name: 'Pilot' })).toHaveCount(0)
  await tabs.getByRole('link', { name: 'Pilot', exact: true }).click()
  await expect(page).toHaveURL(new RegExp(`/portfolios/${id}/pilot/performance$`))
  const sections = page.getByRole('navigation', { name: 'Pilot sections' })
  await expect(sections.getByRole('link')).toHaveText(['Performance', 'Decisions', 'Mandate', 'Audit'])
  await expect(sections.getByRole('link', { name: 'Performance' })).toHaveAttribute('aria-current', 'page')
  await expect(page.getByRole('heading', { level: 1, name: 'Pilot E2E' })).toBeVisible()
  await expect(page.getByText('Matrix Pilot not set up')).toBeVisible()
  await expect(page.getByText(/deterministic test script/).first()).toBeVisible()

  // Lens shows every portfolio's Matrix Pilot status (the former Pilot Status page).
  await page.goto('/')
  await expect(page.getByLabel('Portfolio Pilot E2E', { exact: true })).toContainText(/Matrix Pilot\s*not set up/)

  // The portfolio from the sidebar (D-74), then its Pilot tab; Decisions is one of its sub-tabs.
  await page.getByRole('navigation', { name: 'Your portfolios' }).first().getByRole('link', { name: 'Pilot E2E', exact: true }).click()
  await page.getByRole('navigation', { name: 'Portfolio sections' }).getByRole('link', { name: 'Pilot', exact: true }).click()
  await expect(page).toHaveURL(new RegExp(`/portfolios/${id}/pilot/performance$`))
  await sections.getByRole('link', { name: 'Decisions' }).click()
  await expect(page).toHaveURL(new RegExp(`/portfolios/${id}/pilot/decisions$`))

  // Set up with the suggested mandate (switched off), then the explicit confirmation.
  await expect(page.getByLabel('Max position %')).toHaveValue('25')
  await page.getByRole('button', { name: 'Set up Matrix Pilot' }).click()
  await expect(page.getByText('DISABLED').first()).toBeVisible()
  await page.getByRole('button', { name: 'Switch Matrix Pilot on' }).click()
  const confirm = page.getByRole('dialog', { name: 'Enable autonomous AI portfolio management' })
  await expect(confirm).toContainText('Pilot E2E (USD)')
  await expect(confirm).toContainText('test script – not an AI')
  await expect(confirm).toContainText('validate every allocation')
  const go = confirm.getByRole('button', { name: 'Switch Matrix Pilot on' })
  await expect(go).toBeDisabled() // not without ticking "I understand"
  await confirm.getByRole('checkbox', { name: 'I understand' }).check()
  await go.click()
  await expect(page.getByText('ACTIVE').first()).toBeVisible()
  // Every tab of the portfolio now says an AI manages it, linking to the Pilot tab (D-67).
  await expect(page.getByRole('link', { name: 'Matrix Pilot ACTIVE' })).toHaveAttribute('href', `/portfolios/${id}/pilot/performance`)

  // One decision cycle: research with tools → decision → review → validation → simulated booking.
  await page.getByRole('button', { name: 'Run decision now' }).click()
  await page.getByRole('dialog').getByRole('button', { name: 'Run decision now' }).click()
  const timeline = page.getByRole('region', { name: 'Decision timeline' })
  await expect(timeline.getByText('REBALANCED', { exact: true })).toBeVisible({ timeout: 90_000 })

  const decision = page.getByRole('region', { name: 'AI decision' })
  await expect(decision).toContainText('REBALANCE')
  await expect(decision.getByRole('columnheader', { name: 'AI proposed' })).toBeVisible()
  await expect(decision.getByRole('columnheader', { name: 'Held after booking' })).toBeVisible()
  await expect(decision).toContainText('Validation by the platform: passed')
  await expect(decision).toContainText('Fit to the mandate: the first proposal fitted every rule')
  const free = page.getByRole('region', { name: 'Unconstrained portfolio' })
  await expect(free).toContainText('not traded')
  await expect(free.getByText('Mandate portfolio vs unconstrained portfolio')).toBeVisible()

  const activity = page.getByRole('region', { name: 'AI activity' })
  await expect(activity.getByRole('cell', { name: 'screen_universe', exact: true })).toBeVisible()
  await expect(activity.getByRole('cell', { name: 'Simulated booking', exact: true })).toBeVisible()
  await expect(activity.getByRole('cell', { name: 'AI DECISION', exact: true }).first()).toBeVisible()
  await activity.getByRole('row', { name: /^\d+ DETERMINISTIC CALCULATION \(tool requested by the AI\) screen_universe/ }).getByRole('button', { name: 'Show data' }).click()
  await expect(activity.getByText(/"sortBy": "return_per_volatility"/).first()).toBeVisible()

  // Running again in the same period is refused (one decision per period).
  await page.getByRole('button', { name: 'Run decision now' }).click()
  await page.getByRole('dialog').getByRole('button', { name: 'Run decision now' }).click()
  await expect(page.getByText(/already has a decision/)).toBeVisible()
  await page.getByRole('dialog').getByRole('button', { name: 'Cancel' }).click()

  // Kill switch: stops at once, recorded in the audit trail.
  await page.getByRole('button', { name: 'Kill switch' }).click()
  const stop = page.getByRole('dialog', { name: 'Kill switch' })
  await stop.getByLabel('Reason (recorded in the audit trail)').fill('E2E stop')
  await stop.getByRole('button', { name: 'Stop Matrix Pilot now' }).click()
  await expect(page.getByText('KILL SWITCH').first()).toBeVisible()
  await expect(page.getByText('Stopped by the kill switch')).toBeVisible()
  await expect(page.getByRole('button', { name: 'Run decision now' })).toBeHidden()

  // The other sub-sections keep the portfolio and its controls: Performance (record, scorecard, currency), Mandate, Audit.
  await sections.getByRole('link', { name: 'Performance' }).click()
  await expect(page).toHaveURL(new RegExp(`/portfolios/${id}/pilot/performance$`))
  await expect(page.getByRole('region', { name: 'At a glance' })).toBeVisible()
  await expect(page.getByRole('region', { name: 'Decision scorecard' })).toBeVisible()
  await expect(page.getByText('Stopped by the kill switch')).toBeVisible()
  await expect(page.getByRole('button', { name: 'Kill switch' })).toBeHidden()
  await expect(page.getByRole('button', { name: 'Resume' })).toBeVisible() // controls stay above the tabs
  // A reporting currency converts the live record (server side, dated rates) and says so.
  await page.getByLabel('Show values in currency').click()
  await page.getByRole('option', { name: /^EUR/ }).click()
  await expect(page.getByText(/Shown in EUR – converted from USD/)).toBeVisible()
  await expect(page.getByRole('columnheader', { name: /^EUR, from/ })).toBeVisible()
  await sections.getByRole('link', { name: 'Mandate', exact: true }).click()
  await expect(page).toHaveURL(new RegExp(`/portfolios/${id}/pilot/mandate$`))
  await expect(page.getByRole('region', { name: 'Mandate', exact: true })).toBeVisible()
  // Change the mandate by choosing, not typing: a sector limit by checkbox, a stock in the Forge stock chooser.
  await page.getByRole('button', { name: 'Change mandate' }).click()
  const mandate = page.getByRole('dialog', { name: 'Change the mandate' })
  await mandate.getByRole('checkbox', { name: 'Limit Energy' }).check()
  await expect(mandate.getByLabel('Largest share of Energy (%)')).toHaveValue('20')
  await mandate.getByRole('group', { name: 'Allowed indexes' }).getByRole('checkbox').first().check()
  await mandate.getByRole('button', { name: 'Choose stocks' }).first().click()
  const chooser = page.getByRole('dialog', { name: 'Allowed stocks' })
  await chooser.getByLabel('Search company name or ticker').fill('NVDA')
  await chooser.getByRole('checkbox', { name: 'Select NVDA', exact: true }).check()
  await chooser.getByRole('button', { name: /^Use \d+ stocks?$/ }).click()
  await expect(chooser).toBeHidden()
  await expect(mandate.getByRole('list', { name: 'Allowed stocks' })).toContainText('NVDA')
  await mandate.getByLabel('Reason for the change').fill('E2E mandate by checkboxes')
  await mandate.getByRole('button', { name: 'Confirm the new mandate' }).click()
  await expect(page.getByText('New mandate version saved.')).toBeVisible()
  await expect(page.getByRole('cell', { name: 'E2E mandate by checkboxes' })).toBeVisible()
  await sections.getByRole('link', { name: 'Audit', exact: true }).click()
  await expect(page).toHaveURL(new RegExp(`/portfolios/${id}/pilot/audit$`))
  await expect(page.getByRole('cell', { name: 'kill_switch', exact: true })).toBeVisible()
  await expect(page.getByRole('cell', { name: 'E2E stop', exact: true })).toBeVisible()

  // The simulated trades are in the ledger; the live record is in the portfolio's Arena tab, starting at the baseline.
  const holdings = (await (await page.request.get(`/api/v1/portfolios/${id}/holdings`)).json()) as { holdings: { quantity: number }[] }
  expect(holdings.holdings.filter((h) => h.quantity > 0).length).toBeGreaterThanOrEqual(5)
  await page.goto(`/portfolios/${id}/comparison`)
  const live = page.getByRole('region', { name: 'Live record: Matrix Pilot' })
  await expect(live).toBeVisible()
  await expect(live.getByRole('columnheader', { name: 'Matrix Pilot' }).first()).toBeVisible()
  // The methodology sits behind its labelled tip (AMIR-68): hover the label to read it.
  await live.getByRole('button', { name: 'How this is measured', exact: true }).hover()
  await expect(page.getByText(/Live record only/).first()).toBeVisible()
  await expect(live.getByRole('cell', { name: 'Trades', exact: true })).toBeVisible()
  await page.getByRole('link', { name: 'Open Pilot' }).click()
  await expect(page).toHaveURL(new RegExp(`/portfolios/${id}/pilot/performance$`))

  expect(errors).toEqual([])
})
