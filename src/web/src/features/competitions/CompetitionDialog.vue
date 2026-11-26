<script setup lang="ts">
import { vFocusFirst } from '../../shared/ui/focusFirst'
import { computed, onMounted, reactive, ref } from 'vue'
import { useSettingsStore } from '../settings/settingsStore'
import type { Competition } from './competitionsApi'
import { useCompetitionStore } from './competitionStore'
import CategoriesEditor, { type CategoryDraft } from './CategoriesEditor.vue'
import { proposeChain } from './deadlines'

/**
 * Add or edit a competition. The brew-by and condition-by dates are proposed from the shipping deadline (V6). Typing a date
 * marks it as edited, and an edited date is never recalculated; "Reset to proposed" hands it back (V21).
 */
const props = defineProps<{ competition?: Competition | null }>()
const emit = defineEmits<{ close: [] }>()

const store = useCompetitionStore()
const settings = useSettingsStore()
const submitted = ref(false)

const c = props.competition
const form = reactive({
  name: c?.name ?? '',
  location: c?.location ?? '',
  website: c?.website ?? '',
  entryFee: c?.entryFee != null ? String(c.entryFee) : '',
  feeCurrency: c?.feeCurrency ?? '',
  maxEntries: c?.maxEntries != null ? String(c.maxEntries) : '',
  shippingDetails: c?.shippingDetails ?? '',
  eligibleStyles: c?.eligibleStyles ?? '',
  entryDeadline: (c?.entryDeadline as string | null) ?? '',
  judgingDate: (c?.judgingDate as string | null) ?? '',
  shippingDeadline: (c?.shippingDeadline as string | null) ?? '',
  countsTowardBoty: c?.countsTowardBoty ?? true,
  notes: c?.notes ?? '',
})
const categories = ref<CategoryDraft[]>((c?.categories ?? []).map((x) => ({ name: x.name, styles: [...x.styles] })))

/** The dates the user typed. Null means "use the proposed date". */
const manualCondition = ref<string | null>(c?.conditionByIsManual ? ((c.conditionBy as string | null) ?? null) : null)
const manualBrew = ref<string | null>(c?.brewByIsManual ? ((c.brewBy as string | null) ?? null) : null)

onMounted(() => {
  if (!settings.settings) void settings.load().catch(() => undefined)
})

const chain = computed(() =>
  proposeChain(
    form.shippingDeadline || null,
    settings.settings?.['competition.condition_lead_weeks'] ?? 3,
    settings.settings?.['competition.brew_lead_weeks'] ?? 3,
    manualCondition.value,
    manualBrew.value,
  ),
)

const conditionValue = computed({
  get: () => chain.value.conditionBy ?? '',
  set: (value: string) => (manualCondition.value = value || null),
})
const brewValue = computed({
  get: () => chain.value.brewBy ?? '',
  set: (value: string) => (manualBrew.value = value || null),
})

const errors = computed(() => {
  const result: Record<string, string> = {}
  if (!form.name.trim()) result.name = 'Give the competition a name.'
  if (form.website.trim() && !/^https?:\/\/\S+$/i.test(form.website.trim())) result.website = 'Use a web address starting with http:// or https://.'
  if (form.entryFee.trim() && !(Number(form.entryFee) >= 0)) result.entryFee = 'Use an amount of 0 or more.'
  if (form.feeCurrency.trim() && !/^[A-Za-z]{3}$/.test(form.feeCurrency.trim())) result.feeCurrency = 'Use a three-letter code, such as AUD.'
  if (form.maxEntries.trim() && !(Number.isInteger(Number(form.maxEntries)) && Number(form.maxEntries) >= 1)) result.maxEntries = 'Use a whole number of 1 or more.'
  if (categories.value.some((x) => !x.name.trim())) result.categories = 'Give every category a name, or remove it.'
  else if (new Set(categories.value.map((x) => x.name.trim().toLowerCase())).size < categories.value.length) result.categories = 'Each category needs its own name.'
  return result
})

function fields() {
  return {
    name: form.name.trim(),
    location: form.location.trim() || null,
    website: form.website.trim() || null,
    entryFee: form.entryFee.trim() ? Number(form.entryFee) : null,
    feeCurrency: form.feeCurrency.trim() ? form.feeCurrency.trim().toUpperCase() : null,
    maxEntries: form.maxEntries.trim() ? Number(form.maxEntries) : null,
    shippingDetails: form.shippingDetails.trim() || null,
    eligibleStyles: form.eligibleStyles.trim() || null,
    categories: categories.value.map((x) => ({ name: x.name.trim(), styles: x.styles })),
    entryDeadline: form.entryDeadline || null,
    judgingDate: form.judgingDate || null,
    shippingDeadline: form.shippingDeadline || null,
    conditionBy: manualCondition.value,
    brewBy: manualBrew.value,
    countsTowardBoty: form.countsTowardBoty,
    notes: form.notes.trim() || null,
  }
}

async function save() {
  submitted.value = true
  if (Object.keys(errors.value).length > 0) return
  const result = props.competition ? await store.updateCompetition(props.competition, fields()) : await store.createCompetition(fields())
  if (result) emit('close')
}
</script>

