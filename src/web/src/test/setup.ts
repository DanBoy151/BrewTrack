import '@testing-library/jest-dom/vitest'
import { cleanup } from '@testing-library/vue'
import { setupServer } from 'msw/node'
import { afterAll, afterEach, beforeAll, beforeEach, vi } from 'vitest'

/**
 * Every test talks to a mock API, never to a real server. A request with no handler fails the test, so a component
 * cannot quietly depend on an endpoint nobody described.
 */
export const server = setupServer()

/**
 * A plain in-memory Storage. Newer Node versions ship their own experimental localStorage, which can shadow the one
 * jsdom provides and behaves differently from a browser, so tests get one they fully control.
 */
class MemoryStorage implements Storage {
  private items = new Map<string, string>()

  get length() {
    return this.items.size
  }

  clear() {
    this.items.clear()
  }

  getItem(key: string) {
    return this.items.get(key) ?? null
  }

  key(index: number) {
    return [...this.items.keys()][index] ?? null
  }

  removeItem(key: string) {
    this.items.delete(key)
  }

  setItem(key: string, value: string) {
    this.items.set(key, String(value))
  }
}

beforeEach(() => {
  vi.stubGlobal('localStorage', new MemoryStorage())
})

beforeAll(() => server.listen({ onUnhandledRequest: 'error' }))
afterEach(() => {
  server.resetHandlers()
  cleanup()
  document.documentElement.removeAttribute('data-theme')
})
afterAll(() => server.close())
