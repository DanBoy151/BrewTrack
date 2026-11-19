import { screen, waitFor, within } from '@testing-library/vue'
import userEvent from '@testing-library/user-event'
import { http, HttpResponse } from 'msw'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import SyncStatus from '../features/brewfather/SyncStatus.vue'
import { mockApi, renderWithApp, type MockApi, type ProviderFixture } from '../test/helpers'
import { mockBrewfatherApi, type BfMock } from '../test/bfMock'
import { server } from '../test/setup'
import ConnectivityBanner from './ConnectivityBanner.vue'
import { useStatusStore } from './statusStore'

/** The Brewfather side of the status: the banner for each health state, the "updated" line, and the refresh. */
let api: MockApi
let bf: BfMock

const TWO_HOURS_AGO = '2026-11-18T07:00:00Z'

const brewfather = (extra: Partial<ProviderFixture> = {}): ProviderFixture => ({
  id: 'brewfather', name: 'Brewfather', state: 'healthy', lastSuccessAt: TWO_HOURS_AGO, lastError: null, syncing: false, lastAttemptAt: TWO_HOURS_AGO, ...extra,
})

beforeEach(() => {
  vi.useFakeTimers({ toFake: ['Date'] })
  vi.setSystemTime(new Date('2026-11-18T09:00:00Z'))
  api = mockApi()
  bf = mockBrewfatherApi(api)
})

afterEach(() => vi.useRealTimers())

async function show(component: object = ConnectivityBanner) {
  const rendered = await renderWithApp(component)
  const status = useStatusStore(rendered.pinia)
  status.pollMs = 1
  await status.refresh()
  return { ...rendered, status, user: userEvent.setup() }
}

describe('the banner for each health state', () => {
  it('is silent when Brewfather is healthy', async () => {
    api.providers = [brewfather()]
    await show()

    expect(screen.queryByRole('status')).not.toBeInTheDocument()
  })

  it.each(['unknown', 'unconfigured'])('is silent when Brewfather is %s, since that is not trouble', async (state) => {
    api.providers = [brewfather({ state, lastSuccessAt: null })]
    await show()

    expect(screen.queryByRole('status')).not.toBeInTheDocument()
  })

  it('says unreachable with the age of the data when it is down', async () => {
    api.providers = [brewfather({ state: 'down', lastError: 'Brewfather could not be reached.' })]
    await show()

    const banner = await screen.findByRole('status')
    expect(banner).toHaveTextContent('Brewfather is unreachable, showing data from 2 hours ago.')
    expect(banner).toHaveTextContent('Brewfather could not be reached.')
  })

  it('says having problems when it is degraded', async () => {
    api.providers = [brewfather({ state: 'degraded', lastSuccessAt: '2026-11-18T08:30:00Z' })]
    await show()

    expect(await screen.findByRole('status')).toHaveTextContent('Brewfather is having problems, showing data from 30 minutes ago.')
  })

  it('says there is no data to show when it has never worked', async () => {
    api.providers = [brewfather({ state: 'down', lastSuccessAt: null })]
    await show()

    expect(await screen.findByRole('status')).toHaveTextContent('Brewfather is unreachable, and there is no data to show yet.')
  })

  it('clears by itself once the provider is healthy again', async () => {
    api.providers = [brewfather({ state: 'down' })]
    const { status } = await show()
    expect(await screen.findByRole('status')).toBeInTheDocument()

    api.providers = [brewfather({ state: 'healthy' })]
    await status.refresh()

    await waitFor(() => expect(screen.queryByRole('status')).not.toBeInTheDocument())
  })
})

describe('trying again from the banner', () => {
  it('asks for a refresh, shows that it is working, and clears when the sync succeeds', async () => {
    api.providers = [brewfather({ state: 'down' })]
    const { user } = await show()

    await user.click(await screen.findByRole('button', { name: 'Try again' }))

    expect(await screen.findByRole('button', { name: 'Refreshing…' })).toBeDisabled()
    expect(bf.calls.filter((c) => c.path.endsWith('/refresh'))).toHaveLength(1)
    await waitFor(() => expect(bf.syncReads).toBeGreaterThan(0))
    bf.finishSync(true)

    await waitFor(() => expect(screen.queryByRole('status')).not.toBeInTheDocument())
  })

  it('stays up, with the new error, when the sync fails again', async () => {
    api.providers = [brewfather({ state: 'down', lastError: 'old error' })]
    const { user } = await show()

    await user.click(await screen.findByRole('button', { name: 'Try again' }))
    await waitFor(() => expect(bf.syncReads).toBeGreaterThan(0))
    bf.finishSync(false)

    expect(await screen.findByRole('button', { name: 'Try again' })).toBeEnabled()
    expect(screen.getByRole('status')).toHaveTextContent('Brewfather answered 503.')
  })
})

