<script setup lang="ts">
import { computed, onMounted, watch } from 'vue'
import { RouterLink } from 'vue-router'
import { useStatusStore } from '../../app/statusStore'
import PageHeader from '../../shared/ui/PageHeader.vue'
import StatTile from '../../shared/ui/StatTile.vue'
import AttentionCard from './AttentionCard.vue'
import CompetitionWidget from './CompetitionWidget.vue'
import { brewfatherTrouble } from './dashboardFormat'
import { useDashboardStore } from './dashboardStore'
import FermenterTimeline from './FermenterTimeline.vue'
import { stats, todayLine } from './homeSummary'
import TapWidget from './TapWidget.vue'

/**
 * The home screen: the state of the brewery without opening another page. It writes nothing. Every part links to the page that owns
 * its data, and the two buttons open that page with its dialog ready. One part failing shows as unavailable and leaves the rest alone.
 */
const store = useDashboardStore()
const status = useStatusStore()

const data = computed(() => store.dashboard)
const trouble = computed(() => (data.value ? brewfatherTrouble(data.value) : false))
const tiles = computed(() => (data.value ? stats(data.value) : []))

onMounted(() => void store.load())

// A refresh from the provider widget ends with new data, so read the home screen again when a sync finishes.
const syncing = computed(() => status.providers.some((p) => status.isSyncing(p.id)))
watch(syncing, (now, before) => {
  if (before && !now) void store.load()
})
</script>

<template>
  <section class="page home">
    <PageHeader title="Brewery overview" :subtitle="data ? todayLine(data.today) : undefined">
      <template #actions>
        <RouterLink class="button" :to="{ path: '/kegs', query: { action: 'fill' } }">Fill a keg</RouterLink>
        <RouterLink class="button primary" :to="{ path: '/brews', query: { action: 'new' } }">Plan a brew</RouterLink>
      </template>
    </PageHeader>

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
      <div class="tiles">
        <StatTile v-for="s in tiles" :key="s.label" v-bind="s" />
      </div>
      <div class="main">
        <FermenterTimeline class="fermenters" :dashboard="data" />
        <TapWidget class="taps" :dashboard="data" />
      </div>
      <div class="side">
        <AttentionCard class="attention" :dashboard="data" />
        <CompetitionWidget class="competitions" :dashboard="data" />
      </div>
    </div>

    <p v-if="status.status" class="muted version" data-testid="server-card">Version {{ status.status.appVersion }}</p>
  </section>
</template>

<style scoped>
.page {
  grid-template-columns: minmax(0, 1fr);
}
.grid {
  display: grid;
  grid-template-columns: minmax(0, 1fr) 19rem;
  gap: 1rem;
  align-items: start;
}
.tiles {
  grid-column: 1 / -1;
  display: grid;
  grid-template-columns: repeat(4, minmax(0, 1fr));
  gap: 0.75rem;
}
.main,
.side {
  display: grid;
  grid-template-columns: minmax(0, 1fr);
  gap: 1rem;
}
.banner {
  background: var(--warn-bg);
  color: var(--warn);
  border: 1px dashed var(--warn-line);
  padding: 0.5rem 0.75rem;
  border-radius: 6px;
}
.version {
  margin: 0;
  font-size: 0.85rem;
}
/* One column when the side column would squeeze the timeline: what needs attention then comes straight after the numbers. */
@media (max-width: 66rem) {
  .grid {
    grid-template-columns: minmax(0, 1fr);
  }
  .main,
  .side {
    display: contents;
  }
  .attention {
    order: 1;
  }
  .fermenters {
    order: 2;
  }
  .taps {
    order: 3;
  }
  .competitions {
    order: 4;
  }
}
@media (max-width: 43.74rem) {
  .tiles {
    grid-template-columns: repeat(2, minmax(0, 1fr));
    order: 2;
  }
  .attention {
    order: 1;
  }
  .taps {
    order: 3;
  }
  .fermenters {
    order: 4;
  }
  .competitions {
    order: 5;
  }
  .banner button {
    min-height: 44px;
  }
}
</style>
