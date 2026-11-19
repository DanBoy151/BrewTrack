<script setup lang="ts">
import { computed } from 'vue'
import { isOk, type Dashboard } from './dashboardApi'
import { relativeDay, shortDate } from './dashboardFormat'
import WidgetCard from './WidgetCard.vue'

/** Upcoming competition deadlines (the next 60 days) and the Brewer of the Year points for this season. */
const props = defineProps<{ dashboard: Dashboard }>()

const section = computed(() => props.dashboard.competitions)
</script>

<template>
  <WidgetCard title="Competitions" to="/competitions" link-label="Open competitions" :available="isOk(section)" :error="section.error">
    <template v-if="isOk(section)">
      <h3>Brewer of the Year {{ section.data.boty.year }}</h3>
      <p class="boty">
        <strong>{{ section.data.boty.totalPoints }}</strong> {{ section.data.boty.totalPoints === 1 ? 'point' : 'points' }}
        <span class="muted">
          {{ section.data.boty.medals.gold }} gold, {{ section.data.boty.medals.silver }} silver, {{ section.data.boty.medals.bronze }} bronze
        </span>
      </p>

      <h3>Deadlines</h3>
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
h3 {
  margin: 0.5rem 0 0.25rem;
  font-size: 0.9rem;
  color: var(--muted);
  font-weight: 600;
}
.boty {
  margin: 0;
}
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
  padding: 0.25rem 0;
}
</style>
