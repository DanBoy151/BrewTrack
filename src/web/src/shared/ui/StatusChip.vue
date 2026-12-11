<script setup lang="ts">
/** A short status in a pill. The words carry the meaning; the colour only helps them stand out. */
withDefaults(defineProps<{ tone?: 'plain' | 'info' | 'warn' | 'danger' }>(), { tone: 'plain' })
</script>

<template>
  <span class="chip" :class="tone"><slot /></span>
</template>

<style scoped>
.chip {
  display: inline-block;
  padding: 0.05rem 0.55rem;
  border: 1px solid transparent;
  border-radius: 999px;
  background: var(--surface-2);
  font-size: 0.78rem;
  font-weight: 600;
  white-space: nowrap;
}
.info {
  background: var(--accent-soft);
  color: var(--accent);
}
.warn {
  background: var(--warn-bg);
  color: var(--warn);
}
.danger {
  border-color: var(--danger);
  background: var(--surface);
  color: var(--danger);
}
</style>
