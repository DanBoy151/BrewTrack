<script setup lang="ts">
import { computed, onMounted, reactive, ref } from 'vue'
import UnitDisplay from '../../shared/ui/UnitDisplay.vue'
import { volumeForInput, volumeToMetric } from '../../shared/units'
import { useUnits } from '../../shared/useUnits'
import { brewsApi, type Brew, type Fermenter } from './brewsApi'
import { useCalendarStore } from './calendarStore'

/**
 * Add, edit, reorder and retire fermenters (UI Design, section 8). A modal on desktop, full screen on a phone.
 * There is no permanent delete (Data Model, section 1): fermenters are retired and can be restored.
 */
const props = defineProps<{ startAdding?: boolean }>()
const emit = defineEmits<{ close: [] }>()

const store = useCalendarStore()
const { system } = useUnits()

const all = ref<Fermenter[]>([])
const loading = ref(true)
const loadFailed = ref(false)

const active = computed(() => all.value.filter((f) => !f.retiredAt).sort((a, b) => a.sortOrder - b.sortOrder))
const retired = computed(() => all.value.filter((f) => f.retiredAt))

interface Form {
  id: string | null
  name: string
  type: string
  capacity: string
  pressureCapable: boolean
  tempControlled: boolean
  notes: string
}
const form = ref<Form | null>(null)
const submitted = ref(false)
const serverErrors = ref<Record<string, string>>({})
const pendingRetire = ref<{ fermenter: Fermenter; brews: Brew[] } | null>(null)

const TYPE_SUGGESTIONS = ['conical', 'bucket', 'keg-fermenter', 'carboy', 'barrel']
const unit = computed(() => volumeForInput(0, system.value).unit)

const errors = computed(() => {
  const f = form.value
  const result: Record<string, string> = {}
  if (!f) return result
  if (!f.name.trim()) result.name = 'Name is required.'
  if (!f.type.trim()) result.type = 'Type is required.'
  const n = Number(f.capacity)
  if (f.capacity.trim() === '' || !Number.isFinite(n) || n <= 0) result.capacity = `Capacity must be a number above 0 ${unit.value}.`
  return result
})

async function refresh() {
  try {
    all.value = await brewsApi.fermenters(true)
    loadFailed.value = false
  } catch {
    loadFailed.value = true
  } finally {
    loading.value = false
  }
}

function startAdd() {
  submitted.value = false
  serverErrors.value = {}
  form.value = reactive({ id: null, name: '', type: '', capacity: '', pressureCapable: false, tempControlled: false, notes: '' })
}

function startEdit(f: Fermenter) {
  submitted.value = false
  serverErrors.value = {}
  form.value = reactive({
    id: f.id,
    name: f.name,
    type: f.type,
    capacity: String(volumeForInput(f.capacityL, system.value).value),
    pressureCapable: f.pressureCapable,
    tempControlled: f.tempControlled,
    notes: f.notes ?? '',
  })
}

async function save() {
  submitted.value = true
  const f = form.value
  if (!f || Object.keys(errors.value).length > 0) return
  const fields = {
    name: f.name.trim(),
    type: f.type.trim(),
    capacityL: volumeToMetric(Number(f.capacity), system.value),
    pressureCapable: f.pressureCapable,
    tempControlled: f.tempControlled,
    notes: f.notes.trim() || null,
  }
  const existing = f.id ? all.value.find((x) => x.id === f.id) : undefined
  const result = existing ? await store.updateFermenter(existing, fields) : await store.createFermenter(fields)
  if (result) {
    form.value = null
    await refresh()
  } else {
    // The store has already said why in a toast. A name clash is also shown against the field.
    const taken = store.toasts.some((t) => t.text.toLowerCase().includes('already used') || t.text === 'Name already used')
    if (taken) serverErrors.value = { name: 'Another active fermenter already has this name.' }
    await refresh()
  }
}

async function askRetire(f: Fermenter) {
  // If it still has brews planned, say so first and let the user carry on or cancel (UI Design, section 8).
  let future: Brew[] = []
  try {
    const week = store.currentWeek ?? new Date().toISOString().slice(0, 10)
    future = (await brewsApi.brews({ from: week })).filter((b) => b.fermenterId === f.id)
  } catch {
    // If the check fails the retire still reports its own warning afterwards.
  }
  if (future.length > 0) pendingRetire.value = { fermenter: f, brews: future }
  else await doRetire(f)
}

async function doRetire(f: Fermenter) {
  pendingRetire.value = null
  await store.retireFermenter(f)
  await refresh()
}

async function restore(f: Fermenter) {
  await store.restoreFermenter(f)
  await refresh()
}

async function move(f: Fermenter, direction: -1 | 1) {
  const ids = active.value.map((x) => x.id)
  const index = ids.indexOf(f.id)
  const target = index + direction
  if (target < 0 || target >= ids.length) return
  ;[ids[index], ids[target]] = [ids[target], ids[index]]
  await store.reorderFermenters(ids)
  await refresh()
}

