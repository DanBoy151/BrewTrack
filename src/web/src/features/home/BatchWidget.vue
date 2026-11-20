<script setup lang="ts">
import { computed } from 'vue'
import { useUnits } from '../../shared/useUnits'
import { isOk, type Dashboard } from './dashboardApi'
import { brewfatherTrouble, latestReadingText, readingIsStale } from './dashboardFormat'
import WidgetCard from './WidgetCard.vue'

/**
 * The batches being brewed, fermented or conditioned, with the latest reading and how old it is. Readings are typed in by hand and
 * are sparse, so this says "SG 1.012, 3 days ago" rather than drawing a chart. It reads the saved copy, so it still works when
 * Brewfather is down (and says the copy may be out of date).
 */
const props = defineProps<{ dashboard: Dashboard }>()
const { format } = useUnits()

const section = computed(() => props.dashboard.batches)
const stale = computed(() => brewfatherTrouble(props.dashboard))
</script>

<template>
  <WidgetCard title="Brewfather batches" to="/batches" link-label="Open the Brewfather batches" :available="isOk(section)" :error="section.error">
    <template v-if="isOk(section)">
      <p v-if="stale" class="muted">Showing the last copy from Brewfather. It may be out of date.</p>
      <p v-if="section.data.batches.length === 0" class="muted">No batches are in progress.</p>
      <ul v-else class="batches" aria-label="Batches in progress">
        <li v-for="b in section.data.batches" :key="b.batch.id">
          <div class="head">
            <strong>{{ b.batch.name }}</strong>
            <span v-if="b.batch.batchNo !== null" class="muted">#{{ b.batch.batchNo }}</span>
            <span class="status">{{ b.batch.status }}</span>
          </div>
          <div :class="b.latest && readingIsStale(b.latest.at, dashboard.generatedAt) ? 'old' : 'muted'">
            {{ latestReadingText(b, dashboard.generatedAt, (c) => format('temperature', c)) }}
          </div>
        </li>
      </ul>
    </template>
  </WidgetCard>
</template>

<style scoped>
.batches {
  list-style: none;
  margin: 0;
  padding: 0;
}
.batches li {
  padding: 0.35rem 0;
  border-top: 1px solid var(--border);
}
.batches li:first-child {
  border-top: 0;
}
.head {
  display: flex;
  flex-wrap: wrap;
  gap: 0.2rem 0.6rem;
  align-items: baseline;
}
.status {
  margin-left: auto;
  color: var(--accent);
}
.old {
  color: var(--warn);
}
</style>
