import { expect, test, type APIRequestContext } from '@playwright/test'
import { brewBlock, cleanUp as cleanUpCalendar, createBrew, createFermenter, openCalendar, unique, week } from './calendar-helpers'

// Stage 3 journeys (Implementation Plan, section 6). They need the stand-in for Brewfather, which replays the sanitised fixtures:
//   docker compose -f docker-compose.yml -f docker-compose.e2e.yml up -d --build --wait
// The real Brewfather is never called.
const STUB = process.env.E2E_BREWFATHER_STUB ?? 'http://localhost:4010'
const FERMENTING = 'id-0050'

const stub = (request: APIRequestContext, command: Record<string, unknown>) => request.post(`${STUB}/__control`, { data: command })

async function sync(request: APIRequestContext) {
  const response = await request.post('/api/integrations/brewfather/refresh?wait=true')
  expect(response.ok()).toBeTruthy()
}

async function provider(request: APIRequestContext) {
  const status = await (await request.get('/api/status')).json()
  return status.providers.find((p: { id: string }) => p.id === 'brewfather') as { state: string; lastError: string | null }
}

test.beforeEach(async ({ request }) => {
  await stub(request, { reset: true })
  await sync(request)   // a good sync first, so the copy exists and the provider has worked before
  await expect.poll(async () => (await provider(request)).state).toBe('healthy')
})

test.afterEach(async ({ request }) => {
  await stub(request, { reset: true })
  // Put things back: overrides cleared, brews that were linked to a batch deleted (which lets the batch go), the calendar tidied.
  for (const o of (await (await request.get('/api/overrides')).json()) as { id: string; version: string }[])
    await request.delete(`/api/overrides/${o.id}?version=${o.version}`)
  for (const b of (await (await request.get('/api/brews')).json()) as { id: string; version: string; bfBatchId: string | null }[])
    if (b.bfBatchId) await request.delete(`/api/brews/${b.id}?version=${b.version}`)
  await cleanUpCalendar(request)
  await sync(request)
})

test('the batches from Brewfather are listed, with the age of the copy', async ({ page }) => {
  await page.goto('/batches')

  const table = page.getByRole('table', { name: 'Brewfather batches' })
  await expect(table.getByRole('row')).toHaveCount(5)   // the header and the four fixture batches
  await expect(table).toContainText('Fermenting')
  await expect(table).toContainText('Conditioning')
  await expect(page.getByTestId('sync-status')).toContainText('Updated from Brewfather')
})

test('open a batch to see what was used, with the recipe amount beside it', async ({ page }) => {
  await page.goto('/batches')

  await page.getByRole('button', { name: /Open batch 154/ }).click()
  const panel = page.getByRole('dialog', { name: /Batch 154/ })
  await expect(panel.getByRole('region', { name: 'Ingredients' })).toContainText('Citra')
  await expect(panel.getByRole('region', { name: 'Ingredients' })).toContainText('100 g')
  await expect(panel.getByRole('region', { name: 'Fields' })).toContainText('Brew date')
})

test('on a wide screen the batch opens beside the list, and picking another one swaps it', async ({ page }) => {
  await page.setViewportSize({ width: 1440, height: 900 })
  await page.goto('/batches')
  const table = page.getByRole('table', { name: 'Brewfather batches' })

  await page.getByRole('button', { name: /Open batch 154/ }).click()
  const first = page.getByRole('dialog', { name: /Batch 154/ })
  await expect(first).toBeVisible()
  const list = (await table.boundingBox())!
  expect((await first.boundingBox())!.x).toBeGreaterThanOrEqual(list.x + list.width)

  await page.getByRole('button', { name: /Open batch 181/ }).click()
  await expect(page.getByRole('dialog', { name: /Batch 181/ })).toBeVisible()
  await expect(first).toHaveCount(0)
})

