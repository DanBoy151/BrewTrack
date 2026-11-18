<script setup lang="ts">
import { RANGE_KINDS, isRangeKind, type RangeKind } from './grid'

/** The five ranges plus previous, next and Today (UI Design, section 3.2). On a phone the range becomes a dropdown. */
defineProps<{ kind: RangeKind; label: string }>()
const emit = defineEmits<{
  'update:kind': [kind: RangeKind]
  previous: []
  next: []
  today: []
}>()

function onSelect(event: Event) {
  const value = (event.target as HTMLSelectElement).value
  if (isRangeKind(value)) emit('update:kind', value)
}
</script>

<template>
  <div class="range-switcher">
    <div class="nav">
      <button type="button" @click="emit('today')">Today</button>
      <button type="button" aria-label="Previous" @click="emit('previous')">◀</button>
      <button type="button" aria-label="Next" @click="emit('next')">▶</button>
      <span class="label" data-testid="range-label" aria-live="polite">{{ label }}</span>
    </div>
    <div class="ranges" role="group" aria-label="Range">
      <button
        v-for="r in RANGE_KINDS"
        :key="r.kind"
        type="button"
        :aria-pressed="r.kind === kind"
        :class="{ active: r.kind === kind }"
        @click="emit('update:kind', r.kind)"
      >
        {{ r.label }}
      </button>
    </div>
    <select class="range-select" aria-label="Range" :value="kind" @change="onSelect">
      <option v-for="r in RANGE_KINDS" :key="r.kind" :value="r.kind">{{ r.label }}</option>
    </select>
  </div>
</template>

<style scoped>
.range-switcher {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: 0.75rem;
}
.nav {
  display: flex;
  align-items: center;
  gap: 0.35rem;
}
.label {
  margin-left: 0.5rem;
  font-weight: 600;
  font-variant-numeric: tabular-nums;
}
.ranges {
  display: flex;
}
.ranges button {
  border-radius: 0;
  margin-left: -1px;
}
.ranges button:first-child {
  border-radius: 0.5rem 0 0 0.5rem;
  margin-left: 0;
}
.ranges button:last-child {
  border-radius: 0 0.5rem 0.5rem 0;
}
.ranges button.active {
  background: var(--accent-soft);
  color: var(--accent);
  border-color: var(--accent);
  position: relative;
}
.range-select {
  display: none;
}
@media (max-width: 40rem) {
  .ranges {
    display: none;
  }
  .range-select {
    display: inline-block;
  }
  button,
  .range-select {
    min-height: 44px;
  }
}
</style>
