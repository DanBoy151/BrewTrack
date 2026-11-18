import { expect, test } from '@playwright/test'
import {
  brewBlock, center, cleanUp, createBrew, createFermenter, expectBrew, openCalendar, rowY, showRows, unique, week, weekX,
} from './calendar-helpers'

test.afterEach(({ request }) => cleanUp(request))

// Stage 1 on a tablet with touch (Implementation Plan, section 4). Run by the "tablet" project in playwright.config.ts.

test('tap a block for the action bar, which moves, changes fermenter and resizes without any dragging', async ({ page, request }) => {
  const a = await createFermenter(request, unique('Bucket'))
  const b = await createFermenter(request, unique('Conical'))
  const brew = await createBrew(request, unique('Pale Ale'), { fermenterId: a.id, startWeek: week(1), durationWeeks: 2 })
  await openCalendar(page)

  await brewBlock(page, brew.name).tap()
  const bar = page.getByRole('toolbar', { name: `Actions for ${brew.name}` })
  await expect(bar).toBeVisible()
  await expect(page.getByRole('dialog', { name: 'Edit brew' })).toHaveCount(0)

  await bar.getByRole('button', { name: 'Week ▶' }).tap()
  await expectBrew(request, brew.id, { startWeek: week(2) })

  await page.getByRole('toolbar', { name: `Actions for ${brew.name}` }).getByRole('button', { name: '▼ Fermenter' }).tap()
  await expectBrew(request, brew.id, { fermenterId: b.id })

  await page.getByRole('toolbar', { name: `Actions for ${brew.name}` }).getByRole('button', { name: '＋ Longer' }).tap()
  await expectBrew(request, brew.id, { durationWeeks: 3 })

  // The toolbar's Undo is touch-sized and works the same.
  await page.getByRole('button', { name: /Undo/ }).tap()
  await expectBrew(request, brew.id, { durationWeeks: 2 })
})

test('the editor opens from the action bar and saves', async ({ page, request }) => {
  const a = await createFermenter(request, unique('Bucket'))
  const brew = await createBrew(request, unique('Stout'), { fermenterId: a.id, startWeek: week(1), durationWeeks: 2 })
  await openCalendar(page)

  await brewBlock(page, brew.name).tap()
  await page.getByRole('toolbar', { name: `Actions for ${brew.name}` }).getByRole('button', { name: 'Edit' }).tap()
  const editor = page.getByRole('dialog', { name: 'Edit brew' })
  await editor.getByLabel('Name').fill(`${brew.name} v2`)
  await editor.getByRole('button', { name: 'Done' }).tap()

  await expectBrew(request, brew.id, { name: `${brew.name} v2` })
})

test('holding a block for 300 ms lifts it, and dragging then moves it', async ({ page, request }) => {
  const a = await createFermenter(request, unique('Bucket'))
  const brew = await createBrew(request, unique('Porter'), { fermenterId: a.id, startWeek: week(1), durationWeeks: 2 })
  await openCalendar(page)
  await showRows(page, a.name)

  const start = { x: await weekX(page, week(1)), y: await rowY(page, a.name) }
  const target = { x: await weekX(page, week(3)), y: start.y }
  const client = await page.context().newCDPSession(page)
  const touch = (type: 'touchStart' | 'touchMove' | 'touchEnd', p: { x: number; y: number } | null) =>
    client.send('Input.dispatchTouchEvent', { type, touchPoints: p ? [{ x: p.x, y: p.y }] : [] })

  await touch('touchStart', start)
  await page.waitForTimeout(450)   // longer than the 300 ms hold
  for (let i = 1; i <= 8; i++) {
    await touch('touchMove', { x: start.x + ((target.x - start.x) * i) / 8, y: start.y })
    await page.waitForTimeout(16)
  }
  await touch('touchEnd', null)

  await expectBrew(request, brew.id, { startWeek: week(3), durationWeeks: 2 })
})

test('a quick swipe on a block scrolls instead of moving the brew', async ({ page, request }) => {
  const a = await createFermenter(request, unique('Bucket'))
  const brew = await createBrew(request, unique('Lager'), { fermenterId: a.id, startWeek: week(1), durationWeeks: 2 })
  await openCalendar(page)
  await showRows(page, a.name)

  const start = await center(brewBlock(page, brew.name))
  const client = await page.context().newCDPSession(page)
  await client.send('Input.dispatchTouchEvent', { type: 'touchStart', touchPoints: [start] })
  for (let i = 1; i <= 6; i++) {
    await client.send('Input.dispatchTouchEvent', { type: 'touchMove', touchPoints: [{ x: start.x + i * 25, y: start.y }] })
  }
  await client.send('Input.dispatchTouchEvent', { type: 'touchEnd', touchPoints: [] })
  await page.waitForTimeout(300)

  await expectBrew(request, brew.id, { startWeek: week(1) })
})