<template>
  <div class="backdrop" @click.self="emit('close')">
    <div class="modal" v-focus-first role="dialog" aria-modal="true" :aria-label="competition ? 'Edit competition' : 'Add competition'" @keydown.esc.stop="emit('close')">
      <header>
        <h2>{{ competition ? 'Edit competition' : 'Add competition' }}</h2>
        <button type="button" class="close" aria-label="Close" @click="emit('close')">✕</button>
      </header>

      <form class="form" novalidate @submit.prevent="save">
        <label>
          Name
          <input v-model="form.name" :aria-invalid="submitted && !!errors.name" />
          <span v-if="submitted && errors.name" class="field-error">{{ errors.name }}</span>
        </label>
        <div class="two">
          <label>
            Location
            <input v-model="form.location" />
          </label>
          <label>
            Website
            <input v-model="form.website" inputmode="url" :aria-invalid="submitted && !!errors.website" />
            <span v-if="submitted && errors.website" class="field-error">{{ errors.website }}</span>
          </label>
        </div>

        <fieldset>
          <legend>Dates</legend>
          <div class="two">
            <label>
              Entries close
              <input v-model="form.entryDeadline" type="date" />
            </label>
            <label>
              Judging
              <input v-model="form.judgingDate" type="date" />
            </label>
          </div>
          <label>
            Shipping (drop-off) deadline
            <input v-model="form.shippingDeadline" type="date" />
          </label>
          <div class="two">
            <div class="field">
              <label>
                Condition by
                <input v-model="conditionValue" type="date" :disabled="!form.shippingDeadline && !manualCondition" />
              </label>
              <span class="note">
                <span v-if="manualCondition" class="badge">Edited</span>
                <span v-else class="muted">Proposed</span>
                <button v-if="manualCondition" type="button" class="link" @click="manualCondition = null">Reset to proposed</button>
              </span>
            </div>
            <div class="field">
              <label>
                Brew by
                <input v-model="brewValue" type="date" :disabled="!conditionValue && !manualBrew" />
              </label>
              <span class="note">
                <span v-if="manualBrew" class="badge">Edited</span>
                <span v-else class="muted">Proposed</span>
                <button v-if="manualBrew" type="button" class="link" @click="manualBrew = null">Reset to proposed</button>
              </span>
            </div>
          </div>
        </fieldset>

        <div class="two">
          <label>
            Entry fee
            <input v-model="form.entryFee" inputmode="decimal" :aria-invalid="submitted && !!errors.entryFee" />
            <span v-if="submitted && errors.entryFee" class="field-error">{{ errors.entryFee }}</span>
          </label>
          <label>
            Currency
            <input v-model="form.feeCurrency" maxlength="3" placeholder="AUD" :aria-invalid="submitted && !!errors.feeCurrency" />
            <span v-if="submitted && errors.feeCurrency" class="field-error">{{ errors.feeCurrency }}</span>
          </label>
        </div>
        <label>
          Entries allowed
          <input v-model="form.maxEntries" inputmode="numeric" :aria-invalid="submitted && !!errors.maxEntries" />
          <span v-if="submitted && errors.maxEntries" class="field-error">{{ errors.maxEntries }}</span>
        </label>
        <CategoriesEditor v-model="categories" />
        <span v-if="submitted && errors.categories" class="field-error">{{ errors.categories }}</span>
        <label>
          Eligibility notes
          <textarea v-model="form.eligibleStyles" rows="2" />
        </label>
        <label>
          Shipping details
          <textarea v-model="form.shippingDetails" rows="2" />
        </label>
        <label class="check">
          <input v-model="form.countsTowardBoty" type="checkbox" />
          Counts towards Brewer of the Year
        </label>
        <label>
          Notes
          <textarea v-model="form.notes" rows="2" />
        </label>

        <div class="row">
          <span class="spacer" />
          <button type="button" @click="emit('close')">Cancel</button>
          <button type="submit" class="primary">{{ competition ? 'Save' : 'Add competition' }}</button>
        </div>
      </form>
    </div>
  </div>
</template>

<style scoped>
.backdrop {
  position: fixed;
  inset: 0;
  z-index: 62;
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
  overflow-x: hidden;   /* never scroll sideways: wide content wraps instead */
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
  grid-template-columns: minmax(0, 1fr);
  gap: 0.6rem;
}
label {
  display: grid;
  gap: 0.2rem;
  min-width: 0;
}
.form input:not([type='checkbox']):not([type='radio']),
.form textarea,
.form select {
  width: 100%;
  min-width: 0;
  box-sizing: border-box;
}
.check {
  display: flex;
  align-items: center;
  gap: 0.5rem;
}
.two {
  display: grid;
  grid-template-columns: repeat(2, minmax(0, 1fr));
  gap: 0.6rem;
}
fieldset {
  min-width: 0;
  display: grid;
  gap: 0.6rem;
  border: 1px solid var(--line);
  border-radius: 0.6rem;
  padding: 0.6rem 0.75rem;
}
legend {
  padding: 0 0.35rem;
  color: var(--muted);
}
.field {
  display: grid;
  gap: 0.2rem;
}
.note {
  display: flex;
  gap: 0.5rem;
  align-items: center;
  font-size: 0.85rem;
}
.badge {
  background: var(--accent-soft);
  color: var(--accent);
  border-radius: 0.4rem;
  padding: 0 0.4rem;
  font-weight: 600;
}
.link {
  border: none;
  background: transparent;
  color: var(--accent);
  padding: 0;
  text-decoration: underline;
}
.row {
  display: flex;
  gap: 0.5rem;
  align-items: center;
  position: sticky;
  bottom: -1rem;
  padding: 0.6rem 0;
  background: var(--surface);
  border-top: 1px solid var(--line);
}
.spacer {
  flex: 1;
}
@media (max-width: 40rem) {
  .backdrop {
    padding: 0;
    align-items: end;
  }
  .modal {
    width: 100%;
    border-radius: 0.9rem 0.9rem 0 0;
  }
  .two {
    grid-template-columns: minmax(0, 1fr);
  }
}
</style>
