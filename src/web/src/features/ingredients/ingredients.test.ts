import { screen, waitFor, within } from '@testing-library/vue'
import userEvent from '@testing-library/user-event'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import { loadSettings, mockApi, renderWithApp } from '../../test/helpers'
import { batchOverride, mockIngredientApi, type IngredientMock } from '../../test/ingredientMock'
import IngredientsPage from './IngredientsPage.vue'
import type { ReportRow } from './ingredientsApi'
import {
  amountSortValue, formatTotal, formatTotals, grandTotals, OTHER_COLOUR, OTHER_LABEL, PIE_COLOURS, pieOption, pieSlices, sliceText, sortRows,
} from './ingredientsFormat'
import * as renderer from './chartRenderer'

// There is no canvas in the test browser, so the renderer is a stand-in that records what it was asked to draw.
vi.mock('./chartRenderer', () => ({ mountPie: vi.fn(async () => ({ update: vi.fn(), dispose: vi.fn() })) }))

let api: IngredientMock

function row(name: string, batches: number, totals: { unit: string; amount: number }[]): ReportRow {
  return { ref: `k:${name.toLowerCase()}`, name, assigned: false, batches, totals, variants: [name] }
}

/** Two years of brewing: the same hop written two ways, a malt in kilograms' worth of grams, yeast in packs, and salts. */
function seed(): void {
  const a = api.addBatch({ id: 'a', batchNo: 154, name: 'Hazy One', brewDate: '2026-02-05', styleName: 'Hazy IPA' })
  const b = api.addBatch({ id: 'b', batchNo: 157, name: 'Stout Two', brewDate: '2026-05-10', styleName: 'Imperial Stout' })
  const c = api.addBatch({ id: 'c', batchNo: 120, name: 'Old Pale', brewDate: '2025-11-20', styleName: 'Hazy IPA' })
  api.addBatch({ id: 'p', batchNo: 160, name: 'Planned', status: 'Planning', brewDate: '2026-06-01', styleName: 'Lager' })
  api.addLine(a.id, 'hop', 'Fuggle', 40)
  api.addLine(b.id, 'hop', 'Fuggles', 60)
  api.addLine(b.id, 'hop', 'Citra (US)', 30)
  api.addLine(c.id, 'hop', 'Citra', 100)
  api.addLine('p', 'hop', 'Cascade', 999)
  api.addLine(a.id, 'malt', 'Pale Ale Malt', 5000)
  api.addLine(b.id, 'malt', 'Pale Ale Malt', 4000)
  api.addLine(a.id, 'yeast', 'US-05', 1, 'pkg')
  api.addLine(a.id, 'adjunct', 'Gypsum', 3)
}

beforeEach(() => {
  vi.mocked(renderer.mountPie).mockClear()
  mockApi()
  api = mockIngredientApi()
})

async function showPage() {
  const rendered = await renderWithApp(IngredientsPage, { route: '/ingredients' })
  await screen.findByRole('heading', { name: 'Ingredient Usage' })
  await waitFor(() => expect(screen.queryByText('Loading…')).not.toBeInTheDocument())
  return { ...rendered, user: userEvent.setup() }
}

const table = () => screen.getByRole('table')
const writes = () => api.calls.filter((c) => c.method !== 'GET')

describe('formatting a total (D6)', () => {
  it('shows grams as kilograms and ounces as pounds, and keeps units that cannot be converted', () => {
    expect(formatTotal({ unit: 'g', amount: 2500 }, 'metric')).toBe('2.5 kg')
    expect(formatTotal({ unit: 'g', amount: 250 }, 'metric')).toBe('250 g')
    expect(formatTotal({ unit: 'g', amount: 2500 }, 'imperial')).toBe('5.51 lb')
    expect(formatTotal({ unit: 'g', amount: 100 }, 'imperial')).toBe('3.5 oz')
    expect(formatTotal({ unit: 'ml', amount: 500 }, 'metric')).toBe('500 ml')
    expect(formatTotal({ unit: 'ml', amount: 2000 }, 'metric')).toBe('2 L')
    expect(formatTotal({ unit: 'ml', amount: 100 }, 'imperial')).toBe('3.4 fl oz')
    expect(formatTotal({ unit: 'pkg', amount: 3 }, 'imperial')).toBe('3 pkg')
    expect(formatTotal({ unit: 'items', amount: 2 }, 'metric')).toBe('2 items')
  })

  it('joins the units of a row and shows a dash when there are none', () => {
    expect(formatTotals([{ unit: 'g', amount: 200 }, { unit: 'items', amount: 2 }], 'metric')).toBe('200 g + 2 items')
    expect(formatTotals([], 'metric')).toBe('—')
  })
})

