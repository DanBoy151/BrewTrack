import { fireEvent, render, screen, waitFor, within } from '@testing-library/vue'
import userEvent from '@testing-library/user-event'
import { createPinia, setActivePinia, type Pinia } from 'pinia'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { mockApi } from '../../test/helpers'
import { mockKegApi, type KegMock } from '../../test/kegMock'
import { useSettingsStore } from '../settings/settingsStore'
import FillDialog from './FillDialog.vue'
import KegManager from './KegManager.vue'
import KegPanel from './KegPanel.vue'
import { type Keg, type KegFill, type KegLoan } from './kegsApi'
import { useKegStore } from './kegStore'
import LoanDialog from './LoanDialog.vue'

let api: KegMock
let pinia: Pinia

async function mount(component: object, props: Record<string, unknown> = {}) {
  const store = useKegStore()
  store.initialise('2026-11-18')
  await store.load()
  const user = userEvent.setup()
  const result = render(component, { props, global: { plugins: [pinia] } })
  return { ...result, store, user }
}

const writes = () => api.calls.filter((c) => c.method !== 'GET')

beforeEach(async () => {
  vi.useFakeTimers({ toFake: ['Date'] })
  vi.setSystemTime(new Date('2026-11-18T09:00:00Z'))
  pinia = createPinia()
  setActivePinia(pinia)
  mockApi()
  api = mockKegApi('2026-11-18')
  await useSettingsStore().load()
})

afterEach(() => vi.useRealTimers())

