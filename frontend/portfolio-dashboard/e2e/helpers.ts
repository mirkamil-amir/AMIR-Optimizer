import { expect, type Page } from '@playwright/test'

export const admin = {
  email: process.env.E2E_ADMIN_EMAIL ?? '',
  password: process.env.E2E_ADMIN_PASSWORD ?? '',
}

export function requireAdminCredentials() {
  if (!admin.email || !admin.password) throw new Error('Set E2E_ADMIN_EMAIL and E2E_ADMIN_PASSWORD to the bootstrap administrator.')
}

export const uniqueEmail = (prefix: string) => `${prefix}-${Date.now()}-${Math.floor(Math.random() * 1e6)}@e2e.test`
export const strongPassword = 'E2e-Password-2026'

/** Submits the sign-in form and waits for the API's answer (and, on success, for the app to leave the sign-in page). */
export async function signIn(page: Page, email: string, password: string) {
  await page.goto('/login')
  await page.getByLabel('E-mail').fill(email)
  await page.getByLabel('Password').fill(password)
  const [response] = await Promise.all([
    page.waitForResponse((r) => r.url().endsWith('/api/v1/auth/login')),
    page.getByRole('button', { name: 'Sign in' }).click(),
  ])
  if (response.ok()) await expect(page).not.toHaveURL(/\/login/)
  return response
}

/** Signs out via a sign-out control and waits for the full page reload that discards in-memory state. */
export async function signOutWith(page: Page, click: () => Promise<void>) {
  const reloaded = page.waitForEvent('load')
  await click()
  await reloaded
  await expect(page).toHaveURL(/\/login$/)
  await expect(page.getByRole('button', { name: 'Sign in' })).toBeVisible()
}

export async function signOut(page: Page) {
  await page.getByRole('button', { name: 'Account menu' }).click()
  await signOutWith(page, () => page.getByRole('menuitem', { name: 'Sign out' }).click())
}

export async function register(page: Page, name: string, email: string, password = strongPassword) {
  await page.goto('/register')
  await page.getByLabel('Name').fill(name)
  await page.getByLabel('E-mail').fill(email)
  await page.getByLabel('Password', { exact: true }).fill(password)
  await page.getByLabel('Confirm password').fill(password)
  await page.getByRole('button', { name: 'Submit application' }).click()
  await expect(page.getByText('Application received')).toBeVisible()
}

/** Approves a pending user through the admin UI (admin must be signed in). */
export async function approve(page: Page, email: string) {
  await page.goto('/admin/users')
  // Accounts under the reserved .test domain are hidden by default; e2e applicants use it.
  await page.getByRole('switch', { name: 'Show test accounts' }).click()
  await page.getByLabel('Search users').fill(email)
  const row = page.getByRole('row').filter({ hasText: email })
  await row.getByRole('button', { name: 'Approve' }).click()
  await page.getByRole('alertdialog').getByRole('button', { name: 'Confirm' }).click()
  await expect(page.getByRole('alertdialog')).toBeHidden()
}

/** Session of the administrator saved by admin.setup.ts (gitignored). */
export const ADMIN_STATE = 'playwright/.auth/admin.json'

/**
 * Before an analysis the app asks when stored prices or exchange rates are missing (a fresh e2e database has few FX
 * rates). Accepts the download when the window appears; does nothing otherwise.
 */
export async function acceptDownloadIfAsked(page: Page) {
  const ask = page.getByRole('dialog', { name: 'Data missing for this analysis' })
  await ask.waitFor({ state: 'visible', timeout: 3_000 }).catch(() => undefined)
  if (await ask.isVisible()) await ask.getByRole('button', { name: 'Download and continue' }).click()
}

/**
 * Solver's flow (D-76, D-79): on to the Mandate step, Validate (every check and a trial run) → Next → Solve on the Solve
 * screen → Next to Result.
 * Missing prices are offered for download at Validate (and again at Solve if anything is still missing).
 */
export async function validateAndSolve(page: Page, timeout = 120_000) {
  const validate = page.getByRole('button', { name: 'Validate', exact: true })
  if ((await validate.count()) === 0) {
    await page.getByRole('navigation', { name: 'Steps' }).getByRole('link', { name: /Mandate/ }).click()
    await expect(page).toHaveURL(/step=mandate/)
  }
  await page.getByRole('button', { name: 'Validate', exact: true }).click()
  await acceptDownloadIfAsked(page)
  const next = page.getByRole('button', { name: 'Next', exact: true })
  await expect(next).toBeEnabled({ timeout })
  await next.click()
  await expect(page).toHaveURL(/step=solve/)
  await page.getByRole('button', { name: 'Solve', exact: true }).click()
  await acceptDownloadIfAsked(page)
  await expect(page.getByRole('progressbar', { name: 'Solving' })).toBeVisible()
  await expect(next).toBeVisible({ timeout })
  await next.click()
  await expect(page).toHaveURL(/\/optimize\/[0-9a-f-]{36}$/)
}

/**
 * Save (D-80), the last step: a result is held unsaved until saved. From a result (or its Backtesting) screen: open Save and
 * save; the page stays on Save, since a saved run opens only as a read-only record in Trace (D-81). Arena, Trade, Trace and
 * the lists across portfolios show saved optimizations only.
 */
export async function saveResult(page: Page) {
  const steps = page.getByRole('navigation', { name: 'Steps' })
  await steps.getByRole('link', { name: /Save/ }).click()
  await expect(page).toHaveURL(/\/save$/)
  await page.getByRole('button', { name: /^Save (Math|ML) Optimization$/ }).click()
  await expect(page.getByText(/^This (Math|ML) Optimization is saved\.$/)).toBeVisible({ timeout: 30_000 })
}

/**
 * Creates a portfolio of the signed-in user through the API and returns its id. Specs run on two workers against one
 * database (shared administrator account): a spec that needs a portfolio makes its own instead of taking whichever one
 * another spec left at the top of the sidebar.
 */
export async function createPortfolio(page: Page, name: string, baseCurrency = 'USD'): Promise<string> {
  await page.request.get('/api/v1/auth/antiforgery')
  const token = (await page.context().cookies()).find((c) => c.name === 'XSRF-TOKEN')?.value
  expect(token, 'antiforgery cookie').toBeTruthy()
  const response = await page.request.post('/api/v1/portfolios', {
    headers: { 'X-XSRF-TOKEN': token! },
    data: { name, baseCurrency, initialInvestment: 100_000 },
  })
  expect(response.status(), await response.text()).toBe(201)
  return ((await response.json()) as { id: string }).id
}

/**
 * Opens a portfolio and waits until this browser remembers it as the most recently opened one (the workspace stores it
 * once the portfolio list has loaded), so it heads the sidebar's list from then on (D-74).
 */
export async function openAsRecent(page: Page, portfolioId: string) {
  await page.goto(`/portfolios/${portfolioId}`)
  await expect.poll(() => page.evaluate(() => localStorage.getItem('po.selectedPortfolio')), { timeout: 15_000 }).toBe(portfolioId)
}
