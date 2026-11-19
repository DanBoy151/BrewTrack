import { createPinia, setActivePinia } from 'pinia'
import { beforeEach, describe, expect, it } from 'vitest'
import { mockApi } from '../../test/helpers'
import { mockKegApi, type KegMock } from '../../test/kegMock'
import { defaultGridStart, useKegStore } from './kegStore'

let api: KegMock

function store() {
  setActivePinia(createPinia())
  const s = useKegStore()
  s.initialise('2026-11-18')
  return s
}

beforeEach(() => {
  mockApi()
  api = mockKegApi('2026-11-18')
})

describe('the window', () => {
  it('starts one week before the current one, so this week is the second column', () => {
    expect(defaultGridStart('2026-11-18')).toBe('2026-11-09')   // Wednesday 18 Nov is in the week of Monday 16 Nov
    expect(defaultGridStart('2026-11-16')).toBe('2026-11-09')
    expect(defaultGridStart('2027-01-04')).toBe('2026-12-28')   // across the ISO year boundary
  })

  it('loads eight weeks and knows which is current', async () => {
    api.addKeg('Keg 01')
    const s = store()

    await s.load()

    expect(s.weeks.map((w) => w.isoWeek)).toEqual([46, 47, 48, 49, 50, 51, 52, 53])
    expect(s.currentWeek).toBe('2026-11-16')
    expect(s.rows.map((r) => r.keg.name)).toEqual(['Keg 01'])
  })

  it('moves by weeks and goes back to today', async () => {
    const s = store()
    await s.load()

    await s.shift(4)
    expect(s.from).toBe('2026-12-07')
    expect(s.weeks[0].isoWeek).toBe(50)
    expect(s.currentWeek).toBeNull()   // this week has scrolled out of view

    await s.shift(-8)
    expect(s.from).toBe('2026-10-12')
    await s.goToToday('2026-11-18')
    expect(s.from).toBe('2026-11-09')
    expect(s.currentWeek).toBe('2026-11-16')
  })

  it('shows a retired keg only while it holds beer in view, unless asked for', async () => {
    const gone = api.addKeg('Gone', { retiredAt: '2026-10-01T00:00:00Z' })
    const holding = api.addKeg('Holding', { retiredAt: '2026-10-01T00:00:00Z' })
    api.addFill(holding, 'Stout', '2026-11-16')
    api.addKeg('Active')
    const s = store()
    await s.load()

    expect(s.rows.map((r) => r.keg.name).sort()).toEqual(['Active', 'Holding'])

    await s.setShowRetired(true)
    expect(s.rows.map((r) => r.keg.name).sort()).toEqual(['Active', 'Gone', 'Holding'])
    expect(gone.retiredAt).not.toBeNull()
  })

  it('counts overdue loans', async () => {
    const a = api.addKeg('A')
    api.addLoan(a, 'Sam', { overdue: true })
    api.addLoan(api.addKeg('B'), 'Alex')
    const s = store()
    await s.load()

    expect(s.overdueCount).toBe(1)
  })

  it('keeps only the newest of two overlapping loads', async () => {
    api.addKeg('Keg 01')
    const s = store()

    await Promise.all([s.load(), s.shift(4)])

    expect(s.from).toBe('2026-12-07')
    expect(s.weeks[0].weekStart).toBe('2026-12-07')
  })
})

