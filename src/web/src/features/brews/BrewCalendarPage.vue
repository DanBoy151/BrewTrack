<script setup lang="ts">
import { computed, nextTick, onMounted, onUnmounted, ref } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import { addWeeks, mondayOf } from '../../shared/isoWeek'
import PageHeader from '../../shared/ui/PageHeader.vue'
import { useSettingsStore } from '../settings/settingsStore'
import BlockActionBar from './BlockActionBar.vue'
import type { Brew } from './brewsApi'
import BrewEditorPanel, { type EditorDraft } from './BrewEditorPanel.vue'
import BrewLayer from './BrewLayer.vue'
import { useCalendarStore } from './calendarStore'
import {
  DragController, type DragMode, type DragOrigin, type PointerKind, type Preview,
} from './dragController'
import FermenterManager from './FermenterManager.vue'
import FermenterRowHeader from './FermenterRowHeader.vue'
import {
  clampedWeekIndexAt, indexOfWeek, minColumnWidth, rangeLabel, rowIndexAt, weekAtIndex, weekNumberLabel,
} from './grid'
import HistoryDrawer from './HistoryDrawer.vue'
import { assignLanes } from './lanes'
import { nextPaletteColour } from './palette'
import RangeSwitcher from './RangeSwitcher.vue'
import LinkedInfoPanel from '../brewfather/LinkedInfoPanel.vue'
import DeadlineLayer from '../competitions/DeadlineLayer.vue'
import { deadlinesOf } from '../competitions/competitionsApi'
import ToastHost from './ToastHost.vue'
import UndoBar from './UndoBar.vue'
import UnscheduledTray from './UnscheduledTray.vue'
import WeekGrid, { type GridRow } from './WeekGrid.vue'

/**
 * The brew calendar (UI Design, sections 3 to 7): loads the range, owns the toolbar, selection and editor, and turns
 * pointer and keyboard gestures into commands. Every edit is one undoable command.
 */
const store = useCalendarStore()
const settings = useSettingsStore()

const grid = ref<InstanceType<typeof WeekGrid> | null>(null)
const editor = ref<{ brewId: string | null; key: number; prefill?: Partial<Pick<EditorDraft, 'fermenterId' | 'startWeek' | 'durationWeeks'>> } | null>(null)
const draft = ref<EditorDraft | null>(null)
const managerOpen = ref(false)
const managerAdd = ref(false)
const historyOpen = ref(false)
/**
 * From this width the default range still fits with the unscheduled brews beside the grid, so they show there without being asked
 * for. Narrower screens keep them in a tray above the grid. The same width is in the styles below and in UnscheduledTray.
 */
const wideQuery = typeof window !== 'undefined' ? window.matchMedia?.('(min-width: 90rem)') : undefined
const wide = ref(wideQuery?.matches === true)
const onWidth = (event: MediaQueryListEvent) => (wide.value = event.matches)
wideQuery?.addEventListener?.('change', onWidth)
onUnmounted(() => wideQuery?.removeEventListener?.('change', onWidth))
/** What the user last chose, or null while they have not: then it follows the screen and whether there is anything to show. */
const trayChoice = ref<boolean | null>(null)
const trayOpen = computed({
  get: () => trayChoice.value ?? (wide.value && store.unscheduled.length > 0),
  set: (value: boolean) => (trayChoice.value = value),
})
const tray = ref<InstanceType<typeof UnscheduledTray> | null>(null)
/** The linked Brewfather batch or recipe being looked at, opened from a brew's menu. */
const viewing = ref<{ kind: 'batch' | 'recipe'; id: string } | null>(null)

