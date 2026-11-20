<script setup lang="ts">
import { computed, onMounted, watch } from 'vue'
import { useStatusStore } from '../../app/statusStore'
import SyncStatus from '../brewfather/SyncStatus.vue'
import BatchWidget from './BatchWidget.vue'
import CalendarWidget from './CalendarWidget.vue'
import CompetitionWidget from './CompetitionWidget.vue'
import { isOk } from './dashboardApi'
import { brewfatherTrouble } from './dashboardFormat'
import { useDashboardStore } from './dashboardStore'
import KegWidget from './KegWidget.vue'
import TapWidget from './TapWidget.vue'
import WidgetCard from './WidgetCard.vue'

/**
 * The home screen (stage 6): the state of the brewery without opening another page. Every widget is read-only and links to the page
 * that owns its data. One widget failing shows that widget as unavailable and leaves the rest alone.
 */
const store = useDashboardStore()
const status = useStatusStore()

const data = computed(() => store.dashboard)
const trouble = computed(() => (data.value ? brewfatherTrouble(data.value) : false))

onMounted(() => void store.load())

// A refresh from the provider widget ends with new data, so read the home screen again when a sync finishes.
const syncing = computed(() => status.providers.some((p) => status.isSyncing(p.id)))
watch(syncing, (now, before) => {
  if (before && !now) void store.load()
})
</script>

<template>
  <section class="page home">
    <h1>BrewTrack</h1>

    <p v-if="store.error" class="banner" role="alert">
      {{ store.error }}
      <template v-if="data">Showing what was loaded earlier.</template>
      <button type="button" @click="store.load()">Try again</button>
    </p>
    <p v-if="trouble" class="banner" role="status" data-testid="degraded-banner">
      Brewfather cannot be reached. The batches below are the last copy that was saved. Everything else is up to date.
    </p>

    <p v-if="!data && store.loading" class="muted">Loading…</p>

    <div v-if="data" class="grid">
      <WidgetCard title="Providers" :available="isOk(data.providers)" :error="data.providers.error">
        <div class="providers">
          <SyncStatus v-for="p in data.providers.data ?? []" :key="p.id" :provider-id="p.id" />
          <p v-if="(data.providers.data ?? []).length === 0" class="muted">No integrations are set up.</p>
        </div>
      </WidgetCard>
      <CalendarWidget class="wide" :dashboard="data" />
      <TapWidget :dashboard="data" />
      <KegWidget :dashboard="data" />
      <CompetitionWidget :dashboard="data" />
      <BatchWidget :dashboard="data" />
    </div>

    <p v-if="status.status" class="muted version" data-testid="server-card">Version {{ status.status.appVersion }}</p>
  </section>
</template>

<style scoped>
.grid {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(min(22rem, 100%), 1fr));
  gap: 1rem;
  align-items: start;
}
.wide {
  grid-column: 1 / -1;
}
.providers {
  display: flex;
  flex-direction: column;
  gap: 0.4rem;
}
.banner {
  background: var(--warn-bg);
  color: var(--warn);
  border: 1px dashed var(--warn-line);
  padding: 0.5rem 0.75rem;
  border-radius: 6px;
}
.version {
  margin-top: 1rem;
  font-size: 0.85rem;
}
@media (max-width: 40rem) {
  .banner button {
    min-height: 44px;
  }
}
</style>
