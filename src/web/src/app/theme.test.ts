import { http, HttpResponse } from 'msw'
import { createPinia, setActivePinia } from 'pinia'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { useSettingsStore } from '../features/settings/settingsStore'
import { loadSettings, mockApi } from '../test/helpers'
import { server } from '../test/setup'
import { useThemeStore } from './theme'

/** A controllable stand-in for the browser's prefers-color-scheme query. */
function stubSystemTheme(initiallyDark: boolean) {
  let listener: ((e: { matches: boolean }) => void) | undefined
  const query = {
    matches: initiallyDark,
    addEventListener: (_: string, fn: (e: { matches: boolean }) => void) => (listener = fn),
  }
  vi.stubGlobal('matchMedia', () => query)
  return { change: (dark: boolean) => listener?.({ matches: dark }) }
}

const root = () => document.documentElement.dataset.theme

describe('theme store', () => {
  beforeEach(() => setActivePinia(createPinia()))
  afterEach(() => vi.unstubAllGlobals())

  it('follows a light system when the setting is "system"', async () => {
    stubSystemTheme(false)
    mockApi({ 'ui.theme': 'system' })
    const theme = useThemeStore()
    await loadSettings()

    expect(theme.effective).toBe('light')
    expect(root()).toBe('light')
  })

  it('follows a dark system when the setting is "system"', async () => {
    stubSystemTheme(true)
    mockApi({ 'ui.theme': 'system' })
    const theme = useThemeStore()
    await loadSettings()

    expect(theme.effective).toBe('dark')
    expect(root()).toBe('dark')
  })

  it('changes with the system while following it', async () => {
    const system = stubSystemTheme(false)
    mockApi({ 'ui.theme': 'system' })
    const theme = useThemeStore()
    await loadSettings()

    system.change(true)
    await Promise.resolve()

    expect(theme.effective).toBe('dark')
    expect(root()).toBe('dark')
  })

  it('ignores the system when light or dark is chosen', async () => {
    const system = stubSystemTheme(true)
    mockApi({ 'ui.theme': 'light' })
    const theme = useThemeStore()
    await loadSettings()

    expect(theme.effective).toBe('light')
    system.change(false)
    system.change(true)
    expect(theme.effective).toBe('light')
  })

  it('uses the system preference before the settings have loaded', () => {
    stubSystemTheme(true)
    const theme = useThemeStore()

    expect(theme.preference).toBe('system')
    expect(theme.effective).toBe('dark')
  })

  it('works when the browser has no matchMedia', async () => {
    vi.stubGlobal('matchMedia', undefined)
    mockApi({ 'ui.theme': 'system' })
    const theme = useThemeStore()
    await loadSettings()

    expect(theme.effective).toBe('light')
  })

  it('cycles system, light, dark and saves each choice', async () => {
    stubSystemTheme(false)
    const api = mockApi({ 'ui.theme': 'system' })
    const theme = useThemeStore()
    await loadSettings()

    await theme.toggle()
    expect(theme.preference).toBe('light')
    await theme.toggle()
    expect(theme.preference).toBe('dark')
    expect(root()).toBe('dark')
    await theme.toggle()
    expect(theme.preference).toBe('system')

    expect(api.patches.map((p) => p.body)).toEqual([{ 'ui.theme': 'light' }, { 'ui.theme': 'dark' }, { 'ui.theme': 'system' }])
  })

  it('keeps the old theme when saving the change fails', async () => {
    stubSystemTheme(false)
    mockApi({ 'ui.theme': 'light' })
    server.use(http.patch('*/api/settings', () => HttpResponse.error()))
    const theme = useThemeStore()
    await loadSettings()

    await expect(theme.toggle()).rejects.toBeDefined()

    expect(theme.preference).toBe('light')
    expect(useSettingsStore().settings?.['ui.theme']).toBe('light')
  })
})
