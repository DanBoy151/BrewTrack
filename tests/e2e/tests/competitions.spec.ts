import { expect, test, type APIRequestContext } from '@playwright/test'
import { cleanUp, createFermenter, openCalendar, unique, week } from './calendar-helpers'

/**
 * The competition journeys (Implementation Plan, stage 4). Competitions cannot be deleted, so each test archives the ones it made,
 * and every lookup is by a unique name because the tests share one database.
 */
const made: string[] = []

test.afterEach(async ({ request }) => {
  await cleanUp(request)
  for (const id of made.splice(0)) await archive(request, id)
})

async function archive(request: APIRequestContext, id: string) {
  const current = await request.get(`/api/competitions/${id}`)
  if (!current.ok()) return
  const { version, retiredAt } = await current.json()
  if (!retiredAt) await request.post(`/api/competitions/${id}/retire`, { data: { version } })
}

async function createCompetition(request: APIRequestContext, name: string, shippingDeadline: string, extra: Record<string, unknown> = {}) {
  const response = await request.post('/api/competitions', { data: { name, shippingDeadline, ...extra } })
  expect(response.status()).toBe(201)
  const competition = (await response.json()).data as { id: string; version: string }
  made.push(competition.id)
  return competition
}

function dayFromToday(days: number): string {
  const d = new Date()
  d.setDate(d.getDate() + days)
  return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`
}

test('create a competition with a shipping date and see the three markers on the brew calendar', async ({ page, request }) => {
  const name = unique('State Champs')
  await createFermenter(request, unique('Bucket'))   // the calendar shows a grid only once there is a fermenter
  await page.goto('/competitions')
  await page.getByRole('button', { name: /Add (your first )?competition/ }).first().click()
  const dialog = page.getByRole('dialog', { name: 'Add competition' })
  await dialog.getByLabel('Name').fill(name)
  await dialog.getByLabel('Shipping (drop-off) deadline').fill(week(7))   // seven weeks out, so the other two fall inside the 12-week view
  await expect(dialog.getByLabel('Condition by')).toHaveValue(week(4))
  await expect(dialog.getByLabel('Brew by')).toHaveValue(week(1))
  await dialog.getByRole('button', { name: 'Add competition' }).click()

  const card = page.getByRole('article', { name })
  await expect(card).toBeVisible()
  const id = ((await (await page.request.get('/api/competitions')).json()) as { id: string; name: string }[]).find((c) => c.name === name)!.id
  made.push(id)

  await openCalendar(page)
  const flags = page.locator('.flag', { hasText: name })
  await expect(flags).toHaveCount(3)
  await expect(flags.locator('.kind')).toHaveText(['Brew by', 'Condition by', 'Ship by'])

  // The layer can be hidden and the choice is remembered.
  await page.getByRole('checkbox', { name: 'Deadlines' }).uncheck()
  await expect(page.locator('.flag', { hasText: name })).toHaveCount(0)
  await page.reload()
  await expect(page.getByRole('checkbox', { name: 'Deadlines' })).not.toBeChecked()
  await page.getByRole('checkbox', { name: 'Deadlines' }).check()
  await expect(page.locator('.flag', { hasText: name })).toHaveCount(3)
})

test('add an entry, record a medal, and see the points', async ({ page, request }) => {
  const name = unique('Open Comp')
  const beer = unique('Pale Ale')
  await createCompetition(request, name, week(7), { judgingDate: week(8) })
  const brew = await request.post('/api/brews', { data: { name: beer } })
  expect(brew.status()).toBe(201)

  await page.goto('/competitions')
  const card = page.getByRole('article', { name })
  await card.getByRole('button', { name: '＋ Enter a beer' }).click()
  const entry = page.getByRole('dialog', { name: 'Enter a beer' })
  await entry.getByRole('combobox').selectOption({ label: beer })
  await entry.getByLabel('Category').fill('Pale')
  await entry.getByRole('button', { name: 'Enter beer' }).click()
  await expect(card.getByText(beer)).toBeVisible()

  await card.getByRole('button', { name: `Result for ${beer}` }).click()
  const result = page.getByRole('dialog', { name: 'Result' })
  await result.getByLabel('Medal').selectOption('gold')
  await result.getByRole('button', { name: 'Save result' }).click()

  await expect(card.getByText('3 pts')).toBeVisible()
  await expect(card.getByText('Gold', { exact: true })).toBeVisible()
  await expect(page.getByTestId('tally').getByText(/Gold [1-9]/)).toBeVisible()
  const boty = await (await request.get(`/api/boty?year=${week(8).slice(0, 4)}`)).json()
  expect(boty.entries.some((e: { brewName: string; points: number }) => e.brewName === beer && e.points === 3)).toBe(true)
})

test('a deadline reminder pops up once, and the list keeps it', async ({ page, request }) => {
  const name = unique('Soon Comp')
  await createCompetition(request, name, dayFromToday(3))   // the shipping deadline is inside the seven-day lead time

  await page.goto('/competitions')
  const popup = page.getByRole('status').filter({ hasText: name })
  await expect(popup).toBeVisible()

  await page.reload()
  await expect(page.getByRole('article', { name })).toBeVisible()
  await expect(page.getByRole('status').filter({ hasText: name })).toHaveCount(0)   // shown once

  await page.goto('/notifications')
  await expect(page.getByText(`Ship by`, { exact: false }).filter({ hasText: name })).toBeVisible()
})
