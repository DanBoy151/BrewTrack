<script setup lang="ts" generic="T extends string | number">
/** A row of choices where exactly one is on, such as a date range or a filter. */
defineProps<{
  /** The accessible name of the group. */
  label: string
  options: readonly { value: T; label: string }[]
}>()
const model = defineModel<T>({ required: true })
</script>

<template>
  <div class="segmented" role="group" :aria-label="label">
    <button v-for="option in options" :key="option.value" type="button" :aria-pressed="option.value === model" @click="model = option.value">
      {{ option.label }}
    </button>
  </div>
</template>

<style scoped>
.segmented {
  display: inline-flex;
  max-width: 100%;
  overflow-x: auto;
  gap: 0.15rem;
  padding: 0.15rem;
  border-radius: 0.75rem;
  background: var(--surface-2);
}
button {
  border: none;
  background: transparent;
  color: var(--muted);
  font-weight: 600;
  white-space: nowrap;
}
button[aria-pressed='true'] {
  background: var(--surface);
  color: var(--accent);
  box-shadow: 0 1px 2px rgb(0 0 0 / 0.15);
}
/* Tighter on a phone, so five choices fit across it. */
@media (max-width: 43.74rem) {
  button {
    padding-inline: 0.65rem;
  }
}
</style>
