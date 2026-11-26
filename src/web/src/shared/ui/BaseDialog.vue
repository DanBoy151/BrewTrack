<script setup lang="ts">
import { onBeforeUnmount, onMounted, ref } from 'vue'
import { lockScroll } from '../useScrollLock'

/**
 * The one modal dialog every popup in the app uses. It is drawn on top of the whole page (teleported to the body, so no
 * toolbar, sticky row or scroll area can cover it), centred on every screen size, never taller than the visible screen, and
 * scrolls inside itself. Escape closes the top-most dialog, a press on the dimmed area closes it, the page behind does not
 * scroll, and focus goes back to where it was when the dialog closes.
 */
const props = withDefaults(defineProps<{
  /** The accessible name of the dialog. */
  label: string
  /** The widest the dialog gets on a large screen. */
  width?: string
  /** alertdialog for a question the user must answer. */
  role?: 'dialog' | 'alertdialog'
}>(), { width: '32rem', role: 'dialog' })
const emit = defineEmits<{ close: [] }>()

const panel = ref<HTMLElement | null>(null)
let opener: HTMLElement | null = null
let unlock: (() => void) | null = null
let pressedOnBackdrop = false

/** Open dialogs, oldest first, so Escape only closes the one on top. */
const stack: symbol[] = (globalThis as { __dialogStack?: symbol[] }).__dialogStack ??= []
const id = Symbol(props.label)

function onKeydown(event: KeyboardEvent) {
  if (event.key !== 'Escape' || event.defaultPrevented) return
  if (stack[stack.length - 1] !== id) return
  event.preventDefault()
  emit('close')
}

/** A press only closes the dialog when it both started and ended on the dimmed area, so selecting text and letting go outside does not. */
function onBackdropDown(event: PointerEvent) {
  pressedOnBackdrop = event.target === event.currentTarget
}
function onBackdropClick(event: MouseEvent) {
  if (pressedOnBackdrop && event.target === event.currentTarget) emit('close')
  pressedOnBackdrop = false
}

onMounted(() => {
  opener = document.activeElement instanceof HTMLElement ? document.activeElement : null
  unlock = lockScroll()
  stack.push(id)
  document.addEventListener('keydown', onKeydown)
  const el = panel.value
  if (!el) return
  // On a touch screen focusing a field would pop the keyboard up over the dialog, so focus waits for a tap there.
  const touch = window.matchMedia?.('(pointer: coarse)').matches === true
  const target = touch ? null : el.querySelector<HTMLElement>('input:not([type=hidden]), select, textarea') ?? el.querySelector<HTMLElement>('.body button')
  if (target) target.focus({ preventScroll: true })
  else el.focus({ preventScroll: true })
})

onBeforeUnmount(() => {
  document.removeEventListener('keydown', onKeydown)
  const at = stack.indexOf(id)
  if (at >= 0) stack.splice(at, 1)
  unlock?.()
  if (opener?.isConnected) opener.focus({ preventScroll: true })
})
</script>

<template>
  <Teleport to="body">
    <div class="backdrop" @pointerdown="onBackdropDown" @click="onBackdropClick">
      <div ref="panel" class="dialog" :role="role" aria-modal="true" :aria-label="label" tabindex="-1" :style="{ '--dialog-width': width }">
        <header class="head">
          <h2><slot name="title">{{ label }}</slot></h2>
          <button type="button" class="close" aria-label="Close" @click="emit('close')">✕</button>
        </header>
        <div class="body"><slot /></div>
        <footer v-if="$slots.footer" class="foot"><slot name="footer" /></footer>
      </div>
    </div>
  </Teleport>
</template>

<style scoped>
.backdrop {
  position: fixed;
  inset: 0;
  z-index: var(--z-dialog);
  display: grid;
  place-items: center;
  padding: max(1rem, env(safe-area-inset-top)) max(1rem, env(safe-area-inset-right)) max(1rem, env(safe-area-inset-bottom)) max(1rem, env(safe-area-inset-left));
  background: rgb(8 12 18 / 0.55);
  animation: fade 0.15s ease-out;
}
.dialog {
  display: flex;
  flex-direction: column;
  width: min(var(--dialog-width), 100%);
  max-height: calc(100vh - 2rem);
  max-height: calc(100dvh - 2rem);
  background: var(--surface);
  color: var(--text);
  border: 1px solid var(--line);
  border-radius: 1rem;
  box-shadow: 0 20px 60px rgb(0 0 0 / 0.35);
  animation: pop 0.18s ease-out;
  outline: none;
}
.head {
  flex: none;
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 0.75rem;
  padding: 0.85rem 1.25rem 0.7rem;
  border-bottom: 1px solid var(--line);
}
h2 {
  margin: 0;
  font-size: 1.15rem;
  min-width: 0;
  overflow-wrap: anywhere;
}
.close {
  flex: none;
  display: grid;
  place-items: center;
  width: 2.25rem;
  height: 2.25rem;
  padding: 0;
  border: none;
  border-radius: 50%;
  background: transparent;
  color: var(--muted);
}
.close:hover:not(:disabled) {
  background: var(--surface-2);
  color: var(--text);
}
.body {
  flex: 1;
  min-height: 0;
  overflow-y: auto;
  overscroll-behavior: contain;
  padding: 1rem 1.25rem;
  display: grid;
  gap: 0.75rem;
  align-content: start;
}
.foot {
  flex: none;
  display: flex;
  flex-wrap: wrap;
  justify-content: flex-end;
  gap: 0.5rem;
  padding: 0.7rem 1.25rem calc(0.7rem);
  border-top: 1px solid var(--line);
}
@keyframes fade {
  from { opacity: 0; }
}
@keyframes pop {
  from { opacity: 0; transform: translateY(8px) scale(0.98); }
}
@media (max-width: 40rem) {
  .backdrop {
    padding: max(0.75rem, env(safe-area-inset-top)) 0.75rem max(0.75rem, env(safe-area-inset-bottom));
  }
  .dialog {
    max-height: calc(100vh - 1.5rem);
    max-height: calc(100dvh - 1.5rem);
  }
  .head {
    padding: 0.7rem 1rem 0.6rem;
  }
  .body {
    padding: 0.9rem 1rem;
  }
  .close {
    width: 2.75rem;
    height: 2.75rem;
  }
}
@media (prefers-reduced-motion: reduce) {
  .backdrop,
  .dialog {
    animation: none;
  }
}
</style>
