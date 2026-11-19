import { screen } from '@testing-library/vue'
import { http, HttpResponse } from 'msw'
import { createPinia, setActivePinia } from 'pinia'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { mockApi, problem, renderWithApp } from '../test/helpers'
import { server } from '../test/setup'
import ConnectivityBanner from './ConnectivityBanner.vue'
import UnreachableScreen from './UnreachableScreen.vue'
import { REFRESH_INTERVAL_MS, useStatusStore } from './statusStore'

const provider = (over: Record<string, unknown>) => ({
  id: 'brewfather', name: 'Brewfather', state: 'healthy', lastSuccessAt: null, lastError: null, ...over,
})

describe('status store', () => {
  beforeEach(() => setActivePinia(createPinia()))
  afterEach(() => vi.useRealTimers())

  it('reads the server status', async () => {
    mockApi()
    const status = useStatusStore()

    await status.refresh()

    expect(status.status?.appVersion).toBe('0.1.0')
    expect(status.reachable).toBe(true)
  })

  it('is unreachable when the server cannot be reached', async () => {
    server.use(http.get('*/api/status', () => HttpResponse.error()))
    const status = useStatusStore()

    await status.refresh()

    expect(status.reachable).toBe(false)
  })

  it('is still reachable when the server answers with an error', async () => {
    server.use(http.get('*/api/status', () => problem(500, 'INTERNAL_ERROR', 'Unexpected error')))
    const status = useStatusStore()

    await status.refresh()

    expect(status.reachable).toBe(true)
  })

  it('recovers when the server comes back', async () => {
    const api = mockApi()
    server.use(http.get('*/api/status', () => HttpResponse.error(), { once: true }))   // takes priority, once
    const status = useStatusStore()

    await status.refresh()
    expect(status.reachable).toBe(false)
    await status.refresh()

    expect(status.reachable).toBe(true)
    expect(api.providers).toEqual([])
  })

  it('lists only providers that are not healthy', async () => {
    const api = mockApi()
    api.providers = [provider({ id: 'a', state: 'healthy' }), provider({ id: 'b', state: 'degraded' }), provider({ id: 'c', state: 'down' })]
    const status = useStatusStore()

    await status.refresh()

    expect(status.unhealthyProviders.map((p) => p.id)).toEqual(['b', 'c'])
  })

  it('refreshes every minute once started, and stops when told to', async () => {
    vi.useFakeTimers({ toFake: ['setInterval', 'clearInterval'] })
    let calls = 0
    server.use(
      http.get('*/api/status', () => {
        calls++
        return HttpResponse.json({ appVersion: '0.1.0', serverTime: 'x', providers: [] })
      }),
    )
    const status = useStatusStore()

    status.start()
    await vi.waitFor(() => expect(calls).toBe(1))
    await vi.advanceTimersByTimeAsync(REFRESH_INTERVAL_MS)
    await vi.waitFor(() => expect(calls).toBe(2))
    status.stop()
    await vi.advanceTimersByTimeAsync(REFRESH_INTERVAL_MS * 3)

    expect(calls).toBe(2)
  })

  it('refreshes when the window comes back into view', async () => {
    let calls = 0
    server.use(
      http.get('*/api/status', () => {
        calls++
        return HttpResponse.json({ appVersion: '0.1.0', serverTime: 'x', providers: [] })
      }),
    )
    const status = useStatusStore()
    status.start()
    await vi.waitFor(() => expect(calls).toBe(1))

    document.dispatchEvent(new Event('visibilitychange'))

    await vi.waitFor(() => expect(calls).toBe(2))
    status.stop()
  })
})

describe('ConnectivityBanner', () => {
  it('shows nothing when every provider is healthy or there are none', async () => {
    const api = mockApi()
    api.providers = [provider({ state: 'healthy' })]
    const { pinia } = await renderWithApp(ConnectivityBanner)
    setActivePinia(pinia)
    await useStatusStore().refresh()

    expect(screen.queryByRole('status')).not.toBeInTheDocument()
  })

  it('says a provider is unreachable and how old its data is', async () => {
    const api = mockApi()
    const twoHoursAgo = new Date(Date.now() - 2 * 3_600_000).toISOString()
    api.providers = [provider({ state: 'down', lastSuccessAt: twoHoursAgo })]
    const { pinia } = await renderWithApp(ConnectivityBanner)
    setActivePinia(pinia)
    await useStatusStore().refresh()

    const banner = await screen.findByRole('status')
    expect(banner).toHaveTextContent('Brewfather is unreachable, showing data from 2 hours ago.')
  })

  it('says "having problems" for a degraded provider and omits the age when there has been no success', async () => {
    const api = mockApi()
    api.providers = [provider({ state: 'degraded', lastSuccessAt: null })]
    const { pinia } = await renderWithApp(ConnectivityBanner)
    setActivePinia(pinia)
    await useStatusStore().refresh()

    const banner = await screen.findByRole('status')
    expect(banner).toHaveTextContent('Brewfather is having problems, and there is no data to show yet.')
    expect(banner).not.toHaveTextContent('showing data')
  })

  it('shows one line per unhealthy provider', async () => {
    const api = mockApi()
    api.providers = [provider({ id: 'a', name: 'Brewfather', state: 'down' }), provider({ id: 'b', name: 'KegKing', state: 'degraded' })]
    const { pinia } = await renderWithApp(ConnectivityBanner)
    setActivePinia(pinia)
    await useStatusStore().refresh()

    expect(await screen.findAllByRole('status')).toHaveLength(2)
  })
})

describe('UnreachableScreen', () => {
  it('explains the problem and retries on request', async () => {
    let calls = 0
    server.use(
      http.get('*/api/status', () => {
        calls++
        return HttpResponse.json({ appVersion: '0.1.0', serverTime: 'x', providers: [] })
      }),
    )
    const { default: userEvent } = await import('@testing-library/user-event')
    await renderWithApp(UnreachableScreen)

    expect(screen.getByRole('alert')).toHaveTextContent('Cannot reach BrewTrack')
    await userEvent.click(screen.getByRole('button', { name: 'Try again' }))

    await vi.waitFor(() => expect(calls).toBe(1))
  })
})