describe('the fill dialog', () => {
  const brewOf = (name: string, volumeL: number | null = null) => api.addBrew(name, { volumeL, colour: '#5B3A2E' })

  it('starts with the keg’s volume, the chosen week and status planned', async () => {
    const keg = api.addKeg('Keg 01', { volumeL: 19 })
    await mount(FillDialog, { keg, week: '2026-11-30' })

    expect(screen.getByRole('dialog', { name: 'New fill' })).toHaveTextContent('Keg 01')
    expect(screen.getByLabelText(/^Volume/)).toHaveValue('19')
    expect(screen.getByLabelText(/^Filled on/)).toHaveValue('2026-11-30')
    expect(screen.getByRole('radio', { name: 'Planned' })).toBeChecked()
    expect(screen.getByText('Week 49 · Mon 30 Nov')).toBeInTheDocument()
  })

  it('will not save without a beer and says what is missing, sending nothing', async () => {
    const keg = api.addKeg('Keg 01')
    const { user } = await mount(FillDialog, { keg, week: '2026-11-16' })

    await user.click(screen.getByRole('button', { name: 'Add fill' }))

    expect(await screen.findByText('Choose a brew or type the name of the beer.')).toBeInTheDocument()
    expect(writes()).toHaveLength(0)
  })

  it('rejects a volume that is not a positive number', async () => {
    const keg = api.addKeg('Keg 01')
    const { user } = await mount(FillDialog, { keg, week: '2026-11-16' })
    await user.type(screen.getByLabelText('Beer name'), 'Pale')

    for (const bad of ['', '0', '-3', 'lots']) {
      await user.clear(screen.getByLabelText(/^Volume/))
      if (bad) await user.type(screen.getByLabelText(/^Volume/), bad)
      await user.click(screen.getByRole('button', { name: 'Add fill' }))
      expect(await screen.findByText(/Volume must be a number above 0/)).toBeInTheDocument()
    }
    expect(writes()).toHaveLength(0)
  })

  it('saves a typed beer name with the volume, week and status', async () => {
    const keg = api.addKeg('Keg 01')
    const { user, emitted } = await mount(FillDialog, { keg, week: '2026-11-16' })

    await user.type(screen.getByLabelText('Beer name'), 'House Pale')
    await user.clear(screen.getByLabelText(/^Volume/))
    await user.type(screen.getByLabelText(/^Volume/), '18.5')
    await user.click(screen.getByRole('radio', { name: 'Filled' }))
    await user.click(screen.getByRole('button', { name: 'Add fill' }))

    await waitFor(() => expect(emitted().close).toHaveLength(1))
    expect(writes()[0]).toMatchObject({
      method: 'POST', path: '/api/keg-fills',
      body: { kegId: keg.id, label: 'House Pale', brewId: null, volumeL: 18.5, filledWeek: '2026-11-16', expectedEmptyWeek: null, status: 'filled', notes: null },
    })
    expect(writes()[0].commandId).toBeTruthy()
  })

  it('picking a brew hides the name box, uses the brew’s volume and sends the brew id', async () => {
    const keg = api.addKeg('Keg 01', { volumeL: 19 })
    const stout = brewOf('Winter Stout', 17)
    const { user } = await mount(FillDialog, { keg, week: '2026-11-16' })
    await screen.findByRole('option', { name: 'Winter Stout' })

    await user.selectOptions(screen.getByLabelText('Brew'), stout.id)

    expect(screen.queryByLabelText('Beer name')).not.toBeInTheDocument()
    expect(screen.getByLabelText(/^Volume/)).toHaveValue('17')
    await user.click(screen.getByRole('button', { name: 'Add fill' }))
    await waitFor(() => expect(writes()).toHaveLength(1))
    expect(writes()[0].body).toMatchObject({ brewId: stout.id, label: null, volumeL: 17 })
  })

  it('snaps any date to the Monday of its week and says which week that is', async () => {
    const keg = api.addKeg('Keg 01')
    const { user } = await mount(FillDialog, { keg, week: '2026-11-16' })
    await user.type(screen.getByLabelText('Beer name'), 'Pale')

    await fireEvent.update(screen.getByLabelText(/^Filled on/), '2026-11-18')   // a Wednesday
    expect(screen.getByText(/Week 47 · Mon 16 Nov \(the week of 2026-11-18\)/)).toBeInTheDocument()
    await fireEvent.update(screen.getByLabelText(/^Expected empty/), '2026-12-31')   // a Thursday in ISO week 53
    expect(screen.getByText(/Week 53 · Mon 28 Dec/)).toBeInTheDocument()
    await user.click(screen.getByRole('button', { name: 'Add fill' }))

    await waitFor(() => expect(writes()).toHaveLength(1))
    expect(writes()[0].body).toMatchObject({ filledWeek: '2026-11-16', expectedEmptyWeek: '2026-12-28' })
  })

  it('refuses an expected empty week before the fill week', async () => {
    const keg = api.addKeg('Keg 01')
    const { user } = await mount(FillDialog, { keg, week: '2026-11-30' })
    await user.type(screen.getByLabelText('Beer name'), 'Pale')

    await fireEvent.update(screen.getByLabelText(/^Expected empty/), '2026-11-16')
    await user.click(screen.getByRole('button', { name: 'Add fill' }))

    expect(await screen.findByText('Cannot be before the week it is filled.')).toBeInTheDocument()
    expect(writes()).toHaveLength(0)
  })

  it('takes the volume in gallons for imperial users and sends litres', async () => {
    mockApi({ 'units.system': 'imperial' })
    await useSettingsStore().load()
    const keg = api.addKeg('Keg 01', { volumeL: 19 })
    const { user } = await mount(FillDialog, { keg, week: '2026-11-16' })

    expect(screen.getByLabelText(/^Volume \(gal\)/)).toHaveValue('5.02')
    await user.type(screen.getByLabelText('Beer name'), 'Pale')
    await user.clear(screen.getByLabelText(/^Volume/))
    await user.type(screen.getByLabelText(/^Volume/), '5')
    await user.click(screen.getByRole('button', { name: 'Add fill' }))

    await waitFor(() => expect(writes()).toHaveLength(1))
    expect((writes()[0].body as { volumeL: number }).volumeL).toBeCloseTo(18.93, 1)
  })

  it('stays open and keeps what was typed when the server refuses', async () => {
    const keg = api.addKeg('Keg 01')
    const { user, emitted } = await mount(FillDialog, { keg, week: '2026-11-16' })
    await user.type(screen.getByLabelText('Beer name'), 'Pale')
    api.failNext = { status: 409, code: 'KEG_RETIRED', title: 'Keg is retired' }

    await user.click(screen.getByRole('button', { name: 'Add fill' }))

    await waitFor(() => expect(writes()).toHaveLength(1))
    expect(emitted().close).toBeUndefined()
    expect(screen.getByLabelText('Beer name')).toHaveValue('Pale')
  })

  describe('editing', () => {
    async function edit(extra: Partial<KegFill> = {}) {
      const keg = api.addKeg('Keg 01')
      const fill = api.addFill(keg, 'Winter Stout', '2026-11-16', { volumeL: 18, expectedEmptyWeek: '2026-12-14', status: 'filled', notes: 'Cold crashed', ...extra })
      return { keg, fill, ...(await mount(FillDialog, { keg, fill })) }
    }

    it('shows the fill’s values', async () => {
      await edit()

      expect(screen.getByRole('dialog', { name: 'Edit fill' })).toBeInTheDocument()
      expect(screen.getByLabelText('Beer name')).toHaveValue('Winter Stout')
      expect(screen.getByLabelText(/^Volume/)).toHaveValue('18')
      expect(screen.getByLabelText(/^Filled on/)).toHaveValue('2026-11-16')
      expect(screen.getByLabelText(/^Expected empty/)).toHaveValue('2026-12-14')
      expect(screen.getByRole('radio', { name: 'Filled' })).toBeChecked()
      expect(screen.getByLabelText('Notes')).toHaveValue('Cold crashed')
    })

    it('saves changes with the fill’s version', async () => {
      const { user, fill } = await edit()

      await user.clear(screen.getByLabelText(/^Volume/))
      await user.type(screen.getByLabelText(/^Volume/), '16')
      await user.click(screen.getByRole('button', { name: 'Save' }))

      await waitFor(() => expect(writes()).toHaveLength(1))
      expect(writes()[0]).toMatchObject({ method: 'PUT', path: `/api/keg-fills/${fill.id}`, body: { volumeL: 16, status: 'filled', version: '1' } })
    })

    it('can move the status in any direction, asking for the emptied date only when emptied', async () => {
      const { user } = await edit()

      expect(screen.queryByLabelText(/^Emptied \(blank/)).not.toBeInTheDocument()
      await user.click(screen.getByRole('radio', { name: 'Emptied' }))
      expect(screen.getByLabelText(/^Emptied \(blank/)).toBeInTheDocument()
      await fireEvent.update(screen.getByLabelText(/^Emptied \(blank/), '2026-12-02')
      await user.click(screen.getByRole('button', { name: 'Save' }))

      await waitFor(() => expect(writes()).toHaveLength(1))
      expect(writes()[0].body).toMatchObject({ status: 'emptied', emptiedWeek: '2026-11-30' })
    })

    it('marks the fill empty in one step', async () => {
      const { user, fill, emitted } = await edit()

      await user.click(screen.getByRole('button', { name: 'Mark empty' }))

      await waitFor(() => expect(emitted().close).toHaveLength(1))
      expect(writes()[0]).toMatchObject({ method: 'POST', path: `/api/keg-fills/${fill.id}/empty`, body: { version: '1' } })
    })

    it('offers no Mark empty for a fill that is already empty', async () => {
      await edit({ status: 'emptied', emptiedWeek: '2026-11-23' })

      expect(screen.queryByRole('button', { name: 'Mark empty' })).not.toBeInTheDocument()
    })

    it('removes after one confirmation and says Undo is available', async () => {
      const { user, fill, store, emitted } = await edit()

      await user.click(screen.getByRole('button', { name: 'Remove' }))
      expect(screen.getByRole('alertdialog', { name: 'Remove fill' })).toHaveTextContent('You can undo it')
      expect(writes()).toHaveLength(0)
      await user.click(screen.getByRole('button', { name: 'Yes, remove it' }))

      await waitFor(() => expect(emitted().close).toHaveLength(1))
      expect(writes()[0]).toMatchObject({ method: 'DELETE', path: `/api/keg-fills/${fill.id}`, query: { version: '1' } })
      expect(store.toasts.at(-1)).toMatchObject({ kind: 'info', undoCommandId: expect.any(String) })
    })

    it('keeps the dialog open if the fill cannot be removed because it has been on a tap', async () => {
      const { user, fill, emitted } = await edit()
      api.assign(api.addTap('Tap 1', api.addLocation('Kitchen')), fill)

      await user.click(screen.getByRole('button', { name: 'Remove' }))
      await user.click(screen.getByRole('button', { name: 'Yes, remove it' }))

      await waitFor(() => expect(writes()).toHaveLength(1))
      expect(emitted().close).toBeUndefined()
      expect(screen.getByRole('button', { name: 'Remove' })).toBeInTheDocument()   // back to the first step
    })

    it('closes with Escape and the close button', async () => {
      const { user, emitted } = await edit()

      await fireEvent.keyDown(screen.getByRole('dialog', { name: 'Edit fill' }), { key: 'Escape' })
      await user.click(screen.getByRole('button', { name: 'Close' }))

      expect(emitted().close).toHaveLength(2)
    })
  })
})

describe('the loan dialog', () => {
  it('starts with today and three weeks on, and asks for a borrower', async () => {
    const keg = api.addKeg('Keg 01')
    const { user } = await mount(LoanDialog, { keg })

    expect(screen.getByLabelText('Date out')).toHaveValue('2026-11-18')
    expect(screen.getByLabelText('Expected back')).toHaveValue('2026-12-09')
    await user.click(screen.getByRole('button', { name: 'Loan out' }))

    expect(await screen.findByText('Who has the keg?')).toBeInTheDocument()
    expect(writes()).toHaveLength(0)
  })

  it('will not accept a return date before the date out', async () => {
    const keg = api.addKeg('Keg 01')
    const { user } = await mount(LoanDialog, { keg })
    await user.type(screen.getByLabelText('Borrower'), 'Sam')

    await fireEvent.update(screen.getByLabelText('Expected back'), '2026-11-01')
    await user.click(screen.getByRole('button', { name: 'Loan out' }))

    expect(await screen.findByText('Cannot be before the date it went out.')).toBeInTheDocument()
    expect(writes()).toHaveLength(0)
  })

  it('loans the keg out', async () => {
    const keg = api.addKeg('Keg 01')
    const { user, emitted } = await mount(LoanDialog, { keg })

    await user.type(screen.getByLabelText('Borrower'), '  Sam  ')
    await user.click(screen.getByRole('button', { name: 'Loan out' }))

    await waitFor(() => expect(emitted().close).toHaveLength(1))
    expect(writes()[0]).toMatchObject({
      method: 'POST', path: `/api/kegs/${keg.id}/loans`, body: { borrower: 'Sam', dateOut: '2026-11-18', expectedReturn: '2026-12-09', notes: null },
    })
  })

  it('shows the overdue state in words', async () => {
    const keg = api.addKeg('Keg 01')
    const loan = api.addLoan(keg, 'Sam', { overdue: true, daysOverdue: 8, expectedReturn: '2026-11-10' })
    await mount(LoanDialog, { keg, loan })

    expect(screen.getByRole('status')).toHaveTextContent('Overdue by 8 days.')
    expect(screen.getByLabelText('Borrower')).toHaveValue('Sam')
  })

  it('says one day, not one days', async () => {
    const keg = api.addKeg('Keg 01')
    const loan = api.addLoan(keg, 'Sam', { overdue: true, daysOverdue: 1 })
    await mount(LoanDialog, { keg, loan })

    expect(screen.getByRole('status')).toHaveTextContent('Overdue by 1 day.')
  })

  it('marks the loan returned in two steps, with a date that defaults to today', async () => {
    const keg = api.addKeg('Keg 01')
    const loan = api.addLoan(keg, 'Sam')
    const { user, emitted } = await mount(LoanDialog, { keg, loan })

    await user.click(screen.getByRole('button', { name: 'Mark returned' }))
    expect(screen.getByLabelText('Returned on')).toHaveValue('2026-11-18')
    expect(writes()).toHaveLength(0)
    await user.click(screen.getByRole('button', { name: 'Confirm return' }))

    await waitFor(() => expect(emitted().close).toHaveLength(1))
    expect(writes()[0]).toMatchObject({ path: `/api/keg-loans/${loan.id}/return`, body: { returnedOn: '2026-11-18', version: '1' } })
  })

  it('edits the borrower and the date and sends the version', async () => {
    const keg = api.addKeg('Keg 01')
    const loan = api.addLoan(keg, 'Sam')
    const { user } = await mount(LoanDialog, { keg, loan })

    await user.clear(screen.getByLabelText('Borrower'))
    await user.type(screen.getByLabelText('Borrower'), 'Sam B')
    await user.click(screen.getByRole('button', { name: 'Save' }))

    await waitFor(() => expect(writes()).toHaveLength(1))
    expect(writes()[0]).toMatchObject({ method: 'PUT', path: `/api/keg-loans/${loan.id}`, body: { borrower: 'Sam B', version: '1' } })
  })

  it('offers no way to return a loan that is already back', async () => {
    const keg = api.addKeg('Keg 01')
    const loan = api.addLoan(keg, 'Sam', { returnedOn: '2026-11-12' })
    await mount(LoanDialog, { keg, loan })

    expect(screen.queryByRole('button', { name: 'Mark returned' })).not.toBeInTheDocument()
    expect(screen.getByText('Returned on 2026-11-12.')).toBeInTheDocument()
  })

  it('stays open when the keg is already on loan', async () => {
    const keg = api.addKeg('Keg 01')
    api.addLoan(keg, 'Sam')
    const { user, emitted } = await mount(LoanDialog, { keg })
    await user.type(screen.getByLabelText('Borrower'), 'Alex')

    await user.click(screen.getByRole('button', { name: 'Loan out' }))

    await waitFor(() => expect(writes()).toHaveLength(1))
    expect(emitted().close).toBeUndefined()
  })
})

describe('the keg manager', () => {
  it('lists active kegs in order with type and volume, and retired ones apart', async () => {
    api.addKeg('Keg A', { volumeL: 19, type: 'sanke' })
    api.addKeg('Keg B')
    api.addKeg('Old', { retiredAt: '2026-01-01T00:00:00Z' })
    await mount(KegManager)

    const active = within(await screen.findByRole('list', { name: 'Active kegs' }))
    expect(active.getAllByRole('listitem').map((li) => li.textContent)).toEqual([expect.stringContaining('Keg A'), expect.stringContaining('Keg B')])
    expect(active.getByText(/sanke/)).toBeInTheDocument()
    expect(within(screen.getByRole('list', { name: 'Retired kegs' })).getByText('Old')).toBeInTheDocument()
  })

  it('adds a keg, starting from a 19 litre default', async () => {
    const { user } = await mount(KegManager, { startAdding: true })

    const volume = await screen.findByLabelText(/^Volume/)
    expect(volume).toHaveValue('19')
    await user.type(screen.getByLabelText('Name'), 'Keg 07')
    await user.type(screen.getByLabelText('Type'), 'corny pin-lock')
    await user.click(screen.getByRole('button', { name: 'Save' }))

    await waitFor(() => expect(writes()).toHaveLength(1))
    expect(writes()[0]).toMatchObject({ method: 'POST', path: '/api/kegs', body: { name: 'Keg 07', type: 'corny pin-lock', volumeL: 19, notes: null } })
    expect(await screen.findByText('Keg 07')).toBeInTheDocument()
  })

  it('names every missing field and sends nothing', async () => {
    const { user } = await mount(KegManager, { startAdding: true })
    await screen.findByLabelText('Name')
    await user.clear(screen.getByLabelText(/^Volume/))

    await user.click(screen.getByRole('button', { name: 'Save' }))

    expect(await screen.findByText('Name is required.')).toBeInTheDocument()
    expect(screen.getByText('Type is required.')).toBeInTheDocument()
    expect(screen.getByText(/Volume must be a number above 0 L/)).toBeInTheDocument()
    expect(writes()).toHaveLength(0)
  })

  it('shows a name clash against the name field and keeps the form', async () => {
    api.addKeg('Keg 07')
    const { user } = await mount(KegManager, { startAdding: true })
    await user.type(await screen.findByLabelText('Name'), 'keg 07')
    await user.type(screen.getByLabelText('Type'), 'corny')

    await user.click(screen.getByRole('button', { name: 'Save' }))

    expect(await screen.findByText('Another active keg already has this name.')).toBeInTheDocument()
    expect(screen.getByLabelText(/^Name/)).toHaveValue('keg 07')
  })

  it('edits a keg with its version', async () => {
    const keg = api.addKeg('Keg A')
    const { user } = await mount(KegManager)

    await user.click(await screen.findByRole('button', { name: 'Edit' }))
    await user.clear(screen.getByLabelText('Name'))
    await user.type(screen.getByLabelText('Name'), 'Keg Alpha')
    await user.click(screen.getByRole('button', { name: 'Save' }))

    await waitFor(() => expect(writes()).toHaveLength(1))
    expect(writes()[0]).toMatchObject({ method: 'PUT', path: `/api/kegs/${keg.id}`, body: { name: 'Keg Alpha', version: '1' } })
  })

  it('retires with no dialog and restores from the retired list', async () => {
    api.addKeg('Keg A')
    const { user } = await mount(KegManager)

    await user.click(await screen.findByRole('button', { name: 'Retire' }))
    const retired = within(await screen.findByRole('list', { name: 'Retired kegs' }))
    expect(retired.getByText('Keg A')).toBeInTheDocument()

    await user.click(retired.getByRole('button', { name: 'Restore' }))
    expect(await screen.findByRole('list', { name: 'Active kegs' })).toHaveTextContent('Keg A')
    expect(writes().map((w) => w.path.split('/').pop())).toEqual(['retire', 'restore'])
  })

  it('reorders with the arrow buttons, and the ends cannot move further', async () => {
    const a = api.addKeg('Keg A')
    const b = api.addKeg('Keg B')
    const { user } = await mount(KegManager)

    expect(await screen.findByRole('button', { name: 'Move Keg A up' })).toBeDisabled()
    expect(screen.getByRole('button', { name: 'Move Keg B down' })).toBeDisabled()
    await user.click(screen.getByRole('button', { name: 'Move Keg B up' }))

    await waitFor(() => expect(writes()).toHaveLength(1))
    expect(writes()[0]).toMatchObject({ method: 'PUT', path: '/api/kegs/order', body: { ids: [b.id, a.id] } })
    await waitFor(() => expect(within(screen.getByRole('list', { name: 'Active kegs' })).getAllByRole('listitem')[0]).toHaveTextContent('Keg B'))
  })

  it('shows kegs in gallons for imperial users', async () => {
    mockApi({ 'units.system': 'imperial' })
    await useSettingsStore().load()
    api.addKeg('Keg A', { volumeL: 19 })
    await mount(KegManager)

    expect(await screen.findByText(/5.02 gal/)).toBeInTheDocument()
  })

  it('closes with Escape', async () => {
    const { emitted } = await mount(KegManager)
    await screen.findByRole('list', { name: 'Active kegs' })

    await fireEvent.keyDown(screen.getByRole('dialog', { name: 'Kegs' }), { key: 'Escape' })

    expect(emitted().close).toHaveLength(1)
  })
})

describe('the keg panel', () => {
  async function open(keg: Keg) {
    const result = await mount(KegPanel, { keg })
    await screen.findByRole('region', { name: 'Fill history' })
    return result
  }

  it('lists fills newest first with their dates, volume and status', async () => {
    const keg = api.addKeg('Keg 01')
    api.addFill(keg, 'Old Ale', '2026-09-07', { emptiedWeek: '2026-10-05', status: 'emptied' })
    api.addFill(keg, 'Winter Stout', '2026-11-16', { expectedEmptyWeek: '2026-12-14' })
    await open(keg)

    const items = within(screen.getByRole('region', { name: 'Fill history' })).getAllByRole('button').filter((b) => b.classList.contains('fill'))
    expect(items.map((b) => b.textContent)).toEqual([
      expect.stringContaining('Winter Stout'), expect.stringContaining('Old Ale'),
    ])
    expect(items[0]).toHaveTextContent('2026-11-16 to 2026-12-14 · 19 L · filled')
    expect(items[1]).toHaveTextContent('2026-09-07 to 2026-10-05 · 19 L · emptied')
  })

  it('says when nothing has been in the keg', async () => {
    await open(api.addKeg('Keg 01'))

    expect(screen.getByText('Nothing has been in this keg yet.')).toBeInTheDocument()
  })

  it('shows an open loan, with the overdue days, and past loans', async () => {
    const keg = api.addKeg('Keg 01')
    api.addLoan(keg, 'Sam', { overdue: true, daysOverdue: 3 })
    api.addLoan(keg, 'Alex', { dateOut: '2026-09-01', returnedOn: '2026-09-20' })
    await open(keg)

    expect(screen.getByRole('region', { name: 'Loan' })).toHaveTextContent('overdue by 3 days')
    expect(within(screen.getByRole('list', { name: 'Past loans' })).getByText(/Alex/)).toBeInTheDocument()
  })

  it('offers to loan out a keg that is in, and asks the grid to open things', async () => {
    const keg = api.addKeg('Keg 01')
    const fill = api.addFill(keg, 'Winter Stout', '2026-11-16')
    const { user, emitted } = await open(keg)

    await user.click(screen.getByRole('button', { name: 'Loan out…' }))
    await user.click(screen.getByRole('button', { name: 'Record a fill…' }))
    await user.click(screen.getByRole('button', { name: /Winter Stout/ }))

    expect(emitted().loan).toEqual([[null]])
    expect(emitted().newFill).toHaveLength(1)
    expect(emitted().editFill[0]).toEqual([expect.objectContaining({ id: fill.id })])
  })

  it('offers no loan or fill for a retired keg', async () => {
    const keg = api.addKeg('Keg 01', { retiredAt: '2026-10-01T00:00:00Z' })
    await open(keg)

    expect(screen.queryByRole('button', { name: 'Loan out…' })).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Record a fill…' })).not.toBeInTheDocument()
    expect(screen.getByText(/retired/)).toBeInTheDocument()
  })

  it('shows the loan to be opened for editing', async () => {
    const keg = api.addKeg('Keg 01')
    const loan = api.addLoan(keg, 'Sam')
    const { user, emitted } = await open(keg)

    await user.click(screen.getByRole('button', { name: 'Open loan' }))

    expect((emitted().loan[0] as [KegLoan])[0]).toMatchObject({ id: loan.id })
  })
})