describe('sorting and totalling the table', () => {
  const rows = [row('Citra', 3, [{ unit: 'g', amount: 130 }]), row('Amarillo', 3, [{ unit: 'g', amount: 40 }]), row('Mosaic', 1, [{ unit: 'g', amount: 500 }])]

  it('sorts by name, by batches and by amount, either way, with ties in name order', () => {
    expect(sortRows(rows, 'name', 'asc').map((r) => r.name)).toEqual(['Amarillo', 'Citra', 'Mosaic'])
    expect(sortRows(rows, 'name', 'desc').map((r) => r.name)).toEqual(['Mosaic', 'Citra', 'Amarillo'])
    expect(sortRows(rows, 'batches', 'desc').map((r) => r.name)).toEqual(['Amarillo', 'Citra', 'Mosaic'])   // 3, 3, then 1, and the tie in name order
    expect(sortRows(rows, 'amount', 'desc').map((r) => r.name)).toEqual(['Mosaic', 'Citra', 'Amarillo'])
    expect(sortRows(rows, 'amount', 'asc').map((r) => r.name)).toEqual(['Amarillo', 'Citra', 'Mosaic'])
    expect(amountSortValue(rows[0])).toBe(130)
  })

  it('does not change the rows it is given', () => {
    const before = rows.map((r) => r.name)
    sortRows(rows, 'amount', 'desc')
    expect(rows.map((r) => r.name)).toEqual(before)
  })

  it('totals each unit across the rows', () => {
    expect(grandTotals([...rows, row('Lactose', 1, [{ unit: 'items', amount: 2 }])])).toEqual([{ unit: 'g', amount: 670 }, { unit: 'items', amount: 2 }])
    expect(grandTotals([])).toEqual([])
  })
})

