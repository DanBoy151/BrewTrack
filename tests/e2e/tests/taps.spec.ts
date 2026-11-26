import { expect, test } from '@playwright/test'
import {
  assignFill, cleanUp, createBrew, createFill, createKeg, createLocation, createTap, dragKegToTap, expectOnTap, kegChip, openTaps, tapCard, unique, week,
} from './kegs-helpers'

test.afterEach(({ request }) => cleanUp(request))

// Stage 2 journeys for the tap board (Implementation Plan, section 5). Desktop, with the mouse. The tablet ones are in kegs-tablet.spec.ts.
// The fills are well in the past, so they never show in the keg grid's window when a test is tidied away.

async function setUp(request: Parameters<typeof createKeg>[0]) {
  const location = await createLocation(request, unique('Bar'))
  const tap1 = await createTap(request, unique('Tap A'), location.id)
  const tap2 = await createTap(request, unique('Tap B'), location.id)
  // Beer names are unique too, so a database that already holds kegs of the same beer cannot confuse a test.
  const stoutName = unique('Winter Stout')
  const paleName = unique('House Pale')
  const stout = await createFill(request, (await createKeg(request, unique('Keg S'))).id, stoutName, week(-12))
  const pale = await createFill(request, (await createKeg(request, unique('Keg P'))).id, paleName, week(-12))
  return { location, tap1, tap2, stout, pale, stoutName, paleName }
}

test('drag a keg onto a tap, then drag another onto it and agree to replace it', async ({ page, request }) => {
  const { tap1, stout, pale, stoutName, paleName } = await setUp(request)
  await openTaps(page)

  await dragKegToTap(page, stoutName, tap1.name)
  await expectOnTap(request, tap1.id, stout.id)
  await expect(tapCard(page, tap1.name)).toContainText(stoutName)

  await dragKegToTap(page, paleName, tap1.name)
  const confirm = page.getByRole('alertdialog')
  await expect(confirm).toContainText(stoutName)
  await expect(confirm).toContainText('It comes off.')
  await confirm.getByRole('button', { name: 'Replace' }).click()

  await expectOnTap(request, tap1.id, pale.id)
  await expect(tapCard(page, tap1.name)).toContainText(paleName)
  const history = (await (await request.get(`/api/taps/${tap1.id}/history`)).json()) as unknown[]
  expect(history).toHaveLength(2)   // both kegs are in the history
})

test('Escape cancels a drag and nothing changes', async ({ page, request }) => {
  const { tap1, stoutName } = await setUp(request)
  await openTaps(page)
  const from = await kegChip(page, stoutName).boundingBox()
  const to = await tapCard(page, tap1.name).boundingBox()

  await page.mouse.move(from!.x + 10, from!.y + 10)
  await page.mouse.down()
  await page.mouse.move(to!.x + 40, to!.y + 40, { steps: 8 })
  await expect(page.locator('.ghost')).toBeVisible()
  await page.keyboard.press('Escape')
  await page.mouse.up()

  await expect(page.locator('.ghost')).toHaveCount(0)
  await expect(page.getByRole('alertdialog')).toHaveCount(0)
  await expectOnTap(request, tap1.id, null)
})

test('a keg dragged from one tap to another is moved after asking', async ({ page, request }) => {
  const { tap1, tap2, stout, stoutName } = await setUp(request)
  await assignFill(request, tap1.id, stout.id)
  await openTaps(page)

  await dragKegToTap(page, stoutName, tap2.name)
  const confirm = page.getByRole('alertdialog')
  await expect(confirm).toContainText(`is on ${tap1.name}`)
  await confirm.getByRole('button', { name: 'Move' }).click()

  await expectOnTap(request, tap2.id, stout.id)
  await expectOnTap(request, tap1.id, null)
  await expect(tapCard(page, tap1.name)).toContainText('Nothing on tap.')
})

test('queue beers on a tap, reorder them, and the first one leaves the queue when its keg goes on', async ({ page, request }) => {
  const { tap1 } = await setUp(request)
  const porter = await createBrew(request, unique('Porter'))
  const ipa = await createBrew(request, unique('IPA'))
  await createFill(request, (await createKeg(request, unique('Keg Q'))).id, '', week(-12), { brewId: porter.id })
  await openTaps(page)
  const card = tapCard(page, tap1.name)

  for (const brew of [ipa, porter]) {
    await card.getByRole('button', { name: '＋ Queue a beer' }).click()
    await card.getByLabel(`Beer to queue on ${tap1.name}`).selectOption(brew.id)
    await card.getByRole('button', { name: 'Queue it' }).click()
    await expect(card.getByRole('listitem').filter({ hasText: brew.name })).toBeVisible()
  }
  await card.getByRole('button', { name: `Move ${porter.name} up` }).click()
  await expect(card.getByRole('listitem').first()).toContainText(porter.name)

  // The Porter is now first in the queue, so putting its keg on the tap takes it off the queue.
  await dragKegToTap(page, porter.name, tap1.name)
  await expect(page.getByTestId('toast')).toContainText('has left the queue')
  await expect(card.getByRole('listitem')).toHaveCount(1)
  await expect(card.getByRole('listitem').first()).toContainText(ipa.name)

  // Undo from the toast puts it back at the front.
  await page.getByTestId('toast').getByRole('button', { name: 'Undo' }).click()
  await expect(card.getByRole('listitem').first()).toContainText(porter.name)
})

