<script setup lang="ts">
import BaseDialog from '../../shared/ui/BaseDialog.vue'
import { computed, onMounted, ref } from 'vue'
import ColourPicker from '../brews/ColourPicker.vue'
import { tapsApi, type Lookup, type LookupKind } from './tapsApi'
import { useTapStore } from './tapStore'

/** The colours new locations start with, in turn. The server uses the same list when no colour is sent. */
const DEFAULT_COLOURS = ['#3A86FF', '#FF8C42', '#2BB673', '#B565D9', '#E5484D', '#F2C230', '#14B8A6', '#EC4899']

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
const hasColour = computed(() => props.kind === 'location')
const active = computed(() => all.value.filter((x) => !x.retiredAt).sort((a, b) => a.sortOrder - b.sortOrder))
const retired = computed(() => all.value.filter((x) => x.retiredAt))

const adding = ref(false)
const editing = ref<Lookup | null>(null)
const name = ref('')
const colour = ref(DEFAULT_COLOURS[0])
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
  const used = all.value.filter((x) => !x.retiredAt).map((x) => (x.colour ?? '').toUpperCase())
  colour.value = DEFAULT_COLOURS.find((c) => !used.includes(c)) ?? DEFAULT_COLOURS[used.length % DEFAULT_COLOURS.length]
  submitted.value = false
  taken.value = false
}

function startEdit(row: Lookup) {
  adding.value = true
  editing.value = row
  name.value = row.name
  colour.value = row.colour ?? DEFAULT_COLOURS[0]
  submitted.value = false
  taken.value = false
}

async function save() {
  submitted.value = true
  if (!name.value.trim()) return
  const row = editing.value
  const chosen = hasColour.value ? colour.value : null
  const result = row
    ? await store.renameLookup(props.kind, row, name.value.trim(), chosen)
    : await store.createLookup(props.kind, name.value.trim(), chosen)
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
          <span v-if="hasColour && row.colour" class="dot" :style="{ background: row.colour }" aria-hidden="true" />
          <strong class="info">{{ row.name }}</strong>
          <span class="actions">
            <button type="button" @click="startEdit(row)">Edit</button>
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

      <BaseDialog v-if="adding" :label="editing ? `Edit ${noun}` : `New ${noun}`" width="24rem" @close="adding = false">
        <template #title>{{ editing ? `Edit ${noun}` : `New ${noun}` }}</template>
        <form id="lookup-form" class="form" novalidate @submit.prevent="save">
          <label>
            Name
            <input v-model="name" :aria-invalid="(submitted && !name.trim()) || taken" />
            <span v-if="submitted && !name.trim()" class="field-error">Name is required.</span>
            <span v-else-if="taken" class="field-error">Another active {{ noun }} already has this name.</span>
          </label>
          <div v-if="hasColour" class="colour">
            <span>Card colour on the tap board</span>
            <ColourPicker v-model="colour" />
          </div>
        </form>
        <template #footer>
          <button type="button" @click="adding = false">Cancel</button>
          <button type="submit" form="lookup-form" class="primary">Save</button>
        </template>
      </BaseDialog>
      <button type="button" class="add" @click="startAdd">＋ Add {{ noun }}</button>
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
.dot {
  width: 0.9rem;
  height: 0.9rem;
  border-radius: 50%;
  border: 1px solid var(--line-strong);
  flex: none;
}
.colour {
  display: grid;
  gap: 0.2rem;
  justify-items: start;
}
.actions {
  display: flex;
  gap: 0.35rem;
}
.form {
  display: grid;
  gap: 0.6rem;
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