describe('turning chart data into a chart (D7)', () => {
  const data = [
    { name: 'Citra', value: 500 }, { name: 'Mosaic', value: 300 }, { name: 'Amarillo', value: 150 },
    { name: 'Saaz', value: 20 }, { name: 'Fuggle', value: 20 }, { name: 'Zero', value: 0 },
  ]

  it('keeps the large slices, gathers the small ones under Other and drops empty ones', () => {
    const slices = pieSlices(data)

    expect(slices.map((s) => s.name)).toEqual(['Citra', 'Mosaic', 'Amarillo', OTHER_LABEL])
    expect(slices.at(-1)).toMatchObject({ value: 40, other: true })
    expect(slices.reduce((sum, s) => sum + s.share, 0)).toBeCloseTo(1)
    expect(slices[0].share).toBeCloseTo(500 / 990)
  })

  it('limits the number of wedges, counting Other', () => {
    const many = Array.from({ length: 12 }, (_, i) => ({ name: `Hop ${i}`, value: 100 - i }))

    const slices = pieSlices(many, { maxSlices: 5 })

    expect(slices).toHaveLength(5)
    expect(slices.at(-1)).toMatchObject({ name: OTHER_LABEL, other: true })
    expect(slices.slice(0, 4).map((s) => s.name)).toEqual(['Hop 0', 'Hop 1', 'Hop 2', 'Hop 3'])
  })

  it('does not make an Other out of a single leftover, and has nothing to draw for no data', () => {
    expect(pieSlices([{ name: 'A', value: 97 }, { name: 'B', value: 3 }]).map((s) => s.name)).toEqual(['A', 'B'])
    expect(pieSlices([{ name: 'A', value: 99 }, { name: 'B', value: 1 }]).map((s) => s.name)).toEqual(['A', 'B'])
    expect(pieSlices([])).toEqual([])
    expect(pieSlices([{ name: 'A', value: 0 }])).toEqual([])
  })

  it('builds one coloured wedge per slice with Other in grey, and a tooltip and legend text in the chosen unit', () => {
    const slices = pieSlices(data)
    const format = (v: number) => formatTotal({ unit: 'g', amount: v }, 'metric')

    const option = pieOption(slices, format, { text: '#111', surface: '#fff' })

    const wedges = option.series[0].data
    expect(wedges.map((w) => w.name)).toEqual(['Citra', 'Mosaic', 'Amarillo', 'Other'])
    expect(wedges.map((w) => w.itemStyle.color)).toEqual([PIE_COLOURS[0], PIE_COLOURS[1], PIE_COLOURS[2], OTHER_COLOUR])
    expect(wedges.map((w) => w.value)).toEqual([500, 300, 150, 40])
    expect(option.tooltip.formatter({ dataIndex: 0 })).toBe('Citra, 500 g, 51%')
    expect(option.tooltip.formatter({ dataIndex: 99 })).toBe('')
    expect(option.series[0].label.formatter).toBe('{b}\n{d}%')
    expect(option.series[0].itemStyle.borderColor).toBe('#fff')
    expect(sliceText(slices[3], format)).toBe('Other, 40 g, 4%')
  })

  it('follows the unit choice', () => {
    const slices = pieSlices([{ name: 'Citra', value: 2500 }])

    const option = pieOption(slices, (v) => formatTotal({ unit: 'g', amount: v }, 'imperial'), { text: '#111', surface: '#fff' })

    expect(option.tooltip.formatter({ dataIndex: 0 })).toBe('Citra, 5.51 lb, 100%')
  })

  it('reuses the palette after its last colour', () => {
    const slices = pieSlices(Array.from({ length: 20 }, (_, i) => ({ name: `Hop ${i}`, value: 10 })), { maxSlices: 20, minShare: 0 })

    const colours = pieOption(slices, String, { text: '#111', surface: '#fff' }).series[0].data.map((w) => w.itemStyle.color)

    expect(colours[PIE_COLOURS.length]).toBe(PIE_COLOURS[0])
  })
})

