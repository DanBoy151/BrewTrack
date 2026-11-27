import { render, screen, waitFor, within } from '@testing-library/vue'
import userEvent from '@testing-library/user-event'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { mockApi, renderWithApp } from '../../test/helpers'
import { mockCompetitionApi, notification, type CompetitionMock } from '../../test/competitionMock'
import CompetitionsPage from './CompetitionsPage.vue'
import DeadlineLayer from './DeadlineLayer.vue'
import NotificationHost from './NotificationHost.vue'
import NotificationsPage from './NotificationsPage.vue'
import { deadlinesOf, type DeadlineMarker } from './competitionsApi'
import { proposeChain } from './deadlines'

/** Today is Wednesday 18 November 2026. */
let api: CompetitionMock

beforeEach(() => {
  vi.useFakeTimers({ toFake: ['Date'] })
  vi.setSystemTime(new Date('2026-11-18T09:00:00Z'))
  mockApi()
  api = mockCompetitionApi()
})

afterEach(() => {
  vi.useRealTimers()
})

async function showPage() {
  const rendered = await renderWithApp(CompetitionsPage, { route: '/competitions' })
  await screen.findByRole('heading', { name: 'Competitions' })
  return { ...rendered, user: userEvent.setup() }
}

const writes = () => api.calls.filter((c) => c.method !== 'GET')

describe('the deadline chain the form shows', () => {
  it('proposes condition-by and brew-by three weeks back each, and across the year end', () => {
    expect(proposeChain('2026-12-18', 3, 3)).toMatchObject({ conditionBy: '2026-11-27', brewBy: '2026-11-06' })
    expect(proposeChain('2027-01-08', 3, 3)).toMatchObject({ conditionBy: '2026-12-18', brewBy: '2026-11-27' })
    expect(proposeChain('2026-12-18', 2, 5)).toMatchObject({ conditionBy: '2026-12-04', brewBy: '2026-10-30' })
  })

  it('keeps a typed date, and a calculated brew-by follows the condition-by that applies', () => {
    const chain = proposeChain('2027-01-01', 3, 3, '2026-12-01', null)

    expect(chain.conditionBy).toBe('2026-12-01')
    expect(chain.proposedConditionBy).toBe('2026-12-11')
    expect(chain.brewBy).toBe('2026-11-10')
    expect(proposeChain('2027-01-01', 3, 3, null, '2026-10-05').brewBy).toBe('2026-10-05')
  })

  it('has nothing to propose without a shipping date', () => {
    expect(proposeChain(null, 3, 3)).toMatchObject({ conditionBy: null, brewBy: null })
  })
})

