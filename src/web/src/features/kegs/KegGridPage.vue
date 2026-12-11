<script setup lang="ts">
import { computed, onMounted, onUnmounted, ref } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import { isoWeekOf } from '../../shared/isoWeek'
import PageHeader from '../../shared/ui/PageHeader.vue'
import SegmentedControl from '../../shared/ui/SegmentedControl.vue'
import SessionHistory from '../../shared/ui/SessionHistory.vue'
import SessionToasts from '../../shared/ui/SessionToasts.vue'
import StatTile from '../../shared/ui/StatTile.vue'
import StatusChip from '../../shared/ui/StatusChip.vue'
import UnitDisplay from '../../shared/ui/UnitDisplay.vue'
import { textColourFor } from '../brews/contrast'
import UndoBar from '../brews/UndoBar.vue'
import FillDialog from './FillDialog.vue'
import FillKegPicker from './FillKegPicker.vue'
import { KEG_FILTERS, kegSummary, matchesFilter, type KegFilter } from './kegSummary'
import KegManager from './KegManager.vue'
import KegPanel from './KegPanel.vue'
import { kegsApi, type GridCell, type GridRow, type GridWeek, type Keg, type KegFill, type KegLoan } from './kegsApi'
import { GRID_RANGES, useKegStore } from './kegStore'
import LoanDialog from './LoanDialog.vue'

/**
 * The keg grid (UI Design, keg screens): a row per keg and a column per week, eight weeks at a time. A cell is empty,
 * newly filled (the week the beer went in) or occupied (the weeks after). Clicking a cell opens its fill, or starts a new
 * fill for that keg and week. Everything here is also reachable by keyboard, because every cell is a button.
 */
const store = useKegStore()

const managerOpen = ref(false)
const managerAdd = ref(false)
const historyOpen = ref(false)
const panelKeg = ref<Keg | null>(null)
const fillDialog = ref<{ keg: Keg; fill: KegFill | null; week: string | null; key: number } | null>(null)
const loanDialog = ref<{ keg: Keg; loan: KegLoan | null; key: number } | null>(null)
let dialogKey = 0
const pickingKeg = ref(false)

const filter = ref<KegFilter>('all')
const shownRows = computed(() => store.rows.filter((r) => matchesFilter(r, filter.value)))
const summary = computed(() => kegSummary(store.rows))
const hasKegs = computed(() => store.rows.length > 0)
const subtitle = computed(() => {
  if (!store.grid) return undefined
  const inUse = store.rows.filter((r) => !r.keg.retiredAt).length
  return `${inUse} ${inUse === 1 ? 'keg' : 'kegs'} in use`
})
const rangeOptions = GRID_RANGES.map((r) => ({ value: r.weeks as number, label: r.label }))
const weekCount = computed({ get: () => store.weekCount, set: (count: number) => void store.setWeekCount(count) })

function fillKeg(keg: Keg) {
  pickingKeg.value = false
  fillDialog.value = { keg, fill: null, week: store.currentWeek, key: ++dialogKey }
}

const rangeLabel = computed(() => {
  const w = store.weeks
  if (w.length === 0) return ''
  const first = isoWeekOf(w[0].weekStart)
  const last = isoWeekOf(w[w.length - 1].weekStart)
  return first.year === last.year ? `W${first.week}–W${last.week} ${first.year}` : `W${first.week} ${first.year} – W${last.week} ${last.year}`
})

/** Narrower weeks on the longer ranges, so a year still fits in a scroll rather than a mile of columns. */
const minWidth = computed(() => `${13 + store.weekCount * (store.weekCount > 26 ? 1.4 : store.weekCount > 13 ? 2 : 3.25)}rem`)

const STATE_TEXT: Record<string, string> = { empty: 'empty', newlyFilled: 'newly filled', occupied: 'occupied' }

function weekNumber(week: GridWeek): string {
  return `W${week.isoWeek}`
}

function shortDate(week: GridWeek): string {
  return new Date(`${week.weekStart}T00:00:00`).toLocaleDateString('en-GB', { day: 'numeric', month: 'short' }).replace(',', '')
}

function cellLabel(row: GridRow, cell: GridCell, week: GridWeek): string {
  const base = `${row.keg.name}, week ${week.isoWeek}, ${STATE_TEXT[cell.state] ?? cell.state}`
  const beer = cell.beer ? ` with ${cell.beer}` : ''
  return `${base}${beer}${cell.overlap ? ', overlaps another fill' : ''}`
}

