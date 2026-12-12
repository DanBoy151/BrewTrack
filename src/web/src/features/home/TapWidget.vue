<script setup lang="ts">
import { computed } from 'vue'
import { RouterLink } from 'vue-router'
import KegGlass from '../../shared/ui/KegGlass.vue'
import { useUnits } from '../../shared/useUnits'
import { isOk, type Dashboard } from './dashboardApi'
import { shortDate } from './dashboardFormat'
import { isLow, runningOut } from './homeSummary'
import WidgetCard from './WidgetCard.vue'

/**
 * What is on each tap and what is next in its queue. Read from the tap board. When a scale reports how much is left, a glass shows
 * it; until then the tap shows the beer's colour, and when its keg is due to run out.
 */
const props = defineProps<{ dashboard: Dashboard }>()
const { format } = useUnits()

const section = computed(() => props.dashboard.taps)
const soon = computed(() => runningOut(props.dashboard))

const taps = computed(() => {
  if (!isOk(section.value)) return []
  return section.value.data.locations.flatMap((l) => l.taps.map((t) => ({ location: l.name, colour: l.colour ?? null, ...t })))
})

type Tap = (typeof taps.value)[number]

const since = (t: Tap) => shortDate(t.current!.since.slice(0, 10))

function runsOut(t: Tap): string | null {
  const due = t.current ? soon.value.get(t.current.kegFill.id) : undefined
  if (!due) return null
  return due.late ? 'Should have run out' : `Runs out week of ${shortDate(due.lastWeek)}`
}
</script>

<template>
  <WidgetCard title="On tap" to="/taps" link-label="Open the tap board" :available="isOk(section)" :error="section.error">
    <p v-if="taps.length === 0" class="muted">No taps are set up yet.</p>
    <ul v-else class="tap-grid" aria-label="Taps">
      <li v-for="t in taps" :key="t.tap.id" :class="{ tinted: !!t.colour }" :style="t.colour ? { '--location-colour': t.colour } : undefined">
        <RouterLink to="/taps">
          <KegGlass
            v-if="t.current && t.current.volumeRemainingL !== null"
            :label="`${format('volume', t.current.volumeRemainingL)} of ${format('volume', t.current.kegFill.volumeL)} left`"
            :remaining="t.current.volumeRemainingL"
            :capacity="t.current.kegFill.volumeL"
            :colour="t.current.beer.colour"
          />
          <span
            v-else
            class="swatch"
            :class="{ none: !t.current }"
            :style="t.current ? { background: t.current.beer.colour ?? 'var(--muted)' } : undefined"
            aria-hidden="true"
          />
          <span class="text" :title="[t.current?.beer.name, t.current?.beer.style].filter(Boolean).join(' · ') || undefined">
            <strong v-if="t.current">{{ t.current.beer.name }}</strong>
            <strong v-else>Empty</strong>
            <span class="muted small">{{ t.tap.name }} · {{ t.location }}</span>
            <span v-if="t.current || t.queue.length > 0" class="small status">
              <template v-if="t.current">
                <span
                  v-if="t.current.volumeRemainingL !== null"
                  class="left"
                  :class="{ low: isLow(t.current.volumeRemainingL, t.current.kegFill.volumeL) }"
                >{{ format('volume', t.current.volumeRemainingL) }} left</span>
                <span v-if="runsOut(t)" class="left low">{{ runsOut(t) }}</span>
                <span v-else-if="t.current.volumeRemainingL === null" class="muted">On since {{ since(t) }}</span>
              </template>
              <span v-if="t.current && t.queue.length > 0" class="muted"> · </span>
              <span v-if="t.queue.length > 0" class="muted">Next: {{ t.queue[0].beerName }}</span>
            </span>
          </span>
        </RouterLink>
      </li>
    </ul>
  </WidgetCard>
</template>

<style scoped>
.tap-grid {
  list-style: none;
  margin: 0;
  padding: 0;
  display: grid;
  grid-template-columns: repeat(auto-fill, minmax(min(12.5rem, 100%), 1fr));
  gap: 0.45rem;
}
li {
  display: grid;
  min-width: 0;
  border: 1px solid var(--line);
  border-radius: 0.75rem;
}
li.tinted {
  background: color-mix(in srgb, var(--location-colour) 16%, var(--surface));
  border-color: color-mix(in srgb, var(--location-colour) 55%, var(--line));
}
li:hover {
  border-color: var(--accent);
}
a {
  display: flex;
  gap: 0.6rem;
  padding: 0.4rem 0.6rem;
  --glass-width: 1.5rem;
  --glass-height: 2.9rem;
  color: var(--text);
  text-decoration: none;
}
.text {
  display: grid;
  align-content: center;
  min-width: 0;
  line-height: 1.25;
}
/* Each line stays on one row and is cut with an ellipsis, so every tap box is the same small height. */
.text > * {
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}
.swatch {
  flex: none;
  align-self: stretch;
  width: 0.5rem;
  border-radius: 0.25rem;
}
.swatch.none {
  border: 1px dashed var(--line-strong);
}
.small {
  font-size: 0.8rem;
}
.left {
  font-size: 0.85rem;
  font-weight: 600;
}
.low {
  color: var(--warn);
}
@media (max-width: 43.74rem) {
  .tap-grid {
    grid-template-columns: repeat(2, minmax(0, 1fr));
  }
  a {
    gap: 0.5rem;
    padding: 0.4rem 0.5rem;
  }
}
</style>