describe('the yearly and overall tables', () => {
  it('shows the overall view first, counting only batches from Brewing onwards', async () => {
    seed()

    await showPage()
    await userEvent.setup().click(screen.getByRole('button', { name: 'Hops' }))

    await waitFor(() => expect(within(table()).getByText('Citra')).toBeInTheDocument())
    expect(screen.getByText(/3 batches in all years, from Brewing onwards/)).toBeInTheDocument()
    expect(within(table()).queryByText('Cascade')).not.toBeInTheDocument()   // only in the Planning batch
    const citra = within(table()).getByText('Citra').closest('tr')!
    expect(within(citra).getByText('130 g')).toBeInTheDocument()   // 30 g from "Citra (US)" and 100 g from "Citra"
    expect(within(citra).getByText('2')).toBeInTheDocument()
  })

  it('shows one year when it is chosen and asks the server for that year', async () => {
    seed()
    const { user } = await showPage()
    await user.click(screen.getByRole('button', { name: 'Hops' }))

    await user.selectOptions(screen.getByLabelText('Year'), '2026')

    await waitFor(() => expect(screen.getByText(/2 batches in 2026/)).toBeInTheDocument())
    expect(within(table()).getByText('Citra (US)')).toBeInTheDocument()   // 2026 only has the spelling with the note
    expect(api.calls.some((c) => c.path === '/api/ingredients/report' && c.query.year === '2026')).toBe(true)
    expect(api.calls.some((c) => c.path === '/api/ingredients/charts' && c.query.year === '2026')).toBe(true)
    expect(screen.getByRole('option', { name: '2025' })).toBeInTheDocument()
    expect(within(table()).getByText('Citra (US)').closest('tr')).toHaveTextContent('30 g')
  })

  it('lists the years that have a batch, newest first, with all years first', async () => {
    seed()

    await showPage()

    await waitFor(() => expect(screen.getAllByRole('option').map((o) => o.textContent)).toEqual(['All years', '2026', '2025']))
  })

  it('says so when a category has nothing in the period, and when nothing has been brewed at all', async () => {
    api.addBatch({ id: 'x', brewDate: '2026-02-05' })
    const first = await showPage()
    await first.user.click(screen.getByRole('button', { name: 'Yeast' }))
    expect(await screen.findByText(/No yeast in all years/)).toBeInTheDocument()
    first.unmount()

    api.batches = []
    await showPage()
    expect(await screen.findByRole('heading', { name: 'Nothing brewed yet' })).toBeInTheDocument()
    expect(screen.queryByRole('table')).not.toBeInTheDocument()
  })

  it('sorts by the column that is clicked and reverses on a second click, and says which way', async () => {
    seed()
    const { user } = await showPage()
    await user.click(screen.getByRole('button', { name: 'Hops' }))
    await screen.findByText('Citra')
    expect(screen.getByRole('columnheader', { name: /Name/ })).toHaveAttribute('aria-sort', 'ascending')

    await user.click(screen.getByRole('button', { name: /^Total/ }))
    expect(screen.getByRole('columnheader', { name: /Total/ })).toHaveAttribute('aria-sort', 'descending')
    const rows = within(table()).getAllByRole('row').slice(1)
    expect(within(rows[0]).getByText('Citra')).toBeInTheDocument()   // 130 g is the most

    await user.click(screen.getByRole('button', { name: /^Total/ }))
    expect(screen.getByRole('columnheader', { name: /Total/ })).toHaveAttribute('aria-sort', 'ascending')
    expect(within(within(table()).getAllByRole('row').slice(1)[0]).getByText('Fuggle')).toBeInTheDocument()   // 40 g is the smallest
  })

  it('shows a total row across the category', async () => {
    seed()
    const { user } = await showPage()
    await user.click(screen.getByRole('button', { name: 'Hops' }))

    await screen.findByText('Citra')

    expect(within(table()).getByText('All hops').closest('tr')).toHaveTextContent('230 g')
  })

  it('counts styles in batches and has no weight column', async () => {
    seed()
    const { user } = await showPage()

    await user.click(screen.getByRole('button', { name: 'Styles' }))

    const hazy = (await within(table()).findByText('Hazy IPA')).closest('tr')!
    expect(within(hazy).getByText('2')).toBeInTheDocument()
    expect(screen.queryByRole('columnheader', { name: /Total/ })).not.toBeInTheDocument()
    expect(within(table()).queryByText('Lager')).not.toBeInTheDocument()   // the Planning batch
  })

  it('shows imperial units when the setting says so', async () => {
    seed()
    mockApi({ 'units.system': 'imperial' })
    const { user } = await showPage()
    await loadSettings()

    await user.click(screen.getByRole('button', { name: 'Malts' }))

    const malt = (await within(table()).findByText('Pale Ale Malt')).closest('tr')!
    expect(within(malt).getByText('19.84 lb')).toBeInTheDocument()   // 9 kg
  })

  it('shows metric kilograms by default', async () => {
    seed()
    await showPage()

    const malt = (await within(table()).findByText('Pale Ale Malt')).closest('tr')!

    expect(within(malt).getByText('9 kg')).toBeInTheDocument()
  })
})

