<script setup lang="ts">
import { computed, onMounted, ref } from 'vue'
import { describeError } from '../../shared/commandSession'
import { formatAge } from '../../shared/format'
import { vCloseOnOutside } from '../../shared/ui/closeOnOutside'
import { vFocusFirst } from '../../shared/ui/focusFirst'
import { brewfatherApi, type BatchDetail, type IngredientLine, type RecipeDetail } from './brewfatherApi'

/**
 * A read-only look at the Brewfather batch or recipe a brew is linked to, opened from the brew editor. It reads the saved copy, so
 * it works while Brewfather is down. Editing a batch or recipe is done on the Brewfather page.
 */
const props = defineProps<{ kind: 'batch' | 'recipe'; id: string }>()
const emit = defineEmits<{ close: [] }>()

const batch = ref<BatchDetail | null>(null)
const recipe = ref<RecipeDetail | null>(null)
const error = ref<string | null>(null)

onMounted(async () => {
  try {
    if (props.kind === 'batch') batch.value = await brewfatherApi.batch(props.id)
    else recipe.value = await brewfatherApi.recipe(props.id)
  } catch (e) {
    error.value = describeError(e)
  }
})

const title = computed(() => {
  if (batch.value) return `#${batch.value.batch.batchNo} ${batch.value.batch.name}`
  if (recipe.value) return recipe.value.recipe.name
  return props.kind === 'batch' ? 'Batch' : 'Recipe'
})

const subtitle = computed(() => {
  const head = batch.value?.batch ?? recipe.value?.recipe
  if (!head) return ''
  const parts = [batch.value?.batch.status, head.styleName ?? head.styleCategory].filter(Boolean)
  return `${parts.join(' · ')}${parts.length ? ' · ' : ''}copied from Brewfather ${formatAge(head.syncedAt)}`
})

const numbers = computed<{ label: string; value: string }[]>(() => {
  const show = (v: number | null | undefined, unit = '') => (v == null ? '—' : `${v}${unit}`)
  if (batch.value) {
    const b = batch.value.batch
    return [
      { label: 'Size', value: show(b.batchSizeL, ' L') },
      { label: 'OG', value: show(b.measuredOg ?? b.estimatedOg) },
      { label: 'ABV', value: show(b.measuredAbv, '%') },
      { label: 'IBU', value: show(b.estimatedIbu) },
    ]
  }
  if (recipe.value) {
    const r = recipe.value.recipe
    return [
      { label: 'Size', value: show(r.batchSizeL, ' L') },
      { label: 'OG', value: show(r.og) },
      { label: 'FG', value: show(r.fg) },
      { label: 'ABV', value: show(r.abv, '%') },
      { label: 'IBU', value: show(r.ibu) },
    ]
  }
  return []
})

const kinds: Record<string, string> = { fermentable: 'Fermentables', hop: 'Hops', misc: 'Miscellaneous', yeast: 'Yeast' }
const ingredients = computed<IngredientLine[]>(() => batch.value?.ingredients ?? recipe.value?.ingredients ?? [])
const groups = computed(() =>
  Object.keys(kinds)
    .map((kind) => ({ kind, title: kinds[kind], lines: ingredients.value.filter((i) => i.kind === kind) }))
    .filter((g) => g.lines.length > 0),
)
</script>

<template>
  <aside v-focus-first v-close-on-outside="() => emit('close')" class="panel" role="dialog" :aria-label="`Linked ${kind}: ${title}`" tabindex="-1" @keydown.esc.stop="emit('close')">
    <header>
      <h2>{{ title }}</h2>
      <button type="button" class="close" aria-label="Close" @click="emit('close')">✕</button>
    </header>
    <p v-if="error" class="field-error" role="alert">{{ error }}</p>
    <p v-else-if="!batch && !recipe" class="muted">Loading…</p>
    <template v-else>
      <p class="muted">{{ subtitle }}</p>
      <section aria-label="Numbers">
        <h3>Numbers</h3>
        <dl>
          <template v-for="n in numbers" :key="n.label"><dt>{{ n.label }}</dt><dd>{{ n.value }}</dd></template>
        </dl>
      </section>
      <section aria-label="Ingredients">
        <h3>Ingredients</h3>
        <p v-if="groups.length === 0" class="muted">No ingredients.</p>
        <div v-for="g in groups" :key="g.kind">
          <h4>{{ g.title }}</h4>
          <ul>
            <li v-for="line in g.lines" :key="`${line.kind}:${line.name}:${line.local}`">
              <span class="name">{{ line.name }}</span>
              <span class="amt">{{ `${line.amount} ${line.unit ?? ''}`.trim() }}</span>
            </li>
          </ul>
        </div>
      </section>
      <section v-if="batch" aria-label="Readings">
        <h3>Readings</h3>
        <p v-if="!batch.readings || batch.readings.rows.length === 0" class="muted">No readings.</p>
        <ul v-else>
          <li v-for="r in batch.readings.rows" :key="r.at">
            <span>{{ new Date(r.at).toLocaleString('en-GB', { day: 'numeric', month: 'short', hour: '2-digit', minute: '2-digit' }).replace(',', '') }}</span>
            <strong v-if="r.sg != null">SG {{ r.sg }}</strong>
            <span v-if="r.temp != null">{{ r.temp }}°</span>
          </li>
        </ul>
      </section>
    </template>
  </aside>
</template>

<style scoped>
.panel {
  position: fixed;
  top: 0;
  right: 0;
  bottom: 0;
  width: min(30rem, 100vw);
  z-index: calc(var(--z-drawer) + 2);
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
h4,
p,
dl {
  margin: 0;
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
@media (max-width: 40rem) {
  button {
    min-height: 44px;
  }
}
</style>
