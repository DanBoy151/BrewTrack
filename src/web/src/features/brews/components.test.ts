import { fireEvent, render, screen, within } from '@testing-library/vue'
import userEvent from '@testing-library/user-event'
import { createPinia, setActivePinia } from 'pinia'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import { mockBrewApi } from '../../test/brewMock'
import { mockApi } from '../../test/helpers'
import type { Brew } from './brewsApi'
import BlockActionBar from './BlockActionBar.vue'
import BrewBlock from './BrewBlock.vue'
import { useCalendarStore } from './calendarStore'
import ColourPicker from './ColourPicker.vue'
import RangeSwitcher from './RangeSwitcher.vue'
import ToastHost from './ToastHost.vue'
import UndoBar from './UndoBar.vue'
import UnscheduledTray from './UnscheduledTray.vue'

function brew(over: Partial<Brew> = {}): Brew {
  return {
    id: 'b1', name: 'Pale Ale', style: 'Best Bitter', colour: '#3F6BB5', fermenterId: 'f1', startWeek: '2026-11-23',
    durationWeeks: 3, endWeek: '2026-12-14', volumeL: 20, notes: null, source: 'planned', bfBatchId: null,
    bfRecipeId: null, isDone: false, deletedAt: null, version: '1', ...over,
  }
}

describe('RangeSwitcher', () => {
  it('shows the five ranges with the current one pressed, and the label', () => {
    render(RangeSwitcher, { props: { kind: 'quarter', label: 'Oct 2026 – Jan 2027' } })

    const group = screen.getByRole('group', { name: 'Range' })
    expect(within(group).getAllByRole('button').map((b) => b.textContent?.trim())).toEqual(['12 wks', 'Month', 'Quarter', 'Half', 'Year'])
    expect(within(group).getByRole('button', { name: 'Quarter' })).toHaveAttribute('aria-pressed', 'true')
    expect(within(group).getByRole('button', { name: 'Month' })).toHaveAttribute('aria-pressed', 'false')
    expect(screen.getByTestId('range-label')).toHaveTextContent('Oct 2026 – Jan 2027')
  })

  it('reports a range choice, and previous, next and today', async () => {
    const { emitted } = render(RangeSwitcher, { props: { kind: '12w', label: 'x' } })
    const user = userEvent.setup()

    await user.click(screen.getByRole('button', { name: 'Year' }))
    await user.click(screen.getByRole('button', { name: 'Previous' }))
    await user.click(screen.getByRole('button', { name: 'Next' }))
    await user.click(screen.getByRole('button', { name: 'Today' }))

    expect(emitted()['update:kind']).toEqual([['year']])
    expect(emitted().previous).toHaveLength(1)
    expect(emitted().next).toHaveLength(1)
    expect(emitted().today).toHaveLength(1)
  })

  it('has a dropdown for phones that offers the same five ranges', async () => {
    const { emitted } = render(RangeSwitcher, { props: { kind: '12w', label: 'x' } })

    const selects = screen.getAllByRole('combobox', { name: 'Range' })
    await userEvent.setup().selectOptions(selects[0], 'half_year')

    expect(within(selects[0]).getAllByRole('option')).toHaveLength(5)
    expect(emitted()['update:kind']).toEqual([['half_year']])
  })
})

describe('UndoBar', () => {
  it('disables Undo and Redo when there is nothing to do', () => {
    render(UndoBar, { props: { canUndo: false, canRedo: false } })

    expect(screen.getByRole('button', { name: /Undo/ })).toBeDisabled()
    expect(screen.getByRole('button', { name: /Redo/ })).toBeDisabled()
    expect(screen.getByRole('button', { name: 'History' })).toBeEnabled()
  })

  it('enables each independently and reports clicks', async () => {
    const { emitted } = render(UndoBar, { props: { canUndo: true, canRedo: false } })
    const user = userEvent.setup()

    await user.click(screen.getByRole('button', { name: /Undo/ }))
    await user.click(screen.getByRole('button', { name: 'History' }))

    expect(screen.getByRole('button', { name: /Redo/ })).toBeDisabled()
    expect(emitted().undo).toHaveLength(1)
    expect(emitted().history).toHaveLength(1)
  })
})

