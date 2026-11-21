<script setup lang="ts">
import { vFocusFirst } from '../../shared/ui/focusFirst'
import { computed, onMounted, reactive, ref } from 'vue'
import { isMonday, isoWeekOf, mondayOf, type IsoDate } from '../../shared/isoWeek'
import { volumeForInput, volumeToMetric } from '../../shared/units'
import { useUnits } from '../../shared/useUnits'
import { brewsApi, type Brew } from '../brews/brewsApi'
import { kegsApi, type FillStatus, type Keg, type KegFill } from './kegsApi'
import { useKegStore } from './kegStore'

/**
 * Record, edit or remove a fill (UI Design, keg screens). A fill says which beer went into which keg, how much, in which
 * week, and when it is expected to run out. Weeks are picked as dates and snapped to the Monday of that week.
 * Nothing here blocks: a fill that is too big or overlaps another is saved with a warning toast (K4).
 */
const props = defineProps<{ keg: Keg; fill?: KegFill | null; week?: IsoDate | null }>()
const emit = defineEmits<{ close: [] }>()

const store = useKegStore()
const { system } = useUnits()

const editing = computed(() => props.fill ?? null)
const brews = ref<Brew[]>([])
/** Brews that already have a fill that is not emptied, in this keg or another. They are shown greyed out so one beer is not put in two kegs. */
const usedBrewIds = ref<Set<string>>(new Set())
const submitted = ref(false)
const confirmingDelete = ref(false)

const unit = computed(() => volumeForInput(0, system.value).unit)

interface Form {
  brewId: string
  label: string
  volume: string
  filled: string
  expectedEmpty: string
  status: FillStatus
  emptied: string
  notes: string
}

function initial(): Form {
  const f = editing.value
  if (f) {
    return {
      brewId: f.brewId ?? '',
      label: f.label ?? '',
      volume: String(volumeForInput(f.volumeL, system.value).value),
      filled: f.filledWeek,
      expectedEmpty: f.expectedEmptyWeek ?? '',
      status: f.status as FillStatus,
      emptied: f.emptiedWeek ?? '',
      notes: f.notes ?? '',
    }
  }
  return {
    brewId: '',
    label: '',
    volume: String(volumeForInput(props.keg.volumeL, system.value).value),
    filled: props.week ?? mondayOf(new Date().toISOString().slice(0, 10)),
    expectedEmpty: '',
    status: 'planned',
    emptied: '',
    notes: '',
  }
}

const form = reactive<Form>(initial())

const errors = computed(() => {
  const result: Record<string, string> = {}
  if (!form.brewId && !form.label.trim()) result.beer = 'Choose a brew or type the name of the beer.'
  const n = Number(form.volume)
  if (form.volume.trim() === '' || !Number.isFinite(n) || n <= 0) result.volume = `Volume must be a number above 0 ${unit.value}.`
  if (!form.filled) result.filled = 'Choose the week it is filled.'
  else if (form.expectedEmpty && mondayOf(form.expectedEmpty) < mondayOf(form.filled)) result.expectedEmpty = 'Cannot be before the week it is filled.'
  return result
})

/** "Week 47 · Mon 16 Nov", so it is clear which week a date means. */
function weekText(date: string): string {
  if (!date) return ''
  const monday = mondayOf(date)
  const { week } = isoWeekOf(monday)
  const d = new Date(`${monday}T00:00:00`)
  const day = d.toLocaleDateString('en-GB', { day: 'numeric', month: 'short' }).replace(',', '')
  return `Week ${week} · Mon ${day}${isMonday(date) ? '' : ` (the week of ${date})`}`
}

function onBrewChosen() {
  const brew = brews.value.find((b) => b.id === form.brewId)
  if (brew?.volumeL && !editing.value) form.volume = String(volumeForInput(brew.volumeL, system.value).value)
}

function fields() {
  return {
    kegId: props.keg.id,
    brewId: form.brewId || null,
    label: form.brewId ? null : form.label.trim(),
    volumeL: volumeToMetric(Number(form.volume), system.value),
    filledWeek: mondayOf(form.filled),
    expectedEmptyWeek: form.expectedEmpty ? mondayOf(form.expectedEmpty) : null,
    notes: form.notes.trim() || null,
  }
}

async function save() {
  submitted.value = true
  if (Object.keys(errors.value).length > 0) return
  const existing = editing.value
  const result = existing
    ? await store.updateFill(existing, fields(), form.status, form.status === 'emptied' && form.emptied ? mondayOf(form.emptied) : null)
    : await store.createFill(fields(), form.status)
  if (result) emit('close')
}

async function markEmpty() {
  const existing = editing.value
  if (!existing) return
  if (await store.emptyFill(existing)) emit('close')
}

async function remove() {
  const existing = editing.value
  if (!existing) return
  if (!confirmingDelete.value) {
    confirmingDelete.value = true
    return
  }
  if (await store.deleteFill(existing)) emit('close')
  else confirmingDelete.value = false
}

