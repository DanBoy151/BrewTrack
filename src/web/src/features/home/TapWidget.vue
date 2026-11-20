<script setup lang="ts">
import { computed } from 'vue'
import { useUnits } from '../../shared/useUnits'
import { isOk, type Dashboard } from './dashboardApi'
import WidgetCard from './WidgetCard.vue'

/** What is on each tap, and what is next in its queue. Read from the tap board. */
const props = defineProps<{ dashboard: Dashboard }>()
const { format } = useUnits()

const section = computed(() => props.dashboard.taps)

const taps = computed(() => {
  if (!isOk(section.value)) return []
  return section.value.data.locations.flatMap((l) => l.taps.map((t) => ({ location: l.name, colour: l.colour ?? null, ...t })))
})
</script>

<template>
  <WidgetCard title="Taps" to="/taps" link-label="Open the tap board" :available="isOk(section)" :error="section.error">
    <p v-if="taps.length === 0" class="muted">No taps are set up yet.</p>
    <ul v-else class="taps">
      <li v-for="t in taps" :key="t.tap.id" :class="{ tinted: !!t.colour }" :style="t.colour ? { '--location-colour': t.colour } : undefined">
        <div class="head">
          <strong>{{ t.tap.name }}</strong>
          <span class="muted">{{ t.location }}</span>
        </div>
        <div v-if="t.current" class="beer">
          <span class="swatch" :style="{ background: t.current.beer.colour ?? 'var(--muted)' }" aria-hidden="true" />
          <span>{{ t.current.beer.name }}</span>
          <span v-if="t.current.beer.style" class="muted">{{ t.current.beer.style }}</span>
          <span v-if="t.current.volumeRemainingL !== null" class="muted">{{ format('volume', t.current.volumeRemainingL) }} left</span>
        </div>
        <div v-else class="muted">Empty</div>
        <div v-if="t.queue.length > 0" class="next muted">Next: {{ t.queue[0].beerName }}</div>
      </li>
    </ul>
  </WidgetCard>
</template>

<style scoped>
.taps {
  list-style: none;
  margin: 0;
  padding: 0;
  display: grid;
  grid-template-columns: repeat(auto-fill, minmax(14rem, 1fr));
  gap: 0.75rem;
}
.taps li {
  padding: 0.55rem 0.7rem;
  border: 1px solid var(--line);
  border-radius: 0.7rem;
  display: grid;
  gap: 0.25rem;
  align-content: start;
}
.taps li.tinted {
  background: color-mix(in srgb, var(--location-colour) 16%, var(--surface));
  border-color: color-mix(in srgb, var(--location-colour) 55%, var(--line));
}
.head {
  display: flex;
  justify-content: space-between;
  gap: 0.5rem;
}
.beer {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: 0.4rem;
}
.swatch {
  width: 0.8rem;
  height: 0.8rem;
  border-radius: 50%;
  border: 1px solid var(--border);
}
</style>
