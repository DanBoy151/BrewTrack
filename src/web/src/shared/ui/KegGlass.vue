<script setup lang="ts">
import { computed } from 'vue'

/**
 * A glass filled to the share of the keg that is left, in the beer's colour. When either volume is unknown the glass is drawn
 * hatched, so "don't know" never looks like "empty".
 */
const props = defineProps<{
  /** What the picture says, in words, for screen readers (for example "14.2 L of 19 L left"). */
  label: string
  remaining: number | null
  capacity: number | null
  colour?: string | null
}>()

const fill = computed(() => {
  if (props.remaining === null || !props.capacity) return null
  return Math.min(100, Math.max(0, Math.round((props.remaining / props.capacity) * 100)))
})
</script>

<template>
  <span class="glass" role="img" :aria-label="label" :class="{ unknown: fill === null }">
    <span v-if="fill !== null" class="beer" :style="{ height: `${fill}%`, background: colour ?? 'var(--muted)' }" />
  </span>
</template>

<style scoped>
.glass {
  display: inline-flex;
  flex: none;
  flex-direction: column;
  justify-content: flex-end;
  width: var(--glass-width, 2rem);
  height: var(--glass-height, 4rem);
  overflow: hidden;
  border: 2px solid var(--line-strong);
  border-radius: 0.3rem 0.3rem 0.6rem 0.6rem;
  background: var(--surface);
}
.unknown {
  background: repeating-linear-gradient(45deg, var(--surface), var(--surface) 4px, var(--surface-2) 4px, var(--surface-2) 8px);
}
</style>
