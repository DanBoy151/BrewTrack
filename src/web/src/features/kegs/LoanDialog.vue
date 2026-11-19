<script setup lang="ts">
import { vFocusFirst } from '../../shared/ui/focusFirst'
import { computed, reactive, ref } from 'vue'
import { addWeeks, type IsoDate } from '../../shared/isoWeek'
import { browserToday } from '../brews/calendarStore'
import type { Keg, KegLoan } from './kegsApi'
import { useKegStore } from './kegStore'

/**
 * Loan a keg out, edit a loan, or mark it returned (UI Design, keg screens). A loan that is still out past its expected
 * return date is shown as overdue. Loans are never deleted, so the history of who had a keg stays.
 */
const props = defineProps<{ keg: Keg; loan?: KegLoan | null }>()
const emit = defineEmits<{ close: [] }>()

const store = useKegStore()
const submitted = ref(false)
const returning = ref(false)
const returnedOn = ref<string>(browserToday())

const open = computed(() => props.loan && !props.loan.returnedOn)

function initial() {
  const l = props.loan
  if (l) return { borrower: l.borrower, dateOut: l.dateOut as string, expectedReturn: l.expectedReturn as string, notes: l.notes ?? '' }
  const today: IsoDate = browserToday()
  return { borrower: '', dateOut: today as string, expectedReturn: addWeeks(today, 3) as string, notes: '' }
}
const form = reactive(initial())

const errors = computed(() => {
  const result: Record<string, string> = {}
  if (!form.borrower.trim()) result.borrower = 'Who has the keg?'
  if (!form.dateOut) result.dateOut = 'Choose the date it went out.'
  if (!form.expectedReturn) result.expectedReturn = 'Choose when it should come back.'
  else if (form.dateOut && form.expectedReturn < form.dateOut) result.expectedReturn = 'Cannot be before the date it went out.'
  return result
})

function fields() {
  return { borrower: form.borrower.trim(), dateOut: form.dateOut, expectedReturn: form.expectedReturn, notes: form.notes.trim() || null }
}

async function save() {
  submitted.value = true
  if (Object.keys(errors.value).length > 0) return
  const result = props.loan ? await store.updateLoan(props.loan, fields()) : await store.loanKeg(props.keg, fields())
  if (result) emit('close')
}

async function markReturned() {
  if (!props.loan) return
  if (!returning.value) {
    returning.value = true
    return
  }
  if (await store.returnLoan(props.loan, returnedOn.value || null)) emit('close')
}
</script>

<template>
  <div class="backdrop" @click.self="emit('close')">
    <div class="modal" v-focus-first role="dialog" aria-modal="true" :aria-label="loan ? 'Keg loan' : 'Loan keg'" @keydown.esc.stop="emit('close')">
      <header>
        <h2>{{ loan ? 'Loan' : 'Loan out' }} <span class="muted">· {{ keg.name }}</span></h2>
        <button type="button" class="close" aria-label="Close" @click="emit('close')">✕</button>
      </header>

      <p v-if="loan?.overdue" class="overdue" role="status">
        Overdue by {{ loan.daysOverdue }} day{{ loan.daysOverdue === 1 ? '' : 's' }}.
      </p>
      <p v-else-if="loan?.returnedOn" class="muted">Returned on {{ loan.returnedOn }}.</p>

      <form class="form" novalidate @submit.prevent="save">
        <label>
          Borrower
          <input v-model="form.borrower" :aria-invalid="submitted && !!errors.borrower" />
          <span v-if="submitted && errors.borrower" class="field-error">{{ errors.borrower }}</span>
        </label>
        <label>
          Date out
          <input v-model="form.dateOut" type="date" :aria-invalid="submitted && !!errors.dateOut" />
          <span v-if="submitted && errors.dateOut" class="field-error">{{ errors.dateOut }}</span>
        </label>
        <label>
          Expected back
          <input v-model="form.expectedReturn" type="date" :aria-invalid="submitted && !!errors.expectedReturn" />
          <span v-if="submitted && errors.expectedReturn" class="field-error">{{ errors.expectedReturn }}</span>
        </label>
        <label>
          Notes
          <textarea v-model="form.notes" rows="2" />
        </label>

        <label v-if="returning" class="returned">
          Returned on
          <input v-model="returnedOn" type="date" />
        </label>

        <div class="row">
          <button v-if="open" type="button" @click="markReturned">{{ returning ? 'Confirm return' : 'Mark returned' }}</button>
          <span class="spacer" />
          <button type="button" @click="emit('close')">Cancel</button>
          <button type="submit" class="primary">{{ loan ? 'Save' : 'Loan out' }}</button>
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
  width: min(26rem, 100%);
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
.overdue {
  margin: 0;
  padding: 0.5rem 0.75rem;
  border: 1px solid var(--warn-line);
  background: var(--warn-bg);
  color: var(--warn);
  border-radius: 0.6rem;
  font-weight: 600;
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
  input {
    min-height: 44px;
  }
}
</style>
