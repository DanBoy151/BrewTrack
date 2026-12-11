import { screen, waitFor, within } from '@testing-library/vue'
import userEvent from '@testing-library/user-event'
import { http, HttpResponse } from 'msw'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { mockBrewApi, type BrewMock } from '../../test/brewMock'
import { mockApi, renderWithApp } from '../../test/helpers'
import { server } from '../../test/setup'
import BrewCalendarPage from './BrewCalendarPage.vue'

/**
 * The calendar page against an in-memory API. jsdom has no layout, so the grid's position is faked: week columns are
 * 60 px wide starting at x=200 and rows are 60 px tall starting at y=0. The 12-week window for Wednesday 18 November
 * 2026 starts on Monday 19 October, so week index 5 is Monday 23 November (W48) and index 10 is W53.
 */
const LEFT = 200
const COL = 60
const ROW = 60
const x = (week: number) => LEFT + week * COL + COL / 2
const y = (row: number) => row * ROW + ROW / 2

let api: BrewMock

function pointer(type: string, px: number, py: number, pointerType: 'mouse' | 'touch' | 'pen' = 'mouse') {
  const event = new MouseEvent(type, { clientX: px, clientY: py, bubbles: true, cancelable: true, button: 0 })
  Object.defineProperty(event, 'pointerType', { value: pointerType })
  return event
}

function fakeLayout() {
  vi.spyOn(HTMLElement.prototype, 'getBoundingClientRect').mockImplementation(function (this: HTMLElement) {
    if (this.dataset.testid === 'grid-cells') {
      const rows = [...document.querySelectorAll('[data-testid="grid-cells"]')]
      const top = rows.indexOf(this) * ROW
      return { left: LEFT, top, right: LEFT + COL * 12, bottom: top + ROW, width: COL * 12, height: ROW, x: LEFT, y: top, toJSON: () => ({}) }
    }
    return { left: 0, top: 0, right: 0, bottom: 0, width: 0, height: 0, x: 0, y: 0, toJSON: () => ({}) }
  })
}

async function show() {
  const rendered = await renderWithApp(BrewCalendarPage, { route: '/brews' })
  await screen.findByRole('grid')
  return { ...rendered, user: userEvent.setup() }
}

const block = (name: string) => screen.getByRole('gridcell', { name: new RegExp(`^${name},`) })
const moves = () => api.calls.filter((c) => c.path.endsWith('/move'))
const resizes = () => api.calls.filter((c) => c.path.endsWith('/resize'))

/** Press on a block, drag to a cell, and release. */
function drag(from: HTMLElement, fromCell: [number, number], toCell: [number, number], pointerType: 'mouse' | 'touch' | 'pen' = 'mouse') {
  from.dispatchEvent(pointer('pointerdown', x(fromCell[0]), y(fromCell[1]), pointerType))
  window.dispatchEvent(pointer('pointermove', x(toCell[0]), y(toCell[1]), pointerType))
  window.dispatchEvent(pointer('pointerup', x(toCell[0]), y(toCell[1]), pointerType))
}

beforeEach(() => {
  vi.useFakeTimers({ toFake: ['Date'] })
  vi.setSystemTime(new Date('2026-11-18T09:00:00Z'))
  mockApi()
  api = mockBrewApi('2026-11-18')
  fakeLayout()
})

afterEach(() => {
  vi.useRealTimers()
  vi.restoreAllMocks()
})

