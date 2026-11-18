import { render, screen, waitFor, within } from '@testing-library/vue'
import userEvent from '@testing-library/user-event'
import { createPinia, setActivePinia } from 'pinia'
import { http, HttpResponse } from 'msw'
import { beforeEach, describe, expect, it } from 'vitest'
import { mockBrewApi, type BrewMock } from '../../test/brewMock'
import { mockApi } from '../../test/helpers'
import { server } from '../../test/setup'
import { useSettingsStore } from '../settings/settingsStore'
import { useCalendarStore } from './calendarStore'
import FermenterManager from './FermenterManager.vue'
import HistoryDrawer from './HistoryDrawer.vue'

let api: BrewMock

async function open(_unused: Record<string, never> = {}, units: 'metric' | 'imperial' = 'metric') {
  const pinia = createPinia()
  setActivePinia(pinia)
  mockApi({ 'units.system': units })
  api = mockBrewApi('2026-11-18')
  await useSettingsStore().load()
  return { pinia, api }
}

async function show(props: { startAdding?: boolean } = {}) {
  const pinia = createPinia()
  setActivePinia(pinia)
  await useSettingsStore().load()
  const store = useCalendarStore()
  store.initialise('2026-11-18')
  await store.load()
  const result = render(FermenterManager, { props, global: { plugins: [pinia] } })
  return { ...result, store, user: userEvent.setup() }
}

beforeEach(async () => {
  await open()
})

describe('the fermenter list', () => {
  it('lists active fermenters in order with type, capacity and icons', async () => {
    api.addFermenter('Conical 1', { type: 'conical', capacityL: 60, pressureCapable: true, tempControlled: true })
    api.addFermenter('Bucket A')
    await show()

    const list = await screen.findByRole('list', { name: 'Active fermenters' })
    const items = within(list).getAllByRole('listitem')
    expect(items).toHaveLength(2)
    expect(items[0]).toHaveTextContent('Conical 1')
    expect(items[0]).toHaveTextContent('conical · 60 L')
    expect(within(items[0]).getByLabelText('Temperature controlled')).toBeInTheDocument()
    expect(within(items[0]).getByLabelText('Pressure capable')).toBeInTheDocument()
    expect(items[1]).toHaveTextContent('Bucket A')
    expect(within(items[1]).queryByLabelText('Pressure capable')).not.toBeInTheDocument()
  })

  it('shows capacity in gallons for imperial users', async () => {
    await open({}, 'imperial')
    api.addFermenter('Conical 1', { capacityL: 60 })
    await show()

    expect(await screen.findByText(/15.85 gal/)).toBeInTheDocument()
  })

  it('shows retired fermenters separately with a Restore button', async () => {
    api.addFermenter('Bucket A')
    api.addFermenter('Old keg-fermenter', { retiredAt: '2026-01-01T00:00:00Z' })
    await show()

    const retired = await screen.findByRole('list', { name: 'Retired fermenters' })
    expect(within(retired).getByText('Old keg-fermenter')).toBeInTheDocument()
    expect(within(retired).getByRole('button', { name: 'Restore' })).toBeInTheDocument()
    expect(within(screen.getByRole('list', { name: 'Active fermenters' })).queryByText('Old keg-fermenter')).not.toBeInTheDocument()
  })

  it('says so when there are none', async () => {
    await show()

    expect(await screen.findByText('No active fermenters.')).toBeInTheDocument()
  })

  it('reports a load failure with a Retry', async () => {
    server.use(http.get('*/api/fermenters', () => HttpResponse.error()))
    await show()

    expect(await screen.findByRole('alert')).toHaveTextContent('Could not load the fermenters')
    expect(screen.getByRole('button', { name: 'Retry' })).toBeInTheDocument()
  })
})