describe('the status store', () => {
  it('counts only degraded and down providers as unhealthy', async () => {
    api.providers = [
      brewfather({ id: 'a', state: 'healthy' }), brewfather({ id: 'b', state: 'degraded' }), brewfather({ id: 'c', state: 'down' }),
      brewfather({ id: 'd', state: 'unknown' }), brewfather({ id: 'e', state: 'unconfigured' }),
    ]
    const { status } = await show()

    expect(status.unhealthyProviders.map((p) => p.id)).toEqual(['b', 'c'])
  })

  it('knows a provider is syncing from the server even when the sync was started elsewhere', async () => {
    api.providers = [brewfather({ syncing: true })]
    const { status } = await show()

    expect(status.isSyncing('brewfather')).toBe(true)
    expect(status.isSyncing('nothing')).toBe(false)
  })

  it('watches the status until the sync has finished and then stops asking', async () => {
    api.providers = [brewfather()]
    const { status } = await show()

    const done = status.refreshProvider('brewfather')
    await waitFor(() => expect(status.isSyncing('brewfather')).toBe(true))
    await waitFor(() => expect(bf.syncReads).toBeGreaterThanOrEqual(2))
    bf.finishSync()
    await done

    expect(status.isSyncing('brewfather')).toBe(false)
    expect(status.provider('brewfather')?.state).toBe('healthy')
  })

  it('starts one refresh at a time', async () => {
    api.providers = [brewfather()]
    const { status } = await show()

    const first = status.refreshProvider('brewfather')
    await waitFor(() => expect(status.isSyncing('brewfather')).toBe(true))
    await status.refreshProvider('brewfather')   // already running: nothing more is asked for
    bf.finishSync()
    await first

    expect(bf.calls.filter((c) => c.path.endsWith('/refresh'))).toHaveLength(1)
  })

  it('gives up watching after the allowed number of looks', async () => {
    api.providers = [brewfather()]
    const { status } = await show()
    status.maxPolls = 3

    await status.refreshProvider('brewfather')   // nobody finishes the sync

    expect(status.isSyncing('brewfather')).toBe(true)   // the server still says so, the store has just stopped waiting
    expect(bf.syncReads).toBeGreaterThanOrEqual(3)
  })

  it('marks the server unreachable when the refresh cannot be sent', async () => {
    api.providers = [brewfather()]
    const { status } = await show()
    server.use(http.post('*/api/integrations/:provider/refresh', () => HttpResponse.error()), http.get('*/api/status', () => HttpResponse.error()))

    await status.refreshProvider('brewfather')

    expect(status.reachable).toBe(false)
  })
})

describe('the Brewfather line on a screen', () => {
  async function line(provider: Partial<ProviderFixture>) {
    api.providers = [brewfather(provider)]
    return show(SyncStatus)
  }

  it('says how old the copy is', async () => {
    await line({})

    expect(await screen.findByTestId('sync-status')).toHaveTextContent('Updated from Brewfather 2 hours ago')
    expect(screen.getByRole('button', { name: 'Refresh' })).toBeEnabled()
  })

  it('says it has not been updated yet when it never was', async () => {
    await line({ state: 'unknown', lastSuccessAt: null })

    expect(await screen.findByTestId('sync-status')).toHaveTextContent('Not updated from Brewfather yet.')
  })

  it('says it is not set up and cannot be refreshed, which is the only action it turns off', async () => {
    await line({ state: 'unconfigured', lastSuccessAt: null })

    expect(await screen.findByTestId('sync-status')).toHaveTextContent('Brewfather is not set up')
    expect(screen.getByRole('button', { name: 'Refresh' })).toBeDisabled()
  })

  it('can still be refreshed when Brewfather is down, because that is when to try again', async () => {
    await line({ state: 'down' })

    expect(await screen.findByRole('button', { name: 'Refresh' })).toBeEnabled()
  })

  it('is disabled while a sync runs, wherever it was started', async () => {
    await line({ syncing: true })

    expect(await screen.findByTestId('sync-status')).toHaveTextContent('Refreshing from Brewfather…')
    expect(screen.getByRole('button', { name: 'Refreshing…' })).toBeDisabled()
  })

  it('refreshes when clicked and shows the new time when the sync is done', async () => {
    const { user } = await line({})

    await user.click(await screen.findByRole('button', { name: 'Refresh' }))
    expect(await screen.findByRole('button', { name: 'Refreshing…' })).toBeDisabled()
    await waitFor(() => expect(bf.syncReads).toBeGreaterThan(0))
    bf.finishSync()

    await waitFor(() => expect(within(screen.getByTestId('sync-status')).getByRole('button', { name: 'Refresh' })).toBeEnabled())
    expect(screen.getByTestId('sync-status')).toHaveTextContent('Updated from Brewfather just now')
  })

  it('shows nothing when there is no such provider', async () => {
    api.providers = []
    await show(SyncStatus)

    expect(screen.queryByTestId('sync-status')).not.toBeInTheDocument()
  })
})