/**
 * What one drawn cell shows. A run of weeks covered by the same fill is one segment on the long ranges (a bar with the beer
 * named once, at its left edge) and one segment per week on the short ones, where the beer is named on the first visible week
 * and again every REPEAT_EVERY weeks. A fill that began before the window is named on its first visible week, marked with ◀.
 */
interface Segment {
  key: string
  cell: GridCell
  index: number
  span: number
  merged: boolean
  label: string | null
  continues: boolean
  overlap: boolean
  currentAt: number | null
  title: string | undefined
  /** Whether the fill's bar starts or ends here, so a bar drawn over several cells is only rounded at its two ends. */
  first: boolean
  last: boolean
}

const REPEAT_EVERY = 4
const DENSE_ABOVE = 13

function segmentsOf(row: GridRow): Segment[] {
  const cells = row.cells
  const weeks = store.weeks
  const merge = store.weekCount > DENSE_ABOVE
  const out: Segment[] = []
  let i = 0
  while (i < cells.length) {
    const cell = cells[i]
    let end = i + 1
    if (cell.fillId) while (end < cells.length && cells[end].fillId === cell.fillId) end++
    const beer = cell.fillId ? (cell.beer ?? 'Keg fill') : null
    const continues = cell.state === 'occupied'
    if (beer && merge) {
      const currentAt = weeks.findIndex((w, k) => k >= i && k < end && w.isCurrent)
      out.push({
        key: cell.weekStart, cell, index: i, span: end - i, merged: true, label: beer, continues,
        overlap: cells.slice(i, end).some((c) => c.overlap), currentAt: currentAt < 0 ? null : currentAt - i,
        title: `${beer} · ${weekNumber(weeks[i])}${end - i > 1 ? `–${weekNumber(weeks[end - 1])}` : ''}`,
        first: true, last: true,
      })
    } else {
      for (let j = i; j < end; j++) {
        const first = j === i
        out.push({
          key: cells[j].weekStart, cell: cells[j], index: j, span: 1, merged: false,
          label: beer && (first || (j - i) % REPEAT_EVERY === 0) ? beer : null,
          continues: first && continues, overlap: cells[j].overlap, currentAt: null,
          title: beer ? `${beer} · ${weekNumber(weeks[j])}, ${STATE_TEXT[cells[j].state] ?? cells[j].state}` : undefined,
          first, last: j === end - 1,
        })
      }
    }
    i = end
  }
  return out
}

function segmentLabel(row: GridRow, seg: Segment): string {
  if (!seg.merged || seg.span === 1) return cellLabel(row, seg.cell, store.weeks[seg.index])
  const last = store.weeks[seg.index + seg.span - 1]
  return `${row.keg.name}, weeks ${store.weeks[seg.index].isoWeek} to ${last.isoWeek}, with ${seg.label}${seg.overlap ? ', overlaps another fill' : ''}`
}

function sinceWeek(weekStart: string): string {
  return `W${isoWeekOf(weekStart).week}`
}

function cellStyle(cell: GridCell) {
  if (cell.state === 'empty') return {}
  const colour = cell.colour ?? '#8A8F98'
  return cell.state === 'newlyFilled'
    ? { background: colour, color: textColourFor(colour) }
    : { background: `color-mix(in srgb, ${colour} 45%, var(--surface))`, color: 'var(--text)' }
}

async function openCell(row: GridRow, cell: GridCell) {
  if (cell.fillId) {
    try {
      const fill = await kegsApi.fill(cell.fillId)
      fillDialog.value = { keg: row.keg, fill, week: null, key: ++dialogKey }
    } catch {
      store.pushToast({ kind: 'error', text: 'Could not open that fill.' })
    }
  } else {
    fillDialog.value = { keg: row.keg, fill: null, week: cell.weekStart, key: ++dialogKey }
  }
}

async function openLoan(row: GridRow) {
  try {
    const [loan] = await kegsApi.loans({ kegId: row.keg.id, open: true })
    loanDialog.value = { keg: row.keg, loan: loan ?? null, key: ++dialogKey }
  } catch {
    store.pushToast({ kind: 'error', text: 'Could not open that loan.' })
  }
}

function fromPanel(action: 'editFill' | 'newFill' | 'loan', value?: KegFill | KegLoan | null) {
  const keg = panelKeg.value
  if (!keg) return
  if (action === 'editFill') fillDialog.value = { keg, fill: value as KegFill, week: null, key: ++dialogKey }
  else if (action === 'newFill') fillDialog.value = { keg, fill: null, week: null, key: ++dialogKey }
  else loanDialog.value = { keg, loan: (value as KegLoan | null) ?? null, key: ++dialogKey }
}

function openManager(add = false) {
  managerAdd.value = add
  managerOpen.value = true
}

