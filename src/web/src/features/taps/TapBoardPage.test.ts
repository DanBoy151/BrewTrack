import { fireEvent, screen, waitFor, within } from '@testing-library/vue'
import userEvent from '@testing-library/user-event'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { mockApi, renderWithApp } from '../../test/helpers'
import { mockKegApi, type KegMock } from '../../test/kegMock'
import TapBoardPage from './TapBoardPage.vue'

/** The tap board against an in-memory API. Today is Wednesday 18 November 2026. */
let api: KegMock

const writes = () => api.calls.filter((c) => c.method !== 'GET')
const card = (name: string) => screen.getByRole('article', { name })
const chip = (name: RegExp | string) => screen.getByRole('button', { name })

async function show() {
  const rendered = await renderWithApp(TapBoardPage, { route: '/taps' })
  await screen.findByRole('heading', { name: 'Taps' })
  return { ...rendered, user: userEvent.setup() }
}

/** A kitchen with two taps and three kegs: Stout (not yet on a tap), Pale and Lager (not on a tap). */
function kitchen() {
  const location = api.addLocation('Kitchen')
  const normal = api.addType('Normal')
  api.addType('Beer engine')
  const tap1 = api.addTap('Tap 1', location, normal)
  const tap2 = api.addTap('Tap 2', location, normal)
  const keg1 = api.addKeg('Keg 01')
  const keg2 = api.addKeg('Keg 02')
  const keg3 = api.addKeg('Keg 03')
  const stout = api.addFill(keg1, 'Winter Stout', '2026-11-09', { colour: '#5B3A2E' })
  const pale = api.addFill(keg2, 'House Pale', '2026-11-09', { colour: '#F2D45C' })
  const lager = api.addFill(keg3, 'Lager', '2026-11-09', { colour: '#E9A23B', status: 'planned' })
  return { location, tap1, tap2, stout, pale, lager }
}

function pointer(type: string, x: number, y: number, pointerType: 'mouse' | 'touch' | 'pen' = 'mouse') {
  const event = new MouseEvent(type, { clientX: x, clientY: y, bubbles: true, cancelable: true, button: 0 })
  Object.defineProperty(event, 'pointerType', { value: pointerType })
  return event
}

/** Press a keg chip, move it, and release it over a tap card (jsdom has no layout, so what is under the pointer is faked). */
function dragTo(from: HTMLElement, over: HTMLElement | null, release = true) {
  document.elementsFromPoint = vi.fn(() => (over ? [over] : []))
  from.dispatchEvent(pointer('pointerdown', 10, 10))
  window.dispatchEvent(pointer('pointermove', 40, 40))
  if (release) window.dispatchEvent(pointer('pointerup', 40, 40))
}

beforeEach(() => {
  vi.useFakeTimers({ toFake: ['Date'] })
  vi.setSystemTime(new Date('2026-11-18T09:00:00Z'))
  mockApi()
  api = mockKegApi('2026-11-18')
})

afterEach(() => {
  vi.useRealTimers()
  delete (document as { elementsFromPoint?: unknown }).elementsFromPoint
})

