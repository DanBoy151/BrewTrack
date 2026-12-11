import { expect, test, type Page } from '@playwright/test'

// Stage 0 journey: open the app, switch the theme, change a setting, reload, and see both persist.

/** The toggle cycles System, Light, Dark. Starting from whatever the database holds, press it until the wanted one shows. */
async function selectTheme(page: Page, wanted: 'System' | 'Light' | 'Dark') {
  const toggle = page.getByRole('button', { name: /^Theme: / })
  for (let i = 0; i < 3; i++) {
    const current = await toggle.getAttribute('aria-label')
    if (current === `Theme: ${wanted}. Switch theme`) return
    await toggle.click()
    await expect(toggle).not.toHaveAttribute('aria-label', current!)
  }
}

test('theme and settings persist across a reload', async ({ page }) => {
  await page.goto('/')
  await expect(page.getByRole('heading', { name: 'Brewery overview' })).toBeVisible()

  await selectTheme(page, 'Dark')
  await expect(page.getByRole('button', { name: 'Theme: Dark. Switch theme' })).toBeVisible()
  await expect(page.locator('html')).toHaveAttribute('data-theme', 'dark')

  // Change a setting through the form.
  await page.getByRole('link', { name: 'Settings' }).click()
  const interval = page.getByLabel('Sync interval (minutes)')
  const newValue = String(61 + (Date.now() % 100))
  await interval.fill(newValue)
  await page.getByRole('button', { name: 'Save changes' }).click()
  await expect(page.getByRole('status').filter({ hasText: 'Settings saved.' })).toBeVisible()

  // Reload: both choices come back from the server.
  await page.reload()
  await expect(page.getByLabel('Sync interval (minutes)')).toHaveValue(newValue)
  await expect(page.locator('html')).toHaveAttribute('data-theme', 'dark')
  await expect(page.getByRole('button', { name: 'Theme: Dark. Switch theme' })).toBeVisible()
})

test('an invalid setting is refused before it reaches the server', async ({ page }) => {
  await page.goto('/settings')
  await page.getByLabel('Default brew length (weeks)').fill('99')
  await page.getByRole('button', { name: 'Save changes' }).click()

  await expect(page.getByText('Must be a whole number from 1 to 52.')).toBeVisible()
  await expect(page.getByText('Settings saved.')).toHaveCount(0)
})

test('export downloads a versioned JSON file', async ({ page }) => {
  await page.goto('/settings')

  const [download] = await Promise.all([
    page.waitForEvent('download'),
    page.getByRole('button', { name: 'Export data' }).click(),
  ])

  expect(download.suggestedFilename()).toMatch(/^brewtrack-\d{4}-\d{2}-\d{2}\.json$/)
  const stream = await download.createReadStream()
  const chunks: Buffer[] = []
  for await (const chunk of stream) chunks.push(chunk as Buffer)
  const exported = JSON.parse(Buffer.concat(chunks).toString('utf8'))
  expect(exported.format_version).toBe(3)
  expect(Object.keys(exported.settings)).toContain('units.system')
})

test('the history of a change is recorded by the API', async ({ page, request }) => {
  await page.goto('/settings')
  await page.getByLabel('Units').selectOption('imperial')
  await page.getByRole('button', { name: 'Save changes' }).click()
  await expect(page.getByText('Settings saved.')).toBeVisible()

  const history = await (await request.get('/api/history?entityType=setting&limit=5')).json()
  expect(history.items[0].summary).toMatch(/Changed units\.system from .* to imperial/)

  // Put it back so other tests (and the next run) start from metric.
  await page.getByLabel('Units').selectOption('metric')
  await page.getByRole('button', { name: 'Save changes' }).click()
  await expect(page.getByText('Settings saved.')).toBeVisible()
})
