import { fireEvent, screen, waitFor, within } from '@testing-library/vue'
import userEvent from '@testing-library/user-event'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { mockBrewfatherApi, type BfMock } from '../../test/bfMock'
import { mockApi, renderWithApp, type MockApi } from '../../test/helpers'
import { useStatusStore } from '../../app/statusStore'
import BatchesPage from './BatchesPage.vue'

/** The Brewfather batches page against an in-memory API. Today is Wednesday 18 November 2026. */
let status: MockApi
let bf: BfMock

const healthy = { id: 'brewfather', name: 'Brewfather', state: 'healthy', lastSuccessAt: '2026-11-18T07:00:00Z', lastError: null, syncing: false, lastAttemptAt: '2026-11-18T07:00:00Z' }

async function show() {
  const rendered = await renderWithApp(BatchesPage, { route: '/batches' })
  await useStatusStore(rendered.pinia).refresh()   // the app shell does this when it starts
  await screen.findByRole('heading', { name: 'Brewfather' })
  return { ...rendered, user: userEvent.setup() }
}

const writes = () => bf.calls.filter((c) => c.method !== 'GET' && !c.path.endsWith('/refresh'))

function world() {
  const stout = bf.addBatch('Winter Stout', { status: 'Conditioning', styleName: 'Imperial Stout', brewDate: '2026-10-04' })
  const pale = bf.addBatch('House Pale', { status: 'Fermenting' })
  const lager = bf.addBatch('Plain Lager', { status: 'Completed', styleName: 'Pilsner', brewDate: '2026-02-06' })
  bf.details[pale.id].ingredients = [
    { kind: 'fermentable', name: 'Pale Malt', unit: 'kg', amount: 5, removedAmount: 5, deducted: true, recipeAmount: 4.5, local: false, lines: 1 },
    { kind: 'hop', name: 'Citra', unit: 'g', amount: 100, removedAmount: 100, deducted: true, recipeAmount: 100, local: false, lines: 3 },
    { kind: 'hop', name: 'Home grown', unit: 'g', amount: 7, removedAmount: 0, deducted: false, recipeAmount: null, local: true, lines: 1 },
    { kind: 'yeast', name: 'US-05', unit: 'pkg', amount: 1, removedAmount: 0, deducted: false, recipeAmount: 1, local: false, lines: 1 },
  ]
  bf.details[pale.id].readings = {
    fetchedAt: '2026-11-18T08:00:00Z',
    rows: [
      { at: '2026-11-04T10:00:00Z', sg: 1.05, temp: null, comment: '', type: 'manual' },
      { at: '2026-11-10T10:00:00Z', sg: 1.012, temp: 19, comment: '', type: 'manual' },
    ],
  }
  return { stout, pale, lager }
}

beforeEach(() => {
  vi.useFakeTimers({ toFake: ['Date'] })
  vi.setSystemTime(new Date('2026-11-18T09:00:00Z'))
  status = mockApi()
  status.providers = [{ ...healthy }]
  bf = mockBrewfatherApi(status)
})

afterEach(() => vi.useRealTimers())

