import { fireEvent, screen, waitFor, within } from '@testing-library/vue'
import userEvent from '@testing-library/user-event'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { mockApi, renderWithApp } from '../../test/helpers'
import { mockKegApi, type KegMock } from '../../test/kegMock'
import KegGridPage from './KegGridPage.vue'

/**
 * The keg grid page against an in-memory API. Today is Wednesday 18 November 2026, so the window starts on Monday 9 November:
 * W46 to W53, with W47 (Monday 16 November) as the current week.
 */
let api: KegMock

async function show() {
  const rendered = await renderWithApp(KegGridPage, { route: '/kegs' })
  await screen.findByRole('heading', { name: 'Kegs' })
  return { ...rendered, user: userEvent.setup() }
}

const cell = (name: string) => screen.getByRole('button', { name })
const writes = () => api.calls.filter((c) => c.method !== 'GET')

beforeEach(() => {
  vi.useFakeTimers({ toFake: ['Date'] })
  vi.setSystemTime(new Date('2026-11-18T09:00:00Z'))
  mockApi()
  api = mockKegApi('2026-11-18')
})

afterEach(() => {
  vi.useRealTimers()
})

describe('what it shows', () => {
  it('asks for a first keg when there are none', async () => {
    const { user } = await show()

    expect(await screen.findByRole('heading', { name: 'No kegs yet' })).toBeInTheDocument()
    expect(screen.queryByRole('grid')).not.toBeInTheDocument()
    await user.click(screen.getByRole('button', { name: '＋ Add keg' }))

    expect(await screen.findByRole('heading', { name: 'Add keg' })).toBeInTheDocument()
  })

  it('has a column for each of eight weeks and marks the current one', async () => {
    api.addKeg('Keg 01')
    await show()

    const grid = await screen.findByRole('grid', { name: 'Keg grid' })
    const headers = within(grid).getAllByRole('columnheader').slice(1)   // the first is the keg column
    expect(headers.map((h) => h.textContent?.replace(/\s+/g, ' ').trim())).toEqual([
      'W46 9 Nov', 'W47 16 Nov', 'W48 23 Nov', 'W49 30 Nov', 'W50 7 Dec', 'W51 14 Dec', 'W52 21 Dec', 'W53 28 Dec',
    ])
    expect(headers[1]).toHaveAttribute('aria-current', 'date')
    expect(headers.filter((h) => h.hasAttribute('aria-current'))).toHaveLength(1)
    expect(screen.getByTestId('range-label')).toHaveTextContent('W46–W53 2026')
  })

  it('shows each cell as empty, newly filled or occupied, naming the beer', async () => {
    const keg = api.addKeg('Keg 01')
    api.addFill(keg, 'Winter Stout', '2026-11-16', { expectedEmptyWeek: '2026-11-30' })
    await show()

    expect(await screen.findByRole('button', { name: 'Keg 01, week 46, empty' })).toBeInTheDocument()
    expect(cell('Keg 01, week 47, newly filled with Winter Stout')).toHaveTextContent('Winter Stout')
    expect(cell('Keg 01, week 48, occupied with Winter Stout')).toBeInTheDocument()
    expect(cell('Keg 01, week 49, occupied with Winter Stout')).toBeInTheDocument()
    expect(cell('Keg 01, week 50, empty')).toBeInTheDocument()
  })

  it('names a fill that began before the window on its first visible week, and again every fourth week', async () => {
    const keg = api.addKeg('Keg 01')
    api.addFill(keg, 'Winter Stout', '2026-10-26', { expectedEmptyWeek: '2026-12-14' })   // W44 to W51
    await show()

    expect(await screen.findByRole('button', { name: 'Keg 01, week 46, occupied with Winter Stout' })).toHaveTextContent('◀ Winter Stout')
    for (const week of [47, 48, 49]) expect(cell(`Keg 01, week ${week}, occupied with Winter Stout`)).toHaveTextContent('')
    expect(cell('Keg 01, week 50, occupied with Winter Stout')).toHaveTextContent(/^Winter Stout$/)
    expect(cell('Keg 01, week 50, occupied with Winter Stout')).toHaveAttribute('title', 'Winter Stout · W50, occupied')
  })

  it('says what is in each keg now in its row header, whichever weeks are in view', async () => {
    const keg = api.addKeg('Keg 01')
    api.addFill(keg, 'Winter Stout', '2026-10-26')
    api.addFill(api.addKeg('Keg 02'), 'Old Pale', '2026-09-07', { emptiedWeek: '2026-10-05', status: 'emptied' })
    const { user } = await show()

    expect(await screen.findByTitle('In the keg now: Winter Stout, filled W44')).toHaveTextContent('Winter Stout since W44')
    expect(screen.queryByTitle(/In the keg now: Old Pale/)).not.toBeInTheDocument()

    for (let i = 0; i < 3; i++) await user.click(screen.getByRole('button', { name: 'Next weeks' }))
    await waitFor(() => expect(screen.getByTestId('range-label')).toHaveTextContent('W5–W12 2027'))
    expect(screen.getByTitle('In the keg now: Winter Stout, filled W44')).toBeInTheDocument()
  })

  it('draws a fill as one named bar on the long ranges', async () => {
    const keg = api.addKeg('Keg 01')
    api.addFill(keg, 'Winter Stout', '2026-10-26', { expectedEmptyWeek: '2026-12-14' })
    const { user } = await show()
    await screen.findByRole('button', { name: /Keg 01, week 46/ })

    await user.click(screen.getByRole('button', { name: 'Half' }))

    const bar = await screen.findByRole('button', { name: 'Keg 01, weeks 46 to 51, with Winter Stout' })
    expect(bar).toHaveTextContent('◀ Winter Stout')
    expect(bar.closest('td')).toHaveAttribute('colspan', '6')
    expect(bar).toHaveAttribute('title', 'Winter Stout · W46–W51')
    expect(screen.queryByRole('button', { name: /Keg 01, week 47/ })).not.toBeInTheDocument()
  })

  it('colours a cell with the beer colour and keeps the text readable on it', async () => {
    const keg = api.addKeg('Keg 01')
    api.addFill(keg, 'Pale Ale', '2026-11-16', { colour: '#F2D45C', expectedEmptyWeek: '2026-11-16' })
    api.addFill(api.addKeg('Keg 02'), 'Stout', '2026-11-16', { colour: '#1A1410', expectedEmptyWeek: '2026-11-16' })
    await show()

    const pale = await screen.findByRole('button', { name: /Keg 01, week 47, newly filled/ })
    const stout = screen.getByRole('button', { name: /Keg 02, week 47, newly filled/ })
    expect(pale.style.background).toContain('rgb(242, 212, 92)')
    expect(pale.style.color).toBe('rgb(26, 20, 16)')    // dark text on a light beer
    expect(stout.style.color).toBe('rgb(255, 255, 255)')   // white text on a dark one
  })

  it('marks weeks where two fills cover the same keg', async () => {
    const keg = api.addKeg('Keg 01')
    api.addFill(keg, 'Stout', '2026-11-09', { expectedEmptyWeek: '2026-11-23' })
    api.addFill(keg, 'Pale', '2026-11-23', { expectedEmptyWeek: '2026-12-07' })
    await show()

    expect(await screen.findByRole('button', { name: /week 48.*overlaps another fill/ })).toBeInTheDocument()
    expect(screen.getAllByRole('button', { name: /overlaps another fill/ })).toHaveLength(1)
  })

  it('shows the loan and tap chips on a keg, and flags an overdue loan', async () => {
    const a = api.addKeg('Keg 01')
    const b = api.addKeg('Keg 02')
    const fill = api.addFill(a, 'Stout', '2026-11-16')
    api.addLoan(a, 'Sam', { overdue: true })
    api.addLoan(b, 'Alex')
    const kitchen = api.addLocation('Kitchen')
    api.assign(api.addTap('Tap 2', kitchen), fill)
    await show()

    const first = (await screen.findByRole('row', { name: 'Keg 01' }))
    expect(within(first).getByRole('button', { name: 'Overdue: Sam' })).toBeInTheDocument()
    expect(within(first).getByText('On Tap 2')).toBeInTheDocument()
    const second = screen.getByRole('row', { name: 'Keg 02' })
    expect(within(second).getByRole('button', { name: 'On loan: Alex' })).toBeInTheDocument()
    expect(screen.getByText('1 keg is overdue to come back.')).toBeInTheDocument()
  })

  it('shows volumes in the user’s units', async () => {
    api.addKeg('Keg 01', { volumeL: 19 })
    await show()

    expect(await screen.findByText('19 L')).toBeInTheDocument()
  })

  it('lists kegs in their order and marks a retired one that still holds beer', async () => {
    const a = api.addKeg('Keg A')
    api.addKeg('Keg B')
    api.addFill(a, 'Stout', '2026-11-16')
    api.kegs[1].retiredAt = '2026-10-01T00:00:00Z'
    api.addFill(api.kegs[1], 'Left-over', '2026-11-16')
    await show()

    const rows = (await screen.findAllByRole('row')).slice(1)
    expect(rows.map((r) => r.getAttribute('aria-label'))).toEqual(['Keg A', 'Keg B'])
    expect(within(rows[1]).getByText('Retired')).toBeInTheDocument()
  })
})

