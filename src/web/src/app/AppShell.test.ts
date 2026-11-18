import { screen } from '@testing-library/vue'
import userEvent from '@testing-library/user-event'
import { http, HttpResponse } from 'msw'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { mockApi, renderWithApp } from '../test/helpers'
import { server } from '../test/setup'
import App from '../App.vue'

afterEach(() => vi.unstubAllGlobals())

describe('the app', () => {
  it('shows the wordmark, the navigation and the home page', async () => {
    mockApi()
    await renderWithApp(App)

    expect(screen.getByText('BrewTrack', { selector: '.wordmark' })).toBeInTheDocument()
    const nav = screen.getByRole('navigation', { name: 'Main' })
    expect(nav).toHaveTextContent('Home')
    expect(nav).toHaveTextContent('Settings')
    expect(await screen.findByRole('heading', { name: 'BrewTrack' })).toBeInTheDocument()
  })

  it('shows the server version on the home page once the status is known', async () => {
    mockApi()
    await renderWithApp(App)

    expect(await screen.findByText('Version 0.1.0')).toBeInTheDocument()
  })

  it('navigates to the settings page and shows the loaded settings', async () => {
    mockApi({ 'units.system': 'imperial' })
    await renderWithApp(App)

    await userEvent.click(screen.getByRole('link', { name: 'Settings' }))

    expect(await screen.findByRole('heading', { name: 'Settings' })).toBeInTheDocument()
    expect(await screen.findByLabelText('Units')).toHaveValue('imperial')
  })

  it('shows a not-found page for an unknown address', async () => {
    mockApi()
    await renderWithApp(App, { route: '/no/such/page' })

    expect(await screen.findByRole('heading', { name: 'Page not found' })).toBeInTheDocument()
  })

  it('replaces the page with the "cannot reach BrewTrack" screen when the server is down', async () => {
    server.use(
      http.get('*/api/status', () => HttpResponse.error()),
      http.get('*/api/settings', () => HttpResponse.error()),
    )
    await renderWithApp(App)

    expect(await screen.findByRole('alert')).toHaveTextContent('Cannot reach BrewTrack')
    expect(screen.queryByRole('heading', { name: 'BrewTrack' })).not.toBeInTheDocument()
  })

  it('names the current theme on the toggle and cycles it when pressed', async () => {
    vi.stubGlobal('matchMedia', undefined)
    const api = mockApi({ 'ui.theme': 'system' })
    await renderWithApp(App)

    const toggle = await screen.findByRole('button', { name: 'Theme: System. Switch theme' })
    await userEvent.click(toggle)

    expect(await screen.findByRole('button', { name: 'Theme: Light. Switch theme' })).toBeInTheDocument()
    expect(document.documentElement.dataset.theme).toBe('light')
    expect(api.patches[0].body).toEqual({ 'ui.theme': 'light' })
  })

  it('shows the provider banner when a provider is down', async () => {
    const api = mockApi()
    api.providers = [{ id: 'brewfather', name: 'Brewfather', state: 'down', lastSuccessAt: null, lastError: 'timeout' }]
    await renderWithApp(App)

    expect(await screen.findByRole('status')).toHaveTextContent('Brewfather is unreachable')
    // Provider problems never take over the page: only an unreachable BrewTrack server does.
    expect(screen.getByRole('heading', { name: 'BrewTrack' })).toBeInTheDocument()
  })
})