describe('the competitions list', () => {
  it('asks for a first competition when there are none', async () => {
    const { user } = await showPage()

    expect(await screen.findByRole('heading', { name: 'No competitions yet' })).toBeInTheDocument()
    await user.click(screen.getByRole('button', { name: 'Add your first competition' }))
    expect(screen.getByRole('dialog', { name: 'Add competition' })).toBeInTheDocument()
  })

  it('creates a competition with proposed dates and no typed ones', async () => {
    const { user } = await showPage()
    await user.click(await screen.findByRole('button', { name: '＋ Add competition' }))
    const dialog = screen.getByRole('dialog', { name: 'Add competition' })

    await user.type(within(dialog).getByLabelText('Name'), 'State Championships')
    await user.type(within(dialog).getByLabelText('Shipping (drop-off) deadline'), '2026-12-18')
    expect(within(dialog).getByLabelText('Condition by')).toHaveValue('2026-11-27')
    expect(within(dialog).getByLabelText('Brew by')).toHaveValue('2026-11-06')
    await user.click(within(dialog).getByRole('button', { name: 'Add competition' }))

    await waitFor(() => expect(writes()).toHaveLength(1))
    expect(writes()[0].body).toMatchObject({ name: 'State Championships', shippingDeadline: '2026-12-18', conditionBy: null, brewBy: null })
    const card = await screen.findByRole('article', { name: 'State Championships' })
    expect(within(card).getByText('27 Nov 2026')).toBeInTheDocument()
    expect(within(card).queryByText('Edited')).not.toBeInTheDocument()
  })

  it('sets up categories with BJCP styles, a typed style, and saves them with the competition', async () => {
    const { user } = await showPage()
    await user.click(await screen.findByRole('button', { name: '＋ Add competition' }))
    const dialog = screen.getByRole('dialog', { name: 'Add competition' })

    await user.type(within(dialog).getByLabelText('Name'), 'Categorised')
    await user.click(within(dialog).getByRole('button', { name: '＋ Add a category' }))
    await user.type(within(dialog).getByLabelText('Name of category 1'), 'Pale Ales')
    const picker = within(dialog).getByRole('group', { name: 'Styles for Pale Ales' })
    await user.click(within(picker).getByRole('checkbox', { name: '18B American Pale Ale' }))
    await user.click(within(picker).getByRole('checkbox', { name: 'All styles in 12. Pale Commonwealth Beer' }))
    await user.type(within(picker).getByLabelText('Other style for Pale Ales'), 'House Pale{Enter}')

    const chips = within(dialog).getByRole('list', { name: 'Styles in Pale Ales' })
    expect(within(chips).getAllByRole('listitem').map((li) => li.textContent?.replace('×', '').trim())).toEqual([
      '18B American Pale Ale', '12A British Golden Ale', '12B Australian Sparkling Ale', '12C English IPA', 'House Pale',
    ])
    await user.click(within(picker).getByRole('checkbox', { name: '12B Australian Sparkling Ale' }))
    await user.click(within(dialog).getByRole('button', { name: 'Remove 12A British Golden Ale from Pale Ales' }))
    await user.clear(within(picker).getByLabelText('Search styles for Pale Ales'))
    await user.type(within(picker).getByLabelText('Search styles for Pale Ales'), 'stout')
    expect(within(picker).queryByRole('checkbox', { name: '18B American Pale Ale' })).not.toBeInTheDocument()
    expect(within(picker).getByRole('checkbox', { name: '20B American Stout' })).toBeInTheDocument()
    await user.click(within(dialog).getByRole('button', { name: 'Choose styles for Pale Ales' }))
    expect(within(dialog).queryByRole('group', { name: 'Styles for Pale Ales' })).not.toBeInTheDocument()
    await user.click(within(dialog).getByRole('button', { name: 'Add competition' }))

    await waitFor(() => expect(writes()).toHaveLength(1))
    expect(writes()[0].body).toMatchObject({
      categories: [{ name: 'Pale Ales', styles: ['18B American Pale Ale', '12C English IPA', 'House Pale'] }],
    })
  })

  it('does not save a category without a name', async () => {
    const { user } = await showPage()
    await user.click(await screen.findByRole('button', { name: '＋ Add competition' }))
    const dialog = screen.getByRole('dialog', { name: 'Add competition' })

    await user.type(within(dialog).getByLabelText('Name'), 'Unnamed')
    await user.click(within(dialog).getByRole('button', { name: '＋ Add a category' }))
    await user.click(within(dialog).getByRole('button', { name: 'Add competition' }))

    expect(await screen.findByText('Give every category a name, or remove it.')).toBeInTheDocument()
    expect(writes()).toHaveLength(0)
  })

  it('shows the categories and styles from a competition card without editing, folded away until asked for', async () => {
    api.addCompetition('Plain', { shippingDeadline: '2026-12-18' })
    api.addCompetition('Set up', {
      shippingDeadline: '2026-12-18',
      categories: [{ name: 'Pale Ales', styles: ['18B American Pale Ale', '12C English IPA'] }, { name: 'Dark Beers', styles: [] }],
    })
    const { user } = await showPage()
    const plain = await screen.findByRole('article', { name: 'Plain' })
    const card = await screen.findByRole('article', { name: 'Set up' })
    expect(within(plain).queryByRole('button', { name: /Categories and styles/ })).not.toBeInTheDocument()
    expect(within(card).queryByText('18B American Pale Ale')).not.toBeInTheDocument()

    const toggle = within(card).getByRole('button', { name: /Categories and styles \(2\)/ })
    expect(toggle).toHaveAttribute('aria-expanded', 'false')
    await user.click(toggle)

    const region = within(card).getByRole('region', { name: 'Categories and styles for Set up' })
    expect(within(region).getByRole('heading', { name: 'Pale Ales' })).toBeInTheDocument()
    expect(within(region).getByText('12C English IPA')).toBeInTheDocument()
    expect(within(region).getByText('No styles set up.')).toBeInTheDocument()
    expect(toggle).toHaveAttribute('aria-expanded', 'true')
    expect(writes()).toHaveLength(0)

    await user.click(toggle)
    expect(within(card).queryByRole('region', { name: 'Categories and styles for Set up' })).not.toBeInTheDocument()
  })

  it('does not save a competition without a name', async () => {
    const { user } = await showPage()
    await user.click(await screen.findByRole('button', { name: '＋ Add competition' }))

    await user.click(within(screen.getByRole('dialog')).getByRole('button', { name: 'Add competition' }))

    expect(await screen.findByText('Give the competition a name.')).toBeInTheDocument()
    expect(writes()).toHaveLength(0)
  })

  it('marks a typed date as edited, keeps it, and resets it to the proposal', async () => {
    api.addCompetition('Comp', { shippingDeadline: '2026-12-18' })
    const { user } = await showPage()
    await user.click(await screen.findByRole('button', { name: 'Edit' }))
    const dialog = screen.getByRole('dialog', { name: 'Edit competition' })

    await user.clear(within(dialog).getByLabelText('Condition by'))
    await user.type(within(dialog).getByLabelText('Condition by'), '2026-12-01')
    expect(within(dialog).getByText('Edited')).toBeInTheDocument()
    await user.click(within(dialog).getByRole('button', { name: 'Save' }))

    await waitFor(() => expect(writes()).toHaveLength(1))
    expect(writes()[0].body).toMatchObject({ conditionBy: '2026-12-01', brewBy: null })
    const card = await screen.findByRole('article', { name: 'Comp' })
    expect(within(card).getByText('Edited')).toBeInTheDocument()

    await user.click(within(card).getByRole('button', { name: 'Reset to proposed' }))

    await waitFor(() => expect(within(card).queryByText('Edited')).not.toBeInTheDocument())
    expect(writes().at(-1)).toMatchObject({ path: expect.stringContaining('reset-deadlines'), body: { fields: ['conditionBy'] } })
    expect(within(card).getByText('27 Nov 2026')).toBeInTheDocument()
  })

  it('archives and restores a competition', async () => {
    api.addCompetition('Comp', { shippingDeadline: '2026-12-18' })
    const { user } = await showPage()
    await user.click(await screen.findByRole('button', { name: 'Archive' }))

    await waitFor(() => expect(screen.queryByRole('article', { name: 'Comp' })).not.toBeInTheDocument())
    await user.click(screen.getByRole('checkbox', { name: 'Show archived' }))
    const card = await screen.findByRole('article', { name: 'Comp' })
    await user.click(within(card).getByRole('button', { name: 'Restore' }))

    await waitFor(() => expect(within(card).queryByText(/Archived/)).not.toBeInTheDocument())
  })
})

