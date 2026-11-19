<script setup lang="ts">
import { computed } from 'vue'
import { KIND_LABEL } from './deadlines'
import type { DeadlineMarker } from './competitionsApi'

/**
 * The competition deadlines as flags in the week each falls in (UI Design, section 4: pinned to the top of the grid, not inside
 * a fermenter row). Several in one week stack. A hand-edited date carries a pencil.
 */
const props = defineProps<{ markers: DeadlineMarker[]; weeks: { weekStart: string }[] }>()

const byWeek = computed(() => {
  const result: { column: number; markers: DeadlineMarker[] }[] = []
  props.weeks.forEach((week, index) => {
    const inWeek = props.markers.filter((m) => m.weekStart === week.weekStart)
    if (inWeek.length > 0) result.push({ column: index + 1, markers: inWeek })
  })
  return result
})

function dateText(value: string): string {
  return new Date(`${value}T00:00:00Z`).toLocaleDateString(undefined, { weekday: 'short', day: 'numeric', month: 'short', timeZone: 'UTC' })
}
</script>

<template>
  <div class="layer" :style="{ gridTemplateColumns: `repeat(${weeks.length}, 1fr)` }" data-testid="deadline-layer">
    <div v-for="slot in byWeek" :key="slot.column" class="slot" :style="{ gridColumn: slot.column }">
      <span
        v-for="m in slot.markers"
        :key="`${m.competitionId}-${m.kind}`"
        class="flag"
        :class="m.kind"
        :title="`${m.label} · ${dateText(m.date)}${m.isManual ? ' (edited)' : ''}`"
        :data-kind="m.kind"
        :data-week="m.weekStart"
      >
        <span class="kind">{{ KIND_LABEL[m.kind] ?? m.kind }}</span>
        <span class="who">{{ m.competitionName }}</span>
        <span v-if="m.isManual" class="sr-only"> (edited)</span><span v-if="m.isManual" aria-hidden="true">✎</span>
      </span>
    </div>
  </div>
</template>

<style scoped>
.layer {
  position: relative;
  display: grid;
  min-height: 2.2rem;
  padding: 0.2rem 0;
  pointer-events: none;
}
.slot {
  display: grid;
  align-content: start;
  gap: 0.15rem;
  padding: 0 0.15rem;
  min-width: 0;
}
.flag {
  display: flex;
  gap: 0.25rem;
  align-items: baseline;
  min-width: 0;
  overflow: hidden;
  white-space: nowrap;
  font-size: 0.72rem;
  line-height: 1.2;
  padding: 0.1rem 0.35rem;
  border-radius: 0.35rem;
  border: 1px solid var(--line-strong);
  background: var(--accent-soft);
  color: var(--accent);
  pointer-events: auto;
}
.flag.shipping_deadline {
  background: var(--warn-bg);
  border-color: var(--warn-line);
  color: var(--warn);
}
.kind {
  font-weight: 700;
}
.who {
  min-width: 0;
  overflow: hidden;
  text-overflow: ellipsis;
}
.sr-only {
  position: absolute;
  width: 1px;
  height: 1px;
  overflow: hidden;
  clip: rect(0 0 0 0);
}
</style>
