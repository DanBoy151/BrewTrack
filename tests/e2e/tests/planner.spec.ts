import { expect, test, type APIRequestContext } from '@playwright/test'
import { cleanUp, createBrew, createFermenter, unique, week, type Brew } from './calendar-helpers'

// The order planner journey. It needs the stand-in for Brewfather, which replays the sanitised fixtures:
//   docker compose -f docker-compose.yml -f docker-compose.e2e.yml up -d --build --wait
const STUB = process.env.E2E_BREWFATHER_STUB ?? 'http://localhost:4010'
const LAGER_RECIPE = 'id-0074'   // 60 g of Saphir, which is not in the fixture inventory
const SEEDED = '5eed0000'

async function sync(request: APIRequestContext) {
  expect((await request.post('/api/integrations/brewfather/refresh?wait=true')).ok()).toBeTruthy()
}

async function linkRecipe(request: APIRequestContext, brew: Brew, bfRecipeId: string) {
  const b = await (await request.get(`/api/brews/${brew.id}`)).json()
  const { name, style, colour, volumeL, notes, fermenterId, startWeek, durationWeeks, version } = b
  const response = await request.put(`/api/brews/${brew.id}`, {
    data: { name, style, colour, volumeL, notes, fermenterId, startWeek, durationWeeks, version, bfRecipeId },
  })
  expect(response.ok(), await response.text()).toBeTruthy()
}

test.beforeEach(async ({ request }) => {
  await request.post(`${STUB}/__control`, { data: { reset: true } })
  await sync(request)
})

test.afterEach(async ({ request }) => {
  await cleanUp(request)
  const groups = (await (await request.get('/api/ingredients/groups')).json()) as { id: string; aliases: { id: string }[] }[]
  for (const g of groups.filter((x) => !x.id.startsWith(SEEDED))) {
    for (const a of g.aliases) await request.delete(`/api/ingredients/aliases/${a.id}`)
    const current = (await (await request.get('/api/ingredients/groups')).json()) as { id: string; version: string }[]
    const fresh = current.find((x) => x.id === g.id)
    if (fresh) await request.delete(`/api/ingredients/groups/${g.id}?version=${fresh.version}`)
  }
})

test('tick a brew, see what is missing, and match it to a stock item to get the difference', async ({ page, request }) => {
  const fermenter = await createFermenter(request, unique('Planner'))
  const name = unique('Lager')
  const brew = await createBrew(request, name, { fermenterId: fermenter.id, startWeek: week(4), durationWeeks: 2 })
  await linkRecipe(request, brew, LAGER_RECIPE)

  await page.goto('/')
  await page.getByRole('link', { name: 'Order Planner' }).click()
  await page.getByRole('checkbox', { name: new RegExp(name) }).check()

  const hops = page.getByRole('table', { name: 'Hops' })
  const saphir = hops.getByRole('row', { name: /Saphir/ })
  await expect(saphir).toContainText('60 g')
  await expect(saphir).toContainText('not matched to stock')

  // Pride of Ringwood stands in as the stock item: 155 g held against 60 g needed.
  await hops.getByRole('button', { name: 'Saphir' }).click()
  await hops.getByRole('combobox', { name: /Same as stock item/ }).selectOption('Pride of Ringwood')
  await hops.getByRole('button', { name: 'Match' }).click()

  const matched = hops.getByRole('row', { name: /^Pride of Ringwood/ })
  await expect(matched).toContainText('155 g')
  await expect(matched).toContainText('+95 g')

  // The choice is remembered.
  await page.reload()
  await expect(page.getByRole('checkbox', { name: new RegExp(name) })).toBeChecked()
})