onMounted(async () => {
  await refresh()
  if (props.startAdding) startAdd()
})
</script>

<template>
  <div class="backdrop" @click.self="emit('close')">
    <div class="modal" role="dialog" aria-modal="true" aria-label="Fermenters" @keydown.esc.stop="emit('close')">
      <header>
        <h2>Fermenters</h2>
        <button type="button" class="close" aria-label="Close" @click="emit('close')">✕</button>
      </header>

      <p v-if="loading" class="muted">Loading…</p>
      <p v-else-if="loadFailed" class="field-error" role="alert">Could not load the fermenters. <button type="button" @click="refresh">Retry</button></p>

      <template v-else>
        <ul class="list" aria-label="Active fermenters">
          <li v-for="(f, i) in active" :key="f.id" class="item">
            <span class="order">
              <button type="button" :aria-label="`Move ${f.name} up`" :disabled="i === 0" @click="move(f, -1)">▲</button>
              <button type="button" :aria-label="`Move ${f.name} down`" :disabled="i === active.length - 1" @click="move(f, 1)">▼</button>
            </span>
            <span class="info">
              <strong>{{ f.name }}</strong>
              <span class="muted">{{ f.type }} · <UnitDisplay kind="volume" :value="f.capacityL" /></span>
              <span v-if="f.tempControlled" title="Temperature controlled" aria-label="Temperature controlled">🌡</span>
              <span v-if="f.pressureCapable" title="Pressure capable" aria-label="Pressure capable">⏚</span>
            </span>
            <span class="actions">
              <button type="button" @click="startEdit(f)">Edit</button>
              <button type="button" @click="askRetire(f)">Retire</button>
            </span>
          </li>
          <li v-if="active.length === 0" class="muted">No active fermenters.</li>
        </ul>

        <template v-if="retired.length">
          <h3>Retired</h3>
          <ul class="list" aria-label="Retired fermenters">
            <li v-for="f in retired" :key="f.id" class="item retired">
              <span class="info">
                <span>{{ f.name }}</span>
                <span class="muted">{{ f.type }} · <UnitDisplay kind="volume" :value="f.capacityL" /></span>
              </span>
              <span class="actions"><button type="button" @click="restore(f)">Restore</button></span>
            </li>
          </ul>
        </template>

        <div v-if="pendingRetire" class="confirm" role="alertdialog" aria-label="Retire fermenter">
          <p>
            <strong>{{ pendingRetire.fermenter.name }}</strong> still has
            {{ pendingRetire.brews.length }} planned brew{{ pendingRetire.brews.length === 1 ? '' : 's' }}. They stay where they are:
          </p>
          <ul>
            <li v-for="b in pendingRetire.brews" :key="b.id">{{ b.name }} <span class="muted">({{ b.startWeek }})</span></li>
          </ul>
          <div class="row">
            <button type="button" @click="pendingRetire = null">Cancel</button>
            <button type="button" class="primary" @click="doRetire(pendingRetire.fermenter)">Retire anyway</button>
          </div>
        </div>

        <form v-if="form" class="form" novalidate @submit.prevent="save">
          <h3>{{ form.id ? 'Edit fermenter' : 'Add fermenter' }}</h3>
          <label>
            Name
            <input v-model="form.name" :aria-invalid="(submitted && !!errors.name) || !!serverErrors.name" />
            <span v-if="submitted && errors.name" class="field-error">{{ errors.name }}</span>
            <span v-else-if="serverErrors.name" class="field-error">{{ serverErrors.name }}</span>
          </label>
          <label>
            Type
            <input v-model="form.type" list="fermenter-types" :aria-invalid="submitted && !!errors.type" />
            <datalist id="fermenter-types"><option v-for="t in TYPE_SUGGESTIONS" :key="t" :value="t" /></datalist>
            <span v-if="submitted && errors.type" class="field-error">{{ errors.type }}</span>
          </label>
          <label>
            Capacity ({{ unit }})
            <input v-model="form.capacity" inputmode="decimal" :aria-invalid="submitted && !!errors.capacity" />
            <span v-if="submitted && errors.capacity" class="field-error">{{ errors.capacity }}</span>
          </label>
          <label class="check"><input v-model="form.pressureCapable" type="checkbox" /> Pressure capable</label>
          <label class="check"><input v-model="form.tempControlled" type="checkbox" /> Temperature controlled</label>
          <div class="row">
            <button type="button" @click="form = null">Cancel</button>
            <button type="submit" class="primary">Save</button>
          </div>
        </form>
        <button v-else type="button" class="add" @click="startAdd">＋ Add fermenter</button>
      </template>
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
  width: min(36rem, 100%);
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
h3 {
  margin: 0;
}
.close {
  border: none;
  background: transparent;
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
label.check {
  display: flex;
  gap: 0.5rem;
  align-items: center;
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
  input {
    min-height: 44px;
  }
}
</style>