describe('adding and editing', () => {
  it('adds a fermenter with all its fields', async () => {
    const { user } = await show()
    await user.click(await screen.findByRole('button', { name: '＋ Add fermenter' }))

    await user.type(screen.getByLabelText('Name'), 'Conical 1')
    await user.type(screen.getByLabelText('Type'), 'conical')
    await user.type(screen.getByLabelText('Capacity (L)'), '60.5')
    await user.click(screen.getByLabelText('Pressure capable'))
    await user.click(screen.getByLabelText('Temperature controlled'))
    await user.click(screen.getByRole('button', { name: 'Save' }))

    await waitFor(() => expect(api.fermenters).toHaveLength(1))
    expect(api.calls.at(-1)?.body).toEqual({
      name: 'Conical 1', type: 'conical', capacityL: 60.5, pressureCapable: true, tempControlled: true, notes: null,
    })
    expect(await screen.findByRole('button', { name: '＋ Add fermenter' })).toBeInTheDocument()   // form closed
  })

  it('starts with the add form open when asked (Add your first fermenter)', async () => {
    await show({ startAdding: true })

    expect(await screen.findByRole('heading', { name: 'Add fermenter' })).toBeInTheDocument()
  })

  it('suggests common types', async () => {
    const { user } = await show()
    await user.click(await screen.findByRole('button', { name: '＋ Add fermenter' }))

    const options = [...document.querySelectorAll('#fermenter-types option')].map((o) => o.getAttribute('value'))
    expect(options).toContain('conical')
    expect(options).toContain('bucket')
  })

  it('needs a name, a type and a capacity above zero', async () => {
    const { user } = await show()
    await user.click(await screen.findByRole('button', { name: '＋ Add fermenter' }))

    await user.type(screen.getByLabelText('Capacity (L)'), '0')
    await user.click(screen.getByRole('button', { name: 'Save' }))

    expect(screen.getByText('Name is required.')).toBeInTheDocument()
    expect(screen.getByText('Type is required.')).toBeInTheDocument()
    expect(screen.getByText('Capacity must be a number above 0 L.')).toBeInTheDocument()
    expect(api.calls).toHaveLength(0)
  })

  it('edits an existing fermenter, filling the form from it', async () => {
    api.addFermenter('Bucket A', { capacityL: 25 })
    const { user } = await show()
    await user.click(await screen.findByRole('button', { name: 'Edit' }))

    expect(screen.getByLabelText('Name')).toHaveValue('Bucket A')
    expect(screen.getByLabelText('Capacity (L)')).toHaveValue('25')
    await user.clear(screen.getByLabelText('Name'))
    await user.type(screen.getByLabelText('Name'), 'Bucket B')
    await user.click(screen.getByRole('button', { name: 'Save' }))

    await waitFor(() => expect(api.fermenters[0].name).toBe('Bucket B'))
    expect(api.calls.at(-1)).toMatchObject({ method: 'PUT', body: { name: 'Bucket B', version: '1' } })
  })

  it('converts a gallon capacity to litres when saving', async () => {
    await open({}, 'imperial')
    const { user } = await show()
    await user.click(await screen.findByRole('button', { name: '＋ Add fermenter' }))

    await user.type(screen.getByLabelText('Name'), 'Carboy')
    await user.type(screen.getByLabelText('Type'), 'carboy')
    await user.type(screen.getByLabelText('Capacity (gal)'), '5')
    await user.click(screen.getByRole('button', { name: 'Save' }))

    await waitFor(() => expect(api.fermenters).toHaveLength(1))
    expect(api.fermenters[0].capacityL).toBe(18.93)
  })

  it('shows a name clash against the field and keeps the form open', async () => {
    api.addFermenter('Bucket A')
    const { user } = await show()
    await user.click(await screen.findByRole('button', { name: '＋ Add fermenter' }))

    await user.type(screen.getByLabelText('Name'), 'bucket a')
    await user.type(screen.getByLabelText('Type'), 'bucket')
    await user.type(screen.getByLabelText('Capacity (L)'), '25')
    await user.click(screen.getByRole('button', { name: 'Save' }))

    expect(await screen.findByText('Another active fermenter already has this name.')).toBeInTheDocument()
    expect(screen.getByRole('heading', { name: 'Add fermenter' })).toBeInTheDocument()
  })

  it('cancel closes the form without saving', async () => {
    const { user } = await show()
    await user.click(await screen.findByRole('button', { name: '＋ Add fermenter' }))
    await user.type(screen.getByLabelText('Name'), 'Nope')

    await user.click(screen.getByRole('button', { name: 'Cancel' }))

    expect(screen.queryByRole('heading', { name: 'Add fermenter' })).not.toBeInTheDocument()
    expect(api.calls).toHaveLength(0)
  })
})

