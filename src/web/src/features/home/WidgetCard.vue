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
  /** How many things are in the card, shown beside its title, so it is plain when some are below the fold. */
  count?: number
}>()
</script>

<template>
  <section class="widget card" :aria-labelledby="`w-${title}`" :data-testid="`widget-${title}`">
    <header>
      <h2 :id="`w-${title}`">{{ title }}</h2>
      <span v-if="count" class="count" aria-hidden="true">{{ count }}</span>
      <RouterLink v-if="to" :to="to">{{ linkLabel }}</RouterLink>
    </header>
    <div class="body">
      <p v-if="!available" class="unavailable" role="status">{{ error ?? 'This could not be read just now.' }} The rest of the screen is unaffected.</p>
      <slot v-else />
    </div>
  </section>
</template>

<style scoped>
.widget {
  display: flex;
  flex-direction: column;
  min-width: 0;
  min-height: 0;
  overflow: hidden;
}
.widget header {
  flex: none;
  display: flex;
  align-items: baseline;
  gap: 0.5rem;
  margin-bottom: 0.5rem;
}
.widget h2 {
  margin: 0;
  font-size: 1.05rem;
}
.widget header a {
  margin-left: auto;
  text-align: right;
}
.count {
  padding: 0 0.45rem;
  border-radius: 999px;
  background: var(--surface-2);
  color: var(--muted);
  font-size: 0.78rem;
  font-weight: 700;
}
/*
 * The part that scrolls. The scrollbar sits at the card's edge. The four backgrounds draw a soft shadow at the top or bottom only
 * while there is more to see that way: the two plain covers move with the content and hide the shadows at each end.
 */
.body {
  flex: 1;
  min-height: 0;
  overflow-y: auto;
  overscroll-behavior: contain;
  margin: 0 -1rem -1rem;
  padding: 2px 1rem 1rem;
  scrollbar-width: thin;
  scrollbar-color: var(--line-strong) transparent;
  background:
    linear-gradient(var(--surface) 40%, transparent) top / 100% 2.5rem no-repeat local,
    linear-gradient(transparent, var(--surface) 60%) bottom / 100% 2.5rem no-repeat local,
    radial-gradient(farthest-side at 50% 0, rgb(0 0 0 / 0.22), transparent) top / 100% 0.8rem no-repeat scroll,
    radial-gradient(farthest-side at 50% 100%, rgb(0 0 0 / 0.22), transparent) bottom / 100% 0.8rem no-repeat scroll;
}
.unavailable {
  color: var(--warn);
  margin: 0;
}
</style>
