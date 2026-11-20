import { fireEvent, render, screen } from '@testing-library/vue'
import { describe, expect, it, vi } from 'vitest'
import { defineComponent, h, withDirectives } from 'vue'
import { vCloseOnOutside } from './closeOnOutside'

const tick = () => new Promise((resolve) => setTimeout(resolve, 5))

function mountPanel(onClose: () => void) {
  const Panel = defineComponent({
    render: () =>
      h('div', [
        h('button', 'outside'),
        withDirectives(h('aside', { 'data-testid': 'panel' }, [h('button', 'inside')]), [[vCloseOnOutside, onClose]]),
        h('div', { 'aria-modal': 'true' }, [h('button', 'in a dialog')]),
      ]),
  })
  return render(Panel)
}

describe('closing a side panel by pressing outside it', () => {
  it('closes on a press outside, but not inside the panel or inside a modal dialog above it', async () => {
    const onClose = vi.fn()
    mountPanel(onClose)
    await tick()

    await fireEvent.pointerDown(screen.getByText('inside'))
    await fireEvent.pointerDown(screen.getByTestId('panel'))
    await fireEvent.pointerDown(screen.getByText('in a dialog'))
    expect(onClose).not.toHaveBeenCalled()

    await fireEvent.pointerDown(screen.getByText('outside'))
    expect(onClose).toHaveBeenCalledTimes(1)
  })

  it('ignores the press that opened the panel, and stops listening once the panel is gone', async () => {
    const onClose = vi.fn()
    const { unmount } = mountPanel(onClose)
    document.body.dispatchEvent(new Event('pointerdown', { bubbles: true }))   // before the listener has started
    expect(onClose).not.toHaveBeenCalled()

    await tick()
    unmount()
    document.body.dispatchEvent(new Event('pointerdown', { bubbles: true }))
    expect(onClose).not.toHaveBeenCalled()
  })
})