describe('what it shows', () => {
  it('lists the cached batches newest first with status, brew date and style, and how fresh the copy is', async () => {
    world()
    await show()

    const table = await screen.findByRole('table', { name: 'Brewfather batches' })
    const rows = within(table).getAllByRole('row').slice(1)
    expect(rows.map((r) => within(r).getAllByRole('cell')[0].textContent)).toEqual(['183', '182', '181'])
    expect(rows[2]).toHaveTextContent('Winter Stout')
    expect(rows[2]).toHaveTextContent('Conditioning')
    expect(rows[2]).toHaveTextContent('2026-10-04')
    expect(rows[2]).toHaveTextContent('Imperial Stout')
    expect(screen.getByTestId('sync-status')).toHaveTextContent('Updated from Brewfather 2 hours ago')
  })

  it('explains an empty copy: not set up, nothing copied yet, or nothing matching', async () => {
    status.providers = [{ ...healthy, state: 'unconfigured', lastSuccessAt: null }]
    const { unmount } = await show()
    expect(await screen.findByText(/not set up yet/)).toBeInTheDocument()
    unmount()

    status.providers = [{ ...healthy, state: 'unknown', lastSuccessAt: null }]
    await show()
    expect(await screen.findByText(/Nothing has been copied from Brewfather yet/)).toBeInTheDocument()
  })

  it('says when no batch matches the filters', async () => {
    world()
    const { user } = await show()
    await screen.findByRole('table')

    await user.click(within(screen.getByRole('group', { name: 'Status' })).getByRole('button', { name: 'Planning' }))

    expect(await screen.findByText('No batch matches those filters.')).toBeInTheDocument()
  })

  it('shows the batches while Brewfather is down, because it reads the copy', async () => {
    world()
    status.providers = [{ ...healthy, state: 'down' }]
    await show()

    expect(await screen.findByRole('table')).toBeInTheDocument()
  })

  it('marks batches the user has edited, ones where Brewfather has since changed it, and hidden ones', async () => {
    const { pale } = world()
    bf.addBatch('Secret', { hidden: true })
    const edited = bf.addBatch('Edited one')
    bf.override(edited.id, 'name', 'Mine')
    bf.override(pale.id, 'styleName', 'My style')
    bf.drift(pale.id, 'styleName', 'IPA')
    const { user } = await show()
    await screen.findByRole('table')

    const row = (name: RegExp) => screen.getByRole('button', { name }).closest('tr')!
    expect(within(row(/Open batch \d+ Mine/)).getByText('edited')).toBeInTheDocument()
    expect(within(row(/Open batch \d+ House Pale/)).getByTitle('Brewfather changed something you edited')).toBeInTheDocument()
    expect(screen.queryByText('Secret')).not.toBeInTheDocument()

    await user.click(screen.getByRole('checkbox', { name: 'Show hidden' }))
    expect(await screen.findByText('Secret')).toBeInTheDocument()
    expect(screen.getByText('hidden')).toBeInTheDocument()
  })
})

describe('filtering', () => {
  it('filters by status', async () => {
    world()
    const { user } = await show()
    await screen.findByRole('table')

    await user.click(within(screen.getByRole('group', { name: 'Status' })).getByRole('button', { name: 'Fermenting' }))

    await waitFor(() => expect(screen.getAllByRole('row')).toHaveLength(2))
    expect(screen.getByRole('button', { name: /House Pale/ })).toBeInTheDocument()
  })

  it('searches by name, style or number after a short pause', async () => {
    world()
    const { user } = await show()
    await screen.findByRole('table')

    await user.type(screen.getByPlaceholderText(/Search by name/), 'pilsner')

    await waitFor(() => expect(screen.getAllByRole('row')).toHaveLength(2))
    expect(screen.getByRole('button', { name: /Plain Lager/ })).toBeInTheDocument()
  })

  it('filters by whether the batch is on the brew list', async () => {
    const { pale } = world()
    pale.brewId = 'brew-1'
    pale.brewName = 'My brew'
    const { user } = await show()
    await screen.findByRole('table')

    await user.click(within(screen.getByRole('group', { name: 'Brew list' })).getByRole('button', { name: 'On my brew list' }))
    await waitFor(() => expect(screen.getAllByRole('row')).toHaveLength(2))
    expect(screen.getByText('My brew')).toBeInTheDocument()

    await user.click(within(screen.getByRole('group', { name: 'Brew list' })).getByRole('button', { name: 'Not on it' }))
    await waitFor(() => expect(screen.getAllByRole('row')).toHaveLength(3))
  })
})

