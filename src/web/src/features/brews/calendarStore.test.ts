import { createPinia, setActivePinia } from 'pinia'
import { http, HttpResponse } from 'msw'
import { beforeEach, describe, expect, it } from 'vitest'
import { mockBrewApi, type BrewMock } from '../../test/brewMock'
import { defaultSettings, mockApi } from '../../test/helpers'
import { server } from '../../test/setup'
import { useSettingsStore } from '../settings/settingsStore'
import { useCalendarStore } from './calendarStore'

let api: BrewMock

async function setup() {
  setActivePinia(createPinia())
  mockApi()
  api = mockBrewApi('2026-11-18')
  await useSettingsStore().load()
  const store = useCalendarStore()
  store.initialise('2026-11-18')
  return store
}

beforeEach(() => {
  localStorage.clear()
})

describe('loading and the range', () => {
  it('loads the 12-week window around today by default', async () => {
    const store = await setup()
    api.addFermenter('Bucket A')

    await store.load()

    expect(store.range).toEqual({ from: '2026-10-19', to: '2027-01-04', weekCount: 12 })
    expect(store.calendar?.weeks).toHaveLength(12)
    expect(store.currentWeek).toBe('2026-11-16')
    expect(store.fermenters.map((f) => f.name)).toEqual(['Bucket A'])
  })

  it('uses the default range from settings when the browser has no remembered one', async () => {
    setActivePinia(createPinia())
    mockApi({ 'calendar.default_range': 'quarter' })
    mockBrewApi()
    await useSettingsStore().load()
    const store = useCalendarStore()

    store.initialise('2026-11-18')

    expect(store.kind).toBe('quarter')
  })

  it('remembers the last range chosen in the browser, and that wins over the setting', async () => {
    const store = await setup()
    await store.setRange('year')
    expect(localStorage.getItem('brewtrack.calendar.range')).toBe('year')

    setActivePinia(createPinia())
    mockApi({ 'calendar.default_range': 'month' })
    await useSettingsStore().load()
    const fresh = useCalendarStore()
    fresh.initialise('2026-11-18')

    expect(fresh.kind).toBe('year')
  })

  it('ignores a remembered range it does not understand', async () => {
    localStorage.setItem('brewtrack.calendar.range', 'decade')

    const store = await setup()

    expect(store.kind).toBe('12w')
  })

  it('moves the window one week with previous and next, and back with Today, and refetches each time', async () => {
    const store = await setup()
    await store.load()

    await store.shift(1)
    expect(store.range.from).toBe('2026-10-26')
    await store.shift(-1)
    await store.shift(-1)
    expect(store.range.from).toBe('2026-10-12')
    await store.goToToday('2026-11-18')
    expect(store.range.from).toBe('2026-10-19')
    expect(store.calendar?.from).toBe('2026-10-19')
  })

  it('shows a load error and keeps nothing stale on failure', async () => {
    const store = await setup()
    server.use(http.get('*/api/calendar', () => HttpResponse.json({ code: 'INTERNAL_ERROR', title: 'Unexpected error' }, { status: 500 })))

    await store.load()

    expect(store.loadError).toBe('Unexpected error')
    expect(store.loading).toBe(false)
  })

  it('ignores a slow response that arrives after a newer one', async () => {
    const store = await setup()
    api.addFermenter('Bucket A')
    let release!: () => void
    const gate = new Promise<void>((resolve) => (release = resolve))
    let first = true
    server.use(
      http.get('*/api/calendar', async ({ request }) => {
        const url = new URL(request.url)
        const slow = first
        first = false
        if (slow) await gate
        return HttpResponse.json({
          from: url.searchParams.get('from'), to: url.searchParams.get('to'), weeks: [], fermenters: [{ name: slow ? 'stale' : 'fresh' }],
          brews: [], overlaps: [], unscheduled: [], unscheduledCount: 0, layers: { deadlines: [] },
        })
      }),
    )

    const slowLoad = store.load()
    await store.shift(1)
    release()
    await slowLoad

    expect(store.fermenters.map((f) => f.name)).toEqual(['fresh'])
  })
})

