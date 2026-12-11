<script setup lang="ts">
/** The top of every screen: one title, a line of context, and the screen's actions on the right (below the title when narrow). */
defineProps<{ title: string; subtitle?: string }>()
</script>

<template>
  <header class="page-header">
    <div class="heading">
      <h1>{{ title }}</h1>
      <p v-if="subtitle" class="muted">{{ subtitle }}</p>
    </div>
    <div v-if="$slots.actions" class="actions"><slot name="actions" /></div>
  </header>
</template>

<style scoped>
.page-header {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  justify-content: space-between;
  gap: 0.75rem;
}
.heading {
  min-width: 0;
}
h1 {
  margin: 0;
  font-size: 1.6rem;
}
p {
  margin: 0;
}
.actions {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: 0.5rem;
}
@media (max-width: 43.74rem) {
  h1 {
    font-size: 1.4rem;
  }
}
</style>
