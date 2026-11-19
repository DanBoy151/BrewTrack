<script setup lang="ts">
import { onMounted, onUnmounted, ref } from 'vue'
import { useStatusStore } from '../../app/statusStore'
import SessionHistory from '../../shared/ui/SessionHistory.vue'
import SessionToasts from '../../shared/ui/SessionToasts.vue'
import UndoBar from '../brews/UndoBar.vue'
import { useBatchStore } from './batchStore'
import BatchPanel from './BatchPanel.vue'
import DriftDialog from './DriftDialog.vue'
import SyncStatus from './SyncStatus.vue'

/**
 * The Brewfather batches (Implementation Plan, stage 3): the cached copy, with a search, a status filter and whether a batch is on
 * the brew list yet. It reads the cache, so it is the same while Brewfather is down, and the sync line says how old it is.
 */
const store = useBatchStore()
const status = useStatusStore()

const historyOpen = ref(false)
const driftOpen = ref(false)
let typing: ReturnType<typeof setTimeout> | undefined

function onSearch(event: Event) {
  const value = (event.target as HTMLInputElement).value
  clearTimeout(typing)
  typing = setTimeout(() => void store.setFilters({ query: value }), 250)
}

function onKey(event: KeyboardEvent) {
  const target = event.target as HTMLElement | null
  if (target && ['INPUT', 'TEXTAREA', 'SELECT'].includes(target.tagName)) return
  if (!(event.ctrlKey || event.metaKey) || event.key.toLowerCase() !== 'z') return
  event.preventDefault()
  if (event.shiftKey) void store.redo()
  else void store.undo()
}

// When a sync finishes (here or elsewhere) the list is read again.
let lastSuccess: string | null = null
function watchSync() {
  const at = status.provider('brewfather')?.lastSuccessAt ?? null
  if (lastSuccess !== null && at !== lastSuccess) void store.loadBatches()
  lastSuccess = at
}
let watcher: ReturnType<typeof setInterval> | undefined

async function brew() {
  const batch = store.batches.find((b) => b.id === store.selectedId)
  if (batch) await store.brewFromBatch(batch)
}

onMounted(async () => {
  window.addEventListener('keydown', onKey)
  await store.loadBatches()
  lastSuccess = status.provider('brewfather')?.lastSuccessAt ?? null
  watcher = setInterval(watchSync, 2000)
})
onUnmounted(() => {
  window.removeEventListener('keydown', onKey)
  clearInterval(watcher)
  clearTimeout(typing)
})
</script>