describe('what it shows', () => {
  it('asks for a first tap when there are none, opening the locations when there is no place for it yet', async () => {
    const { user } = await show()

    expect(await screen.findByRole('heading', { name: 'No taps yet' })).toBeInTheDocument()
    await user.click(screen.getByRole('button', { name: '＋ Add tap' }))

    const dialog = await screen.findByRole('dialog', { name: 'Manage taps' })
    expect(await within(dialog).findByRole('button', { name: '＋ Add location' })).toBeInTheDocument()
  })

  it('tints each tap card with the colour of its location', async () => {
    const kitchenLocation = api.addLocation('Kitchen', '#3A86FF')
    const garageLocation = api.addLocation('Garage', '#FF8C42')
    const normal = api.addType('Normal')
    api.addTap('Tap 1', kitchenLocation, normal)
    api.addTap('Garage tap', garageLocation, normal)
    await show()

    const kitchenCard = await screen.findByRole('article', { name: 'Tap 1' })
    expect(kitchenCard.style.getPropertyValue('--location-colour')).toBe('#3A86FF')
    expect(card('Garage tap').style.getPropertyValue('--location-colour')).toBe('#FF8C42')
    expect(kitchenCard).toHaveClass('tinted')
  })

  it('groups taps under their locations, in order', async () => {
    const kitchenLocation = api.addLocation('Kitchen')
    const garage = api.addLocation('Garage')
    const normal = api.addType('Normal')
    api.addTap('Tap 1', kitchenLocation, normal)
    api.addTap('Tap A', garage, normal)
    await show()

    const sections = await screen.findAllByRole('region')
    expect(sections.map((s) => s.getAttribute('aria-label')).filter((n) => ['Kitchen', 'Garage'].includes(n ?? ''))).toEqual(['Kitchen', 'Garage'])
    expect(within(screen.getByRole('region', { name: 'Garage' })).getByRole('article', { name: 'Tap A' })).toBeInTheDocument()
  })

  it('shows what is pouring, which keg it is and since when, and says so when nothing is on tap', async () => {
    const { tap1, stout } = kitchen()
    api.assign(tap1, stout)
    await show()

    const one = within(await screen.findByRole('article', { name: 'Tap 1' }))
    expect(one.getByText('Winter Stout')).toBeInTheDocument()
    expect(one.getByText(/since 2 Nov/)).toHaveTextContent('Keg 01 · 19 L · since 2 Nov')
    expect(within(card('Tap 2')).getByText('Nothing on tap.')).toBeInTheDocument()
  })

  it('shows each tap’s queue in order, with how far along each beer is', async () => {
    const { tap1 } = kitchen()
    api.queueBrew(tap1, api.addBrew('IPA'), { brewState: 'fermenting', indicativeDate: '2026-12-10' })
    api.queueBrew(tap1, api.addBrew('Porter'), { brewState: 'planned' })
    api.queueBrew(tap1, api.addBrew('Saison'), { brewState: 'ready' })
    api.queueBrew(tap1, api.addBrew('Floating'), { brewState: 'unscheduled' })
    await show()

    const queue = within(await screen.findByRole('article', { name: 'Tap 1' })).getByRole('region', { name: 'Queue' })
    const items = within(queue).getAllByRole('listitem')
    expect(items.map((i) => i.textContent)).toEqual([
      expect.stringContaining('IPA'), expect.stringContaining('Porter'), expect.stringContaining('Saison'), expect.stringContaining('Floating'),
    ])
    expect(items[0]).toHaveTextContent('Fermenting')
    expect(items[0]).toHaveTextContent('2026-12-10')
    expect(items[1]).toHaveTextContent('Planned')
    expect(items[2]).toHaveTextContent('Ready')
    expect(items[3]).toHaveTextContent('Not scheduled')
    expect(within(card('Tap 2')).getByText('Nothing queued.')).toBeInTheDocument()
  })

  it('lists the kegs that have beer in them and where each one is', async () => {
    const { tap1, stout } = kitchen()
    api.assign(tap1, stout)
    api.addFill(api.addKeg('Keg 04'), 'Old', '2026-09-07', { status: 'emptied', emptiedWeek: '2026-10-05' })
    await show()

    const panel = within(await screen.findByRole('complementary', { name: 'Kegs to pour' }))
    expect(panel.getByRole('button', { name: 'Winter Stout, Keg 01, on Tap 1' })).toBeInTheDocument()
    expect(panel.getByRole('button', { name: 'House Pale, Keg 02' })).toBeInTheDocument()
    expect(panel.queryByText('Old')).not.toBeInTheDocument()   // emptied
  })

  it('says when no keg has beer in it', async () => {
    const location = api.addLocation('Kitchen')
    api.addTap('Tap 1', location, api.addType('Normal'))
    await show()

    expect(await screen.findByText(/No kegs have beer in them/)).toBeInTheDocument()
  })

  it('reports a load failure with a retry', async () => {
    const { server } = await import('../../test/setup')
    const { http, HttpResponse } = await import('msw')
    server.use(http.get('*/api/tap-board', () => HttpResponse.json({ title: 'down' }, { status: 500 })))
    await show()

    expect(await screen.findByRole('alert')).toHaveTextContent(/Retry/)
  })
})