async function closeManager() {
  managerOpen.value = false
  await store.load()
}

// Ctrl+Z and Ctrl+Shift+Z, as on the calendar, unless the user is typing in a field.
function onKey(event: KeyboardEvent) {
  const target = event.target as HTMLElement | null
  if (target && ['INPUT', 'TEXTAREA', 'SELECT'].includes(target.tagName)) return
  if (!(event.ctrlKey || event.metaKey) || event.key.toLowerCase() !== 'z') return
  event.preventDefault()
  if (event.shiftKey) void store.redo()
  else void store.undo()
}

const route = useRoute()
const router = useRouter()

onMounted(async () => {
  window.addEventListener('keydown', onKey)
  store.initialise()
  await store.load()
  // The home screen's "Fill a keg" lands here. The query is cleared so a refresh or going back does not ask again.
  if (route.query.action === 'fill') {
    if (store.rows.length === 0) openManager(true)
    else pickingKeg.value = true
    await router.replace({ query: {} })
  }
})
onUnmounted(() => window.removeEventListener('keydown', onKey))
</script>

<template>
  <section class="page kegs">
    <PageHeader title="Kegs" :subtitle="subtitle">
      <template #actions>
        <button type="button" @click="openManager()">Kegs…</button>
        <button v-if="hasKegs" type="button" class="primary" @click="pickingKeg = true">＋ Fill a keg</button>
      </template>
    </PageHeader>

    <div v-if="hasKegs" class="tiles">
      <StatTile v-for="tile in summary" :key="tile.label" v-bind="tile" />
    </div>

    <div class="toolbar-card">
      <div class="nav">
        <button type="button" @click="store.goToToday()">Today</button>
        <button type="button" aria-label="Previous weeks" @click="store.shift(-4)">◀</button>
        <button type="button" aria-label="Next weeks" @click="store.shift(4)">▶</button>
        <span class="label" data-testid="range-label" aria-live="polite">{{ rangeLabel }}</span>
      </div>
      <SegmentedControl v-model="weekCount" label="Range" :options="rangeOptions" />
      <SegmentedControl v-if="hasKegs" v-model="filter" label="Show" :options="KEG_FILTERS" />
      <label class="check"><input type="checkbox" :checked="store.showRetired" @change="store.setShowRetired(($event.target as HTMLInputElement).checked)" /> Show retired</label>
      <UndoBar class="undo" :can-undo="store.canUndo" :can-redo="store.canRedo" @undo="store.undo()" @redo="store.redo()" @history="historyOpen = true" />
    </div>

    <p v-if="store.loadError" class="field-error" role="alert">
      {{ store.loadError }} <button type="button" @click="store.load()">Retry</button>
    </p>
    <p v-else-if="!store.grid" class="muted">Loading…</p>

    <div v-else-if="store.rows.length === 0" class="empty card">
      <h2>No kegs yet</h2>
      <p class="muted">Add your kegs, then record what is in them week by week.</p>
      <button type="button" class="primary" @click="openManager(true)">＋ Add keg</button>
    </div>

    <div v-else class="scroller">
      <table class="grid" :class="{ dense: store.weekCount > 13 }" role="grid" aria-label="Keg grid">
        <thead>
          <tr>
            <th scope="col" class="corner">Keg</th>
            <th v-for="w in store.weeks" :key="w.weekStart" scope="col" class="week" :class="{ current: w.isCurrent }" :aria-current="w.isCurrent ? 'date' : undefined">
              <span class="wk">{{ weekNumber(w) }}</span>{{ ' ' }}<span class="date muted">{{ shortDate(w) }}</span>
            </th>
          </tr>
        </thead>
        <tbody>
          <tr v-for="row in shownRows" :key="row.keg.id" :class="{ retired: !!row.keg.retiredAt }" :aria-label="row.keg.name">
            <th scope="row" class="keg">
              <button type="button" class="name" :aria-label="`${row.keg.name} details`" @click="panelKeg = row.keg">{{ row.keg.name }}</button>
              <span class="meta muted">{{ row.keg.type }} · <UnitDisplay kind="volume" :value="row.keg.volumeL" /></span>
              <span v-if="row.current" class="current-beer" :title="`In the keg now: ${row.current.beer}, filled ${sinceWeek(row.current.filledWeek)}`">
                <span class="swatch" :style="{ background: row.current.colour ?? '#8A8F98' }" aria-hidden="true" />
                <span class="beer-name">{{ row.current.beer }}</span>{{ ' ' }}<span class="since muted">since {{ sinceWeek(row.current.filledWeek) }}</span>
              </span>
              <span class="chips">
                <button v-if="row.loan" type="button" class="chip loan" :class="{ overdue: row.loan.overdue }" @click="openLoan(row)">
                  {{ row.loan.overdue ? 'Overdue' : 'On loan' }}: {{ row.loan.borrower }}
                </button>
                <StatusChip v-if="row.onTap" tone="info">On {{ row.onTap.tapName }}</StatusChip>
                <StatusChip v-if="row.keg.retiredAt">Retired</StatusChip>
                <StatusChip v-else-if="!row.loan && !row.onTap">{{ row.current ? 'Full' : 'Empty' }}</StatusChip>
              </span>
            </th>
            <td
              v-for="seg in segmentsOf(row)"
              :key="seg.key"
              :colspan="seg.span > 1 ? seg.span : undefined"
              :class="{ current: !seg.merged && store.weeks[seg.index]?.isCurrent }"
            >
              <button
                type="button"
                class="cell"
                :class="[seg.cell.state, { merged: seg.merged, continues: seg.continues, first: seg.first, last: seg.last, 'has-current': seg.currentAt !== null }]"
                :style="[cellStyle(seg.cell), seg.currentAt !== null ? { '--cur-left': `${(seg.currentAt / seg.span) * 100}%`, '--cur-width': `${100 / seg.span}%` } : {}]"
                :aria-label="segmentLabel(row, seg)"
                :title="seg.title"
                @click="openCell(row, seg.cell)"
              >
                <span v-if="seg.label" class="beer"><template v-if="seg.continues">◀ </template>{{ seg.label }}</span>
                <span v-if="seg.overlap" class="overlap" title="Two fills cover this week" aria-hidden="true">⚠</span>
              </button>
            </td>
          </tr>
        </tbody>
      </table>
    </div>

    <p v-if="hasKegs && shownRows.length === 0" class="muted none">No kegs match "{{ KEG_FILTERS.find((f) => f.value === filter)?.label }}".</p>

    <p v-if="store.overdueCount > 0" class="overdue-note" role="status">
      {{ store.overdueCount }} keg{{ store.overdueCount === 1 ? ' is' : 's are' }} overdue to come back.
    </p>

    <KegPanel v-if="panelKeg" :key="panelKeg.id" :keg="panelKeg" @close="panelKeg = null" @edit-fill="(f) => fromPanel('editFill', f)" @new-fill="fromPanel('newFill')" @loan="(l) => fromPanel('loan', l)" />
    <FillKegPicker v-if="pickingKeg" :rows="store.rows" @choose="fillKeg" @close="pickingKeg = false" />
    <FillDialog v-if="fillDialog" :key="fillDialog.key" :keg="fillDialog.keg" :fill="fillDialog.fill" :week="fillDialog.week" @close="fillDialog = null" />
    <LoanDialog v-if="loanDialog" :key="loanDialog.key" :keg="loanDialog.keg" :loan="loanDialog.loan" @close="loanDialog = null" />
    <KegManager v-if="managerOpen" :start-adding="managerAdd" @close="closeManager" />
    <SessionHistory
      v-if="historyOpen"
      :entity-types="['keg', 'keg_fill', 'keg_loan']"
      :latest-command-id="store.undoStack[store.undoStack.length - 1]"
      :can-undo="store.canUndo"
      title="Keg history"
      @close="historyOpen = false"
      @undo="store.undo()"
    />
    <SessionToasts :toasts="store.toasts" @dismiss="store.dismissToast" @undo="store.undo" @reload="store.load()" />
  </section>
