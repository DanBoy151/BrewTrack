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
  brewfatherTrouble, daysBetween, latestReadingText, readingAge, readingIsStale, relativeDay, sgText, shortDate,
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
  await screen.findByTestId('widget-Needs attention')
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

const tile = (label: string) => screen.getByRole('link', { name: new RegExp(`^${label}`) })
const attention = () => within(screen.getByRole('list', { name: 'Needs attention' })).getAllByRole('listitem')
const TITLES = ['Needs attention', 'Fermenters', 'On tap', 'Competitions']

/** The fixture with its one brew tied to the Hazy IPA batch. */
function linked(): Dashboard {
  const d = dashboardFixture()
  d.calendar.data!.brews[0].bfBatchId = 'id-50'
  return d
}

describe('the home screen with everything working', () => {
  it('heads the screen with the date and week, and offers the two things people start from here', async () => {
    await showHome()

    expect(screen.getByRole('heading', { level: 1, name: 'Brewery overview' })).toBeInTheDocument()
    expect(screen.getByText('Wednesday 18 November · Week 47')).toBeInTheDocument()
    expect(screen.getByRole('link', { name: 'Plan a brew' })).toHaveAttribute('href', '/brews?action=new')
    expect(screen.getByRole('link', { name: 'Fill a keg' })).toHaveAttribute('href', '/kegs?action=fill')
  })

  it('sums the brewery up in four tiles that lead to the screens behind them', async () => {
    await showHome()

    expect(tile('On tap')).toHaveTextContent('1of 2 taps1 empty')
    expect(tile('Fermenting')).toHaveTextContent('1of 1 vesselAll vessels in use')
    expect(tile('Kegs loaned out')).toHaveTextContent('2kegs1 overdue')
    expect(tile('Next deadline')).toHaveTextContent('1dayEntries close: Club Open, 19 Nov')
    expect(tile('Kegs loaned out')).toHaveAttribute('href', '/kegs')
  })

  it('says when a keg on tap is running low and when a vessel comes free', async () => {
    const d = dashboardFixture()
    d.taps.data!.locations[0].taps[0].current!.volumeRemainingL = 3
    d.calendar.data!.brews[0].startWeek = '2026-11-30'
    d.calendar.data!.brews[0].endWeek = '2026-12-21'
    api = mockDashboardApi(d)

    await showHome()

    expect(tile('On tap')).toHaveTextContent('1 running low')
    expect(tile('Fermenting')).toHaveTextContent('Fermzilla free until 30 Nov')
  })

  it('lists what needs attention, the overdue loan first', async () => {
    await showHome()

    const items = attention()
    expect(items).toHaveLength(3)
    expect(items[0]).toHaveTextContent('Keg 05 is 8 days overdue')
    expect(items[0]).toHaveTextContent('Loaned to Alex, due back 10 Nov')
    expect(items[1]).toHaveTextContent('Amber Ale runs out the week of 30 Nov')
    expect(items[2]).toHaveTextContent('Old Ale should have run out')
    expect(items[2]).toHaveTextContent('Keg 03 · on Tap 1 · expected the week of 9 Nov')
  })

  it('raises an old reading and an empty tap with a beer waiting for it', async () => {
    const d = dashboardFixture()
    d.batches.data!.batches[0].latest!.at = '2026-11-09T09:00:00Z'
    const [first, second] = d.taps.data!.locations[0].taps
    second.queue = first.queue
    api = mockDashboardApi(d)

    await showHome()

    const list = screen.getByRole('list', { name: 'Needs attention' })
    expect(list).toHaveTextContent('Hazy IPA reading is old')
    expect(list).toHaveTextContent('Last taken 9 days ago')
    expect(list).toHaveTextContent('Tap 2 is empty')
    expect(list).toHaveTextContent('Winter Stout is queued')
  })

  it('draws a row for each fermenter, with the brew in it and its latest reading', async () => {
    api = mockDashboardApi(linked())

    await showHome()

    const row = within(screen.getByRole('list', { name: 'Fermzilla' }))
    expect(row.getByText('Hazy IPA')).toBeInTheDocument()
    expect(row.getByText('SG 1.012 · 18.5 °C, 3 days ago')).toBeInTheDocument()
    expect(row.getByText('Weeks of 16 Nov to 30 Nov')).toBeInTheDocument()
    expect(row.getByRole('link')).toHaveAttribute('href', '/brews')
    expect(widget('Fermenters').querySelector('canvas')).toBeNull()
  })

  it('shows the temperature in Fahrenheit when the setting is imperial', async () => {
    api = mockDashboardApi(linked())

    await showHome('imperial')

    expect(within(widget('Fermenters')).getByText(/SG 1\.012 · 65\.3 °F, 3 days ago/)).toBeInTheDocument()
  })

  it('keeps fermenting beers that are not on the calendar in sight', async () => {
    api = mockDashboardApi(linked())

    await showHome()

    const others = within(screen.getByRole('list', { name: 'Fermenting beers not on the calendar' })).getAllByRole('listitem')
    expect(others).toHaveLength(1)
    expect(others[0]).toHaveTextContent('Dunkel')
    expect(others[0]).toHaveTextContent('#51')
    expect(others[0]).toHaveTextContent('No readings yet')
  })

  it('shows what is on each tap, how much is left and what is next', async () => {
    await showHome()

    const taps = within(widget('On tap'))
    expect(taps.getByText('House Pale')).toBeInTheDocument()
    expect(taps.getByText('American Pale Ale')).toBeInTheDocument()
    expect(taps.getByText('7.5 L left')).toBeInTheDocument()
    expect(taps.getByRole('img', { name: '7.5 L of 19 L left' })).toBeInTheDocument()
    expect(taps.getByText('Next: Winter Stout')).toBeInTheDocument()
    expect(taps.getByText('Empty')).toBeInTheDocument()
  })

  it('shows when a keg is due to run out, and how long it has been on, while no scale says how much is left', async () => {
    const d = dashboardFixture()
    const [first, second] = d.taps.data!.locations[0].taps
    first.current!.volumeRemainingL = null
    second.current = { ...first.current!, since: '2026-11-12T00:00:00Z', kegFill: { ...first.current!.kegFill, id: 'kf2' } }
    api = mockDashboardApi(d)

    await showHome()

    const [one, two] = within(screen.getByRole('list', { name: 'Taps' })).getAllByRole('listitem')
    expect(one).toHaveTextContent('On since 10 Nov')
    expect(one).not.toHaveTextContent('left')
    expect(two).toHaveTextContent('Runs out week of 30 Nov')
    expect(within(one).queryByRole('img')).not.toBeInTheDocument()
    expect(tile('On tap')).toHaveTextContent('1 running low')
  })

  it('shows the volume left in imperial units when that is the setting', async () => {
    await showHome('imperial')

    expect(within(widget('On tap')).getByText(/fl oz left|gal left/)).toBeInTheDocument()
    expect(within(widget('On tap')).queryByText('7.5 L left')).not.toBeInTheDocument()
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

  it('has a link through to the module behind each card', async () => {
    await showHome()

    const link = (title: string, name: string) => within(widget(title)).getByRole('link', { name })
    expect(link('Fermenters', 'Open the brew calendar')).toHaveAttribute('href', '/brews')
    expect(link('On tap', 'Open the tap board')).toHaveAttribute('href', '/taps')
    expect(link('Competitions', 'Open competitions')).toHaveAttribute('href', '/competitions')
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
    d.calendar.data!.fermenters = []
    d.taps.data!.locations = []
    d.kegs.data!.emptySoon = []
    d.kegs.data!.loans = []
    d.competitions.data!.deadlines = []
    d.competitions.data!.boty = { ...d.competitions.data!.boty, totalPoints: 0, medals: { gold: 0, silver: 0, bronze: 0 } }
    d.batches.data!.batches = []
    api = mockDashboardApi(d)
  })

  it('says so in words', async () => {
    await showHome()

    expect(within(widget('Needs attention')).getByText('Nothing needs you right now.')).toBeInTheDocument()
    expect(within(widget('Fermenters')).getByText('No fermenters yet.')).toBeInTheDocument()
    expect(within(widget('On tap')).getByText('No taps are set up yet.')).toBeInTheDocument()
    expect(within(widget('Competitions')).getByText('No deadlines in the next 60 days.')).toBeInTheDocument()
    expect(within(widget('Competitions')).getByText('0 gold, 0 silver, 0 bronze')).toBeInTheDocument()
    expect(tile('On tap')).toHaveTextContent('No taps set up yet')
    expect(tile('Next deadline')).toHaveTextContent('Nothing in the next 60 days')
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
    const d = linked()
    d.providers.data![0] = { ...d.providers.data![0], state: 'down', lastError: 'Brewfather answered 502.' }
    api = mockDashboardApi(d)
    settingsApi.providers[0] = { ...settingsApi.providers[0], state: 'down', lastError: 'Brewfather answered 502.' }
  })

  it('shows the degraded banner and still shows the saved batches and everything else', async () => {
    await showHome()

    expect(screen.getByTestId('degraded-banner')).toHaveTextContent('Brewfather cannot be reached')
    expect(within(widget('Fermenters')).getByText(/last copy from Brewfather/)).toBeInTheDocument()
    expect(within(widget('Fermenters')).getByText('Dunkel')).toBeInTheDocument()
    expect(attention()[0]).toHaveTextContent('Keg 05')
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

describe('a part that could not be built', () => {
  it('shows that part as unavailable and leaves the others working', async () => {
    const d: Dashboard = dashboardFixture()
    d.taps = { state: 'unavailable', data: null, error: 'The tap board could not be read just now.' }
    d.competitions = { state: 'unavailable', data: null, error: 'The competitions could not be read just now.' }
    api = mockDashboardApi(d)

    await showHome()

    expect(within(widget('On tap')).getByRole('status')).toHaveTextContent('The tap board could not be read just now. The rest of the screen is unaffected.')
    expect(within(widget('Competitions')).getByRole('status')).toHaveTextContent('The competitions could not be read just now.')
    expect(within(widget('On tap')).queryByText('House Pale')).not.toBeInTheDocument()
    expect(within(widget('On tap')).getByRole('link', { name: 'Open the tap board' })).toBeInTheDocument()   // the way to the owning page stays
    expect(within(widget('Fermenters')).getByText('Dunkel')).toBeInTheDocument()
    expect(tile('Next deadline')).toHaveTextContent('Could not be read')
  })

  it('never says all is well when something behind "Needs attention" could not be read', async () => {
    const d = dashboardFixture()
    d.kegs = { state: 'ok', data: null, error: null }
    api = mockDashboardApi(d)

    await showHome()

    const card = within(widget('Needs attention'))
    expect(card.getByRole('status')).toHaveTextContent('The kegs could not be read just now')
    expect(card.queryByText('Nothing needs you right now.')).not.toBeInTheDocument()
    expect(tile('Kegs loaned out')).toHaveTextContent('Could not be read')
  })

  it('still lists the fermenting beers when the calendar cannot be read', async () => {
    const d = linked()
    d.calendar = { state: 'unavailable', data: null, error: 'The calendar could not be read just now.' }
    api = mockDashboardApi(d)

    await showHome()

    const card = within(widget('Fermenters'))
    expect(card.getByRole('status')).toHaveTextContent('The calendar could not be read just now.')
    expect(card.getByText('Hazy IPA')).toBeInTheDocument()
    expect(card.getByText('Dunkel')).toBeInTheDocument()
  })

  it('has a card for every part', async () => {
    await showHome()

    for (const title of TITLES) expect(widget(title)).toBeInTheDocument()
  })
})

describe('the home screen when the request itself fails', () => {
  it('says so and offers to try again', async () => {
    api.failNext = { status: 500, code: 'INTERNAL', title: 'Something went wrong' }
    const { user } = await renderWithApp(HomePage, { route: '/' }).then((r) => ({ user: userEvent.setup(), ...r }))

    const alert = await screen.findByRole('alert')
    expect(alert).toHaveTextContent('Something went wrong')
    expect(screen.queryByTestId('widget-Needs attention')).not.toBeInTheDocument()

    await user.click(within(alert).getByRole('button', { name: 'Try again' }))
    await screen.findByTestId('widget-Needs attention')
    expect(screen.queryByRole('alert')).not.toBeInTheDocument()
  })

  it('keeps the earlier copy on the screen when a later read fails', async () => {
    const { pinia } = await showHome()
    const status = useStatusStore(pinia)
    status.pollMs = 1
    api.failNext = { status: 503, code: 'DOWN', title: 'Briefly unavailable' }

    await status.refreshProvider('brewfather')   // a finished sync makes the home screen read again

    const alert = await screen.findByRole('alert')
    expect(alert).toHaveTextContent('Showing what was loaded earlier.')
    expect(attention()[0]).toHaveTextContent('Keg 05')
  })
})

describe('when a sync finishes', () => {
  it('reads the home screen again', async () => {
    const { pinia } = await showHome()
    const status = useStatusStore(pinia)
    status.pollMs = 1
    expect(api.requests).toBe(1)

    await status.refreshProvider('brewfather')

    await waitFor(() => expect(api.requests).toBe(2))
  })
})
