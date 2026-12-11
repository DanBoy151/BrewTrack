import { expect, test } from '@playwright/test'
import { brewBlock, cleanUp, createBrew, createFermenter, openCalendar, unique, week } from './calendar-helpers'

test.afterEach(({ request }) => cleanUp(request))

// The calendar's layout: the fermenter menu, the height of the grid and the width of the name column.

test('the fermenter menu closes when the user clicks anywhere outside it', async ({ page, request }) => {
  const f = await createFermenter(request, unique('Bucket'))
  await openCalendar(page)

  await page.getByRole('button', { name: `Actions for ${f.name}` }).click()
  await expect(page.getByRole('menu')).toBeVisible()
  await page.locator('.filler').click({ position: { x: 400, y: 20 } })   // empty space well away from the menu

  await expect(page.getByRole('menu')).toHaveCount(0)
})

test('the grid reaches down the screen instead of stopping after the last fermenter', async ({ page, request }) => {
  await createFermenter(request, unique('Bucket'))
  await openCalendar(page)

  const grid = await page.locator('.week-grid').boundingBox()
  const viewport = page.viewportSize()!
  expect(grid!.y + grid!.height).toBeGreaterThan(viewport.height - 80)
  expect(await page.evaluate(() => document.documentElement.scrollHeight - window.innerHeight)).toBeLessThan(40)   // and no scrolling to see it
})

test('the name column can be resized and a long name is cut off rather than running into the weeks', async ({ page, request }) => {
  const f = await createFermenter(request, unique('A really quite long fermenter name'))
  await openCalendar(page)
  const name = page.locator('.row-header .name', { hasText: f.name })
  const handle = page.getByRole('separator', { name: 'Resize the fermenter column' })

  const before = await page.locator('.header .corner').first().boundingBox()
  const grip = (await handle.boundingBox())!
  await page.mouse.move(grip.x + grip.width / 2, grip.y + grip.height / 2)
  await page.mouse.down()
  await page.mouse.move(grip.x + 120, grip.y + grip.height / 2, { steps: 6 })
  await page.mouse.up()
  const wider = await page.locator('.header .corner').first().boundingBox()
  expect(wider!.width).toBeGreaterThan(before!.width + 80)

  await page.mouse.move(grip.x + 120, grip.y + grip.height / 2)
  await page.mouse.down()
  await page.mouse.move(grip.x - 200, grip.y + grip.height / 2, { steps: 6 })
  await page.mouse.up()
  const narrower = await page.locator('.header .corner').first().boundingBox()
  expect(narrower!.width).toBeLessThan(before!.width)
  expect(narrower!.width).toBeGreaterThanOrEqual(96)

  // The name is cut off inside its column, and the weeks start where the column ends.
  const cut = await name.evaluate((el) => el.scrollWidth > el.clientWidth && getComputedStyle(el).textOverflow === 'ellipsis')
  expect(cut).toBe(true)
  const header = (await name.locator('xpath=ancestor::*[contains(@class,"row-header")]').boundingBox())!
  const nameBox = (await name.boundingBox())!
  expect(nameBox.x + nameBox.width).toBeLessThanOrEqual(header.x + header.width + 1)

  // The width is remembered.
  await page.reload()
  await expect(page.getByRole('grid')).toBeVisible()
  const after = await page.locator('.header .corner').first().boundingBox()
  expect(Math.abs(after!.width - narrower!.width)).toBeLessThan(2)
})

test('the fermenter menu is in front of the rows below it', async ({ page, request }) => {
  const first = await createFermenter(request, unique('Top bucket'))
  await createFermenter(request, unique('Second bucket'))
  await createFermenter(request, unique('Third bucket'))
  await openCalendar(page)

  await page.getByRole('button', { name: `Actions for ${first.name}` }).click()

  // Every item of the menu is the thing under its own centre: nothing from the rows below is on top of it.
  for (const item of await page.getByRole('menuitem').all()) {
    const box = (await item.boundingBox())!
    const onTop = await item.evaluate((el, p) => document.elementFromPoint(p.x, p.y)?.closest('[role="menu"]') !== null, { x: box.x + box.width / 2, y: box.y + box.height / 2 })
    expect(onTop).toBe(true)
  }
  await page.getByRole('menuitem', { name: 'Edit' }).click()   // and it can be used
  await expect(page.getByRole('dialog', { name: 'Fermenters' })).toBeVisible()
})

test('the brew menu closes when the user clicks elsewhere on the screen, without clicking its icon again', async ({ page, request }) => {
  const f = await createFermenter(request, unique('Bucket'))
  const brew = await createBrew(request, unique('Pale Ale'), { fermenterId: f.id, startWeek: week(1), durationWeeks: 3 })
  await openCalendar(page)

  await brewBlock(page, brew.name).getByRole('button', { name: 'Brew actions' }).click()
  await expect(page.getByRole('menu')).toBeVisible()
  await page.locator('.filler').click({ position: { x: 400, y: 20 } })
  await expect(page.getByRole('menu')).toHaveCount(0)

  // Also when the press lands on something that stops it bubbling, such as another block's resize handle.
  await brewBlock(page, brew.name).getByRole('button', { name: 'Brew actions' }).click()
  await expect(page.getByRole('menu')).toBeVisible()
  await page.getByRole('button', { name: 'Fermenters…' }).click()
  await expect(page.getByRole('menu')).toHaveCount(0)
})

test('a wide screen shows every screen in the sidebar, with no "More"', async ({ page }) => {
  await page.goto('/')
  const nav = page.getByRole('navigation', { name: 'Main' })

  await expect(nav.getByRole('link', { name: 'Competitions' })).toBeInViewport()
  await expect(nav.getByRole('button', { name: 'More' })).toBeHidden()
})
