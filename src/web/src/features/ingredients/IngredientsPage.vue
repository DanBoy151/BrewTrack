<script setup lang="ts">
import { computed, onMounted, ref } from 'vue'
import { useUnits } from '../../shared/useUnits'
import PageHeader from '../../shared/ui/PageHeader.vue'
import SegmentedControl from '../../shared/ui/SegmentedControl.vue'
import SessionToasts from '../../shared/ui/SessionToasts.vue'
import BatchPanel from '../brewfather/BatchPanel.vue'
import { useBatchStore } from '../brewfather/batchStore'
import UndoBar from '../brews/UndoBar.vue'
import GroupManagerDialog from './GroupManagerDialog.vue'
import PieChart from './PieChart.vue'
import { CATEGORIES, type Category, type UsageLine } from './ingredientsApi'
import {
  formatTotal, formatTotals, grandTotals, pieSlices, sortRows, type SortDirection, type SortKey,
} from './ingredientsFormat'
import { useIngredientStore } from './ingredientStore'

/**
 * The ingredient dashboard (Implementation Plan, stage 5): what was brewed with, by year and overall, from the batches Brewfather
 * has. Every total opens to the batch lines behind it, and a batch's own date or style can be corrected without leaving the page.
 */
const store = useIngredientStore()
const batches = useBatchStore()
const { system } = useUnits()

const grouping = ref(false)
const sortKey = ref<SortKey>('name')
const sortDirection = ref<SortDirection>('asc')

onMounted(() => void store.load())

const yearValue = computed({
  get: () => (store.year === null ? 'all' : String(store.year)),
  set: (value: string) => void store.setYear(value === 'all' ? null : Number(value)),
})
const category = computed(() => CATEGORIES.find((c) => c.value === store.category)!)
const chosenCategory = computed({ get: () => store.category, set: (value: Category) => void store.setCategory(value) })
const subtitle = computed(() => {
  if (!store.loaded || !store.hasBatches) return undefined
  const n = store.report?.batches ?? 0
  return `${n} ${n === 1 ? 'batch' : 'batches'} in ${periodText.value}, from Brewing onwards.`
})
const sorted = computed(() => sortRows(store.rows, sortKey.value, sortDirection.value))
const totals = computed(() => grandTotals(store.rows))
const showTotals = computed(() => store.category !== 'style' && store.rows.length > 1)
const empty = computed(() => store.loaded && !store.hasBatches)

function sortBy(key: SortKey) {
  if (sortKey.value === key) sortDirection.value = sortDirection.value === 'asc' ? 'desc' : 'asc'
  else {
    sortKey.value = key
    sortDirection.value = key === 'name' ? 'asc' : 'desc'
  }
}

const ariaSort = (key: SortKey) => (sortKey.value === key ? (sortDirection.value === 'asc' ? 'ascending' : 'descending') : 'none')
const arrow = (key: SortKey) => (sortKey.value === key ? (sortDirection.value === 'asc' ? ' ▲' : ' ▼') : '')

const fmtGrams = (value: number) => formatTotal({ unit: 'g', amount: value }, system.value)
const styleSlices = computed(() => pieSlices(store.charts?.styles ?? []))
const hopSlices = computed(() => pieSlices(store.charts?.hops ?? []))
const periodText = computed(() => (store.year === null ? 'all years' : String(store.year)))

function lineAmount(line: UsageLine): string {
  return store.category === 'style' ? '1 batch' : formatTotal({ unit: line.unit, amount: line.amount }, system.value)
}

function dateText(value: string | null | undefined): string {
  if (!value) return '—'
  return new Date(`${value}T00:00:00Z`).toLocaleDateString('en-GB', { day: 'numeric', month: 'short', year: 'numeric', timeZone: 'UTC' })
}

async function closeBatch() {
  batches.closeBatch()
  await store.load()   // a date or style set in the panel moves the batch in the report
}

async function brew() {
  const batch = batches.selected?.batch
  if (batch) await batches.brewFromBatch(batch)
}
</script>