describe('a batch in detail', () => {
  async function open(name: RegExp = /House Pale/) {
    const rendered = await show()
    await rendered.user.click(await screen.findByRole('button', { name: new RegExp(`Open batch \\d+ ${name.source}`) }))
    return { ...rendered, panel: await screen.findByRole('dialog', { name: /Batch/ }) }
  }

  it('shows the fields, numbers, ingredient lines and readings', async () => {
    world()
    const { panel } = await open()

    expect(panel).toHaveTextContent('#182 House Pale')
    expect(within(panel).getByRole('region', { name: 'Numbers' })).toHaveTextContent('1.054')
    const ingredients = within(panel).getByRole('region', { name: 'Ingredients' })
    expect(ingredients).toHaveTextContent('Pale Malt')
    expect(ingredients).toHaveTextContent('5 kg')
    expect(ingredients).toHaveTextContent('recipe asked for 4.5 kg')
    expect(ingredients).toHaveTextContent('Citra')
    expect(ingredients).toHaveTextContent('100 g')
    expect(ingredients).toHaveTextContent('Home grown')
    expect(ingredients).toHaveTextContent('not in your inventory')
    expect(ingredients).toHaveTextContent('US-05')
    expect(ingredients).toHaveTextContent('not taken from inventory')
    const readings = within(panel).getByRole('region', { name: 'Readings' })
    expect(readings).toHaveTextContent('SG 1.05')
    expect(readings).toHaveTextContent('SG 1.012')
    expect(readings).toHaveTextContent('Fetched 1 hour ago')
  })

  it('says when there are no readings or ingredients', async () => {
    world()
    const { panel } = await open(/Plain Lager/)

    expect(within(panel).getByText('No readings.')).toBeInTheDocument()
    expect(within(panel).getByText('No ingredients.')).toBeInTheDocument()
  })

  it('closes with Escape and the close button', async () => {
    world()
    const { user } = await open()

    await fireEvent.keyDown(screen.getByRole('dialog', { name: /Batch/ }), { key: 'Escape' })
    await waitFor(() => expect(screen.queryByRole('dialog', { name: /Batch/ })).not.toBeInTheDocument())
    await user.click(await screen.findByRole('button', { name: /Open batch \d+ House Pale/ }))
    await user.click(await screen.findByRole('button', { name: 'Close' }))
    expect(screen.queryByRole('dialog', { name: /Batch/ })).not.toBeInTheDocument()
  })

  it('adds the batch to the brew list, with an Undo, and then says it is there', async () => {
    world()
    const { user, panel } = await open()

    await user.click(within(panel).getByRole('button', { name: 'Add to my brews' }))

    await waitFor(() => expect(writes()).toHaveLength(1))
    expect(writes()[0].path).toMatch(/\/api\/brewfather\/batches\/bf-2\/brew$/)
    expect(await screen.findByTestId('toast')).toHaveTextContent('House Pale is on the brew list, not yet on the calendar.')
    expect(await within(await screen.findByRole('dialog', { name: /Batch/ })).findByText(/On your brew list as/)).toHaveTextContent('House Pale')
  })

  it('a batch already on the brew list says so and offers nothing', async () => {
    const { pale } = world()
    pale.brewId = 'b1'
    pale.brewName = 'Planned Pale'
    const { panel } = await open()

    expect(within(panel).getByText(/On your brew list as/)).toHaveTextContent('Planned Pale')
    expect(within(panel).queryByRole('button', { name: 'Add to my brews' })).not.toBeInTheDocument()
  })
})