// The competition deadlines layer (UI Design, section 3). Whether it shows is remembered in this browser.
const DEADLINES_KEY = 'brewtrack.calendar.showDeadlines'
function readShowDeadlines(): boolean {
  try {
    return localStorage.getItem(DEADLINES_KEY) !== 'false'
  } catch {
    return true
  }
}
const showDeadlines = ref(readShowDeadlines())
function setShowDeadlines(value: boolean) {
  showDeadlines.value = value
  try {
    localStorage.setItem(DEADLINES_KEY, String(value))
  } catch {
    // Not remembering the choice is harmless.
  }
}
const deadlineMarkers = computed(() => deadlinesOf(store.calendar?.layers.deadlines))
const lastPointer = ref<PointerKind>('mouse')
const announcement = ref('')
const dragPreview = ref<(Preview & { brewId: string | null }) | null>(null)
let editorKey = 0

const defaultDuration = computed(() => Number(settings.settings?.['calendar.default_duration_weeks'] ?? 3))
const phone = ref(typeof window !== 'undefined' && window.matchMedia?.('(max-width: 40rem)').matches === true)
const minWidth = computed(() => minColumnWidth(store.kind, phone.value))

// ---- What is drawn ---------------------------------------------------------------------------------------------

const editingBrew = computed<Brew | null>(() => {
  const id = editor.value?.brewId
  return id ? [...store.brews, ...store.unscheduled].find((b) => b.id === id) ?? null : null
})

/** The brews on the grid, with the editor's live preview applied (UI Design, section 6: changes apply live). */
const displayBrews = computed<Brew[]>(() => {
  const list = [...store.brews]
  const editing = editingBrew.value
  if (editing && !list.some((b) => b.id === editing.id)) list.push(editing)   // an unscheduled brew being given a slot
  return list
    .map((b) => {
      if (!draft.value || b.id !== editor.value?.brewId) return b
      const d = draft.value
      return { ...b, name: d.name, style: d.style || null, colour: d.colour, fermenterId: d.fermenterId, startWeek: d.startWeek, durationWeeks: d.durationWeeks }
    })
    .filter((b) => b.fermenterId && b.startWeek && b.durationWeeks)
})

const rowsInfo = computed(() =>
  store.fermenters.map((fermenter) => {
    const brews = displayBrews.value.filter((b) => b.fermenterId === fermenter.id)
    const layout = assignLanes(
      brews.map((b) => {
        const start = indexOfWeek(store.range, b.startWeek!)
        return { id: b.id, start, end: start + b.durationWeeks! }
      }),
    )
    return { fermenter, brews, layout }
  }),
)

const gridRows = computed<GridRow[]>(() =>
  rowsInfo.value.map((r) => ({
    id: r.fermenter.id,
    lanes: r.layout.laneCount,
    retired: !!r.fermenter.retiredAt,
    label: r.fermenter.name,
  })),
)

/** For each overlapping brew, what it overlaps, in words (UI Design, section 4.1). */
const overlapNotes = computed(() => {
  const notes = new Map<string, string>()
  const all = new Map(store.brews.map((b) => [b.id, b]))
  for (const group of store.calendar?.overlaps ?? []) {
    const fermenter = store.fermenters.find((f) => f.id === group.fermenterId)?.name ?? 'this fermenter'
    const span = group.fromWeek === group.toWeek
      ? weekNumberLabel(group.fromWeek)
      : `${weekNumberLabel(group.fromWeek)}–${weekNumberLabel(group.toWeek)}`
    for (const id of group.brewIds) {
      const others = group.brewIds.filter((x) => x !== id).map((x) => all.get(x)?.name ?? 'another brew')
      notes.set(id, `Overlaps ${others.join(', ')} in ${fermenter} (${span})`)
    }
  }
  return notes
})

