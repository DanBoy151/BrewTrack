import { screen, waitFor, within } from '@testing-library/vue'
import userEvent from '@testing-library/user-event'
import { http, HttpResponse } from 'msw'
import { beforeEach, describe, expect, it } from 'vitest'
import { useStatusStore } from '../../app/statusStore'
import { dashboardFixture, GENERATED_AT, mockDashboardApi, type DashboardMock } from '../../test/dashboardMock'
import { loadSettings, mockApi, renderWithApp, type MockApi } from '../../test/helpers'
import { server } from '../../test/setup'
import type { Dashboard } from './dashboardApi'
import {
  brewfatherTrouble, daysBetween, emptySoonText, latestReadingText, loanText, readingAge, readingIsStale, relativeDay, sgText, shortDate,
} from './dashboardFormat'
import HomePage from './HomePage.vue'

let settingsApi: MockApi
let api: DashboardMock

beforeEach(() => {
  settingsApi = mockApi()
  settingsApi.providers = [
    { id: 'brewfather', name: 'Brewfather', state: 'healthy', lastSuccessAt: '2026-11-18T08:00:00Z', lastError: null, syncing: false, lastAttemptAt: null },
  ]
  api = mockDashboardApi()
  // The refresh button asks for a sync, which has finished by the time the status is read again.
  server.use(
    http.post('*/api/integrations/:provider/refresh', () =>
      HttpResponse.json({ started: true, alreadyRunning: false, provider: settingsApi.providers[0] }),
    ),
  )
})

async function showHome(units: 'metric' | 'imperial' = 'metric') {
  if (units === 'imperial') settingsApi.settings = { ...settingsApi.settings, 'units.system': 'imperial' }
  const rendered = await renderWithApp(HomePage, { route: '/' })
  await loadSettings()
  await useStatusStore(rendered.pinia).refresh()
  await screen.findByTestId('widget-Kegs')
  return { ...rendered, user: userEvent.setup() }
}

const widget = (title: string) => screen.getByTestId(`widget-${title}`)

describe('the wording helpers', () => {
  it('writes short dates and day counts without a year or a time zone', () => {
    expect(shortDate('2026-11-09')).toBe('9 Nov')
    expect(shortDate('2026-12-31')).toBe('31 Dec')
    expect(daysBetween('2026-11-18', '2026-12-01')).toBe(13)
    expect(daysBetween('2026-12-31', '2027-01-02')).toBe(2)
  })

  it('says today, tomorrow, yesterday and counts the rest', () => {
    expect(relativeDay('2026-11-18', '2026-11-18')).toBe('today')
    expect(relativeDay('2026-11-19', '2026-11-18')).toBe('tomorrow')
    expect(relativeDay('2026-11-17', '2026-11-18')).toBe('yesterday')
    expect(relativeDay('2026-11-23', '2026-11-18')).toBe('in 5 days')
    expect(relativeDay('2026-11-10', '2026-11-18')).toBe('8 days ago')
  })

  it('words the age of a reading from the server clock', () => {
    expect(readingAge('2026-11-18T08:59:30Z', GENERATED_AT)).toBe('just now')
    expect(readingAge('2026-11-18T06:00:00Z', GENERATED_AT)).toBe('3 hours ago')
    expect(readingAge('2026-11-15T09:00:00Z', GENERATED_AT)).toBe('3 days ago')
    expect(readingAge('2026-11-17T09:00:00Z', GENERATED_AT)).toBe('1 day ago')
  })

  it('calls a reading stale from a week old', () => {
    expect(readingIsStale('2026-11-12T09:00:01Z', GENERATED_AT)).toBe(false)
    expect(readingIsStale('2026-11-11T09:00:00Z', GENERATED_AT)).toBe(true)
  })

  it('shows gravity to three places and leaves a missing one out', () => {
    expect(sgText(1.012)).toBe('SG 1.012')
    expect(sgText(1.1)).toBe('SG 1.100')
    expect(sgText(null)).toBeNull()
  })

  it('summarises the latest reading, or says there are none', () => {
    const batches = dashboardFixture().batches.data!.batches
    const c = (v: number) => `${v} C`
    expect(latestReadingText(batches[0], GENERATED_AT, c)).toBe('SG 1.012 · 18.5 C, 3 days ago')
    expect(latestReadingText(batches[1], GENERATED_AT, c)).toBe('No readings yet')
    expect(latestReadingText({ ...batches[0], latest: { at: '2026-11-18T08:00:00Z', sg: null, temp: null, comment: 'ok', type: null } }, GENERATED_AT, c)).toBe(
      'Reading 1 hour ago',
    )
    expect(latestReadingText({ ...batches[0], latest: { at: '2026-11-18T08:00:00Z', sg: 1.05, temp: null, comment: null, type: null } }, GENERATED_AT, c)).toBe(
      'SG 1.050, 1 hour ago',
    )
  })

  it('words an empty-soon keg and a loan', () => {
    const [soon, late] = dashboardFixture().kegs.data!.emptySoon
    expect(emptySoonText(soon)).toBe('Runs out the week of 30 Nov')
    expect(emptySoonText(late)).toBe('Should have run out the week of 9 Nov')
    expect(loanText({ expectedReturn: '2026-12-20', overdue: false, daysOverdue: 0 })).toBe('Due back 20 Dec')
    expect(loanText({ expectedReturn: '2026-11-10', overdue: true, daysOverdue: 8 })).toBe('8 days overdue (was due 10 Nov)')
    expect(loanText({ expectedReturn: '2026-11-17', overdue: true, daysOverdue: 1 })).toBe('1 day overdue (was due 17 Nov)')
  })

  it('sees Brewfather trouble only when it is degraded or down', () => {
    const d = dashboardFixture()
    expect(brewfatherTrouble(d)).toBe(false)
    for (const state of ['degraded', 'down']) {
      d.providers.data![0].state = state
      expect(brewfatherTrouble(d)).toBe(true)
    }
    d.providers.data![0].state = 'unconfigured'
    expect(brewfatherTrouble(d)).toBe(false)
    d.providers = { state: 'unavailable', data: null, error: 'x' }
    expect(brewfatherTrouble(d)).toBe(false)
  })
})

