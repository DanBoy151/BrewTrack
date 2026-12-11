<script setup lang="ts">
import { RouterLink } from 'vue-router'

/** One headline number: what it counts, the number, and a short note. With `to`, the whole tile is a link to the screen behind it. */
withDefaults(
  defineProps<{
    label: string
    value: string | number
    unit?: string
    note?: string
    /** True when the note is something to act on. */
    warn?: boolean
    to?: string
  }>(),
  { unit: undefined, note: undefined, warn: false, to: undefined },
)
</script>

<template>
  <component :is="to ? RouterLink : 'div'" :to="to" class="stat card">
    <span class="label">{{ label }}</span>
    <span class="figure">
      <span class="value">{{ value }}</span>
      <span v-if="unit" class="muted">{{ unit }}</span>
    </span>
    <span v-if="note" class="note" :class="{ warn }">{{ note }}</span>
  </component>
</template>

<style scoped>
.stat {
  display: grid;
  align-content: start;
  padding: 0.65rem 1rem;
  color: var(--text);
  text-decoration: none;
}
a.stat:hover {
  border-color: var(--accent);
}
.label {
  color: var(--muted);
  font-size: 0.85rem;
  font-weight: 500;
}
.figure {
  display: flex;
  align-items: baseline;
  gap: 0.4rem;
}
.value {
  font-family: var(--font-heading);
  font-size: 1.75rem;
  font-weight: 600;
}
.note {
  color: var(--muted);
  font-size: 0.8rem;
  font-weight: 600;
}
.note.warn {
  color: var(--warn);
}
</style>