describe('moving through the weeks', () => {
  it('steps by four weeks each way, names both years across the ISO year boundary, and goes back to today', async () => {
    api.addKeg('Keg 01')
    const { user } = await show()
    await waitFor(() => expect(screen.getByTestId('range-label')).toHaveTextContent('W46–W53 2026'))

    await user.click(screen.getByRole('button', { name: 'Next weeks' }))
    await waitFor(() => expect(screen.getByTestId('range-label')).toHaveTextContent('W50 2026 – W4 2027'))

    await user.click(screen.getByRole('button', { name: 'Previous weeks' }))
    await user.click(screen.getByRole('button', { name: 'Previous weeks' }))
    await waitFor(() => expect(screen.getByTestId('range-label')).toHaveTextContent('W42–W49 2026'))

    await user.click(screen.getByRole('button', { name: 'Today' }))
    await waitFor(() => expect(screen.getByTestId('range-label')).toHaveTextContent('W46–W53 2026'))
  })

  it('week 53 of 2026 is followed by week 1 of 2027 in the columns', async () => {
    api.addKeg('Keg 01')
    const { user } = await show()
    await screen.findByRole('grid')

    await user.click(screen.getByRole('button', { name: 'Next weeks' }))

    await waitFor(() => {
      const headers = within(screen.getByRole('grid')).getAllByRole('columnheader').slice(1).map((h) => h.textContent?.replace(/\s+/g, ' ').trim())
      expect(headers).toEqual(['W50 7 Dec', 'W51 14 Dec', 'W52 21 Dec', 'W53 28 Dec', 'W1 4 Jan', 'W2 11 Jan', 'W3 18 Jan', 'W4 25 Jan'])
    })
  })

  it('shows retired kegs with no beer when asked', async () => {
    api.addKeg('Keg A')
    api.addKeg('Gone', { retiredAt: '2026-10-01T00:00:00Z' })
    const { user } = await show()
    await screen.findByRole('grid')
    expect(screen.queryByRole('row', { name: 'Gone' })).not.toBeInTheDocument()

    await user.click(screen.getByRole('checkbox', { name: 'Show retired' }))

    expect(await screen.findByRole('row', { name: 'Gone' })).toBeInTheDocument()
  })
})