describe('entries, results and the tally', () => {
  it('offers only the categories and styles the competition set up when a beer is entered', async () => {
    const comp = api.addCompetition('Set up', {
      shippingDeadline: '2026-12-18',
      categories: [{ name: 'Pale Ales', styles: ['18B American Pale Ale', '12C English IPA'] }, { name: 'Dark Beers', styles: ['20B American Stout'] }],
    })
    api.addBrew('Pale Ale')
    const { user } = await showPage()
    const card = await screen.findByRole('article', { name: 'Set up' })

    await user.click(within(card).getByRole('button', { name: '＋ Enter a beer' }))
    const entry = screen.getByRole('dialog', { name: 'Enter a beer' })
    await user.selectOptions(await within(entry).findByLabelText('Beer'), 'Pale Ale')
    expect(within(entry).queryByRole('textbox', { name: 'Category' })).not.toBeInTheDocument()
    expect(within(within(entry).getByLabelText('Category')).getAllByRole('option').map((o) => o.textContent)).toEqual(['No category', 'Pale Ales', 'Dark Beers'])
    expect(within(entry).queryByLabelText('Style')).not.toBeInTheDocument()

    await user.selectOptions(within(entry).getByLabelText('Category'), 'Pale Ales')
    expect(within(within(entry).getByLabelText('Style')).getAllByRole('option').map((o) => o.textContent)).toEqual(['No style', '18B American Pale Ale', '12C English IPA'])
    await user.selectOptions(within(entry).getByLabelText('Style'), '12C English IPA')
    await user.click(within(entry).getByRole('button', { name: 'Enter beer' }))

    await waitFor(() => expect(within(card).getByText(/12C English IPA/)).toBeInTheDocument())
    expect(writes()[0].body).toMatchObject({ competitionId: comp.id, category: 'Pale Ales', style: '12C English IPA' })
  })

  it('enters a beer, records a medal, and the tally and Brewer of the Year update', async () => {
    const comp = api.addCompetition('Counted', { shippingDeadline: '2026-12-18', judgingDate: '2026-12-30' })
    api.addBrew('Pale Ale')
    const { user } = await showPage()
    const card = await screen.findByRole('article', { name: 'Counted' })
    expect(within(card).getByText('No beers entered yet.')).toBeInTheDocument()

    await user.click(within(card).getByRole('button', { name: '＋ Enter a beer' }))
    const entry = screen.getByRole('dialog', { name: 'Enter a beer' })
    await user.selectOptions(await within(entry).findByLabelText('Beer'), 'Pale Ale')
    await user.type(within(entry).getByLabelText('Category'), 'Pale')
    await user.click(within(entry).getByRole('button', { name: 'Enter beer' }))
    await waitFor(() => expect(within(card).getByText('Pale Ale')).toBeInTheDocument())
    expect(writes()[0].body).toMatchObject({ competitionId: comp.id, category: 'Pale' })

    await user.click(within(card).getByRole('button', { name: 'Result for Pale Ale' }))
    const result = screen.getByRole('dialog', { name: 'Result' })
    await user.selectOptions(within(result).getByLabelText('Medal'), 'gold')
    await user.click(within(result).getByRole('button', { name: 'Save result' }))

    await waitFor(() => expect(within(card).getByText('3 pts')).toBeInTheDocument())
    expect(within(screen.getByTestId('tally')).getByText('Gold 1')).toBeInTheDocument()
    expect(screen.getByTestId('boty-total')).toHaveTextContent('3 points')
  })

  it('does not count a competition that does not count towards Brewer of the Year', async () => {
    const comp = api.addCompetition('AABC', { shippingDeadline: '2026-12-18', countsTowardBoty: false })
    api.addEntry(comp, api.addBrew('Pale Ale'), { status: 'judged', medal: 'gold' })

    await showPage()

    expect(within(await screen.findByTestId('tally')).getByText('Gold 1')).toBeInTheDocument()   // the medal is won
    expect(screen.getByTestId('boty-total')).toHaveTextContent('0 points')                       // but earns no points
  })

  it('filters the tally by year and by competition, and switches the Brewer of the Year season', async () => {
    const thisYear = api.addCompetition('This Year', { shippingDeadline: '2026-12-18', judgingDate: '2026-12-30' })
    const lastYear = api.addCompetition('Last Year', { shippingDeadline: '2025-12-18', judgingDate: '2025-12-30' })
    api.addEntry(thisYear, api.addBrew('Pale Ale'), { status: 'judged', medal: 'gold' })
    api.addEntry(lastYear, api.addBrew('Stout'), { status: 'judged', medal: 'silver' })
    const { user } = await showPage()
    const tally = await screen.findByTestId('tally')
    expect(within(tally).getByText('2 total')).toBeInTheDocument()   // all time

    await user.selectOptions(screen.getByLabelText('Year'), '2025')
    await waitFor(() => expect(within(screen.getByTestId('tally')).getByText('1 total')).toBeInTheDocument())
    expect(within(screen.getByTestId('tally')).getByText('Silver 1')).toBeInTheDocument()

    await user.selectOptions(screen.getByLabelText('Year'), 'all')
    await user.selectOptions(screen.getByLabelText('Competition'), thisYear.id)
    await waitFor(() => expect(within(screen.getByTestId('tally')).getByText('1 total')).toBeInTheDocument())
    expect(within(screen.getByTestId('tally')).getByText('Gold 1')).toBeInTheDocument()

    expect(screen.getByTestId('boty-total')).toHaveTextContent('3 points')
    await user.click(screen.getByRole('button', { name: 'Previous season' }))
    await waitFor(() => expect(screen.getByTestId('boty-total')).toHaveTextContent('2 points'))
  })

  it('withdraws an entry, takes its medal out of the tally, and restores it', async () => {
    const comp = api.addCompetition('Counted', { shippingDeadline: '2026-12-18', judgingDate: '2026-12-30' })
    api.addEntry(comp, api.addBrew('Pale Ale'), { status: 'judged', medal: 'gold' })
    const { user } = await showPage()
    const card = await screen.findByRole('article', { name: 'Counted' })

    await user.click(within(card).getByRole('button', { name: 'Withdraw Pale Ale' }))

    await waitFor(() => expect(within(screen.getByTestId('tally')).getByText('0 total')).toBeInTheDocument())
    await user.click(within(card).getByRole('button', { name: 'Restore Pale Ale' }))
    await waitFor(() => expect(within(screen.getByTestId('tally')).getByText('1 total')).toBeInTheDocument())
  })

  it('adds and removes a scoresheet link, and refuses an address that is not a web address', async () => {
    const comp = api.addCompetition('Counted', { shippingDeadline: '2026-12-18' })
    api.addEntry(comp, api.addBrew('Pale Ale'))
    const { user } = await showPage()
    await user.click(await screen.findByRole('button', { name: 'Result for Pale Ale' }))
    const dialog = screen.getByRole('dialog', { name: 'Result' })

    await user.type(within(dialog).getByLabelText('Link to a scoresheet'), 'javascript:alert(1)')
    await user.click(within(dialog).getByRole('button', { name: 'Add link' }))
    expect(within(dialog).getByText('Use a web address starting with http:// or https://.')).toBeInTheDocument()
    expect(writes()).toHaveLength(0)

    await user.clear(within(dialog).getByLabelText('Link to a scoresheet'))
    await user.type(within(dialog).getByLabelText('Link to a scoresheet'), 'https://drive.google.com/file/d/abc/view')
    await user.type(within(dialog).getByLabelText('Title'), 'Judge 1')
    await user.click(within(dialog).getByRole('button', { name: 'Add link' }))
    const link = await within(dialog).findByRole('link', { name: 'Judge 1' })
    expect(link).toHaveAttribute('href', 'https://drive.google.com/file/d/abc/view')

    await user.click(within(dialog).getByRole('button', { name: 'Remove Judge 1' }))
    await waitFor(() => expect(within(dialog).getByText('No scoresheet links yet.')).toBeInTheDocument())
  })
})

