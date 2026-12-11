<script setup lang="ts">
import { computed } from 'vue'
import { RouterLink } from 'vue-router'
import { useUnits } from '../../shared/useUnits'
import UnitDisplay from '../../shared/ui/UnitDisplay.vue'
import { isOk, type CurrentBatch, type Dashboard } from './dashboardApi'
import { brewfatherTrouble, latestReadingText, readingIsStale, shortDate } from './dashboardFormat'
import { timeline, type TimelineBrew } from './homeSummary'
import WidgetCard from './WidgetCard.vue'

/**
 * This week and the next four, a row for each fermenter. A brew that is fermenting carries its latest Brewfather reading. On a
 * phone the weeks do not fit, so each fermenter lists its brews with their dates and how far through they are.
 */
const props = defineProps<{ dashboard: Dashboard }>()
const { format } = useUnits()

const calendar = computed(() => props.dashboard.calendar)
const batches = computed(() => props.dashboard.batches)
const model = computed(() => timeline(props.dashboard))
const stale = computed(() => brewfatherTrouble(props.dashboard))
const columns = computed(() => model.value.weeks.length)

const reading = (batch: CurrentBatch) => latestReadingText(batch, props.dashboard.generatedAt, (c) => format('temperature', c))
const isOld = (batch: CurrentBatch | null) => !!batch?.latest && readingIsStale(batch.latest.at, props.dashboard.generatedAt)

function detail(brew: TimelineBrew): string {
  if (brew.batch) return reading(brew.batch)
  if (brew.planned) return `Planned · starts ${shortDate(brew.startWeek)}`
  return brew.style ?? 'In the fermenter'
}
const dates = (brew: TimelineBrew) =>
  brew.startWeek === brew.lastWeek ? `Week of ${shortDate(brew.startWeek)}` : `Weeks of ${shortDate(brew.startWeek)} to ${shortDate(brew.lastWeek)}`
</script>

<template>
  <WidgetCard
    title="Fermenters"
    to="/brews"
    link-label="Open the brew calendar"
    :available="isOk(calendar) || isOk(batches)"
    :error="calendar.error"
  >
    <p v-if="stale" class="muted note">Showing the last copy from Brewfather. It may be out of date.</p>
    <p v-if="!isOk(calendar)" class="warn note" role="status">{{ calendar.error ?? 'The calendar could not be read just now.' }}</p>
    <p v-else-if="model.rows.length === 0" class="muted note">No fermenters yet.</p>
    <p v-if="!isOk(batches)" class="warn note" role="status">{{ batches.error ?? 'The batches could not be read just now.' }}</p>

    <div v-if="model.rows.length" class="timeline" :style="{ '--weeks': columns }">
      <div class="head" aria-hidden="true">
        <span />
        <span v-for="w in model.weeks" :key="w.start" :class="{ current: w.current }">{{ w.current ? 'This week' : shortDate(w.start) }}</span>
      </div>
      <ul aria-label="Fermenter timeline">
        <li v-for="row in model.rows" :key="row.id" class="row">
          <div class="vessel">
            <strong>{{ row.name }}</strong>
            <span class="muted"><UnitDisplay kind="volume" :value="row.capacityL" /></span>
          </div>
          <ul class="track" :aria-label="row.name">
            <li v-if="row.brews.length === 0" class="free muted">Free</li>
            <li v-for="brew in row.brews" :key="brew.id" :style="{ gridColumn: `${brew.column + 1} / span ${brew.span}`, gridRow: brew.lane + 1 }">
              <RouterLink to="/brews" class="block" :class="{ planned: brew.planned, old: isOld(brew.batch) }">
                <span class="swatch" :style="{ background: brew.colour }" aria-hidden="true" />
                <span class="text">
                  <strong>{{ brew.name }}</strong>
                  <span class="detail">{{ detail(brew) }}</span>
                  <span class="dates">{{ dates(brew) }}</span>
                  <span class="bar" aria-hidden="true"><span :style="{ width: `${brew.progress * 100}%` }" /></span>
                </span>
              </RouterLink>
            </li>
          </ul>
        </li>
      </ul>
    </div>

    <template v-if="model.unlinked.length">
      <h3>Not on the calendar</h3>
      <ul class="unlinked" aria-label="Fermenting beers not on the calendar">
        <li v-for="b in model.unlinked" :key="b.batch.id">
          <RouterLink to="/batches">
            <strong>{{ b.batch.name }}</strong>
            <span v-if="b.batch.batchNo !== null" class="muted">#{{ b.batch.batchNo }}</span>
            <span :class="isOld(b) ? 'warn' : 'muted'">{{ reading(b) }}</span>
          </RouterLink>
        </li>
      </ul>
    </template>
  </WidgetCard>
