<script setup lang="ts">
import { computed, nextTick, onMounted, reactive, ref, watch } from 'vue'
import { addWeeks, isoWeekOf, mondayOf, type IsoDate } from '../../shared/isoWeek'
import { volumeForInput, volumeToMetric } from '../../shared/units'
import { useUnits } from '../../shared/useUnits'
import type { Brew, BrewFields, Fermenter } from './brewsApi'
import { brewfatherApi } from '../brewfather/brewfatherApi'
import BrewfatherPicker from '../brewfather/BrewfatherPicker.vue'
import { vCloseOnOutside } from '../../shared/ui/closeOnOutside'
import ColourPicker from './ColourPicker.vue'
import { PALETTE } from './palette'

/**
 * Create or edit one brew (UI Design, section 6). A side panel on wide screens and a centred popup on narrow ones.
 * Changes show on the calendar as a live preview and are saved as one command on Done, or on close (which keeps
 * the edit). Cancel changes reverts. A new brew is only created on Done; closing it discards it.
 */
export interface EditorDraft {
  name: string
  style: string
  colour: string
  fermenterId: string | null
  startWeek: IsoDate | null
  durationWeeks: number | null
  volume: string
  notes: string
  bfBatchId: string | null
  bfRecipeId: string | null
}

const props = defineProps<{
  /** The brew being edited, or null to create one. */
  brew: Brew | null
  /** Suggested values for a new brew, for example the fermenter and week that were clicked. */
  prefill?: Partial<Pick<EditorDraft, 'fermenterId' | 'startWeek' | 'durationWeeks'>>
  fermenters: Fermenter[]
  /** Every brew on the calendar, to tell the user about overlaps while they edit. */
  allBrews: Brew[]
  defaultDuration: number
  currentWeek: IsoDate
  /** Colour for a new brew (the next one in the palette). */
  suggestedColour: string
}>()

const emit = defineEmits<{
  save: [fields: BrewFields & { colour: string }]
  close: []
  cancelChanges: []
  delete: []
  duplicate: []
  /** The live preview: the draft as it stands, or null when there is nothing to preview. */
  draft: [draft: EditorDraft | null]
}>()

const { system } = useUnits()
const nameInput = ref<HTMLInputElement | null>(null)

function initialDraft(): EditorDraft {
  const b = props.brew
  const volume = b?.volumeL != null ? String(volumeForInput(b.volumeL, system.value).value) : ''
  return {
    name: b?.name ?? 'New brew',
    style: b?.style ?? '',
    colour: b?.colour ?? props.suggestedColour,
    fermenterId: b ? b.fermenterId : props.prefill?.fermenterId ?? null,
    startWeek: b ? b.startWeek : props.prefill?.startWeek ?? null,
    durationWeeks: b ? b.durationWeeks : props.prefill?.durationWeeks ?? null,
    volume,
    notes: b?.notes ?? '',
    bfBatchId: b?.bfBatchId ?? null,
    bfRecipeId: b?.bfRecipeId ?? null,
  }
}

const original = initialDraft()
const draft = reactive<EditorDraft>({ ...original })
const submitted = ref(false)

const isNew = computed(() => props.brew === null)
const dirty = computed(() => JSON.stringify(draft) !== JSON.stringify(original))
const volumeUnit = computed(() => volumeForInput(0, system.value).unit)

const errors = computed(() => {
  const result: Record<string, string> = {}
  if (!draft.name.trim()) result.name = 'Name is required.'
  if (draft.volume.trim() !== '') {
    const n = Number(draft.volume)
    if (!Number.isFinite(n) || n <= 0) result.volume = 'Volume must be a number above 0.'
  }
  return result
})

const hasSlot = computed(() => draft.fermenterId !== null && draft.startWeek !== null && draft.durationWeeks !== null)
const endWeek = computed(() => (hasSlot.value ? addWeeks(draft.startWeek!, draft.durationWeeks!) : null))
const lastDay = computed(() => {
  if (!endWeek.value) return ''
  // The end week is exclusive, so the brew's last day is the Sunday before it.
  const d = new Date(`${endWeek.value}T00:00:00Z`)
  d.setUTCDate(d.getUTCDate() - 1)
  return formatDay(d)
})

const DAYS = ['Sun', 'Mon', 'Tue', 'Wed', 'Thu', 'Fri', 'Sat']
const MONTHS = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec']

/** "Mon 23 Nov 2026". Spelled out here so it reads the same whatever the browser's locale does with commas. */
function formatDay(d: Date): string {
  return `${DAYS[d.getUTCDay()]} ${d.getUTCDate()} ${MONTHS[d.getUTCMonth()]} ${d.getUTCFullYear()}`
}

function weekText(week: IsoDate): string {
  const { week: n } = isoWeekOf(week)
  return `W${String(n).padStart(2, '0')} · ${formatDay(new Date(`${week}T00:00:00Z`))}`
}

