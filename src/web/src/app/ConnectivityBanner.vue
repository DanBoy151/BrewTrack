<script setup lang="ts">
import { formatAge } from '../shared/format'
import { useStatusStore } from './statusStore'

/**
 * One line for each provider that is having trouble, in plain words and honest about how old the data is
 * ("Brewfather is unreachable, showing data from 2 hours ago"). Only the features that need live data are affected, so
 * the rest of the app carries on (Architecture, section 2.1). The button asks for another try.
 */
const status = useStatusStore()

function describe(state: string): string {
  return state === 'down' ? 'unreachable' : 'having problems'
}
</script>

<template>
  <div v-if="status.unhealthyProviders.length" class="banner-list">
    <p v-for="provider in status.unhealthyProviders" :key="provider.id" class="banner" role="status">
      <span>
        <strong>{{ provider.name }}</strong> is {{ describe(provider.state) }}<template v-if="provider.lastSuccessAt">,
          showing data from {{ formatAge(provider.lastSuccessAt) }}</template><template v-else>, and there is no data to show yet</template>.
        <span v-if="provider.lastError" class="why">{{ provider.lastError }}</span>
      </span>
      <button type="button" :disabled="status.isSyncing(provider.id)" @click="status.refreshProvider(provider.id)">
        {{ status.isSyncing(provider.id) ? 'Refreshing…' : 'Try again' }}
      </button>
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
  display: flex;
  gap: 0.75rem;
  align-items: center;
  justify-content: space-between;
}
.why {
  display: block;
  font-size: 0.85rem;
  opacity: 0.85;
}
@media (max-width: 40rem) {
  button {
    min-height: 44px;
  }
}
</style>
