<script setup lang="ts">
import { vCloseOnOutside } from '../../shared/ui/closeOnOutside'
import { vFocusFirst } from '../../shared/ui/focusFirst'
import { computed, onMounted, ref } from 'vue'
import UnitDisplay from '../../shared/ui/UnitDisplay.vue'
import { kegsApi, type Keg, type KegFill, type KegLoan } from './kegsApi'
import { useKegStore } from './kegStore'

/**
 * One keg in detail: its fill history, newest first, and its loans (UI Design, keg screens). Opened by clicking a keg's name.
 * A fill or a loan can be opened from here to edit it.
 */
const props = defineProps<{ keg: Keg }>()
const emit = defineEmits<{ close: []; editFill: [fill: KegFill]; newFill: []; loan: [loan: KegLoan | null] }>()

const store = useKegStore()
const fills = ref<KegFill[]>([])
const loans = ref<KegLoan[]>([])
const loading = ref(true)
const failed = ref(false)

const openLoan = computed(() => loans.value.find((l) => !l.returnedOn) ?? null)
const pastLoans = computed(() => loans.value.filter((l) => l.returnedOn))

async function load() {
  loading.value = true
  try {
    ;[fills.value, loans.value] = await Promise.all([kegsApi.fillsOf(props.keg.id), kegsApi.loans({ kegId: props.keg.id })])
    failed.value = false
  } catch {
    failed.value = true
  } finally {
    loading.value = false
  }
}

function span(f: KegFill): string {
  const end = f.emptiedWeek ?? f.expectedEmptyWeek
  return end ? `${f.filledWeek} to ${end}` : `from ${f.filledWeek}`
}

defineExpose({ load })
onMounted(load)
</script>

<template>
  <aside class="panel" v-focus-first v-close-on-outside="() => emit('close')" role="dialog" :aria-label="`${keg.name} details`" @keydown.esc.stop="emit('close')">
    <header>
      <h2>{{ keg.name }}</h2>
      <button type="button" class="close" aria-label="Close" @click="emit('close')">✕</button>
    </header>
    <p class="muted">{{ keg.type }} · <UnitDisplay kind="volume" :value="keg.volumeL" /><template v-if="keg.retiredAt"> · retired</template></p>
    <p v-if="keg.notes" class="notes">{{ keg.notes }}</p>

    <p v-if="loading" class="muted">Loading…</p>
    <p v-else-if="failed" class="field-error" role="alert">Could not load this keg. <button type="button" @click="load">Retry</button></p>

    <template v-else>
      <section aria-label="Loan">
        <h3>Loan</h3>
        <div v-if="openLoan" class="loan" :class="{ overdue: openLoan.overdue }">
          <span>
            Out with <strong>{{ openLoan.borrower }}</strong> since {{ openLoan.dateOut }}, expected back {{ openLoan.expectedReturn }}
            <strong v-if="openLoan.overdue"> · overdue by {{ openLoan.daysOverdue }} day{{ openLoan.daysOverdue === 1 ? '' : 's' }}</strong>
          </span>
          <button type="button" @click="emit('loan', openLoan)">Open loan</button>
        </div>
        <template v-else>
          <p class="muted">Not on loan.</p>
          <button v-if="!keg.retiredAt" type="button" @click="emit('loan', null)">Loan out…</button>
        </template>
        <ul v-if="pastLoans.length" class="list" aria-label="Past loans">
          <li v-for="l in pastLoans" :key="l.id">
            {{ l.borrower }} <span class="muted">{{ l.dateOut }} to {{ l.returnedOn }}</span>
          </li>
        </ul>
      </section>

      <section aria-label="Fill history">
        <h3>Fill history</h3>
        <button v-if="!keg.retiredAt" type="button" @click="emit('newFill')">Record a fill…</button>
        <p v-if="fills.length === 0" class="muted">Nothing has been in this keg yet.</p>
        <ul v-else class="list">
          <li v-for="f in fills" :key="f.id">
            <button type="button" class="fill" @click="emit('editFill', f)">
              <span class="swatch" :style="{ background: f.colour ?? 'var(--line-strong)' }" aria-hidden="true" />
              <span class="beer">{{ f.beer }}</span>
              <span class="muted">{{ span(f) }} · <UnitDisplay kind="volume" :value="f.volumeL" /> · {{ f.status }}</span>
            </button>
          </li>
        </ul>
      </section>
    </template>
    <span v-if="store.busy" class="sr-only">Saving…</span>
  </aside>
</template>

<style scoped>
.panel {
  position: fixed;
  top: 0;
  right: 0;
  bottom: 0;
  width: min(28rem, 100vw);
  z-index: var(--z-drawer);
  background: var(--surface);
  border-left: 1px solid var(--line-strong);
  box-shadow: -4px 0 18px rgb(0 0 0 / 0.2);
  padding: 1rem;
  overflow-y: auto;
  display: grid;
  align-content: start;
  gap: 0.6rem;
}
header {
  display: flex;
  align-items: center;
  justify-content: space-between;
}
h2,
h3,
p {
  margin: 0;
}
h3 {
  margin-bottom: 0.4rem;
}
.close {
  border: none;
  background: transparent;
}
.notes {
  white-space: pre-wrap;
}
section {
  display: grid;
  gap: 0.5rem;
  justify-items: start;
  border-top: 1px solid var(--line);
  padding-top: 0.6rem;
}
.loan {
  display: grid;
  gap: 0.5rem;
  justify-items: start;
  padding: 0.5rem 0.75rem;
  border: 1px solid var(--line);
  border-radius: 0.6rem;
  width: 100%;
  box-sizing: border-box;
}
.loan.overdue {
  border-color: var(--warn-line);
  background: var(--warn-bg);
  color: var(--warn);
}
.list {
  list-style: none;
  margin: 0;
  padding: 0;
  display: grid;
  gap: 0.35rem;
  width: 100%;
}
.fill {
  width: 100%;
  display: grid;
  grid-template-columns: auto 1fr;
  gap: 0.1rem 0.6rem;
  text-align: left;
  align-items: center;
}
.fill .muted {
  grid-column: 2;
  font-size: 0.85rem;
}
.swatch {
  width: 0.9rem;
  height: 0.9rem;
  border-radius: 50%;
  grid-row: 1 / span 2;
  border: 1px solid var(--line-strong);
}
.beer {
  font-weight: 600;
}
.sr-only {
  position: absolute;
  width: 1px;
  height: 1px;
  overflow: hidden;
  clip: rect(0 0 0 0);
}
@media (max-width: 40rem) {
  button {
    min-height: 44px;
  }
}
</style>
