import type { ObjectDirective } from 'vue'

/**
 * Puts keyboard focus inside a dialog when it opens, on its first field (or first button), so Escape, Tab and the arrow keys
 * work straight away and a screen reader starts inside the dialog. Use as <div v-focus-first>.
 */
export const vFocusFirst: ObjectDirective<HTMLElement> = {
  mounted(el) {
    const target = el.querySelector<HTMLElement>('input:not([type=hidden]), select, textarea') ??
      el.querySelector<HTMLElement>('button:not(.close)') ?? el
    if (target === el) el.tabIndex = -1
    target.focus({ preventScroll: true })
  },
}
