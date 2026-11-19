<script setup lang="ts">
import { vFocusFirst } from '../../shared/ui/focusFirst'
import { computed, onMounted, reactive, ref } from 'vue'
import LookupEditor from './LookupEditor.vue'
import { tapsApi, type Lookup, type Tap } from './tapsApi'
import { useTapStore } from './tapStore'

/**
 * Manage the taps, the locations and the tap types (UI Design, keg and tap screens). Taps are retired, never deleted:
 * retiring one takes its keg off and clears its queue in the same step, and its history stays. A retired tap can be restored.
 */
const props = defineProps<{ startAdding?: boolean }>()
const emit = defineEmits<{ close: [] }>()

const store = useTapStore()
const tab = ref<'taps' | 'locations' | 'types'>('taps')

const taps = ref<Tap[]>([])
const locations = ref<Lookup[]>([])
const types = ref<Lookup[]>([])
const loading = ref(true)
const failed = ref(false)

const activeLocations = computed(() => locations.value.filter((l) => !l.retiredAt).sort((a, b) => a.sortOrder - b.sortOrder))
const activeTypes = computed(() => types.value.filter((t) => !t.retiredAt).sort((a, b) => a.sortOrder - b.sortOrder))
const activeTaps = computed(() => taps.value.filter((t) => !t.retiredAt))
const retiredTaps = computed(() => taps.value.filter((t) => t.retiredAt))

/** Active taps in board order: by location, then by their place in it. */
const ordered = computed(() => {
  const place = new Map(locations.value.map((l) => [l.id, l.sortOrder]))
  return [...activeTaps.value].sort((a, b) => (place.get(a.locationId) ?? 0) - (place.get(b.locationId) ?? 0) || a.sortOrder - b.sortOrder)
})

interface Form {
  id: string | null
  name: string
  locationId: string
  typeId: string
  notes: string
}
const form = ref<Form | null>(null)
const submitted = ref(false)
const taken = ref(false)
const pendingRetire = ref<{ tap: Tap; beer: string | null; queued: number } | null>(null)

const errors = computed(() => {
  const f = form.value
  const result: Record<string, string> = {}
  if (!f) return result
  if (!f.name.trim()) result.name = 'Name is required.'
  if (!f.locationId) result.location = 'Choose where the tap is.'
  if (!f.typeId) result.type = 'Choose the kind of tap.'
  return result
})

async function refresh() {
  try {
    ;[taps.value, locations.value, types.value] = await Promise.all([tapsApi.taps(true), tapsApi.lookups('location', true), tapsApi.lookups('type', true)])
    failed.value = false
  } catch {
    failed.value = true
  } finally {
    loading.value = false
  }
}

function startAdd() {
  submitted.value = false
  taken.value = false
  form.value = reactive({ id: null, name: '', locationId: activeLocations.value[0]?.id ?? '', typeId: activeTypes.value[0]?.id ?? '', notes: '' })
}

function startEdit(t: Tap) {
  submitted.value = false
  taken.value = false
  form.value = reactive({ id: t.id, name: t.name, locationId: t.locationId, typeId: t.typeId, notes: t.notes ?? '' })
}

async function save() {
  submitted.value = true
  const f = form.value
  if (!f || Object.keys(errors.value).length > 0) return
  const fields = { name: f.name.trim(), locationId: f.locationId, typeId: f.typeId, notes: f.notes.trim() || null }
  const existing = f.id ? taps.value.find((t) => t.id === f.id) : undefined
  const result = existing ? await store.updateTap(existing, fields) : await store.createTap(fields)
  if (result) form.value = null
  else taken.value = store.toasts.some((t) => t.text.includes('already an active tap'))
  await refresh()
}

/** A tap with a keg on it or a queue is asked about first, because retiring clears both. */
function askRetire(t: Tap) {
  const onBoard = store.allTaps.find((b) => b.tap.id === t.id)
  const beer = onBoard?.current?.beer.name ?? null
  const queued = onBoard?.queue.length ?? 0
  if (beer || queued > 0) pendingRetire.value = { tap: t, beer, queued }
  else void doRetire(t)
}

async function doRetire(t: Tap) {
  pendingRetire.value = null
  await store.retireTap(t)
  await refresh()
}

async function restore(t: Tap) {
  await store.restoreTap(t)
  await refresh()
}

