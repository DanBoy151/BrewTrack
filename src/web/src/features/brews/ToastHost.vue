<script setup lang="ts">
import { onUnmounted, watch } from 'vue'
import { useCalendarStore } from './calendarStore'

/** Toasts for warnings, deletions and failures. A warning or deletion carries an Undo (UI Design, sections 4.1 and 5.3). */
const store = useCalendarStore()

const AUTO_DISMISS_MS = 8000
const timers = new Map<number, ReturnType<typeof setTimeout>>()

watch(
  () => store.toasts.map((t) => t.id),
  (ids) => {
    for (const id of ids) {
      if (timers.has(id)) continue
      const toast = store.toasts.find((t) => t.id === id)
      // Errors stay until dismissed, because they say something the user needs to act on.
      if (toast && toast.kind !== 'error') timers.set(id, setTimeout(() => store.dismissToast(id), AUTO_DISMISS_MS))
    }
    for (const [id, timer] of timers) {
      if (!ids.includes(id)) {
        clearTimeout(timer)
        timers.delete(id)
      }
    }
  },
  { immediate: true },
)
onUnmounted(() => timers.forEach((t) => clearTimeout(t)))

async function undo(id: number, commandId: string) {
  store.dismissToast(id)
  await store.undo(commandId)
}

async function reload(id: number) {
  store.dismissToast(id)
  await store.load()
}
</script>

<template>
  <div class="toasts" role="status" aria-live="polite">
    <div v-for="t in store.toasts" :key="t.id" class="toast" :class="t.kind" data-testid="toast">
      <span class="icon" aria-hidden="true">{{ t.kind === 'error' ? '✕' : t.kind === 'warn' ? '⚠' : '✓' }}</span>
      <span class="text">{{ t.text }}</span>
      <button v-if="t.undoCommandId" type="button" class="link" @click="undo(t.id, t.undoCommandId)">Undo</button>
      <button v-if="t.reload" type="button" class="link" @click="reload(t.id)">Reload</button>
      <button type="button" class="link" aria-label="Dismiss" @click="store.dismissToast(t.id)">✕</button>
    </div>
  </div>
</template>

<style scoped>
.toasts {
  position: fixed;
  bottom: calc(1rem + env(safe-area-inset-bottom));
  left: calc(50% + var(--nav-left) / 2);
  transform: translateX(-50%);
  display: grid;
  gap: 0.5rem;
  z-index: var(--z-toast);
  width: min(32rem, calc(100vw - var(--nav-left) - 2rem));
}
.toast {
  display: flex;
  align-items: center;
  gap: 0.6rem;
  padding: 0.6rem 0.8rem;
  background: var(--surface);
  border: 1px solid var(--line-strong);
  border-radius: 0.6rem;
  box-shadow: 0 4px 16px rgb(0 0 0 / 0.18);
}
.toast.warn {
  background: var(--warn-bg);
  border-color: var(--warn-line);
  color: var(--warn);
}
.toast.error {
  border-color: var(--danger);
  color: var(--danger);
  background: var(--surface);
}
.text {
  flex: 1;
}
.link {
  background: none;
  border: none;
  padding: 0.2rem 0.4rem;
  color: inherit;
  text-decoration: underline;
  font-weight: 600;
}
@media (max-width: 40rem) {
  /* On a phone the toasts sit at the top, clear of the action bar and the thumb. */
  .toasts {
    bottom: auto;
    top: calc(0.75rem + env(safe-area-inset-top));
  }
  .link {
    min-height: 44px;
    min-width: 44px;
  }
}
</style>