</template>

<style scoped>
.page {
  display: grid;
  /* A wide toolbar or grid scrolls inside itself instead of stretching the page past a phone. */
  grid-template-columns: minmax(0, 1fr);
  gap: 0.75rem;
}
.tiles {
  display: grid;
  grid-template-columns: repeat(4, minmax(0, 1fr));
  gap: 0.75rem;
}
@media (max-width: 43.74rem) {
  .tiles {
    grid-template-columns: repeat(2, minmax(0, 1fr));
  }
}
h2 {
  margin: 0;
}
.undo {
  margin-left: auto;
}
.nav {
  display: flex;
  align-items: center;
  gap: 0.35rem;
}
.label {
  margin-left: 0.4rem;
  font-variant-numeric: tabular-nums;
}
.check {
  display: flex;
  gap: 0.4rem;
  align-items: center;
}
.empty {
  display: grid;
  gap: 0.6rem;
  justify-items: start;
  padding: 1.25rem;
}
.scroller {
  overflow-x: auto;
  border: 1px solid var(--line);
  border-radius: var(--radius-card);
  background: var(--surface);
}
.grid {
  border-collapse: collapse;
  width: 100%;
  min-width: v-bind(minWidth);
  table-layout: fixed;
}
.grid th,
.grid td {
  border-bottom: 1px solid var(--line);
  border-right: 1px solid var(--line);
  padding: 0;
}
.corner,
.keg {
  width: 13rem;
  text-align: left;
  padding: 0.4rem 0.6rem;
  position: sticky;
  left: 0;
  background: var(--surface);
  z-index: 1;
}
/* Two classes, to win over the zero padding every cell of the grid starts with. */
.grid th.corner,
.grid th.keg {
  padding: 0.4rem 0.6rem;
}
.week {
  padding: 0.3rem 0.2rem;
  text-align: center;
  font-weight: 600;
}
.week .wk,
.week .date {
  display: block;
  font-size: 0.85rem;
}
.week .date {
  font-weight: 400;
}
.grid.dense .week .date {
  display: none;
}
.grid.dense .week .wk {
  font-size: 0.7rem;
}
.week.current,
td.current {
  background: var(--accent-soft);
}
.keg {
  display: grid;
  gap: 0.15rem;
  font-weight: 400;
}
.keg .name {
  justify-self: start;
  border: none;
  background: transparent;
  padding: 0;
  font-weight: 700;
  color: var(--accent);
  text-decoration: underline;
}
.meta {
  font-size: 0.85rem;
}
.chips {
  display: flex;
  flex-wrap: wrap;
  gap: 0.3rem;
}
.chip {
  font-size: 0.78rem;
  padding: 0.05rem 0.45rem;
  border: 1px solid var(--line-strong);
  border-radius: 999px;
  background: var(--surface-2);
  min-height: 0;
}
.chip.overdue {
  border-color: var(--warn-line);
  background: var(--warn-bg);
  color: var(--warn);
  font-weight: 600;
}
tr.retired .keg {
  background: var(--surface-2);
}
/* A fill reads as a rounded bar: only its two ends are rounded, so one drawn across several weeks stays one bar. */
.cell:not(.empty) {
  height: 2.4rem;
}
.cell:not(.empty).first {
  margin-left: 3px;
  width: calc(100% - 3px);
  border-radius: 0.55rem 0 0 0.55rem;
}
.cell:not(.empty).last {
  margin-right: 3px;
  width: calc(100% - 3px);
  border-radius: 0 0.55rem 0.55rem 0;
}
.cell:not(.empty).first.last {
  width: calc(100% - 6px);
  border-radius: 0.55rem;
}
.none {
  margin: 0;
}
.cell {
  display: flex;
  align-items: center;
  justify-content: center;
  gap: 0.25rem;
  width: 100%;
  height: 3rem;
  border: none;
  border-radius: 0;
  background: transparent;
  font-size: 0.8rem;
  overflow: hidden;
  position: relative;
  padding: 0 0.2rem;
}
.cell.newlyFilled {
  font-weight: 700;
  box-shadow: inset 3px 0 0 var(--text);
}
.cell .beer {
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}
/* A fill drawn as one bar across its weeks: the beer is named at the left edge, where it stays in view as the grid scrolls. */
.cell.merged {
  justify-content: flex-start;
  padding-left: 0.5rem;
}
.cell.merged:not(.continues) {
  font-weight: 700;
  box-shadow: inset 3px 0 0 var(--text);
}
.cell.has-current::after {
  content: '';
  position: absolute;
  top: 0;
  bottom: 0;
  left: var(--cur-left);
  width: var(--cur-width);
  border-inline: 2px solid var(--accent);
  pointer-events: none;
}
.current-beer {
  display: flex;
  align-items: center;
  gap: 0.35rem;
  min-width: 0;
  font-size: 0.85rem;
}
.current-beer .swatch {
  flex: none;
  width: 0.7rem;
  height: 0.7rem;
  border-radius: 50%;
  border: 1px solid var(--line-strong);
}
.current-beer .beer-name {
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
  font-weight: 600;
}
.current-beer .since {
  flex: none;
}
.cell:hover:not(:disabled) {
  outline: 2px solid var(--accent);
  outline-offset: -2px;
}
.overlap {
  color: var(--warn);
  font-weight: 700;
}
.overdue-note {
  margin: 0;
  color: var(--warn);
}
@media (max-width: 40rem) {
  .corner,
  .keg {
    width: 9rem;
  }
  .cell {
    height: 44px;
  }
  button {
    min-height: 44px;
  }
  .chip {
    min-height: 0;
  }
}
</style>