describe('tracing a total to its batch lines', () => {
  it('opens the lines behind a row, with each batch, its date and the amount it used, and closes again', async () => {
    seed()
    const { user } = await showPage()
    await user.click(screen.getByRole('button', { name: 'Hops' }))
    await screen.findByText('Citra')

    await user.click(screen.getByRole('row', { name: /^Citra/ }))

    const list = await screen.findByRole('list', { name: 'Batch lines for Citra' })
    const items = within(list).getAllByRole('listitem')
    expect(items).toHaveLength(2)
    expect(items[0]).toHaveTextContent('#157 Stout Two')
    expect(items[0]).toHaveTextContent('as “Citra (US)”')
    expect(items[0]).toHaveTextContent('30 g')
    expect(items[1]).toHaveTextContent('#120 Old Pale')
    expect(items[1]).toHaveTextContent('100 g')
    expect(items[1]).not.toHaveTextContent('as “')
    expect(screen.getByRole('row', { name: /^Citra/ })).toHaveAttribute('aria-expanded', 'true')
    expect(screen.queryByRole('button', { name: 'Batches for Citra' })).not.toBeInTheDocument()

    await user.click(screen.getByRole('button', { name: 'Hide batches for Citra' }))
    expect(screen.queryByRole('list', { name: 'Batch lines for Citra' })).not.toBeInTheDocument()

    await user.click(screen.getByRole('row', { name: /^Citra/ }))
    await screen.findByRole('list', { name: 'Batch lines for Citra' })
    await user.click(screen.getByRole('row', { name: /^Citra/ }))
    expect(screen.queryByRole('list', { name: 'Batch lines for Citra' })).not.toBeInTheDocument()
  })

  it('marks a batch whose date or style you changed, and one that Brewfather has since changed', async () => {
    seed()
    api.overrides = [batchOverride('b', 'brewDate', '2026-05-10'), batchOverride('c', 'styleName', 'Juicy IPA', 'New England IPA')]
    const { user } = await showPage()
    await user.click(screen.getByRole('button', { name: 'Hops' }))
    await screen.findByText('Citra')

    await user.click(screen.getByRole('row', { name: /^Citra/ }))

    const items = within(await screen.findByRole('list', { name: 'Batch lines for Citra' })).getAllByRole('listitem')
    expect(items[0]).toHaveTextContent('date edited')
    expect(items[1]).toHaveTextContent('style edited')
    expect(items[1]).toHaveTextContent('changed in Brewfather')
    expect(screen.getByText(/1 batch date or style has changed in Brewfather since you edited it/)).toBeInTheDocument()
  })

  it('moves a batch to the year of its overridden brew date', async () => {
    seed()
    api.overrides = [batchOverride('a', 'brewDate', '2019-06-01')]

    await showPage()

    await waitFor(() => expect(screen.getAllByRole('option').map((o) => o.textContent)).toContain('2019'))
  })
})