describe('the home screen with everything working', () => {
  it('shows every widget', async () => {
    await showHome()

    for (const title of ['Providers', 'Brew calendar', 'Taps', 'Kegs', 'Competitions', 'Brewfather batches']) expect(widget(title)).toBeInTheDocument()
    expect(screen.queryByRole('alert')).not.toBeInTheDocument()
    expect(screen.queryByTestId('degraded-banner')).not.toBeInTheDocument()
  })

  it('shows the provider status with its refresh button', async () => {
    await showHome()

    const card = within(widget('Providers'))
    expect(card.getByText(/Updated from Brewfather/)).toBeInTheDocument()
    expect(card.getByRole('button', { name: 'Refresh' })).toBeEnabled()
  })

  it('lists this week and the next four with the brews and deadline flags in them', async () => {
    await showHome()

    const weeks = within(widget('Brew calendar')).getAllByRole('listitem').filter((li) => li.querySelector('.when'))
    expect(weeks).toHaveLength(5)
    expect(weeks[0]).toHaveTextContent('This week')
    expect(weeks[0]).toHaveTextContent('Hazy IPA in Fermzilla')
    expect(weeks[0]).toHaveTextContent('starts')
    expect(weeks[1]).toHaveTextContent('Week 48')
    expect(weeks[1]).toHaveTextContent('Hazy IPA in Fermzilla')
    expect(weeks[1]).not.toHaveTextContent('starts')
    expect(weeks[2]).toHaveTextContent('Ship by: State Cup, 1 Dec')
    expect(weeks[3]).toHaveTextContent('Nothing planned')
    expect(weeks[0]).toHaveAttribute('aria-current', 'date')
  })

  it('shows what is on each tap and what is next', async () => {
    await showHome()

    const taps = within(widget('Taps'))
    expect(taps.getByText('House Pale')).toBeInTheDocument()
    expect(taps.getByText('American Pale Ale')).toBeInTheDocument()
    expect(taps.getByText('7.5 L left')).toBeInTheDocument()
    expect(taps.getByText('Next: Winter Stout')).toBeInTheDocument()
    expect(taps.getByText('Empty')).toBeInTheDocument()
  })

  it('shows the volume left in imperial units when that is the setting', async () => {
    await showHome('imperial')

    expect(within(widget('Taps')).getByText(/fl oz left|gal left/)).toBeInTheDocument()
    expect(within(widget('Taps')).queryByText('7.5 L left')).not.toBeInTheDocument()
  })

  it('lists kegs empty soon, marks the late one, and lists loans with the overdue one first', async () => {
    await showHome()

    const soon = within(screen.getByRole('list', { name: 'Kegs empty soon' })).getAllByRole('listitem')
    expect(soon[0]).toHaveTextContent('Keg 02')
    expect(soon[0]).toHaveTextContent('Runs out the week of 30 Nov')
    expect(soon[1]).toHaveTextContent('Keg 03')
    expect(soon[1]).toHaveTextContent('Should have run out the week of 9 Nov')
    expect(soon[1]).toHaveTextContent('on Tap 1')
    const loans = within(screen.getByRole('list', { name: 'Kegs on loan' })).getAllByRole('listitem')
    expect(loans[0]).toHaveTextContent('Alex')
    expect(loans[0]).toHaveTextContent('8 days overdue (was due 10 Nov)')
    expect(loans[1]).toHaveTextContent('Sam')
    expect(loans[1]).toHaveTextContent('Due back 20 Dec')
  })

  it('shows the Brewer of the Year points and the deadlines with how far away they are', async () => {
    await showHome()

    const card = within(widget('Competitions'))
    expect(card.getByText('Brewer of the Year 2026')).toBeInTheDocument()
    expect(card.getByText('5')).toBeInTheDocument()
    expect(card.getByText('1 gold, 1 silver, 0 bronze')).toBeInTheDocument()
    const deadlines = within(screen.getByRole('list', { name: 'Upcoming deadlines' })).getAllByRole('listitem')
    expect(deadlines[0]).toHaveTextContent('Ship by: State Cup')
    expect(deadlines[0]).toHaveTextContent('1 Dec, in 13 days')
    expect(deadlines[1]).toHaveTextContent('Entries close: Club Open')
    expect(deadlines[1]).toHaveTextContent('19 Nov, tomorrow')
  })

  it('shows each batch in progress with its latest reading and the age of it, with no chart', async () => {
    await showHome()

    const batches = within(screen.getByRole('list', { name: 'Batches in progress' })).getAllByRole('listitem')
    expect(batches[0]).toHaveTextContent('Hazy IPA')
    expect(batches[0]).toHaveTextContent('#50')
    expect(batches[0]).toHaveTextContent('Fermenting')
    expect(batches[0]).toHaveTextContent('SG 1.012 · 18.5 °C, 3 days ago')
    expect(batches[1]).toHaveTextContent('Dunkel')
    expect(batches[1]).toHaveTextContent('No readings yet')
    expect(widget('Brewfather batches').querySelector('canvas')).toBeNull()
  })

  it('shows the temperature in Fahrenheit when the setting is imperial', async () => {
    await showHome('imperial')

    expect(within(widget('Brewfather batches')).getByText(/SG 1\.012 · 65\.3 °F, 3 days ago/)).toBeInTheDocument()
  })

  it('has a link through to the module that owns each widget', async () => {
    await showHome()

    const link = (title: string, name: string) => within(widget(title)).getByRole('link', { name })
    expect(within(widget('Providers')).queryByRole('link')).not.toBeInTheDocument()   // its Refresh button is what it offers
    expect(link('Brew calendar', 'Open the brew calendar')).toHaveAttribute('href', '/brews')
    expect(link('Taps', 'Open the tap board')).toHaveAttribute('href', '/taps')
    expect(link('Kegs', 'Open the keg grid')).toHaveAttribute('href', '/kegs')
    expect(link('Competitions', 'Open competitions')).toHaveAttribute('href', '/competitions')
    expect(link('Brewfather batches', 'Open the Brewfather batches')).toHaveAttribute('href', '/batches')
  })

  it('writes nothing: the only request it makes for the dashboard is a read', async () => {
    await showHome()

    expect(api.requests).toBe(1)
    expect(settingsApi.patches).toHaveLength(0)
  })
})

