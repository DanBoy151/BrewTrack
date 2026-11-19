import { expect, test, type APIRequestContext } from '@playwright/test'

// Stage 5 journeys (Implementation Plan, section 8). They need the stand-in for Brewfather, which replays the sanitised fixtures:
//   docker compose -f docker-compose.yml -f docker-compose.e2e.yml up -d --build --wait
// The real Brewfather is never called. The fixture batches that count (Brewing onwards) are 154, 157 and 181; batch 182 is Planning.
const STUB = process.env.E2E_BREWFATHER_STUB ?? 'http://localhost:4010'
const COMPLETED = 'id-0001'
const SEEDED = '5eed0000'   // the hop groups the migration seeds start with this, and they stay

const stub = (request: APIRequestContext, command: Record<string, unknown>) => request.post(`${STUB}/__control`, { data: command })

async function sync(request: APIRequestContext) {
  const response = await request.post('/api/integrations/brewfather/refresh?wait=true')
  expect(response.ok()).toBeTruthy()
}

test.beforeEach(async ({ request }) => {
  await stub(request, { reset: true })
  await sync(request)
})

test.afterEach(async ({ request }) => {
  await stub(request, { reset: true })
  for (const o of (await (await request.get('/api/overrides')).json()) as { id: string; version: string }[])
    await request.delete(`/api/overrides/${o.id}?version=${o.version}`)
  // Groups the test made go; the seeded ones stay. A group can only be deleted once its names are removed.
  const groups = (await (await request.get('/api/ingredients/groups')).json()) as { id: string; version: string; aliases: { id: string }[] }[]
  for (const g of groups.filter((x) => !x.id.startsWith(SEEDED))) {
    for (const a of g.aliases) await request.delete(`/api/ingredients/aliases/${a.id}`)
    const current = (await (await request.get('/api/ingredients/groups')).json()) as { id: string; version: string }[]
    const fresh = current.find((x) => x.id === g.id)
    if (fresh) await request.delete(`/api/ingredients/groups/${g.id}?version=${fresh.version}`)
  }
  await sync(request)
})

test('merge two hop names in the grouping manager and see the totals combine in the table and the pie chart', async ({ page }) => {
  await page.goto('/ingredients')
  await page.getByRole('button', { name: 'Hops' }).click()

  const table = page.getByRole('table')
  await expect(table.getByRole('row', { name: /^Rakau/ })).toContainText('100 g')
  await expect(table.getByRole('row', { name: /^Nectaron/ })).toContainText('100 g')

  await page.getByRole('button', { name: /Group names/ }).click()
  const dialog = page.getByRole('dialog', { name: 'Group names' })
  await dialog.getByRole('button', { name: 'Assign Rakau' }).click()
  await expect(dialog.getByRole('listitem', { name: 'Group Rakau' })).toBeVisible()
  await dialog.getByRole('button', { name: 'Assign Nectaron' }).click()
  await expect(dialog.getByRole('listitem', { name: 'Group Nectaron' })).toBeVisible()

  await dialog.getByLabel('Merge Nectaron into').selectOption({ label: 'Rakau' })
  await dialog.getByRole('button', { name: 'Merge Nectaron' }).click()
  await expect(dialog.getByRole('listitem', { name: /^Group / }).filter({ hasText: 'nectaron' })).toHaveCount(1)
  await expect(dialog.getByRole('listitem', { name: 'Group Nectaron' })).toHaveCount(0)
  await dialog.getByRole('button', { name: 'Close' }).click()

  // The two names are one row at the sum, and the chart's legend says the same.
  await expect(table.getByRole('row', { name: /^Rakau/ })).toContainText('200 g')
  await expect(table.getByRole('row', { name: /^Nectaron/ })).toHaveCount(0)
  const chart = page.getByRole('figure', { name: 'Hops by weight' })
  await expect(chart.getByText(/^Rakau, 200 g,/)).toBeVisible()
  await expect(chart.locator('canvas')).toBeVisible()
})

test('a total opens to the batch lines behind it, and a year is chosen from the batches that exist', async ({ page, request }) => {
  const set = await request.put('/api/overrides', { data: { entityType: 'bf_batch', entityId: COMPLETED, field: 'brewDate', value: '2019-06-01' } })
  expect(set.ok()).toBeTruthy()

  await page.goto('/ingredients')
  await page.getByRole('button', { name: 'Hops' }).click()
  await page.getByRole('button', { name: 'Batches for Rakau' }).click()

  const lines = page.getByRole('list', { name: 'Batch lines for Rakau' })
  await expect(lines.getByRole('listitem')).toHaveCount(1)
  await expect(lines).toContainText('#154')
  await expect(lines).toContainText('100 g')
  await expect(lines).toContainText('date edited')   // the batch is counted in 2019 because of the date set on it

  // The year the date was moved to is now one to choose, and it holds only that batch.
  await page.getByRole('combobox', { name: 'Year' }).selectOption('2019')
  await expect(page.getByText(/1 batch in 2019/)).toBeVisible()
  await expect(page.getByRole('table').getByRole('row', { name: /^Rakau/ })).toBeVisible()
  await expect(page.getByRole('table').getByRole('row', { name: /^Mosaic/ })).toHaveCount(0)
})

test('the planning batch is left out and the units follow the setting', async ({ page, request }) => {
  await page.goto('/ingredients')
  await page.getByRole('button', { name: 'Hops' }).click()

  await expect(page.getByRole('table').getByRole('row', { name: /^Simcoe/ })).toHaveCount(0)   // only in the Planning batch
  await expect(page.getByRole('table').getByRole('row', { name: /^Mosaic/ })).toContainText('100 g')

  const settings = await (await request.get('/api/settings')).json()
  try {
    await request.patch('/api/settings', { data: { 'units.system': 'imperial' } })
    await page.reload()
    await page.getByRole('button', { name: 'Hops' }).click()
    await expect(page.getByRole('table').getByRole('row', { name: /^Mosaic/ })).toContainText('3.5 oz')
  } finally {
    await request.patch('/api/settings', { data: { 'units.system': settings['units.system'] } })
  }
})