function ghostFor(rowIndex: number) {
  const p = dragPreview.value
  if (p && p.row === rowIndex) {
    const info = rowsInfo.value[rowIndex]
    const source = p.brewId ? [...store.brews, ...store.unscheduled].find((b) => b.id === p.brewId) ?? null : null
    const blocked = !!info.fermenter.retiredAt
    const note = blocked ? null : ghostOverlap(info.fermenter.id, p, p.brewId)
    return { start: p.start, duration: p.duration, blocked, note, brew: source, kind: 'drag' as const }
  }
  // A brew being created in the editor with a slot shows where it will go.
  const d = draft.value
  if (editor.value && editor.value.brewId === null && d?.fermenterId && d.startWeek && d.durationWeeks) {
    const index = rowsInfo.value.findIndex((r) => r.fermenter.id === d.fermenterId)
    if (index === rowIndex) {
      return {
        start: indexOfWeek(store.range, d.startWeek), duration: d.durationWeeks, blocked: false,
        note: ghostOverlap(d.fermenterId, { start: indexOfWeek(store.range, d.startWeek), duration: d.durationWeeks }, null),
        brew: { id: 'new', name: d.name, style: d.style || null, colour: d.colour, isDone: false }, kind: 'new' as const,
      }
    }
  }
  return null
}

/** If the ghost would overlap another brew it takes the amber outline straight away (UI Design, section 5.2). */
function ghostOverlap(fermenterId: string, p: { start: number; duration: number }, ignoreId: string | null): string | null {
  const clash = store.brews.find((b) => {
    if (b.id === ignoreId || b.fermenterId !== fermenterId || !b.startWeek) return false
    const start = indexOfWeek(store.range, b.startWeek)
    return start < p.start + p.duration && p.start < start + b.durationWeeks!
  })
  return clash ? `Would overlap ${clash.name}` : null
}

const fermenterNameOf = (brew: Brew) => store.fermenters.find((f) => f.id === brew.fermenterId)?.name ?? ''

// ---- Dragging --------------------------------------------------------------------------------------------------

let dragBrew: Brew | null = null
let onSelectAction: (() => void) | null = null
let scrollTimer: ReturnType<typeof setInterval> | null = null

function overTray(x: number, y: number): boolean {
  const box = (tray.value?.$el as HTMLElement | undefined)?.getBoundingClientRect?.()
  return !!box && x >= box.left && x < box.right && y >= box.top && y < box.bottom
}

const controller = new DragController({
  cellAt(x, y) {
    const g = grid.value?.getGeometry()
    if (!g) return null
    // Beside the grid, the tray is close enough to count as the last week: letting go over it must not schedule anything.
    if (overTray(x, y)) return { week: 0, row: null }
    const outsideSideways = x < g.left - 80 || x > g.left + g.columnWidth * g.weekCount + 80
    return { week: clampedWeekIndexAt(x, g), row: outsideSideways ? null : rowIndexAt(y, g) }
  },
  onLift: () => navigator.vibrate?.(15),
  onPreview: (p) => {
    dragPreview.value = { ...p, brewId: dragBrew?.id ?? null }
  },
  onCommit: (result, mode) => void commitDrag(result, mode),
  onSelect: () => onSelectAction?.(),
  onCancel: () => {
    dragPreview.value = null
  },
})

function pointerKind(event: PointerEvent): PointerKind {
  return event.pointerType === 'touch' || event.pointerType === 'pen' ? event.pointerType : 'mouse'
}

function begin(event: PointerEvent, brew: Brew | null, mode: DragMode, origin: DragOrigin, onSelect: () => void) {
  lastPointer.value = pointerKind(event)
  dragBrew = brew
  onSelectAction = onSelect
  controller.pointerDown({ pointer: pointerKind(event), x: event.clientX, y: event.clientY, mode, origin })
  window.addEventListener('pointermove', onPointerMove)
  window.addEventListener('pointerup', onPointerUp)
  window.addEventListener('pointercancel', onPointerCancel)
  window.addEventListener('keydown', onDragKey)
  window.addEventListener('touchmove', onTouchMove, { passive: false })
}

function end() {
  window.removeEventListener('pointermove', onPointerMove)
  window.removeEventListener('pointerup', onPointerUp)
  window.removeEventListener('pointercancel', onPointerCancel)
  window.removeEventListener('keydown', onDragKey)
  window.removeEventListener('touchmove', onTouchMove)
  stopAutoScroll()
  dragPreview.value = null
  dragBrew = null
}

function onPointerMove(event: PointerEvent) {
  controller.pointerMove(event.clientX, event.clientY)
  if (controller.state === 'dragging') autoScroll(event.clientX, event.clientY)
}