describe('opening things', () => {
  it('an empty cell starts a new fill for that keg and week', async () => {
    api.addKeg('Keg 01', { volumeL: 19 })
    const { user } = await show()

    await user.click(await screen.findByRole('button', { name: 'Keg 01, week 49, empty' }))

    const dialog = await screen.findByRole('dialog', { name: 'New fill' })
    expect(within(dialog).getByLabelText(/^Filled on/)).toHaveValue('2026-11-30')
    expect(within(dialog).getByLabelText(/Volume/)).toHaveValue('19')
    expect(dialog).toHaveTextContent('Keg 01')
  })

  it('an occupied cell opens that fill for editing', async () => {
    const keg = api.addKeg('Keg 01')
    api.addFill(keg, 'Winter Stout', '2026-11-16', { expectedEmptyWeek: '2026-11-30' })
    const { user } = await show()

    await user.click(await screen.findByRole('button', { name: 'Keg 01, week 48, occupied with Winter Stout' }))

    const dialog = await screen.findByRole('dialog', { name: 'Edit fill' })
    expect(within(dialog).getByLabelText('Beer name')).toHaveValue('Winter Stout')
    expect(within(dialog).getByLabelText(/^Filled on/)).toHaveValue('2026-11-16')
  })

  it('the keg name opens its details with fill history and loan', async () => {
    const keg = api.addKeg('Keg 01')
    api.addFill(keg, 'Winter Stout', '2026-11-16')
    api.addLoan(keg, 'Sam')
    const { user } = await show()

    await user.click(await screen.findByRole('button', { name: 'Keg 01 details' }))

    const panel = await screen.findByRole('dialog', { name: 'Keg 01 details' })
    expect(await within(panel).findByText(/Out with/)).toHaveTextContent('Sam')
    expect(within(panel).getByRole('region', { name: 'Fill history' })).toHaveTextContent('Winter Stout')
  })

  it('the loan chip opens the loan', async () => {
    const keg = api.addKeg('Keg 01')
    api.addLoan(keg, 'Sam')
    const { user } = await show()

    await user.click(await screen.findByRole('button', { name: 'On loan: Sam' }))

    const dialog = await screen.findByRole('dialog', { name: 'Keg loan' })
    expect(within(dialog).getByLabelText('Borrower')).toHaveValue('Sam')
  })

  it('Kegs… opens the manager and closing it reloads the grid', async () => {
    api.addKeg('Keg 01')
    const { user } = await show()
    await screen.findByRole('grid')

    await user.click(screen.getByRole('button', { name: 'Kegs…' }))
    const dialog = await screen.findByRole('dialog', { name: 'Kegs' })
    api.addKeg('Keg 02')
    await user.click(within(dialog).getByRole('button', { name: 'Close' }))

    expect(await screen.findByRole('row', { name: 'Keg 02' })).toBeInTheDocument()
  })
})

