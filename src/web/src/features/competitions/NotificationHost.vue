<script setup lang="ts">
import { onMounted, onUnmounted } from 'vue'
import { RouterLink } from 'vue-router'
import { useNotificationStore } from './notificationStore'

/**
 * Shows each deadline reminder once as a pop-up (V17). It looks for new ones when the app opens, when the window comes back
 * into focus, and every few minutes while it stays open.
 */
const store = useNotificationStore()
const REFRESH_MS = 5 * 60 * 1000
let timer: ReturnType<typeof setInterval> | undefined

function onFocus() {
  void store.load()
}

onMounted(() => {
  void store.load()
  window.addEventListener('focus', onFocus)
  timer = setInterval(() => void store.load(), REFRESH_MS)
})
onUnmounted(() => {
  window.removeEventListener('focus', onFocus)
  if (timer) clearInterval(timer)
})

function daysText(days: number): string {
  if (days === 0) return 'Today'
  if (days === 1) return 'Tomorrow'
  return `In ${days} days`
}
</script>

<template>
  <div v-if="store.popups.length > 0" class="host" role="region" aria-label="Deadline reminders">
    <article v-for="n in store.popups" :key="n.id" class="popup" role="status">
      <div class="text">
        <strong>{{ n.title }}</strong>
        <span class="muted">{{ daysText(n.daysLeft) }}</span>
      </div>
      <div class="buttons">
        <RouterLink to="/notifications" @click="store.dismiss(n.id)">All reminders</RouterLink>
        <button type="button" :aria-label="`Dismiss ${n.title}`" @click="store.dismiss(n.id)">Dismiss</button>
      </div>
    </article>
  </div>
</template>

<style scoped>
.host {
  position: fixed;
  /* The bottom corner, so a reminder never covers a screen's title or actions. */
  bottom: 1rem;
  right: 1rem;
  z-index: var(--z-toast);
  display: grid;
  gap: 0.5rem;
  width: min(22rem, calc(100vw - 2rem));
}
.popup {
  background: var(--surface);
  border: 1px solid var(--warn-line);
  border-left: 4px solid var(--warn);
  border-radius: 0.7rem;
  padding: 0.6rem 0.8rem;
  box-shadow: 0 6px 20px rgb(0 0 0 / 0.25);
  display: grid;
  gap: 0.4rem;
}
.text {
  display: grid;
  gap: 0.15rem;
}
.buttons {
  display: flex;
  justify-content: space-between;
  align-items: center;
}
@media (max-width: 40rem) {
  /* Reminders go to the bottom on a phone, so they do not cover the toasts at the top. */
  .host {
    bottom: calc(var(--nav-bottom) + 0.75rem);
    right: 0.75rem;
    left: 0.75rem;
    width: auto;
  }
}
</style>
