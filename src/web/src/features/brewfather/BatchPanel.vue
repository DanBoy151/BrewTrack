<script setup lang="ts">
import { computed } from 'vue'
import { formatAge } from '../../shared/format'
import { vCloseOnOutside } from '../../shared/ui/closeOnOutside'
import { vFocusFirst } from '../../shared/ui/focusFirst'
import { OVERRIDE_FIELDS, type BatchDetail, type IngredientLine } from './brewfatherApi'
import { useBatchStore } from './batchStore'
import OverrideField from './OverrideField.vue'

/**
 * One cached batch in detail: the fields that can be overridden, the merged ingredient lines (what was used, what the recipe asked
 * for, what Brewfather took from inventory) and the readings with their age. It works from the cache, so it is the same while
 * Brewfather is down.
 */
const props = defineProps<{
  detail: BatchDetail
  /** Shown beside a list instead of over the page: it stays while other batches are picked. */
  inline?: boolean
}>()
const emit = defineEmits<{ close: []; brew: [] }>()

const store = useBatchStore()
const batch = computed(() => props.detail.batch)

function effective(field: string): string | null {
  const b = batch.value
  return field === 'name' ? b.name : field === 'brewDate' ? b.brewDate ?? null : b.styleName ?? null
}

function upstream(field: string): string | null {
  const u = batch.value.upstream
  return field === 'name' ? u.name : field === 'brewDate' ? u.brewDate ?? null : u.styleName ?? null
}

const kinds: Record<string, string> = { fermentable: 'Fermentables', hop: 'Hops', misc: 'Miscellaneous', yeast: 'Yeast' }

const groups = computed(() =>
  Object.keys(kinds)
    .map((kind) => ({ kind, title: kinds[kind], lines: props.detail.ingredients.filter((i) => i.kind === kind) }))
    .filter((g) => g.lines.length > 0),
)

function amount(line: IngredientLine): string {
  return `${line.amount} ${line.unit ?? ''}`.trim()
}

function recipeNote(line: IngredientLine): string {
  if (line.local) return 'not in your inventory'
  if (line.recipeAmount == null) return 'not in the recipe'
  return line.recipeAmount === line.amount ? '' : `recipe asked for ${line.recipeAmount} ${line.unit ?? ''}`.trim()
}

function time(at: string): string {
  return new Date(at).toLocaleString('en-GB', { day: 'numeric', month: 'short', hour: '2-digit', minute: '2-digit' }).replace(',', '')
}
</script>