<template>
  <section class="page" aria-label="Ingredient Usage">
    <PageHeader title="Ingredient Usage" :subtitle="subtitle" />

    <div class="toolbar-card">
      <SegmentedControl v-if="store.loaded && !empty" v-model="chosenCategory" label="Category" :options="CATEGORIES" />
      <label class="year">
        Year
        <select v-model="yearValue">
          <option value="all">All years</option>
          <option v-for="y in store.years" :key="y" :value="String(y)">{{ y }}</option>
        </select>
      </label>
      <button type="button" @click="grouping = true">
        Group names<span v-if="store.needsGrouping.length" class="count" :aria-label="`${store.needsGrouping.length} names need grouping`">{{ store.needsGrouping.length }}</span>
      </button>
      <UndoBar class="undo" :can-undo="store.canUndo" :can-redo="store.canRedo" @undo="store.undo()" @redo="store.redo()" />
    </div>

    <div v-if="store.loadError" class="banner" role="alert">
      <span>{{ store.loadError }}</span>
      <button type="button" @click="store.load()">Retry</button>
    </div>

    <p v-if="store.driftCount" class="banner warn" role="status">
      {{ store.driftCount }} batch {{ store.driftCount === 1 ? 'date or style has' : 'dates or styles have' }} changed in Brewfather since you edited
      {{ store.driftCount === 1 ? 'it' : 'them' }}. Open the batch to keep yours or take Brewfather's.
    </p>

    <div v-if="empty" class="empty card">
      <h2>Nothing brewed yet</h2>
      <p class="muted">
        Batches count from the moment they reach Brewing in Brewfather. Once one has synced, its malts, hops, yeast and style appear here.
      </p>
    </div>

    <template v-else-if="store.loaded">
      <div class="layout">
        <section class="card" :aria-label="`${category.label} for ${periodText}`">
          <p v-if="sorted.length === 0" class="muted">No {{ category.label.toLowerCase() }} in {{ periodText }}.</p>
          <table v-else>
            <thead>
              <tr>
                <th :aria-sort="ariaSort('name')"><button type="button" class="sort" @click="sortBy('name')">{{ category.value === 'style' ? 'Style' : 'Name' }}{{ arrow('name') }}</button></th>
                <th class="num" :aria-sort="ariaSort('batches')"><button type="button" class="sort" @click="sortBy('batches')">Batches{{ arrow('batches') }}</button></th>
                <th v-if="category.value !== 'style'" class="num" :aria-sort="ariaSort('amount')"><button type="button" class="sort" @click="sortBy('amount')">Total{{ arrow('amount') }}</button></th>
              </tr>
            </thead>
            <tbody>
              <template v-for="row in sorted" :key="row.ref">
                <tr
                  class="row"
                  :class="{ open: store.openRef === row.ref }"
                  tabindex="0"
                  :aria-expanded="store.openRef === row.ref"
                  @click="store.toggleLines(row.ref)"
                  @keydown.enter.self.prevent="store.toggleLines(row.ref)"
                  @keydown.space.self.prevent="store.toggleLines(row.ref)"
                >
                  <td>
                    <strong>{{ row.name }}</strong>
                    <span v-if="row.variants.length > 1" class="muted variants"> · {{ row.variants.join(', ') }}</span>
                  </td>
                  <td class="num">{{ row.batches }}</td>
                  <td v-if="category.value !== 'style'" class="num">{{ formatTotals(row.totals, system) }}</td>
                </tr>
                <tr v-if="store.openRef === row.ref" class="lines">
                  <td :colspan="category.value === 'style' ? 2 : 3">
                    <div class="lines-head">
                      <button type="button" class="hide" :aria-label="`Hide batches for ${row.name}`" @click="store.toggleLines(row.ref)">Hide</button>
                    </div>
                    <p v-if="store.linesLoading" class="muted">Loading…</p>
                    <ul v-else :aria-label="`Batch lines for ${row.name}`">
                      <li v-for="(line, i) in store.lines" :key="`${line.batchId}-${i}`">
                        <button type="button" class="open" :aria-label="`Open batch ${line.batchNo} ${line.batchName}`" @click="batches.openBatch(line.batchId)">
                          #{{ line.batchNo }} {{ line.batchName }}
                        </button>
                        <span class="muted">{{ dateText(line.brewDate) }}</span>
                        <span v-if="store.marksOf(line.batchId).brewDate" class="badge" title="You set this date, so the batch is counted in that year.">date edited</span>
                        <span v-if="store.marksOf(line.batchId).styleName" class="badge" title="You set this style.">style edited</span>
                        <span
                          v-if="store.marksOf(line.batchId).brewDate?.driftValue != null || store.marksOf(line.batchId).styleName?.driftValue != null"
                          class="badge drift"
                        >changed in Brewfather</span>
                        <span class="spacer" />
                        <span v-if="line.name !== row.name" class="muted as">as “{{ line.name }}”</span>
                        <strong v-if="store.category !== 'style'" class="amount">{{ lineAmount(line) }}</strong>
                      </li>
                    </ul>
                  </td>
                </tr>
              </template>
            </tbody>
            <tfoot v-if="showTotals">
              <tr>
                <th>All {{ category.label.toLowerCase() }}</th>
                <td class="num" />
                <td class="num">{{ formatTotals(totals, system) }}</td>
              </tr>
            </tfoot>
          </table>
        </section>

        <div class="charts">
          <section class="card" aria-label="Styles chart">
            <PieChart title="Styles by batches" :slices="styleSlices" :format="(v) => `${v} batch${v === 1 ? '' : 'es'}`" />
          </section>
          <section class="card" aria-label="Hops chart">
            <PieChart title="Hops by weight" :slices="hopSlices" :format="fmtGrams" />
          </section>
        </div>
      </div>

      <p class="muted foot">
        Totals are what each batch used, not what the recipe asked for. Weights show in {{ system }} units, and you can change that in Settings.
        <button type="button" class="link" @click="store.rederive()">Rebuild from the stored batches</button>
      </p>
    </template>

    <p v-else-if="!store.loadError" class="muted">Loading…</p>

    <GroupManagerDialog v-if="grouping" @close="grouping = false" />
    <BatchPanel v-if="batches.selected" :key="batches.selected.batch.id" :detail="batches.selected" @close="closeBatch" @brew="brew" />
    <SessionToasts :toasts="store.toasts" @dismiss="store.dismissToast" @undo="store.undo" @reload="store.load()" />
  </section>
