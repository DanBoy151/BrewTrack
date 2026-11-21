import { expect, type APIRequestContext, type Locator, type Page } from '@playwright/test'
import { center, dragMouse } from './calendar-helpers'

export { center, dragMouse, unique, week } from './calendar-helpers'

/**
 * Helpers for the keg and tap journeys. The tests share one database and nothing is deleted through the API, so each test
 * creates its own kegs, taps and locations with unique names, finds them by name, and tidies up afterwards: taps and kegs are
 * retired, loans returned, and fills removed (or marked empty when they have been on a tap), so later tests start clean.
 */
const created = {
  kegs: [] as string[], taps: [] as string[], locations: [] as string[], brews: [] as string[],
}

export interface Row { id: string; name: string; version: string }

async function post<T>(request: APIRequestContext, url: string, data: unknown, status = 201): Promise<T> {
  const response = await request.post(url, { data })
  expect(response.status(), await response.text()).toBe(status)
  return (await response.json()).data as T
}

export const createKeg = async (request: APIRequestContext, name: string, volumeL = 19): Promise<Row> => {
  const keg = await post<Row>(request, '/api/kegs', { name, volumeL, type: 'corny ball-lock', notes: null })
  created.kegs.push(keg.id)
  return keg
}

export async function createFill(
  request: APIRequestContext, kegId: string, label: string, filledWeek: string, options: { brewId?: string; status?: string; expectedEmptyWeek?: string } = {},
): Promise<Row & { kegId: string }> {
  return post(request, '/api/keg-fills', {
    kegId, label: options.brewId ? null : label, brewId: options.brewId ?? null, volumeL: 18, filledWeek,
    expectedEmptyWeek: options.expectedEmptyWeek ?? null, status: options.status ?? 'filled', notes: null,
  })
}

/** Registers a keg the test made through the screen (not the API) so it is tidied away too. */
export async function trackKeg(request: APIRequestContext, name: string): Promise<Row> {
  const kegs = (await (await request.get('/api/kegs')).json()) as Row[]
  const keg = kegs.find((k) => k.name === name)
  if (!keg) throw new Error('No keg called ' + name)
  created.kegs.push(keg.id)
  return keg
}

export const createLocation = async (request: APIRequestContext, name: string): Promise<Row> => {
  const location = await post<Row>(request, '/api/tap-locations', { name })
  created.locations.push(location.id)
  return location
}

export async function createTap(request: APIRequestContext, name: string, locationId: string): Promise<Row> {
  const types = (await (await request.get('/api/tap-types')).json()) as Row[]
  const tap = await post<Row>(request, '/api/taps', { name, locationId, typeId: types[0].id, notes: null })
  created.taps.push(tap.id)
  return tap
}

export async function createBrew(request: APIRequestContext, name: string): Promise<Row> {
  const brew = await post<Row>(request, '/api/brews', {
    name, style: null, colour: null, volumeL: null, notes: null, fermenterId: null, startWeek: null, durationWeeks: null,
  })
  created.brews.push(brew.id)
  return brew
}

export async function assignFill(request: APIRequestContext, tapId: string, kegFillId: string) {
  await post(request, `/api/taps/${tapId}/assign`, { kegFillId, at: null, moveFromTap: null, replace: true }, 200)
}

/** Tidies away everything the test created. Call from afterEach. */
export async function cleanUp(request: APIRequestContext) {
  const { taps, kegs, locations, brews } = created
  created.taps = []
  created.kegs = []
  created.locations = []
  created.brews = []

  for (const id of taps) {
    const current = await request.get('/api/taps?includeRetired=true')
    const tap = ((await current.json()) as (Row & { retiredAt: string | null })[]).find((t) => t.id === id)
    if (tap && !tap.retiredAt) await request.post(`/api/taps/${id}/retire`, { data: { version: tap.version } })
  }
  for (const kegId of kegs) {
    const loans = (await (await request.get(`/api/keg-loans?kegId=${kegId}&open=true`)).json()) as Row[]
    for (const loan of loans) await request.post(`/api/keg-loans/${loan.id}/return`, { data: { returnedOn: null, version: loan.version } })

    const fills = (await (await request.get(`/api/kegs/${kegId}/fills`)).json()) as (Row & { filledWeek: string; status: string })[]
    for (const fill of fills) {
      const removed = await request.delete(`/api/keg-fills/${fill.id}?version=${fill.version}`)
      // A fill that has been on a tap cannot be removed. Ending it in its own week keeps it out of later windows.
      if (!removed.ok() && fill.status !== 'emptied') {
        await request.post(`/api/keg-fills/${fill.id}/empty`, { data: { emptiedWeek: fill.filledWeek, version: fill.version } })
      }
    }
    const keg = (await (await request.get(`/api/kegs/${kegId}`)).json()).keg as Row & { retiredAt: string | null }
    if (!keg.retiredAt) await request.post(`/api/kegs/${kegId}/retire`, { data: { version: keg.version } })
  }
  for (const id of brews) {
    const current = await request.get(`/api/brews/${id}`)
    if (!current.ok()) continue
    const { version, deletedAt } = await current.json()
    if (!deletedAt) await request.delete(`/api/brews/${id}?version=${version}&force=true`)
  }
  for (const id of locations) {
    const all = (await (await request.get('/api/tap-locations?includeRetired=true')).json()) as (Row & { retiredAt: string | null })[]
    const location = all.find((l) => l.id === id)
    if (location && !location.retiredAt) await request.post(`/api/tap-locations/${id}/retire`, { data: { version: location.version } })
  }
}

// ---- Screens ---------------------------------------------------------------------------------------------------

export async function openKegs(page: Page) {
  await page.goto('/kegs')
  await expect(page.getByRole('heading', { name: 'Kegs', exact: true })).toBeVisible()
}

export async function openTaps(page: Page) {
  await page.goto('/taps')
  await expect(page.getByRole('heading', { name: 'Taps', exact: true })).toBeVisible()
}

export const kegRow = (page: Page, name: string): Locator => page.getByRole('row', { name, exact: true })
export const tapCard = (page: Page, name: string): Locator => page.getByRole('article', { name, exact: true })
export const kegChip = (page: Page, beer: string): Locator =>
  page.getByRole('complementary', { name: 'Kegs to pour' }).getByRole('button', { name: new RegExp(`^${beer},`) })

/** Presses a keg chip and drags it over a tap card, then lets go. */
export async function dragKegToTap(page: Page, beer: string, tap: string) {
  await kegChip(page, beer).scrollIntoViewIfNeeded()
  await tapCard(page, tap).scrollIntoViewIfNeeded()
  await dragMouse(page, await center(kegChip(page, beer)), await center(tapCard(page, tap).locator('[data-tap-zone="pour"]')))
}

/** Waits until the API says the tap has this fill on it (or nothing, with null). */
export async function expectOnTap(request: APIRequestContext, tapId: string, fillId: string | null) {
  await expect.poll(async () => {
    const history = (await (await request.get(`/api/taps/${tapId}/history`)).json()) as { kegFillId: string; toAt: string | null }[]
    return history.find((h) => h.toAt === null)?.kegFillId ?? null
  }).toBe(fillId)
}
