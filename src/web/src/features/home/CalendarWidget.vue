<script setup lang="ts">
import { computed } from 'vue'
import { isoWeekOf } from '../../shared/isoWeek'
import { addWeeks } from '../../shared/isoWeek'
import { isOk, type Dashboard } from './dashboardApi'
import { shortDate } from './dashboardFormat'
import WidgetCard from './WidgetCard.vue'

/** This week and the next four, from the calendar read model: which brews are in a fermenter each week, and the deadline flags. */
const props = defineProps<{ dashboard: Dashboard }>()

const section = computed(() => props.dashboard.calendar)

const weeks = computed(() => {
  if (!isOk(section.value)) return []
  const { brews, fermenters, layers } = section.value.data
  const fermenterName = new Map(fermenters.map((f) => [f.id, f.name]))
  return section.value.data.weeks.map((w) => {
    const next = addWeeks(w.weekStart, 1)
    return {
      start: w.weekStart,
      label: `Week ${isoWeekOf(w.weekStart).week}`,
      current: w.isCurrent,
      brews: brews
        .filter((b) => b.startWeek !== null && b.endWeek !== null && b.startWeek < next && b.endWeek > w.weekStart)
        .map((b) => ({ id: b.id, name: b.name, where: b.fermenterId ? (fermenterName.get(b.fermenterId) ?? '') : '', starts: b.startWeek === w.weekStart })),
      deadlines: (layers.deadlines as { weekStart: string; label: string; date: string }[]).filter((d) => d.weekStart === w.weekStart),
    }
  })
})
</script>

<template>
  <WidgetCard title="Brew calendar" to="/brews" link-label="Open the brew calendar" :available="isOk(section)" :error="section.error">
    <ol class="weeks">
      <li v-for="w in weeks" :key="w.start" :class="{ current: w.current }" :aria-current="w.current ? 'date' : undefined">
        <div class="when">
          <strong>{{ w.current ? 'This week' : w.label }}</strong>
          <span class="muted">{{ shortDate(w.start) }}</span>
        </div>
        <ul class="items">
          <li v-for="b in w.brews" :key="b.id">
            <span class="name">{{ b.name }}</span>
            <span v-if="b.where" class="muted"> in {{ b.where }}</span>
            <span v-if="b.starts" class="tag">starts</span>
          </li>
          <li v-for="d in w.deadlines" :key="d.label + d.date" class="deadline">{{ d.label }}, {{ shortDate(d.date) }}</li>
          <li v-if="w.brews.length === 0 && w.deadlines.length === 0" class="muted">Nothing planned</li>
        </ul>
      </li>
    </ol>
  </WidgetCard>
</template>

<style scoped>
.weeks,
.items {
  list-style: none;
  margin: 0;
  padding: 0;
}
.weeks > li {
  display: grid;
  grid-template-columns: 8rem 1fr;
  gap: 0.5rem;
  padding: 0.4rem 0;
  border-top: 1px solid var(--border);
}
.weeks > li:first-child {
  border-top: 0;
}
.when {
  display: flex;
  flex-direction: column;
}
.current .when strong {
  color: var(--accent);
}
.tag {
  margin-left: 0.4rem;
  font-size: 0.8rem;
  color: var(--accent);
}
.deadline {
  color: var(--warn);
}
@media (max-width: 40rem) {
  .weeks > li {
    grid-template-columns: 1fr;
  }
}
</style>