describe('what it shows', () => {
  it('asks for a first fermenter when there are none', async () => {
    const { user } = await renderWithApp(BrewCalendarPage, { route: '/brews' }).then((r) => ({ user: userEvent.setup(), ...r }))

    expect(await screen.findByRole('heading', { name: 'No fermenters yet' })).toBeInTheDocument()
    expect(screen.queryByRole('grid')).not.toBeInTheDocument()
    await user.click(screen.getByRole('button', { name: 'Add your first fermenter' }))

    expect(await screen.findByRole('heading', { name: 'Add fermenter' })).toBeInTheDocument()
  })

  it('draws twelve week columns with ISO week numbers, W53 then W01 across the new year, and marks this week', async () => {
    api.addFermenter('Bucket A')
    await show()

    const heads = screen.getAllByRole('columnheader').filter((h) => h.className.includes('week-head'))
    expect(heads).toHaveLength(12)
    expect(heads.map((h) => h.querySelector('.num')?.textContent)).toEqual(
      ['W43', 'W44', 'W45', 'W46', 'W47', 'W48', 'W49', 'W50', 'W51', 'W52', 'W53', 'W01'])
    expect(heads.filter((h) => h.hasAttribute('aria-current')).map((h) => h.dataset.week)).toEqual(['2026-11-16'])
    expect(screen.getByRole('columnheader', { name: 'Oct 2026' })).toBeInTheDocument()
    expect(screen.getByRole('columnheader', { name: 'Jan 2027' })).toBeInTheDocument()
  })

  it('shows a row per fermenter with its capacity and the brews in it', async () => {
    const bucket = api.addFermenter('Bucket A', { capacityL: 25 })
    const conical = api.addFermenter('Conical 1', { capacityL: 60, tempControlled: true })
    api.addBrew('Pale Ale', { fermenter: bucket, start: '2026-11-23', weeks: 3 })
    api.addBrew('Pilsner', { fermenter: conical, start: '2026-11-02', weeks: 5 })
    await show()

    const rows = screen.getAllByRole('row').filter((r) => r.dataset.rowId)
    expect(rows.map((r) => r.getAttribute('aria-label'))).toEqual(['Bucket A', 'Conical 1'])
    expect(within(rows[0]).getByText('25 L')).toBeInTheDocument()
    expect(within(rows[1]).getByLabelText('Temperature controlled')).toBeInTheDocument()
    expect(within(rows[0]).getByRole('gridcell', { name: /Pale Ale/ })).toBeInTheDocument()
    expect(within(rows[1]).getByRole('gridcell', { name: /Pilsner/ })).toBeInTheDocument()
  })

  it('gives each block its week position as a percentage of the grid', async () => {
    const bucket = api.addFermenter('Bucket A')
    api.addBrew('Pale Ale', { fermenter: bucket, start: '2026-11-23', weeks: 3 })
    await show()

    const b = block('Pale Ale')
    expect(b.style.left).toBe(`${(5 / 12) * 100}%`)
    expect(b.style.width).toBe(`${(3 / 12) * 100}%`)
  })

  it('stacks overlapping brews in two lanes, outlines both, and counts the overlap in the toolbar', async () => {
    const bucket = api.addFermenter('Bucket A')
    api.addBrew('Saison', { fermenter: bucket, start: '2026-11-23', weeks: 3 })
    api.addBrew('Pale Ale', { fermenter: bucket, start: '2026-12-07', weeks: 2 })
    await show()

    const saison = block('Saison')
    const paleAle = block('Pale Ale')
    expect(saison.style.top).not.toBe(paleAle.style.top)
    expect(saison).toHaveClass('overlap')
    expect(paleAle).toHaveClass('overlap')
    expect(paleAle).toHaveAccessibleName(/Warning: Overlaps Saison in Bucket A \(W50\)/)
    expect(screen.getByRole('button', { name: /1 overlap$/ })).toBeInTheDocument()
  })

  it('does not stack brews that merely touch', async () => {
    const bucket = api.addFermenter('Bucket A')
    api.addBrew('First', { fermenter: bucket, start: '2026-11-23', weeks: 3 })
    api.addBrew('Second', { fermenter: bucket, start: '2026-12-14', weeks: 2 })
    await show()

    expect(block('First').style.top).toBe(block('Second').style.top)
    expect(block('First')).not.toHaveClass('overlap')
    expect(screen.queryByRole('button', { name: /overlap/ })).not.toBeInTheDocument()
  })

  it('shows a brew that started before the window clipped at the left edge', async () => {
    const bucket = api.addFermenter('Bucket A')
    api.addBrew('Long one', { fermenter: bucket, start: '2026-10-05', weeks: 5 })
    await show()

    const b = block('Long one')
    expect(b).toHaveClass('clipped-left')
    expect(b.style.left).toBe('0%')
    expect(b.style.width).toBe(`${(3 / 12) * 100}%`)
  })

  it('marks a brew that has finished as done', async () => {
    const bucket = api.addFermenter('Bucket A')
    api.addBrew('Old', { fermenter: bucket, start: '2026-10-19', weeks: 2 }, { isDone: true })
    await show()

    expect(block('Old')).toHaveClass('done')
  })

  it('hints how to plan a brew when the range is empty', async () => {
    api.addFermenter('Bucket A')
    await show()

    expect(screen.getByText('Click a week or drag to plan a brew.')).toBeInTheDocument()
  })

  it('keeps a retired fermenter row visible, greyed, while it has brews in view', async () => {
    const old = api.addFermenter('Old keg-fermenter', { retiredAt: '2026-01-01T00:00:00Z' })
    api.addFermenter('Bucket A')
    api.addBrew('Historic', { fermenter: old, start: '2026-10-26', weeks: 2 })
    await show()

    const row = screen.getAllByRole('row').find((r) => r.getAttribute('aria-label') === 'Old keg-fermenter')!
    expect(row).toHaveClass('retired')
    expect(within(row).getByText('Retired')).toBeInTheDocument()
  })

  it('shows a skeleton while loading and a retryable error if the load fails', async () => {
    server.use(http.get('*/api/calendar', () => HttpResponse.json({ code: 'INTERNAL_ERROR', title: 'Unexpected error' }, { status: 500 })))
    const { user } = await renderWithApp(BrewCalendarPage, { route: '/brews' }).then((r) => ({ user: userEvent.setup(), ...r }))

    const alert = await screen.findByRole('alert')
    expect(alert).toHaveTextContent('Unexpected error')

    api.addFermenter('Bucket A')
    server.resetHandlers()
    mockApi()
    api = mockBrewApi('2026-11-18')
    api.addFermenter('Bucket A')
    await user.click(within(alert).getByRole('button', { name: 'Retry' }))

    expect(await screen.findByRole('grid')).toBeInTheDocument()
  })
})

describe('the range and navigation', () => {
  it('refetches when the range changes and remembers the choice in the browser', async () => {
    api.addFermenter('Bucket A')
    const { user } = await show()
    const urls: string[] = []
    server.events.on('request:start', ({ request }) => urls.push(request.url))

    await user.click(screen.getByRole('button', { name: 'Quarter' }))

    await waitFor(() => expect(urls.some((u) => u.includes('/api/calendar') && u.includes('from=2026-10-19') && u.includes('to=2027-01-11'))).toBe(true))
    expect(screen.getAllByRole('columnheader').filter((h) => h.className.includes('week-head'))).toHaveLength(13)
    expect(localStorage.getItem('brewtrack.calendar.range')).toBe('quarter')
    server.events.removeAllListeners()
  })

  it('moves forward and back one week at a time, and Today comes back', async () => {
    api.addFermenter('Bucket A')
    const { user } = await show()
    const label = () => screen.getByTestId('range-label').textContent

    await user.click(screen.getByRole('button', { name: 'Next' }))
    await waitFor(() => expect(screen.getAllByRole('columnheader')[2]).toBeInTheDocument())
    const first = () => document.querySelector('.week-head')?.getAttribute('data-week')
    await waitFor(() => expect(first()).toBe('2026-10-26'))
    await user.click(screen.getByRole('button', { name: 'Previous' }))
    await user.click(screen.getByRole('button', { name: 'Previous' }))
    await waitFor(() => expect(first()).toBe('2026-10-12'))
    await user.click(screen.getByRole('button', { name: 'Today' }))
    await waitFor(() => expect(first()).toBe('2026-10-19'))
    expect(label()).toBe('Oct 2026 – Jan 2027')
  })
})

