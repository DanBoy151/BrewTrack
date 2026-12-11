<script setup lang="ts">
import { computed, onMounted, ref, watch } from 'vue'
import { RouterLink } from 'vue-router'
import { useStatusStore } from '../../app/statusStore'
import PageHeader from '../../shared/ui/PageHeader.vue'
import SegmentedControl from '../../shared/ui/SegmentedControl.vue'
import StatTile from '../../shared/ui/StatTile.vue'
import AttentionCard from './AttentionCard.vue'
import CompetitionWidget from './CompetitionWidget.vue'
import { brewfatherTrouble } from './dashboardFormat'
import { useDashboardStore } from './dashboardStore'
import FermenterTimeline from './FermenterTimeline.vue'
import { alerts, stats, todayLine } from './homeSummary'
import TapWidget from './TapWidget.vue'

/**
 * The home screen: the state of the brewery without opening another page. It writes nothing. Every part links to the page that owns
 * its data, and the two buttons open that page with its dialog ready. One part failing shows as unavailable and leaves the rest alone.
 *
 * It fits the window: the cards share the height that is left and scroll on their own. A phone has no room for four at once, so tabs
 * show one at a time there.
 */
const store = useDashboardStore()
const status = useStatusStore()

const data = computed(() => store.dashboard)
const trouble = computed(() => (data.value ? brewfatherTrouble(data.value) : false))
const tiles = computed(() => (data.value ? stats(data.value) : []))

type Tab = 'attention' | 'fermenters' | 'taps' | 'competitions'
const tab = ref<Tab>('attention')
const tabs = computed(() => {
  const waiting = data.value ? alerts(data.value).length : 0
  return [
    { value: 'attention' as const, label: waiting ? `To do (${waiting})` : 'To do' },
    { value: 'fermenters' as const, label: 'Fermenters' },
    { value: 'taps' as const, label: 'Taps' },
    { value: 'competitions' as const, label: 'Contests' },
  ]
})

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

    <div v-if="data" class="tiles">
      <StatTile v-for="s in tiles" :key="s.label" v-bind="s" />
    </div>
    <SegmentedControl v-if="data" v-model="tab" class="tabs" label="Show on the home screen" :options="tabs" />
    <div v-if="data" class="grid" :data-tab="tab">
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
.page.home {
  flex: 1;
  display: flex;
  flex-direction: column;
  gap: 0.75rem;
  min-height: 0;
}
.tiles {
  display: grid;
  grid-template-columns: repeat(4, minmax(0, 1fr));
  gap: 0.75rem;
}
.tabs {
  display: none;
}
/* Wide: the timeline and taps down the left, what needs doing and the competitions down the right. */
.grid {
  flex: 1;
  min-height: 0;
  display: grid;
  grid-template-columns: minmax(0, 1fr) 19rem;
  grid-template-rows: minmax(0, 1fr);
  gap: 0.75rem;
}
.main,
.side {
  display: flex;
  flex-direction: column;
  gap: 0.75rem;
  min-height: 0;
}
/* A card is as tall as what is in it, and gives up height in proportion when there is not room for them all. */
.main > *,
.side > * {
  flex: 0 1 auto;
  min-height: 9rem;
}
.banner {
  margin: 0;
  background: var(--warn-bg);
  color: var(--warn);
  border: 1px dashed var(--warn-line);
  padding: 0.5rem 0.75rem;
  border-radius: 6px;
}
.version {
  margin: -0.25rem 0 -0.5rem;
  font-size: 0.75rem;
}
/* A short window: slimmer tiles leave more for the cards. */
@media (max-height: 56rem) {
  .tiles > * {
    padding-block: 0.35rem;
  }
  .tiles :deep(.value) {
    font-size: 1.35rem;
  }
}
/* Tablet upright and small laptops: the timeline across the top, then what needs doing beside the taps and competitions. */
@media (max-width: 66rem) {
  .grid {
    grid-template-columns: repeat(2, minmax(0, 1fr));
    grid-template-rows: minmax(0, 1.3fr) minmax(0, 1fr) minmax(0, 1fr);
    grid-template-areas:
      'fermenters fermenters'
      'attention taps'
      'attention competitions';
  }
  .main,
  .side {
    display: contents;
  }
  .main > *,
  .side > * {
    min-height: 0;
  }
  .fermenters {
    grid-area: fermenters;
  }
  .attention {
    grid-area: attention;
  }
  .taps {
    grid-area: taps;
  }
  .competitions {
    grid-area: competitions;
  }
}
/* Phone: the four numbers, then one card at a time. */
@media (max-width: 43.74rem) {
  .page.home {
    gap: 0.5rem;
  }
  .tiles {
    grid-template-columns: repeat(2, minmax(0, 1fr));
    gap: 0.4rem;
  }
  .tiles > * {
    padding: 0.3rem 0.6rem;
  }
  .tabs {
    display: flex;
    flex: none;
  }
  .tabs :deep(button) {
    flex: 1;
    padding-inline: 0.3rem;
    font-size: 0.85rem;
  }
  .grid {
    display: flex;
    flex-direction: column;
  }
  .grid > div > * {
    flex: 1;
    display: none;
  }
  .grid[data-tab='attention'] .attention,
  .grid[data-tab='fermenters'] .fermenters,
  .grid[data-tab='taps'] .taps,
  .grid[data-tab='competitions'] .competitions {
    display: flex;
  }
  .version {
    display: none;
  }
  .banner button {
    min-height: 44px;
  }
}
/* Too short to share out (a phone on its side): let the cards be their own height and the page scroll. */
@media (max-height: 36rem) {
  .grid {
    flex: none;
    display: flex;
    flex-direction: column;
  }
  .main,
  .side {
    display: contents;
  }
  .main > *,
  .side > * {
    flex: none;
    min-height: 0;
  }
}
</style>
