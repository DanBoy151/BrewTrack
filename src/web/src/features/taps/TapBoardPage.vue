<script setup lang="ts">
import { vFocusFirst } from '../../shared/ui/focusFirst'
import { computed, onMounted, onUnmounted, ref } from 'vue'
import SessionHistory from '../../shared/ui/SessionHistory.vue'
import SessionToasts from '../../shared/ui/SessionToasts.vue'
import UnitDisplay from '../../shared/ui/UnitDisplay.vue'
import { brewsApi, type Brew } from '../brews/brewsApi'
import UndoBar from '../brews/UndoBar.vue'
import { KegDragController, type DragState, type PointerKind } from './kegDrag'
import KegPicker from './KegPicker.vue'
import TapAdmin from './TapAdmin.vue'
import TapCard from './TapCard.vue'
import { tapsApi, type AssignmentHistory, type BoardTap } from './tapsApi'
import { useTapStore, type AvailableFill } from './tapStore'

/**
 * The tap board (UI Design, keg and tap screens): every tap with what is pouring and what is queued next. A keg is put on a
 * tap by dragging its chip onto the tap, or with "Put keg on…" on the tap, which needs no dragging. A tap that already has a
 * keg, or a keg that is on another tap, is asked about first (K9). Everything is one undoable command.
 */
const store = useTapStore()

const brews = ref<Brew[]>([])
const adminOpen = ref(false)
const adminAdd = ref(false)
const historyOpen = ref(false)
const picker = ref<{ tap: BoardTap } | null>(null)
const tapHistory = ref<{ tap: BoardTap; rows: AssignmentHistory[] | null; failed: boolean } | null>(null)
const confirm = ref<{ tap: BoardTap; chosen: AvailableFill; replaces: string | null; movesFrom: string | null } | null>(null)
const drag = ref<DragState>({ phase: 'idle', fillId: null, overTapId: null, x: 0, y: 0 })

const groups = computed(() => [
  { key: 'ready', title: 'Ready', items: store.ready, empty: 'No kegs have beer in them. Record a fill on the Kegs page.' },
  { key: 'planned', title: 'Planned', items: store.planned, empty: 'No planned beer.' },
])

const draggedFill = computed(() => store.available.find((a) => a.fill.id === drag.value.fillId) ?? null)

// ---- Putting a keg on a tap -----------------------------------------------------------------------------------

/** What putting this keg on this tap would replace or move, in words. */
function consequences(tap: BoardTap, chosen: AvailableFill) {
  const here = tap.current && tap.current.kegFill.id !== chosen.fill.id ? tap.current : null
  return {
    replaces: here ? `${here.beer.name} (${here.kegFill.kegName})` : null,
    movesFrom: chosen.onTap && chosen.onTap.id !== tap.tap.id ? chosen.onTap.name : null,
    alreadyHere: tap.current?.kegFill.id === chosen.fill.id,
  }
}

async function requestAssign(tap: BoardTap, chosen: AvailableFill) {
  const c = consequences(tap, chosen)
  if (c.alreadyHere) {
    store.pushToast({ kind: 'info', text: `${chosen.kegName} is already on ${tap.tap.name}.` })
    return
  }
  if (c.replaces || c.movesFrom) {
    confirm.value = { tap, chosen, replaces: c.replaces, movesFrom: c.movesFrom }
    return
  }
  await runAssign(tap, chosen, false)
}

async function runAssign(tap: BoardTap, chosen: AvailableFill, moveFromTap: boolean) {
  confirm.value = null
  const result = await store.assign(tap.tap.id, chosen.fill.id, { moveFromTap })
  if (result?.data.consumedQueueItemId) {
    store.pushToast({ kind: 'info', text: `${chosen.fill.beer} was next in the queue for ${tap.tap.name}, so it has left the queue.`, undoCommandId: result.commandId })
  }
}

async function choose(chosen: AvailableFill) {
  const target = picker.value?.tap
  picker.value = null
  if (target) await requestAssign(target, chosen)
}

// ---- Dragging a keg onto a tap --------------------------------------------------------------------------------

