<script setup lang="ts">
import { computed, reactive, ref, watch } from 'vue'
import { ApiError, NetworkError } from '../../shared/api/errors'
import DataTransferPanel from './DataTransferPanel.vue'
import {
  RANGE_OPTIONS,
  THEME_OPTIONS,
  UNIT_OPTIONS,
  changedSettings,
  validateSettings,
  type Settings,
} from './settings'
import { useSettingsStore } from './settingsStore'

const store = useSettingsStore()

const draft = ref<Settings | null>(null)
const errors = reactive<Record<string, string>>({})
const saving = ref(false)
const saved = ref(false)
const failure = ref('')

// Start from the saved values, and again whenever they change (after a save or an import).
watch(
  () => store.settings,
  (value) => {
    draft.value = value ? (JSON.parse(JSON.stringify(value)) as Settings) : null
  },
  { immediate: true },
)

const changes = computed(() => (store.settings && draft.value ? changedSettings(store.settings, draft.value) : {}))
const hasChanges = computed(() => Object.keys(changes.value).length > 0)
const timeZones = computed(() => {
  try {
    return (Intl as unknown as { supportedValuesOf?: (key: string) => string[] }).supportedValuesOf?.('timeZone') ?? []
  } catch {
    return []
  }
})

function clearErrors() {
  for (const key of Object.keys(errors)) delete errors[key]
}

async function save() {
  saved.value = false
  failure.value = ''
  clearErrors()
  const found = validateSettings(changes.value)
  Object.assign(errors, found)
  if (Object.keys(found).length > 0) return

  saving.value = true
  try {
    await store.update(changes.value)
    saved.value = true
  } catch (error) {
    if (error instanceof ApiError) {
      // The server's field messages are keyed by setting key, the same names used here.
      for (const [field, messages] of Object.entries(error.errors)) errors[field] = messages[0] ?? ''
      failure.value = Object.keys(error.errors).length ? '' : error.message
    } else if (error instanceof NetworkError) {
      failure.value = 'Cannot reach BrewTrack, so nothing was saved.'
    } else {
      throw error
    }
  } finally {
    saving.value = false
  }
}

function reset() {
  clearErrors()
  saved.value = false
  failure.value = ''
  draft.value = store.settings ? (JSON.parse(JSON.stringify(store.settings)) as Settings) : null
}
</script>