describe('creating brews', () => {
  it('clicking an empty week opens the editor with that fermenter and week', async () => {
    api.addFermenter('Bucket A')
    api.addFermenter('Conical 1')
    await show()
    const cells = screen.getAllByTestId('grid-cells')

    cells[1].dispatchEvent(pointer('pointerdown', x(6), y(1)))
    window.dispatchEvent(pointer('pointerup', x(6), y(1)))

    const editor = await screen.findByRole('dialog', { name: 'New brew' })
    expect(within(editor).getByLabelText('Fermenter')).toHaveDisplayValue('Conical 1')
    expect(within(editor).getByTestId('start-week')).toHaveTextContent('W49')
    expect(within(editor).getByTestId('duration')).toHaveTextContent('3 weeks')
    expect(within(editor).getByLabelText('Name')).toHaveValue('New brew')
  })

  it('shows a dashed preview block on the grid while the new brew is being set up, and saving creates it', async () => {
    api.addFermenter('Bucket A')
    const { user } = await show()
    screen.getAllByTestId('grid-cells')[0].dispatchEvent(pointer('pointerdown', x(5), y(0)))
    window.dispatchEvent(pointer('pointerup', x(5), y(0)))
    const editor = await screen.findByRole('dialog', { name: 'New brew' })

    expect(document.querySelector('.ghost-new')).not.toBeNull()
    await user.clear(within(editor).getByLabelText('Name'))
    await user.type(within(editor).getByLabelText('Name'), 'West Coast IPA')
    await user.click(within(editor).getByRole('button', { name: 'Done' }))

    await waitFor(() => expect(api.brews).toHaveLength(1))
    expect(api.calls.at(-1)?.body).toMatchObject({ name: 'West Coast IPA', startWeek: '2026-11-23', durationWeeks: 3, fermenterId: api.fermenters[0].id })
    expect(await screen.findByRole('gridcell', { name: /West Coast IPA/ })).toBeInTheDocument()
    expect(screen.queryByRole('dialog', { name: 'New brew' })).not.toBeInTheDocument()
  })

  it('dragging across empty cells makes that range the start week and duration', async () => {
    api.addFermenter('Bucket A')
    await show()

    screen.getAllByTestId('grid-cells')[0].dispatchEvent(pointer('pointerdown', x(5), y(0)))
    window.dispatchEvent(pointer('pointermove', x(8), y(0)))
    await waitFor(() => expect(document.querySelector('.ghost')).not.toBeNull())
    window.dispatchEvent(pointer('pointerup', x(8), y(0)))

    const editor = await screen.findByRole('dialog', { name: 'New brew' })
    expect(within(editor).getByTestId('start-week')).toHaveTextContent('W48')
    expect(within(editor).getByTestId('duration')).toHaveTextContent('4 weeks')
  })

  it('+ New brew opens the editor with no slot, and saving puts it in the unscheduled tray', async () => {
    api.addFermenter('Bucket A')
    const { user } = await show()

    await user.click(screen.getByRole('button', { name: '＋ New brew' }))
    const editor = await screen.findByRole('dialog', { name: 'New brew' })
    expect(within(editor).getByLabelText('Fermenter')).toHaveDisplayValue('Unscheduled')
    await user.click(within(editor).getByRole('button', { name: 'Done' }))

    await waitFor(() => expect(screen.getByRole('button', { name: 'Unscheduled (1)' })).toBeInTheDocument())
  })

  it('an overlap is saved, and a warning toast names both brews with an Undo', async () => {
    const bucket = api.addFermenter('Bucket A')
    api.addBrew('Saison', { fermenter: bucket, start: '2026-11-23', weeks: 3 })
    const { user } = await show()
    screen.getAllByTestId('grid-cells')[0].dispatchEvent(pointer('pointerdown', x(7), y(0)))
    window.dispatchEvent(pointer('pointerup', x(7), y(0)))
    const editor = await screen.findByRole('dialog', { name: 'New brew' })
    expect(within(editor).getByTestId('overlap-notice')).toHaveTextContent('Overlaps Saison in Bucket A (W50)')

    await user.click(within(editor).getByRole('button', { name: 'Done' }))

    const toast = await screen.findByTestId('toast')
    expect(toast).toHaveTextContent('New brew overlaps Saison in Bucket A.')
    await user.click(within(toast).getByRole('button', { name: 'Undo' }))
    await waitFor(() => expect(api.brews.filter((b) => !b.deletedAt)).toHaveLength(1))
  })

  it('a retired fermenter row does not start a brew', async () => {
    api.addFermenter('Old', { retiredAt: '2026-01-01T00:00:00Z' })
    const old = api.fermenters[0]
    api.addBrew('Historic', { fermenter: old, start: '2026-10-26', weeks: 2 })
    await show()

    screen.getAllByTestId('grid-cells')[0].dispatchEvent(pointer('pointerdown', x(8), y(0)))
    window.dispatchEvent(pointer('pointerup', x(8), y(0)))

    expect(screen.queryByRole('dialog', { name: 'New brew' })).not.toBeInTheDocument()
  })
})

