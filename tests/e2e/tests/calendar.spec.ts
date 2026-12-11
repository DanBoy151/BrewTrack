import { expect, test } from '@playwright/test'
import {
  brewBlock, center, cleanUp, createBrew, createFermenter, dragMouse, expectBrew, getBrew, openCalendar, rowY, showRows, unique, week, weekX,
} from './calendar-helpers'

test.afterEach(({ request }) => cleanUp(request))

// Stage 1 journeys (Implementation Plan, section 4). Desktop, with the mouse. The tablet journeys are in tablet.spec.ts.

test('drag a brew to another week and fermenter, resize it, and undo both', async ({ page, request }) => {
  const a = await createFermenter(request, unique('Bucket'))
  const b = await createFermenter(request, unique('Conical'))
  const brew = await createBrew(request, unique('Pale Ale'), { fermenterId: a.id, startWeek: week(1), durationWeeks: 2 })
  await openCalendar(page)
  const block = brewBlock(page, brew.name)
  await expect(block).toBeVisible()
  await showRows(page, a.name, b.name)

  // Move: grab the first week of the block, drop it two weeks later in the other fermenter's row.
  const grab = { x: await weekX(page, week(1)), y: await rowY(page, a.name) }
  await dragMouse(page, grab, { x: await weekX(page, week(3)), y: await rowY(page, b.name) })

  await expectBrew(request, brew.id, { fermenterId: b.id, startWeek: week(3), durationWeeks: 2 })
  await expect(page.getByRole('row', { name: b.name, exact: true }).getByRole('gridcell', { name: new RegExp(brew.name) })).toBeVisible()

  // Resize: pull the right-hand handle two weeks to the right.
  await showRows(page, a.name, b.name)
  const handle = await center(brewBlock(page, brew.name).locator('[data-handle="end"]'))
  await dragMouse(page, handle, { x: await weekX(page, week(5)), y: await rowY(page, b.name) })
  // The handle was at the end of week 4. Dropping it in the middle of week 5 makes the brew one week longer.
  await expectBrew(request, brew.id, { startWeek: week(3), durationWeeks: 3 })

  // Undo twice with the toolbar: back to the resize's start, then back to the first fermenter.
  await page.getByRole('button', { name: /Undo/ }).click()
  await expectBrew(request, brew.id, { fermenterId: b.id, startWeek: week(3), durationWeeks: 2 })
  await page.getByRole('button', { name: /Undo/ }).click()
  await expectBrew(request, brew.id, { fermenterId: a.id, startWeek: week(1), durationWeeks: 2 })
  await expect(page.getByRole('row', { name: a.name, exact: true }).getByRole('gridcell', { name: new RegExp(brew.name) })).toBeVisible()

  // Redo with the keyboard.
  await page.keyboard.press('Control+Shift+Z')
  await expectBrew(request, brew.id, { fermenterId: b.id, startWeek: week(3) })
})

test('Escape cancels a drag and nothing changes', async ({ page, request }) => {
  const a = await createFermenter(request, unique('Bucket'))
  const brew = await createBrew(request, unique('Stout'), { fermenterId: a.id, startWeek: week(1), durationWeeks: 2 })
  await openCalendar(page)
  await showRows(page, a.name)

  const from = { x: await weekX(page, week(1)), y: await rowY(page, a.name) }
  await page.mouse.move(from.x, from.y)
  await page.mouse.down()
  await page.mouse.move(await weekX(page, week(4)), from.y, { steps: 8 })
  await expect(page.locator('.brew-block.ghost')).toBeVisible()
  await page.keyboard.press('Escape')
  await page.mouse.up()

  await expect(page.locator('.brew-block.ghost')).toHaveCount(0)
  await expectBrew(request, brew.id, { startWeek: week(1) })
})