describe('undo, redo and history', () => {
  async function recordFill() {
    const keg = api.addKeg('Keg 01')
    const rendered = await show()
    await rendered.user.click(await screen.findByRole('button', { name: 'Keg 01, week 49, empty' }))
    const dialog = await screen.findByRole('dialog', { name: 'New fill' })
    await rendered.user.type(within(dialog).getByLabelText('Beer name'), 'House Pale')
    await rendered.user.click(within(dialog).getByRole('button', { name: 'Add fill' }))
    await waitFor(() => expect(screen.queryByRole('dialog', { name: 'New fill' })).not.toBeInTheDocument())
    return { ...rendered, keg }
  }

  it('records a fill, which appears in the grid and can be undone from the bar', async () => {
    const { user } = await recordFill()

    expect(await screen.findByRole('button', { name: /Keg 01, week 49, newly filled with House Pale/ })).toBeInTheDocument()
    expect(writes()).toHaveLength(1)
    expect(writes()[0]).toMatchObject({ path: '/api/keg-fills', body: { filledWeek: '2026-11-30', label: 'House Pale', status: 'planned' } })

    await user.click(screen.getByRole('button', { name: /Undo/ }))

    expect(await screen.findByRole('button', { name: 'Keg 01, week 49, empty' })).toBeInTheDocument()
    expect(screen.getByRole('button', { name: /Redo/ })).toBeEnabled()
  })

  it('Ctrl+Z undoes and Ctrl+Shift+Z redoes', async () => {
    await recordFill()
    await screen.findByRole('button', { name: /week 49, newly filled/ })

    await fireEvent.keyDown(window, { key: 'z', ctrlKey: true })
    expect(await screen.findByRole('button', { name: 'Keg 01, week 49, empty' })).toBeInTheDocument()

    await fireEvent.keyDown(window, { key: 'z', ctrlKey: true, shiftKey: true })
    expect(await screen.findByRole('button', { name: /week 49, newly filled/ })).toBeInTheDocument()
  })

  it('does not take Ctrl+Z while typing in a field', async () => {
    api.addKeg('Keg 01')
    const { user } = await show()
    await user.click(await screen.findByRole('button', { name: 'Keg 01, week 49, empty' }))
    const dialog = await screen.findByRole('dialog', { name: 'New fill' })
    const field = within(dialog).getByLabelText('Beer name')

    await fireEvent.keyDown(field, { key: 'z', ctrlKey: true })

    expect(writes()).toHaveLength(0)
  })

  it('shows a warning toast with Undo when a fill is bigger than the keg', async () => {
    api.warnNext = [{ code: 'FILL_EXCEEDS_KEG_VOLUME', message: '25 L is more than Keg 01 holds (19 L).' }]
    await recordFill()

    const toast = await screen.findByTestId('toast')
    expect(toast).toHaveTextContent('25 L is more than Keg 01 holds (19 L).')
    expect(within(toast).getByRole('button', { name: 'Undo' })).toBeInTheDocument()
  })

  it('opens the keg history drawer', async () => {
    const { user } = await recordFill()

    await user.click(screen.getByRole('button', { name: 'History' }))

    const drawer = await screen.findByRole('dialog', { name: 'Change history' })
    expect(await within(drawer).findByText('Change 1')).toBeInTheDocument()
  })

  it('explains a failure and offers a reload after an edit conflict', async () => {
    api.addKeg('Keg 01')
    const { user } = await show()
    await user.click(await screen.findByRole('button', { name: 'Keg 01, week 49, empty' }))
    const dialog = await screen.findByRole('dialog', { name: 'New fill' })
    await user.type(within(dialog).getByLabelText('Beer name'), 'Pale')
    api.failNext = { status: 409, code: 'KEG_RETIRED', title: 'Keg is retired', extra: { detail: 'Keg 01 is retired. Restore it first.' } }

    await user.click(within(dialog).getByRole('button', { name: 'Add fill' }))

    expect(await screen.findByTestId('toast')).toHaveTextContent('Keg 01 is retired. Restore it first.')
    expect(screen.getByRole('dialog', { name: 'New fill' })).toBeInTheDocument()   // stays open so nothing typed is lost
  })
})

