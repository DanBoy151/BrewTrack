<script setup lang="ts">
import { computed } from 'vue'
import { RouterLink } from 'vue-router'
import type { Dashboard } from './dashboardApi'
import { alerts, unreadSources } from './homeSummary'
import WidgetCard from './WidgetCard.vue'

/** The things worth doing something about. Each one links to the screen that can deal with it. */
const props = defineProps<{ dashboard: Dashboard }>()

const items = computed(() => alerts(props.dashboard))
const unread = computed(() => unreadSources(props.dashboard))
</script>

<template>
  <WidgetCard title="Needs attention" :count="items.length" available>
    <p v-if="unread.length" class="unread" role="status">The {{ unread.join(' and ') }} could not be read just now, so this list may be missing something.</p>
    <p v-if="items.length === 0 && unread.length === 0" class="muted">Nothing needs you right now.</p>
    <ul v-else-if="items.length" aria-label="Needs attention">
      <li v-for="a in items" :key="a.key">
        <RouterLink :to="a.to">
          <span class="dot" :class="a.tone" aria-hidden="true" />
          <span class="text">
            <strong>{{ a.title }}</strong>
            <span class="muted">{{ a.detail }}</span>
          </span>
        </RouterLink>
      </li>
    </ul>
  </WidgetCard>
</template>

<style scoped>
ul {
  list-style: none;
  margin: 0;
  padding: 0;
}
li {
  border-top: 1px solid var(--line);
}
a {
  display: flex;
  gap: 0.65rem;
  min-height: 2.75rem;
  padding: 0.45rem 0;
  color: var(--text);
  text-decoration: none;
}
a:hover strong {
  text-decoration: underline;
}
.dot {
  flex: none;
  width: 0.6rem;
  height: 0.6rem;
  margin-top: 0.4rem;
  border-radius: 50%;
}
.danger {
  background: var(--danger);
}
.warn {
  background: var(--warn-line);
}
.info {
  background: var(--accent);
}
.text {
  display: grid;
  min-width: 0;
}
.text .muted {
  font-size: 0.85rem;
}
p {
  margin: 0;
}
.unread {
  color: var(--warn);
}
</style>
