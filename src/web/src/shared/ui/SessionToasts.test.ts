import { fireEvent, render, screen } from '@testing-library/vue'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import type { Toast } from '../commandSession'
import { vFocusFirst } from './focusFirst'
import SessionToasts from './SessionToasts.vue'

const toast = (id: number, extra: Partial<Toast> = {}): Toast => ({ id, kind: 'info', text: `Toast ${id}`, ...extra })

beforeEach(() => vi.useFakeTimers())
afterEach(() => vi.useRealTimers())

describe('toasts', () => {
  it('shows each toast with an icon for its kind and a dismiss button', () => {
    render(SessionToasts, { props: { toasts: [toast(1), toast(2, { kind: 'warn' }), toast(3, { kind: 'error' })] } })

    const items = screen.getAllByTestId('toast')
    expect(items.map((t) => t.className)).toEqual([expect.stringContaining('info'), expect.stringContaining('warn'), expect.stringContaining('error')])
    expect(items.map((t) => t.querySelector('.icon')?.textContent)).toEqual(['✓', '⚠', '✕'])
    expect(items[2]).toHaveTextContent('Toast 3')
    expect(screen.getAllByRole('button', { name: 'Dismiss' })).toHaveLength(3)
  })

  it('is a polite live region, so a screen reader announces new toasts', () => {
    render(SessionToasts, { props: { toasts: [] } })

    expect(screen.getByRole('status')).toHaveAttribute('aria-live', 'polite')
  })

  it('offers Undo for a toast that names a command, dismissing the toast and asking to undo that command', async () => {
    const { emitted } = render(SessionToasts, { props: { toasts: [toast(7, { kind: 'warn', undoCommandId: 'cmd-1' })] } })

    await fireEvent.click(screen.getByRole('button', { name: 'Undo' }))

    expect(emitted().dismiss).toEqual([[7]])
    expect(emitted().undo).toEqual([['cmd-1']])
  })

  it('offers a reload after a conflict', async () => {
    const { emitted } = render(SessionToasts, { props: { toasts: [toast(4, { kind: 'error', reload: true })] } })

    await fireEvent.click(screen.getByRole('button', { name: 'Reload' }))

    expect(emitted().dismiss).toEqual([[4]])
    expect(emitted().reload).toHaveLength(1)
  })

  it('has no Undo or Reload when the toast does not ask for them', () => {
    render(SessionToasts, { props: { toasts: [toast(1)] } })

    expect(screen.queryByRole('button', { name: 'Undo' })).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Reload' })).not.toBeInTheDocument()
  })

  it('dismisses information and warnings by itself after eight seconds but keeps errors', async () => {
    const { emitted } = render(SessionToasts, { props: { toasts: [toast(1), toast(2, { kind: 'warn' }), toast(3, { kind: 'error' })] } })

    vi.advanceTimersByTime(7999)
    expect(emitted().dismiss).toBeUndefined()
    vi.advanceTimersByTime(1)

    expect(emitted().dismiss).toEqual([[1], [2]])
  })

  it('does not dismiss a toast that has already gone when its timer fires', async () => {
    const { emitted, rerender } = render(SessionToasts, { props: { toasts: [toast(1)] } })

    await rerender({ toasts: [] })
    vi.advanceTimersByTime(10_000)

    expect(emitted().dismiss).toBeUndefined()
  })
})

describe('focusing a dialog when it opens', () => {
  it('focuses the first field, skipping the close button', () => {
    const container = document.createElement('div')
    container.innerHTML = '<button class="close">x</button><input aria-label="Name"><select aria-label="Type"></select>'
    document.body.appendChild(container)

    vFocusFirst.mounted?.(container, {} as never, {} as never, null as never)

    expect(document.activeElement).toBe(container.querySelector('input'))
    container.remove()
  })

  it('falls back to the first button that is not the close button, then to the dialog itself', () => {
    const withButton = document.createElement('div')
    withButton.innerHTML = '<button class="close">x</button><button id="go">Go</button>'
    const empty = document.createElement('div')
    document.body.append(withButton, empty)

    vFocusFirst.mounted?.(withButton, {} as never, {} as never, null as never)
    expect(document.activeElement).toBe(withButton.querySelector('#go'))

    vFocusFirst.mounted?.(empty, {} as never, {} as never, null as never)
    expect(document.activeElement).toBe(empty)
    expect(empty.tabIndex).toBe(-1)
    withButton.remove()
    empty.remove()
  })
})