function onPointerUp(event: PointerEvent) {
  controller.pointerUp(event.clientX, event.clientY)
  end()
}

function onPointerCancel() {
  controller.pointerCancel()
  end()
}

function onDragKey(event: KeyboardEvent) {
  if (event.key === 'Escape') {
    controller.cancel()
    end()
  }
}

/** Once a block is lifted, the finger moves it instead of scrolling the page. */
function onTouchMove(event: TouchEvent) {
  if (controller.state === 'lifted' || controller.state === 'dragging') event.preventDefault()
}

/** Near an edge the grid (and the page) scroll by themselves, so far-away weeks can be reached without dropping. */
function autoScroll(x: number, y: number) {
  stopAutoScroll()
  // A drag that starts in the tray is past the grid's edge before it has gone anywhere.
  if (overTray(x, y)) return
  const scroller = grid.value?.scroller
  const edge = 48
  let dx = 0
  let dy = 0
  const rect = scroller?.getBoundingClientRect()
  if (rect) {
    if (x < rect.left + edge) dx = -16
    else if (x > rect.right - edge) dx = 16
  }
  if (y < edge) dy = -16
  else if (y > window.innerHeight - edge) dy = 16
  if (dx === 0 && dy === 0) return
  scrollTimer = setInterval(() => {
    // Plain scroll offsets work in every browser (and in the test environment, which has no scrollBy).
    if (dx && scroller) scroller.scrollLeft += dx
    if (dy && document.scrollingElement) document.scrollingElement.scrollTop += dy
  }, 16)
}

function stopAutoScroll() {
  if (scrollTimer) clearInterval(scrollTimer)
  scrollTimer = null
}

function pressBlock(brew: Brew, mode: DragMode, event: PointerEvent) {
  const row = rowsInfo.value.findIndex((r) => r.fermenter.id === brew.fermenterId)
  if (row < 0) return
  if (event.pointerType === 'mouse') event.preventDefault()   // no text selection while dragging
  const origin = { row, start: indexOfWeek(store.range, brew.startWeek!), duration: brew.durationWeeks! }
  begin(event, brew, mode, origin, () => {
    store.select(brew.id)
    // On a touch screen the tap shows the action bar instead of opening the editor (UI Design, section 7.2).
    if (pointerKind(event) !== 'touch') openEditor(brew.id)
  })
}

function pressTray(brew: Brew, event: PointerEvent) {
  if (event.pointerType === 'mouse') event.preventDefault()
  begin(event, brew, 'place', { row: 0, start: 0, duration: defaultDuration.value }, () => {
    store.select(brew.id)
    openEditor(brew.id)
  })
}

function pressCell(event: PointerEvent, rowIndex: number) {
  const info = rowsInfo.value[rowIndex]
  const g = grid.value?.getGeometry()
  if (!info || info.fermenter.retiredAt || !g) return
  const week = clampedWeekIndexAt(event.clientX, g)
  store.select(null)
  begin(event, null, 'create', { row: rowIndex, start: week, duration: 1 }, () => {
    openEditor(null, { fermenterId: info.fermenter.id, startWeek: weekAtIndex(store.range, week), durationWeeks: defaultDuration.value })
  })
}

async function commitDrag(result: Preview, mode: DragMode) {
  const info = rowsInfo.value[result.row]
  const brew = dragBrew
  end()
  if (!info) return
  if (info.fermenter.retiredAt) {
    store.pushToast({ kind: 'info', text: `${info.fermenter.name} is retired and cannot take brews.` })
    return
  }
  const startWeek = weekAtIndex(store.range, result.start)
  if (mode === 'create') {
    openEditor(null, { fermenterId: info.fermenter.id, startWeek, durationWeeks: result.duration })
  } else if (brew && (mode === 'move' || mode === 'place')) {
    await announce(brew, await store.moveBrew(brew, info.fermenter.id, startWeek), 'moved')
  } else if (brew) {
    await announce(brew, await store.resizeBrew(brew, startWeek, result.duration), 'resized')
  }
}