<template>
  <section class="page batches">
    <header class="toolbar">
      <h1>Brewfather</h1>
      <SyncStatus />
      <span class="spacer" />
      <button v-if="store.driftCount > 0" type="button" class="review" @click="driftOpen = true">
        ⚠ {{ store.driftCount }} change{{ store.driftCount === 1 ? '' : 's' }} to review
      </button>
      <UndoBar :can-undo="store.canUndo" :can-redo="store.canRedo" @undo="store.undo()" @redo="store.redo()" @history="historyOpen = true" />
    </header>

    <div class="filters">
      <label class="search">
        <span class="sr-only">Search batches</span>
        <input type="search" placeholder="Search by name, style or #number" :value="store.query" @input="onSearch" />
      </label>
      <label>
        <span class="sr-only">Status</span>
        <select :value="store.status" aria-label="Status" @change="store.setFilters({ status: ($event.target as HTMLSelectElement).value })">
          <option value="">All statuses</option>
          <option v-for="s in store.statuses" :key="s" :value="s">{{ s }}</option>
        </select>
      </label>
      <label>
        <span class="sr-only">Brew list</span>
        <select :value="store.linked" aria-label="Brew list" @change="store.setFilters({ linked: ($event.target as HTMLSelectElement).value as '' | 'linked' | 'unlinked' })">
          <option value="">Linked or not</option>
          <option value="linked">On my brew list</option>
          <option value="unlinked">Not on my brew list</option>
        </select>
      </label>
      <label class="check"><input type="checkbox" :checked="store.showHidden" @change="store.setFilters({ showHidden: ($event.target as HTMLInputElement).checked })" /> Show hidden</label>
    </div>

    <p v-if="store.loadError" class="field-error" role="alert">{{ store.loadError }} <button type="button" @click="store.loadBatches()">Retry</button></p>
    <p v-else-if="!store.loaded" class="muted">Loading…</p>

    <div v-else-if="store.batches.length === 0" class="empty card">
      <h2>No batches</h2>
      <p v-if="status.provider('brewfather')?.state === 'unconfigured'" class="muted">Brewfather is not set up yet. Add the key to <code>.env</code> and restart.</p>
      <p v-else-if="store.query || store.status || store.linked" class="muted">No batch matches those filters.</p>
      <p v-else class="muted">Nothing has been copied from Brewfather yet. Use Refresh above.</p>
    </div>

    <div v-else class="scroller">
      <table aria-label="Brewfather batches">
        <thead>
          <tr><th scope="col">#</th><th scope="col">Name</th><th scope="col">Status</th><th scope="col">Brewed</th><th scope="col">Style</th><th scope="col">Brew list</th></tr>
        </thead>
        <tbody>
          <tr v-for="b in store.batches" :key="b.id" :class="{ selected: b.id === store.selectedId }">
            <td class="no">{{ b.batchNo }}</td>
            <th scope="row" class="name">
              <button type="button" class="open" :aria-label="`Open batch ${b.batchNo} ${b.name}`" @click="store.openBatch(b.id)">{{ b.name }}</button>
              <span v-if="b.overrides.length" class="badge own" title="You have edited this batch">edited</span>
              <span v-if="b.hasDrift" class="badge drift" title="Brewfather changed something you edited">⚠</span>
              <span v-if="b.hidden" class="badge">hidden</span>
            </th>
            <td><span class="status" :class="b.status.toLowerCase()">{{ b.status }}</span></td>
            <td>{{ b.brewDate ?? '—' }}</td>
            <td>{{ b.styleName ?? '—' }}</td>
            <td>{{ b.brewName ?? '' }}</td>
          </tr>
        </tbody>
      </table>
    </div>

    <BatchPanel v-if="store.selected" :key="store.selected.batch.id" :detail="store.selected" @close="store.closeBatch()" @brew="brew" />
    <DriftDialog v-if="driftOpen" @close="driftOpen = false" />
    <SessionHistory
      v-if="historyOpen"
      :entity-types="['override', 'brew']"
      :latest-command-id="store.undoStack[store.undoStack.length - 1]"
      :can-undo="store.canUndo"
      title="Brewfather changes"
      @close="historyOpen = false"
      @undo="store.undo()"
    />
    <SessionToasts :toasts="store.toasts" @dismiss="store.dismissToast" @undo="store.undo" @reload="store.loadBatches()" />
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
.review {
  border-color: var(--warn-line);
  background: var(--warn-bg);
  color: var(--warn);
  font-weight: 600;
}
.filters {
  display: flex;
  flex-wrap: wrap;
  gap: 0.5rem;
  align-items: center;
}
.search {
  flex: 1 1 14rem;
}
.search input {
  width: 100%;
  box-sizing: border-box;
}
.check {
  display: flex;
  gap: 0.4rem;
  align-items: center;
}
.empty {
  display: grid;
  gap: 0.4rem;
  padding: 1.25rem;
}
.scroller {
  overflow-x: auto;
  border: 1px solid var(--line);
  border-radius: 0.75rem;
  background: var(--surface);
}
table {
  border-collapse: collapse;
  width: 100%;
  min-width: 40rem;
}
th,
td {
  text-align: left;
  padding: 0.45rem 0.7rem;
  border-bottom: 1px solid var(--line);
}
thead th {
  color: var(--muted);
  font-weight: 600;
}
tr.selected {
  background: var(--accent-soft);
}
.no {
  color: var(--muted);
  font-variant-numeric: tabular-nums;
}
.name {
  font-weight: 400;
  display: flex;
  gap: 0.4rem;
  align-items: center;
  flex-wrap: wrap;
}
.open {
  border: none;
  background: transparent;
  padding: 0;
  font-weight: 700;
  color: var(--accent);
  text-decoration: underline;
  text-align: left;
}
.badge {
  font-size: 0.72rem;
  padding: 0 0.4rem;
  border-radius: 999px;
  border: 1px solid var(--line-strong);
}
.badge.own {
  border-color: var(--accent);
  color: var(--accent);
}
.badge.drift {
  border-color: var(--warn-line);
  background: var(--warn-bg);
  color: var(--warn);
}
.status {
  font-size: 0.82rem;
  padding: 0 0.5rem;
  border-radius: 999px;
  border: 1px solid var(--line-strong);
}
.status.fermenting,
.status.conditioning {
  border-color: var(--accent);
  color: var(--accent);
}
.sr-only {
  position: absolute;
  width: 1px;
  height: 1px;
  overflow: hidden;
  clip: rect(0 0 0 0);
}
@media (max-width: 40rem) {
  button,
  input,
  select {
    min-height: 44px;
  }
  .open {
    min-height: 0;
  }
}
</style>