test('a brew from the unscheduled tray can be dragged onto the calendar', async ({ page, request }) => {
  const a = await createFermenter(request, unique('Bucket'))
  const brew = await createBrew(request, unique('Floating Lager'))
  await openCalendar(page)

  await page.getByRole('button', { name: /^Unscheduled \(/ }).click()
  const chip = page.getByRole('button', { name: new RegExp(brew.name) })
  await expect(chip).toBeVisible()
  await showRows(page, a.name)
  await page.evaluate(() => window.scrollBy(0, 0))
  await dragMouse(page, await center(chip), { x: await weekX(page, week(2)), y: await rowY(page, a.name) })

  await expectBrew(request, brew.id, { fermenterId: a.id, startWeek: week(2) })
  await expect(brewBlock(page, brew.name)).toBeVisible()
})

test('on a very wide screen the unscheduled brews sit beside the grid and drag from there', async ({ page, request }) => {
  await page.setViewportSize({ width: 1600, height: 900 })
  const a = await createFermenter(request, unique('Bucket'))
  const brew = await createBrew(request, unique('Side Lager'))
  await openCalendar(page)

  const chip = page.getByRole('button', { name: new RegExp(brew.name) })
  await expect(chip).toBeVisible()
  await showRows(page, a.name)
  await page.evaluate(() => window.scrollBy(0, 0))
  const grid = (await page.locator('.week-grid').boundingBox())!
  expect((await chip.boundingBox())!.x).toBeGreaterThan(grid.x + grid.width)
  await dragMouse(page, await center(chip), { x: await weekX(page, week(2)), y: await rowY(page, a.name) })

  await expectBrew(request, brew.id, { fermenterId: a.id, startWeek: week(2) })
})

test('creating a brew by clicking an empty week, and an overlap warning with Undo', async ({ page, request }) => {
  const a = await createFermenter(request, unique('Bucket'))
  const saison = await createBrew(request, unique('Saison'), { fermenterId: a.id, startWeek: week(1), durationWeeks: 3 })
  await openCalendar(page)

  // Click an empty week just before the Saison: a new brew defaults to 3 weeks, so it runs into the Saison.
  await showRows(page, a.name)
  await page.mouse.click(await weekX(page, week(-1)), await rowY(page, a.name))
  const editor = page.getByRole('dialog', { name: 'New brew' })
  await expect(editor).toBeVisible()
  await expect(editor.getByTestId('overlap-notice')).toContainText(`Overlaps ${saison.name}`)
  await editor.getByLabel('Name').fill(unique('Pale Ale'))
  await editor.getByRole('button', { name: 'Done' }).click()

  const toast = page.getByTestId('toast')
  await expect(toast).toContainText('overlaps')
  await expect(page.getByRole('button', { name: /overlap/ })).toBeVisible()

  // Undo from the toast removes the new brew again.
  await toast.getByRole('button', { name: 'Undo' }).click()
  await expect(page.getByRole('button', { name: /overlap/ })).toHaveCount(0)
})

test('the editor works without any dragging, and the keyboard moves a block', async ({ page, request }) => {
  const a = await createFermenter(request, unique('Bucket'))
  const brew = await createBrew(request, unique('Porter'), { fermenterId: a.id, startWeek: week(1), durationWeeks: 2 })
  await openCalendar(page)

  await brewBlock(page, brew.name).click()
  const editor = page.getByRole('dialog', { name: 'Edit brew' })
  await expect(editor).toBeVisible()
  await editor.getByRole('button', { name: 'Next week' }).click()
  await editor.getByRole('button', { name: 'Longer' }).click()
  // The change is previewed on the calendar before it is saved, and nothing has been sent yet.
  await expect(editor.getByTestId('duration')).toHaveText('3 weeks')
  await expectBrew(request, brew.id, { startWeek: week(1), durationWeeks: 2 })
  await editor.getByRole('button', { name: 'Done' }).click()
  await expectBrew(request, brew.id, { startWeek: week(2), durationWeeks: 3 })
  await expect(editor).toBeHidden()

  // Keyboard: focus the block and move it a week with the arrow key.
  await brewBlock(page, brew.name).focus()
  await page.keyboard.press('ArrowRight')
  await expectBrew(request, brew.id, { startWeek: week(3) })
  // The server has the move before the screen has read the brew back. The announcement comes after that, so the next key press
  // acts on the new version of the brew.
  await expect(page.getByTestId('announcement')).toContainText('moved')
  // Focus stays on the block after a keyboard move, so the next key press goes to it as well.
  await expect(brewBlock(page, brew.name)).toBeFocused()
  await page.keyboard.press('Shift+ArrowRight')
  await expectBrew(request, brew.id, { durationWeeks: 4 })
})

test('deleting a brew has no dialog, and Undo brings it back', async ({ page, request }) => {
  const a = await createFermenter(request, unique('Bucket'))
  const brew = await createBrew(request, unique('Doomed'), { fermenterId: a.id, startWeek: week(1), durationWeeks: 2 })
  await openCalendar(page)

  await brewBlock(page, brew.name).focus()
  await page.keyboard.press('Delete')

  await expect(brewBlock(page, brew.name)).toHaveCount(0)
  expect((await getBrew(request, brew.id)).deletedAt).not.toBeNull()
  await page.getByTestId('toast').getByRole('button', { name: 'Undo' }).click()
  await expect(brewBlock(page, brew.name)).toBeVisible()
  expect((await getBrew(request, brew.id)).deletedAt).toBeNull()
})

test('fermenters can be added and retired from the calendar', async ({ page, request }) => {
  const name = unique('Keg-fermenter')
  // With no fermenters yet the page shows its empty state instead of a grid, so this does not wait for the grid.
  await page.goto('/brews')
  await expect(page.getByRole('button', { name: 'Fermenters…' })).toBeVisible()

  await page.getByRole('button', { name: 'Fermenters…' }).click()
  const dialog = page.getByRole('dialog', { name: 'Fermenters' })
  await dialog.getByRole('button', { name: '＋ Add fermenter' }).click()
  const form = page.getByRole('dialog', { name: 'Add fermenter' })   // the form is its own popup on top of the manager
  await form.getByLabel('Name').fill(name)
  await form.getByLabel('Type').fill('keg-fermenter')
  await form.getByLabel('Capacity (L)').fill('19')
  await form.getByRole('button', { name: 'Save' }).click()
  await expect(dialog.getByText(name, { exact: true })).toBeVisible()

  await dialog.getByRole('listitem').filter({ hasText: name }).getByRole('button', { name: 'Retire' }).click()
  await expect(dialog.getByRole('list', { name: 'Retired fermenters' })).toContainText(name)
  await dialog.getByRole('button', { name: 'Close' }).click()
  await expect(page.getByRole('row', { name, exact: true })).toHaveCount(0)   // retired and empty: hidden from the grid
  await expect(page.getByRole('heading', { name: 'No fermenters yet' })).toBeVisible()
})

test('the range switch changes the number of weeks and the choice survives a reload', async ({ page, request }) => {
  await createFermenter(request, unique('Bucket'))
  await openCalendar(page)
  await expect(page.locator('.week-head')).toHaveCount(12)

  await page.getByRole('group', { name: 'Range' }).getByRole('button', { name: 'Year' }).click()
  await expect.poll(() => page.locator('.week-head').count()).toBe(52)

  await page.reload()
  await expect(page.getByRole('grid')).toBeVisible()
  await expect.poll(() => page.locator('.week-head').count()).toBe(52)
  await page.getByRole('group', { name: 'Range' }).getByRole('button', { name: '12 wks' }).click()   // leave it as we found it
  await expect(page.locator('.week-head')).toHaveCount(12)
})
