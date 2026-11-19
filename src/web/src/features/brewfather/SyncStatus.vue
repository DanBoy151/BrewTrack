<script setup lang="ts">
import { computed } from 'vue'
import { useStatusStore } from '../../app/statusStore'
import { formatAge } from '../../shared/format'

/**
 * How fresh the Brewfather copy is, and a button to refresh it. The button is off while a sync runs, and off when Brewfather
 * is not set up (there is nothing to refresh from). It stays on when Brewfather is down, because that is when to try again.
 */
const props = defineProps<{ providerId?: string }>()
const status = useStatusStore()

const id = computed(() => props.providerId ?? 'brewfather')
const provider = computed(() => status.provider(id.value))
const syncing = computed(() => status.isSyncing(id.value))
const unconfigured = computed(() => provider.value?.state === 'unconfigured')

const text = computed(() => {
  const p = provider.value
  if (!p) return ''
  if (p.state === 'unconfigured') return `${p.name} is not set up. Add the key to .env to use it.`
  if (syncing.value) return `Refreshing from ${p.name}…`
  if (!p.lastSuccessAt) return `Not updated from ${p.name} yet.`
  return `Updated from ${p.name} ${formatAge(p.lastSuccessAt)}`
})
</script>

<template>
  <div v-if="provider" class="sync" data-testid="sync-status" :class="provider.state">
    <span class="dot" aria-hidden="true" />
    <span class="text">{{ text }}</span>
    <button type="button" :disabled="syncing || unconfigured" @click="status.refreshProvider(id)">
      {{ syncing ? 'Refreshing…' : 'Refresh' }}
    </button>
  </div>
</template>

<style scoped>
.sync {
  display: flex;
  align-items: center;
  gap: 0.5rem;
  color: var(--muted);
}
.dot {
  width: 0.6rem;
  height: 0.6rem;
  border-radius: 50%;
  background: var(--muted);
}
.healthy .dot {
  background: var(--accent);
}
.degraded .dot,
.down .dot {
  background: var(--warn);
}
@media (max-width: 40rem) {
  button {
    min-height: 44px;
  }
}
</style>
