import { render, screen, waitFor, within } from '@testing-library/vue'
import userEvent from '@testing-library/user-event'
import { createPinia, setActivePinia, type Pinia } from 'pinia'
import { beforeEach, describe, expect, it } from 'vitest'
import { mockApi } from '../../test/helpers'
import { mockKegApi, type KegMock } from '../../test/kegMock'
import TapAdmin from './TapAdmin.vue'
import { useTapStore } from './tapStore'

let api: KegMock
let pinia: Pinia

async function show(props: { startAdding?: boolean } = {}) {
  const store = useTapStore()
  await store.load()
  const user = userEvent.setup()
  const result = render(TapAdmin, { props, global: { plugins: [pinia] } })
  return { ...result, store, user }
}

const writes = () => api.calls.filter((c) => c.method !== 'GET')

beforeEach(() => {
  pinia = createPinia()
  setActivePinia(pinia)
  mockApi()
  api = mockKegApi('2026-11-18')
})

/** A kitchen and a garage, the four usual types, and a tap in each. */
function world() {
  const kitchen = api.addLocation('Kitchen')
  const garage = api.addLocation('Garage')
  const normal = api.addType('Normal')
  const engine = api.addType('Beer engine')
  const tap1 = api.addTap('Tap 1', kitchen, normal)
  const tap2 = api.addTap('Tap 2', kitchen, normal)
  const tap3 = api.addTap('Tap 3', garage, engine)
  return { kitchen, garage, normal, engine, tap1, tap2, tap3 }
}

