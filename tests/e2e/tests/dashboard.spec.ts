import { expect, test, type APIRequestContext } from '@playwright/test'
import { cleanUp, createFermenter, unique } from './calendar-helpers'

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

const WIDGETS = ['Needs attention', 'Fermenters', 'On tap', 'Competitions']

test('home shows every card, with the fermenting beers and a way through to each module', async ({ page }) => {
  await page.goto('/')

  for (const title of WIDGETS) await expect(page.getByTestId(`widget-${title}`)).toBeVisible()
  await expect(page.getByTestId('widget-Providers')).toHaveCount(0)
  await expect(page.getByTestId('degraded-banner')).toHaveCount(0)
  // The sanitised batches are not on the calendar of an empty database, so they are listed under the timeline.
  const batches = page.getByRole('list', { name: 'Fermenting beers not on the calendar' })
  await expect(batches.getByRole('listitem').first()).toBeVisible()

  await page.getByRole('link', { name: /^Brewer of the Year/ }).click()
  await expect(page).toHaveURL(/\/competitions$/)
})

test('the two buttons on home open the right dialog on the screen they lead to', async ({ page }) => {
  await page.goto('/')
  await page.getByRole('link', { name: 'Plan a brew' }).click()
  await expect(page.getByRole('dialog', { name: /brew/i })).toBeVisible()
  await expect(page).toHaveURL(/\/brews$/)

  await page.goto('/')
  await page.getByRole('link', { name: 'Fill a keg' }).click()
  // With no kegs yet it offers to add one, otherwise it asks which keg.
  await expect(page.getByRole('dialog', { name: /Which keg are you filling|Add keg/ })).toBeVisible()
  await expect(page).toHaveURL(/\/kegs$/)
})

test('with Brewfather stopped, home says so and still shows the saved batches and the other widgets', async ({ page, request }) => {
  await page.goto('/')
  const batches = page.getByRole('list', { name: 'Fermenting beers not on the calendar' })
  await expect(batches.getByRole('listitem').first()).toBeVisible()
  const before = await batches.getByRole('listitem').count()

  // Refresh now lives on the Brewfather page; the home screen reads again when the sync finishes.
  await stub(request, { mode: 'down' })
  await page.goto('/batches')
  await page.getByRole('button', { name: 'Refresh' }).click()
  // Leaving before the refresh has failed would find the provider still healthy.
  const trouble = page.getByRole('status').filter({ hasText: 'Brewfather is' })
  await expect(trouble).toBeVisible()
  await page.goto('/')

  await expect(page.getByTestId('degraded-banner')).toContainText('Brewfather cannot be reached')
  await expect(page.getByTestId('widget-Fermenters')).toContainText('last copy from Brewfather')
  await expect(batches.getByRole('listitem')).toHaveCount(before)   // the cached values are still there
  for (const title of WIDGETS) await expect(page.getByTestId(`widget-${title}`)).toBeVisible()

  await stub(request, { mode: 'ok' })
  await page.goto('/batches')
  await page.getByRole('button', { name: 'Refresh' }).click()
  await expect(trouble).toHaveCount(0)
  await page.goto('/')
  await expect(page.getByTestId('degraded-banner')).toHaveCount(0)
})

test('the dashboard endpoint and the module endpoints agree about the fermenting batches', async ({ request }) => {
  const dashboard = await (await request.get('/api/dashboard')).json()
  expect(dashboard.batches.state).toBe('ok')
  const ids = (dashboard.batches.data.batches as { batch: { id: string } }[]).map((b) => b.batch.id).sort()

  const modules = (await (await request.get('/api/brewfather/batches')).json()) as { id: string; status: string }[]
  const expected = modules.filter((b) => b.status === 'Fermenting').map((b) => b.id).sort()
  expect(ids).toEqual(expected)
})

for (const [name, width, height] of [['a desktop', 1440, 900], ['a small laptop', 1280, 720], ['a tablet on its side', 1180, 820], ['a tablet upright', 834, 1194]] as const) {
  test(`home fits ${name} without scrolling the page, however much is in a card`, async ({ page, request }) => {
    for (let i = 1; i <= 12; i++) await createFermenter(request, unique(`Vessel ${i}`))
    await page.setViewportSize({ width, height })
    await page.goto('/')

    for (const title of WIDGETS) await expect(page.getByTestId(`widget-${title}`).getByRole('heading', { level: 2 })).toBeInViewport()
    for (const action of ['Plan a brew', 'Fill a keg']) await expect(page.getByRole('link', { name: action })).toBeInViewport()
    expect(await page.evaluate(() => document.documentElement.scrollHeight - window.innerHeight)).toBeLessThanOrEqual(0)

    // The twelve fermenters do not fit their card, so the card scrolls under its heading.
    const body = page.getByTestId('widget-Fermenters').locator('.body')
    expect(await body.evaluate((el) => el.scrollHeight > el.clientHeight)).toBe(true)
    const last = page.getByTestId('widget-Fermenters').getByRole('listitem').filter({ hasText: 'Vessel 12' }).first()
    await last.scrollIntoViewIfNeeded()
    await expect(last).toBeInViewport()
    await expect(page.getByTestId('widget-Fermenters').getByRole('heading', { level: 2 })).toBeInViewport()

    await cleanUp(request)
  })
}