async function announce(brew: Brew, result: Awaited<ReturnType<typeof store.moveBrew>>, verb: string) {
  if (!result) return
  const b = result.data
  const where = store.fermenters.find((f) => f.id === b.fermenterId)?.name ?? ''
  const last = addWeeks(b.startWeek!, b.durationWeeks! - 1)
  const warnings = result.warnings.map((w) => ` Warning: ${w.message}`).join('')
  announcement.value = `${brew.name} ${verb} to ${where}, weeks ${weekNumberLabel(b.startWeek!).slice(1)} to ${weekNumberLabel(last).slice(1)}.${warnings}`
}

// ---- Keyboard on a focused block (UI Design, section 11) --------------------------------------------------------

async function refocus(id: string) {
  await nextTick()
  document.querySelector<HTMLElement>(`[data-brew-id="${id}"]`)?.focus()
}

async function onBlockKey(brew: Brew, event: KeyboardEvent) {
  if (event.target !== event.currentTarget) return   // keys typed inside the block's menu are not ours
  const key = event.key
  if (key === 'Enter') {
    event.preventDefault()
    openEditor(brew.id)
  } else if (key === 'Delete' || key === 'Backspace') {
    event.preventDefault()
    await store.deleteBrew(brew)
  } else if ((key === 'ArrowLeft' || key === 'ArrowRight') && event.shiftKey) {
    event.preventDefault()
    const duration = brew.durationWeeks! + (key === 'ArrowRight' ? 1 : -1)
    if (duration >= 1) await announce(brew, await store.resizeBrew(brew, brew.startWeek!, duration), 'resized')
    await refocus(brew.id)
  } else if (key === 'ArrowLeft' || key === 'ArrowRight') {
    event.preventDefault()
    await announce(brew, await store.moveBrew(brew, brew.fermenterId!, addWeeks(brew.startWeek!, key === 'ArrowRight' ? 1 : -1)), 'moved')
    await refocus(brew.id)
  } else if (key === 'ArrowUp' || key === 'ArrowDown') {
    event.preventDefault()
    await shiftFermenter(brew, key === 'ArrowDown' ? 1 : -1)
    await refocus(brew.id)
  }
}

async function shiftFermenter(brew: Brew, direction: -1 | 1) {
  const active = store.activeFermenters
  const index = active.findIndex((f) => f.id === brew.fermenterId)
  const target = active[index + direction]
  if (index < 0 || !target) return
  await announce(brew, await store.moveBrew(brew, target.id, brew.startWeek!), 'moved')
}

/** The ids of the active fermenters with one swapped with its neighbour, for the row menu's Move up and Move down. */
function reordered(id: string, direction: -1 | 1): string[] {
  const ids = store.activeFermenters.map((f) => f.id)
  const index = ids.indexOf(id)
  const target = index + direction
  if (index < 0 || target < 0 || target >= ids.length) return ids
  ;[ids[index], ids[target]] = [ids[target], ids[index]]
  return ids
}

function canShift(brew: Brew, direction: -1 | 1): boolean {
  const active = store.activeFermenters
  const index = active.findIndex((f) => f.id === brew.fermenterId)
  return index >= 0 && !!active[index + direction]
}

// ---- Editor ----------------------------------------------------------------------------------------------------

function openEditor(brewId: string | null, prefill?: NonNullable<typeof editor.value>['prefill']) {
  draft.value = null
  editor.value = { brewId, key: ++editorKey, prefill }
}

function closeEditor() {
  editor.value = null
  draft.value = null
}

async function saveEditor(fields: Parameters<typeof store.createBrew>[0] & { colour: string }) {
  const brew = editingBrew.value
  const result = brew ? await store.updateBrew(brew, fields) : await store.createBrew(fields)
  if (result) closeEditor()   // on a failure the editor stays open, so nothing typed is lost
}

async function deleteFromEditor() {
  const brew = editingBrew.value
  if (!brew) return
  closeEditor()
  await store.deleteBrew(brew)
}

