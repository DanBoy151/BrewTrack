<script setup lang="ts">
import { computed, onMounted, reactive, ref, watch } from 'vue'
import { useStatusStore } from '../../app/statusStore'
import PageHeader from '../../shared/ui/PageHeader.vue'
import SessionHistory from '../../shared/ui/SessionHistory.vue'
import SessionToasts from '../../shared/ui/SessionToasts.vue'
import StatTile from '../../shared/ui/StatTile.vue'
import { useUnits } from '../../shared/useUnits'
import SyncStatus from '../brewfather/SyncStatus.vue'
import UndoBar from '../brews/UndoBar.vue'
import { shortDate } from '../home/dashboardFormat'
import { CATEGORIES } from '../ingredients/ingredientsApi'
import type { PlanRow } from './plannerApi'
import { amount, differenceText, heldText, needsAttention, orderByText, planSummary } from './plannerFormat'
import { usePlannerStore } from './plannerStore'

/**
 * The order planner: choose brews from the calendar and see what they call for, what Brewfather's inventory holds and the
 * difference, with the date to order by.
 */
const store = usePlannerStore()
const status = useStatusStore()
const { system } = useUnits()

const shortOnly = ref(false)
const historyOpen = ref(false)
const open = ref<string | null>(null)
/** The stock name picked for each unmatched row. */
const picked = reactive<Record<string, string>>({})

onMounted(() => void store.load())

// A sync brings new stock and recipes, so work it all out again when one finishes.
const syncing = computed(() => status.providers.some((p) => status.isSyncing(p.id)))
watch(syncing, (now, before) => {
  if (before && !now) void store.load()
})

const keyOf = (row: PlanRow) => `${row.category}|${row.name}|${row.unit}`
const rows = computed(() => store.requirements?.rows ?? [])
const attention = computed(() => rows.value.filter(needsAttention).length)
const tiles = computed(() => planSummary(rows.value, store.requirements?.today ?? ''))
const subtitle = computed(() => {
  if (!store.loaded) return undefined
  const n = store.chosen.length
  return n === 0 ? 'No brews chosen' : `${n} ${n === 1 ? 'brew' : 'brews'} chosen`
})
const sections = computed(() =>
  CATEGORIES.map((c) => ({
    ...c,
    rows: rows.value.filter((r) => r.category === c.value && (!shortOnly.value || needsAttention(r))),
  })).filter((s) => s.rows.length > 0),
)
const stockFor = (category: string) => (store.requirements?.stock ?? []).filter((s) => s.category === category)
/** Nothing in stock goes by the name, or what does is counted differently: either way another item may be the one. */
const canMatch = (row: PlanRow) => (row.status === 'unmatched' || row.status === 'units_differ') && stockFor(row.category).length > 0

function toggleRow(row: PlanRow) {
  open.value = open.value === keyOf(row) ? null : keyOf(row)
}

async function match(row: PlanRow) {
  const stock = stockFor(row.category).find((s) => s.name === picked[keyOf(row)])
  if (stock) await store.match(row, stock)
}

const weekText = (week: string | null) => (week ? `week of ${shortDate(week)}` : 'unscheduled')
</script>

