<script setup lang="ts">
import { computed, ref } from 'vue'
import { monthSpans, weekNumberLabel, dayOfMonth, type GridGeometry } from './grid'

/**
 * The shared week grid (UI Design, section 9.1): week columns, rows and layers. It renders the two header rows and one
 * row per item, and converts pointer positions to weeks and rows. It knows nothing about brews, so the keg grid in
 * stage 2 reuses it. What goes in a row is supplied through slots.
 */
export interface GridWeek {
  weekStart: string
  month: string
  isCurrent: boolean
}

export interface GridRow {
  id: string
  /** How many sub-lanes the row needs, so overlapping blocks can be stacked. */
  lanes: number
  /** Retired rows are greyed and cannot take drops. */
  retired?: boolean
  label: string
}

const props = defineProps<{
  weeks: GridWeek[]
  rows: GridRow[]
  minColumnWidth: number
  /** The label of the row-header column, for example "Fermenter". */
  cornerLabel: string
}>()

const emit = defineEmits<{
  /** A pointer went down on empty space in a row (not on a block). */
  'cell-press': [event: PointerEvent, rowIndex: number]
}>()

const LANE_HEIGHT_REM = 2.75
const ROW_PADDING_REM = 0.5

const scroller = ref<HTMLElement | null>(null)
const cellsEls = ref<HTMLElement[]>([])

const spans = computed(() => monthSpans(props.weeks))
const columns = computed(() => `repeat(${props.weeks.length}, minmax(${props.minColumnWidth}px, 1fr))`)
const innerMinWidth = computed(() => `calc(var(--label-width) + ${props.weeks.length * props.minColumnWidth}px)`)
const rowHeight = (row: GridRow) => `${row.lanes * LANE_HEIGHT_REM + ROW_PADDING_REM}rem`

function onPress(event: PointerEvent, rowIndex: number) {
  // Blocks stop their own pointer events, so anything that reaches here is empty space.
  if (event.button !== 0 && event.pointerType === 'mouse') return
  emit('cell-press', event, rowIndex)
}

/** Where the week columns and rows are on screen right now, for the drag controller. */
function getGeometry(): GridGeometry | null {
  const els = cellsEls.value.filter(Boolean)
  if (els.length === 0 || props.weeks.length === 0) return null
  const first = els[0].getBoundingClientRect()
  return {
    left: first.left,
    columnWidth: first.width / props.weeks.length,
    weekCount: props.weeks.length,
    rows: els.map((el) => {
      const r = el.getBoundingClientRect()
      return { top: r.top, bottom: r.bottom }
    }),
  }
}

defineExpose({ getGeometry, scroller })
</script>

<template>
  <div class="week-grid" role="grid" :aria-rowcount="rows.length + 2" :aria-colcount="weeks.length + 1">
    <div ref="scroller" class="scroller">
      <div class="inner" :style="{ minWidth: innerMinWidth }">
        <div class="header" role="row">
          <div class="corner sticky" role="columnheader">{{ cornerLabel }}</div>
          <div class="months" :style="{ gridTemplateColumns: columns }">
            <div
              v-for="s in spans"
              :key="s.month"
              class="month"
              role="columnheader"
              :style="{ gridColumn: `${s.start + 1} / span ${s.span}` }"
            >
              {{ s.label }}
            </div>
          </div>
        </div>
        <div class="header weeks-row" role="row">
          <div class="corner sticky" aria-hidden="true" />
          <div class="weeks" :style="{ gridTemplateColumns: columns }">
            <div
              v-for="w in weeks"
              :key="w.weekStart"
              class="week-head"
              :class="{ current: w.isCurrent }"
              role="columnheader"
              :aria-current="w.isCurrent ? 'date' : undefined"
              :data-week="w.weekStart"
            >
              <span class="num">{{ weekNumberLabel(w.weekStart) }}</span>
              <span class="day">{{ dayOfMonth(w.weekStart) }}</span>
            </div>
          </div>
        </div>

        <div
          v-for="(row, i) in rows"
          :key="row.id"
          class="row"
          :class="{ retired: row.retired }"
          role="row"
          :aria-rowindex="i + 3"
          :aria-label="row.label"
          :data-row-id="row.id"
        >
          <div class="row-header sticky" role="rowheader" :style="{ minHeight: rowHeight(row) }">
            <slot name="row-header" :row="row" :index="i" />
          </div>
          <div
            :ref="(el) => { if (el) cellsEls[i] = el as HTMLElement }"
            class="cells"
            :style="{ height: rowHeight(row) }"
            data-testid="grid-cells"
            @pointerdown="onPress($event, i)"
          >
            <div class="bg" :style="{ gridTemplateColumns: columns }" aria-hidden="true">
              <div
                v-for="(w, c) in weeks"
                :key="w.weekStart"
                class="bg-cell"
                :class="{ current: w.isCurrent, 'month-start': c > 0 && w.month !== weeks[c - 1].month }"
              />
            </div>
            <slot name="row-content" :row="row" :index="i" />
          </div>
        </div>
        <slot name="footer" />
      </div>
    </div>
  </div>
</template>

<style scoped>
.week-grid {
  --label-width: 10.5rem;
  background: var(--surface);
  border: 1px solid var(--line);
  border-radius: 0.75rem;
  overflow: hidden;
  font-variant-numeric: tabular-nums;
}
.scroller {
  overflow-x: auto;
}
.inner {
  display: grid;
}
.header,
.row {
  display: grid;
  grid-template-columns: var(--label-width) 1fr;
}
.sticky {
  position: sticky;
  left: 0;
  z-index: 4;
  background: var(--surface);
}
.header .corner {
  background: var(--surface-2);
  padding: 0.4rem 0.75rem;
  font-size: 0.8rem;
  color: var(--muted);
  border-right: 1px solid var(--line-strong);
}
.months,
.weeks {
  display: grid;
  background: var(--surface-2);
}
.month {
  padding: 0.3rem 0.5rem;
  font-weight: 600;
  font-size: 0.85rem;
  border-left: 1px solid var(--line-strong);
}
.week-head {
  display: grid;
  justify-items: center;
  padding: 0.2rem 0;
  border-left: 1px solid var(--line);
  font-size: 0.75rem;
  color: var(--muted);
}
.week-head .num {
  font-weight: 600;
}
.week-head.current {
  background: var(--accent-soft);
  color: var(--accent);
}
.row {
  border-top: 1px solid var(--line);
}
.row-header {
  border-right: 1px solid var(--line-strong);
}
.row.retired .row-header,
.row.retired .cells {
  background: var(--surface-2);
}
.cells {
  position: relative;
  min-width: 0;
}
.bg {
  position: absolute;
  inset: 0;
  display: grid;
  pointer-events: none;
}
.bg-cell {
  border-left: 1px solid var(--line);
}
.bg-cell.month-start {
  border-left-color: var(--line-strong);
}
.bg-cell.current {
  background: var(--accent-soft);
  opacity: 0.6;
}
@media (max-width: 40rem) {
  .week-grid {
    --label-width: 6.5rem;
  }
}
</style>