describe('the grouping manager', () => {
  async function openManager(category = 'Hops') {
    const rendered = await showPage()
    await rendered.user.click(screen.getByRole('button', { name: category }))
    await screen.findByRole('table')
    await rendered.user.click(screen.getByRole('button', { name: /Group names/ }))
    return { ...rendered, dialog: await screen.findByRole('dialog', { name: 'Group names' }) }
  }

  it('lists the names that have no group and counts them on the button', async () => {
    seed()

    const { dialog } = await openManager()

    expect(screen.getByRole('button', { name: /Group names/ })).toHaveTextContent(/\d/)
    const needs = within(dialog).getByRole('region', { name: 'Needs grouping' })
    expect(within(needs).getByText('Fuggle')).toBeInTheDocument()
    expect(within(needs).getByText('Fuggles')).toBeInTheDocument()
    expect(within(needs).getByText('Citra')).toBeInTheDocument()   // "Citra (US)" and "Citra" are one name already
    expect(within(needs).queryByText('Cascade')).not.toBeInTheDocument()
  })

  it('assigns two spellings to one group and the totals combine, and the waiting list shrinks', async () => {
    seed()
    const { user, dialog } = await openManager()
    const needs = within(dialog).getByRole('region', { name: 'Needs grouping' })
    const before = within(needs).getAllByRole('listitem').length

    await user.click(within(needs).getByRole('button', { name: 'Assign Fuggle' }))   // its own group
    await waitFor(() => expect(within(dialog).getByRole('region', { name: 'Groups' })).toHaveTextContent('Fuggle'))
    await user.selectOptions(within(needs).getByLabelText('Group for Fuggles'), 'Fuggle')
    await user.click(within(needs).getByRole('button', { name: 'Assign Fuggles' }))

    await waitFor(() => expect(within(needs).getAllByRole('listitem').length).toBe(before - 2))
    expect(writes().map((w) => [w.method, w.path])).toEqual([['POST', '/api/ingredients/aliases'], ['POST', '/api/ingredients/aliases']])
    expect(writes()[0].body).toEqual({ category: 'hop', name: 'Fuggle', groupId: null })
    expect(writes()[1].body).toMatchObject({ category: 'hop', name: 'Fuggles' })
    expect(writes()[1].body.groupId).toBeTruthy()

    await user.click(within(dialog).getByRole('button', { name: 'Close' }))
    const fuggle = (await within(table()).findByText('Fuggle')).closest('tr')!
    expect(fuggle).toHaveTextContent('100 g')
    expect(within(table()).queryByText('Fuggles')).not.toBeInTheDocument()
  })

  it('merges one group into another and the numbers follow', async () => {
    seed()
    const { user, dialog } = await openManager()
    await user.click(within(dialog).getByRole('button', { name: 'Assign Fuggle' }))
    await user.click(within(dialog).getByRole('button', { name: 'Assign Fuggles' }))
    await waitFor(() => expect(within(dialog).getAllByRole('listitem', { name: /^Group / })).toHaveLength(2))

    await user.selectOptions(within(dialog).getByLabelText('Merge Fuggles into'), 'Fuggle')
    await user.click(within(dialog).getByRole('button', { name: 'Merge Fuggles' }))

    await waitFor(() => expect(within(dialog).getAllByRole('listitem', { name: /^Group / })).toHaveLength(1))
    expect(writes().at(-1)).toMatchObject({ method: 'POST' })
    expect(writes().at(-1)!.path).toMatch(/\/merge$/)
    const group = within(dialog).getByRole('listitem', { name: 'Group Fuggle' })
    expect(group).toHaveTextContent('fuggle')
    expect(group).toHaveTextContent('fuggles')
  })

  it('renames a group, removes a name from it, and will not delete a group that still has names', async () => {
    seed()
    const { user, dialog } = await openManager()
    await user.click(within(dialog).getByRole('button', { name: 'Assign Fuggle' }))
    const group = await within(dialog).findByRole('listitem', { name: 'Group Fuggle' })
    expect(within(group).getByRole('button', { name: 'Delete Fuggle' })).toBeDisabled()

    await user.click(within(group).getByRole('button', { name: 'Rename Fuggle' }))
    const input = within(group).getByLabelText('New name for Fuggle')
    await user.clear(input)
    await user.type(input, 'Fuggle (English)')
    await user.click(within(group).getByRole('button', { name: 'Save name' }))
    const renamed = await within(dialog).findByRole('listitem', { name: 'Group Fuggle (English)' })
    expect(writes().at(-1)).toMatchObject({ method: 'PUT', body: { name: 'Fuggle (English)', version: '1' } })

    await user.click(within(renamed).getByRole('button', { name: 'Remove fuggle from Fuggle (English)' }))
    await waitFor(() => expect(within(dialog).getByRole('listitem', { name: 'Group Fuggle (English)' })).toHaveTextContent('No names yet'))
    await user.click(within(dialog).getByRole('button', { name: 'Delete Fuggle (English)' }))
    await waitFor(() => expect(within(dialog).queryByRole('listitem', { name: /^Group / })).not.toBeInTheDocument())
    expect(writes().at(-1)).toMatchObject({ method: 'DELETE', query: { version: '2' } })
  })

  it('adds an empty group and asks for a name', async () => {
    seed()
    const { user, dialog } = await openManager()

    await user.click(within(dialog).getByRole('button', { name: 'Add group' }))
    expect(within(dialog).getByText('Give the group a name.')).toBeInTheDocument()
    expect(writes()).toHaveLength(0)

    await user.type(within(dialog).getByLabelText('New group'), 'Noble hops')
    await user.click(within(dialog).getByRole('button', { name: 'Add group' }))

    expect(await within(dialog).findByRole('listitem', { name: 'Group Noble hops' })).toBeInTheDocument()
    expect(writes()[0]).toMatchObject({ method: 'POST', path: '/api/ingredients/groups', body: { category: 'hop', name: 'Noble hops' } })
  })

  it('keeps groups to their category and switches category inside the dialog', async () => {
    seed()
    const { user, dialog } = await openManager()
    await user.click(within(dialog).getByRole('button', { name: 'Assign Fuggle' }))

    await user.click(within(dialog).getByRole('button', { name: 'Malts' }))

    expect(within(dialog).getByText('No groups yet.')).toBeInTheDocument()
    expect(within(dialog).getByText('Pale Ale Malt')).toBeInTheDocument()
    expect(within(dialog).queryByRole('option', { name: 'Fuggle' })).not.toBeInTheDocument()
  })

  it('shows the server message when a change is refused, and says when every name has a group', async () => {
    seed()
    const { user, dialog } = await openManager('Yeast')
    api.failNext = { status: 409, code: 'GROUP_EXISTS', title: 'A group with that name exists' }

    await user.click(within(dialog).getByRole('button', { name: 'Assign US-05' }))

    expect(await screen.findByTestId('toast')).toHaveTextContent('A group with that name exists')

    await user.click(within(dialog).getByRole('button', { name: 'Assign US-05' }))
    await waitFor(() => expect(within(dialog).getByText('Every name here has a group.')).toBeInTheDocument())
  })

  it('closes with Escape', async () => {
    seed()
    const { user } = await openManager()

    await user.keyboard('{Escape}')

    await waitFor(() => expect(screen.queryByRole('dialog', { name: 'Group names' })).not.toBeInTheDocument())
  })

  it('undoes an assignment from the page', async () => {
    seed()
    const { user, dialog } = await openManager()
    await user.click(within(dialog).getByRole('button', { name: 'Assign Fuggle' }))
    await within(dialog).findByRole('listitem', { name: 'Group Fuggle' })
    await user.click(within(dialog).getByRole('button', { name: 'Close' }))

    expect(screen.getByRole('button', { name: /Undo/ })).toBeEnabled()
  })
})