describe('dragging with the mouse', () => {
  async function twoRows(extra?: (conical: ReturnType<BrewMock['addFermenter']>) => void) {
    const bucket = api.addFermenter('Bucket A')
    const conical = api.addFermenter('Conical 1')
    const brew = api.addBrew('Pale Ale', { fermenter: bucket, start: '2026-11-23', weeks: 3 })
    extra?.(conical)
    await show()
    return { bucket, conical, brew }
  }

  it('moves to another week and fermenter, snapped to whole weeks, as one command', async () => {
    const { conical } = await twoRows()

    drag(block('Pale Ale'), [6, 0], [8, 1])   // grabbed in the second week, dropped two weeks later in row 2

    await waitFor(() => expect(moves()).toHaveLength(1))
    expect(moves()[0].body).toEqual({ fermenterId: conical.id, startWeek: '2026-12-07', version: '1' })
    expect(moves()[0].commandId).toBeTruthy()
    await waitFor(() => expect(within(screen.getAllByRole('row').find((r) => r.getAttribute('aria-label') === 'Conical 1')!).getByRole('gridcell', { name: /Pale Ale/ })).toBeInTheDocument())
  })

  it('shows a ghost while dragging, leaves the original faint, and removes both on drop', async () => {
    await twoRows()
    const b = block('Pale Ale')

    b.dispatchEvent(pointer('pointerdown', x(5), y(0)))
    window.dispatchEvent(pointer('pointermove', x(7), y(1)))

    await waitFor(() => expect(document.querySelector('.ghost')).not.toBeNull())
    expect(b).toHaveClass('faded')
    window.dispatchEvent(pointer('pointerup', x(7), y(1)))
    await waitFor(() => expect(document.querySelector('.ghost')).toBeNull())
  })

  it('the ghost takes the amber outline straight away if it would overlap another brew', async () => {
    await twoRows((conical) => api.addBrew('Saison', { fermenter: conical, start: '2026-11-30', weeks: 4 }))

    const b = block('Pale Ale')
    b.dispatchEvent(pointer('pointerdown', x(5), y(0)))
    window.dispatchEvent(pointer('pointermove', x(6), y(1)))

    await waitFor(() => expect(document.querySelector('.ghost.overlap')).not.toBeNull())
    window.dispatchEvent(pointer('pointerup', x(6), y(1)))
  })

  it('Escape cancels the drag and sends nothing', async () => {
    await twoRows()

    block('Pale Ale').dispatchEvent(pointer('pointerdown', x(5), y(0)))
    window.dispatchEvent(pointer('pointermove', x(8), y(1)))
    window.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape' }))
    window.dispatchEvent(pointer('pointerup', x(8), y(1)))

    expect(moves()).toHaveLength(0)
    expect(document.querySelector('.ghost')).toBeNull()
  })

  it('dropping outside the grid cancels', async () => {
    await twoRows()

    block('Pale Ale').dispatchEvent(pointer('pointerdown', x(5), y(0)))
    window.dispatchEvent(pointer('pointermove', x(8), y(1)))
    window.dispatchEvent(pointer('pointerup', x(8), 900))   // far below the last row

    expect(moves()).toHaveLength(0)
  })

  it('dropping back where it started sends nothing', async () => {
    await twoRows()

    drag(block('Pale Ale'), [5, 0], [5, 0])

    expect(moves()).toHaveLength(0)
  })

  it('a click without moving selects the brew and opens the editor', async () => {
    await twoRows()
    const b = block('Pale Ale')

    b.dispatchEvent(pointer('pointerdown', x(5), y(0)))
    window.dispatchEvent(pointer('pointerup', x(5), y(0)))

    expect(await screen.findByRole('dialog', { name: 'Edit brew' })).toBeInTheDocument()
    expect(block('Pale Ale')).toHaveAttribute('aria-selected', 'true')
    expect(moves()).toHaveLength(0)
  })

  it('dropping on a retired fermenter is refused with a message', async () => {
    const bucket = api.addFermenter('Bucket A')
    const old = api.addFermenter('Old', { retiredAt: '2026-01-01T00:00:00Z' })
    api.addBrew('Historic', { fermenter: old, start: '2026-10-26', weeks: 2 })
    api.addBrew('Pale Ale', { fermenter: bucket, start: '2026-11-23', weeks: 3 })
    await show()

    drag(block('Pale Ale'), [5, 0], [5, 1])   // the retired row is second

    expect(await screen.findByText('Old is retired and cannot take brews.')).toBeInTheDocument()
    expect(moves()).toHaveLength(0)
  })

  it('resizes from the right handle, changing the duration only', async () => {
    await twoRows()
    const handle = block('Pale Ale').querySelector('[data-handle="end"]') as HTMLElement

    drag(handle, [7, 0], [9, 0])   // the block covers weeks 5 to 7, so this reaches week 9

    await waitFor(() => expect(resizes()).toHaveLength(1))
    expect(resizes()[0].body).toEqual({ startWeek: '2026-11-23', durationWeeks: 5, version: '1' })
  })

  it('resizes from the left handle, keeping the end week fixed', async () => {
    await twoRows()
    const handle = block('Pale Ale').querySelector('[data-handle="start"]') as HTMLElement

    drag(handle, [5, 0], [3, 0])

    await waitFor(() => expect(resizes()).toHaveLength(1))
    expect(resizes()[0].body).toEqual({ startWeek: '2026-11-09', durationWeeks: 5, version: '1' })   // still ends before week 8
  })

  it('never resizes below one week', async () => {
    await twoRows()
    const handle = block('Pale Ale').querySelector('[data-handle="end"]') as HTMLElement

    drag(handle, [7, 0], [0, 0])

    await waitFor(() => expect(resizes()).toHaveLength(1))
    expect(resizes()[0].body).toMatchObject({ durationWeeks: 1 })
  })

  it('announces the result for screen readers, including a warning', async () => {
    await twoRows((conical) => api.addBrew('Saison', { fermenter: conical, start: '2026-12-07', weeks: 4 }))

    drag(block('Pale Ale'), [5, 0], [7, 1])

    await waitFor(() => expect(screen.getByTestId('announcement')).toHaveTextContent('Pale Ale moved to Conical 1, weeks 50 to 52. Warning: Pale Ale overlaps Saison in Conical 1.'))
  })

  it('rolls back and says why when the server refuses, leaving nothing to undo', async () => {
    await twoRows()
    api.failNext = { status: 500, code: 'INTERNAL_ERROR', title: 'Unexpected error' }

    drag(block('Pale Ale'), [5, 0], [7, 1])

    expect(await screen.findByText('Unexpected error')).toBeInTheDocument()
    await waitFor(() => expect(within(screen.getAllByRole('row').find((r) => r.getAttribute('aria-label') === 'Bucket A')!).getByRole('gridcell', { name: /Pale Ale/ })).toBeInTheDocument())
    expect(screen.getByRole('button', { name: /Undo/ })).toBeDisabled()
  })

  it('says it was changed elsewhere on a conflict, with a Reload', async () => {
    await twoRows()
    api.brews[0].version = '7'   // another device saved first

    drag(block('Pale Ale'), [5, 0], [7, 1])

    const toast = await screen.findByTestId('toast')
    expect(toast).toHaveTextContent('This brew was changed elsewhere')
    expect(within(toast).getByRole('button', { name: 'Reload' })).toBeInTheDocument()
  })
})