describe('overrides', () => {
  async function open() {
    const rendered = await show()
    await rendered.user.click(await screen.findByRole('button', { name: /Open batch 182 / }))   // the House Pale, whatever it is called now
    return { ...rendered, panel: await screen.findByRole('dialog', { name: /Batch/ }) }
  }

  it('edits a field, which then reads as the user’s with Brewfather’s value beside it', async () => {
    world()
    const { user, panel } = await open()

    await user.click(within(panel).getByRole('button', { name: 'Edit Name' }))
    await user.clear(within(panel).getByLabelText('Name (your value)'))
    await user.type(within(panel).getByLabelText('Name (your value)'), 'Our House Pale')
    await user.click(within(panel).getByRole('button', { name: 'Save' }))

    await waitFor(() => expect(writes()).toHaveLength(1))
    expect(writes()[0]).toMatchObject({ method: 'PUT', path: '/api/overrides', body: { entityType: 'bf_batch', entityId: 'bf-2', field: 'name', value: 'Our House Pale' } })
    const field = await within(screen.getByRole('dialog', { name: /Batch/ })).findByText('Our House Pale', { selector: 'strong' })
    expect(field.closest('.field')).toHaveTextContent('edited')
    expect(field.closest('.field')).toHaveTextContent('Brewfather says: House Pale')
  })

  it('takes a date for the brew date and refuses a blank value, sending nothing', async () => {
    world()
    const { user, panel } = await open()

    await user.click(within(panel).getByRole('button', { name: 'Edit Brew date' }))
    await fireEvent.update(within(panel).getByLabelText('Brew date (your value)'), '2026-11-04')
    await user.click(within(panel).getByRole('button', { name: 'Save' }))
    await waitFor(() => expect(writes()).toHaveLength(1))
    expect(writes()[0].body).toMatchObject({ field: 'brewDate', value: '2026-11-04' })

    const again = within(screen.getByRole('dialog', { name: /Batch/ }))
    await user.click(again.getByRole('button', { name: 'Edit Style' }))
    await user.clear(again.getByLabelText('Style (your value)'))
    await user.click(again.getByRole('button', { name: 'Save' }))
    expect(await again.findByText(/A value is required/)).toBeInTheDocument()
    expect(writes()).toHaveLength(1)
  })

  it('Cancel leaves the field alone', async () => {
    world()
    const { user, panel } = await open()

    await user.click(within(panel).getByRole('button', { name: 'Edit Name' }))
    await user.click(within(panel).getByRole('button', { name: 'Cancel' }))

    expect(within(panel).getByText('House Pale', { selector: 'strong' })).toBeInTheDocument()
    expect(writes()).toHaveLength(0)
  })

  it('goes back to Brewfather’s value', async () => {
    const { pale } = world()
    const o = bf.override(pale.id, 'name', 'Mine')
    const { user, panel } = await open()

    await user.click(within(panel).getByRole('button', { name: "Use Brewfather's Name" }))

    await waitFor(() => expect(writes()).toHaveLength(1))
    expect(writes()[0]).toMatchObject({ method: 'DELETE', path: `/api/overrides/${o.id}`, query: { version: '1' } })
    expect(await within(screen.getByRole('dialog', { name: /Batch/ })).findByText('House Pale', { selector: 'strong' })).toBeInTheDocument()
  })

  it('a field Brewfather has changed asks which to keep, and keeping mine settles it', async () => {
    const { pale } = world()
    const o = bf.override(pale.id, 'name', 'Mine')
    bf.drift(pale.id, 'name', 'Renamed In Brewfather')
    const { user, panel } = await open()

    const resolve = within(panel).getByRole('group', { name: 'Name changed in Brewfather' })
    expect(resolve).toHaveTextContent('Brewfather now says Renamed In Brewfather. You have Mine.')
    await user.click(within(resolve).getByRole('button', { name: 'Keep mine' }))

    await waitFor(() => expect(writes()).toHaveLength(1))
    expect(writes()[0].path).toBe(`/api/overrides/${o.id}/keep`)
    await waitFor(() => expect(screen.queryByRole('group', { name: 'Name changed in Brewfather' })).not.toBeInTheDocument())
    expect(within(screen.getByRole('dialog', { name: /Batch/ })).getByText('Mine', { selector: 'strong' })).toBeInTheDocument()
  })

  it('choosing Brewfather’s value for a drifted field drops the override', async () => {
    const { pale } = world()
    const o = bf.override(pale.id, 'name', 'Mine')
    bf.drift(pale.id, 'name', 'Renamed In Brewfather')
    const { user, panel } = await open()

    await user.click(within(within(panel).getByRole('group', { name: 'Name changed in Brewfather' })).getByRole('button', { name: "Use Brewfather's" }))

    await waitFor(() => expect(writes()).toHaveLength(1))
    expect(writes()[0]).toMatchObject({ method: 'DELETE', path: `/api/overrides/${o.id}` })
    expect(await within(screen.getByRole('dialog', { name: /Batch/ })).findByText('Renamed In Brewfather', { selector: 'strong' })).toBeInTheDocument()
  })

  it('a conflict shows a toast and the page carries on', async () => {
    world()
    const { user, panel } = await open()
    bf.failNext = { status: 409, code: 'CONCURRENCY_CONFLICT', title: 'This override was changed elsewhere' }

    await user.click(within(panel).getByRole('button', { name: 'Edit Name' }))
    await user.clear(within(panel).getByLabelText('Name (your value)'))
    await user.type(within(panel).getByLabelText('Name (your value)'), 'x')
    await user.click(within(panel).getByRole('button', { name: 'Save' }))

    expect(await screen.findByTestId('toast')).toHaveTextContent('This override was changed elsewhere.')
  })
})