describe('commands', () => {
  it('a move is applied at once, sent with a command id, and reloaded from the server', async () => {
    const store = await setup()
    const bucket = api.addFermenter('Bucket A')
    const conical = api.addFermenter('Conical 1')
    const brew = api.addBrew('Pale Ale', { fermenter: bucket, start: '2026-11-23', weeks: 3 })
    await store.load()

    const pending = store.moveBrew(store.brews[0], conical.id, '2026-12-07')
    expect(store.brews[0]).toMatchObject({ fermenterId: conical.id, startWeek: '2026-12-07', endWeek: '2026-12-28' })   // optimistic
    const result = await pending

    expect(result?.data.startWeek).toBe('2026-12-07')
    expect(api.calls.at(-1)).toMatchObject({ method: 'POST', path: `/api/brews/${brew.id}/move`, body: { fermenterId: conical.id, startWeek: '2026-12-07', version: '1' } })
    expect(api.calls.at(-1)?.commandId).toMatch(/^[0-9a-f-]{36}$/)
    expect(store.brews[0].version).toBe('2')   // reloaded
    expect(store.undoStack).toHaveLength(1)
  })

  it('a resize sends the new start and length', async () => {
    const store = await setup()
    const bucket = api.addFermenter('Bucket A')
    const brew = api.addBrew('Pale Ale', { fermenter: bucket, start: '2026-11-23', weeks: 3 })
    await store.load()

    await store.resizeBrew(store.brews[0], '2026-11-16', 4)

    expect(api.calls.at(-1)?.body).toEqual({ startWeek: '2026-11-16', durationWeeks: 4, version: '1' })
    expect(api.brews.find((b) => b.id === brew.id)).toMatchObject({ startWeek: '2026-11-16', durationWeeks: 4 })
  })

  it('shows an overlap warning as a toast with an Undo for that command', async () => {
    const store = await setup()
    const bucket = api.addFermenter('Bucket A')
    api.addBrew('Saison', { fermenter: bucket, start: '2026-11-23', weeks: 3 })
    await store.load()

    const result = await store.createBrew({ name: 'Pale Ale', fermenterId: bucket.id, startWeek: '2026-12-07', durationWeeks: 2 })

    expect(store.toasts).toHaveLength(1)
    expect(store.toasts[0]).toMatchObject({ kind: 'warn', text: 'Pale Ale overlaps Saison in Bucket A.', undoCommandId: result!.commandId })
    expect(store.overlapCount).toBe(1)
  })

  it('a failed command is rolled back, says why, and leaves nothing on the undo stack', async () => {
    const store = await setup()
    const bucket = api.addFermenter('Bucket A')
    const retired = api.addFermenter('Old', { retiredAt: '2026-01-01T00:00:00Z' })
    api.addBrew('Pale Ale', { fermenter: bucket, start: '2026-11-23', weeks: 3 })
    await store.load()

    const result = await store.moveBrew(store.brews[0], retired.id, '2026-12-07')

    expect(result).toBeNull()
    expect(store.brews[0].fermenterId).toBe(bucket.id)   // back where it was
    expect(store.toasts[0]).toMatchObject({ kind: 'error', text: 'Fermenter is retired' })
    expect(store.undoStack).toEqual([])
  })

  it('an edit conflict says it was changed elsewhere and offers a reload', async () => {
    const store = await setup()
    const bucket = api.addFermenter('Bucket A')
    api.addBrew('Pale Ale', { fermenter: bucket, start: '2026-11-23', weeks: 3 })
    await store.load()
    api.brews[0].version = '9'   // someone else saved in the meantime

    const result = await store.resizeBrew(store.brews[0], '2026-11-23', 5)

    expect(result).toBeNull()
    expect(store.toasts[0]).toMatchObject({ kind: 'error', reload: true })
    expect(store.toasts[0].text).toContain('changed elsewhere')
    expect(store.brews[0].durationWeeks).toBe(3)
    expect(store.brews[0].version).toBe('9')   // the latest was fetched
  })

  it('a dropped connection is reported plainly and the screen is restored', async () => {
    const store = await setup()
    const bucket = api.addFermenter('Bucket A')
    api.addBrew('Pale Ale', { fermenter: bucket, start: '2026-11-23', weeks: 3 })
    await store.load()
    server.use(http.post('*/api/brews/:id/resize', () => HttpResponse.error()))

    await store.resizeBrew(store.brews[0], '2026-11-23', 6)

    expect(store.toasts[0]).toMatchObject({ kind: 'error', text: 'Cannot reach BrewTrack.' })
    expect(store.brews[0].durationWeeks).toBe(3)
  })

  it('delete has no confirmation, only a toast with Undo, and clears the selection', async () => {
    const store = await setup()
    const bucket = api.addFermenter('Bucket A')
    api.addBrew('Pale Ale', { fermenter: bucket, start: '2026-11-23', weeks: 3 })
    await store.load()
    store.select(store.brews[0].id)

    const result = await store.deleteBrew(store.brews[0])

    expect(store.brews).toEqual([])
    expect(store.selectedId).toBeNull()
    expect(store.toasts).toEqual([expect.objectContaining({ text: 'Deleted Pale Ale.', undoCommandId: result!.commandId })])
  })

  it('unscheduling puts the brew in the unscheduled list', async () => {
    const store = await setup()
    const bucket = api.addFermenter('Bucket A')
    api.addBrew('Pale Ale', { fermenter: bucket, start: '2026-11-23', weeks: 3 })
    await store.load()

    await store.unscheduleBrew(store.brews[0])

    expect(store.brews).toEqual([])
    expect(store.unscheduled.map((b) => b.name)).toEqual(['Pale Ale'])
  })

  it('duplicate adds a copy', async () => {
    const store = await setup()
    const bucket = api.addFermenter('Bucket A')
    api.addBrew('Pale Ale', { fermenter: bucket, start: '2026-11-23', weeks: 3 })
    await store.load()

    await store.duplicateBrew(store.brews[0])

    expect(store.brews.map((b) => [b.name, b.startWeek])).toEqual([['Pale Ale', '2026-11-23'], ['Pale Ale (copy)', '2026-12-14']])
  })

  it('fermenter commands reload the calendar', async () => {
    const store = await setup()
    await store.load()

    await store.createFermenter({ name: 'Conical 1', type: 'conical', capacityL: 60, pressureCapable: true, tempControlled: true })
    expect(store.fermenters.map((f) => f.name)).toEqual(['Conical 1'])

    await store.updateFermenter(store.fermenters[0], { name: 'Conical One', type: 'conical', capacityL: 60, pressureCapable: true, tempControlled: true })
    expect(store.fermenters[0].name).toBe('Conical One')

    await store.reorderFermenters([store.fermenters[0].id])
    expect(api.calls.at(-1)?.body).toEqual({ ids: [store.fermenters[0].id] })
  })

  it('a duplicate fermenter name is reported with the server message', async () => {
    const store = await setup()
    api.addFermenter('Bucket A')
    await store.load()

    const result = await store.createFermenter({ name: 'bucket a', type: 'bucket', capacityL: 25, pressureCapable: false, tempControlled: false })

    expect(result).toBeNull()
    expect(store.toasts[0].text).toBe('Name already used')
  })

  it('selection can be set and cleared, and finds unscheduled brews too', async () => {
    const store = await setup()
    api.addBrew('Floating')
    await store.load()

    store.select(store.unscheduled[0].id)
    expect(store.selectedBrew?.name).toBe('Floating')
    store.select(null)
    expect(store.selectedBrew).toBeNull()
  })

  it('toasts can be dismissed', async () => {
    const store = await setup()
    const id = store.pushToast({ kind: 'info', text: 'hello' })

    store.dismissToast(id)

    expect(store.toasts).toEqual([])
  })
})