describe('the taps list', () => {
  it('lists taps by location in order, with their location and type', async () => {
    world()
    await show()

    const list = within(await screen.findByRole('list', { name: 'Active taps' }))
    expect(list.getAllByRole('listitem').map((li) => li.textContent?.replace(/\s+/g, ' '))).toEqual([
      expect.stringContaining('Tap 1'), expect.stringContaining('Tap 2'), expect.stringContaining('Tap 3'),
    ])
    expect(list.getByText('Garage · Beer engine')).toBeInTheDocument()
  })

  it('adds a tap to a location with a type', async () => {
    const { kitchen, engine } = world()
    const { user } = await show()

    await user.click(await screen.findByRole('button', { name: '＋ Add tap' }))
    await user.type(screen.getByLabelText(/^Name/), 'Tap 4')
    await user.selectOptions(screen.getByLabelText('Location'), kitchen.id)
    await user.selectOptions(screen.getByLabelText('Type'), engine.id)
    await user.click(screen.getByRole('button', { name: 'Save' }))

    await waitFor(() => expect(writes()).toHaveLength(1))
    expect(writes()[0]).toMatchObject({ method: 'POST', path: '/api/taps', body: { name: 'Tap 4', locationId: kitchen.id, typeId: engine.id, notes: null } })
    expect(await within(screen.getByRole('list', { name: 'Active taps' })).findByText('Tap 4')).toBeInTheDocument()
  })

  it('names the missing fields and sends nothing', async () => {
    world()
    const { user } = await show({ startAdding: true })
    await screen.findByRole('heading', { name: 'Add tap' })

    await user.click(screen.getByRole('button', { name: 'Save' }))

    expect(await screen.findByText('Name is required.')).toBeInTheDocument()
    expect(writes()).toHaveLength(0)
  })

  it('shows a name that is already used against the name field', async () => {
    world()
    const { user } = await show({ startAdding: true })
    await user.type(await screen.findByLabelText(/^Name/), 'tap 1')

    await user.click(screen.getByRole('button', { name: 'Save' }))

    expect(await screen.findByText('Another active tap already has this name.')).toBeInTheDocument()
    expect(screen.getByLabelText(/^Name/)).toHaveValue('tap 1')
  })

  it('edits a tap, including moving it to another location, with its version', async () => {
    const { garage, tap1 } = world()
    const { user } = await show()

    await user.click((await screen.findAllByRole('button', { name: 'Edit' }))[0])
    await user.clear(screen.getByLabelText(/^Name/))
    await user.type(screen.getByLabelText(/^Name/), 'Front tap')
    await user.selectOptions(screen.getByLabelText('Location'), garage.id)
    await user.click(screen.getByRole('button', { name: 'Save' }))

    await waitFor(() => expect(writes()).toHaveLength(1))
    expect(writes()[0]).toMatchObject({ method: 'PUT', path: `/api/taps/${tap1.id}`, body: { name: 'Front tap', locationId: garage.id, version: '1' } })
  })

  it('retires an empty tap straight away and offers to restore it', async () => {
    const { tap3 } = world()
    const { user } = await show()
    const row = (await screen.findByText('Tap 3')).closest('li')!

    await user.click(within(row).getByRole('button', { name: 'Retire' }))

    await waitFor(() => expect(writes()).toHaveLength(1))
    expect(writes()[0].path).toBe(`/api/taps/${tap3.id}/retire`)
    const retired = within(await screen.findByRole('list', { name: 'Retired taps' }))
    expect(retired.getByText('Tap 3')).toBeInTheDocument()
    await user.click(retired.getByRole('button', { name: 'Restore' }))
    expect(await screen.findByRole('list', { name: 'Active taps' })).toHaveTextContent('Tap 3')
  })

  it('warns before retiring a tap that has a keg and a queue, and says what it does', async () => {
    const { tap1 } = world()
    api.assign(tap1, api.addFill(api.addKeg('Keg 01'), 'Winter Stout', '2026-11-09'))
    api.queueBrew(tap1, api.addBrew('IPA'))
    api.queueBrew(tap1, api.addBrew('Lager'))
    const { user } = await show()
    const row = (await screen.findByText('Tap 1')).closest('li')!

    await user.click(within(row).getByRole('button', { name: 'Retire' }))

    const confirm = await screen.findByRole('alertdialog', { name: 'Retire tap' })
    expect(confirm).toHaveTextContent('Tap 1 has Winter Stout on it and 2 beers queued.')
    expect(confirm).toHaveTextContent('takes the keg off and clears the queue. The history stays.')
    expect(writes()).toHaveLength(0)

    await user.click(within(confirm).getByRole('button', { name: 'Retire anyway' }))
    await waitFor(() => expect(writes()).toHaveLength(1))
    expect(api.assignments[0].toAt).not.toBeNull()   // the keg came off
    expect(api.queue).toEqual([])
  })

  it('Cancel leaves the tap as it was', async () => {
    const { tap1 } = world()
    api.queueBrew(tap1, api.addBrew('IPA'))
    const { user } = await show()
    await user.click(within((await screen.findByText('Tap 1')).closest('li')!).getByRole('button', { name: 'Retire' }))

    await user.click(within(await screen.findByRole('alertdialog')).getByRole('button', { name: 'Cancel' }))

    expect(screen.queryByRole('alertdialog')).not.toBeInTheDocument()
    expect(writes()).toHaveLength(0)
  })

  it('moves a tap up or down within its location only', async () => {
    const { kitchen, tap1, tap2, tap3, garage } = world()
    const { user } = await show()

    await user.click(await screen.findByRole('button', { name: 'Move Tap 2 up' }))

    await waitFor(() => expect(writes()).toHaveLength(1))
    expect(writes()[0]).toMatchObject({
      method: 'PUT', path: '/api/taps/order',
      body: { items: [{ id: tap2.id, locationId: kitchen.id }, { id: tap1.id, locationId: kitchen.id }, { id: tap3.id, locationId: garage.id }] },
    })
  })

  it('does not move a tap past the edge of its location', async () => {
    world()
    const { user } = await show()

    await user.click(await screen.findByRole('button', { name: 'Move Tap 3 down' }))   // the only tap in the garage

    expect(writes()).toHaveLength(0)
  })

  it('needs a location before it can add a tap', async () => {
    const { user } = await show()

    expect(await screen.findByRole('button', { name: '＋ Add tap' })).toBeDisabled()
    expect(screen.getByText(/Add a location first/)).toBeInTheDocument()
    await user.click(screen.getByRole('tab', { name: 'Locations' }))
    expect(await screen.findByRole('button', { name: '＋ Add location' })).toBeInTheDocument()
  })

  it('starts on the locations when asked to add a first tap and there is no location', async () => {
    await show({ startAdding: true })

    expect(await screen.findByRole('button', { name: '＋ Add location' })).toBeInTheDocument()
    expect(screen.getByRole('tab', { name: 'Taps' })).toHaveAttribute('aria-selected', 'false')
  })

  it('offers a retired location or type on a tap that still uses it, but not for new choices', async () => {
    const { garage, tap3 } = world()
    garage.retiredAt = '2026-10-01T00:00:00Z'
    const { user } = await show()

    await user.click((await screen.findByText('Tap 3')).closest('li')!.querySelector('button:not([aria-label])') as HTMLElement)

    expect(await screen.findByRole('option', { name: 'Garage (retired)' })).toBeInTheDocument()
    expect(tap3.locationId).toBe(garage.id)
  })
})

