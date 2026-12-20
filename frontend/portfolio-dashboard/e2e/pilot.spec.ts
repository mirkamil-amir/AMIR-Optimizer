import { expect, test } from '@playwright/test'
import { ADMIN_STATE, admin, approve, register, requireAdminCredentials, signIn, signOut, strongPassword, uniqueEmail } from './helpers'

// Matrix Pilot, the chat copilot (D-88, AMIR-73). The e2e stack runs Pilot's test script (PILOT_PROVIDER=Mock), not an AI:
// it calls one tool and answers with a fixed sentence.
test.beforeAll(requireAdminCredentials)

test.describe('administrator', () => {
  test.use({ storageState: ADMIN_STATE })

  test('chats beside the page: asks, sees the tools used, finds the chat again and deletes it', async ({ page }) => {
    await page.goto('/')
    await page.getByRole('button', { name: 'Pilot' }).click()
    const panel = page.getByRole('complementary', { name: 'Matrix Pilot' })
    await expect(panel.getByText(/Test script – not an AI/)).toBeVisible()
    await expect(panel.getByText(/^Today \(UTC\): \d+ messages$/)).toBeVisible() // administrators: no daily limit (AMIR-77, owner 2026-12-09)

    await panel.getByRole('button', { name: 'What is in my portfolios?' }).click()
    await expect(panel.getByText('What is in my portfolios?')).toBeVisible()
    await expect(panel.getByText('Test script – not an AI. I looked at 1 tool result(s).')).toBeVisible({ timeout: 30_000 })
    await panel.getByText('Used: Read your portfolios').click()
    await expect(panel.locator('pre').first()).toBeVisible()

    // A follow-up in the same chat, sent with Enter.
    await panel.getByLabel('Message to Pilot').fill('And my watchlist?')
    await panel.getByLabel('Message to Pilot').press('Enter')
    await expect(panel.getByText('And my watchlist?')).toBeVisible()
    await expect(panel.getByText(/I looked at 2 tool result/)).toBeVisible({ timeout: 30_000 })

    // The panel stays open while moving through the app, and the chat is listed.
    await page.getByRole('navigation', { name: 'Primary' }).getByRole('link', { name: 'Atlas' }).click()
    await expect(panel).toBeVisible()
    await panel.getByRole('button', { name: 'Chats' }).click()
    const chats = panel.getByRole('list', { name: 'Your Pilot chats' })
    await expect(chats.getByText('What is in my portfolios?')).toBeVisible()
    await chats.getByRole('button', { name: 'Delete chat What is in my portfolios?' }).click()
    await expect(chats.getByText('What is in my portfolios?')).toHaveCount(0)

    await panel.getByRole('button', { name: 'Close' }).click()
    await expect(panel).toHaveCount(0)
  })

  test('the chat panel is made wider by dragging its left edge (AMIR-78)', async ({ page }) => {
    await page.setViewportSize({ width: 1600, height: 900 })
    await page.goto('/')
    await page.evaluate(() => localStorage.removeItem('matrix.pilot.width'))
    await page.getByRole('button', { name: 'Pilot' }).click()
    const panel = page.getByRole('complementary', { name: 'Matrix Pilot' })
    const before = (await panel.boundingBox())!.width
    const edge = (await panel.getByRole('separator', { name: 'Resize Pilot' }).boundingBox())!
    await page.mouse.move(edge.x + edge.width / 2, edge.y + 200)
    await page.mouse.down()
    await page.mouse.move(edge.x - 200, edge.y + 200, { steps: 8 })
    await page.mouse.up()
    const after = (await panel.boundingBox())!.width
    expect(after).toBeGreaterThan(before + 150)
    await page.reload()
    await page.getByRole('complementary', { name: 'Matrix Pilot' }).waitFor()
    expect(Math.abs((await page.getByRole('complementary', { name: 'Matrix Pilot' }).boundingBox())!.width - after)).toBeLessThan(2) // remembered
    await page.evaluate(() => localStorage.removeItem('matrix.pilot.width'))
  })

  // AMIR-76: Pilot only prepares a change; it happens when the owner presses the card's button.
  test('prepares a portfolio that is created only when the owner confirms it', async ({ page }) => {
    const name = `Pilot e2e ${Date.now()}`
    await page.goto('/')
    await page.getByRole('button', { name: 'Pilot' }).click()
    const panel = page.getByRole('complementary', { name: 'Matrix Pilot' })
    await panel.getByLabel('Message to Pilot').fill(`Create the portfolio ${name}`)
    await panel.getByLabel('Message to Pilot').press('Enter')

    const card = panel.getByRole('region', { name: `Action: Create the portfolio “${name}” in USD with 100,000 USD simulated cash` })
    await expect(card.getByText('Waiting for your confirmation')).toBeVisible({ timeout: 30_000 })
    const listed = async () => ((await (await page.request.get('/api/v1/portfolios')).json()) as { name: string }[]).some((p) => p.name === name)
    expect(await listed()).toBe(false)
    const waiting = panel.getByRole('region', { name: 'Waiting for you' })
    await expect(waiting.getByText(`Create the portfolio “${name}”`, { exact: false })).toBeVisible() // AMIR-78: cannot scroll away

    await card.getByRole('button', { name: 'Create portfolio' }).click()
    await expect(card.getByText(`Created the portfolio “${name}”.`)).toBeVisible()
    await expect(card.getByRole('button', { name: 'Create portfolio' })).toHaveCount(0)
    await expect(waiting).toHaveCount(0)
    await expect(panel.getByText(`Matrix: the owner confirmed “Create the portfolio “${name}”`, { exact: false })).toBeVisible()
    expect(await listed()).toBe(true)

    await card.getByRole('link', { name: 'Open in Matrix' }).click()
    await expect(page).toHaveURL(/\/portfolios\/[0-9a-f-]{36}$/)
  })
})

test('a student sees no Pilot and the API refuses it', async ({ page }) => {
  const email = uniqueEmail('nopilot')
  await register(page, 'E2E No Pilot', email)
  await signIn(page, admin.email, admin.password)
  await approve(page, email)
  await signOut(page)
  await signIn(page, email, strongPassword)
  await expect(page.getByRole('navigation', { name: 'Primary' })).toBeVisible()
  await expect(page.getByRole('button', { name: 'Pilot' })).toHaveCount(0)
  expect((await page.request.get('/api/v1/pilot/status')).status()).toBe(403)
})
