import { fireEvent, render, screen } from '@testing-library/vue'
import userEvent from '@testing-library/user-event'
import { createPinia, setActivePinia } from 'pinia'
import { nextTick } from 'vue'
import { beforeEach, describe, expect, it } from 'vitest'
import BrewBlock from './BrewBlock.vue'
import ColourPicker from './ColourPicker.vue'
import FermenterRowHeader from './FermenterRowHeader.vue'
import WeekGrid from './WeekGrid.vue'
import type { Fermenter } from './brewsApi'

const fermenter: Fermenter = {
  id: 'f1', name: 'A very long fermenter name that must not run into the weeks', type: 'conical', capacityL: 60,
  pressureCapable: false, tempControlled: false, sortOrder: 0, notes: null, retiredAt: null, version: '1',
}

describe('the fermenter menu', () => {
  let pinia = createPinia()
  beforeEach(() => {
    pinia = createPinia()
    setActivePinia(pinia)
  })

  function show() {
    const result = render(FermenterRowHeader, { props: { fermenter, canMoveUp: true, canMoveDown: true }, global: { plugins: [pinia] } })
    return { ...result, user: userEvent.setup() }
  }
  const button = () => screen.getByRole('button', { name: `Actions for ${fermenter.name}` })

  it('opens from the button and closes from it again', async () => {
    const { user } = show()

    await user.click(button())
    expect(screen.getByRole('menu')).toBeInTheDocument()
    await user.click(button())

    expect(screen.queryByRole('menu')).not.toBeInTheDocument()
  })

  it('closes when the user clicks anywhere outside it', async () => {
    const { user } = show()
    await user.click(button())

    await user.click(document.body)

    expect(screen.queryByRole('menu')).not.toBeInTheDocument()
  })

  it('stays open when the click is on one of its own items that is disabled', async () => {
    render(FermenterRowHeader, { props: { fermenter, canMoveUp: false, canMoveDown: true }, global: { plugins: [pinia] } })
    const user = userEvent.setup()
    await user.click(button())

    await fireEvent.pointerDown(screen.getByRole('menu'))

    expect(screen.getByRole('menu')).toBeInTheDocument()
  })

  it('closes with Escape and when focus leaves it', async () => {
    const { user } = show()
    await user.click(button())
    await user.keyboard('{Escape}')
    expect(screen.queryByRole('menu')).not.toBeInTheDocument()

    await user.click(button())
    const outside = document.createElement('input')
    document.body.appendChild(outside)
    await fireEvent.focusOut(button(), { relatedTarget: outside })
    expect(screen.queryByRole('menu')).not.toBeInTheDocument()
    outside.remove()
  })

  it('stops listening for outside clicks once it is gone', async () => {
    const { user, unmount } = show()
    await user.click(button())

    unmount()

    await expect(user.click(document.body)).resolves.not.toThrow()
  })
})