describe('putting a keg on a tap without dragging', () => {
  it('lists the ready kegs in a dialog and assigns the one chosen, with no question when the tap is free', async () => {
    const { tap1, pale } = kitchen()
    const { user } = await show()

    await user.click(await within(await screen.findByRole('article', { name: 'Tap 1' })).findByRole('button', { name: 'Put keg on…' }))
    const picker = await screen.findByRole('dialog', { name: 'Put a keg on Tap 1' })
    expect(within(picker).getAllByRole('button').filter((b) => b.classList.contains('pick'))).toHaveLength(2)
    await user.click(within(picker).getByRole('button', { name: /House Pale/ }))

    await waitFor(() => expect(writes()).toHaveLength(1))
    expect(writes()[0]).toMatchObject({ method: 'POST', path: `/api/taps/${tap1.id}/assign`, body: { kegFillId: pale.id, replace: true, moveFromTap: false } })
    expect(await within(card('Tap 1')).findByText('House Pale')).toBeInTheDocument()
    expect(screen.queryByRole('dialog', { name: /Put a keg on/ })).not.toBeInTheDocument()
  })

  it('asks before replacing what is on the tap, and does nothing on Cancel', async () => {
    const { tap1, stout } = kitchen()
    api.assign(tap1, stout)
    const { user } = await show()

    await user.click(await within(await screen.findByRole('article', { name: 'Tap 1' })).findByRole('button', { name: 'Put keg on…' }))
    await user.click(within(await screen.findByRole('dialog', { name: 'Put a keg on Tap 1' })).getByRole('button', { name: /House Pale/ }))

    const confirm = await screen.findByRole('alertdialog')
    expect(confirm).toHaveTextContent('Put Keg 02 on Tap 1?')
    expect(confirm).toHaveTextContent('Winter Stout (Keg 01) on it. It comes off.')
    await user.click(within(confirm).getByRole('button', { name: 'Cancel' }))

    expect(screen.queryByRole('alertdialog')).not.toBeInTheDocument()
    expect(writes()).toHaveLength(0)
    expect(within(card('Tap 1')).getByText('Winter Stout')).toBeInTheDocument()
  })

  it('replaces after the user agrees', async () => {
    const { tap1, stout, pale } = kitchen()
    api.assign(tap1, stout)
    const { user } = await show()

    await user.click(await within(await screen.findByRole('article', { name: 'Tap 1' })).findByRole('button', { name: 'Put keg on…' }))
    await user.click(within(await screen.findByRole('dialog', { name: 'Put a keg on Tap 1' })).getByRole('button', { name: /House Pale/ }))
    await user.click(within(await screen.findByRole('alertdialog')).getByRole('button', { name: 'Replace' }))

    await waitFor(() => expect(writes()).toHaveLength(1))
    expect(writes()[0].body).toMatchObject({ kegFillId: pale.id, replace: true, moveFromTap: false })
    expect(await within(card('Tap 1')).findByText('House Pale')).toBeInTheDocument()
    expect(api.assignments.find((a) => a.kegFillId === stout.id)?.toAt).not.toBeNull()   // the first keg came off
  })

  it('asks before moving a keg from another tap, then moves it', async () => {
    const { tap1, tap2, stout } = kitchen()
    api.assign(tap1, stout)
    const { user } = await show()

    await user.click(await within(await screen.findByRole('article', { name: 'Tap 2' })).findByRole('button', { name: 'Put keg on…' }))
    await user.click(within(await screen.findByRole('dialog', { name: 'Put a keg on Tap 2' })).getByRole('button', { name: /Winter Stout/ }))

    const confirm = await screen.findByRole('alertdialog')
    expect(confirm).toHaveTextContent('Keg 01 is on Tap 1. It moves from there.')
    await user.click(within(confirm).getByRole('button', { name: 'Move' }))

    await waitFor(() => expect(writes()).toHaveLength(1))
    expect(writes()[0]).toMatchObject({ path: `/api/taps/${tap2.id}/assign`, body: { moveFromTap: true } })
    expect(await within(card('Tap 2')).findByText('Winter Stout')).toBeInTheDocument()
    expect(within(card('Tap 1')).getByText('Nothing on tap.')).toBeInTheDocument()
  })

  it('tells the user a keg is already on that tap instead of sending anything', async () => {
    const { tap1, stout } = kitchen()
    api.assign(tap1, stout)
    const { user } = await show()

    await user.click(await within(await screen.findByRole('article', { name: 'Tap 1' })).findByRole('button', { name: 'Put keg on…' }))
    await user.click(within(await screen.findByRole('dialog', { name: 'Put a keg on Tap 1' })).getByRole('button', { name: /Winter Stout/ }))

    expect(await screen.findByTestId('toast')).toHaveTextContent('Keg 01 is already on Tap 1.')
    expect(writes()).toHaveLength(0)
  })

  it('explains when there is no keg to choose', async () => {
    const location = api.addLocation('Kitchen')
    api.addTap('Tap 1', location, api.addType('Normal'))
    const { user } = await show()

    await user.click(await screen.findByRole('button', { name: 'Put keg on…' }))

    expect(await screen.findByText(/There are no kegs with beer in them/)).toBeInTheDocument()
  })

  it('takes the keg off', async () => {
    const { tap1, stout } = kitchen()
    api.assign(tap1, stout)
    const { user } = await show()

    await user.click(await within(await screen.findByRole('article', { name: 'Tap 1' })).findByRole('button', { name: 'More actions for Tap 1' }))
    await user.click(screen.getByRole('menuitem', { name: 'Take off' }))

    await waitFor(() => expect(writes()).toHaveLength(1))
    expect(writes()[0].path).toBe(`/api/taps/${tap1.id}/clear`)
    expect(await within(card('Tap 1')).findByText('Nothing on tap.')).toBeInTheDocument()
  })

  it('says that a beer left the queue when its keg goes on the tap, with an Undo', async () => {
    const { tap1, pale } = kitchen()
    const brew = api.addBrew('House Pale')
    pale.brewId = brew.id
    api.queueBrew(tap1, brew)
    const { user } = await show()

    await user.click(await within(await screen.findByRole('article', { name: 'Tap 1' })).findByRole('button', { name: 'Put keg on…' }))
    await user.click(within(await screen.findByRole('dialog', { name: 'Put a keg on Tap 1' })).getByRole('button', { name: /House Pale/ }))

    const toast = await screen.findByTestId('toast')
    expect(toast).toHaveTextContent('House Pale was next in the queue for Tap 1, so it has left the queue.')
    expect(within(toast).getByRole('button', { name: 'Undo' })).toBeInTheDocument()
    expect(within(card('Tap 1')).getByText('Nothing queued.')).toBeInTheDocument()
  })
})