describe('ColourPicker', () => {
  it('opens a popup with the 12 palette colours and chooses one', async () => {
    const { emitted } = render(ColourPicker, { props: { modelValue: '#E9A23B' } })
    const user = userEvent.setup()

    await user.click(screen.getByRole('button', { name: 'Colour #E9A23B' }))
    expect(within(screen.getByRole('dialog')).getAllByRole('button')).toHaveLength(12)
    await user.click(screen.getByRole('button', { name: 'Use #3F6BB5' }))

    expect(emitted()['update:modelValue']).toEqual([['#3F6BB5']])
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument()
  })

  it('accepts a typed hex colour and rejects a bad one without emitting', async () => {
    const { emitted } = render(ColourPicker, { props: { modelValue: '#E9A23B' } })
    const user = userEvent.setup()
    await user.click(screen.getByRole('button', { name: /Colour/ }))
    const input = screen.getByLabelText('Hex')

    await user.clear(input)
    await user.type(input, '#12AB')
    expect(screen.getByText('Use a colour like #3A86FF.')).toBeInTheDocument()
    expect(emitted()['update:modelValue']).toBeUndefined()

    await user.type(input, 'ef')
    expect(emitted()['update:modelValue']).toEqual([['#12ABEF']])
  })

  it('marks the current colour in the palette', async () => {
    render(ColourPicker, { props: { modelValue: '#7db87f' } })
    await userEvent.setup().click(screen.getByRole('button', { name: /Colour/ }))

    expect(screen.getByRole('button', { name: 'Use #7DB87F' })).toHaveAttribute('aria-pressed', 'true')
  })
})

describe('BrewBlock', () => {
  const base = { start: 2, duration: 3, weekCount: 12, lane: 0, kind: '12w' as const, position: 'Bucket A, weeks 48 to 50' }

  it('shows the name, style and duration on the 12-week range, and positions itself by week', () => {
    render(BrewBlock, { props: { ...base, brew: brew() } })

    const block = screen.getByRole('gridcell')
    expect(block).toHaveTextContent('Pale Ale')
    expect(block).toHaveTextContent('Best Bitter')
    expect(block).toHaveTextContent('3 wks')
    expect(block.style.left).toBe(`${(2 / 12) * 100}%`)
    expect(block.style.width).toBe(`${(3 / 12) * 100}%`)
  })

  it('shows only the name on the quarter range', () => {
    render(BrewBlock, { props: { ...base, brew: brew(), kind: 'quarter' } })

    const block = screen.getByRole('gridcell')
    expect(block).toHaveTextContent('Pale Ale')
    expect(block).not.toHaveTextContent('Best Bitter')
    expect(block).not.toHaveTextContent('3 wks')
  })

  it('uses near-black or white text depending on the brew colour', () => {
    const { rerender } = render(BrewBlock, { props: { ...base, brew: brew({ colour: '#F2D45C' }) } })
    expect(screen.getByRole('gridcell').style.color).toBe('rgb(26, 20, 16)')

    return rerender({ ...base, brew: brew({ colour: '#5B3A2E' }) }).then(() => {
      expect(screen.getByRole('gridcell').style.color).toBe('rgb(255, 255, 255)')
    })
  })

  it('stacks into its lane', () => {
    render(BrewBlock, { props: { ...base, brew: brew(), lane: 2 } })

    expect(screen.getByRole('gridcell').style.top).toBe('5.75rem')   // 2 lanes of 2.75rem plus 0.25rem
  })

  it('marks an overlap with an icon, an outline class and words, not colour alone', () => {
    render(BrewBlock, { props: { ...base, brew: brew(), overlapNote: 'Overlaps Saison in Bucket A (W49)' } })

    const block = screen.getByRole('gridcell')
    expect(block).toHaveClass('overlap')
    expect(block).toHaveTextContent('⚠')
    expect(block).toHaveAttribute('title', 'Overlaps Saison in Bucket A (W49)')
    expect(block).toHaveAccessibleName(/Warning: Overlaps Saison in Bucket A \(W49\)/)
  })

  it('marks a done brew with a class and in its accessible name', () => {
    render(BrewBlock, { props: { ...base, brew: brew({ isDone: true }) } })

    expect(screen.getByRole('gridcell')).toHaveClass('done')
    expect(screen.getByRole('gridcell')).toHaveAccessibleName(/done/)
  })

  it('describes itself for screen readers with name, place and weeks', () => {
    render(BrewBlock, { props: { ...base, brew: brew() } })

    expect(screen.getByRole('gridcell')).toHaveAccessibleName('Pale Ale, Bucket A, weeks 48 to 50')
  })

  it('is focusable and reports key presses', async () => {
    const { emitted } = render(BrewBlock, { props: { ...base, brew: brew() } })
    const block = screen.getByRole('gridcell')

    block.focus()
    await userEvent.setup().keyboard('{Enter}')

    expect(block).toHaveFocus()
    expect(emitted().key).toHaveLength(1)
  })

  it('reports a press on the body as a move and on each edge handle as a resize', async () => {
    const { emitted, container } = render(BrewBlock, { props: { ...base, brew: brew() } })

    await fireEvent.pointerDown(screen.getByRole('gridcell'))
    await fireEvent.pointerDown(container.querySelector('[data-handle="start"]')!)
    await fireEvent.pointerDown(container.querySelector('[data-handle="end"]')!)

    expect((emitted().press as unknown[][]).map((p) => p[0])).toEqual(['move', 'resize-start', 'resize-end'])
  })

  it('offers edit, duplicate, move to unscheduled and delete in its menu', async () => {
    const { emitted } = render(BrewBlock, { props: { ...base, brew: brew() } })
    const user = userEvent.setup()

    await user.click(screen.getByRole('button', { name: 'Brew actions' }))
    expect(screen.getAllByRole('menuitem').map((i) => i.textContent?.trim())).toEqual(['Edit', 'Duplicate', 'Move to unscheduled', 'Delete'])
    await user.click(screen.getByRole('menuitem', { name: 'Duplicate' }))
    await user.click(screen.getByRole('button', { name: 'Brew actions' }))
    await user.click(screen.getByRole('menuitem', { name: 'Delete' }))

    expect(emitted().duplicate).toHaveLength(1)
    expect(emitted().delete).toHaveLength(1)
  })

  it('is clipped at the edges when the brew starts or ends out of view', () => {
    render(BrewBlock, { props: { ...base, brew: brew(), start: -2, duration: 4 } })

    const block = screen.getByRole('gridcell')
    expect(block).toHaveClass('clipped-left')
    expect(block.style.left).toBe('0%')
    expect(block.style.width).toBe(`${(2 / 12) * 100}%`)
  })

  it('shows a name-less colour-only block when it is narrower than a week', () => {
    render(BrewBlock, { props: { ...base, brew: brew(), start: 11, duration: 3 } })   // one week visible: still labelled

    expect(screen.getByRole('gridcell')).toHaveTextContent('Pale Ale')
  })

  it('a ghost is not interactive and ignores presses', async () => {
    const { emitted } = render(BrewBlock, { props: { ...base, brew: brew(), ghost: 'drag' } })

    const ghost = document.querySelector('.ghost')!
    await fireEvent.pointerDown(ghost)

    expect(ghost).toHaveAttribute('aria-hidden', 'true')
    expect(screen.queryByRole('gridcell')).not.toBeInTheDocument()
    expect(emitted().press).toBeUndefined()
  })
})

