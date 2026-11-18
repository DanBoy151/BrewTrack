import { defineConfig, devices } from '@playwright/test'

/**
 * End-to-end tests run against the whole compose stack (database, API, web), started with
 * `docker compose up -d --build --wait`. Set E2E_BASE_URL to test a different address.
 * Later stages add a tablet project with touch for the drag and drop tests.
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
  projects: [{ name: 'desktop', use: { ...devices['Desktop Chrome'] } }],
})
