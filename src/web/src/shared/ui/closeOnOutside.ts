import type { ObjectDirective } from 'vue'

type Handler = () => void
const handlers = new WeakMap<HTMLElement, (event: PointerEvent) => void>()

/**
 * Closes a side panel or drawer when the user presses anywhere outside it, so there is no need to hunt for the close button.
 * Use as <aside v-close-on-outside="onClose">. A press inside a modal dialog or an open menu does not count (a panel can open a dialog over
 * itself), and the listener only starts after the press that opened the panel has finished.
 */
export const vCloseOnOutside: ObjectDirective<HTMLElement, Handler> = {
  mounted(el, binding) {
    const listener = (event: PointerEvent) => {
      const target = event.target as Element | null
      if (!target || el.contains(target)) return
      if (target.closest('[aria-modal="true"], [data-floating-layer]')) return
      binding.value()
    }
    handlers.set(el, listener)
    setTimeout(() => {
      if (handlers.get(el) === listener) document.addEventListener('pointerdown', listener, true)
    }, 0)
  },
  unmounted(el) {
    const listener = handlers.get(el)
    if (listener) document.removeEventListener('pointerdown', listener, true)
    handlers.delete(el)
  },
}