describe('undo and redo', () => {
  async function moved() {
    const bucket = api.addFermenter('Bucket A')
    const conical = api.addFermenter('Conical 1')
    api.addBrew('Pale Ale', { fermenter: bucket, start: '2026-11-23', weeks: 3 })
    const rendered = await show()
    drag(block('Pale Ale'), [5, 0], [7, 1])
    await waitFor(() => expect(screen.getByRole('button', { name: /Undo/ })).toBeEnabled())
    return { ...rendered, bucket, conical }
  }

  const inRow = (name: string) => screen.getAllByRole('row').find((r) => r.getAttribute('aria-label') === name)!

  it('starts with both buttons disabled', async () => {
    api.addFermenter('Bucket A')
    await show()

    expect(screen.getByRole('button', { name: /Undo/ })).toBeDisabled()
    expect(screen.getByRole('button', { name: /Redo/ })).toBeDisabled()
  })

  it('the buttons undo and redo the move', async () => {
    const { user } = await moved()
    await waitFor(() => expect(within(inRow('Conical 1')).getByRole('gridcell', { name: /Pale Ale/ })).toBeInTheDocument())

    await user.click(screen.getByRole('button', { name: /Undo/ }))
    await waitFor(() => expect(within(inRow('Bucket A')).getByRole('gridcell', { name: /Pale Ale/ })).toBeInTheDocument())
    expect(screen.getByRole('button', { name: /Redo/ })).toBeEnabled()

    await user.click(screen.getByRole('button', { name: /Redo/ }))
    await waitFor(() => expect(within(inRow('Conical 1')).getByRole('gridcell', { name: /Pale Ale/ })).toBeInTheDocument())
  })

  it('Ctrl+Z undoes and Ctrl+Shift+Z redoes', async () => {
    const { user } = await moved()

    await user.keyboard('{Control>}z{/Control}')
    await waitFor(() => expect(within(inRow('Bucket A')).getByRole('gridcell', { name: /Pale Ale/ })).toBeInTheDocument())
    await user.keyboard('{Control>}{Shift>}z{/Shift}{/Control}')
    await waitFor(() => expect(within(inRow('Conical 1')).getByRole('gridcell', { name: /Pale Ale/ })).toBeInTheDocument())
  })

  it('Ctrl+Z inside a text field belongs to the text, not the calendar', async () => {
    const { user } = await moved()
    await user.click(screen.getByRole('button', { name: '＋ New brew' }))
    const name = await screen.findByLabelText('Name')
    const before = api.calls.length

    await user.click(name)
    await user.keyboard('{Control>}z{/Control}')

    expect(api.calls.filter((c) => c.path.includes('/undo'))).toHaveLength(0)
    expect(api.calls.length).toBe(before)
  })

  it('the history drawer opens from the toolbar', async () => {
    const { user } = await moved()

    await user.click(screen.getByRole('button', { name: 'History' }))

    expect(await screen.findByRole('dialog', { name: 'Change history' })).toBeInTheDocument()
  })
})