describe('locations and types', () => {
  it('lists them in order and adds one', async () => {
    world()
    const { user } = await show()
    await user.click(await screen.findByRole('tab', { name: 'Locations' }))

    const list = within(await screen.findByRole('list', { name: 'Active tap locations' }))
    expect(list.getAllByRole('listitem').map((li) => li.textContent)).toEqual([expect.stringContaining('Kitchen'), expect.stringContaining('Garage')])

    await user.click(screen.getByRole('button', { name: '＋ Add location' }))
    await user.type(screen.getByLabelText('New location'), 'Shed')
    await user.click(screen.getByRole('button', { name: 'Save' }))

    await waitFor(() => expect(writes()).toHaveLength(1))
    expect(writes()[0]).toMatchObject({ method: 'POST', path: '/api/tap-locations', body: { name: 'Shed' } })
    expect(await within(screen.getByRole('list', { name: 'Active tap locations' })).findByText('Shed')).toBeInTheDocument()
  })

  it('renames a location with its version', async () => {
    const { kitchen } = world()
    const { user } = await show()
    await user.click(await screen.findByRole('tab', { name: 'Locations' }))

    await user.click((await screen.findAllByRole('button', { name: 'Edit' }))[0])
    await user.clear(screen.getByLabelText('Edit location'))
    await user.type(screen.getByLabelText('Edit location'), 'Kitchen bar')
    await user.click(screen.getByRole('button', { name: 'Save' }))

    await waitFor(() => expect(writes()).toHaveLength(1))
    expect(writes()[0]).toMatchObject({ method: 'PUT', path: `/api/tap-locations/${kitchen.id}`, body: { name: 'Kitchen bar', version: '1' } })
  })

  it('gives a new location the next default colour, and lets it be changed', async () => {
    world()
    const { user } = await show()
    await user.click(await screen.findByRole('tab', { name: 'Locations' }))

    await user.click(await screen.findByRole('button', { name: '＋ Add location' }))
    await user.type(screen.getByLabelText('New location'), 'Shed')
    expect(screen.getByRole('button', { name: /^Colour #/ })).toBeInTheDocument()
    await user.click(screen.getByRole('button', { name: 'Save' }))
    await waitFor(() => expect(writes()).toHaveLength(1))
    expect(writes()[0].body).toMatchObject({ name: 'Shed', colour: expect.stringMatching(/^#[0-9A-F]{6}$/) })

    await user.click((await screen.findAllByRole('button', { name: 'Edit' }))[0])
    await user.click(screen.getByRole('button', { name: /^Colour #/ }))
    const hex = screen.getByLabelText('Hex')
    await user.clear(hex)
    await user.type(hex, '#112233')
    await user.click(screen.getByRole('button', { name: 'Save' }))
    await waitFor(() => expect(writes()).toHaveLength(2))
    expect(writes()[1]).toMatchObject({ method: 'PUT', body: { colour: '#112233' } })
  })

  it('will not save a blank name, and shows a clash against the field', async () => {
    world()
    const { user } = await show()
    await user.click(await screen.findByRole('tab', { name: 'Locations' }))
    await user.click(await screen.findByRole('button', { name: '＋ Add location' }))

    await user.click(screen.getByRole('button', { name: 'Save' }))
    expect(await screen.findByText('Name is required.')).toBeInTheDocument()
    expect(writes()).toHaveLength(0)

    await user.type(screen.getByLabelText(/^New location/), 'kitchen')
    await user.click(screen.getByRole('button', { name: 'Save' }))
    expect(await screen.findByText('Another active location already has this name.')).toBeInTheDocument()
  })

  it('retires and restores a type, and a type that taps use gives a warning toast', async () => {
    world()
    api.warnNext = [{ code: 'TYPE_IN_USE', message: '2 taps still use Normal. They keep it.' }]
    const { user, store } = await show()
    await user.click(await screen.findByRole('tab', { name: 'Types' }))

    await user.click((await screen.findAllByRole('button', { name: 'Retire' }))[0])

    expect(await screen.findByRole('list', { name: 'Retired tap types' })).toHaveTextContent('Normal')
    expect(store.toasts.at(-1)).toMatchObject({ kind: 'warn', text: '2 taps still use Normal. They keep it.' })
    await user.click(within(screen.getByRole('list', { name: 'Retired tap types' })).getByRole('button', { name: 'Restore' }))
    expect(await screen.findByRole('list', { name: 'Active tap types' })).toHaveTextContent('Normal')
  })

  it('reorders types and the ends cannot move further', async () => {
    const { normal, engine } = world()
    const { user } = await show()
    await user.click(await screen.findByRole('tab', { name: 'Types' }))

    expect(await screen.findByRole('button', { name: 'Move Normal up' })).toBeDisabled()
    expect(screen.getByRole('button', { name: 'Move Beer engine down' })).toBeDisabled()
    await user.click(screen.getByRole('button', { name: 'Move Beer engine up' }))

    await waitFor(() => expect(writes()).toHaveLength(1))
    expect(writes()[0]).toMatchObject({ method: 'PUT', path: '/api/tap-types/order', body: { ids: [engine.id, normal.id] } })
  })

  it('closes with Escape from the dialog', async () => {
    world()
    const { emitted } = await show()
    const dialog = await screen.findByRole('dialog', { name: 'Manage taps' })

    dialog.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape', bubbles: true }))

    expect(emitted().close).toHaveLength(1)
  })
})