/** Moves a tap one place within its location, keeping every other tap where it is. */
async function move(t: Tap, direction: -1 | 1) {
  const items = ordered.value.map((x) => ({ id: x.id, locationId: x.locationId }))
  const sameLocation = items.filter((x) => x.locationId === t.locationId)
  const index = sameLocation.findIndex((x) => x.id === t.id)
  const swap = sameLocation[index + direction]
  if (!swap) return
  const a = items.findIndex((x) => x.id === t.id)
  const b = items.findIndex((x) => x.id === swap.id)
  ;[items[a], items[b]] = [items[b], items[a]]
  await store.reorderTaps(items)
  await refresh()
}

async function lookupsChanged() {
  await refresh()
}

onMounted(async () => {
  await refresh()
  if (!props.startAdding) return
  // A first tap needs a place to go, so with no locations yet the dialog starts on the list of locations.
  if (activeLocations.value.length === 0) tab.value = 'locations'
  else startAdd()
})
</script>

<template>
  <div class="backdrop" @click.self="emit('close')">
    <div class="modal" v-focus-first role="dialog" aria-modal="true" aria-label="Manage taps" @keydown.esc.stop="emit('close')">
      <header>
        <h2>Manage taps</h2>
        <button type="button" class="close" aria-label="Close" @click="emit('close')">✕</button>
      </header>

      <div class="tabs" role="tablist" aria-label="What to manage">
        <button v-for="t in (['taps', 'locations', 'types'] as const)" :key="t" type="button" role="tab" :aria-selected="tab === t" :class="{ on: tab === t }" @click="tab = t">
          {{ t === 'taps' ? 'Taps' : t === 'locations' ? 'Locations' : 'Types' }}
        </button>
      </div>

      <p v-if="loading" class="muted">Loading…</p>
      <p v-else-if="failed" class="field-error" role="alert">Could not load. <button type="button" @click="refresh">Retry</button></p>

      <template v-else-if="tab === 'taps'">
        <ul class="list" aria-label="Active taps">
          <li v-for="t in ordered" :key="t.id" class="item">
            <span class="order">
              <button type="button" :aria-label="`Move ${t.name} up`" @click="move(t, -1)">▲</button>
              <button type="button" :aria-label="`Move ${t.name} down`" @click="move(t, 1)">▼</button>
            </span>
            <span class="info">
              <strong>{{ t.name }}</strong>
              <span class="muted">{{ t.locationName }} · {{ t.typeName }}</span>
            </span>
            <span class="actions">
              <button type="button" @click="startEdit(t)">Edit</button>
              <button type="button" @click="askRetire(t)">Retire</button>
            </span>
          </li>
          <li v-if="ordered.length === 0" class="muted">No taps yet.</li>
        </ul>

        <template v-if="retiredTaps.length">
          <h3>Retired</h3>
          <ul class="list" aria-label="Retired taps">
            <li v-for="t in retiredTaps" :key="t.id" class="item retired">
              <span class="info">
                <span>{{ t.name }}</span>
                <span class="muted">{{ t.locationName }} · {{ t.typeName }}</span>
              </span>
              <span class="actions"><button type="button" @click="restore(t)">Restore</button></span>
            </li>
          </ul>
        </template>

        <div v-if="pendingRetire" class="confirm" role="alertdialog" aria-label="Retire tap">
          <p>
            <strong>{{ pendingRetire.tap.name }}</strong> has
            <template v-if="pendingRetire.beer">{{ pendingRetire.beer }} on it</template>
            <template v-if="pendingRetire.beer && pendingRetire.queued"> and </template>
            <template v-if="pendingRetire.queued">{{ pendingRetire.queued }} beer{{ pendingRetire.queued === 1 ? '' : 's' }} queued</template>.
            Retiring it takes the keg off and clears the queue. The history stays.
          </p>
          <div class="row">
            <button type="button" @click="pendingRetire = null">Cancel</button>
            <button type="button" class="primary" @click="doRetire(pendingRetire.tap)">Retire anyway</button>
          </div>
        </div>

        <form v-if="form" class="form" novalidate @submit.prevent="save">
          <h3>{{ form.id ? 'Edit tap' : 'Add tap' }}</h3>
          <label>
            Name
            <input v-model="form.name" :aria-invalid="(submitted && !!errors.name) || taken" />
            <span v-if="submitted && errors.name" class="field-error">{{ errors.name }}</span>
            <span v-else-if="taken" class="field-error">Another active tap already has this name.</span>
          </label>
          <label>
            Location
            <select v-model="form.locationId" :aria-invalid="submitted && !!errors.location">
              <option v-for="l in activeLocations" :key="l.id" :value="l.id">{{ l.name }}</option>
              <option v-if="form.locationId && !activeLocations.some((l) => l.id === form!.locationId)" :value="form.locationId">
                {{ locations.find((l) => l.id === form!.locationId)?.name }} (retired)
              </option>
            </select>
            <span v-if="submitted && errors.location" class="field-error">{{ errors.location }}</span>
          </label>
          <label>
            Type
            <select v-model="form.typeId" :aria-invalid="submitted && !!errors.type">
              <option v-for="t in activeTypes" :key="t.id" :value="t.id">{{ t.name }}</option>
              <option v-if="form.typeId && !activeTypes.some((t) => t.id === form!.typeId)" :value="form.typeId">
                {{ types.find((t) => t.id === form!.typeId)?.name }} (retired)
              </option>
            </select>
            <span v-if="submitted && errors.type" class="field-error">{{ errors.type }}</span>
          </label>
          <label>
            Notes
            <textarea v-model="form.notes" rows="2" />
          </label>
          <div class="row">
            <button type="button" @click="form = null">Cancel</button>
            <button type="submit" class="primary">Save</button>
          </div>
        </form>
        <button v-else type="button" class="add" :disabled="activeLocations.length === 0" @click="startAdd">＋ Add tap</button>
        <p v-if="!form && activeLocations.length === 0" class="muted">Add a location first, for example Kitchen, then the taps in it.</p>
      </template>

      <LookupEditor v-else-if="tab === 'locations'" kind="location" @changed="lookupsChanged" />
      <LookupEditor v-else kind="type" @changed="lookupsChanged" />
    </div>
  </div>