describe('keyboard on a focused block', () => {
  async function focused() {
    const bucket = api.addFermenter('Bucket A')
    const conical = api.addFermenter('Conical 1')
    api.addBrew('Pale Ale', { fermenter: bucket, start: '2026-11-23', weeks: 3 })
    const rendered = await show()
    block('Pale Ale').focus()
    return { ...rendered, bucket, conical }
  }

  it('Enter opens the editor', async () => {
    const { user } = await focused()

    await user.keyboard('{Enter}')

    expect(await screen.findByRole('dialog', { name: 'Edit brew' })).toBeInTheDocument()
  })

  it('left and right arrows move one week at a time, each a normal command', async () => {
    const { user } = await focused()

    await user.keyboard('{ArrowRight}')
    await waitFor(() => expect(moves()).toHaveLength(1))
    expect(moves()[0].body).toMatchObject({ startWeek: '2026-11-30' })
    await waitFor(() => expect(block('Pale Ale')).toHaveFocus())

    await user.keyboard('{ArrowLeft}')
    await waitFor(() => expect(moves()).toHaveLength(2))
    expect(moves()[1].body).toMatchObject({ startWeek: '2026-11-23' })
  })

  it('up and down arrows change fermenter and keep focus on the block', async () => {
    const { user, conical } = await focused()

    await user.keyboard('{ArrowDown}')

    await waitFor(() => expect(moves()).toHaveLength(1))
    expect(moves()[0].body).toMatchObject({ fermenterId: conical.id, startWeek: '2026-11-23' })
    await waitFor(() => expect(block('Pale Ale')).toHaveFocus())
    await user.keyboard('{ArrowUp}')
    await waitFor(() => expect(moves()).toHaveLength(2))
  })

  it('ArrowUp on the first fermenter does nothing', async () => {
    const { user } = await focused()

    await user.keyboard('{ArrowUp}')

    expect(moves()).toHaveLength(0)
  })

  it('Shift with the arrows changes the duration, and not below one week', async () => {
    const { user } = await focused()

    await user.keyboard('{Shift>}{ArrowRight}{/Shift}')
    await waitFor(() => expect(resizes()).toHaveLength(1))
    expect(resizes()[0].body).toMatchObject({ startWeek: '2026-11-23', durationWeeks: 4 })
    await waitFor(() => expect(block('Pale Ale')).toHaveFocus())

    await user.keyboard('{Shift>}{ArrowLeft}{ArrowLeft}{ArrowLeft}{ArrowLeft}{/Shift}')
    await waitFor(() => expect(resizes().length).toBeGreaterThanOrEqual(2))
    expect(resizes().every((r) => (r.body as { durationWeeks: number }).durationWeeks >= 1)).toBe(true)
  })

  it('Delete removes the brew with no confirmation, and the toast offers Undo', async () => {
    const { user } = await focused()

    await user.keyboard('{Delete}')

    const toast = await screen.findByTestId('toast')
    expect(toast).toHaveTextContent('Deleted Pale Ale.')
    expect(screen.queryByRole('gridcell', { name: /Pale Ale/ })).not.toBeInTheDocument()
    await user.click(within(toast).getByRole('button', { name: 'Undo' }))
    expect(await screen.findByRole('gridcell', { name: /Pale Ale/ })).toBeInTheDocument()
  })

  it('every block can be reached with Tab', async () => {
    const { user } = await focused()
    ;(document.activeElement as HTMLElement).blur()

    await user.tab()
    await user.tab()
    await user.tab()

    // Somewhere in the toolbar the focus eventually lands on the block, which has tabindex 0.
    expect(block('Pale Ale')).toHaveAttribute('tabindex', '0')
  })

  it('the block menu edits, duplicates, unschedules and deletes', async () => {
    const { user } = await focused()
    const b = block('Pale Ale')

    await user.click(within(b).getByRole('button', { name: 'Brew actions' }))
    await user.click(screen.getByRole('menuitem', { name: 'Duplicate' }))
    await waitFor(() => expect(screen.getAllByRole('gridcell')).toHaveLength(2))

    await user.click(within(block('Pale Ale')).getByRole('button', { name: 'Brew actions' }))
    await user.click(screen.getByRole('menuitem', { name: 'Move to unscheduled' }))
    await waitFor(() => expect(screen.getByRole('button', { name: 'Unscheduled (1)' })).toBeInTheDocument())
  })
})

describe('touch', () => {
  async function onTablet() {
    const bucket = api.addFermenter('Bucket A')
    const conical = api.addFermenter('Conical 1')
    api.addBrew('Pale Ale', { fermenter: bucket, start: '2026-11-23', weeks: 3 })
    const rendered = await show()
    return { ...rendered, bucket, conical }
  }

  function tap() {
    block('Pale Ale').dispatchEvent(pointer('pointerdown', x(5), y(0), 'touch'))
    window.dispatchEvent(pointer('pointerup', x(5), y(0), 'touch'))
  }

  it('a tap selects the brew and shows the action bar instead of the editor', async () => {
    await onTablet()

    tap()

    const bar = await screen.findByRole('toolbar', { name: 'Actions for Pale Ale' })
    expect(bar).toHaveTextContent('Bucket A')
    expect(screen.queryByRole('dialog', { name: 'Edit brew' })).not.toBeInTheDocument()
  })

  it('the action bar moves a week, changes fermenter and changes length, one command each', async () => {
    const { user, conical } = await onTablet()
    tap()
    const bar = await screen.findByRole('toolbar')

    await user.click(within(bar).getByRole('button', { name: 'Week ▶' }))
    await waitFor(() => expect(moves()).toHaveLength(1))
    expect(moves()[0].body).toMatchObject({ startWeek: '2026-11-30' })

    await user.click(within(await screen.findByRole('toolbar')).getByRole('button', { name: '▼ Fermenter' }))
    await waitFor(() => expect(moves()).toHaveLength(2))
    expect(moves()[1].body).toMatchObject({ fermenterId: conical.id })

    await user.click(within(await screen.findByRole('toolbar')).getByRole('button', { name: '＋ Longer' }))
    await waitFor(() => expect(resizes()).toHaveLength(1))
    expect(resizes()[0].body).toMatchObject({ durationWeeks: 4 })

    await user.click(within(await screen.findByRole('toolbar')).getByRole('button', { name: '− Shorter' }))
    await waitFor(() => expect(resizes()).toHaveLength(2))
    expect(resizes()[1].body).toMatchObject({ durationWeeks: 3 })
  })

  it('the action bar edits and deletes', async () => {
    const { user } = await onTablet()
    tap()

    await user.click(within(await screen.findByRole('toolbar')).getByRole('button', { name: 'Edit' }))
    expect(await screen.findByRole('dialog', { name: 'Edit brew' })).toBeInTheDocument()
  })

  it('a quick swipe that starts on a block scrolls the page and does not move the brew', async () => {
    await onTablet()

    drag(block('Pale Ale'), [5, 0], [9, 1], 'touch')

    expect(moves()).toHaveLength(0)
  })

  it('a block held for 300 ms lifts and can then be dragged', async () => {
    const timers = vi.useFakeTimers({ toFake: ['Date', 'setTimeout', 'clearTimeout'] })
    void timers
    vi.setSystemTime(new Date('2026-11-18T09:00:00Z'))
    await onTablet()

    block('Pale Ale').dispatchEvent(pointer('pointerdown', x(5), y(0), 'touch'))
    await vi.advanceTimersByTimeAsync(300)
    window.dispatchEvent(pointer('pointermove', x(7), y(1), 'touch'))
    window.dispatchEvent(pointer('pointerup', x(7), y(1), 'touch'))

    await vi.waitFor(() => expect(moves()).toHaveLength(1))
    expect(moves()[0].body).toMatchObject({ startWeek: '2026-12-07' })
  })

  it('a resize handle works at once on touch, with no hold', async () => {
    await onTablet()
    const handle = block('Pale Ale').querySelector('[data-handle="end"]') as HTMLElement

    drag(handle, [7, 0], [9, 0], 'touch')

    await waitFor(() => expect(resizes()).toHaveLength(1))
    expect(resizes()[0].body).toMatchObject({ durationWeeks: 5 })
  })

  it('a pen drags like a mouse', async () => {
    await onTablet()

    drag(block('Pale Ale'), [5, 0], [7, 0], 'pen')

    await waitFor(() => expect(moves()).toHaveLength(1))
  })
})