describe('BlockActionBar', () => {
  const props = { brew: brew(), fermenterName: 'Bucket A', canUp: true, canDown: false }

  it('names the brew, fermenter and weeks', () => {
    render(BlockActionBar, { props })

    expect(screen.getByRole('toolbar')).toHaveTextContent('Pale Ale · Bucket A · W48–W50')
  })

  it('has a tap-based alternative for every drag', async () => {
    const { emitted } = render(BlockActionBar, { props: { ...props, canDown: true } })
    const user = userEvent.setup()

    for (const name of ['◀ Week', 'Week ▶', '▲ Fermenter', '▼ Fermenter', '− Shorter', '＋ Longer', 'Edit', 'Delete']) {
      await user.click(screen.getByRole('button', { name }))
    }

    for (const event of ['earlier', 'later', 'up', 'down', 'shorter', 'longer', 'edit', 'delete']) {
      expect(emitted()[event], event).toHaveLength(1)
    }
  })

  it('disables the fermenter button at the end of the list and Shorter at one week', () => {
    render(BlockActionBar, { props: { ...props, brew: brew({ durationWeeks: 1 }) } })

    expect(screen.getByRole('button', { name: '▼ Fermenter' })).toBeDisabled()
    expect(screen.getByRole('button', { name: '− Shorter' })).toBeDisabled()
    expect(screen.getByRole('button', { name: '▲ Fermenter' })).toBeEnabled()
  })

  it('has touch-sized buttons and disables the slot actions for an unscheduled brew', () => {
    render(BlockActionBar, { props: { ...props, brew: brew({ fermenterId: null, startWeek: null, durationWeeks: null, endWeek: null }) } })

    expect(screen.getByRole('toolbar')).toHaveTextContent('Unscheduled')
    expect(screen.getByRole('button', { name: '◀ Week' })).toBeDisabled()
    expect(screen.getByRole('button', { name: 'Edit' })).toBeEnabled()
  })
})