onMounted(async () => {
  try {
    brews.value = await brewsApi.brews()
  } catch {
    // Without the list the beer can still be typed.
  }
  try {
    const fills = await kegsApi.fills()
    usedBrewIds.value = new Set(fills.filter((f) => f.status !== 'emptied' && f.brewId && f.id !== editing.value?.id).map((f) => f.brewId as string))
  } catch {
    // Without the fills nothing is greyed out.
  }
})
</script>

<template>
  <div class="backdrop" @click.self="emit('close')">
    <div class="modal" v-focus-first role="dialog" aria-modal="true" :aria-label="editing ? 'Edit fill' : 'New fill'" @keydown.esc.stop="emit('close')">
      <header>
        <h2>{{ editing ? 'Edit fill' : 'New fill' }} <span class="muted">· {{ keg.name }}</span></h2>
        <button type="button" class="close" aria-label="Close" @click="emit('close')">✕</button>
      </header>

      <form class="form" novalidate @submit.prevent="save">
        <label>
          Brew
          <select v-model="form.brewId" @change="onBrewChosen">
            <option value="">Another beer (type its name)</option>
            <option v-for="b in brews" :key="b.id" :value="b.id" :disabled="usedBrewIds.has(b.id) && b.id !== form.brewId">{{ b.name }}{{ usedBrewIds.has(b.id) ? ' (already in a keg)' : '' }}</option>
          </select>
        </label>
        <label v-if="!form.brewId">
          Beer name
          <input v-model="form.label" :aria-invalid="submitted && !!errors.beer" />
          <span v-if="submitted && errors.beer" class="field-error">{{ errors.beer }}</span>
        </label>

        <label>
          Volume ({{ unit }})
          <input v-model="form.volume" inputmode="decimal" :aria-invalid="submitted && !!errors.volume" />
          <span v-if="submitted && errors.volume" class="field-error">{{ errors.volume }}</span>
        </label>

        <label>
          Filled on
          <input v-model="form.filled" type="date" :aria-invalid="submitted && !!errors.filled" />
          <span class="muted hint">{{ weekText(form.filled) }}</span>
          <span v-if="submitted && errors.filled" class="field-error">{{ errors.filled }}</span>
        </label>

        <label>
          <span>Expected empty <span class="muted">(optional)</span></span>
          <input v-model="form.expectedEmpty" type="date" :aria-invalid="submitted && !!errors.expectedEmpty" />
          <span class="muted hint">{{ weekText(form.expectedEmpty) }}</span>
          <span v-if="submitted && errors.expectedEmpty" class="field-error">{{ errors.expectedEmpty }}</span>
        </label>

        <fieldset class="status">
          <legend>Status</legend>
          <label v-for="s in (['planned', 'filled', 'emptied'] as const)" :key="s" class="check">
            <input v-model="form.status" type="radio" name="status" :value="s" /> {{ s[0].toUpperCase() + s.slice(1) }}
          </label>
        </fieldset>
        <label v-if="form.status === 'emptied' && editing">
          <span>Emptied <span class="muted">(blank means this week)</span></span>
          <input v-model="form.emptied" type="date" />
        </label>

        <label>
          Notes
          <textarea v-model="form.notes" rows="2" />
        </label>

        <div v-if="confirmingDelete" class="confirm" role="alertdialog" aria-label="Remove fill">
          Remove this fill? You can undo it from the toast afterwards.
        </div>

        <div class="row">
          <template v-if="editing">
            <button type="button" class="danger" @click="remove">{{ confirmingDelete ? 'Yes, remove it' : 'Remove' }}</button>
            <button v-if="editing.status !== 'emptied'" type="button" @click="markEmpty">Mark empty</button>
          </template>
          <span class="spacer" />
          <button type="button" @click="emit('close')">Cancel</button>
          <button type="submit" class="primary">{{ editing ? 'Save' : 'Add fill' }}</button>
        </div>
      </form>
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
  width: min(30rem, 100%);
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
h2 {
  margin: 0;
  font-size: 1.15rem;
}
.close {
  border: none;
  background: transparent;
}
.form {
  display: grid;
  gap: 0.6rem;
}
label {
  display: grid;
  gap: 0.2rem;
}
label.check {
  display: flex;
  gap: 0.4rem;
  align-items: center;
}
.status {
  border: 1px solid var(--line);
  border-radius: 0.6rem;
  display: flex;
  gap: 1rem;
  padding: 0.4rem 0.75rem;
}
.hint {
  font-size: 0.85rem;
}
.confirm {
  border: 1px solid var(--warn-line);
  background: var(--warn-bg);
  color: var(--warn);
  border-radius: 0.6rem;
  padding: 0.6rem 0.75rem;
}
.row {
  display: flex;
  gap: 0.5rem;
  align-items: center;
}
.spacer {
  flex: 1;
}
@media (max-width: 40rem) {
  .backdrop {
    padding: 0;
  }
  .modal {
    width: 100%;
    height: 100vh;
    max-height: 100vh;
    border-radius: 0;
  }
  button,
  input,
  select {
    min-height: 44px;
  }
}
</style>