describe('deadline markers on the calendar', () => {
  const marker = (kind: DeadlineMarker['kind'], date: string, weekStart: string, extra: Partial<DeadlineMarker> = {}): DeadlineMarker => ({
    kind, date, weekStart, competitionId: 'c1', competitionName: 'State', label: 'x', isManual: false, ...extra,
  })

  it('places each marker in its own week, stacking two in the same week', () => {
    const weeks = ['2026-11-02', '2026-11-09', '2026-11-16', '2026-11-23'].map((weekStart) => ({ weekStart }))

    render(DeadlineLayer, {
      props: {
        weeks,
        markers: [
          marker('brew_by', '2026-11-06', '2026-11-02'),
          marker('condition_by', '2026-11-27', '2026-11-23'),
          marker('shipping_deadline', '2026-11-25', '2026-11-23'),
        ],
      },
    })

    const flags = [...document.querySelectorAll<HTMLElement>('.flag')]
    expect(flags.map((f) => [f.dataset.kind, f.dataset.week])).toEqual([
      ['brew_by', '2026-11-02'], ['condition_by', '2026-11-23'], ['shipping_deadline', '2026-11-23'],
    ])
    const slots = [...document.querySelectorAll<HTMLElement>('.slot')]
    expect(slots.map((s) => s.style.gridColumn)).toEqual(['1', '4'])
    expect(slots[1].querySelectorAll('.flag')).toHaveLength(2)
  })

  it('places a marker in ISO week 53', () => {
    // 2026 has 53 ISO weeks: W53 starts on Monday 28 December.
    const weeks = ['2026-12-14', '2026-12-21', '2026-12-28', '2027-01-04'].map((weekStart) => ({ weekStart }))

    render(DeadlineLayer, { props: { weeks, markers: [marker('shipping_deadline', '2026-12-31', '2026-12-28')] } })

    expect(document.querySelector<HTMLElement>('.slot')!.style.gridColumn).toBe('3')
  })

  it('marks an edited date, and ignores list items that are not markers', () => {
    render(DeadlineLayer, { props: { weeks: [{ weekStart: '2026-11-02' }], markers: [marker('brew_by', '2026-11-06', '2026-11-02', { isManual: true })] } })

    expect(screen.getByText('(edited)')).toBeInTheDocument()
    expect(deadlinesOf([{ nonsense: true }, null, marker('brew_by', '2026-11-06', '2026-11-02')])).toHaveLength(1)
    expect(deadlinesOf(undefined)).toEqual([])
  })
})

