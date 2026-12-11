<script setup lang="ts">
import { computed, onMounted, ref } from 'vue'
import PageHeader from '../../shared/ui/PageHeader.vue'
import SessionToasts from '../../shared/ui/SessionToasts.vue'
import StatusChip from '../../shared/ui/StatusChip.vue'
import { browserToday } from '../brews/calendarStore'
import UndoBar from '../brews/UndoBar.vue'
import CompetitionDialog from './CompetitionDialog.vue'
import EntryDialog from './EntryDialog.vue'
import ResultDialog from './ResultDialog.vue'
import type { Competition, CompetitionEntry } from './competitionsApi'
import { dateSteps, nextDateLine } from './competitionDates'
import { useCompetitionStore } from './competitionStore'
import { MEDAL_LABEL } from './deadlines'

/** Competitions, entries and results, the medal tally and Brewer of the Year (Implementation Plan, stage 4). */
const store = useCompetitionStore()
const editing = ref<Competition | null>(null)
const adding = ref(false)
const entering = ref<Competition | null>(null)
const resulting = ref<CompetitionEntry | null>(null)
/** The competitions whose categories and styles are showing. They start folded away so a card stays short. */
const showCategories = ref(new Set<string>())

function toggleCategories(id: string) {
  const next = new Set(showCategories.value)
  if (!next.delete(id)) next.add(id)
  showCategories.value = next
}

onMounted(() => void store.load())

const today = browserToday()
const subtitle = computed(() => (store.loaded ? nextDateLine(store.competitions, today) : undefined))

const noCompetitions = computed(() => store.loaded && store.competitions.length === 0)
const tallyYearValue = computed({
  get: () => (store.tallyYear === null ? 'all' : String(store.tallyYear)),
  set: (value: string) => void store.setTallyYear(value === 'all' ? null : Number(value)),
})
const tallyCompetitionValue = computed({
  get: () => store.tallyCompetitionId ?? '',
  set: (value: string) => void store.setTallyCompetition(value || null),
})
const botyYears = computed(() => store.boty?.years ?? [store.botyYear])

function dateText(value: string | null | undefined): string {
  if (!value) return '—'
  return new Date(`${value}T00:00:00Z`).toLocaleDateString('en-GB', { day: 'numeric', month: 'short', year: 'numeric', timeZone: 'UTC' })
}

function medalClass(medal: string | null | undefined): string {
  return medal ? `medal ${medal}` : 'medal none'
}
</script>