async function duplicateFromEditor() {
  const brew = editingBrew.value
  if (!brew) return
  closeEditor()
  await store.duplicateBrew(brew)
}

const suggestedColour = computed(() => nextPaletteColour([...store.brews, ...store.unscheduled].map((b) => b.colour)))

// ---- Toolbar, shortcuts and loading ---------------------------------------------------------------------------

function scrollToFirstOverlap() {
  const id = store.calendar?.overlaps[0]?.brewIds[0]
  if (id) document.querySelector(`[data-brew-id="${id}"]`)?.scrollIntoView({ block: 'center', inline: 'center', behavior: 'smooth' })
}

function onShortcut(event: KeyboardEvent) {
  if (!(event.ctrlKey || event.metaKey) || event.altKey) return
  const target = event.target as HTMLElement | null
  // In a text field, undo belongs to the text.
  if (target && (target.isContentEditable || ['INPUT', 'TEXTAREA', 'SELECT'].includes(target.tagName))) return
  const key = event.key.toLowerCase()
  if (key === 'z' && !event.shiftKey) {
    event.preventDefault()
    void store.undo()
  } else if ((key === 'z' && event.shiftKey) || key === 'y') {
    event.preventDefault()
    void store.redo()
  }
}

function openManager(add = false) {
  managerAdd.value = add
  managerOpen.value = true
}

async function closeManager() {
  managerOpen.value = false
  await store.load()
}

const noFermenters = computed(() => !!store.calendar && store.fermenters.length === 0)
const noBrewsInRange = computed(() => !!store.calendar && store.fermenters.length > 0 && store.brews.length === 0)
const skeleton = computed(() => !store.calendar && store.loading)
const barBrew = computed(() => (lastPointer.value === 'touch' && !editor.value ? store.selectedBrew : null))

async function barMove(weeks: number) {
  const b = barBrew.value
  if (b?.fermenterId && b.startWeek) await announce(b, await store.moveBrew(b, b.fermenterId, addWeeks(b.startWeek, weeks)), 'moved')
}

async function barResize(delta: number) {
  const b = barBrew.value
  if (!b?.startWeek || !b.durationWeeks || b.durationWeeks + delta < 1) return
  await announce(b, await store.resizeBrew(b, b.startWeek, b.durationWeeks + delta), 'resized')
}

async function barShift(direction: -1 | 1) {
  const b = barBrew.value
  if (b) await shiftFermenter(b, direction)
}

async function barDelete() {
  const b = barBrew.value
  if (b) await store.deleteBrew(b)
}

const route = useRoute()
const router = useRouter()

onMounted(async () => {
  window.addEventListener('keydown', onShortcut)
  if (!settings.settings) {
    try {
      await settings.load()
    } catch {
      // The defaults are used until the connection returns.
    }
  }
  store.initialise()
  await store.load()
  // The home screen's "Plan a brew" lands here. The query is cleared so a refresh or going back does not open it again.
  if (route.query.action === 'new') {
    openEditor(null)
    await router.replace({ query: {} })
  }
})

onUnmounted(() => {
  window.removeEventListener('keydown', onShortcut)
  end()
})
</script>