describe('arriving from "Fill a keg" on the home screen', () => {
  it('asks which keg, then opens the fill for it', async () => {
    api.addKeg('Keg 01')
    const { router } = await renderWithApp(KegGridPage, { route: '/kegs?action=fill' })
    const user = userEvent.setup()

    const picker = await screen.findByRole('dialog', { name: 'Which keg are you filling?' })
    await waitFor(() => expect(router.currentRoute.value.query).toEqual({}))
    await user.click(within(picker).getAllByRole('button', { name: /Keg/ })[0])

    expect(screen.queryByRole('dialog', { name: 'Which keg are you filling?' })).not.toBeInTheDocument()
    expect(await screen.findByRole('dialog', { name: 'New fill' })).toHaveTextContent('Keg 01')
  })

  it('offers to add the first keg when there are none', async () => {
    await renderWithApp(KegGridPage, { route: '/kegs?action=fill' })

    expect(await screen.findByRole('heading', { name: 'Add keg' })).toBeInTheDocument()
  })
})

describe('the summary and the filter', () => {
  it('counts the kegs, narrows the grid to one state and starts a fill from the header', async () => {
    const full = api.addKeg('Keg 01')
    api.addKeg('Keg 02')
    api.addFill(full, 'Stout', '2026-11-16')
    const { user } = await show()

    expect(await screen.findByText('2 kegs in use')).toBeInTheDocument()
    await user.click(within(screen.getByRole('group', { name: 'Show' })).getByRole('button', { name: 'Empty' }))
    expect(screen.queryByRole('row', { name: 'Keg 01' })).not.toBeInTheDocument()
    expect(screen.getByRole('row', { name: 'Keg 02' })).toBeInTheDocument()

    await user.click(within(screen.getByRole('group', { name: 'Show' })).getByRole('button', { name: 'Loaned' }))
    expect(screen.getByText('No kegs match "Loaned".')).toBeInTheDocument()

    await user.click(screen.getByRole('button', { name: '＋ Fill a keg' }))
    expect(await screen.findByRole('dialog', { name: 'Which keg are you filling?' })).toBeInTheDocument()
  })
})