</template>

<style scoped>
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
  width: min(38rem, 100%);
  max-height: calc(100vh - 2rem);
  overflow-y: auto;
  padding: 1rem 1.25rem;
  display: grid;
  gap: 0.75rem;
  align-content: start;
}
header {
  display: flex;
  align-items: center;
  justify-content: space-between;
}
h2,
h3,
p {
  margin: 0;
}
.close {
  border: none;
  background: transparent;
}
.tabs {
  display: flex;
  gap: 0.35rem;
}
.tabs .on {
  background: var(--accent-soft);
  border-color: var(--accent);
  color: var(--accent);
  font-weight: 600;
}
.list {
  list-style: none;
  margin: 0;
  padding: 0;
  display: grid;
  gap: 0.4rem;
}
.item {
  display: flex;
  align-items: center;
  gap: 0.6rem;
  padding: 0.4rem 0.6rem;
  border: 1px solid var(--line);
  border-radius: 0.6rem;
}
.item.retired {
  background: var(--surface-2);
}
.order {
  display: grid;
}
.order button {
  padding: 0 0.4rem;
  line-height: 1.1;
  min-height: 1.4rem;
}
.info {
  flex: 1;
  display: flex;
  flex-wrap: wrap;
  gap: 0.2rem 0.6rem;
  align-items: baseline;
}
.actions {
  display: flex;
  gap: 0.35rem;
}
.confirm {
  border: 1px solid var(--warn-line);
  background: var(--warn-bg);
  color: var(--warn);
  border-radius: 0.6rem;
  padding: 0.75rem;
  display: grid;
  gap: 0.5rem;
}
.form {
  display: grid;
  gap: 0.6rem;
  border-top: 1px solid var(--line);
  padding-top: 0.75rem;
}
label {
  display: grid;
  gap: 0.2rem;
}
.row {
  display: flex;
  justify-content: flex-end;
  gap: 0.5rem;
}
.add {
  justify-self: start;
}
@media (max-width: 40rem) {
  .backdrop {
    padding: 0;
  }
  .modal {
    width: 100%;
    max-height: 100vh;
    height: 100vh;
    border-radius: 0;
  }
  button,
  input,
  select {
    min-height: 44px;
  }
}
</style>