<template>
  <section class="page" aria-label="Competitions">
    <PageHeader title="Competitions" :subtitle="subtitle">
      <template #actions>
        <UndoBar :can-undo="store.canUndo" :can-redo="store.canRedo" @undo="store.undo()" @redo="store.redo()" />
        <label class="check">
          <input type="checkbox" :checked="store.showArchived" @change="store.setShowArchived(($event.target as HTMLInputElement).checked)" />
          Show archived
        </label>
        <button type="button" class="primary" @click="adding = true">＋ Add competition</button>
      </template>
    </PageHeader>

    <div v-if="store.loadError" class="banner" role="alert">
      <span>{{ store.loadError }}</span>
      <button type="button" @click="store.load()">Retry</button>
    </div>

    <div class="layout">
      <div class="list">
        <div v-if="noCompetitions" class="empty card">
          <h2>No competitions yet</h2>
          <p class="muted">Add a competition to track its deadlines, your entries and the medals.</p>
          <button type="button" class="primary" @click="adding = true">Add your first competition</button>
        </div>

        <article v-for="c in store.competitions" :key="c.id" class="card competition" :class="{ archived: !!c.retiredAt }" :aria-label="c.name">
          <header>
            <div>
              <h2>{{ c.name }}</h2>
              <p class="muted">
                {{ c.seasonYear }}<span v-if="c.location"> · {{ c.location }}</span>
                <span v-if="!c.countsTowardBoty"> · Not counted for Brewer of the Year</span>
                <span v-if="c.retiredAt"> · Archived</span>
              </p>
            </div>
            <div class="buttons">
              <button type="button" @click="editing = c">Edit</button>
              <button v-if="!c.retiredAt" type="button" @click="store.retireCompetition(c)">Archive</button>
              <button v-else type="button" @click="store.restoreCompetition(c)">Restore</button>
            </div>
          </header>

          <dl class="dates">
            <div v-for="step in dateSteps(c, today)" :key="step.key" :class="step.state">
              <dt>{{ step.label }}</dt>
              <dd>
                {{ dateText(step.date) }}
                <span v-if="step.edited" class="badge">Edited</span>
                <span v-if="step.state === 'done'" class="sr-only"> (passed)</span>
                <span v-else-if="step.state === 'next'" class="sr-only"> (next)</span>
              </dd>
            </div>
          </dl>
          <p v-if="c.brewByIsManual || c.conditionByIsManual" class="reset">
            <button
              type="button"
              class="link"
              @click="store.resetDeadlines(c, [...(c.brewByIsManual ? (['brewBy'] as const) : []), ...(c.conditionByIsManual ? (['conditionBy'] as const) : [])])"
            >
              Reset to proposed
            </button>
          </p>

          <div v-if="c.categories?.length" class="cats">
            <button
              type="button"
              class="link cats-toggle"
              :aria-expanded="showCategories.has(c.id)"
              :aria-controls="`cats-${c.id}`"
              @click="toggleCategories(c.id)"
            >
              {{ showCategories.has(c.id) ? '▾' : '▸' }} Categories and styles ({{ c.categories.length }})
            </button>
            <div v-if="showCategories.has(c.id)" :id="`cats-${c.id}`" class="cats-body" role="region" :aria-label="`Categories and styles for ${c.name}`">
              <section v-for="cat in c.categories" :key="cat.name" class="cat">
                <h4>{{ cat.name }}</h4>
                <ul v-if="cat.styles.length">
                  <li v-for="style in cat.styles" :key="style">{{ style }}</li>
                </ul>
                <p v-else class="muted">No styles set up.</p>
              </section>
            </div>
          </div>

          <section class="entries" :aria-label="`Entries in ${c.name}`">
            <h3>
              Entries <span class="muted">({{ store.entriesOf(c.id).length }}<template v-if="c.maxEntries"> of {{ c.maxEntries }}</template>)</span>
            </h3>
            <p v-if="store.entriesOf(c.id).length === 0" class="muted">No beers entered yet.</p>
            <ul v-else>
              <li v-for="e in store.entriesOf(c.id)" :key="e.id">
                <span class="swatch" :style="{ background: e.colour ?? 'var(--line)' }" aria-hidden="true" />
                <span class="beer">
                  {{ e.brewName }}<span v-if="e.category" class="muted"> · {{ e.category }}<template v-if="e.style"> · {{ e.style }}</template></span>
                </span>
                <span v-if="e.medal" :class="medalClass(e.medal)">{{ MEDAL_LABEL[e.medal] }}</span>
                <StatusChip v-else :tone="e.status === 'entered' ? 'info' : 'plain'">{{ e.status === 'judged' ? 'Judged' : e.status === 'entered' ? 'Entered' : 'Planned' }}</StatusChip>
                <span v-if="e.points" class="points">{{ e.points }} pt{{ e.points === 1 ? '' : 's' }}</span>
                <button type="button" :aria-label="`Result for ${e.brewName}`" @click="resulting = e">Result</button>
                <button type="button" :aria-label="`Withdraw ${e.brewName}`" @click="store.withdrawEntry(e)">Withdraw</button>
              </li>
            </ul>
            <ul v-if="store.withdrawnOf(c.id).length" class="withdrawn">
              <li v-for="e in store.withdrawnOf(c.id)" :key="e.id">
                <span class="beer muted">{{ e.brewName }} · withdrawn</span>
                <button type="button" :aria-label="`Restore ${e.brewName}`" @click="store.restoreEntry(e)">Restore</button>
              </li>
            </ul>
            <button v-if="!c.retiredAt" type="button" @click="entering = c">＋ Enter a beer</button>
          </section>
        </article>
      </div>

      <aside class="side">
        <section class="card" aria-label="Brewer of the Year">
          <h2>Brewer of the Year</h2>
          <div class="year-switch" role="group" aria-label="Season">
            <button type="button" aria-label="Previous season" @click="store.setBotyYear(store.botyYear - 1)">◀</button>
            <select :value="store.botyYear" aria-label="Season" @change="store.setBotyYear(Number(($event.target as HTMLSelectElement).value))">
              <option v-for="y in botyYears" :key="y" :value="y">{{ y }}</option>
            </select>
            <button type="button" aria-label="Next season" @click="store.setBotyYear(store.botyYear + 1)">▶</button>
          </div>
          <template v-if="store.boty">
            <p class="total" data-testid="boty-total">
              <strong>{{ store.boty.totalPoints }}</strong> points
            </p>
            <p class="muted">
              Gold {{ store.boty.pointsPerMedal.gold }}, silver {{ store.boty.pointsPerMedal.silver }}, bronze {{ store.boty.pointsPerMedal.bronze }}.
              Competitions that do not count are left out.
            </p>
            <p v-if="store.boty.entries.length === 0" class="muted">No points yet this season.</p>
            <ul v-else class="by-competition">
              <li v-for="e in store.boty.entries" :key="e.entryId">
                <span>{{ e.brewName }} <span class="muted">· {{ e.competitionName }}</span></span>
                <span :class="`medal ${e.medal}`">{{ MEDAL_LABEL[e.medal] }} · {{ e.points }}</span>
              </li>
            </ul>
          </template>
        </section>

        <section class="card" aria-label="Medal tally">
          <h2>Medal tally</h2>
          <div class="filters">
            <label>
              Year
              <select v-model="tallyYearValue">
                <option value="all">All time</option>
                <option v-for="y in store.years" :key="y" :value="String(y)">{{ y }}</option>
              </select>
            </label>
            <label>
              Competition
              <select v-model="tallyCompetitionValue">
                <option value="">All competitions</option>
                <option v-for="c in store.competitions" :key="c.id" :value="c.id">{{ c.name }}</option>
              </select>
            </label>
          </div>
          <div v-if="store.medals" class="tally" data-testid="tally">
            <span class="medal gold">Gold {{ store.medals.totals.gold }}</span>
            <span class="medal silver">Silver {{ store.medals.totals.silver }}</span>
            <span class="medal bronze">Bronze {{ store.medals.totals.bronze }}</span>
            <strong>{{ store.medals.totals.total }} total</strong>
          </div>
          <p v-if="store.medals && store.medals.byCompetition.length === 0" class="muted">No medals for this filter yet.</p>
          <ul v-else-if="store.medals" class="by-competition">
            <li v-for="row in store.medals.byCompetition" :key="row.competitionId">
              <span>{{ row.competitionName }} <span class="muted">{{ row.seasonYear }}</span></span>
              <span>{{ row.medals.gold }} / {{ row.medals.silver }} / {{ row.medals.bronze }}</span>
            </li>
          </ul>
        </section>
      </aside>
    </div>

    <CompetitionDialog v-if="adding" @close="adding = false" />
    <CompetitionDialog v-if="editing" :key="editing.id" :competition="editing" @close="editing = null" />
    <EntryDialog v-if="entering" :competition="entering" @close="entering = null" />
    <ResultDialog v-if="resulting" :key="resulting.id" :entry="resulting" @close="resulting = null" />
    <SessionToasts :toasts="store.toasts" @dismiss="store.dismissToast" @undo="store.undo" @reload="store.load()" />
  </section>