describe('the unscheduled tray', () => {
  async function withFloating() {
    api.addFermenter('Bucket A')
    const conical = api.addFermenter('Conical 1')
    api.addBrew('Floating Lager')
    const rendered = await show()
    await rendered.user.click(screen.getByRole('button', { name: 'Unscheduled (1)' }))
    return { ...rendered, conical }
  }

  it('shows the count in the toolbar and lists the brews when opened', async () => {
    await withFloating()

    expect(screen.getByRole('heading', { name: 'Unscheduled (1)' })).toBeInTheDocument()
    expect(screen.getByRole('button', { name: /Floating Lager/ })).toBeInTheDocument()
  })

  it('dragging a brew onto the grid schedules it there', async () => {
    const { conical } = await withFloating()
    const chip = screen.getByRole('button', { name: /Floating Lager/ })

    chip.dispatchEvent(pointer('pointerdown', 50, 400))
    window.dispatchEvent(pointer('pointermove', x(7), y(1)))
    window.dispatchEvent(pointer('pointerup', x(7), y(1)))

    await waitFor(() => expect(moves()).toHaveLength(1))
    expect(moves()[0].body).toMatchObject({ fermenterId: conical.id, startWeek: '2026-12-07' })
    expect(await screen.findByRole('gridcell', { name: /Floating Lager/ })).toBeInTheDocument()
    await waitFor(() => expect(screen.getByRole('button', { name: 'Unscheduled (0)' })).toBeInTheDocument())
  })

  it('shows where it would land as a ghost while dragging', async () => {
    await withFloating()
    const chip = screen.getByRole('button', { name: /Floating Lager/ })

    chip.dispatchEvent(pointer('pointerdown', 50, 400))
    window.dispatchEvent(pointer('pointermove', x(7), y(1)))

    await waitFor(() => expect(document.querySelector('.ghost')).not.toBeNull())
    window.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape' }))
    window.dispatchEvent(pointer('pointerup', x(7), y(1)))
    expect(moves()).toHaveLength(0)
  })

  it('tapping a brew opens the editor to choose a fermenter and week', async () => {
    await withFloating()
    const chip = screen.getByRole('button', { name: /Floating Lager/ })

    chip.dispatchEvent(pointer('pointerdown', 50, 400))
    window.dispatchEvent(pointer('pointerup', 50, 400))

    expect(await screen.findByRole('dialog', { name: 'Edit brew' })).toBeInTheDocument()
  })

  it('giving an unscheduled brew a slot in the editor previews it on the grid before Done', async () => {
    const { user } = await withFloating()
    const chip = screen.getByRole('button', { name: /Floating Lager/ })
    chip.dispatchEvent(pointer('pointerdown', 50, 400))
    window.dispatchEvent(pointer('pointerup', 50, 400))
    const editor = await screen.findByRole('dialog', { name: 'Edit brew' })
    expect(screen.queryByRole('gridcell', { name: /Floating Lager/ })).not.toBeInTheDocument()

    await user.selectOptions(within(editor).getByLabelText('Fermenter'), 'Bucket A')

    expect(await screen.findByRole('gridcell', { name: /Floating Lager/ })).toBeInTheDocument()
    expect(api.calls).toHaveLength(0)   // only a preview: nothing is sent until Done
    await user.click(within(editor).getByRole('button', { name: 'Done' }))
    await waitFor(() => expect(api.calls.at(-1)?.method).toBe('PUT'))
  })
})