describe('dragging a keg onto a tap', () => {
  it('queues a keg dropped on the tap queue, planned or ready', async () => {
    const { tap2, lager } = kitchen()
    lager.brewId = '11111111-1111-4111-8111-111111111111'
    await show()
    await screen.findByRole('article', { name: 'Tap 2' })

    const zone = within(card('Tap 2')).getByRole('region', { name: 'Queue' })
    dragTo(chip(/^Lager/), zone)

    await waitFor(() => expect(writes()).toHaveLength(1))
    expect(writes()[0]).toMatchObject({ method: 'POST', path: `/api/taps/${tap2.id}/queue`, body: { brewId: lager.brewId, kegFillId: lager.id } })
  })

  it('will not put a planned keg on a tap, only in its queue', async () => {
    kitchen()
    await show()
    await screen.findByRole('article', { name: 'Tap 2' })

    dragTo(chip(/^Lager/), within(card('Tap 2')).getByRole('button', { name: 'Put keg on…' }))

    expect(await screen.findByText(/only planned/)).toBeInTheDocument()
    expect(writes()).toHaveLength(0)
  })

  it('lists ready and planned kegs in separate sections and marks a keg that is on a tap', async () => {
    const { tap1, pale } = kitchen()
    api.assign(tap1, pale)
    await show()

    const ready = (await screen.findByText(/^Ready/, { selector: 'summary' })).closest('details') as HTMLElement
    const planned = screen.getByText(/^Planned/, { selector: 'summary' }).closest('details') as HTMLElement
    expect(within(ready).getByRole('button', { name: /^House Pale/ })).toHaveClass('on-tap')
    expect(within(ready).getByRole('button', { name: /^Winter Stout/ })).not.toHaveClass('on-tap')
    expect(within(planned).getByRole('button', { name: /^Lager/ })).toBeInTheDocument()
  })

  it('assigns the keg to the tap it is dropped on', async () => {
    const { tap2, pale } = kitchen()
    await show()
    await screen.findByRole('article', { name: 'Tap 2' })

    dragTo(chip(/^House Pale/), card('Tap 2'))

    await waitFor(() => expect(writes()).toHaveLength(1))
    expect(writes()[0]).toMatchObject({ path: `/api/taps/${tap2.id}/assign`, body: { kegFillId: pale.id } })
    expect(await within(card('Tap 2')).findByText('House Pale')).toBeInTheDocument()
  })

  it('highlights the tap under the pointer and says what the drop would do', async () => {
    const { tap1, stout } = kitchen()
    api.assign(tap1, stout)
    await show()
    await screen.findByRole('article', { name: 'Tap 1' })

    dragTo(chip(/^House Pale/), card('Tap 1'), false)

    expect(await within(card('Tap 1')).findByRole('status')).toHaveTextContent('Replace Winter Stout (Keg 01) with House Pale')
    expect(card('Tap 1')).toHaveClass('drop')
    expect(card('Tap 2')).not.toHaveClass('drop')
    expect(document.querySelector('.ghost')).toHaveTextContent('House Pale · Keg 02')

    window.dispatchEvent(pointer('pointerup', 40, 40))
    await waitFor(() => expect(document.querySelector('.ghost')).toBeNull())
  })

  it('asks before replacing when the drop is on an occupied tap', async () => {
    const { tap1, stout } = kitchen()
    api.assign(tap1, stout)
    await show()
    await screen.findByRole('article', { name: 'Tap 1' })

    dragTo(chip(/^House Pale/), card('Tap 1'))

    const confirm = await screen.findByRole('alertdialog')
    expect(confirm).toHaveTextContent('Winter Stout (Keg 01) on it')
    expect(writes()).toHaveLength(0)
  })

  it('asks before moving a keg that is on another tap', async () => {
    const { tap1, stout } = kitchen()
    api.assign(tap1, stout)
    await show()
    await screen.findByRole('article', { name: 'Tap 2' })

    dragTo(chip(/^Winter Stout/), card('Tap 2'))

    expect(await screen.findByRole('alertdialog')).toHaveTextContent('Keg 01 is on Tap 1')
    await userEvent.setup().click(screen.getByRole('button', { name: 'Move' }))
    await waitFor(() => expect(writes()).toHaveLength(1))
    expect(writes()[0].body).toMatchObject({ moveFromTap: true })
  })

  it('does nothing when dropped away from every tap', async () => {
    kitchen()
    await show()
    await screen.findByRole('article', { name: 'Tap 1' })

    dragTo(chip(/^House Pale/), null)

    await new Promise((r) => setTimeout(r, 20))
    expect(writes()).toHaveLength(0)
    expect(screen.queryByRole('alertdialog')).not.toBeInTheDocument()
  })

  it('Escape cancels the drag', async () => {
    kitchen()
    await show()
    await screen.findByRole('article', { name: 'Tap 1' })

    dragTo(chip(/^House Pale/), card('Tap 1'), false)
    await fireEvent.keyDown(window, { key: 'Escape' })
    window.dispatchEvent(pointer('pointerup', 40, 40))

    await new Promise((r) => setTimeout(r, 20))
    expect(writes()).toHaveLength(0)
    expect(document.querySelector('.ghost')).toBeNull()
  })

  it('a click on a keg is not a drag', async () => {
    kitchen()
    await show()
    await screen.findByRole('article', { name: 'Tap 1' })
    document.elementsFromPoint = vi.fn(() => [card('Tap 1')])

    chip(/^House Pale/).dispatchEvent(pointer('pointerdown', 10, 10))
    window.dispatchEvent(pointer('pointermove', 12, 11))
    window.dispatchEvent(pointer('pointerup', 12, 11))

    await new Promise((r) => setTimeout(r, 20))
    expect(writes()).toHaveLength(0)
  })

  it('a touch swipe on a keg is left to scroll the page', async () => {
    kitchen()
    await show()
    await screen.findByRole('article', { name: 'Tap 1' })
    document.elementsFromPoint = vi.fn(() => [card('Tap 1')])

    chip(/^House Pale/).dispatchEvent(pointer('pointerdown', 10, 10, 'touch'))
    window.dispatchEvent(pointer('pointermove', 10, 80, 'touch'))
    window.dispatchEvent(pointer('pointerup', 10, 80, 'touch'))

    await new Promise((r) => setTimeout(r, 20))
    expect(writes()).toHaveLength(0)
  })
})

