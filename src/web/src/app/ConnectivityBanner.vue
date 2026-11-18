<script setup lang="ts">
import { formatAge } from '../shared/format'
import { useStatusStore } from './statusStore'

const status = useStatusStore()

function describe(state: string): string {
  return state === 'down' ? 'unreachable' : 'having problems'
}
</script>

<template>
  <div v-if="status.unhealthyProviders.length" class="banner-list">
    <p v-for="provider in status.unhealthyProviders" :key="provider.id" class="banner" role="status">
      <strong>{{ provider.name }}</strong> is {{ describe(provider.state) }}<template v-if="provider.lastSuccessAt">,
        showing data from {{ formatAge(provider.lastSuccessAt) }}</template>.
    </p>
  </div>
</template>

<style scoped>
.banner-list {
  display: grid;
  gap: 0.25rem;
}
.banner {
  margin: 0;
  padding: 0.6rem 1rem;
  background: var(--warn-bg);
  color: var(--warn);
  border-bottom: 1px dashed var(--warn-line);
}
</style>