describe('the charts', () => {
  it('reads the same numbers aloud in a legend and hands the chart its configuration', async () => {
    seed()

    await showPage()

    const hops = await screen.findByRole('figure', { name: 'Hops by weight' })
    await waitFor(() => expect(within(hops).getByText('Citra, 130 g, 57%')).toBeInTheDocument())
    expect(within(hops).getByText('Fuggles, 60 g, 26%')).toBeInTheDocument()
    expect(within(hops).getByText('Fuggle, 40 g, 17%')).toBeInTheDocument()
    const styles = screen.getByRole('figure', { name: 'Styles by batches' })
    expect(within(styles).getByText('Hazy IPA, 2 batches, 67%')).toBeInTheDocument()
    expect(within(styles).getByText('Imperial Stout, 1 batch, 33%')).toBeInTheDocument()
    await waitFor(() => expect(renderer.mountPie).toHaveBeenCalledTimes(2))
    const option = vi.mocked(renderer.mountPie).mock.calls.map((c) => c[1]).find((o) => o.series[0].data.some((d) => d.name === 'Citra'))!
    expect(option.series[0].data.map((d) => d.name)).toEqual(['Citra', 'Fuggles', 'Fuggle'])
  })

  it('keeps the legend when the chart cannot be drawn', async () => {
    seed()
    vi.mocked(renderer.mountPie).mockRejectedValue(new Error('no canvas'))

    await showPage()

    const hops = await screen.findByRole('figure', { name: 'Hops by weight' })
    expect(await within(hops).findByText('Citra, 130 g, 57%')).toBeInTheDocument()
  })

  it('says there is nothing to chart for an empty period', async () => {
    api.addBatch({ id: 'x', brewDate: '2026-02-05', styleName: null })

    await showPage()

    const hops = await screen.findByRole('figure', { name: 'Hops by weight' })
    expect(within(hops).getByText('Nothing to chart yet.')).toBeInTheDocument()
    expect(within(screen.getByRole('figure', { name: 'Styles by batches' })).getByText('No style, 1 batch, 100%')).toBeInTheDocument()
  })

  it('follows the unit setting in the legend', async () => {
    seed()
    mockApi({ 'units.system': 'imperial' })

    await showPage()
    await loadSettings()

    const hops = await screen.findByRole('figure', { name: 'Hops by weight' })
    expect(await within(hops).findByText('Citra, 4.6 oz, 57%')).toBeInTheDocument()
  })
})

describe('rebuilding and loading problems', () => {
  it('rebuilds the usage from the stored batches on request', async () => {
    seed()
    const { user } = await showPage()
    await screen.findByRole('table')

    await user.click(screen.getByRole('button', { name: 'Rebuild from the stored batches' }))

    await waitFor(() => expect(api.rederived).toBe(1))
    expect(await screen.findByTestId('toast')).toHaveTextContent('Rebuilt 9 ingredient lines from 4 batches.')
  })
})