/** What is under the pointer, as "tapId|zone": the part of a tap card that puts a keg on ('pour') or queues it ('queue'). */
function tapAt(x: number, y: number): string | null {
  if (typeof document.elementsFromPoint !== 'function') return null
  for (const el of document.elementsFromPoint(x, y)) {
    const card = (el as HTMLElement).closest?.('[data-tap-drop]')
    const id = card?.getAttribute('data-tap-drop')
    if (id) {
      const zone = (el as HTMLElement).closest?.('[data-tap-zone]')?.getAttribute('data-tap-zone')
      return `${id}|${zone === 'queue' ? 'queue' : 'pour'}`
    }
  }
  return null
}

function splitTarget(target: string | null): { tapId: string | null; zone: 'pour' | 'queue' } {
  if (!target) return { tapId: null, zone: 'pour' }
  const [tapId, zone] = target.split('|')
  return { tapId, zone: zone === 'queue' ? 'queue' : 'pour' }
}

const over = computed(() => splitTarget(drag.value.overTapId))

async function requestQueue(tap: BoardTap, chosen: AvailableFill) {
  if (!chosen.fill.brewId) {
    store.pushToast({ kind: 'error', text: `${chosen.fill.beer} is not linked to a brew, so it cannot be queued.` })
    return
  }
  if (tap.queue.some((q) => q.kegFillId === chosen.fill.id)) {
    store.pushToast({ kind: 'info', text: `${chosen.fill.beer} is already queued for ${tap.tap.name}.` })
    return
  }
  await store.queueFill(tap.tap.id, chosen.fill)
}

/** A drop on a tap's pouring area puts a ready keg on it; a drop on its queue queues any keg. Planned beer can only be queued. */
async function requestDrop(tap: BoardTap, chosen: AvailableFill, zone: 'pour' | 'queue') {
  if (zone === 'queue') return requestQueue(tap, chosen)
  if (chosen.fill.status !== 'filled') {
    store.pushToast({ kind: 'info', text: `${chosen.fill.beer} is only planned. Drop it on the queue instead.` })
    return
  }
  return requestAssign(tap, chosen)
}

const controller = new KegDragController({
  hitTest: tapAt,
  onChange: (state) => (drag.value = state),
  onDrop: (fillId, target) => {
    const { tapId, zone } = splitTarget(target)
    const tap = store.allTaps.find((t) => t.tap.id === tapId)
    const chosen = store.available.find((a) => a.fill.id === fillId)
    if (tap && chosen) void requestDrop(tap, chosen, zone)
  },
})

function kindOf(event: PointerEvent): PointerKind {
  return event.pointerType === 'touch' ? 'touch' : event.pointerType === 'pen' ? 'pen' : 'mouse'
}

function onMove(event: PointerEvent) {
  controller.pointerMove(event.clientX, event.clientY)
  if (controller.dragging) event.preventDefault()
}

function stop() {
  window.removeEventListener('pointermove', onMove)
  window.removeEventListener('pointerup', onUp)
  window.removeEventListener('pointercancel', onCancel)
  window.removeEventListener('keydown', onEscape)
}

function onUp(event: PointerEvent) {
  controller.pointerUp(event.clientX, event.clientY)
  stop()
}

function onCancel() {
  controller.cancel()
  stop()
}

function onEscape(event: KeyboardEvent) {
  if (event.key === 'Escape' && controller.dragging) {
    controller.cancel()
    stop()
  }
}

function startDrag(event: PointerEvent, chosen: AvailableFill) {
  if (event.button !== 0 && event.pointerType === 'mouse') return
  controller.pointerDown(chosen.fill.id, event.clientX, event.clientY, kindOf(event))
  window.addEventListener('pointermove', onMove)
  window.addEventListener('pointerup', onUp)
  window.addEventListener('pointercancel', onCancel)
  window.addEventListener('keydown', onEscape)
}

function hintFor(tap: BoardTap): string | null {
  const chosen = draggedFill.value
  if (!chosen || over.value.tapId !== tap.tap.id) return null
  if (over.value.zone === 'queue') return `Queue ${chosen.fill.beer} for ${tap.tap.name}`
  if (chosen.fill.status !== 'filled') return `${chosen.fill.beer} is only planned: drop it on the queue`
  const c = consequences(tap, chosen)
  if (c.alreadyHere) return `${chosen.kegName} is already here`
  if (c.replaces) return `Replace ${c.replaces} with ${chosen.fill.beer}`
  return `Put ${chosen.kegName} (${chosen.fill.beer}) on ${tap.tap.name}`
}

