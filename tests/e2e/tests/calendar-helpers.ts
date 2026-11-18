import { expect, type APIRequestContext, type Locator, type Page } from '@playwright/test'

/**
 * Helpers for the calendar journeys. The tests share one database and nothing can be deleted through the API, so each
 * test creates its own fermenters with a unique name and finds its rows by that name.
 */

export function unique(prefix: string): string {
  return `${prefix} ${Date.now().toString(36)}${Math.floor(Math.random() * 1296).toString(36)}`
}

/** The Monday of this week in the browser's own time zone, as YYYY-MM-DD, plus a number of weeks. */
export function week(offset = 0): string {
  const now = new Date()
  const monday = new Date(now.getFullYear(), now.getMonth(), now.getDate() - ((now.getDay() + 6) % 7) + offset * 7)
  const y = monday.getFullYear()
  const m = String(monday.getMonth() + 1).padStart(2, '0')
  const d = String(monday.getDate()).padStart(2, '0')
  return `${y}-${m}-${d}`
}

/** Everything a test created, so it can be tidied away afterwards and the next test starts with a clean calendar. */
const created: { fermenters: string[]; brews: string[] } = { fermenters: [], brews: [] }

export interface Fermenter { id: string; name: string; version: string }
export interface Brew { id: string; name: string; version: string }

export async function createFermenter(request: APIRequestContext, name: string): Promise<Fermenter> {
  const response = await request.post('/api/fermenters', {
    data: { name, type: 'bucket', capacityL: 25, pressureCapable: false, tempControlled: false, notes: null },
  })
  expect(response.status()).toBe(201)
  const fermenter = (await response.json()).data as Fermenter
  created.fermenters.push(fermenter.id)
  return fermenter
}

export async function createBrew(
  request: APIRequestContext,
  name: string,
  slot?: { fermenterId: string; startWeek: string; durationWeeks: number },
): Promise<Brew> {
  const response = await request.post('/api/brews', {
    data: {
      name, style: null, colour: null, volumeL: null, notes: null,
      fermenterId: slot?.fermenterId ?? null, startWeek: slot?.startWeek ?? null, durationWeeks: slot?.durationWeeks ?? null,
    },
  })
  expect(response.status()).toBe(201)
  const brew = (await response.json()).data as Brew
  created.brews.push(brew.id)
  return brew
}

/**
 * Deletes the test's brews (soft) and retires its fermenters, through the API. A retired fermenter with no brews
 * is hidden from the calendar, so later tests do not have to scroll past this one's rows. Call from afterEach.
 */
export async function cleanUp(request: APIRequestContext) {
  const { brews, fermenters } = created
  created.brews = []
  created.fermenters = []
  for (const id of brews) {
    const current = await request.get(`/api/brews/${id}`)
    if (!current.ok()) continue
    const { version, deletedAt } = await current.json()
    if (!deletedAt) await request.delete(`/api/brews/${id}?version=${version}`)
  }
  for (const id of fermenters) {
    const current = await request.get(`/api/fermenters/${id}`)
    if (!current.ok()) continue
    const { version, retiredAt } = await current.json()
    if (!retiredAt) await request.post(`/api/fermenters/${id}/retire`, { data: { version } })
  }
}

export async function getBrew(request: APIRequestContext, id: string) {
  const response = await request.get(`/api/brews/${id}`)
  expect(response.ok()).toBeTruthy()
  return response.json() as Promise<{ fermenterId: string | null; startWeek: string | null; durationWeeks: number | null; name: string; deletedAt: string | null }>
}

export async function openCalendar(page: Page) {
  await page.goto('/brews')
  await expect(page.getByRole('grid')).toBeVisible()
}

/**
 * Scrolls so that the given fermenter rows are both on screen. The tests share one database, so earlier tests'
 * fermenters push a new test's rows below the fold, and mouse positions outside the viewport reach nothing.
 */
export async function showRows(page: Page, ...fermenterNames: string[]) {
  const first = row(page, fermenterNames[0])
  const last = row(page, fermenterNames[fermenterNames.length - 1])
  await first.scrollIntoViewIfNeeded()
  await last.scrollIntoViewIfNeeded()
  const [a, b] = await Promise.all([first.boundingBox(), last.boundingBox()])
  if (a && b) {
    const middle = (a.y + b.y + b.height) / 2
    await page.evaluate((m) => window.scrollBy(0, m - window.innerHeight / 2), middle)
  }
}

export const row = (page: Page, fermenterName: string): Locator => page.getByRole('row', { name: fermenterName, exact: true })

export const brewBlock = (page: Page, name: string): Locator => page.getByRole('gridcell', { name: new RegExp(`^${name},`) })

/** The centre of a week column, from its header. */
export async function weekX(page: Page, weekStart: string): Promise<number> {
  const box = await page.locator(`.week-head[data-week="${weekStart}"]`).boundingBox()
  if (!box) throw new Error(`Week ${weekStart} is not on screen`)
  return box.x + box.width / 2
}

export async function rowY(page: Page, fermenterName: string): Promise<number> {
  const box = await row(page, fermenterName).getByTestId('grid-cells').boundingBox()
  if (!box) throw new Error(`Row ${fermenterName} is not on screen`)
  return box.y + box.height / 2
}

export async function center(locator: Locator): Promise<{ x: number; y: number }> {
  const box = await locator.boundingBox()
  if (!box) throw new Error('Not on screen')
  return { x: box.x + box.width / 2, y: box.y + box.height / 2 }
}

/** Press, move in steps (so the page sees a drag, not a jump), release. */
export async function dragMouse(page: Page, from: { x: number; y: number }, to: { x: number; y: number }) {
  await page.mouse.move(from.x, from.y)
  await page.mouse.down()
  await page.mouse.move((from.x + to.x) / 2, (from.y + to.y) / 2, { steps: 6 })
  await page.mouse.move(to.x, to.y, { steps: 6 })
  await page.mouse.up()
}

/** Waits until the API says the brew is where the test expects (the page sends the command and reloads asynchronously). */
export async function expectBrew(
  request: APIRequestContext,
  id: string,
  expected: Partial<{ fermenterId: string | null; startWeek: string | null; durationWeeks: number | null; name: string }>,
) {
  await expect.poll(async () => {
    const b = await getBrew(request, id)
    return Object.fromEntries(Object.keys(expected).map((k) => [k, b[k as keyof typeof b]]))
  }).toEqual(expected)
}