describe('commands', () => {
  it('creating a keg sends the fields with a command id, reloads and can be undone', async () => {
    const s = store()
    await s.load()

    const result = await s.createKeg({ name: 'Keg 01', volumeL: 19, type: 'corny', notes: null })

    expect(result?.data.name).toBe('Keg 01')
    expect(api.calls[0]).toMatchObject({ method: 'POST', path: '/api/kegs', body: { name: 'Keg 01', volumeL: 19, type: 'corny', notes: null } })
    expect(api.calls[0].commandId).toMatch(/^[0-9a-f-]{36}$/)
    expect(s.rows.map((r) => r.keg.name)).toEqual(['Keg 01'])
    expect(s.canUndo).toBe(true)

    await s.undo()
    expect(s.rows).toEqual([])
    expect(s.canRedo).toBe(true)
  })

  it('updates, retires, restores and reorders a keg with its version', async () => {
    const a = api.addKeg('A')
    const b = api.addKeg('B')
    const s = store()
    await s.load()

    await s.updateKeg(a, { name: 'A2', volumeL: 20, type: 'sanke' })
    expect(api.calls.at(-1)).toMatchObject({ method: 'PUT', path: `/api/kegs/${a.id}`, body: { name: 'A2', version: '1' } })

    await s.retireKeg(b)
    expect(api.calls.at(-1)).toMatchObject({ path: `/api/kegs/${b.id}/retire`, body: { version: '1' } })
    await s.restoreKeg(api.kegs[1])
    expect(api.calls.at(-1)).toMatchObject({ path: `/api/kegs/${b.id}/restore`, body: { version: '2' } })

    await s.reorderKegs([b.id, a.id])
    expect(api.calls.at(-1)).toMatchObject({ method: 'PUT', path: '/api/kegs/order', body: { ids: [b.id, a.id] } })
    expect(s.rows.map((r) => r.keg.name)).toEqual(['B', 'A2'])
  })

  it('records a fill with the status asked for and fills in the optional fields', async () => {
    const keg = api.addKeg('Keg 01')
    const s = store()
    await s.load()

    await s.createFill({ kegId: keg.id, label: 'House Pale', volumeL: 18, filledWeek: '2026-11-16' }, 'filled')

    expect(api.calls[0].body).toMatchObject({
      kegId: keg.id, label: 'House Pale', brewId: null, volumeL: 18, filledWeek: '2026-11-16', expectedEmptyWeek: null, status: 'filled', notes: null,
    })
    expect(s.rows[0].cells[1]).toMatchObject({ state: 'newlyFilled', beer: 'House Pale' })
  })

  it('edits, empties and removes a fill, and removing offers Undo in a toast', async () => {
    const keg = api.addKeg('Keg 01')
    const fill = api.addFill(keg, 'Stout', '2026-11-16', { status: 'planned' })
    const s = store()
    await s.load()

    await s.updateFill(fill, { kegId: keg.id, label: 'Stout', volumeL: 19, filledWeek: '2026-11-16' }, 'filled')
    expect(api.calls.at(-1)).toMatchObject({ method: 'PUT', body: { status: 'filled', emptiedWeek: null, version: '1' } })

    await s.emptyFill(api.fills[0], '2026-11-23')
    expect(api.calls.at(-1)).toMatchObject({ path: `/api/keg-fills/${fill.id}/empty`, body: { emptiedWeek: '2026-11-23', version: '2' } })

    const removed = await s.deleteFill(api.fills[0])
    expect(api.calls.at(-1)).toMatchObject({ method: 'DELETE', query: { version: '3' } })
    expect(s.toasts.at(-1)).toMatchObject({ kind: 'info', undoCommandId: removed!.commandId })
    expect(api.fills).toEqual([])
  })

  it('loans a keg out, edits the loan and marks it returned', async () => {
    const keg = api.addKeg('Keg 01')
    const s = store()
    await s.load()

    const loan = await s.loanKeg(keg, { borrower: 'Sam', dateOut: '2026-11-10', expectedReturn: '2026-12-01' })
    expect(api.calls.at(-1)).toMatchObject({ path: `/api/kegs/${keg.id}/loans`, body: { borrower: 'Sam', notes: null } })
    expect(s.rows[0].loan?.borrower).toBe('Sam')

    await s.updateLoan(loan!.data, { borrower: 'Sam B', dateOut: '2026-11-10', expectedReturn: '2026-12-08' })
    expect(api.calls.at(-1)).toMatchObject({ method: 'PUT', body: { borrower: 'Sam B', expectedReturn: '2026-12-08', version: '1' } })

    await s.returnLoan(api.loans[0])
    expect(api.calls.at(-1)).toMatchObject({ path: `/api/keg-loans/${loan!.data.id}/return`, body: { returnedOn: null, version: '2' } })
    expect(s.rows[0].loan).toBeNull()
  })

  it('refuses a second loan and shows why', async () => {
    const keg = api.addKeg('Keg 01')
    api.addLoan(keg, 'Sam')
    const s = store()
    await s.load()

    const result = await s.loanKeg(keg, { borrower: 'Alex', dateOut: '2026-11-10', expectedReturn: '2026-12-01' })

    expect(result).toBeNull()
    expect(s.toasts.at(-1)).toMatchObject({ kind: 'error', text: 'Keg is already out' })
  })

  it('shows a conflict from a stale version and offers a reload', async () => {
    const keg = api.addKeg('Keg 01')
    const s = store()
    await s.load()
    keg.version = '5'   // someone else changed it

    await s.updateKeg({ ...keg, version: '1' }, { name: 'Mine', volumeL: 19, type: 'corny' })

    expect(s.toasts.at(-1)).toMatchObject({ kind: 'error', reload: true })
    expect(s.rows[0].keg.name).toBe('Keg 01')
  })

  it('warnings from a fill become toasts with Undo', async () => {
    const keg = api.addKeg('Keg 01')
    api.warnNext = [{ code: 'KEG_FILL_OVERLAP', message: 'Keg 01 already has Stout in W47.' }]
    const s = store()
    await s.load()

    const result = await s.createFill({ kegId: keg.id, label: 'Pale', volumeL: 19, filledWeek: '2026-11-16' })

    expect(s.toasts).toEqual([expect.objectContaining({ kind: 'warn', text: 'Keg 01 already has Stout in W47.', undoCommandId: result!.commandId })])
  })

  it('reports a load failure instead of crashing', async () => {
    const s = store()
    api.failNext = null
    const { server } = await import('../../test/setup')
    const { http, HttpResponse } = await import('msw')
    server.use(http.get('*/api/keg-grid', () => HttpResponse.json({ title: 'down' }, { status: 500 })))

    await s.load()

    expect(s.loadError).not.toBeNull()
    expect(s.grid).toBeNull()
    expect(s.loading).toBe(false)
  })
})