// ---- Queue and history ----------------------------------------------------------------------------------------

async function openHistory(tap: BoardTap) {
  tapHistory.value = { tap, rows: null, failed: false }
  try {
    tapHistory.value = { tap, rows: await tapsApi.history(tap.tap.id), failed: false }
  } catch {
    tapHistory.value = { tap, rows: null, failed: true }
  }
}

function day(at: string | null | undefined): string {
  return at ? new Date(at).toLocaleDateString('en-GB', { day: 'numeric', month: 'short', year: 'numeric' }).replace(',', '') : 'now'
}

function itemOf(tap: BoardTap, itemId: string) {
  return tap.queue.find((q) => q.id === itemId)
}

function removeFromQueue(tap: BoardTap, itemId: string) {
  const item = itemOf(tap, itemId)
  if (item) void store.removeFromQueue(item)
}

function openAdmin(add = false) {
  adminAdd.value = add
  adminOpen.value = true
}

async function closeAdmin() {
  adminOpen.value = false
  await store.load()
}

function onKey(event: KeyboardEvent) {
  const target = event.target as HTMLElement | null
  if (target && ['INPUT', 'TEXTAREA', 'SELECT'].includes(target.tagName)) return
  if (!(event.ctrlKey || event.metaKey) || event.key.toLowerCase() !== 'z') return
  event.preventDefault()
  if (event.shiftKey) void store.redo()
  else void store.undo()
}

onMounted(async () => {
  window.addEventListener('keydown', onKey)
  await store.load()
  try {
    brews.value = await brewsApi.brews()
  } catch {
    // Without the list nothing can be queued, which the card shows as an empty choice.
  }
})
onUnmounted(() => {
  window.removeEventListener('keydown', onKey)
  stop()
})
</script>

