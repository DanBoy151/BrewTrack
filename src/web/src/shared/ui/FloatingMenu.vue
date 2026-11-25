<script setup lang="ts">
import { nextTick, onBeforeUnmount, ref, watch } from 'vue'

/**
 * A menu or small popup that opens from a button. It is drawn on top of everything (teleported to the body), so a scrolling
 * area, a sticky header or another row can never clip it or cover it. On a large screen it sits next to its button and flips
 * above it when there is no room below; on a phone it opens as a centred card over a dimmed screen with big, easy-to-hit rows.
 * It closes on Escape, on a press outside, on Tab, and when the page is resized. Arrow keys move through the items.
 */
const props = withDefaults(defineProps<{
  open: boolean
  /** The button the menu opens from. */
  anchor: HTMLElement | null
  /** The accessible name, also shown as the heading of the phone card. */
  label: string
  align?: 'start' | 'end'
  role?: 'menu' | 'dialog'
  width?: string
}>(), { align: 'end', role: 'menu', width: undefined })
const emit = defineEmits<{ close: [] }>()

const el = ref<HTMLElement | null>(null)
const card = ref(false)
const placed = ref(false)
const pos = ref({ top: 0, left: 0, maxHeight: 0 })

const ITEMS = '[role="menuitem"]:not(:disabled), [role="menuitemradio"]:not(:disabled), [role="menuitemcheckbox"]:not(:disabled)'

function place() {
  const anchor = props.anchor
  const menu = el.value
  if (!anchor || !menu || card.value) return
  const rect = anchor.getBoundingClientRect()
  const gap = 4
  const pad = 8
  const width = menu.offsetWidth
  const height = menu.scrollHeight
  const below = window.innerHeight - rect.bottom - gap - pad
  const above = rect.top - gap - pad
  const left = Math.min(Math.max(props.align === 'end' ? rect.right - width : rect.left, pad), Math.max(pad, window.innerWidth - width - pad))
  if (height <= below || below >= above) {
    pos.value = { top: rect.bottom + gap, left, maxHeight: Math.max(below, 120) }
  } else {
    const room = Math.max(above, 120)
    pos.value = { top: Math.max(pad, rect.top - gap - Math.min(height, room)), left, maxHeight: room }
  }
  placed.value = true
}

function onPointerDown(event: PointerEvent) {
  const target = event.target as Node | null
  if (!target) return
  if (el.value?.contains(target) || props.anchor?.contains(target)) return
  emit('close')
}

function onKeydown(event: KeyboardEvent) {
  if (event.key === 'Escape') {
    event.preventDefault()
    event.stopPropagation()
    emit('close')
    props.anchor?.focus({ preventScroll: true })
  }
}

function onMenuKeydown(event: KeyboardEvent) {
  if (event.key === 'Tab') {
    emit('close')
    return
  }
  if (props.role !== 'menu') return
  const items = [...(el.value?.querySelectorAll<HTMLElement>(ITEMS) ?? [])]
  if (items.length === 0) return
  const at = items.indexOf(document.activeElement as HTMLElement)
  let next = -1
  if (event.key === 'ArrowDown') next = (at + 1) % items.length
  else if (event.key === 'ArrowUp') next = (at <= 0 ? items.length : at) - 1
  else if (event.key === 'Home') next = 0
  else if (event.key === 'End') next = items.length - 1
  if (next < 0) return
  event.preventDefault()
  items[next].focus()
}

const reposition = () => place()

function attach() {
  document.addEventListener('pointerdown', onPointerDown, true)
  document.addEventListener('keydown', onKeydown, true)
  window.addEventListener('resize', reposition)
  window.addEventListener('scroll', reposition, true)
}
function detach() {
  document.removeEventListener('pointerdown', onPointerDown, true)
  document.removeEventListener('keydown', onKeydown, true)
  window.removeEventListener('resize', reposition)
  window.removeEventListener('scroll', reposition, true)
}

watch(() => props.open, async (isOpen) => {
  if (!isOpen) {
    detach()
    placed.value = false
    return
  }
  card.value = window.matchMedia?.('(max-width: 40rem)').matches === true
  placed.value = card.value
  await nextTick()
  place()
  attach()
  const first = el.value?.querySelector<HTMLElement>(ITEMS) ?? el.value?.querySelector<HTMLElement>('button, input, [tabindex]')
  // On a touch screen a text field would raise the keyboard straight away, so only menus take focus there.
  if (first && (props.role === 'menu' || !card.value)) first.focus({ preventScroll: true })
})

onBeforeUnmount(detach)
</script>

<template>
  <Teleport to="body">
    <div v-if="open" :class="card ? 'scrim' : 'layer'" data-floating-layer>
      <div
        ref="el"
        class="floating"
        :class="{ card }"
        :role="role"
        :aria-label="label"
        :style="card ? { '--menu-width': width } : { top: `${pos.top}px`, left: `${pos.left}px`, maxHeight: `${pos.maxHeight}px`, visibility: placed ? 'visible' : 'hidden', '--menu-width': width }"
        @keydown="onMenuKeydown"
      >
        <p v-if="card" class="title">{{ label }}</p>
        <slot />
      </div>
    </div>
  </Teleport>
</template>

<style scoped>
.layer,
.scrim {
  position: fixed;
  inset: 0;
  z-index: var(--z-menu);
}
.layer {
  pointer-events: none;
}
.floating {
  display: grid;
  align-content: start;
  min-width: 10rem;
  width: var(--menu-width, auto);
  max-width: calc(100vw - 1rem);
  overflow-y: auto;
  overscroll-behavior: contain;
  background: var(--surface);
  color: var(--text);
  border: 1px solid var(--line-strong);
  border-radius: 0.65rem;
  box-shadow: 0 10px 30px rgb(0 0 0 / 0.3);
  padding: 0.3rem;
}
.layer .floating {
  position: fixed;
  pointer-events: auto;
}
.scrim {
  display: grid;
  place-items: center;
  padding: 1rem;
  background: rgb(8 12 18 / 0.5);
  animation: fade 0.12s ease-out;
}
.floating.card {
  width: min(var(--menu-width, 20rem), 100%);
  max-height: calc(100vh - 2rem);
  max-height: calc(100dvh - 2rem);
  border-radius: 1rem;
  padding: 0.5rem;
  box-shadow: 0 20px 60px rgb(0 0 0 / 0.4);
}
.title {
  margin: 0;
  padding: 0.4rem 0.75rem 0.6rem;
  font-weight: 600;
  color: var(--muted);
  overflow-wrap: anywhere;
}
.floating :slotted(button) {
  text-align: left;
  border: none;
  background: transparent;
  border-radius: 0.45rem;
  white-space: nowrap;
}
.floating :slotted(button:hover:not(:disabled)),
.floating :slotted(button:focus-visible) {
  background: var(--surface-2);
}
.floating :slotted(button.danger) {
  color: var(--danger);
}
.card :slotted(button) {
  min-height: 3rem;
  font-size: 1rem;
  white-space: normal;
}
@keyframes fade {
  from { opacity: 0; }
}
@media (prefers-reduced-motion: reduce) {
  .scrim {
    animation: none;
  }
}
</style>
