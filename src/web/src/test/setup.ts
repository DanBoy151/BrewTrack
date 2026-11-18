import '@testing-library/jest-dom/vitest'
import { cleanup } from '@testing-library/vue'
import { setupServer } from 'msw/node'
import { afterAll, afterEach, beforeAll } from 'vitest'

/**
 * Every test talks to a mock API, never to a real server. A request with no handler fails the test, so a component
 * cannot quietly depend on an endpoint nobody described.
 */
export const server = setupServer()

beforeAll(() => server.listen({ onUnhandledRequest: 'error' }))
afterEach(() => {
  server.resetHandlers()
  cleanup()
  document.documentElement.removeAttribute('data-theme')
})
afterAll(() => server.close())
