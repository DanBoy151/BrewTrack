<script setup lang="ts">
import { RouterLink } from 'vue-router'

/**
 * The frame every widget shares: a heading, a link through to the module that owns the data, and the one thing every widget needs to
 * say when the server could not build it. The widget body goes in the default slot and is only shown when the section is usable.
 */
defineProps<{
  title: string
  /** The route of the owning module. A widget with nothing to open (the provider status has its own button) leaves these out. */
  to?: string
  linkLabel?: string
  /** False when the server reported this widget as unavailable. */
  available: boolean
  error?: string | null
}>()
</script>

<template>
  <section class="widget card" :aria-labelledby="`w-${title}`" :data-testid="`widget-${title}`">
    <header>
      <h2 :id="`w-${title}`">{{ title }}</h2>
      <RouterLink v-if="to" :to="to">{{ linkLabel }}</RouterLink>
    </header>
    <p v-if="!available" class="unavailable" role="status">{{ error ?? 'This could not be read just now.' }} The rest of the screen is unaffected.</p>
    <slot v-else />
  </section>
</template>

<style scoped>
.widget header {
  display: flex;
  justify-content: space-between;
  align-items: baseline;
  gap: 0.75rem;
  margin-bottom: 0.5rem;
}
.widget h2 {
  margin: 0;
  font-size: 1.05rem;
}
.unavailable {
  color: var(--warn);
  margin: 0;
}
</style>