<template>
  <aside v-focus-first v-close-on-outside="() => { if (!inline) emit('close') }" class="panel" :class="{ inline }" role="dialog" :aria-label="`Batch ${batch.batchNo ?? ''} ${batch.name}`.trim()" @keydown.esc.stop="emit('close')">
    <header>
      <h2>#{{ batch.batchNo }} {{ batch.name }}</h2>
      <button type="button" class="close" aria-label="Close" @click="emit('close')">✕</button>
    </header>
    <p class="muted">{{ batch.status }}<template v-if="batch.styleCategory"> · {{ batch.styleCategory }}</template> · copied from Brewfather {{ formatAge(batch.syncedAt) }}</p>

    <section aria-label="Brew">
      <p v-if="batch.brewId">On your brew list as <strong>{{ batch.brewName }}</strong>.</p>
      <button v-else type="button" :disabled="store.busy" @click="emit('brew')">Add to my brews</button>
    </section>

    <section aria-label="Fields">
      <h3>Details</h3>
      <OverrideField
        v-for="f in OVERRIDE_FIELDS.bf_batch"
        :key="f.field"
        :label="f.label"
        :kind="f.kind"
        :effective="effective(f.field)"
        :upstream="upstream(f.field)"
        :override="batch.overrides.find((o) => o.field === f.field) ?? null"
        :busy="store.busy"
        @set="(v) => store.setOverride('bf_batch', batch.id, f.field, v)"
        @clear="() => { const o = batch.overrides.find((x) => x.field === f.field); if (o) store.clearOverride(o) }"
        @keep="() => { const o = batch.overrides.find((x) => x.field === f.field); if (o) store.keepOverride(o) }"
      />
    </section>

    <section aria-label="Numbers">
      <h3>Numbers</h3>
      <dl>
        <dt>Size</dt><dd>{{ batch.batchSizeL ?? '—' }} L</dd>
        <dt>OG</dt><dd>{{ batch.measuredOg ?? batch.estimatedOg ?? '—' }}<span v-if="batch.measuredOg == null && batch.estimatedOg != null" class="muted"> (estimated)</span></dd>
        <dt>ABV</dt><dd>{{ batch.measuredAbv ?? '—' }}</dd>
        <dt>IBU</dt><dd>{{ batch.estimatedIbu ?? '—' }}</dd>
      </dl>
    </section>

    <section aria-label="Ingredients">
      <h3>Ingredients</h3>
      <p v-if="groups.length === 0" class="muted">No ingredients.</p>
      <div v-for="g in groups" :key="g.kind" class="group">
        <h4>{{ g.title }}</h4>
        <ul>
          <li v-for="line in g.lines" :key="`${line.kind}:${line.name}:${line.local}`">
            <span class="name">{{ line.name }}</span>
            <span class="amt">{{ amount(line) }}</span>
            <span v-if="recipeNote(line)" class="muted note">{{ recipeNote(line) }}</span>
            <span v-if="!line.deducted && !line.local" class="muted note">not taken from inventory</span>
          </li>
        </ul>
      </div>
    </section>

    <section aria-label="Readings">
      <h3>Readings</h3>
      <p v-if="!detail.readings || detail.readings.rows.length === 0" class="muted">No readings.</p>
      <template v-else>
        <ul>
          <li v-for="r in detail.readings.rows" :key="r.at">
            <span>{{ time(r.at) }}</span>
            <strong v-if="r.sg != null">SG {{ r.sg }}</strong>
            <span v-if="r.temp != null">{{ r.temp }}°</span>
          </li>
        </ul>
        <p class="muted">Fetched {{ formatAge(detail.readings.fetchedAt) }}.</p>
      </template>
    </section>
  </aside>
</template>

<style scoped>
.panel {
  position: fixed;
  top: 0;
  right: 0;
  bottom: 0;
  width: min(32rem, 100vw);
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
.panel.inline {
  position: sticky;
  top: 1rem;
  width: auto;
  min-width: 0;
  max-height: calc(100vh - 2rem);
  max-height: calc(100dvh - 2rem);
  z-index: auto;
  border: 1px solid var(--line);
  border-radius: var(--radius-card);
  box-shadow: none;
}
header {
  display: flex;
  align-items: center;
  justify-content: space-between;
}
h2,
h3,
h4,
p,
dl {
  margin: 0;
}
h3 {
  margin-bottom: 0.2rem;
}
h4 {
  color: var(--muted);
  font-size: 0.85rem;
  margin: 0.4rem 0 0.2rem;
}
.close {
  border: none;
  background: transparent;
}
section {
  display: grid;
  gap: 0.2rem;
  border-top: 1px solid var(--line);
  padding-top: 0.6rem;
  justify-items: start;
}
section > * {
  width: 100%;
}
section button {
  justify-self: start;
  width: auto;
}
dl {
  display: grid;
  grid-template-columns: 4rem 1fr;
  gap: 0.1rem 0.5rem;
}
dt {
  color: var(--muted);
}
dd {
  margin: 0;
}
ul {
  list-style: none;
  margin: 0;
  padding: 0;
  display: grid;
  gap: 0.15rem;
}
li {
  display: flex;
  flex-wrap: wrap;
  gap: 0 0.6rem;
}
.name {
  flex: 1 1 10rem;
}
.amt {
  font-variant-numeric: tabular-nums;
}
.note {
  font-size: 0.8rem;
}
@media (max-width: 40rem) {
  button {
    min-height: 44px;
  }
}
</style>
