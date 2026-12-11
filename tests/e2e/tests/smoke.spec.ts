import { expect, test } from '@playwright/test'

// Compose smoke test: the stack is up, the SPA is served, and the API answers through the web proxy.

test('the API answers through the web proxy', async ({ request }) => {
  const health = await request.get('/health')
  expect(health.status()).toBe(200)
  expect(await health.json()).toEqual({ status: 'ok' })

  const status = await request.get('/api/status')
  expect(status.status()).toBe(200)
  const body = await status.json()
  expect(body.appVersion).toBeTruthy()
  expect(body.providers.map((p: { id: string }) => p.id)).toEqual(['brewfather'])   // configured or not, it is listed
})

test('the app is served and routes inside the app load on a refresh', async ({ page }) => {
  await page.goto('/')
  await expect(page.getByRole('heading', { name: 'Brewery overview' })).toBeVisible()

  // A deep link must fall back to the app, not to a 404 from the web server.
  await page.goto('/settings')
  await expect(page.getByRole('heading', { name: 'Settings' })).toBeVisible()
})

test('an unknown API route is a 404, not the app', async ({ request }) => {
  const response = await request.get('/api/nope')
  expect(response.status()).toBe(404)
})

test('the web app manifest and service worker are served', async ({ request }) => {
  const manifest = await request.get('/manifest.webmanifest')
  expect(manifest.status()).toBe(200)
  expect((await manifest.json()).name).toBe('BrewTrack')
  expect((await request.get('/sw.js')).status()).toBe(200)
})