</template>

<style scoped>
.page {
  display: grid;
  grid-template-columns: minmax(0, 1fr);
  gap: 0.75rem;
}
h2 {
  margin: 0;
  font-size: 1.1rem;
}
h3 {
  margin: 0.25rem 0;
  font-size: 0.95rem;
}
.check {
  display: flex;
  align-items: center;
  gap: 0.35rem;
}
.banner {
  display: flex;
  justify-content: space-between;
  gap: 0.5rem;
  padding: 0.5rem 0.75rem;
  border: 1px solid var(--warn-line);
  background: var(--warn-bg);
  color: var(--warn);
  border-radius: 0.6rem;
}
.layout {
  display: grid;
  grid-template-columns: minmax(0, 2fr) minmax(16rem, 1fr);
  gap: 0.75rem;
  align-items: start;
}
.list,
.side {
  display: grid;
  gap: 0.75rem;
}
.card {
  background: var(--surface);
  border: 1px solid var(--line);
  border-radius: var(--radius-card);
  padding: 0.85rem 1rem;
  display: grid;
  gap: 0.6rem;
}
.competition.archived {
  opacity: 0.7;
}
.competition > header {
  display: flex;
  justify-content: space-between;
  gap: 0.5rem;
  align-items: start;
}
.competition p {
  margin: 0;
}
.buttons {
  display: flex;
  gap: 0.4rem;
}
/* The five dates as a strip: what has passed, what comes next and what is later. */
.dates {
  display: grid;
  grid-template-columns: repeat(5, minmax(0, 1fr));
  gap: 0.4rem;
  margin: 0;
}
.dates > div {
  padding: 0.35rem 0.55rem;
  border: 1px solid var(--line);
  border-radius: 0.6rem;
}
.dates .done {
  background: var(--accent-soft);
  border-color: var(--accent-soft);
}
.dates .next {
  background: var(--warn-bg);
  border-color: var(--warn-line);
}
.dates .next dt,
.dates .next dd {
  color: var(--warn);
}
@media (max-width: 43.74rem) {
  .dates {
    grid-template-columns: repeat(2, minmax(0, 1fr));
  }
}
.dates dt {
  color: var(--muted);
  font-size: 0.8rem;
}
.dates dd {
  margin: 0;
  font-weight: 600;
}
.badge {
  background: var(--accent-soft);
  color: var(--accent);
  border-radius: 0.4rem;
  padding: 0 0.35rem;
  font-size: 0.75rem;
  margin-left: 0.25rem;
}
.reset {
  margin: 0;
}
.link {
  border: none;
  background: transparent;
  color: var(--accent);
  padding: 0;
  text-decoration: underline;
}
.entries ul {
  list-style: none;
  margin: 0 0 0.4rem;
  padding: 0;
  display: grid;
  gap: 0.35rem;
}
.entries li {
  display: flex;
  align-items: center;
  gap: 0.5rem;
  flex-wrap: wrap;
  padding-top: 0.35rem;
  border-top: 1px solid var(--line);
}
.beer {
  flex: 1;
  min-width: 8rem;
}
.swatch {
  width: 0.8rem;
  height: 0.8rem;
  border-radius: 0.2rem;
  flex: none;
}
.points {
  font-weight: 600;
}
.medal {
  border-radius: 0.5rem;
  padding: 0 0.5rem;
  font-size: 0.85rem;
  border: 1px solid var(--line);
}
.medal.gold {
  background: #f2d45c33;
  border-color: #f2d45c;
}
.medal.silver {
  background: #c0c8d433;
  border-color: #c0c8d4;
}
.medal.bronze {
  background: #cd7f3233;
  border-color: #cd7f32;
}
.filters {
  display: grid;
  grid-template-columns: 1fr 1fr;
  gap: 0.5rem;
}
.filters label {
  display: grid;
  gap: 0.2rem;
}
.tally {
  display: flex;
  gap: 0.4rem;
  flex-wrap: wrap;
  align-items: center;
}
.by-competition {
  list-style: none;
  margin: 0;
  padding: 0;
  display: grid;
  gap: 0.3rem;
}
.by-competition li {
  display: flex;
  justify-content: space-between;
  gap: 0.5rem;
}
.year-switch {
  display: flex;
  gap: 0.4rem;
  align-items: center;
}
.total {
  margin: 0;
  color: var(--muted);
}
.total strong {
  margin-right: 0.35rem;
  font-family: var(--font-heading);
  font-size: 2.75rem;
  color: var(--accent);
}
.empty {
  justify-items: start;
}
@media (max-width: 62rem) {
  .layout {
    grid-template-columns: minmax(0, 1fr);
  }
}

.cats {
  display: grid;
  gap: 0.4rem;
}
.cats-toggle {
  justify-self: start;
  text-decoration: none;
  font-weight: 600;
}
.cats-body {
  display: grid;
  grid-template-columns: repeat(auto-fill, minmax(14rem, 1fr));
  gap: 0.5rem;
  max-height: 16rem;
  overflow-y: auto;
  padding: 0.5rem;
  border: 1px solid var(--line);
  border-radius: 0.5rem;
  background: var(--surface-2);
}
.cat h4 {
  margin: 0 0 0.2rem;
  font-size: 0.95rem;
}
.cat ul {
  margin: 0;
  padding-left: 1.1rem;
  font-size: 0.85rem;
}
.cat p {
  margin: 0;
  font-size: 0.85rem;
}
</style>
