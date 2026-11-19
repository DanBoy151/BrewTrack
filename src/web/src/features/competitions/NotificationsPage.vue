<script setup lang="ts">
import { computed, onMounted } from 'vue'
import { useNotificationStore } from './notificationStore'

/** Every deadline reminder, coming up first. A reminder stays here after its pop-up has been shown and after its deadline has passed. */
const store = useNotificationStore()
onMounted(() => void store.load())

const upcoming = computed(() => store.items.filter((n) => !n.passed))
const passed = computed(() => store.items.filter((n) => n.passed))

function dateText(value: string): string {
  return new Date(`${value}T00:00:00Z`).toLocaleDateString(undefined, { weekday: 'short', day: 'numeric', month: 'short', year: 'numeric', timeZone: 'UTC' })
}
function daysText(days: number): string {
  if (days === 0) return 'Today'
  if (days === 1) return 'Tomorrow'
  return `In ${days} days`
}
</script>

<template>
  <section class="page" aria-label="Reminders">
    <h1>Reminders</h1>
    <div v-if="store.loadError" class="banner" role="alert">
      <span>{{ store.loadError }}</span>
      <button type="button" @click="store.load()">Retry</button>
    </div>
    <p v-if="store.loaded && store.items.length === 0" class="muted empty">
      No reminders yet. One appears when a deadline is within the lead time set in Settings.
    </p>

    <section v-if="upcoming.length" aria-label="Coming up">
      <h2>Coming up</h2>
      <ul>
        <li v-for="n in upcoming" :key="n.id">
          <span class="title">{{ n.title }}</span>
          <span class="muted">{{ dateText(n.dueDate) }} · {{ daysText(n.daysLeft) }}</span>
          <span v-if="n.detail" class="muted">{{ n.detail }}</span>
        </li>
      </ul>
    </section>

    <section v-if="passed.length" aria-label="Passed">
      <h2>Passed</h2>
      <ul class="passed">
        <li v-for="n in passed" :key="n.id">
          <span class="title">{{ n.title }}</span>
          <span class="muted">{{ dateText(n.dueDate) }} · passed</span>
        </li>
      </ul>
    </section>
  </section>
</template>

<style scoped>
.page {
  display: grid;
  gap: 0.75rem;
}
h1 {
  margin: 0;
  font-size: 1.4rem;
}
h2 {
  margin: 0 0 0.4rem;
  font-size: 1.05rem;
}
ul {
  list-style: none;
  margin: 0;
  padding: 0;
  display: grid;
  gap: 0.5rem;
}
li {
  display: grid;
  gap: 0.1rem;
  background: var(--surface);
  border: 1px solid var(--line);
  border-radius: 0.7rem;
  padding: 0.6rem 0.85rem;
}
.title {
  font-weight: 600;
}
.passed li {
  opacity: 0.65;
}
.banner {
  display: flex;
  justify-content: space-between;
  gap: 0.5rem;
  padding: 0.5rem 0.75rem;
  border: 1px solid var(--warn-line);
  background: var(--warn-bg);
  color: var(--warn);
  border-radius: 0.6rem;
}
</style>
