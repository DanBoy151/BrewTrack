<script setup lang="ts">
import { computed } from 'vue'
import { isOk, type Dashboard } from './dashboardApi'
import { relativeDay, shortDate } from './dashboardFormat'
import WidgetCard from './WidgetCard.vue'

/** Upcoming competition deadlines (the next 60 days). The Brewer of the Year points are one of the four tiles. */
const props = defineProps<{ dashboard: Dashboard }>()

const section = computed(() => props.dashboard.competitions)
</script>

<template>
  <WidgetCard title="Competitions" :count="isOk(section) ? section.data.deadlines.length : 0" to="/competitions" link-label="Open competitions" :available="isOk(section)" :error="section.error">
    <template v-if="isOk(section)">
      <p v-if="section.data.deadlines.length === 0" class="muted">No deadlines in the next 60 days.</p>
      <ul v-else class="rows" aria-label="Upcoming deadlines">
        <li v-for="d in section.data.deadlines" :key="d.kind + d.competitionId + d.date">
          <span>{{ d.label }}</span>
          <span class="muted">{{ shortDate(d.date) }}, {{ relativeDay(d.date, dashboard.today) }}</span>
        </li>
      </ul>
    </template>
  </WidgetCard>
</template>

<style scoped>
.rows {
  list-style: none;
  margin: 0;
  padding: 0;
}
.rows li {
  display: flex;
  flex-wrap: wrap;
  justify-content: space-between;
  gap: 0.2rem 0.6rem;
  padding: 0.4rem 0;
  border-top: 1px solid var(--line);
}
</style>