</template>

<style scoped>
ul {
  list-style: none;
  margin: 0;
  padding: 0;
}
.note {
  margin: 0 0 0.5rem;
}
.warn {
  color: var(--warn);
}
.head,
.row {
  display: grid;
  grid-template-columns: 7.5rem minmax(0, 1fr);
}
.head {
  position: sticky;
  top: -2px;
  z-index: 1;
  background: var(--surface);
  grid-template-columns: 7.5rem repeat(var(--weeks), minmax(0, 1fr));
  padding-bottom: 0.35rem;
  border-bottom: 1px solid var(--line);
  color: var(--muted);
  font-size: 0.8rem;
  font-weight: 600;
}
.head .current {
  color: var(--accent);
}
.row {
  align-items: center;
  border-bottom: 1px solid var(--line);
}
.vessel {
  display: grid;
  min-width: 0;
  padding-right: 0.5rem;
  overflow-wrap: anywhere;
}
.vessel .muted {
  font-size: 0.8rem;
}
.track {
  display: grid;
  grid-template-columns: repeat(var(--weeks), minmax(0, 1fr));
  grid-auto-rows: minmax(3rem, auto);
  gap: 0.25rem 0;
  padding: 0.35rem 0;
}
.track li {
  display: grid;
  min-width: 0;
  padding: 0 0.15rem;
}
.free {
  grid-column: 1 / -1;
  align-content: center;
  font-size: 0.85rem;
}
.block {
  display: flex;
  align-items: center;
  gap: 0.5rem;
  min-width: 0;
  padding: 0.25rem 0.5rem;
  overflow: hidden;
  background: var(--bg);
  border: 1px solid var(--line);
  border-radius: 0.6rem;
  color: var(--text);
  text-decoration: none;
}
.block:hover {
  border-color: var(--accent);
}
.block.planned {
  background: var(--surface);
  border: 1px dashed var(--line-strong);
}
.block.old {
  border-color: var(--warn-line);
}
.swatch {
  flex: none;
  align-self: stretch;
  width: 0.5rem;
  border-radius: 0.25rem;
}
.text {
  display: grid;
  min-width: 0;
  line-height: 1.25;
}
.text strong,
.detail {
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}
.detail {
  color: var(--muted);
  font-size: 0.8rem;
}
.old .detail {
  color: var(--warn);
}
/* The columns say the dates on a wide screen, so they are only read out there. */
.dates {
  position: absolute;
  width: 1px;
  height: 1px;
  overflow: hidden;
  clip: rect(0 0 0 0);
  white-space: nowrap;
}
.bar {
  display: none;
}
h3 {
  margin: 0.75rem 0 0.25rem;
  font-size: 0.9rem;
  color: var(--muted);
}
.unlinked a {
  display: flex;
  flex-wrap: wrap;
  gap: 0.2rem 0.6rem;
  padding: 0.35rem 0;
  color: var(--text);
  text-decoration: none;
}
@media (max-width: 43.74rem) {
  .head {
    display: none;
  }
  .row {
    grid-template-columns: minmax(0, 1fr);
    padding: 0.4rem 0;
  }
  .vessel {
    display: flex;
    gap: 0.5rem;
    align-items: baseline;
  }
  .track {
    display: flex;
    flex-direction: column;
    gap: 0.35rem;
    padding: 0.3rem 0 0;
  }
  .track li {
    padding: 0;
  }
  .text {
    flex: 1;
  }
  .detail {
    white-space: normal;
  }
  .dates {
    position: static;
    width: auto;
    height: auto;
    clip: auto;
    color: var(--muted);
    font-size: 0.8rem;
    white-space: normal;
  }
  .bar {
    display: block;
    height: 0.3rem;
    margin-top: 0.3rem;
    border-radius: 0.2rem;
    background: var(--surface-2);
  }
  .bar span {
    display: block;
    height: 100%;
    border-radius: 0.2rem;
    background: var(--accent);
  }
}
</style>