/** What this brew would overlap if saved as drafted. Updates as the slot fields change (B5). */
const overlapNotes = computed(() => {
  if (!hasSlot.value) return []
  const start = draft.startWeek!
  const end = endWeek.value!
  return props.allBrews
    .filter((b) => b.id !== props.brew?.id && b.fermenterId === draft.fermenterId && b.startWeek && b.endWeek && b.startWeek < end && start < b.endWeek)
    .map((b) => {
      const from = b.startWeek! > start ? b.startWeek! : start
      const fermenter = props.fermenters.find((f) => f.id === b.fermenterId)?.name ?? 'this fermenter'
      return `Overlaps ${b.name} in ${fermenter} (W${String(isoWeekOf(from).week).padStart(2, '0')})`
    })
})

function chooseFermenter(event: Event) {
  const value = (event.target as HTMLSelectElement).value
  if (value === '') {
    // Unscheduled clears the whole slot (all or nothing).
    draft.fermenterId = null
    draft.startWeek = null
    draft.durationWeeks = null
    return
  }
  draft.fermenterId = value
  // Choosing a fermenter again asks for a start week, defaulting to the current week.
  draft.startWeek ??= mondayOf(props.currentWeek)
  draft.durationWeeks ??= props.defaultDuration
}

function stepStart(weeks: number) {
  if (draft.startWeek) draft.startWeek = addWeeks(draft.startWeek, weeks)
}

function pickWeek(event: Event) {
  const value = (event.target as HTMLInputElement).value
  // Whatever day is picked, the start week is that week's Monday.
  if (/^\d{4}-\d{2}-\d{2}$/.test(value)) draft.startWeek = mondayOf(value)
}

function stepDuration(weeks: number) {
  if (draft.durationWeeks !== null) draft.durationWeeks = Math.max(1, draft.durationWeeks + weeks)
}

function fields(): BrewFields & { colour: string } {
  return {
    name: draft.name.trim(),
    style: draft.style.trim() || null,
    colour: draft.colour,
    volumeL: draft.volume.trim() === '' ? null : volumeToMetric(Number(draft.volume), system.value),
    notes: draft.notes.trim() || null,
    fermenterId: draft.fermenterId,
    startWeek: draft.startWeek,
    durationWeeks: draft.durationWeeks,
    bfBatchId: draft.bfBatchId,
    bfRecipeId: draft.bfRecipeId,
  }
}

function done() {
  submitted.value = true
  if (Object.keys(errors.value).length > 0) return
  emit('save', fields())
}

/** Closing keeps an edit (it was already previewed), but throws away a brew that was never created. */
/** Pressing outside the panel closes it and drops what was typed: nothing is saved. */
function discard() {
  emit('close')
}

function close() {
  if (!isNew.value && dirty.value && Object.keys(errors.value).length === 0) {
    emit('save', fields())
    return
  }
  emit('close')
}

// ---- The Brewfather link ----------------------------------------------------------------------------------------

/** What the linked batch and recipe are called, for display. They are looked up in the cached copy; a tag that is not there says so. */
const bfLabels = reactive<{ batch: string | null; recipe: string | null }>({ batch: null, recipe: null })
const picking = ref<'batch' | 'recipe' | null>(null)

async function describeLinks() {
  bfLabels.batch = null
  bfLabels.recipe = null
  if (draft.bfBatchId) {
    try {
      const b = (await brewfatherApi.batch(draft.bfBatchId)).batch
      bfLabels.batch = `#${b.batchNo} ${b.name}`
    } catch {
      bfLabels.batch = 'a batch that is no longer in the Brewfather copy'
    }
  }
  if (draft.bfRecipeId) {
    try {
      bfLabels.recipe = (await brewfatherApi.recipe(draft.bfRecipeId)).recipe.name
    } catch {
      bfLabels.recipe = 'a recipe that is no longer in the Brewfather copy'
    }
  }
}

function choose(item: { id: string; label: string }) {
  if (picking.value === 'batch') {
    draft.bfBatchId = item.id
    bfLabels.batch = item.label
  } else {
    draft.bfRecipeId = item.id
    bfLabels.recipe = item.label
  }
  picking.value = null
}

function unlink(kind: 'batch' | 'recipe') {
  if (kind === 'batch') {
    draft.bfBatchId = null
    bfLabels.batch = null
  } else {
    draft.bfRecipeId = null
    bfLabels.recipe = null
  }
}

function cancelChanges() {
  Object.assign(draft, original)
  void describeLinks()   // the Brewfather link is back, so its names are looked up again
  emit('draft', null)
  emit('cancelChanges')
}

watch(draft, () => emit('draft', { ...draft }), { deep: true, immediate: true })