describe('the name column', () => {
  const weeks = [{ weekStart: '2026-11-16', month: '2026-11', isCurrent: true }, { weekStart: '2026-11-23', month: '2026-11', isCurrent: false }]
  const rows = [{ id: 'r1', lanes: 1, label: 'Row' }]

  function grid() {
    return render(WeekGrid, { props: { weeks, rows, minColumnWidth: 60, cornerLabel: 'Fermenter' } })
  }
  const handle = () => screen.getByRole('separator', { name: 'Resize the fermenter column' })
  const root = () => document.querySelector<HTMLElement>('.week-grid')!

  it('has a handle on its edge that can be moved with the arrow keys, within limits', async () => {
    grid()
    root().querySelector('.corner')!.getBoundingClientRect = () => ({ width: 168 }) as DOMRect

    await fireEvent.keyDown(handle(), { key: 'ArrowRight' })
    expect(root().style.getPropertyValue('--label-width')).toBe('184px')
    await fireEvent.keyDown(handle(), { key: 'ArrowLeft' })
    await fireEvent.keyDown(handle(), { key: 'ArrowLeft' })
    expect(root().style.getPropertyValue('--label-width')).toBe('152px')

    for (let i = 0; i < 30; i++) await fireEvent.keyDown(handle(), { key: 'ArrowLeft' })
    expect(root().style.getPropertyValue('--label-width')).toBe('96px')   // never narrower than this
    for (let i = 0; i < 40; i++) await fireEvent.keyDown(handle(), { key: 'ArrowRight' })
    expect(root().style.getPropertyValue('--label-width')).toBe('420px')   // nor wider
  })

  it('ignores other keys', async () => {
    grid()

    await fireEvent.keyDown(handle(), { key: 'a' })

    expect(root().style.getPropertyValue('--label-width')).toBe('')
  })

  it('remembers the width it was given', async () => {
    const first = grid()
    root().querySelector('.corner')!.getBoundingClientRect = () => ({ width: 168 }) as DOMRect
    await fireEvent.keyDown(handle(), { key: 'ArrowRight' })
    first.unmount()

    grid()
    await nextTick()

    expect(root().style.getPropertyValue('--label-width')).toBe('184px')
    expect(localStorage.getItem('brewtrack.calendar.labelWidth')).toBe('184')
  })

  it('is dragged with the pointer, and the new width is kept', async () => {
    grid()
    root().querySelector('.corner')!.getBoundingClientRect = () => ({ width: 168 }) as DOMRect
    const h = handle()

    await fireEvent.pointerDown(h, { clientX: 200, pointerId: 1 })
    await fireEvent.pointerMove(h, { clientX: 260, pointerId: 1 })
    expect(root().style.getPropertyValue('--label-width')).toBe('228px')
    await fireEvent.pointerUp(h, { clientX: 260, pointerId: 1 })
    await fireEvent.pointerMove(h, { clientX: 400, pointerId: 1 })   // after letting go it no longer follows

    expect(root().style.getPropertyValue('--label-width')).toBe('228px')
    expect(localStorage.getItem('brewtrack.calendar.labelWidth')).toBe('228')
  })

  it('fills the space below with empty week columns so the grid reaches the bottom of the screen', () => {
    grid()

    expect(document.querySelector('.filler')).toBeInTheDocument()
    expect(document.querySelectorAll('.filler .bg-cell')).toHaveLength(2)
  })
})

describe('the other menus close on an outside click too', () => {
  const base = { start: 2, duration: 3, weekCount: 12, lane: 0, kind: '12w' as const, position: 'Bucket A, weeks 48 to 50' }
  const block = { id: 'b1', name: 'Pale Ale', style: null, colour: '#3F6BB5', isDone: false }

  it('the brew menu closes when the user clicks elsewhere, even where a press is stopped from bubbling', async () => {
    render(BrewBlock, { props: { ...base, brew: block } })
    const user = userEvent.setup()
    await user.click(screen.getByRole('button', { name: 'Brew actions' }))
    expect(screen.getByRole('menu')).toBeInTheDocument()

    const stopper = document.createElement('div')   // like a drag handle, which stops the press from bubbling
    stopper.addEventListener('pointerdown', (e) => e.stopPropagation())
    document.body.appendChild(stopper)
    await fireEvent.pointerDown(stopper)

    expect(screen.queryByRole('menu')).not.toBeInTheDocument()
    stopper.remove()
  })

  it('the brew menu stays open for a press inside it, and closes with Escape', async () => {
    render(BrewBlock, { props: { ...base, brew: block } })
    const user = userEvent.setup()
    await user.click(screen.getByRole('button', { name: 'Brew actions' }))

    await fireEvent.pointerDown(screen.getByRole('menu'))
    expect(screen.getByRole('menu')).toBeInTheDocument()
    await fireEvent.keyDown(screen.getByRole('menu'), { key: 'Escape' })

    expect(screen.queryByRole('menu')).not.toBeInTheDocument()
  })

  it('the colour popup closes on an outside click and stays for a click on its own swatches', async () => {
    render(ColourPicker, { props: { modelValue: '#3F6BB5' } })
    const user = userEvent.setup()
    await user.click(screen.getByRole('button', { name: /Colour/ }))
    await fireEvent.pointerDown(screen.getByLabelText('Hex'))
    expect(screen.getByRole('dialog', { name: 'Choose a colour' })).toBeInTheDocument()

    await user.click(document.body)

    expect(screen.queryByRole('dialog', { name: 'Choose a colour' })).not.toBeInTheDocument()
  })
})