describe('reordering, retiring and restoring', () => {
  it('moves a fermenter up and down with the arrow buttons, sending the complete list', async () => {
    const a = api.addFermenter('A')
    const b = api.addFermenter('B')
    const c = api.addFermenter('C')
    const { user } = await show()

    await user.click(await screen.findByRole('button', { name: 'Move C up' }))

    await waitFor(() => expect(api.calls.at(-1)?.body).toEqual({ ids: [a.id, c.id, b.id] }))
    const items = within(screen.getByRole('list', { name: 'Active fermenters' })).getAllByRole('listitem')
    await waitFor(() => expect(items.map((i) => within(i).getByText(/^[ABC]$/).textContent)).toEqual(['A', 'C', 'B']))

    await user.click(screen.getByRole('button', { name: 'Move A down' }))
    await waitFor(() => expect(api.calls.at(-1)?.body).toEqual({ ids: [c.id, a.id, b.id] }))
  })

  it('cannot move the first up or the last down', async () => {
    api.addFermenter('A')
    api.addFermenter('B')
    await show()

    expect(await screen.findByRole('button', { name: 'Move A up' })).toBeDisabled()
    expect(screen.getByRole('button', { name: 'Move B down' })).toBeDisabled()
  })

  it('retires a fermenter with no planned brews straight away', async () => {
    api.addFermenter('Bucket A')
    const { user } = await show()

    await user.click(await screen.findByRole('button', { name: 'Retire' }))

    await waitFor(() => expect(api.fermenters[0].retiredAt).not.toBeNull())
    expect(screen.queryByRole('alertdialog')).not.toBeInTheDocument()
    expect(await screen.findByRole('list', { name: 'Retired fermenters' })).toHaveTextContent('Bucket A')
  })

  it('lists planned brews first and lets the user cancel', async () => {
    const bucket = api.addFermenter('Bucket A')
    api.addBrew('Pale Ale', { fermenter: bucket, start: '2026-12-07', weeks: 3 })
    api.addBrew('Saison', { fermenter: bucket, start: '2027-01-04', weeks: 2 })
    const { user } = await show()

    await user.click(await screen.findByRole('button', { name: 'Retire' }))

    const dialog = await screen.findByRole('alertdialog')
    expect(dialog).toHaveTextContent('Bucket A still has 2 planned brews. They stay where they are')
    expect(within(dialog).getByText(/Pale Ale/)).toBeInTheDocument()
    expect(within(dialog).getByText(/Saison/)).toBeInTheDocument()

    await user.click(within(dialog).getByRole('button', { name: 'Cancel' }))
    expect(screen.queryByRole('alertdialog')).not.toBeInTheDocument()
    expect(api.fermenters[0].retiredAt).toBeNull()
  })

  it('lets the user retire anyway, leaving the brews in place', async () => {
    const bucket = api.addFermenter('Bucket A')
    const brew = api.addBrew('Pale Ale', { fermenter: bucket, start: '2026-12-07', weeks: 3 })
    const { user } = await show()
    await user.click(await screen.findByRole('button', { name: 'Retire' }))

    await user.click(await screen.findByRole('button', { name: 'Retire anyway' }))

    await waitFor(() => expect(api.fermenters[0].retiredAt).not.toBeNull())
    expect(api.brews.find((b) => b.id === brew.id)?.fermenterId).toBe(bucket.id)
  })

  it('ignores a brew that has already finished when deciding whether to warn', async () => {
    const bucket = api.addFermenter('Bucket A')
    api.addBrew('Old', { fermenter: bucket, start: '2026-09-07', weeks: 2 })
    const { user } = await show()

    await user.click(await screen.findByRole('button', { name: 'Retire' }))

    await waitFor(() => expect(api.fermenters[0].retiredAt).not.toBeNull())
  })

  it('restores a retired fermenter', async () => {
    api.addFermenter('Old', { retiredAt: '2026-01-01T00:00:00Z' })
    const { user } = await show()

    await user.click(await screen.findByRole('button', { name: 'Restore' }))

    await waitFor(() => expect(api.fermenters[0].retiredAt).toBeNull())
  })
})