test('retire a tap: the keg comes off, the queue is cleared and the history stays', async ({ page, request }) => {
  const { tap1, stout, stoutName } = await setUp(request)
  const brew = await createBrew(request, unique('Queued'))
  await assignFill(request, tap1.id, stout.id)
  await request.post(`/api/taps/${tap1.id}/queue`, { data: { brewId: brew.id, kegFillId: null, indicativeDate: null, notes: null, position: null } })
  await openTaps(page)
  await expect(tapCard(page, tap1.name)).toContainText(stoutName)

  await page.getByRole('button', { name: 'Manage taps…' }).click()
  const dialog = page.getByRole('dialog', { name: 'Manage taps' })
  await dialog.getByRole('listitem').filter({ hasText: tap1.name }).getByRole('button', { name: 'Retire' }).click()
  const confirm = page.getByRole('alertdialog', { name: 'Retire tap' })   // the question is its own popup on top of the manager
  await expect(confirm).toContainText('takes the keg off and clears the queue')
  await confirm.getByRole('button', { name: 'Retire anyway' }).click()
  await expect(dialog.getByRole('list', { name: 'Retired taps' })).toContainText(tap1.name)
  await dialog.getByRole('button', { name: 'Close' }).click()

  await expect(tapCard(page, tap1.name)).toHaveCount(0)
  // The keg is off, the queue is gone, and what was on the tap is still in its history.
  const history = (await (await request.get(`/api/taps/${tap1.id}/history`)).json()) as { kegFillId: string; toAt: string | null }[]
  expect(history).toMatchObject([{ kegFillId: stout.id, toAt: expect.any(String) }])
  expect((await (await request.get(`/api/taps/${tap1.id}/queue`)).json()) as unknown[]).toEqual([])
  await page.getByTitle('Change history').click()
  await expect(page.getByRole('dialog', { name: 'Change history' })).toContainText(`Retired tap ${tap1.name}`)
})

test('add a location and a tap from Manage taps, then see the tap on the board', async ({ page, request }) => {
  const locationName = unique('Cellar')
  const tapName = unique('Tap')
  await createLocation(request, unique('Existing'))   // so the board has something to show whatever state the database is in
  await openTaps(page)

  await page.getByRole('button', { name: 'Manage taps…' }).click()
  const dialog = page.getByRole('dialog', { name: 'Manage taps' })
  await dialog.getByRole('tab', { name: 'Locations' }).click()
  await dialog.getByRole('button', { name: '＋ Add location' }).click()
  const locationForm = page.getByRole('dialog', { name: 'New location' })   // the form is its own popup on top of the manager
  await locationForm.getByLabel('Name').fill(locationName)
  await locationForm.getByRole('button', { name: 'Save' }).click()
  await expect(dialog.getByRole('list', { name: 'Active tap locations' })).toContainText(locationName)
  await dialog.getByRole('tab', { name: 'Taps' }).click()
  await dialog.getByRole('button', { name: '＋ Add tap' }).click()
  const tapForm = page.getByRole('dialog', { name: 'Add tap' })
  await tapForm.getByLabel('Name', { exact: true }).fill(tapName)
  await tapForm.getByLabel('Location').selectOption({ label: locationName })
  await tapForm.getByRole('button', { name: 'Save' }).click()
  await expect(dialog.getByRole('list', { name: 'Active taps' })).toContainText(tapName)
  await dialog.getByRole('button', { name: 'Close' }).click()

  await expect(tapCard(page, tapName)).toBeVisible()
  // Tidy up the tap and location this test made through the screen.
  const taps = (await (await request.get('/api/taps')).json()) as { id: string; name: string; version: string }[]
  const tap = taps.find((t) => t.name === tapName)!
  await request.post(`/api/taps/${tap.id}/retire`, { data: { version: tap.version } })
  const locations = (await (await request.get('/api/tap-locations')).json()) as { id: string; name: string; version: string }[]
  const location = locations.find((l) => l.name === locationName)!
  await request.post(`/api/tap-locations/${location.id}/retire`, { data: { version: location.version } })
})
