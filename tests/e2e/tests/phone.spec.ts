import { expect, test } from '@playwright/test'
import { brewBlock, cleanUp, createBrew, createFermenter, openCalendar, unique, week } from './calendar-helpers'

test.afterEach(({ request }) => cleanUp(request))

// The narrow layout (UI Refresh Plan, section 2). Run by the "phone" project in playwright.config.ts.

test('the everyday screens are on the bottom bar and the rest open from More', async ({ page }) => {
  await page.goto('/')
  const nav = page.getByRole('navigation', { name: 'Main' })
  for (const name of ['Home', 'Brews', 'Kegs', 'Taps']) await expect(nav.getByRole('link', { name })).toBeInViewport()
  await expect(nav.getByRole('link', { name: 'Competitions' })).toBeHidden()

  await nav.getByRole('button', { name: 'More' }).tap()
  await nav.getByRole('link', { name: 'Competitions' }).tap()

  await expect(page).toHaveURL(/\/competitions$/)
  await expect(nav.getByRole('link', { name: 'Competitions' })).toBeHidden()
})

test('pressing outside the More sheet closes it', async ({ page }) => {
  await page.goto('/')
  const nav = page.getByRole('navigation', { name: 'Main' })
  await nav.getByRole('button', { name: 'More' }).tap()
  await expect(nav.getByRole('link', { name: 'Settings' })).toBeVisible()

  await page.touchscreen.tap(20, 20)

  await expect(nav.getByRole('link', { name: 'Settings' })).toBeHidden()
})

test('no screen is wider than the phone', async ({ page }) => {
  for (const path of ['/', '/brews', '/kegs', '/taps', '/competitions', '/ingredients', '/planner', '/batches', '/notifications', '/settings']) {
    await page.goto(path)
    await expect(page.getByRole('main')).toBeVisible()
    await page.waitForLoadState('networkidle')
    expect(await page.evaluate(() => document.documentElement.scrollWidth - window.innerWidth), path).toBeLessThanOrEqual(0)
  }
})

test("the calendar's action bar sits above the bottom bar, not under it", async ({ page, request }) => {
  const f = await createFermenter(request, unique('Bucket'))
  const brew = await createBrew(request, unique('Pale Ale'), { fermenterId: f.id, startWeek: week(0), durationWeeks: 2 })
  await openCalendar(page)

  await brewBlock(page, brew.name).tap()
  const bar = (await page.getByRole('toolbar', { name: `Actions for ${brew.name}` }).boundingBox())!
  const nav = (await page.getByRole('navigation', { name: 'Main' }).boundingBox())!

  expect(bar.y + bar.height).toBeLessThanOrEqual(nav.y + 1)
})

test('home fits the phone without scrolling the page, one card at a time', async ({ page }) => {
  await page.goto('/')
  const tabs = page.getByRole('group', { name: 'Show on the home screen' })
  const fits = () => page.evaluate(() => document.documentElement.scrollHeight - window.innerHeight)

  await expect(page.getByTestId('widget-Needs attention')).toBeInViewport()
  await expect(page.getByTestId('widget-On tap')).toBeHidden()
  expect(await fits()).toBeLessThanOrEqual(0)

  for (const [tab, card] of [['Fermenters', 'Fermenters'], ['Taps', 'On tap'], ['Contests', 'Competitions']]) {
    await tabs.getByRole('button', { name: tab }).tap()
    await expect(page.getByTestId(`widget-${card}`)).toBeInViewport()
    await expect(page.getByTestId('widget-Needs attention')).toBeHidden()
    expect(await fits()).toBeLessThanOrEqual(0)
  }
})
