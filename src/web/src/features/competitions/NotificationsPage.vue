<script setup lang="ts">
import { computed, onMounted } from 'vue'
import PageHeader from '../../shared/ui/PageHeader.vue'
import { useNotificationStore } from './notificationStore'

/** Every deadline reminder, coming up first. A reminder stays here after its pop-up has been shown and after its deadline has passed. */
const store = useNotificationStore()
onMounted(() => void store.load())

const upcoming = computed(() => store.items.filter((n) => !n.passed))
const passed = computed(() => store.items.filter((n) => n.passed))

function dateText(value: string): string {
  return new Date(`${value}T00:00:00Z`).toLocaleDateString('en-GB', { weekday: 'short', day: 'numeric', month: 'short', year: 'numeric', timeZone: 'UTC' })
}
function daysText(days: number): string {
  if (days === 0) return 'Today'
  if (days === 1) return 'Tomorrow'
  return `In ${days} days`
}
/** The big figures on the badge beside a reminder. The full date is in words next to it, so the badge is only decoration. */
function badge(value: string): { day: string; month: string } {
  const date = new Date(`${value}T00:00:00Z`)
  return {
    day: date.toLocaleDateString('en-GB', { day: 'numeric', timeZone: 'UTC' }),
    month: date.toLocaleDateString('en-GB', { month: 'short', timeZone: 'UTC' }),
  }
}

const subtitle = computed(() => {
  if (!store.loaded) return undefined
  const n = upcoming.value.length
  return n === 0 ? 'Nothing coming up' : `${n} coming up`
})
</script>

<template>
  <section class="page" aria-label="Reminders">
    <PageHeader title="Reminders" :subtitle="subtitle" />
    <div v-if="store.loadError" class="banner" role="alert">
      <span>{{ store.loadError }}</span>
      <button type="button" @click="store.load()">Retry</button>
    </div>
    <p v-if="!store.loaded && !store.loadError" class="muted">Loading…</p>
    <p v-else-if="store.loaded && store.items.length === 0" class="muted empty card">
      No reminders yet. One appears when a deadline is within the lead time set in Settings.
    </p>

    <section v-if="upcoming.length" class="card" aria-label="Coming up">
      <h2>Coming up</h2>
      <ul>
        <li v-for="n in upcoming" :key="n.id">
          <span class="badge" aria-hidden="true"><strong>{{ badge(n.dueDate).day }}</strong>{{ badge(n.dueDate).month }}</span>
          <span class="text">
            <span class="title">{{ n.title }}</span>
            <span class="muted">{{ dateText(n.dueDate) }} · {{ daysText(n.daysLeft) }}</span>
            <span v-if="n.detail" class="muted">{{ n.detail }}</span>
          </span>
        </li>
      </ul>
    </section>

    <section v-if="passed.length" class="card" aria-label="Passed">
      <h2>Passed</h2>
      <ul class="passed">
        <li v-for="n in passed" :key="n.id">
          <span class="badge" aria-hidden="true"><strong>{{ badge(n.dueDate).day }}</strong>{{ badge(n.dueDate).month }}</span>
          <span class="text">
            <span class="title">{{ n.title }}</span>
            <span class="muted">{{ dateText(n.dueDate) }} · passed</span>
          </span>
        </li>
      </ul>
    </section>
  </section>
</template>

<style scoped>
.page {
  display: grid;
  grid-template-columns: minmax(0, 1fr);
  gap: 0.75rem;
  max-width: 48rem;
}
h2 {
  margin: 0 0 0.25rem;
  font-size: 1.05rem;
}
ul {
  list-style: none;
  margin: 0;
  padding: 0;
}
li {
  display: flex;
  gap: 0.85rem;
  padding: 0.6rem 0;
  border-top: 1px solid var(--line);
}
.badge {
  flex: none;
  display: grid;
  justify-items: center;
  align-content: center;
  width: 3.25rem;
  height: 3.25rem;
  border-radius: 0.65rem;
  background: var(--accent-soft);
  color: var(--accent);
  font-size: 0.75rem;
  font-weight: 600;
  line-height: 1.1;
}
.badge strong {
  font-family: var(--font-heading);
  font-size: 1.25rem;
}
.passed .badge {
  background: var(--surface-2);
  color: var(--muted);
}
.text {
  display: grid;
  align-content: center;
  min-width: 0;
}
.title {
  font-weight: 600;
}
.empty {
  margin: 0;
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
