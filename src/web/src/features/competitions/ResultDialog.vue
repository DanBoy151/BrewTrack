<script setup lang="ts">
import { vFocusFirst } from '../../shared/ui/focusFirst'
import { computed, reactive, ref } from 'vue'
import type { CompetitionEntry, Medal } from './competitionsApi'
import { useCompetitionStore } from './competitionStore'

/**
 * Record how an entry did: a medal, a placing or a score, and the judges' notes. Scoresheet PDFs stay where they are kept
 * (Google Drive, V7), so this takes links to them, any number per entry (C7).
 */
const props = defineProps<{ entry: CompetitionEntry }>()
const emit = defineEmits<{ close: [] }>()

const store = useCompetitionStore()
const submitted = ref(false)
const form = reactive({
  medal: (props.entry.medal ?? '') as Medal | '',
  placing: props.entry.placing != null ? String(props.entry.placing) : '',
  score: props.entry.score != null ? String(props.entry.score) : '',
  resultNotes: props.entry.resultNotes ?? '',
})
const link = reactive({ url: '', title: '' })
const linkSubmitted = ref(false)

/** The entry as the store holds it now, so a link added here shows up in the list without closing the dialog. */
const current = computed(() => store.entries.find((e) => e.id === props.entry.id) ?? props.entry)

const errors = computed(() => {
  const result: Record<string, string> = {}
  if (form.placing.trim() && !(Number.isInteger(Number(form.placing)) && Number(form.placing) >= 1)) result.placing = 'Use a whole number of 1 or more.'
  if (form.score.trim() && !(Number(form.score) >= 0 && Number(form.score) <= 100)) result.score = 'Use a score from 0 to 100.'
  return result
})
const linkError = computed(() => (/^https?:\/\/\S+$/i.test(link.url.trim()) ? '' : 'Use a web address starting with http:// or https://.'))

async function save() {
  submitted.value = true
  if (Object.keys(errors.value).length > 0) return
  const result = await store.recordResult(current.value, {
    medal: form.medal || null,
    placing: form.placing.trim() ? Number(form.placing) : null,
    score: form.score.trim() ? Number(form.score) : null,
    resultNotes: form.resultNotes.trim() || null,
  })
  if (result) emit('close')
}

async function addLink() {
  linkSubmitted.value = true
  if (linkError.value) return
  if (await store.addScoresheet(current.value.id, link.url.trim(), link.title.trim() || null)) {
    link.url = ''
    link.title = ''
    linkSubmitted.value = false
  }
}
</script>

<template>
  <div class="backdrop" @click.self="emit('close')">
    <div class="modal" v-focus-first role="dialog" aria-modal="true" aria-label="Result" @keydown.esc.stop="emit('close')">
      <header>
        <h2>Result <span class="muted">· {{ entry.brewName }}, {{ entry.competitionName }}</span></h2>
        <button type="button" class="close" aria-label="Close" @click="emit('close')">✕</button>
      </header>

      <form class="form" novalidate @submit.prevent="save">
        <label>
          Medal
          <select v-model="form.medal">
            <option value="">No medal</option>
            <option value="gold">Gold</option>
            <option value="silver">Silver</option>
            <option value="bronze">Bronze</option>
          </select>
        </label>
        <div class="two">
          <label>
            Placing
            <input v-model="form.placing" inputmode="numeric" :aria-invalid="submitted && !!errors.placing" />
            <span v-if="submitted && errors.placing" class="field-error">{{ errors.placing }}</span>
          </label>
          <label>
            Score
            <input v-model="form.score" inputmode="decimal" :aria-invalid="submitted && !!errors.score" />
            <span v-if="submitted && errors.score" class="field-error">{{ errors.score }}</span>
          </label>
        </div>
        <label>
          Judges' notes
          <textarea v-model="form.resultNotes" rows="3" />
        </label>
        <p class="muted hint">Leave everything empty to clear the result.</p>
        <div class="row">
          <span class="spacer" />
          <button type="button" @click="emit('close')">Cancel</button>
          <button type="submit" class="primary">Save result</button>
        </div>
      </form>

      <section aria-label="Scoresheets">
        <h3>Scoresheets</h3>
        <p v-if="current.scoresheets.length === 0" class="muted">No scoresheet links yet.</p>
        <ul v-else class="sheets">
          <li v-for="s in current.scoresheets" :key="s.id">
            <a :href="s.url" target="_blank" rel="noopener noreferrer">{{ s.title || s.url }}</a>
            <button type="button" :aria-label="`Remove ${s.title || s.url}`" @click="store.removeScoresheet(s.id)">Remove</button>
          </li>
        </ul>
        <form class="form" novalidate @submit.prevent="addLink">
          <label>
            Link to a scoresheet
            <input v-model="link.url" inputmode="url" placeholder="https://drive.google.com/…" :aria-invalid="linkSubmitted && !!linkError" />
          </label>
          <span v-if="linkSubmitted && linkError" class="field-error">{{ linkError }}</span>
          <label>
            Title
            <input v-model="link.title" placeholder="Judge 1" />
          </label>
          <div class="row"><button type="submit">Add link</button></div>
        </form>
      </section>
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
  width: min(28rem, 100%);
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
h3 {
  margin: 0.25rem 0;
  font-size: 1rem;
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
.two {
  display: grid;
  grid-template-columns: 1fr 1fr;
  gap: 0.6rem;
}
.hint {
  margin: 0;
}
.sheets {
  list-style: none;
  margin: 0 0 0.5rem;
  padding: 0;
  display: grid;
  gap: 0.35rem;
}
.sheets li {
  display: flex;
  justify-content: space-between;
  gap: 0.5rem;
  align-items: center;
}
.sheets a {
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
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
    align-items: end;
  }
  .modal {
    width: 100%;
    border-radius: 0.9rem 0.9rem 0 0;
  }
  .two {
    grid-template-columns: 1fr;
  }
}
</style>