onMounted(async () => {
  void describeLinks()
  await nextTick()
  nameInput.value?.focus()
  if (isNew.value) nameInput.value?.select()
})
</script>

<template>
  <Teleport to="body">
  <div class="editor-scrim" aria-hidden="true" />
  <aside v-close-on-outside="discard" class="editor" role="dialog" :aria-label="isNew ? 'New brew' : 'Edit brew'" @keydown.esc.stop="close">
    <header>
      <h2>{{ isNew ? 'New brew' : 'Edit brew' }}</h2>
      <button type="button" class="close" aria-label="Close" @click="close">✕</button>
    </header>

    <form novalidate @submit.prevent="done">
      <div class="field">
        <label for="brew-name">Name</label>
        <input
          id="brew-name"
          ref="nameInput"
          v-model="draft.name"
          required
          :aria-invalid="submitted && !!errors.name"
          :aria-describedby="submitted && errors.name ? 'brew-name-error' : undefined"
        />
        <span v-if="submitted && errors.name" id="brew-name-error" class="field-error">{{ errors.name }}</span>
      </div>

      <label>
        Style
        <input v-model="draft.style" />
      </label>

      <div class="field">
        <span class="label">Colour</span>
        <div class="colour-row">
          <ColourPicker v-model="draft.colour" />
          <span class="quick" aria-hidden="true">
            <span v-for="c in PALETTE.slice(0, 6)" :key="c" class="dot" :style="{ background: c }" />
          </span>
        </div>
      </div>

      <label>
        Fermenter
        <select :value="draft.fermenterId ?? ''" @change="chooseFermenter">
          <option value="">Unscheduled</option>
          <option v-for="f in fermenters" :key="f.id" :value="f.id">{{ f.name }}</option>
        </select>
      </label>

      <template v-if="hasSlot">
        <div class="field">
          <span class="label">Start week</span>
          <div class="stepper">
            <button type="button" aria-label="Previous week" @click="stepStart(-1)">◀</button>
            <span class="value" data-testid="start-week">{{ weekText(draft.startWeek!) }}</span>
            <button type="button" aria-label="Next week" @click="stepStart(1)">▶</button>
            <input type="date" aria-label="Pick a week" :value="draft.startWeek ?? ''" @change="pickWeek" />
          </div>
        </div>

        <div class="field">
          <span class="label">Duration</span>
          <div class="stepper">
            <button type="button" aria-label="Shorter" :disabled="draft.durationWeeks! <= 1" @click="stepDuration(-1)">−</button>
            <span class="value" data-testid="duration">{{ draft.durationWeeks }} week{{ draft.durationWeeks === 1 ? '' : 's' }}</span>
            <button type="button" aria-label="Longer" @click="stepDuration(1)">＋</button>
          </div>
        </div>

        <p class="ends" data-testid="ends">
          Ends <strong>{{ lastDay }}</strong> <span class="muted">(package by)</span>
        </p>
      </template>

      <div class="field">
        <label for="brew-volume">Volume ({{ volumeUnit }})</label>
        <input
          id="brew-volume"
          v-model="draft.volume"
          inputmode="decimal"
          :aria-invalid="submitted && !!errors.volume"
          :aria-describedby="submitted && errors.volume ? 'brew-volume-error' : undefined"
        />
        <span v-if="submitted && errors.volume" id="brew-volume-error" class="field-error">{{ errors.volume }}</span>
      </div>

      <ul v-if="overlapNotes.length" class="overlap" role="alert" data-testid="overlap-notice">
        <li v-for="n in overlapNotes" :key="n"><span aria-hidden="true">⚠</span> {{ n }}</li>
      </ul>

      <fieldset class="brewfather" aria-label="Brewfather">
        <legend>Brewfather</legend>
        <div class="link-row">
          <span class="what">Batch</span>
          <span v-if="draft.bfBatchId" class="linked" data-testid="linked-batch">{{ bfLabels.batch ?? 'Looking…' }}</span>
          <span v-else class="muted">Not linked</span>
          <button type="button" @click="picking = 'batch'">{{ draft.bfBatchId ? 'Change…' : 'Link a batch…' }}</button>
          <button v-if="draft.bfBatchId" type="button" aria-label="Unlink the batch" @click="unlink('batch')">Unlink</button>
        </div>
        <div class="link-row">
          <span class="what">Recipe</span>
          <span v-if="draft.bfRecipeId" class="linked" data-testid="linked-recipe">{{ bfLabels.recipe ?? 'Looking…' }}</span>
          <span v-else class="muted">Not linked</span>
          <button type="button" @click="picking = 'recipe'">{{ draft.bfRecipeId ? 'Change…' : 'Link a recipe…' }}</button>
          <button v-if="draft.bfRecipeId" type="button" aria-label="Unlink the recipe" @click="unlink('recipe')">Unlink</button>
        </div>
      </fieldset>

      <label>
        Notes
        <textarea v-model="draft.notes" rows="3" />
      </label>

      <footer>
        <template v-if="!isNew">
          <button type="button" class="danger" @click="emit('delete')">Delete</button>
          <button type="button" @click="emit('duplicate')">Duplicate</button>
          <button type="button" :disabled="!dirty" @click="cancelChanges">Cancel changes</button>
        </template>
        <button type="submit" class="primary">Done</button>
      </footer>
    </form>
    <BrewfatherPicker v-if="picking" :kind="picking" :current-brew-id="brew?.id ?? null" @choose="choose" @close="picking = null" />
  </aside>
  </Teleport>