describe('undo and redo', () => {
  async function withMovedBrew() {
    const store = await setup()
    const bucket = api.addFermenter('Bucket A')
    const conical = api.addFermenter('Conical 1')
    api.addBrew('Pale Ale', { fermenter: bucket, start: '2026-11-23', weeks: 3 })
    await store.load()
    await store.moveBrew(store.brews[0], conical.id, '2026-12-07')
    return { store, bucket, conical }
  }

  it('starts with nothing to undo or redo', async () => {
    const store = await setup()

    expect(store.canUndo).toBe(false)
    expect(store.canRedo).toBe(false)
    expect(await store.undo()).toBe(false)
    expect(await store.redo()).toBe(false)
  })

  it('undo puts the brew back and enables redo, and redo moves it again', async () => {
    const { store, bucket, conical } = await withMovedBrew()
    expect(store.canUndo).toBe(true)

    await store.undo()
    expect(store.brews[0]).toMatchObject({ fermenterId: bucket.id, startWeek: '2026-11-23' })
    expect(store.canUndo).toBe(false)
    expect(store.canRedo).toBe(true)

    await store.redo()
    expect(store.brews[0]).toMatchObject({ fermenterId: conical.id, startWeek: '2026-12-07' })
    expect(store.canUndo).toBe(true)
    expect(store.canRedo).toBe(false)
  })

  it('redo asks the server to undo the undo', async () => {
    const { store } = await withMovedBrew()
    const moveId = store.undoStack[0]
    await store.undo()
    const undoId = store.redoStack[0]

    await store.redo()

    const paths = api.calls.map((c) => c.path)
    expect(paths.at(-2)).toBe(`/api/commands/${moveId}/undo`)
    expect(paths.at(-1)).toBe(`/api/commands/${undoId}/undo`)
  })

  it('a new command clears the redo stack', async () => {
    const { store } = await withMovedBrew()
    await store.undo()
    expect(store.canRedo).toBe(true)

    await store.resizeBrew(store.brews[0], '2026-11-23', 5)

    expect(store.canRedo).toBe(false)
  })

  it('the stacks start empty again after a reload of the page (session only)', async () => {
    await withMovedBrew()

    setActivePinia(createPinia())
    const fresh = useCalendarStore()

    expect(fresh.undoStack).toEqual([])
    expect(fresh.canUndo).toBe(false)
  })

  it('an undo the server refuses leaves the stack, says it was changed elsewhere and offers a reload', async () => {
    const { store } = await withMovedBrew()
    api.failNext = null
    server.use(http.post('*/api/commands/:id/undo', () =>
      HttpResponse.json({ code: 'UNDO_CONFLICT', title: 'Cannot undo', status: 409 }, { status: 409 })))

    const ok = await store.undo()

    expect(ok).toBe(false)
    expect(store.undoStack).toEqual([])
    expect(store.toasts.at(-1)).toMatchObject({ kind: 'error', reload: true })
    expect(store.toasts.at(-1)?.text).toContain('changed elsewhere')
  })

  it('a toast can undo a specific command', async () => {
    const store = await setup()
    const bucket = api.addFermenter('Bucket A')
    await store.load()
    const created = await store.createBrew({ name: 'Pale Ale', fermenterId: bucket.id, startWeek: '2026-11-23', durationWeeks: 3 })

    await store.undo(created!.commandId)

    expect(store.brews).toEqual([])
  })

  it('the buttons are disabled while a command is in flight', async () => {
    const { store } = await withMovedBrew()
    let release!: () => void
    const gate = new Promise<void>((resolve) => (release = resolve))
    server.use(http.post('*/api/brews/:id/resize', async () => {
      await gate
      return HttpResponse.json({ commandId: 'c', data: {}, warnings: [] })
    }))

    const pending = store.resizeBrew(store.brews[0], '2026-12-07', 4)
    expect(store.busy).toBe(true)
    expect(store.canUndo).toBe(false)
    release()
    await pending
    expect(store.busy).toBe(false)
  })
})

describe('settings feed the defaults', () => {
  it('has a default duration of 3 weeks in the mock settings', () => {
    expect(defaultSettings['calendar.default_duration_weeks']).toBe(3)
  })
})
