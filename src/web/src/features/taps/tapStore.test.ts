import { createPinia, setActivePinia } from 'pinia'
import { beforeEach, describe, expect, it } from 'vitest'
import { mockApi } from '../../test/helpers'
import { mockKegApi, type KegMock } from '../../test/kegMock'
import { useTapStore } from './tapStore'

let api: KegMock

function store() {
  setActivePinia(createPinia())
  return useTapStore()
}

/** A kitchen with two taps, two filled kegs and a brew to queue. */
function setup() {
  const kitchen = api.addLocation('Kitchen')
  api.addType('Normal')
  const tap1 = api.addTap('Tap 1', kitchen)
  const tap2 = api.addTap('Tap 2', kitchen)
  const stout = api.addFill(api.addKeg('Keg 01'), 'Winter Stout', '2026-11-09')
  const pale = api.addFill(api.addKeg('Keg 02'), 'House Pale', '2026-11-09')
  return { kitchen, tap1, tap2, stout, pale, brew: api.addBrew('IPA') }
}

beforeEach(() => {
  mockApi()
  api = mockKegApi('2026-11-18')
})

describe('the board', () => {
  it('loads locations, taps, what is on them and what is queued', async () => {
    const { tap1, tap2, stout, brew } = setup()
    api.assign(tap1, stout)
    api.queueBrew(tap2, brew, { brewState: 'fermenting' })
    const s = store()

    await s.load()

    expect(s.locations.map((l) => l.name)).toEqual(['Kitchen'])
    expect(s.tapCount).toBe(2)
    expect(s.allTaps[0].current?.beer.name).toBe('Winter Stout')
    expect(s.allTaps[1].queue.map((q) => q.beerName)).toEqual(['IPA'])
  })

  it('lists the kegs that could go on a tap, filled before planned, saying which are on a tap', async () => {
    const { tap1, stout, pale } = setup()
    api.addFill(api.kegs[0], 'Old', '2026-09-07', { status: 'emptied', emptiedWeek: '2026-10-05' })
    api.addFill(api.addKeg('Keg 03'), 'Next up', '2026-12-01', { status: 'planned' })
    api.assign(tap1, stout)
    const s = store()

    await s.load()

    expect(s.available.map((a) => a.fill.beer)).toEqual(['Winter Stout', 'House Pale', 'Next up'])   // emptied is left out
    expect(s.available[0].onTap).toEqual({ id: tap1.id, name: 'Tap 1' })
    expect(s.available[1].onTap).toBeNull()
    expect(s.available.find((a) => a.fill.id === pale.id)?.kegName).toBe('Keg 02')
  })

  it('reports a load failure', async () => {
    const { server } = await import('../../test/setup')
    const { http, HttpResponse } = await import('msw')
    server.use(http.get('*/api/tap-board', () => HttpResponse.json({ title: 'down' }, { status: 500 })))
    const s = store()

    await s.load()

    expect(s.loadError).not.toBeNull()
    expect(s.board).toBeNull()
  })
})

describe('putting kegs on taps', () => {
  it('assigns with replace on by default and reloads the board', async () => {
    const { tap1, stout } = setup()
    const s = store()
    await s.load()

    const result = await s.assign(tap1.id, stout.id)

    expect(api.calls[0]).toMatchObject({ method: 'POST', path: `/api/taps/${tap1.id}/assign`, body: { kegFillId: stout.id, replace: true, moveFromTap: null } })
    expect(result?.data.newAssignment.kegFillId).toBe(stout.id)
    expect(s.allTaps[0].current?.beer.name).toBe('Winter Stout')
    expect(s.canUndo).toBe(true)
  })

  it('moves a keg from another tap when told to and refuses when not', async () => {
    const { tap1, tap2, stout } = setup()
    api.assign(tap1, stout)
    const s = store()
    await s.load()

    expect(await s.assign(tap2.id, stout.id)).toBeNull()
    expect(s.toasts.at(-1)).toMatchObject({ kind: 'error', text: 'It is on Tap 1.' })

    await s.assign(tap2.id, stout.id, { moveFromTap: true })
    expect(s.allTaps[0].current).toBeNull()
    expect(s.allTaps[1].current?.beer.name).toBe('Winter Stout')
  })

  it('takes a keg off', async () => {
    const { tap1, stout } = setup()
    api.assign(tap1, stout)
    const s = store()
    await s.load()

    await s.clear(tap1.id)

    expect(api.calls[0].path).toBe(`/api/taps/${tap1.id}/clear`)
    expect(s.allTaps[0].current).toBeNull()
  })

  it('undoes an assignment and redoes it', async () => {
    const { tap1, stout } = setup()
    const s = store()
    await s.load()
    await s.assign(tap1.id, stout.id)

    await s.undo()
    expect(s.allTaps[0].current).toBeNull()
    await s.redo()
    expect(s.allTaps[0].current?.beer.name).toBe('Winter Stout')
  })
})