</template>

<style scoped>
.page {
  display: grid;
  grid-template-columns: minmax(0, 1fr);
  gap: 0.75rem;
}
h2 {
  margin: 0;
  font-size: 1.1rem;
}
.undo {
  margin-left: auto;
}
.year {
  display: flex;
  align-items: center;
  gap: 0.35rem;
}
.count {
  margin-left: 0.4rem;
  background: var(--accent);
  color: var(--on-accent);
  border-radius: 999px;
  padding: 0 0.45rem;
  font-size: 0.8rem;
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
  margin: 0;
}
.card {
  background: var(--surface);
  border: 1px solid var(--line);
  border-radius: var(--radius-card);
  padding: 0.75rem 1rem;
  min-width: 0;
  overflow-x: auto;
}
.empty {
  display: grid;
  gap: 0.4rem;
}
.foot {
  margin: 0;
}
table {
  width: 100%;
  border-collapse: collapse;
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
  white-space: nowrap;
}
.row {
  cursor: pointer;
}
.row:hover > td {
  background: var(--accent-soft);
}
.lines-head {
  display: flex;
  justify-content: flex-end;
  margin-bottom: 0.35rem;
}
.sort {
  border: none;
  background: transparent;
  padding: 0;
  font-weight: 600;
  color: inherit;
}
.num .sort {
  text-align: right;
}
.variants {
  font-size: 0.85rem;
}
tr.open > td {
  background: var(--accent-soft);
}
.lines td {
  background: var(--surface-2);
}
.lines ul {
  list-style: none;
  margin: 0;
  padding: 0;
  display: grid;
  gap: 0.35rem;
}
.lines li {
  display: flex;
  align-items: center;
  gap: 0.5rem;
  flex-wrap: wrap;
}
.open {
  border: none;
  background: transparent;
  color: var(--accent);
  padding: 0;
  text-decoration: underline;
  text-align: left;
}
.spacer {
  flex: 1;
}
.as {
  font-size: 0.85rem;
}
.badge {
  background: var(--accent-soft);
  color: var(--accent);
  border-radius: 0.4rem;
  padding: 0 0.4rem;
  font-size: 0.8rem;
  font-weight: 600;
}
.badge.drift {
  background: var(--warn-bg);
  color: var(--warn);
}
.link {
  border: none;
  background: transparent;
  color: var(--accent);
  padding: 0;
  text-decoration: underline;
}
.layout {
  display: grid;
  grid-template-columns: minmax(0, 1fr);
  gap: 0.75rem;
  align-items: start;
}
.charts {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(min(18rem, 100%), 1fr));
  gap: 0.75rem;
  min-width: 0;
}
/* Wide screens: the table, with its charts down the side. */
@media (min-width: 75rem) {
  .layout {
    grid-template-columns: minmax(0, 1fr) 22rem;
  }
  .charts {
    grid-template-columns: minmax(0, 1fr);
  }
}
.sr {
  position: absolute;
  width: 1px;
  height: 1px;
  overflow: hidden;
  clip: rect(0 0 0 0);
  white-space: nowrap;
}
@media (max-width: 40rem) {
  .variants {
    display: block;
  }
}
</style>
