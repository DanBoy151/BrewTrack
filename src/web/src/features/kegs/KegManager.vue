<script setup lang="ts">
import { vFocusFirst } from '../../shared/ui/focusFirst'
import { computed, onMounted, reactive, ref } from 'vue'
import UnitDisplay from '../../shared/ui/UnitDisplay.vue'
import { volumeForInput, volumeToMetric } from '../../shared/units'
import { useUnits } from '../../shared/useUnits'
import { kegsApi, type Keg } from './kegsApi'
import { useKegStore } from './kegStore'

/**
 * Add, edit, reorder and retire kegs. A modal on desktop, full screen on a phone. There is no permanent delete (Data Model,
 * section 1): kegs are retired, which keeps their fill history, and can be restored.
 */
const props = defineProps<{ startAdding?: boolean }>()
const emit = defineEmits<{ close: [] }>()

const store = useKegStore()
const { system } = useUnits()

const all = ref<Keg[]>([])
const loading = ref(true)
const loadFailed = ref(false)

const active = computed(() => all.value.filter((k) => !k.retiredAt).sort((a, b) => a.sortOrder - b.sortOrder))
const retired = computed(() => all.value.filter((k) => k.retiredAt))

interface Form {
  id: string | null
  name: string
  type: string
  volume: string
  notes: string
}
const form = ref<Form | null>(null)
const submitted = ref(false)
const serverErrors = ref<Record<string, string>>({})

const TYPE_SUGGESTIONS = ['corny ball-lock', 'corny pin-lock', 'sanke', 'cornelius', 'mini keg']
const unit = computed(() => volumeForInput(0, system.value).unit)

const errors = computed(() => {
  const f = form.value
  const result: Record<string, string> = {}
  if (!f) return result
  if (!f.name.trim()) result.name = 'Name is required.'
  if (!f.type.trim()) result.type = 'Type is required.'
  const n = Number(f.volume)
  if (f.volume.trim() === '' || !Number.isFinite(n) || n <= 0) result.volume = `Volume must be a number above 0 ${unit.value}.`
  return result
})

async function refresh() {
  try {
    all.value = await kegsApi.kegs(true)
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
  form.value = reactive({ id: null, name: '', type: '', volume: String(volumeForInput(19, system.value).value), notes: '' })
}

function startEdit(k: Keg) {
  submitted.value = false
  serverErrors.value = {}
  form.value = reactive({ id: k.id, name: k.name, type: k.type, volume: String(volumeForInput(k.volumeL, system.value).value), notes: k.notes ?? '' })
}

async function save() {
  submitted.value = true
  const f = form.value
  if (!f || Object.keys(errors.value).length > 0) return
  const fields = { name: f.name.trim(), type: f.type.trim(), volumeL: volumeToMetric(Number(f.volume), system.value), notes: f.notes.trim() || null }
  const existing = f.id ? all.value.find((x) => x.id === f.id) : undefined
  const result = existing ? await store.updateKeg(existing, fields) : await store.createKeg(fields)
  if (result) {
    form.value = null
  } else if (store.toasts.some((t) => t.text.includes('already an active keg'))) {
    serverErrors.value = { name: 'Another active keg already has this name.' }
  }
  await refresh()
}

async function retire(k: Keg) {
  await store.retireKeg(k)
  await refresh()
}

async function restore(k: Keg) {
  await store.restoreKeg(k)
  await refresh()
}

async function move(k: Keg, direction: -1 | 1) {
  const ids = active.value.map((x) => x.id)
  const index = ids.indexOf(k.id)
  const target = index + direction
  if (target < 0 || target >= ids.length) return
  ;[ids[index], ids[target]] = [ids[target], ids[index]]
  await store.reorderKegs(ids)
  await refresh()
}

onMounted(async () => {
  await refresh()
  if (props.startAdding) startAdd()
})
</script>

<template>
  <div class="backdrop" @click.self="emit('close')">
    <div class="modal" v-focus-first role="dialog" aria-modal="true" aria-label="Kegs" @keydown.esc.stop="emit('close')">
      <header>
        <h2>Kegs</h2>
        <button type="button" class="close" aria-label="Close" @click="emit('close')">✕</button>
      </header>

      <p v-if="loading" class="muted">Loading…</p>
      <p v-else-if="loadFailed" class="field-error" role="alert">Could not load the kegs. <button type="button" @click="refresh">Retry</button></p>

      <template v-else>
        <ul class="list" aria-label="Active kegs">
          <li v-for="(k, i) in active" :key="k.id" class="item">
            <span class="order">
              <button type="button" :aria-label="`Move ${k.name} up`" :disabled="i === 0" @click="move(k, -1)">▲</button>
              <button type="button" :aria-label="`Move ${k.name} down`" :disabled="i === active.length - 1" @click="move(k, 1)">▼</button>
            </span>
            <span class="info">
              <strong>{{ k.name }}</strong>
              <span class="muted">{{ k.type }} · <UnitDisplay kind="volume" :value="k.volumeL" /></span>
            </span>
            <span class="actions">
              <button type="button" @click="startEdit(k)">Edit</button>
              <button type="button" @click="retire(k)">Retire</button>
            </span>
          </li>
          <li v-if="active.length === 0" class="muted">No active kegs.</li>
        </ul>

        <template v-if="retired.length">
          <h3>Retired</h3>
          <ul class="list" aria-label="Retired kegs">
            <li v-for="k in retired" :key="k.id" class="item retired">
              <span class="info">
                <span>{{ k.name }}</span>
                <span class="muted">{{ k.type }} · <UnitDisplay kind="volume" :value="k.volumeL" /></span>
              </span>
              <span class="actions"><button type="button" @click="restore(k)">Restore</button></span>
            </li>
          </ul>
        </template>

        <form v-if="form" class="form" novalidate @submit.prevent="save">
          <h3>{{ form.id ? 'Edit keg' : 'Add keg' }}</h3>
          <label>
            Name
            <input v-model="form.name" :aria-invalid="(submitted && !!errors.name) || !!serverErrors.name" />
            <span v-if="submitted && errors.name" class="field-error">{{ errors.name }}</span>
            <span v-else-if="serverErrors.name" class="field-error">{{ serverErrors.name }}</span>
          </label>
          <label>
            Type
            <input v-model="form.type" list="keg-types" :aria-invalid="submitted && !!errors.type" />
            <datalist id="keg-types"><option v-for="t in TYPE_SUGGESTIONS" :key="t" :value="t" /></datalist>
            <span v-if="submitted && errors.type" class="field-error">{{ errors.type }}</span>
          </label>
          <label>
            Volume ({{ unit }})
            <input v-model="form.volume" inputmode="decimal" :aria-invalid="submitted && !!errors.volume" />
            <span v-if="submitted && errors.volume" class="field-error">{{ errors.volume }}</span>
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
        <button v-else type="button" class="add" @click="startAdd">＋ Add keg</button>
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
  input {
    min-height: 44px;
  }
}
</style>
