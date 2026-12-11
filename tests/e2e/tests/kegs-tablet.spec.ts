import { expect, test } from '@playwright/test'
import { center } from './calendar-helpers'
import { cleanUp, createFill, createKeg, createLocation, createTap, expectOnTap, kegChip, kegRow, openKegs, openTaps, tapCard, unique, week } from './kegs-helpers'

test.afterEach(({ request }) => cleanUp(request))

// Stage 2 on a tablet with touch (Implementation Plan, section 5). Run by the "tablet" project in playwright.config.ts.

test('put a keg on a tap with the picker, which needs no dragging', async ({ page, request }) => {
  const location = await createLocation(request, unique('Bar'))
  const tap = await createTap(request, unique('Tap'), location.id)
  const beer = unique('Winter Stout')   // unique, so a database that already holds the same beer cannot confuse the test
  const fill = await createFill(request, (await createKeg(request, unique('Keg'))).id, beer, week(-12))
  await openTaps(page)

  await tapCard(page, tap.name).getByRole('button', { name: 'Put keg on…' }).tap()
  await page.getByRole('dialog', { name: `Put a keg on ${tap.name}` }).getByRole('button', { name: new RegExp(beer) }).tap()

  await expectOnTap(request, tap.id, fill.id)
  await expect(tapCard(page, tap.name)).toContainText(beer)

  await tapCard(page, tap.name).getByRole('button', { name: `More actions for ${tap.name}` }).tap()
  await page.getByRole('menuitem', { name: 'Take off' }).tap()
  await expectOnTap(request, tap.id, null)
})

test('holding a keg for 300 ms lifts it, and dragging then drops it on a tap', async ({ page, request }) => {
  const location = await createLocation(request, unique('Bar'))
  const tap = await createTap(request, unique('Tap'), location.id)
  const beer = unique('House Pale')
  const fill = await createFill(request, (await createKeg(request, unique('Keg'))).id, beer, week(-12))
  await openTaps(page)
  await kegChip(page, beer).scrollIntoViewIfNeeded()
  await tapCard(page, tap.name).scrollIntoViewIfNeeded()

  const start = await center(kegChip(page, beer))
  const target = await center(tapCard(page, tap.name))
  const client = await page.context().newCDPSession(page)
  const touch = (type: 'touchStart' | 'touchMove' | 'touchEnd', p: { x: number; y: number } | null) =>
    client.send('Input.dispatchTouchEvent', { type, touchPoints: p ? [{ x: p.x, y: p.y }] : [] })

  await touch('touchStart', start)
  await page.waitForTimeout(450)   // longer than the 300 ms hold
  for (let i = 1; i <= 8; i++) {
    await touch('touchMove', { x: start.x + ((target.x - start.x) * i) / 8, y: start.y + ((target.y - start.y) * i) / 8 })
    await page.waitForTimeout(16)
  }
  await touch('touchEnd', null)

  await expectOnTap(request, tap.id, fill.id)
})

test('tap an empty cell on the keg grid to record a fill', async ({ page, request }) => {
  const keg = await createKeg(request, unique('Keg'))
  await openKegs(page)

  await kegRow(page, keg.name).getByRole('button', { name: /week \d+, empty/ }).nth(1).tap()
  const dialog = page.getByRole('dialog', { name: 'New fill' })
  await dialog.getByLabel('Beer name').fill('Touch Lager')
  await dialog.getByRole('button', { name: 'Add fill' }).tap()

  await expect(kegRow(page, keg.name).getByRole('button', { name: /newly filled with Touch Lager/ })).toBeVisible()
})