describe('closing', () => {
  it('closes from the close button, Escape and the backdrop', async () => {
    const { user, emitted } = await show()
    await screen.findByRole('dialog')

    await user.click(screen.getByRole('button', { name: 'Close' }))
    await user.keyboard('{Escape}')
    await user.click(document.querySelector('.backdrop')!)

    expect(emitted().close).toHaveLength(3)
  })

  it('is a modal dialog with a name for screen readers', async () => {
    await show()

    expect(await screen.findByRole('dialog', { name: 'Fermenters' })).toHaveAttribute('aria-modal', 'true')
  })
})

describe('HistoryDrawer', () => {
  async function drawer() {
    const pinia = createPinia()
    setActivePinia(pinia)
    await useSettingsStore().load()
    const store = useCalendarStore()
    store.initialise('2026-11-18')
    const result = render(HistoryDrawer, { global: { plugins: [pinia] } })
    return { ...result, store, user: userEvent.setup() }
  }

  it('says when nothing has changed', async () => {
    await drawer()

    expect(await screen.findByText('Nothing has changed yet.')).toBeInTheDocument()
  })

  it('lists brew and fermenter commands newest first and leaves out settings', async () => {
    server.use(http.get('*/api/history', () => HttpResponse.json({
      items: [
        { id: 3, at: '2026-11-18T09:05:00Z', commandId: 'c3', undoOf: null, command: 'MoveBrew', entityType: 'brew', entityId: 'e', action: 'update', summary: 'Moved Pale Ale from Bucket A W47 to Conical 2 W48', undone: false },
        { id: 2, at: '2026-11-18T09:03:00Z', commandId: 'c2', undoOf: null, command: 'PatchSettings', entityType: 'setting', entityId: 'e', action: 'update', summary: 'Changed ui.theme from system to dark', undone: false },
        { id: 1, at: '2026-11-18T09:00:00Z', commandId: 'c1', undoOf: null, command: 'CreateFermenter', entityType: 'fermenter', entityId: 'e', action: 'create', summary: 'Added fermenter Bucket A', undone: true },
      ],
      nextBefore: null,
    })))
    await drawer()

    const items = await screen.findAllByRole('listitem')
    expect(items.map((i) => i.querySelector('.summary')?.textContent)).toEqual([
      'Moved Pale Ale from Bucket A W47 to Conical 2 W48',
      'Added fermenter Bucket A',
    ])
    expect(items[1]).toHaveTextContent('undone')
    expect(screen.queryByText(/ui.theme/)).not.toBeInTheDocument()
  })

  it('offers Undo only on the latest command made in this session', async () => {
    server.use(http.get('*/api/history', () => HttpResponse.json({
      items: [
        { id: 2, at: '2026-11-18T09:05:00Z', commandId: 'mine', undoOf: null, command: 'MoveBrew', entityType: 'brew', entityId: 'e', action: 'update', summary: 'Latest', undone: false },
        { id: 1, at: '2026-11-18T09:00:00Z', commandId: 'earlier', undoOf: null, command: 'MoveBrew', entityType: 'brew', entityId: 'e', action: 'update', summary: 'Older', undone: false },
      ],
      nextBefore: null,
    })))
    const { store } = await drawer()
    store.undoStack.push('mine')

    const items = await screen.findAllByRole('listitem')

    expect(within(items[0]).getByRole('button', { name: 'Undo' })).toBeInTheDocument()
    expect(within(items[1]).queryByRole('button', { name: 'Undo' })).not.toBeInTheDocument()
  })

  it('reports a load failure with a Retry', async () => {
    server.use(http.get('*/api/history', () => HttpResponse.error()))
    await drawer()

    expect(await screen.findByRole('alert')).toHaveTextContent('Could not load the history')
  })

  it('closes from its button and on Escape', async () => {
    const { user, emitted } = await drawer()
    await screen.findByRole('dialog')

    await user.click(screen.getByRole('button', { name: 'Close' }))
    await user.keyboard('{Escape}')

    expect(emitted().close).toHaveLength(2)
  })
})
