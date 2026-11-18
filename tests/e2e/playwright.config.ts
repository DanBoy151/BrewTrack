import { defineConfig, devices } from '@playwright/test'

/**
 * End-to-end tests run against the whole compose stack (database, API, web), started with
 * `docker compose up -d --build --wait`. Set E2E_BASE_URL to test a different address.
 * Two projects: desktop with a mouse, and a tablet with touch for the calendar's touch journeys (Implementation Plan,
 * section 4). The tablet is a Chromium-based one so no extra browser needs installing.
 */
export default defineConfig({
  testDir: './tests',
  // The tests share one database, so they run one after another.
  fullyParallel: false,
  workers: 1,
  retries: process.env.CI ? 1 : 0,
  reporter: process.env.CI ? [['list'], ['html', { open: 'never' }]] : 'list',
  use: {
    baseURL: process.env.E2E_BASE_URL ?? 'http://localhost:8080',
    trace: 'retain-on-failure',
  },
  projects: [
    { name: 'desktop', testIgnore: /tablet\.spec\.ts/, use: { ...devices['Desktop Chrome'] } },
    { name: 'tablet', testMatch: /tablet\.spec\.ts/, use: { ...devices['Galaxy Tab S4 landscape'] } },
  ],
})