<template>
  <section class="page" aria-label="Order Planner">
    <PageHeader title="Order Planner" :subtitle="subtitle">
      <template #actions>
        <SyncStatus />
        <UndoBar :can-undo="store.canUndo" :can-redo="store.canRedo" @undo="store.undo()" @redo="store.redo()" @history="historyOpen = true" />
      </template>
    </PageHeader>

    <div v-if="store.loadError" class="banner" role="alert">
      <span>{{ store.loadError }}</span>
      <button type="button" @click="store.load()">Retry</button>
    </div>

    <template v-if="store.loaded">
      <div v-if="store.chosen.length > 0 && store.requirements" class="tiles">
        <StatTile v-for="tile in tiles" :key="tile.label" v-bind="tile" />
      </div>

      <div class="layout">
        <section class="card" aria-label="Brews to plan for">
          <div class="card-head">
            <h2>Brews</h2>
            <div class="picks">
              <button v-for="w in [4, 8, 12]" :key="w" type="button" @click="store.selectWeeks(w)">Next {{ w }} weeks</button>
              <button type="button" @click="store.selectAll()">All</button>
              <button type="button" @click="store.selectNone()">Clear</button>
            </div>
          </div>
          <p v-if="store.brews.length === 0" class="muted">
            No brews are waiting to be brewed. Add one on the <RouterLink to="/brews">brew calendar</RouterLink> and link a recipe to it.
          </p>
          <ul v-else class="brews">
            <li v-for="brew in store.brews" :key="brew.id" :class="{ off: !brew.source }">
              <label>
                <input
                  type="checkbox"
                  :checked="brew.source !== null && store.selected.includes(brew.id)"
                  :disabled="!brew.source"
                  @change="store.toggle(brew.id)"
                />
                <span class="swatch" :style="{ background: brew.colour }" aria-hidden="true" />
                <strong>{{ brew.name }}</strong>
                <span class="muted">{{ weekText(brew.startWeek) }}</span>
              </label>
              <span v-if="brew.source" class="muted small">{{ brew.source === 'batch' ? 'Batch' : 'Recipe' }} {{ brew.sourceName }}</span>
              <span v-else class="small">{{ brew.problem }} <RouterLink to="/brews">Link one on the calendar</RouterLink></span>
              <span v-if="brew.volumeDiffers" class="badge warn">
                Brew is {{ amount((brew.volumeL ?? 0) * 1000, 'ml', system) }} but the {{ brew.source }} is
                {{ amount((brew.sourceBatchSizeL ?? 0) * 1000, 'ml', system) }}: amounts are not scaled
              </span>
            </li>
          </ul>
        </section>

        <p v-if="store.chosen.length === 0 && store.brews.length > 0" class="muted">Tick the brews you want to order for.</p>

        <section v-else-if="store.requirements" class="card" aria-label="Ingredients">
          <div class="card-head">
            <h2>Ingredients for {{ store.chosen.length }} brew{{ store.chosen.length === 1 ? '' : 's' }}</h2>
            <label class="only"><input v-model="shortOnly" type="checkbox" /> Only what is short or needs checking</label>
          </div>
          <p role="status" class="summary">
            {{ attention === 0 ? 'You hold enough for these brews.' : `${attention} ingredient${attention === 1 ? ' is' : 's are'} short or need checking.` }}
          </p>

          <div v-for="section in sections" :key="section.value" class="scroll">
            <table :aria-label="section.label">
              <thead>
                <tr>
                  <th>{{ section.label }}</th>
                  <th class="num">Required</th>
                  <th class="num">Held</th>
                  <th class="num">Difference</th>
                  <th class="num">Order by</th>
                </tr>
              </thead>
              <tbody>
                <template v-for="row in section.rows" :key="keyOf(row)">
                  <tr :class="row.status">
                    <td>
                      <button type="button" class="name" :aria-expanded="open === keyOf(row)" @click="toggleRow(row)">{{ row.name }}</button>
                      <span v-if="row.status === 'units_differ'" class="badge warn">units differ</span>
                    </td>
                    <td class="num">{{ amount(row.required, row.unit, system) }}</td>
                    <td class="num">{{ heldText(row, system) }}</td>
                    <td class="num diff">{{ differenceText(row, system) }}</td>
                    <td class="num">{{ orderByText(row, store.requirements.today) }}</td>
                  </tr>
                  <tr v-if="open === keyOf(row)" class="detail">
                    <td colspan="5">
                      <ul :aria-label="`Brews needing ${row.name}`">
                        <li v-for="use in row.uses" :key="use.brewId">
                          <span>{{ use.brewName }}</span>
                          <span class="muted">{{ weekText(use.startWeek) }}</span>
                          <strong>{{ amount(use.amount, row.unit, system) }}</strong>
                          <span v-if="use.deducted > 0" class="muted">({{ amount(use.deducted, row.unit, system) }} already taken from stock)</span>
                        </li>
                      </ul>
                      <p v-if="row.shortFromWeek" class="small">Runs short in the {{ weekText(row.shortFromWeek) }}.</p>
                      <form v-if="canMatch(row)" class="match" @submit.prevent="match(row)">
                        <label>
                          Same as stock item
                          <select v-model="picked[keyOf(row)]">
                            <option v-for="s in stockFor(row.category)" :key="s.name" :value="s.name">{{ s.name }}</option>
                          </select>
                        </label>
                        <button type="submit" :disabled="!picked[keyOf(row)] || store.busy">Match</button>
                      </form>
                    </td>
                  </tr>
                </template>
              </tbody>
            </table>
          </div>

          <p class="muted small">
            Held is Brewfather's inventory at the last sync. Order by is {{ store.leadWeeks }} week{{ store.leadWeeks === 1 ? '' : 's' }} before
            the stock runs short (change that in <RouterLink to="/settings">Settings</RouterLink>).
          </p>
        </section>
      </div>
    </template>

    <p v-else-if="!store.loadError" class="muted">Loading…</p>

    <SessionHistory
      v-if="historyOpen"
      title="Ingredient name changes"
      :entity-types="['ingredient_group', 'ingredient_alias']"
      :latest-command-id="store.latestCommandId"
      :can-undo="store.canUndo"
      @close="historyOpen = false"
      @undo="store.undo()"
    />
    <SessionToasts :toasts="store.toasts" @dismiss="store.dismissToast" @undo="store.undo" @reload="store.load()" />
  </section>