describe('the home screen with nothing in it', () => {
  beforeEach(() => {
    const d = dashboardFixture()
    d.calendar.data!.brews = []
    d.calendar.data!.layers = { deadlines: [] }
    d.taps.data!.locations = []
    d.kegs.data!.emptySoon = []
    d.kegs.data!.loans = []
    d.competitions.data!.deadlines = []
    d.competitions.data!.boty = { ...d.competitions.data!.boty, totalPoints: 0, medals: { gold: 0, silver: 0, bronze: 0 } }
    d.batches.data!.batches = []
    api = mockDashboardApi(d)
  })

  it('says each widget is empty in words', async () => {
    await showHome()

    expect(within(widget('Taps')).getByText('No taps are set up yet.')).toBeInTheDocument()
    expect(within(widget('Kegs')).getByText('No kegs are due to run out in the next 2 weeks.')).toBeInTheDocument()
    expect(within(widget('Kegs')).getByText('No kegs are out on loan.')).toBeInTheDocument()
    expect(within(widget('Competitions')).getByText('No deadlines in the next 60 days.')).toBeInTheDocument()
    expect(within(widget('Competitions')).getByText('0 gold, 0 silver, 0 bronze')).toBeInTheDocument()
    expect(within(widget('Brewfather batches')).getByText('No batches are in progress.')).toBeInTheDocument()
    expect(within(widget('Brew calendar')).getAllByText('Nothing planned')).toHaveLength(5)
  })

  it('says one point, not one points', async () => {
    const d = dashboardFixture()
    d.competitions.data!.boty.totalPoints = 1
    api.dashboard = d
    await showHome()

    expect(within(widget('Competitions')).getByText('point')).toBeInTheDocument()
  })
})

