<script setup lang="ts">
import { computed, onMounted, ref } from 'vue'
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

const LABEL_KEY = 'brewtrack.calendar.labelWidth'
const LABEL_MIN = 96
const LABEL_MAX = 420
const LABEL_STEP = 16

const LANE_HEIGHT_REM = 2.75
const ROW_PADDING_REM = 0.5

const scroller = ref<HTMLElement | null>(null)

/** The width of the name column in pixels, or null for the default. The user drags the edge of the column to change it. */
const labelWidth = ref<number | null>(null)
const labelStyle = computed(() => (labelWidth.value === null ? {} : { '--label-width': `${labelWidth.value}px` }))

function clampLabel(px: number): number {
  return Math.min(LABEL_MAX, Math.max(LABEL_MIN, Math.round(px)))
}

function storeLabel() {
  try {
    if (labelWidth.value !== null) localStorage.setItem(LABEL_KEY, String(labelWidth.value))
  } catch {
    // Not remembering the width is harmless.
  }
}

function currentLabelPx(): number {
  const el = scroller.value?.querySelector<HTMLElement>('.corner')
  return labelWidth.value ?? el?.getBoundingClientRect().width ?? 168
}

function startResize(event: PointerEvent) {
  const startX = event.clientX
  const startWidth = currentLabelPx()
  const target = event.currentTarget as HTMLElement
  target.setPointerCapture?.(event.pointerId)
  const move = (e: PointerEvent) => {
    labelWidth.value = clampLabel(startWidth + e.clientX - startX)
  }
  const stop = () => {
    target.removeEventListener('pointermove', move)
    target.removeEventListener('pointerup', stop)
    target.removeEventListener('pointercancel', stop)
    storeLabel()
  }
  target.addEventListener('pointermove', move)
  target.addEventListener('pointerup', stop)
  target.addEventListener('pointercancel', stop)
  event.preventDefault()
}

function resizeByKey(event: KeyboardEvent) {
  const delta = event.key === 'ArrowLeft' ? -LABEL_STEP : event.key === 'ArrowRight' ? LABEL_STEP : 0
  if (!delta) return
  event.preventDefault()
  labelWidth.value = clampLabel(currentLabelPx() + delta)
  storeLabel()
}

onMounted(() => {
  try {
    const stored = Number(localStorage.getItem(LABEL_KEY))
    if (Number.isFinite(stored) && stored > 0) labelWidth.value = clampLabel(stored)
  } catch {
    // The default width is used.
  }
})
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
  <div class="week-grid" role="grid" :aria-rowcount="rows.length + 2" :aria-colcount="weeks.length + 1" :style="labelStyle">
    <div ref="scroller" class="scroller">
      <div class="inner" :style="{ minWidth: innerMinWidth }">
        <div class="header" role="row">
          <div class="corner sticky" role="columnheader">
            <span class="corner-text">{{ cornerLabel }}</span>
            <span
              class="resize-handle"
              role="separator"
              aria-orientation="vertical"
              :aria-label="`Resize the ${cornerLabel.toLowerCase()} column`"
              :aria-valuenow="Math.round(labelWidth ?? 168)"
              :aria-valuemin="LABEL_MIN"
              :aria-valuemax="LABEL_MAX"
              tabindex="0"
              title="Drag to resize"
              @pointerdown="startResize"
              @keydown="resizeByKey"
            />
          </div>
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

        <div v-if="$slots.deadlines" class="row deadline-row" role="row" aria-label="Competition deadlines">
          <div class="row-header sticky deadline-label" role="rowheader">Deadlines</div>
          <div class="cells deadline-cells" data-testid="deadline-cells">
            <div class="bg" :style="{ gridTemplateColumns: columns }" aria-hidden="true">
              <div
                v-for="(w, c) in weeks"
                :key="w.weekStart"
                class="bg-cell"
                :class="{ current: w.isCurrent, 'month-start': c > 0 && w.month !== weeks[c - 1].month }"
              />
            </div>
            <slot name="deadlines" />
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
        <div class="filler" aria-hidden="true">
          <div class="filler-label sticky" />
          <div class="bg filler-bg" :style="{ gridTemplateColumns: columns }">
            <div v-for="(w, c) in weeks" :key="w.weekStart" class="bg-cell" :class="{ current: w.isCurrent, 'month-start': c > 0 && w.month !== weeks[c - 1].month }" />
          </div>
        </div>
      </div>
    </div>
  </div>
</template>

<style scoped>
.week-grid {
  --label-width: 10.5rem;
  display: flex;
  flex-direction: column;
  /* Fills the screen below the toolbar, so the grid does not stop short of the bottom. */
  min-height: calc(100vh - 14rem);
  background: var(--surface);
  border: 1px solid var(--line);
  border-radius: 0.75rem;
  overflow: hidden;
  font-variant-numeric: tabular-nums;
}
.scroller {
  flex: 1;
  display: flex;
  flex-direction: column;
  overflow-x: auto;
}
.inner {
  flex: 1;
  display: flex;
  flex-direction: column;
}
.filler {
  flex: 1;
  min-height: 0;
  display: grid;
  grid-template-columns: var(--label-width) 1fr;
  border-top: 1px solid var(--line);
}
.filler-label {
  border-right: 1px solid var(--line-strong);
}
.filler .filler-bg {
  position: relative;
  inset: auto;
}
.header,
.row {
  flex: none;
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
  position: sticky;
  display: flex;
  align-items: center;
  min-width: 0;
  overflow: visible;
  background: var(--surface-2);
  padding: 0.4rem 0.75rem;
  font-size: 0.8rem;
  color: var(--muted);
  border-right: 1px solid var(--line-strong);
}
.corner-text {
  min-width: 0;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}
.resize-handle {
  position: absolute;
  top: 0;
  right: -4px;
  bottom: 0;
  width: 9px;
  z-index: 6;
  cursor: col-resize;
  touch-action: none;
}
.resize-handle:hover,
.resize-handle:focus-visible {
  background: var(--accent);
  opacity: 0.55;
  outline: none;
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
.deadline-label {
  display: flex;
  align-items: center;
  padding: 0 0.5rem;
  color: var(--muted);
  font-size: 0.8rem;
  font-weight: 600;
}
.row-header {
  min-width: 0;
  border-right: 1px solid var(--line-strong);
}
.row-header:has(.menu) {
  /* A row header with its menu open rises above the rows below it, whose sticky headers would otherwise paint over the menu. */
  z-index: 20;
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
