import { render } from '@testing-library/vue'
import { http, HttpResponse } from 'msw'
import { createPinia, setActivePinia, type Pinia } from 'pinia'
import type { Component } from 'vue'
import { createMemoryHistory } from 'vue-router'
import { createAppRouter } from '../app/router'
import type { Settings } from '../features/settings/settings'
import { useSettingsStore } from '../features/settings/settingsStore'
import { server } from './setup'

export const defaultSettings: Settings = {
  'units.system': 'metric',
  'ui.theme': 'system',
  'time.zone': 'UTC',
  'calendar.default_range': '12w',
  'calendar.default_duration_weeks': 3,
  'sync.interval_minutes': 180,
  'competition.condition_lead_weeks': 3,
  'competition.brew_lead_weeks': 3,
  'competition.boty_points': { gold: 3, silver: 2, bronze: 1 },
  'notifications.lead_days': 7,
  'planning.order_lead_weeks': 2,
}

export interface ProviderFixture {
  id: string
  name: string
  state: string
  lastSuccessAt: string | null
  lastError: string | null
  syncing?: boolean
  lastAttemptAt?: string | null
}

export interface MockApi {
  settings: Settings
  patches: { body: Record<string, unknown>; commandId: string | null }[]
  providers: ProviderFixture[]
}

/** Problem document as the API sends it (API Outline, section 2.6). */
export function problem(status: number, code: string, title: string, extra: Record<string, unknown> = {}) {
  return HttpResponse.json(
    { type: `urn:brewtrack:problem:${code}`, title, status, code, ...extra },
    { status, headers: { 'content-type': 'application/problem+json' } },
  )
}

/** A working mock of the settings and status endpoints. PATCH applies changes and records what was sent. */
export function mockApi(overrides: Partial<Settings> = {}): MockApi {
  const state: MockApi = { settings: { ...defaultSettings, ...overrides }, patches: [], providers: [] }
  server.use(
    http.get('*/api/settings', () => HttpResponse.json(state.settings)),
    http.patch('*/api/settings', async ({ request }) => {
      const body = (await request.json()) as Record<string, unknown>
      state.patches.push({ body, commandId: request.headers.get('x-command-id') })
      state.settings = { ...state.settings, ...body } as Settings
      return HttpResponse.json({ commandId: crypto.randomUUID(), data: state.settings, warnings: [] })
    }),
    http.get('*/api/status', () =>
      HttpResponse.json({ appVersion: '0.1.0', serverTime: '2026-11-18T09:00:00Z', providers: state.providers }),
    ),
  )
  return state
}

/** Renders a component with a fresh Pinia and a router on memory history. */
export async function renderWithApp(component: Component, options: { route?: string } = {}) {
  const pinia: Pinia = createPinia()
  setActivePinia(pinia)
  const router = createAppRouter(createMemoryHistory())
  await router.push(options.route ?? '/')
  await router.isReady()
  const result = render(component, { global: { plugins: [pinia, router] } })
  return { ...result, pinia, router }
}

/** Loads the settings into the store, as the app shell does on start. */
export async function loadSettings(): Promise<void> {
  await useSettingsStore().load()
}