</template>

<style scoped>
.brewfather {
  border: 1px solid var(--line);
  border-radius: 0.6rem;
  display: grid;
  gap: 0.35rem;
  padding: 0.4rem 0.75rem 0.6rem;
}
.link-row {
  display: flex;
  flex-wrap: wrap;
  gap: 0.4rem 0.6rem;
  align-items: center;
}
.link-row .what {
  width: 3.5rem;
  color: var(--muted);
}
.link-row .linked {
  flex: 1;
  font-weight: 600;
}

.editor-scrim {
  display: none;
}
.editor {
  position: fixed;
  top: 0;
  right: 0;
  bottom: 0;
  z-index: var(--z-drawer);
  width: min(24rem, 100vw);
  background: var(--surface);
  border-left: 1px solid var(--line-strong);
  box-shadow: -6px 0 24px rgb(0 0 0 / 0.2);
  display: flex;
  flex-direction: column;
  overflow-y: auto;
}
header {
  /* Stays at the top while the form scrolls, so the close button is always in reach. */
  position: sticky;
  top: 0;
  z-index: 1;
  flex: none;
  display: flex;
  align-items: center;
  justify-content: space-between;
  padding: 0.6rem 1rem;
  background: var(--surface);
  border-bottom: 1px solid var(--line);
}
h2 {
  margin: 0;
  font-size: 1.1rem;
}
.close {
  display: grid;
  place-items: center;
  width: 2.5rem;
  height: 2.5rem;
  padding: 0;
  border: none;
  border-radius: 50%;
  background: var(--surface-2);
  font-size: 1.1rem;
  line-height: 1;
}
.close:hover:not(:disabled) {
  background: var(--line);
}
form {
  display: grid;
  gap: 0.85rem;
  padding: 1rem;
}
label,
.field {
  display: grid;
  gap: 0.25rem;
}
.label {
  font-size: 0.9rem;
}
input,
select,
textarea {
  width: 100%;
}
textarea {
  padding: 0.4rem 0.6rem;
  background: var(--surface);
  border: 1px solid var(--line-strong);
  border-radius: 0.5rem;
  font: inherit;
  color: inherit;
}
.colour-row {
  display: flex;
  align-items: center;
  gap: 0.75rem;
}
.quick {
  display: flex;
  gap: 0.2rem;
}
.dot {
  width: 0.7rem;
  height: 0.7rem;
  border-radius: 50%;
}
.stepper {
  display: flex;
  align-items: center;
  gap: 0.4rem;
  flex-wrap: wrap;
}
.stepper .value {
  min-width: 9rem;
  text-align: center;
  font-variant-numeric: tabular-nums;
}
.stepper input[type='date'] {
  width: auto;
}
.ends {
  margin: 0;
}
.overlap {
  margin: 0;
  padding: 0.5rem 0.75rem;
  list-style: none;
  background: var(--warn-bg);
  color: var(--warn);
  border: 1px dashed var(--warn-line);
  border-radius: 0.5rem;
}
.brewfather {
  margin: 0;
  font-size: 0.85rem;
}
footer {
  display: flex;
  flex-wrap: wrap;
  gap: 0.5rem;
  justify-content: flex-end;
  padding-top: 0.5rem;
  border-top: 1px solid var(--line);
}
footer .danger {
  margin-right: auto;
}
@media (max-width: 48rem) {
  /* Phone and tablet portrait: a centred popup over a dimmed screen, never taller than what is visible (UI Design, section 6). */
  .editor-scrim {
    display: block;
    position: fixed;
    inset: 0;
    z-index: var(--z-drawer);
    background: rgb(8 12 18 / 0.5);
  }
  .editor {
    inset: 0;
    z-index: calc(var(--z-drawer) + 1);
    margin: auto;
    width: min(32rem, calc(100% - 1.5rem));
    height: fit-content;
    max-height: calc(100vh - 1.5rem);
    max-height: calc(100dvh - 1.5rem);
    border: 1px solid var(--line-strong);
    border-radius: 1rem;
    box-shadow: 0 20px 60px rgb(0 0 0 / 0.4);
    overscroll-behavior: contain;
  }
  button,
  input,
  select {
    min-height: 44px;
  }
}
</style>
