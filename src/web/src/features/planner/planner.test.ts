import { screen, waitFor, within } from '@testing-library/vue'
import userEvent from '@testing-library/user-event'
import { http, HttpResponse } from 'msw'
import { beforeEach, describe, expect, it } from 'vitest'
import { loadSettings, mockApi, renderWithApp } from '../../test/helpers'
import { server } from '../../test/setup'
import type { PlanBrew, PlanRow, StockName } from './plannerApi'
import { differenceText, heldText, orderByText } from './plannerFormat'
import PlannerPage from './PlannerPage.vue'
import { SELECTION_KEY } from './plannerStore'

function brew(id: string, name: string, startWeek: string | null, extra: Partial<PlanBrew> = {}): PlanBrew {
  return {
    id, name, colour: '#2f7fb8', startWeek, source: 'recipe', sourceName: `${name} recipe`, problem: null,
    volumeL: null, sourceBatchSizeL: null, volumeDiffers: false, ...extra,
  }
}

function row(name: string, extra: Partial<PlanRow> = {}): PlanRow {
  return {
    category: 'malt', name, groupId: null, unit: 'g', required: 12500, held: 8000, difference: -4500, status: 'short', otherHeld: [],
    shortFromWeek: '2027-01-18', orderBy: '2027-01-04',
    uses: [{ brewId: 'a', brewName: 'Alpha', startWeek: '2027-01-18', amount: 12500, deducted: 0 }], ...extra,
  }
}

let brews: PlanBrew[]
let rows: PlanRow[]
let stock: StockName[]
let asked: string[][]
let assigned: { category: string; name: string; groupId: string | null }[]

beforeEach(() => {
  mockApi()
  brews = [
    brew('a', 'Alpha', '2026-11-23'),
    brew('b', 'Bravo', '2027-03-01', { volumeDiffers: true, volumeL: 40, sourceBatchSizeL: 21 }),
    brew('c', 'Charlie', '2026-11-30', { source: null, sourceName: null, problem: 'No recipe is linked.' }),
  ]
  rows = [
    row('Pilsner Malt'),
    row('Saphir', { category: 'hop', required: 120, held: 200, difference: 80, status: 'ok', shortFromWeek: null, orderBy: null }),
  ]
  stock = []
  asked = []
  assigned = []
  server.use(
    http.get('*/api/planning/brews', () => HttpResponse.json({ brews, currentWeek: '2026-11-16', orderLeadWeeks: 2 })),
    http.get('*/api/planning/requirements', ({ request }) => {
      asked.push(new URL(request.url).searchParams.getAll('brewId'))
      return HttpResponse.json({ rows, stock, today: '2026-11-18' })
    }),
    http.post('*/api/ingredients/aliases', async ({ request }) => {
      const body = (await request.json()) as (typeof assigned)[number]
      assigned.push(body)
      return HttpResponse.json({ commandId: crypto.randomUUID(), data: { id: body.groupId ?? 'new-group' }, warnings: [] })
    }),
  )
})

async function showPage() {
  await renderWithApp(PlannerPage, { route: '/planner' })
  await loadSettings()
  await screen.findByRole('region', { name: 'Brews to plan for' })
  return userEvent.setup()
}

const tick = (name: string) => screen.getByRole('checkbox', { name: new RegExp(name) })

describe('wording', () => {
  it('signs the difference, and says why when what is held cannot be compared', () => {
    expect(differenceText(row('x'), 'metric')).toBe('−4.5 kg')
    expect(differenceText(row('x', { difference: 80 }), 'metric')).toBe('+80 g')
    expect(differenceText(row('x', { difference: null }), 'metric')).toBe('—')
    expect(heldText(row('x', { status: 'unmatched', held: null }), 'metric')).toBe('not matched to stock')
    expect(heldText(row('x', { status: 'units_differ', held: null, otherHeld: [{ unit: 'pkg', amount: 2 }] }), 'metric')).toBe('2 pkg')
  })

  it('says to order now once the date has arrived', () => {
    expect(orderByText(row('x'), '2026-11-18')).toBe('4 Jan')
    expect(orderByText(row('x', { orderBy: '2026-11-02' }), '2026-11-18')).toBe('Now')
    expect(orderByText(row('x', { orderBy: null }), '2026-11-18')).toBe('—')
  })
})

describe('the order planner', () => {
  it('compares what the ticked brews need with what is held, and remembers the choice', async () => {
    const user = await showPage()
    expect(screen.getByText('Tick the brews you want to order for.')).toBeInTheDocument()

    await user.click(tick('Alpha'))

    const malts = await screen.findByRole('table', { name: 'Malts' })
    const pilsner = within(malts).getByRole('row', { name: /Pilsner Malt/ })
    for (const text of ['12.5 kg', '8 kg', '−4.5 kg', '4 Jan']) expect(pilsner).toHaveTextContent(text)
    expect(screen.getByRole('table', { name: 'Hops' })).toHaveTextContent('+80 g')
    expect(asked.at(-1)).toEqual(['a'])
    expect(JSON.parse(localStorage.getItem(SELECTION_KEY)!)).toEqual(['a'])
  })

  it('will not tick a brew with no recipe, and warns when a brew is a different size from its recipe', async () => {
    await showPage()

    expect(tick('Charlie')).toBeDisabled()
    expect(screen.getByText('No recipe is linked.', { exact: false })).toBeInTheDocument()
    expect(screen.getByText(/amounts are not scaled/)).toHaveTextContent('40 L')
  })

  it('picks the brews of the next weeks', async () => {
    const user = await showPage()

    await user.click(screen.getByRole('button', { name: 'Next 4 weeks' }))
    await waitFor(() => expect(asked.at(-1)).toEqual(['a']))
    await user.click(screen.getByRole('button', { name: 'All' }))
    await waitFor(() => expect(asked.at(-1)).toEqual(['a', 'b']))
    await user.click(screen.getByRole('button', { name: 'Clear' }))
    expect(await screen.findByText('Tick the brews you want to order for.')).toBeInTheDocument()
  })

  it('can show only what is short, and opens a row to the brews behind it', async () => {
    const user = await showPage()
    await user.click(tick('Alpha'))
    await screen.findByRole('table', { name: 'Hops' })

    await user.click(screen.getByRole('checkbox', { name: /Only what is short/ }))
    expect(screen.queryByRole('table', { name: 'Hops' })).not.toBeInTheDocument()

    await user.click(screen.getByRole('button', { name: 'Pilsner Malt' }))
    expect(screen.getByRole('list', { name: 'Brews needing Pilsner Malt' })).toHaveTextContent('Alpha')
  })

  it('matches an unmatched ingredient to a stock item by grouping the two names', async () => {
    rows = [row('Saphir', { category: 'hop', status: 'unmatched', held: null, difference: null })]
    stock = [{ category: 'hop', name: 'Saphir DE', groupId: null }]
    const user = await showPage()
    await user.click(tick('Alpha'))
    await user.click(await screen.findByRole('button', { name: 'Saphir' }))

    await user.selectOptions(screen.getByRole('combobox', { name: /Same as stock item/ }), 'Saphir DE')
    await user.click(screen.getByRole('button', { name: 'Match' }))

    await waitFor(() => expect(assigned).toEqual([
      { category: 'hop', name: 'Saphir DE', groupId: null },
      { category: 'hop', name: 'Saphir', groupId: 'new-group' },
    ]))
  })
})