describe('the queue', () => {
  it('queues a beer with an optional date and the card shows it', async () => {
    const { tap1 } = kitchen()
    const ipa = api.addBrew('IPA')
    const { user } = await show()
    const tap = within(await screen.findByRole('article', { name: 'Tap 1' }))

    await user.click(tap.getByRole('button', { name: '＋ Queue a beer' }))
    expect(tap.getByRole('button', { name: 'Queue it' })).toBeDisabled()
    await user.selectOptions(tap.getByLabelText('Beer to queue on Tap 1'), ipa.id)
    await fireEvent.update(tap.getByLabelText(/^Around/), '2026-12-10')
    await user.click(tap.getByRole('button', { name: 'Queue it' }))

    await waitFor(() => expect(writes()).toHaveLength(1))
    expect(writes()[0]).toMatchObject({ path: `/api/taps/${tap1.id}/queue`, body: { brewId: ipa.id, indicativeDate: '2026-12-10' } })
    expect(await within(card('Tap 1')).findByText('IPA')).toBeInTheDocument()
  })

  it('removes a queued beer', async () => {
    const { tap1 } = kitchen()
    api.queueBrew(tap1, api.addBrew('IPA'))
    const { user } = await show()

    await user.click(await screen.findByRole('button', { name: 'Remove IPA from the queue' }))

    await waitFor(() => expect(writes()).toHaveLength(1))
    expect(writes()[0]).toMatchObject({ method: 'DELETE', query: { version: '1' } })
    expect(await within(card('Tap 1')).findByText('Nothing queued.')).toBeInTheDocument()
  })

  it('moves a beer up and down, and the ends cannot move further', async () => {
    const { tap1 } = kitchen()
    const [a, b] = ['A', 'B'].map((n) => api.queueBrew(tap1, api.addBrew(n)))
    const { user } = await show()

    expect(await screen.findByRole('button', { name: 'Move A up' })).toBeDisabled()
    expect(screen.getByRole('button', { name: 'Move B down' })).toBeDisabled()
    await user.click(screen.getByRole('button', { name: 'Move B up' }))

    await waitFor(() => expect(writes()).toHaveLength(1))
    expect(writes()[0]).toMatchObject({ method: 'PUT', path: `/api/taps/${tap1.id}/queue/order`, body: { itemIds: [b.id, a.id] } })
    await waitFor(() =>
      expect(within(card('Tap 1')).getAllByRole('listitem').map((li) => li.textContent)).toEqual([expect.stringContaining('B'), expect.stringContaining('A')]),
    )
  })
})