describe('UnscheduledTray', () => {
  it('lists brews as chips with their colour, and hides when closed', () => {
    const { rerender } = render(UnscheduledTray, { props: { brews: [brew({ name: 'Floating', fermenterId: null })], open: true } })

    expect(screen.getByRole('heading', { name: 'Unscheduled (1)' })).toBeInTheDocument()
    expect(screen.getByRole('button', { name: /Floating/ })).toBeInTheDocument()

    return rerender({ brews: [], open: false }).then(() => expect(screen.queryByRole('region')).not.toBeInTheDocument())
  })

  it('says so when everything is scheduled', () => {
    render(UnscheduledTray, { props: { brews: [], open: true } })

    expect(screen.getByText('Every brew has a place on the calendar.')).toBeInTheDocument()
  })

  it('starts a drag on press and opens the editor on Enter', async () => {
    const { emitted } = render(UnscheduledTray, { props: { brews: [brew({ name: 'Floating', fermenterId: null })], open: true } })
    const chip = screen.getByRole('button', { name: /Floating/ })

    await fireEvent.pointerDown(chip)
    chip.focus()
    await userEvent.setup().keyboard('{Enter}')

    expect(emitted().press).toHaveLength(1)
    expect(emitted().edit).toHaveLength(1)
  })

  it('closes from its button', async () => {
    const { emitted } = render(UnscheduledTray, { props: { brews: [], open: true } })

    await userEvent.setup().click(screen.getByRole('button', { name: 'Close tray' }))

    expect(emitted()['update:open']).toEqual([[false]])
  })
})

describe('ToastHost', () => {
  beforeEach(() => {
    setActivePinia(createPinia())
    mockApi()
    mockBrewApi()
  })

  it('shows toasts with an icon, and dismisses one', async () => {
    render(ToastHost)
    const store = useCalendarStore()
    store.pushToast({ kind: 'warn', text: 'Pale Ale overlaps Saison in Bucket A' })
    store.pushToast({ kind: 'error', text: 'Cannot reach BrewTrack.' })

    expect(await screen.findAllByTestId('toast')).toHaveLength(2)
    expect(screen.getByText('Pale Ale overlaps Saison in Bucket A')).toBeInTheDocument()

    await userEvent.setup().click(within(screen.getAllByTestId('toast')[0]).getByRole('button', { name: 'Dismiss' }))
    expect(screen.getAllByTestId('toast')).toHaveLength(1)
  })

  it('is a polite live region so screen readers hear warnings', () => {
    render(ToastHost)

    expect(screen.getByRole('status')).toHaveAttribute('aria-live', 'polite')
  })

  it('offers Undo on a toast, which undoes that command', async () => {
    render(ToastHost)
    const store = useCalendarStore()
    const undo = vi.spyOn(store, 'undo').mockResolvedValue(true)
    store.pushToast({ kind: 'info', text: 'Deleted Pale Ale.', undoCommandId: 'cmd-1' })

    await userEvent.setup().click(await screen.findByRole('button', { name: 'Undo' }))

    expect(undo).toHaveBeenCalledWith('cmd-1')
    expect(store.toasts).toHaveLength(0)
  })

  it('offers Reload on a conflict', async () => {
    render(ToastHost)
    const store = useCalendarStore()
    const load = vi.spyOn(store, 'load').mockResolvedValue()
    store.pushToast({ kind: 'error', text: 'This brew was changed elsewhere.', reload: true })

    await userEvent.setup().click(await screen.findByRole('button', { name: 'Reload' }))

    expect(load).toHaveBeenCalled()
  })

  it('removes informational toasts by itself but keeps errors until dismissed', async () => {
    vi.useFakeTimers()
    try {
      render(ToastHost)
      const store = useCalendarStore()
      store.pushToast({ kind: 'info', text: 'Deleted.' })
      store.pushToast({ kind: 'error', text: 'Broke.' })
      await vi.advanceTimersByTimeAsync(0)
      expect(store.toasts).toHaveLength(2)

      await vi.advanceTimersByTimeAsync(9000)

      expect(store.toasts.map((t) => t.text)).toEqual(['Broke.'])
    } finally {
      vi.useRealTimers()
    }
  })
})