test('tag a planned brew to a batch from the brew editor', async ({ page, request }) => {
  const fermenter = await createFermenter(request, unique('Bucket'))
  const brew = await createBrew(request, unique('Planned'), { fermenterId: fermenter.id, startWeek: week(1), durationWeeks: 2 })
  await openCalendar(page)

  await brewBlock(page, brew.name).click()
  const editor = page.getByRole('dialog', { name: 'Edit brew' })
  await editor.getByRole('button', { name: 'Link a batch…' }).click()
  await page.getByRole('dialog', { name: 'Choose a Brewfather batch' }).getByRole('button', { name: /#154/ }).click()
  await expect(editor.getByTestId('linked-batch')).toContainText('#154')
  await editor.getByRole('button', { name: 'Done' }).click()

  await expect.poll(async () => (await (await request.get(`/api/brews/${brew.id}`)).json()).bfBatchId).toBe('id-0001')
  await page.goto('/batches')
  await expect(page.getByRole('row', { name: /154/ })).toContainText(brew.name)
})

test('a batch can be added to the brew list from its panel', async ({ page, request }) => {
  await page.goto('/batches')

  await page.getByRole('button', { name: /Open batch 181/ }).click()
  await page.getByRole('dialog', { name: /Batch 181/ }).getByRole('button', { name: 'Add to my brews' }).click()

  await expect(page.getByTestId('toast')).toContainText('is on the brew list')
  const brews = (await (await request.get('/api/brews')).json()) as { bfBatchId: string | null; source: string }[]
  expect(brews.find((b) => b.bfBatchId === FERMENTING)?.source).toBe('from_batch')
})

test('the banner appears when Brewfather starts failing and clears when it recovers', async ({ page, request }) => {
  await page.goto('/batches')
  await expect(page.getByRole('status').filter({ hasText: 'Brewfather is' })).toHaveCount(0)

  await stub(request, { mode: 'down' })
  await page.getByRole('button', { name: 'Refresh' }).click()

  const banner = page.getByRole('status').filter({ hasText: 'Brewfather is' })
  await expect(banner).toContainText('having problems, showing data from')
  await expect(banner).toContainText('Brewfather answered 503.')
  await expect(page.getByRole('table', { name: 'Brewfather batches' })).toBeVisible()   // the copy is still there to read

  await stub(request, { mode: 'ok' })
  await banner.getByRole('button', { name: 'Try again' }).click()
  await expect(page.getByRole('status').filter({ hasText: 'Brewfather is' })).toHaveCount(0)
  await expect.poll(async () => (await provider(request)).state).toBe('healthy')
})

test('a rejected key is down at once, and the banner names no key', async ({ page, request }) => {
  await stub(request, { mode: 'unauthorized' })
  await sync(request)

  await page.goto('/batches')
  const banner = page.getByRole('status').filter({ hasText: 'Brewfather is' })
  await expect(banner).toContainText('unreachable')
  await expect(banner).toContainText('refused the key')
  await expect(page.locator('body')).not.toContainText('e2e-key-NOT-A-REAL-KEY')
})

test('edit a batch, see Brewfather change it, and choose which to keep', async ({ page, request }) => {
  await page.goto('/batches')
  await page.getByRole('button', { name: /Open batch 181/ }).click()
  const panel = page.getByRole('dialog', { name: /Batch 181/ })

  await panel.getByRole('button', { name: 'Edit Name' }).click()
  await panel.getByLabel('Name (your value)').fill('Our House Pale')
  await panel.getByRole('button', { name: 'Save' }).click()
  await expect(panel.getByText('Our House Pale', { exact: true })).toBeVisible()
  await expect(panel).toContainText('edited')

  // Brewfather renames it; after a refresh the page flags it and changes nothing by itself.
  await stub(request, { touch: { id: FERMENTING, recipeName: 'Renamed In Brewfather' } })
  await page.getByRole('button', { name: 'Close' }).click()
  await page.getByRole('button', { name: 'Refresh' }).click()
  const review = page.getByRole('button', { name: /1 change to review/ })
  await expect(review).toBeVisible()
  await expect(page.getByRole('button', { name: /Open batch 181 Our House Pale/ })).toBeVisible()

  await review.click()
  const dialog = page.getByRole('dialog', { name: 'Changes to review' })
  await expect(dialog).toContainText('You have Our House Pale. Brewfather now says Renamed In Brewfather.')
  await dialog.getByRole('button', { name: /Keep mine/ }).click()
  await expect(dialog).toContainText('Nothing to review.')
  await dialog.getByRole('button', { name: 'Close' }).click()

  await expect(page.getByRole('button', { name: /to review/ })).toHaveCount(0)
  await expect(page.getByRole('button', { name: /Open batch 181 Our House Pale/ })).toBeVisible()
})

test('using Brewfather’s value instead drops the edit', async ({ page, request }) => {
  await page.goto('/batches')
  await page.getByRole('button', { name: /Open batch 181/ }).click()
  const panel = page.getByRole('dialog', { name: /Batch 181/ })
  await panel.getByRole('button', { name: 'Edit Name' }).click()
  await panel.getByLabel('Name (your value)').fill('Temporary name')
  await panel.getByRole('button', { name: 'Save' }).click()
  await expect(panel.getByText('Temporary name', { exact: true })).toBeVisible()

  await panel.getByRole('button', { name: "Use Brewfather's Name" }).click()

  await expect(panel.getByText('Temporary name')).toHaveCount(0)
  expect(((await (await request.get('/api/overrides')).json()) as unknown[]).length).toBe(0)
})
