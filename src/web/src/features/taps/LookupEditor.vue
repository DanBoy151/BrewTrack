<script setup lang="ts">
import { computed, onMounted, ref } from 'vue'
import { tapsApi, type Lookup, type LookupKind } from './tapsApi'
import { useTapStore } from './tapStore'

/**
 * Add, rename, reorder and retire the tap locations or the tap types (UI Design, keg and tap screens). Both lists are
 * editable (V10). A retired entry stays on the taps that already use it, and can be restored.
 */
const props = defineProps<{ kind: LookupKind }>()
const emit = defineEmits<{ changed: [] }>()

const store = useTapStore()
const all = ref<Lookup[]>([])
const loading = ref(true)
const failed = ref(false)

const noun = computed(() => (props.kind === 'location' ? 'location' : 'type'))
const active = computed(() => all.value.filter((x) => !x.retiredAt).sort((a, b) => a.sortOrder - b.sortOrder))
const retired = computed(() => all.value.filter((x) => x.retiredAt))

const adding = ref(false)
const editing = ref<Lookup | null>(null)
const name = ref('')
const submitted = ref(false)
const taken = ref(false)

async function refresh() {
  try {
    all.value = await tapsApi.lookups(props.kind, true)
    failed.value = false
  } catch {
    failed.value = true
  } finally {
    loading.value = false
  }
}

function startAdd() {
  editing.value = null
  adding.value = true
  name.value = ''
  submitted.value = false
  taken.value = false
}

function startEdit(row: Lookup) {
  adding.value = true
  editing.value = row
  name.value = row.name
  submitted.value = false
  taken.value = false
}

async function save() {
  submitted.value = true
  if (!name.value.trim()) return
  const row = editing.value
  const result = row ? await store.renameLookup(props.kind, row, name.value.trim()) : await store.createLookup(props.kind, name.value.trim())
  if (result) adding.value = false
  else taken.value = store.toasts.some((t) => t.text.includes('already an active'))
  await refresh()
  emit('changed')
}

async function retire(row: Lookup) {
  await store.retireLookup(props.kind, row)
  await refresh()
  emit('changed')
}

async function restore(row: Lookup) {
  await store.restoreLookup(props.kind, row)
  await refresh()
  emit('changed')
}

async function move(row: Lookup, direction: -1 | 1) {
  const ids = active.value.map((x) => x.id)
  const index = ids.indexOf(row.id)
  const target = index + direction
  if (target < 0 || target >= ids.length) return
  ;[ids[index], ids[target]] = [ids[target], ids[index]]
  await store.reorderLookups(props.kind, ids)
  await refresh()
  emit('changed')
}

onMounted(refresh)
</script>

<template>
  <div class="lookup">
    <p v-if="loading" class="muted">Loading…</p>
    <p v-else-if="failed" class="field-error" role="alert">Could not load the list. <button type="button" @click="refresh">Retry</button></p>
    <template v-else>
      <ul class="list" :aria-label="`Active tap ${noun}s`">
        <li v-for="(row, i) in active" :key="row.id" class="item">
          <span class="order">
            <button type="button" :aria-label="`Move ${row.name} up`" :disabled="i === 0" @click="move(row, -1)">▲</button>
            <button type="button" :aria-label="`Move ${row.name} down`" :disabled="i === active.length - 1" @click="move(row, 1)">▼</button>
          </span>
          <strong class="info">{{ row.name }}</strong>
          <span class="actions">
            <button type="button" @click="startEdit(row)">Rename</button>
            <button type="button" @click="retire(row)">Retire</button>
          </span>
        </li>
        <li v-if="active.length === 0" class="muted">None yet.</li>
      </ul>

      <template v-if="retired.length">
        <h4>Retired</h4>
        <ul class="list" :aria-label="`Retired tap ${noun}s`">
          <li v-for="row in retired" :key="row.id" class="item retired">
            <span class="info">{{ row.name }}</span>
            <span class="actions"><button type="button" @click="restore(row)">Restore</button></span>
          </li>
        </ul>
      </template>

      <form v-if="adding" class="form" novalidate @submit.prevent="save">
        <label>
          {{ editing ? `Rename ${noun}` : `New ${noun}` }}
          <input v-model="name" :aria-invalid="(submitted && !name.trim()) || taken" />
          <span v-if="submitted && !name.trim()" class="field-error">Name is required.</span>
          <span v-else-if="taken" class="field-error">Another active {{ noun }} already has this name.</span>
        </label>
        <div class="row">
          <button type="button" @click="adding = false">Cancel</button>
          <button type="submit" class="primary">Save</button>
        </div>
      </form>
      <button v-else type="button" class="add" @click="startAdd">＋ Add {{ noun }}</button>
    </template>
  </div>
</template>

<style scoped>
.lookup {
  display: grid;
  gap: 0.6rem;
}
h4 {
  margin: 0;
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
  button,
  input {
    min-height: 44px;
  }
}
</style>