<template>
  <section class="page taps">
    <header class="toolbar">
      <h1>Taps</h1>
      <span class="spacer" />
      <button type="button" @click="openAdmin()">Manage taps…</button>
      <UndoBar :can-undo="store.canUndo" :can-redo="store.canRedo" @undo="store.undo()" @redo="store.redo()" @history="historyOpen = true" />
    </header>

    <p v-if="store.loadError" class="field-error" role="alert">
      {{ store.loadError }} <button type="button" @click="store.load()">Retry</button>
    </p>
    <p v-else-if="!store.board" class="muted">Loading…</p>

    <div v-else-if="store.tapCount === 0" class="empty card">
      <h2>No taps yet</h2>
      <p class="muted">Add a location, such as Kitchen, then the taps in it. You can put kegs on them and queue what comes next.</p>
      <button type="button" class="primary" @click="openAdmin(true)">＋ Add tap</button>
    </div>

    <div v-else class="layout">
      <div class="locations">
        <section v-for="location in store.locations" :key="location.id" class="location" :aria-label="location.name">
          <h2>
            <span v-if="location.colour" class="dot" :style="{ background: location.colour }" aria-hidden="true" />{{ location.name }}<span v-if="location.retiredAt" class="muted"> (retired)</span>
          </h2>
          <div class="cards">
            <TapCard
              v-for="tap in location.taps"
              :key="tap.tap.id"
              :tap="tap"
              :brews="brews"
              :colour="location.colour"
              :drop-active="drag.phase === 'dragging' && over.tapId === tap.tap.id"
              :drop-zone="over.zone"
              :drop-hint="hintFor(tap)"
              @put="picker = { tap }"
              @clear="store.clear(tap.tap.id)"
              @history="openHistory(tap)"
              @add-to-queue="(brewId, date) => store.addToQueue(tap.tap.id, brewId, date)"
              @remove-from-queue="(id) => removeFromQueue(tap, id)"
              @move-in-queue="(id, direction) => store.moveQueueItem(tap, id, direction)"
            />
            <p v-if="location.taps.length === 0" class="muted">No taps here.</p>
          </div>
        </section>
      </div>

      <aside class="kegs card" aria-label="Kegs to pour">
        <h2>Kegs</h2>
        <p class="muted">Drag a keg onto a tap to pour it, or onto a tap's queue. Planned beer can only be queued.</p>
        <details v-for="group in groups" :key="group.key" class="group" open>
          <summary>{{ group.title }} <span class="muted">({{ group.items.length }})</span></summary>
          <ul v-if="group.items.length" class="chips">
          <li v-for="a in group.items" :key="a.fill.id">
            <button
              type="button"
              class="chip"
              :class="{ lifted: drag.phase === 'dragging' && drag.fillId === a.fill.id, 'on-tap': !!a.onTap }"
              :aria-label="`${a.fill.beer}, ${a.kegName}${a.onTap ? `, on ${a.onTap.name}` : ''}`"
              @pointerdown="startDrag($event, a)"
            >
              <span class="swatch" :style="{ background: a.fill.colour ?? 'var(--line-strong)' }" aria-hidden="true" />
              <span class="beer">{{ a.fill.beer }}</span>
              <span class="muted">{{ a.kegName }} · <UnitDisplay kind="volume" :value="a.fill.volumeL" /><template v-if="a.onTap"> · on {{ a.onTap.name }}</template></span>
            </button>
          </li>
          </ul>
          <p v-else class="muted">{{ group.empty }}</p>
        </details>
      </aside>
    </div>

    <div v-if="drag.phase === 'dragging' && draggedFill" class="ghost" :style="{ left: `${drag.x + 12}px`, top: `${drag.y + 12}px` }" aria-hidden="true">
      {{ draggedFill.fill.beer }} · {{ draggedFill.kegName }}
    </div>

    <KegPicker v-if="picker" :tap-name="picker.tap.tap.name" :available="store.ready" @choose="choose" @close="picker = null" />

    <div v-if="confirm" class="backdrop" @click.self="confirm = null">
      <div v-focus-first class="modal" role="alertdialog" aria-modal="true" aria-label="Confirm putting a keg on a tap" @keydown.esc.stop="confirm = null">
        <h2>Put {{ confirm.chosen.kegName }} on {{ confirm.tap.tap.name }}?</h2>
        <p v-if="confirm.replaces">{{ confirm.tap.tap.name }} has <strong>{{ confirm.replaces }}</strong> on it. It comes off.</p>
        <p v-if="confirm.movesFrom">{{ confirm.chosen.kegName }} is on <strong>{{ confirm.movesFrom }}</strong>. It moves from there.</p>
        <div class="row">
          <button type="button" @click="confirm = null">Cancel</button>
          <button type="button" class="primary" @click="runAssign(confirm.tap, confirm.chosen, !!confirm.movesFrom)">{{ confirm.replaces ? 'Replace' : 'Move' }}</button>
        </div>
      </div>
    </div>

    <div v-if="tapHistory" class="backdrop" @click.self="tapHistory = null">
      <div v-focus-first class="modal" role="dialog" aria-modal="true" :aria-label="`${tapHistory.tap.tap.name} history`" @keydown.esc.stop="tapHistory = null">
        <header class="bar">
          <h2>{{ tapHistory.tap.tap.name }} history</h2>
          <button type="button" class="close" aria-label="Close" @click="tapHistory = null">✕</button>
        </header>
        <p v-if="tapHistory.failed" class="field-error" role="alert">Could not load the history.</p>
        <p v-else-if="!tapHistory.rows" class="muted">Loading…</p>
        <p v-else-if="tapHistory.rows.length === 0" class="muted">Nothing has been on this tap yet.</p>
        <ul v-else class="history">
          <li v-for="r in tapHistory.rows" :key="r.id">
            <strong>{{ r.beer }}</strong> <span class="muted">{{ r.kegName }} · {{ day(r.fromAt) }} to {{ day(r.toAt) }}</span>
          </li>
        </ul>
      </div>
    </div>

    <TapAdmin v-if="adminOpen" :start-adding="adminAdd" @close="closeAdmin" />
    <SessionHistory
      v-if="historyOpen"
      :entity-types="['tap', 'tap_assignment', 'tap_queue_item', 'tap_location', 'tap_type']"
      :latest-command-id="store.undoStack[store.undoStack.length - 1]"
      :can-undo="store.canUndo"
      title="Tap history"
      @close="historyOpen = false"
      @undo="store.undo()"
    />
    <SessionToasts :toasts="store.toasts" @dismiss="store.dismissToast" @undo="store.undo" @reload="store.load()" />
  </section>
