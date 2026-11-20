import { expect, test, type APIRequestContext } from '@playwright/test'

// Stage 6 smoke test (Implementation Plan, section 9). It needs the stand-in for Brewfather, which replays the sanitised fixtures:
//   docker compose -f docker-compose.yml -f docker-compose.e2e.yml up -d --build --wait
// The real Brewfather is never called.
const STUB = process.env.E2E_BREWFATHER_STUB ?? 'http://localhost:4010'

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
  await sync(request)
})

const WIDGETS = ['Brew calendar', 'Taps', 'Kegs', 'Competitions', 'Fermenting beers']

test('home shows every widget, with the fermenting beers and a way through to each module', async ({ page }) => {
  await page.goto('/')

  for (const title of WIDGETS) await expect(page.getByTestId(`widget-${title}`)).toBeVisible()
  await expect(page.getByTestId('widget-Providers')).toHaveCount(0)
  await expect(page.getByTestId('degraded-banner')).toHaveCount(0)
  await expect(page.getByTestId('widget-Brew calendar').getByText('This week')).toBeVisible()
  const batches = page.getByRole('list', { name: 'Fermenting beers' })
  await expect(batches.getByRole('listitem').first()).toBeVisible()
  await expect(batches).toContainText('Fermenting')

  await page.getByRole('link', { name: 'Open the keg grid' }).click()
  await expect(page).toHaveURL(/\/kegs$/)
})

test('with Brewfather stopped, home says so and still shows the saved batches and the other widgets', async ({ page, request }) => {
  await page.goto('/')
  const batches = page.getByRole('list', { name: 'Fermenting beers' })
  await expect(batches.getByRole('listitem').first()).toBeVisible()
  const before = await batches.getByRole('listitem').count()

  // Refresh now lives on the Brewfather page; the home screen reads again when the sync finishes.
  await stub(request, { mode: 'down' })
  await page.goto('/batches')
  await page.getByRole('button', { name: 'Refresh' }).click()
  await page.goto('/')

  await expect(page.getByTestId('degraded-banner')).toContainText('Brewfather cannot be reached')
  await expect(page.getByTestId('widget-Fermenting beers')).toContainText('last copy from Brewfather')
  await expect(batches.getByRole('listitem')).toHaveCount(before)   // the cached values are still there
  for (const title of WIDGETS) await expect(page.getByTestId(`widget-${title}`)).toBeVisible()

  await stub(request, { mode: 'ok' })
  await page.goto('/batches')
  await page.getByRole('button', { name: 'Refresh' }).click()
  await page.goto('/')
  await expect(page.getByTestId('degraded-banner')).toHaveCount(0)
})

test('the dashboard endpoint and the module endpoints agree about the batches in progress', async ({ request }) => {
  const dashboard = await (await request.get('/api/dashboard')).json()
  expect(dashboard.batches.state).toBe('ok')
  const ids = (dashboard.batches.data.batches as { batch: { id: string } }[]).map((b) => b.batch.id).sort()

  const modules = (await (await request.get('/api/brewfather/batches')).json()) as { id: string; status: string }[]
  const expected = modules.filter((b) => ['Brewing', 'Fermenting', 'Conditioning'].includes(b.status)).map((b) => b.id).sort()
  expect(ids).toEqual(expected)
})