describe('the queue', () => {
  it('adds a beer with an indicative date, then removes it', async () => {
    const { tap1, brew } = setup()
    const s = store()
    await s.load()

    await s.addToQueue(tap1.id, brew.id, '2026-12-10')
    expect(api.calls[0].body).toMatchObject({ brewId: brew.id, indicativeDate: '2026-12-10', kegFillId: null, notes: null, position: null })
    expect(s.allTaps[0].queue.map((q) => q.beerName)).toEqual(['IPA'])

    await s.removeFromQueue(s.allTaps[0].queue[0])
    expect(api.calls.at(-1)).toMatchObject({ method: 'DELETE', query: { version: '1' } })
    expect(s.allTaps[0].queue).toEqual([])
  })

  it('moves an item up or down by sending the whole new order and ignores the ends', async () => {
    const { tap1 } = setup()
    const [a, b, c] = ['A', 'B', 'C'].map((n) => api.queueBrew(tap1, api.addBrew(n)))
    const s = store()
    await s.load()

    await s.moveQueueItem(s.allTaps[0], c.id, -1)
    expect(api.calls.at(-1)).toMatchObject({ method: 'PUT', path: `/api/taps/${tap1.id}/queue/order`, body: { itemIds: [a.id, c.id, b.id] } })
    expect(s.allTaps[0].queue.map((q) => q.beerName)).toEqual(['A', 'C', 'B'])

    const before = api.calls.length
    await s.moveQueueItem(s.allTaps[0], a.id, -1)   // already first
    await s.moveQueueItem(s.allTaps[0], b.id, 1)    // already last
    expect(api.calls).toHaveLength(before)
  })

  it('changes the indicative date of an item', async () => {
    const { tap1, brew } = setup()
    const item = api.queueBrew(tap1, brew)
    const s = store()
    await s.load()

    await s.updateQueueItem(s.allTaps[0].queue[0], '2027-01-15')

    expect(api.calls[0]).toMatchObject({ method: 'PUT', path: `/api/tap-queue-items/${item.id}`, body: { indicativeDate: '2027-01-15', version: '1' } })
    expect(s.allTaps[0].queue[0].indicativeDate).toBe('2027-01-15')
  })
})

describe('taps, locations and types', () => {
  it('creates, edits, retires, restores and reorders taps', async () => {
    const { kitchen, tap1, tap2 } = setup()
    const s = store()
    await s.load()
    const type = api.types[0]

    await s.createTap({ name: 'Tap 3', locationId: kitchen.id, typeId: type.id })
    expect(api.calls.at(-1)).toMatchObject({ path: '/api/taps', body: { name: 'Tap 3', notes: null } })

    await s.updateTap(tap1, { name: 'Tap One', locationId: kitchen.id, typeId: type.id })
    expect(api.calls.at(-1)).toMatchObject({ method: 'PUT', body: { name: 'Tap One', version: '1' } })

    await s.retireTap(tap2)
    expect(api.calls.at(-1)).toMatchObject({ path: `/api/taps/${tap2.id}/retire` })
    await s.restoreTap(api.taps[1])
    expect(api.calls.at(-1)).toMatchObject({ path: `/api/taps/${tap2.id}/restore`, body: { version: '2' } })

    await s.reorderTaps([{ id: tap2.id, locationId: kitchen.id }, { id: tap1.id, locationId: kitchen.id }])
    expect(api.calls.at(-1)).toMatchObject({ method: 'PUT', path: '/api/taps/order' })
  })

  it('handles locations and types with the same calls', async () => {
    const { kitchen } = setup()
    const s = store()
    await s.load()

    await s.createLookup('location', 'Garage')
    expect(api.calls.at(-1)).toMatchObject({ path: '/api/tap-locations', body: { name: 'Garage' } })
    await s.createLookup('type', 'Nitro')
    expect(api.calls.at(-1)).toMatchObject({ path: '/api/tap-types', body: { name: 'Nitro' } })

    await s.renameLookup('location', kitchen, 'Kitchen bar')
    expect(api.calls.at(-1)).toMatchObject({ method: 'PUT', path: `/api/tap-locations/${kitchen.id}`, body: { name: 'Kitchen bar', version: '1' } })
    await s.retireLookup('type', api.types[1])
    expect(api.calls.at(-1)).toMatchObject({ path: `/api/tap-types/${api.types[1].id}/retire` })
    await s.restoreLookup('type', api.types[1])
    await s.reorderLookups('location', [api.locations[1].id, kitchen.id])
    expect(api.calls.at(-1)).toMatchObject({ method: 'PUT', path: '/api/tap-locations/order' })
  })
})