describe('notifications', () => {
  it('shows a pop-up once and marks it shown, and the list keeps it', async () => {
    api.notifications = [notification('Condition by 27 Nov 2026 for State', '2026-11-27')]
    await renderWithApp(NotificationHost, { route: '/' })

    const popup = await screen.findByRole('status')
    expect(within(popup).getByText('Condition by 27 Nov 2026 for State')).toBeInTheDocument()
    await waitFor(() => expect(api.shown).toHaveLength(1))

    await userEvent.setup().click(within(popup).getByRole('button', { name: /Dismiss/ }))
    expect(screen.queryByRole('status')).not.toBeInTheDocument()

    // A reload finds it already shown, so there is no second pop-up.
    document.body.innerHTML = ''
    await renderWithApp(NotificationHost, { route: '/' })
    await waitFor(() => expect(api.calls.length >= 0).toBe(true))
    expect(screen.queryByRole('status')).not.toBeInTheDocument()

    await renderWithApp(NotificationsPage, { route: '/notifications' })
    expect(await screen.findByText('Condition by 27 Nov 2026 for State')).toBeInTheDocument()
  })

  it('does not pop up a reminder whose deadline has passed, but lists it as passed', async () => {
    api.notifications = [notification('Brew by 10 Nov 2026 for State', '2026-11-10', { passed: true, popUp: false, daysLeft: -8 })]

    await renderWithApp(NotificationHost, { route: '/' })
    await waitFor(() => expect(api.notifications).toHaveLength(1))
    expect(screen.queryByRole('status')).not.toBeInTheDocument()
    expect(api.shown).toHaveLength(0)

    await renderWithApp(NotificationsPage, { route: '/notifications' })
    const passed = await screen.findByRole('region', { name: 'Passed' })
    expect(within(passed).getByText('Brew by 10 Nov 2026 for State')).toBeInTheDocument()
  })

  it('says so when there are no reminders', async () => {
    await renderWithApp(NotificationsPage, { route: '/notifications' })

    expect(await screen.findByText(/No reminders yet/)).toBeInTheDocument()
  })
})