<template>
  <section class="calendar-page" :class="{ 'has-bar': !!barBrew }" aria-label="Brew calendar">
    <PageHeader title="Brew calendar" subtitle="What is in each fermenter, week by week">
      <template #actions>
        <button type="button" @click="openManager(false)">Fermenters…</button>
        <button type="button" class="primary" @click="openEditor(null)">＋ New brew</button>
      </template>
    </PageHeader>

    <div class="toolbar toolbar-card">
      <RangeSwitcher
        :kind="store.kind"
        :label="rangeLabel(store.range)"
        @update:kind="store.setRange($event)"
        @previous="store.shift(-1)"
        @next="store.shift(1)"
        @today="store.goToToday()"
      />
      <button type="button" :aria-pressed="trayOpen" @click="trayOpen = !trayOpen">Unscheduled ({{ store.unscheduled.length }})</button>
      <button v-if="store.overlapCount > 0" type="button" class="overlap-count" @click="scrollToFirstOverlap">
        ⚠ {{ store.overlapCount }} overlap{{ store.overlapCount === 1 ? '' : 's' }}
      </button>
      <label v-if="deadlineMarkers.length > 0 || !showDeadlines" class="layer-toggle">
        <input type="checkbox" :checked="showDeadlines" @change="setShowDeadlines(($event.target as HTMLInputElement).checked)" />
        Deadlines
      </label>
      <UndoBar class="undo" :can-undo="store.canUndo" :can-redo="store.canRedo" @undo="store.undo()" @redo="store.redo()" @history="historyOpen = true" />
    </div>

    <div v-if="store.loadError" class="banner" role="alert">
      <span>{{ store.loadError }}</span>
      <button type="button" @click="store.load()">Retry</button>
    </div>

    <div class="body">
      <UnscheduledTray
        ref="tray"
        :open="trayOpen"
        class="tray-slot"
        :brews="store.unscheduled"
        @update:open="trayOpen = $event"
        @press="pressTray"
        @edit="(b) => openEditor(b.id)"
      />

      <div class="grid-column">
        <div v-if="skeleton" class="skeleton" aria-busy="true" aria-label="Loading the calendar">
          <div v-for="n in 3" :key="n" class="skeleton-row" />
        </div>

        <div v-else-if="noFermenters" class="empty card">
          <h2>No fermenters yet</h2>
          <p class="muted">Add a fermenter first, then plan brews on it.</p>
          <button type="button" class="primary" @click="openManager(true)">Add your first fermenter</button>
        </div>

        <template v-else-if="store.calendar">
          <WeekGrid
            ref="grid"
            :weeks="store.calendar.weeks"
            :rows="gridRows"
            :min-column-width="minWidth"
            corner-label="Fermenter"
            @cell-press="pressCell"
          >
            <template #row-header="{ row, index }">
              <FermenterRowHeader
                :fermenter="rowsInfo[index].fermenter"
                :can-move-up="index > 0 && !rowsInfo[index].fermenter.retiredAt"
                :can-move-down="index < store.activeFermenters.length - 1 && !rowsInfo[index].fermenter.retiredAt"
                @edit="openManager(false)"
                @retire="openManager(false)"
                @restore="store.restoreFermenter(rowsInfo[index].fermenter)"
                @up="store.reorderFermenters(reordered(row.id, -1))"
                @down="store.reorderFermenters(reordered(row.id, 1))"
              />
            </template>
            <template #row-content="{ index }">
              <BrewLayer
                :range="store.range"
                :kind="store.kind"
                :fermenter-name="rowsInfo[index].fermenter.name"
                :brews="rowsInfo[index].brews"
                :layout="rowsInfo[index].layout"
                :selected-id="store.selectedId"
                :dragging-id="dragPreview?.brewId ?? null"
                :overlap-notes="overlapNotes"
                :ghost="ghostFor(index)"
                @press="pressBlock"
                @open="(b) => openEditor(b.id)"
                @key="onBlockKey"
                @duplicate="store.duplicateBrew($event)"
                @unschedule="store.unscheduleBrew($event)"
                @delete="store.deleteBrew($event)"
                @view-batch="(b) => b.bfBatchId && (viewing = { kind: 'batch', id: b.bfBatchId })"
                @view-recipe="(b) => b.bfRecipeId && (viewing = { kind: 'recipe', id: b.bfRecipeId })"
              />
            </template>
            <template v-if="showDeadlines && deadlineMarkers.length > 0" #deadlines>
              <DeadlineLayer :markers="deadlineMarkers" :weeks="store.calendar.weeks" />
            </template>
            <template #footer>
              <div class="add-row">
                <button type="button" @click="openManager(true)">＋ Add fermenter</button>
              </div>
            </template>
          </WeekGrid>
          <p v-if="noBrewsInRange" class="muted hint">Click a week or drag to plan a brew.</p>
        </template>
      </div>
    </div>

    <p class="sr-only" role="status" aria-live="polite" data-testid="announcement">{{ announcement }}</p>

    <BrewEditorPanel
      v-if="editor"
      :key="editor.key"
      :brew="editingBrew"
      :prefill="editor.prefill"
      :fermenters="store.activeFermenters"
      :all-brews="store.brews"
      :default-duration="defaultDuration"
      :current-week="store.currentWeek ?? mondayOf(store.anchor)"
      :suggested-colour="suggestedColour"
      @save="saveEditor"
      @close="closeEditor"
      @cancel-changes="closeEditor"
      @delete="deleteFromEditor"
      @duplicate="duplicateFromEditor"
      @draft="draft = $event"
    />

    <BlockActionBar
      v-if="barBrew"
      :brew="barBrew"
      :fermenter-name="fermenterNameOf(barBrew)"
      :can-up="canShift(barBrew, -1)"
      :can-down="canShift(barBrew, 1)"
      @earlier="barMove(-1)"
      @later="barMove(1)"
      @up="barShift(-1)"
      @down="barShift(1)"
      @shorter="barResize(-1)"
      @longer="barResize(1)"
      @edit="openEditor(barBrew.id)"
      @delete="barDelete"
      @close="store.select(null)"
    />

    <LinkedInfoPanel v-if="viewing" :key="`${viewing.kind}:${viewing.id}`" :kind="viewing.kind" :id="viewing.id" @close="viewing = null" />
    <HistoryDrawer v-if="historyOpen" @close="historyOpen = false" />
    <FermenterManager v-if="managerOpen" :start-adding="managerAdd" @close="closeManager" />
    <ToastHost />
  </section>