<template>
  <section class="page">
    <h1>Settings</h1>

    <p v-if="!draft" class="muted">Loading settings…</p>

    <form v-else class="card form" novalidate @submit.prevent="save">
      <div class="field">
        <label for="units">Units</label>
        <select id="units" v-model="draft['units.system']">
          <option v-for="o in UNIT_OPTIONS" :key="o.value" :value="o.value">{{ o.label }}</option>
        </select>
        <p v-if="errors['units.system']" class="field-error">{{ errors['units.system'] }}</p>
      </div>

      <div class="field">
        <label for="theme">Theme</label>
        <select id="theme" v-model="draft['ui.theme']">
          <option v-for="o in THEME_OPTIONS" :key="o.value" :value="o.value">{{ o.label }}</option>
        </select>
        <p v-if="errors['ui.theme']" class="field-error">{{ errors['ui.theme'] }}</p>
      </div>

      <div class="field">
        <label for="zone">Time zone</label>
        <input id="zone" v-model="draft['time.zone']" list="zones" autocomplete="off" />
        <datalist id="zones">
          <option v-for="zone in timeZones" :key="zone" :value="zone" />
        </datalist>
        <p v-if="errors['time.zone']" class="field-error">{{ errors['time.zone'] }}</p>
      </div>

      <div class="field">
        <label for="range">Calendar range</label>
        <select id="range" v-model="draft['calendar.default_range']">
          <option v-for="o in RANGE_OPTIONS" :key="o.value" :value="o.value">{{ o.label }}</option>
        </select>
        <p v-if="errors['calendar.default_range']" class="field-error">{{ errors['calendar.default_range'] }}</p>
      </div>

      <div class="field">
        <label for="duration">Default brew length (weeks)</label>
        <input id="duration" v-model.number="draft['calendar.default_duration_weeks']" type="number" />
        <p v-if="errors['calendar.default_duration_weeks']" class="field-error">
          {{ errors['calendar.default_duration_weeks'] }}
        </p>
      </div>

      <div class="field">
        <label for="sync">Sync interval (minutes)</label>
        <input id="sync" v-model.number="draft['sync.interval_minutes']" type="number" />
        <p v-if="errors['sync.interval_minutes']" class="field-error">{{ errors['sync.interval_minutes'] }}</p>
      </div>

      <div class="field">
        <label for="condition">Condition-by lead (weeks before shipping)</label>
        <input id="condition" v-model.number="draft['competition.condition_lead_weeks']" type="number" />
        <p v-if="errors['competition.condition_lead_weeks']" class="field-error">
          {{ errors['competition.condition_lead_weeks'] }}
        </p>
      </div>

      <div class="field">
        <label for="brew-lead">Brew-by lead (weeks before condition-by)</label>
        <input id="brew-lead" v-model.number="draft['competition.brew_lead_weeks']" type="number" />
        <p v-if="errors['competition.brew_lead_weeks']" class="field-error">
          {{ errors['competition.brew_lead_weeks'] }}
        </p>
      </div>

      <fieldset class="field">
        <legend>Brewer of the Year points</legend>
        <div class="points">
          <label>Gold <input v-model.number="draft['competition.boty_points'].gold" type="number" aria-label="Gold points" /></label>
          <label>Silver <input v-model.number="draft['competition.boty_points'].silver" type="number" aria-label="Silver points" /></label>
          <label>Bronze <input v-model.number="draft['competition.boty_points'].bronze" type="number" aria-label="Bronze points" /></label>
        </div>
        <p v-for="medal in ['gold', 'silver', 'bronze']" :key="medal" class="field-error">
          {{ errors[`competition.boty_points.${medal}`] }}
        </p>
        <p v-if="errors['competition.boty_points']" class="field-error">{{ errors['competition.boty_points'] }}</p>
      </fieldset>

      <div class="field">
        <label for="lead-days">Deadline reminder (days before)</label>
        <input id="lead-days" v-model.number="draft['notifications.lead_days']" type="number" />
        <p v-if="errors['notifications.lead_days']" class="field-error">{{ errors['notifications.lead_days'] }}</p>
      </div>

      <div class="field">
        <label for="order-lead">Order ingredients (weeks before they run short)</label>
        <input id="order-lead" v-model.number="draft['planning.order_lead_weeks']" type="number" />
        <p v-if="errors['planning.order_lead_weeks']" class="field-error">{{ errors['planning.order_lead_weeks'] }}</p>
      </div>

      <p v-if="failure" class="field-error" role="alert">{{ failure }}</p>
      <p v-if="saved" class="saved" role="status">Settings saved.</p>

      <div class="actions">
        <button type="submit" class="primary" :disabled="saving || !hasChanges">Save changes</button>
        <button type="button" :disabled="saving || !hasChanges" @click="reset">Discard changes</button>
      </div>
    </form>

    <DataTransferPanel />
  </section>
</template>

<style scoped>
.form {
  display: grid;
  gap: 1rem;
}
.field {
  display: grid;
  gap: 0.25rem;
  border: 0;
  padding: 0;
  margin: 0;
}
.field label,
.field legend {
  font-weight: 600;
}
.points {
  display: flex;
  gap: 1rem;
  flex-wrap: wrap;
}
.points label {
  font-weight: 400;
}
.points input {
  width: 5rem;
}
.actions {
  display: flex;
  gap: 0.75rem;
}
.saved {
  color: var(--accent);
  margin: 0;
}
</style>
