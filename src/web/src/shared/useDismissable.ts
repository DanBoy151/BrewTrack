import { onBeforeUnmount, watch, type Ref } from 'vue'

/**
 * Closes a menu or popup when the user clicks, taps or presses anywhere outside it, or when keyboard focus moves out of it, so
 * nobody has to click the menu button again to get rid of it. The listener is on the document in the capture phase, so it hears
 * the press even when something in the page stops the event from bubbling (drag handles do). It only listens while the menu is open.
 * Returns the focus-out handler to put on the same element.
 */
export function useDismissable(root: Ref<HTMLElement | null>, open: Ref<boolean>) {
  function onOutside(event: Event) {
    if (root.value && !root.value.contains(event.target as Node)) open.value = false
  }

  watch(open, (isOpen) => {
    if (isOpen) document.addEventListener('pointerdown', onOutside, true)
    else document.removeEventListener('pointerdown', onOutside, true)
  })
  onBeforeUnmount(() => document.removeEventListener('pointerdown', onOutside, true))

  return {
    onFocusOut(event: FocusEvent) {
      const next = event.relatedTarget as Node | null
      if (next && root.value && !root.value.contains(next)) open.value = false
    },
  }
}