describe('undo and history', () => {
  it('undoes an assignment from the bar and redoes it from the keyboard', async () => {
    const { pale } = kitchen()
    const { user } = await show()
    await user.click(await within(await screen.findByRole('article', { name: 'Tap 1' })).findByRole('button', { name: 'Put keg on…' }))
    await user.click(within(await screen.findByRole('dialog', { name: 'Put a keg on Tap 1' })).getByRole('button', { name: /House Pale/ }))
    expect(await within(card('Tap 1')).findByText('House Pale')).toBeInTheDocument()

    await user.click(screen.getByRole('button', { name: /Undo/ }))
    expect(await within(card('Tap 1')).findByText('Nothing on tap.')).toBeInTheDocument()
    expect(api.assignments.filter((a) => !a.toAt)).toEqual([])

    await fireEvent.keyDown(window, { key: 'z', ctrlKey: true, shiftKey: true })
    expect(await within(card('Tap 1')).findByText('House Pale')).toBeInTheDocument()
    expect(api.assignments.find((a) => !a.toAt)?.kegFillId).toBe(pale.id)
  })

  it('shows a tap’s history, newest first', async () => {
    const { tap1, stout, pale } = kitchen()
    api.assignments.push({ id: 'a1', tapId: tap1.id, kegFillId: stout.id, fromAt: '2026-10-01T10:00:00Z', toAt: '2026-11-02T10:00:00Z' })
    api.assignments.push({ id: 'a2', tapId: tap1.id, kegFillId: pale.id, fromAt: '2026-11-02T10:00:00Z', toAt: null })
    const { user } = await show()

    await user.click(await within(await screen.findByRole('article', { name: 'Tap 1' })).findByRole('button', { name: 'More actions for Tap 1' }))
    await user.click(screen.getByRole('menuitem', { name: 'History' }))

    const dialog = await screen.findByRole('dialog', { name: 'Tap 1 history' })
    const items = await within(dialog).findAllByRole('listitem')
    expect(items[0]).toHaveTextContent('House Pale')
    expect(items[0]).toHaveTextContent('2 Nov 2026 to now')
    expect(items[1]).toHaveTextContent('Winter Stout')
    expect(items[1]).toHaveTextContent('1 Oct 2026 to 2 Nov 2026')
  })

  it('says when nothing has been on a tap', async () => {
    kitchen()
    const { user } = await show()

    await user.click(await within(await screen.findByRole('article', { name: 'Tap 2' })).findByRole('button', { name: 'More actions for Tap 2' }))
    await user.click(screen.getByRole('menuitem', { name: 'History' }))

    expect(await screen.findByText('Nothing has been on this tap yet.')).toBeInTheDocument()
  })

  it('opens the change history drawer', async () => {
    kitchen()
    const { user } = await show()
    await user.click(await within(await screen.findByRole('article', { name: 'Tap 1' })).findByRole('button', { name: 'Put keg on…' }))
    await user.click(within(await screen.findByRole('dialog', { name: 'Put a keg on Tap 1' })).getByRole('button', { name: /House Pale/ }))
    await within(card('Tap 1')).findByText('House Pale')

    await user.click(screen.getByTitle('Change history'))

    expect(await within(await screen.findByRole('dialog', { name: 'Change history' })).findByText('Change 1')).toBeInTheDocument()
  })

  it('opens Manage taps…', async () => {
    kitchen()
    const { user } = await show()

    await user.click(await screen.findByRole('button', { name: 'Manage taps…' }))

    expect(await screen.findByRole('dialog', { name: 'Manage taps' })).toBeInTheDocument()
  })
})