</template>

<style scoped>
.page {
  display: grid;
  grid-template-columns: minmax(0, 1fr);
  gap: 0.75rem;
}
.tiles {
  display: grid;
  grid-template-columns: repeat(3, minmax(0, 1fr));
  gap: 0.75rem;
}
.layout {
  display: grid;
  grid-template-columns: minmax(0, 1fr);
  gap: 0.75rem;
  align-items: start;
}
@media (min-width: 75rem) {
  .layout {
    grid-template-columns: 21rem minmax(0, 1fr);
  }
}
/* Three across on a phone too, so the list is not pushed off the screen. */
@media (max-width: 43.74rem) {
  .tiles {
    gap: 0.4rem;
  }
  .tiles > * {
    padding-inline: 0.6rem;
  }
}
.card-head {
  display: flex;
  justify-content: space-between;
  align-items: center;
  flex-wrap: wrap;
  gap: 0.5rem;
}
h2 {
  margin: 0;
  font-size: 1.1rem;
}
.picks {
  display: flex;
  gap: 0.5rem;
  align-items: center;
  flex-wrap: wrap;
}
.card {
  min-width: 0;
  grid-template-columns: minmax(0, 1fr);
  align-content: start;
  background: var(--surface);
  border: 1px solid var(--line);
  border-radius: var(--radius-card);
  padding: 0.75rem 1rem;
  display: grid;
  gap: 0.6rem;
}
.banner {
  display: flex;
  justify-content: space-between;
  gap: 0.5rem;
  padding: 0.5rem 0.75rem;
  border: 1px solid var(--warn-line);
  background: var(--warn-bg);
  color: var(--warn);
  border-radius: 0.6rem;
}
.brews,
.detail ul {
  list-style: none;
  margin: 0;
  padding: 0;
  display: grid;
  gap: 0.35rem;
}
.brews li {
  display: grid;
  gap: 0.2rem;
  justify-items: start;
  padding-top: 0.4rem;
  border-top: 1px solid var(--line);
}
.brews label,
.detail li,
.only {
  display: flex;
  align-items: center;
  gap: 0.5rem;
  flex-wrap: wrap;
}
.off label {
  opacity: 0.6;
}
.swatch {
  width: 0.8rem;
  height: 0.8rem;
  border-radius: 0.2rem;
}
.small {
  font-size: 0.85rem;
  margin: 0;
}
.summary {
  margin: 0;
}
.badge {
  border-radius: 0.4rem;
  padding: 0 0.4rem;
  font-size: 0.8rem;
  font-weight: 600;
}
.badge.warn {
  background: var(--warn-bg);
  color: var(--warn);
}
.scroll {
  overflow-x: auto;
}
table {
  width: 100%;
  border-collapse: collapse;
  table-layout: fixed;
  min-width: 32rem;
}
th:first-child {
  width: 34%;
}
th,
td {
  text-align: left;
  padding: 0.4rem 0.5rem;
  border-bottom: 1px solid var(--line);
  vertical-align: top;
}
.num {
  text-align: right;
}
.short .diff,
.short td:last-child {
  color: var(--warn);
  font-weight: 700;
}
.name {
  border: none;
  background: transparent;
  color: var(--accent);
  padding: 0;
  text-align: left;
  text-decoration: underline;
}
.detail td {
  background: var(--surface-2);
}
.match {
  display: flex;
  align-items: end;
  gap: 0.5rem;
  flex-wrap: wrap;
  margin-top: 0.5rem;
}
.match label {
  display: grid;
  gap: 0.2rem;
}
@media (max-width: 40rem) {
  button,
  .brews label {
    min-height: 44px;
  }
}
</style>