describe('the home screen with Brewfather down', () => {
  beforeEach(() => {
    const d = dashboardFixture()
    d.providers.data![0] = { ...d.providers.data![0], state: 'down', lastError: 'Brewfather answered 502.' }
    api = mockDashboardApi(d)
    settingsApi.providers[0] = { ...settingsApi.providers[0], state: 'down', lastError: 'Brewfather answered 502.' }
  })

  it('shows the degraded banner and still shows the saved batches and everything else', async () => {
    await showHome()

    expect(screen.getByTestId('degraded-banner')).toHaveTextContent('Brewfather cannot be reached')
    expect(within(widget('Brewfather batches')).getByText(/last copy from Brewfather/)).toBeInTheDocument()
    expect(within(widget('Brewfather batches')).getByText('Hazy IPA')).toBeInTheDocument()
    expect(within(widget('Kegs')).getByText('Keg 02')).toBeInTheDocument()
    expect(within(widget('Providers')).getByRole('button', { name: 'Refresh' })).toBeEnabled()   // when to try again
  })

  it('does not show the banner for a degraded provider that is not Brewfather', async () => {
    const d = dashboardFixture()
    d.providers.data!.push({ id: 'kegking', name: 'KegKing', state: 'down', lastSuccessAt: null, lastError: 'x', syncing: false, lastAttemptAt: null })
    api.dashboard = d
    d.providers.data![0].state = 'healthy'
    await showHome()

    expect(screen.queryByTestId('degraded-banner')).not.toBeInTheDocument()
  })
})

describe('a widget that could not be built', () => {
  it('shows that widget as unavailable and leaves the others working', async () => {
    const d: Dashboard = dashboardFixture()
    d.taps = { state: 'unavailable', data: null, error: 'The tap board could not be read just now.' }
    d.competitions = { state: 'unavailable', data: null, error: 'The competitions could not be read just now.' }
    api = mockDashboardApi(d)

    await showHome()

    expect(within(widget('Taps')).getByRole('status')).toHaveTextContent('The tap board could not be read just now. The rest of the screen is unaffected.')
    expect(within(widget('Competitions')).getByRole('status')).toHaveTextContent('The competitions could not be read just now.')
    expect(within(widget('Taps')).queryByText('House Pale')).not.toBeInTheDocument()
    expect(within(widget('Kegs')).getByText('Keg 02')).toBeInTheDocument()
    expect(within(widget('Brewfather batches')).getByText('Hazy IPA')).toBeInTheDocument()
    expect(within(widget('Taps')).getByRole('link', { name: 'Open the tap board' })).toBeInTheDocument()   // the way to the owning page stays
  })

  it('treats a widget whose data is missing like an unavailable one', async () => {
    const d = dashboardFixture()
    d.kegs = { state: 'ok', data: null, error: null }
    api = mockDashboardApi(d)

    await showHome()

    expect(within(widget('Kegs')).getByRole('status')).toBeInTheDocument()
  })
})

describe('the home screen when the request itself fails', () => {
  it('says so and offers to try again', async () => {
    api.failNext = { status: 500, code: 'INTERNAL', title: 'Something went wrong' }
    const { user } = await renderWithApp(HomePage, { route: '/' }).then((r) => ({ user: userEvent.setup(), ...r }))

    const alert = await screen.findByRole('alert')
    expect(alert).toHaveTextContent('Something went wrong')
    expect(screen.queryByTestId('widget-Kegs')).not.toBeInTheDocument()

    await user.click(within(alert).getByRole('button', { name: 'Try again' }))
    await screen.findByTestId('widget-Kegs')
    expect(screen.queryByRole('alert')).not.toBeInTheDocument()
  })

  it('keeps the earlier copy on the screen when a later read fails', async () => {
    const { user } = await showHome()
    api.failNext = { status: 503, code: 'DOWN', title: 'Briefly unavailable' }

    await user.click(within(widget('Providers')).getByRole('button', { name: 'Refresh' }))

    const alert = await screen.findByRole('alert')
    expect(alert).toHaveTextContent('Showing what was loaded earlier.')
    expect(within(widget('Kegs')).getByText('Keg 02')).toBeInTheDocument()
  })
})

describe('refreshing from the provider widget', () => {
  it('reads the home screen again once the sync has finished', async () => {
    const { user, pinia } = await showHome()
    const status = useStatusStore(pinia)
    status.pollMs = 1
    expect(api.requests).toBe(1)

    await user.click(within(widget('Providers')).getByRole('button', { name: 'Refresh' }))

    await waitFor(() => expect(api.requests).toBe(2))
  })
})