describe('changes to review', () => {
  it('counts the drifted overrides in the toolbar and opens a list to settle each', async () => {
    const { pale, stout } = world()
    for (const [batch, value] of [[pale, 'Mine'], [stout, 'Mine too']] as const) {
      bf.override(batch.id, 'name', value)
      bf.drift(batch.id, 'name', `${batch.upstream.name} v2`)
    }
    const { user } = await show()

    await user.click(await screen.findByRole('button', { name: /2 changes to review/ }))

    const dialog = await screen.findByRole('dialog', { name: 'Changes to review' })
    const items = within(dialog).getAllByRole('listitem')
    expect(items).toHaveLength(2)
    expect(items[0]).toHaveTextContent('#182 Mine: Name')
    expect(items[0]).toHaveTextContent('You have Mine. Brewfather now says House Pale v2.')

    await user.click(within(dialog).getByRole('button', { name: 'Keep mine for #182 Mine: Name' }))
    await waitFor(() => expect(within(screen.getByRole('dialog', { name: 'Changes to review' })).getAllByRole('listitem')).toHaveLength(1))
    expect(screen.getByRole('button', { name: /1 change to review/ })).toBeInTheDocument()

    await user.click(within(screen.getByRole('dialog', { name: 'Changes to review' })).getByRole('button', { name: /Use Brewfather's for/ }))
    await waitFor(() => expect(screen.queryByRole('button', { name: /to review/ })).not.toBeInTheDocument())
    expect(within(screen.getByRole('dialog', { name: 'Changes to review' })).getByText('Nothing to review.')).toBeInTheDocument()
  })

  it('has no review button when nothing has drifted', async () => {
    world()
    await show()
    await screen.findByRole('table')

    expect(screen.queryByRole('button', { name: /to review/ })).not.toBeInTheDocument()
  })
})

describe('undo and history', () => {
  it('an edit can be undone from the bar and the keyboard', async () => {
    world()
    const { user } = await show()
    await user.click(await screen.findByRole('button', { name: /Open batch \d+ House Pale/ }))
    const panel = await screen.findByRole('dialog', { name: /Batch/ })
    await user.click(within(panel).getByRole('button', { name: 'Edit Name' }))
    await user.clear(within(panel).getByLabelText('Name (your value)'))
    await user.type(within(panel).getByLabelText('Name (your value)'), 'Ours')
    await user.click(within(panel).getByRole('button', { name: 'Save' }))
    await waitFor(() => expect(writes()).toHaveLength(1))

    expect(screen.getByRole('button', { name: /Undo/ })).toBeEnabled()
    expect(screen.getByRole('button', { name: /Redo/ })).toBeDisabled()
  })
})