</template>

<style scoped>
.page {
  display: grid;
  gap: 0.75rem;
}
.toolbar {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: 0.6rem 1rem;
}
h1,
h2,
p {
  margin: 0;
}
.spacer {
  flex: 1;
}
.empty {
  display: grid;
  gap: 0.6rem;
  justify-items: start;
  padding: 1.25rem;
}
.layout {
  display: grid;
  grid-template-columns: 1fr 17rem;
  gap: 1rem;
  align-items: start;
}
.locations {
  display: grid;
  gap: 1rem;
}
.location {
  display: grid;
  gap: 0.5rem;
}
.dot {
  display: inline-block;
  width: 0.75rem;
  height: 0.75rem;
  border-radius: 50%;
  margin-right: 0.45rem;
}
.location h2 {
  font-size: 1.05rem;
  color: var(--muted);
}
.cards {
  display: grid;
  grid-template-columns: repeat(auto-fill, minmax(17rem, 1fr));
  gap: 0.75rem;
}
.kegs {
  display: grid;
  gap: 0.5rem;
  padding: 0.8rem;
  position: sticky;
  top: 0.5rem;
  max-height: calc(100vh - 2rem);
  overflow-y: auto;
}
.kegs h2 {
  font-size: 1.05rem;
}
.chips {
  list-style: none;
  margin: 0;
  padding: 0;
  display: grid;
  gap: 0.35rem;
}
.chip {
  width: 100%;
  display: grid;
  grid-template-columns: auto 1fr;
  gap: 0.05rem 0.5rem;
  text-align: left;
  align-items: center;
  cursor: grab;
  user-select: none;
  touch-action: none;
}
.group > summary {
  cursor: pointer;
  font-weight: 600;
  margin-bottom: 0.35rem;
}
/* A keg that is already on a tap stands out from the ones still free to pour. */
.chip.on-tap {
  background: var(--accent-soft);
  border-color: var(--accent);
}
.chip.lifted {
  opacity: 0.45;
}
.chip .muted {
  grid-column: 2;
  font-size: 0.82rem;
}
.swatch {
  width: 0.9rem;
  height: 0.9rem;
  border-radius: 50%;
  grid-row: 1 / span 2;
  border: 1px solid var(--line-strong);
}
.beer {
  font-weight: 600;
}
.ghost {
  position: fixed;
  z-index: 70;
  pointer-events: none;
  padding: 0.35rem 0.7rem;
  background: var(--accent);
  color: var(--on-accent);
  border-radius: 999px;
  box-shadow: 0 4px 14px rgb(0 0 0 / 0.3);
  white-space: nowrap;
}
.backdrop {
  position: fixed;
  inset: 0;
  z-index: 60;
  background: rgb(0 0 0 / 0.45);
  display: grid;
  place-items: center;
  padding: 1rem;
}
.modal {
  background: var(--surface);
  border-radius: 0.9rem;
  width: min(28rem, 100%);
  padding: 1rem 1.25rem;
  display: grid;
  gap: 0.75rem;
}
.bar {
  display: flex;
  align-items: center;
  justify-content: space-between;
}
.close {
  border: none;
  background: transparent;
}
.row {
  display: flex;
  gap: 0.5rem;
  justify-content: flex-end;
}
.history {
  list-style: none;
  margin: 0;
  padding: 0;
  display: grid;
  gap: 0.35rem;
}
@media (max-width: 56rem) {
  .layout {
    grid-template-columns: 1fr;
  }
  .kegs {
    position: static;
    max-height: none;
  }
}
@media (max-width: 40rem) {
  button {
    min-height: 44px;
  }
  .backdrop {
    padding: 0;
    align-items: end;
  }
  .modal {
    width: 100%;
    border-radius: 0.9rem 0.9rem 0 0;
  }
}
</style>