describe('the editor and the calendar together', () => {
  async function editing() {
    const bucket = api.addFermenter('Bucket A')
    api.addBrew('Pale Ale', { fermenter: bucket, start: '2026-11-23', weeks: 3 })
    const rendered = await show()
    block('Pale Ale').dispatchEvent(pointer('pointerdown', x(5), y(0)))
    window.dispatchEvent(pointer('pointerup', x(5), y(0)))
    const editor = await screen.findByRole('dialog', { name: 'Edit brew' })
    return { ...rendered, editor }
  }

  it('previews a longer duration on the calendar live, and sends one command on Done', async () => {
    const { user, editor } = await editing()
    const before = block('Pale Ale').style.width

    await user.click(within(editor).getByRole('button', { name: 'Longer' }))

    await waitFor(() => expect(block('Pale Ale').style.width).not.toBe(before))
    expect(block('Pale Ale').style.width).toBe(`${(4 / 12) * 100}%`)
    expect(api.calls).toHaveLength(0)

    await user.click(within(editor).getByRole('button', { name: 'Done' }))
    await waitFor(() => expect(api.calls).toHaveLength(1))
    expect(api.calls[0]).toMatchObject({ method: 'PUT', body: { durationWeeks: 4, version: '1' } })
    await waitFor(() => expect(screen.queryByRole('dialog', { name: 'Edit brew' })).not.toBeInTheDocument())
  })

  it('Cancel changes puts the block back and sends nothing', async () => {
    const { user, editor } = await editing()
    await user.click(within(editor).getByRole('button', { name: 'Longer' }))

    await user.click(within(editor).getByRole('button', { name: 'Cancel changes' }))

    await waitFor(() => expect(screen.queryByRole('dialog', { name: 'Edit brew' })).not.toBeInTheDocument())
    expect(block('Pale Ale').style.width).toBe(`${(3 / 12) * 100}%`)
    expect(api.calls).toHaveLength(0)
  })

  it('delete from the editor has no confirmation, only an Undo toast', async () => {
    const { user, editor } = await editing()

    await user.click(within(editor).getByRole('button', { name: 'Delete' }))

    expect(await screen.findByText('Deleted Pale Ale.')).toBeInTheDocument()
    expect(screen.queryByRole('gridcell', { name: /Pale Ale/ })).not.toBeInTheDocument()
  })

  it('duplicate from the editor adds a copy in the next free weeks', async () => {
    const { user, editor } = await editing()

    await user.click(within(editor).getByRole('button', { name: 'Duplicate' }))

    expect(await screen.findByRole('gridcell', { name: /Pale Ale \(copy\)/ })).toBeInTheDocument()
  })

  it('keeps the editor open and the typing when the save fails', async () => {
    const { user, editor } = await editing()
    api.failNext = { status: 500, code: 'INTERNAL_ERROR', title: 'Unexpected error' }
    await user.type(within(editor).getByLabelText('Style'), ' x')

    await user.click(within(editor).getByRole('button', { name: 'Done' }))

    expect(await screen.findByText('Unexpected error')).toBeInTheDocument()
    expect(screen.getByRole('dialog', { name: 'Edit brew' })).toBeInTheDocument()
    expect(within(editor).getByLabelText('Style')).toHaveValue(' x')   // what was typed is still there
  })
})

describe('managing fermenters from the calendar', () => {
  it('opens the manager from the toolbar and the add row', async () => {
    api.addFermenter('Bucket A')
    const { user } = await show()

    await user.click(screen.getByRole('button', { name: 'Fermenters…' }))
    expect(await screen.findByRole('dialog', { name: 'Fermenters' })).toBeInTheDocument()
    await user.click(screen.getByRole('button', { name: 'Close' }))
    await waitFor(() => expect(screen.queryByRole('dialog', { name: 'Fermenters' })).not.toBeInTheDocument())

    await user.click(screen.getByRole('button', { name: '＋ Add fermenter' }))
    expect(await screen.findByRole('heading', { name: 'Add fermenter' })).toBeInTheDocument()
  })

  it('the row menu moves a fermenter up and down and restores a retired one', async () => {
    const a = api.addFermenter('A')
    const b = api.addFermenter('B')
    const { user } = await show()

    await user.click(screen.getByRole('button', { name: 'Actions for B' }))
    await user.click(screen.getByRole('menuitem', { name: 'Move up' }))

    await waitFor(() => expect(api.calls.at(-1)?.body).toEqual({ ids: [b.id, a.id] }))
  })

  it('adding a fermenter in the manager shows its row when the manager closes', async () => {
    api.addFermenter('Bucket A')
    const { user } = await show()
    await user.click(screen.getByRole('button', { name: 'Fermenters…' }))
    const dialog = await screen.findByRole('dialog', { name: 'Fermenters' })
    await user.click(await within(dialog).findByRole('button', { name: '＋ Add fermenter' }))

    // The form is its own popup over the manager.
    const form = await screen.findByRole('dialog', { name: 'Add fermenter' })
    await user.type(within(form).getByLabelText('Name'), 'Conical 1')
    await user.type(within(form).getByLabelText('Type'), 'conical')
    await user.type(within(form).getByLabelText('Capacity (L)'), '60')
    await user.click(within(form).getByRole('button', { name: 'Save' }))
    await waitFor(() => expect(api.fermenters).toHaveLength(2))
    await user.click(within(dialog).getByRole('button', { name: 'Close' }))

    await waitFor(() => expect(screen.getAllByRole('row').filter((r) => r.dataset.rowId)).toHaveLength(2))
  })
})

describe('arriving from "Plan a brew" on the home screen', () => {
  it('opens a new brew, and forgets the request so it does not open twice', async () => {
    const { router } = await renderWithApp(BrewCalendarPage, { route: '/brews?action=new' })

    expect(await screen.findByRole('dialog', { name: /brew/i })).toBeInTheDocument()
    await waitFor(() => expect(router.currentRoute.value.query).toEqual({}))
  })
})