</template>

<style scoped>
.layer-toggle {
  display: flex;
  align-items: center;
  gap: 0.35rem;
}
.calendar-page {
  display: flex;
  flex-direction: column;
  gap: 0.75rem;
  /* Fills the screen, so the grid does not stop short of the bottom however many lines the toolbar needs. */
  min-height: calc(100vh - 2rem - var(--nav-bottom));
  min-height: calc(100dvh - 2rem - var(--nav-bottom));
}
/* Room under the grid for the action bar, so the last fermenter rows can still be scrolled clear of it. */
.calendar-page.has-bar {
  padding-bottom: 9rem;
}
.undo {
  margin-left: auto;
}
.overlap-count {
  color: var(--warn);
  border-color: var(--warn-line);
  background: var(--warn-bg);
}
.body {
  flex: 1;
  display: flex;
  flex-direction: column;
  gap: 0.75rem;
}
.grid-column {
  flex: 1;
  min-width: 0;
  display: flex;
  flex-direction: column;
  gap: 0.75rem;
}
/* The grid comes first in reading order only where it is beside the tray; above it on a narrow screen the tray leads. */
@media (min-width: 90rem) {
  .body {
    flex-direction: row;
    align-items: flex-start;
  }
  .grid-column {
    align-self: stretch;
  }
  .tray-slot {
    order: 1;
    flex: none;
    width: 14rem;
  }
}
.banner {
  display: flex;
  align-items: center;
  gap: 0.75rem;
  padding: 0.6rem 0.9rem;
  border: 1px solid var(--danger);
  color: var(--danger);
  border-radius: 0.6rem;
  background: var(--surface);
}
.skeleton {
  display: grid;
  gap: 0.5rem;
}
.skeleton-row {
  height: 3.25rem;
  border-radius: 0.6rem;
  background: var(--surface-2);
}
.empty {
  display: grid;
  gap: 0.5rem;
  justify-items: start;
}
.empty h2 {
  margin: 0;
}
.hint {
  margin: 0;
}
.add-row {
  padding: 0.5rem 0.75rem;
  border-top: 1px solid var(--line);
  position: sticky;
  left: 0;
}
.sr-only {
  position: absolute;
  width: 1px;
  height: 1px;
  overflow: hidden;
  clip: rect(0 0 0 0);
  white-space: nowrap;
}
</style>
