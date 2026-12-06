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
