<script setup lang="ts">
import { computed, onMounted, ref } from 'vue'
import { useStatusStore } from '../../app/statusStore'
import { formatAge } from '../../shared/format'
import { vFocusFirst } from '../../shared/ui/focusFirst'
import { brewfatherApi, type Batch, type Recipe } from './brewfatherApi'

/**
 * Choose a Brewfather batch or recipe to link a brew to. It searches the cached copy, so it works while Brewfather is down, and says
 * how old the copy is. A batch that already belongs to another brew cannot be chosen, because a batch belongs to one brew.
 * Batches come newest first, ten at a time, with a button for the next ten. Recipes are grouped by style: a style opens to show its recipes.
 */
const props = defineProps<{ kind: 'batch' | 'recipe'; currentBrewId?: string | null }>()
const emit = defineEmits<{ choose: [item: { id: string; label: string }]; close: [] }>()

const status = useStatusStore()
const query = ref('')
const batches = ref<Batch[]>([])
const recipes = ref<Recipe[]>([])
const loading = ref(true)
const loadingMore = ref(false)
const failed = ref(false)
const hasMore = ref(false)
const opened = ref<Set<string>>(new Set())

const PAGE = 10
const NO_STYLE = 'No style'

const provider = computed(() => status.provider('brewfather'))
const noun = computed(() => (props.kind === 'batch' ? 'batch' : 'recipe'))

/** Reads the first page of batches (or all the recipes), replacing what is shown. */
async function load() {
  loading.value = true
  try {
    const q = query.value.trim() || undefined
    if (props.kind === 'batch') {
      // One more than a page is asked for, so there is a way to know whether a next page exists.
      const rows = await brewfatherApi.batches({ q, limit: PAGE + 1, offset: 0 })
      batches.value = rows.slice(0, PAGE)
      hasMore.value = rows.length > PAGE
    } else {
      recipes.value = await brewfatherApi.recipes(q)
      opened.value = new Set()
    }
    failed.value = false
  } catch {
    failed.value = true
  } finally {
    loading.value = false
  }
}

/** Reads the next ten batches and adds them to the list. */
async function more() {
  loadingMore.value = true
  try {
    const q = query.value.trim() || undefined
    const rows = await brewfatherApi.batches({ q, limit: PAGE + 1, offset: batches.value.length })
    batches.value = [...batches.value, ...rows.slice(0, PAGE)]
    hasMore.value = rows.length > PAGE
    failed.value = false
  } catch {
    failed.value = true
  } finally {
    loadingMore.value = false
  }
}

/** The recipes under each style, styles in alphabetical order with "No style" last. */
const styleGroups = computed(() => {
  const groups = new Map<string, Recipe[]>()
  for (const r of recipes.value) {
    const style = r.styleName?.trim() || NO_STYLE
    groups.set(style, [...(groups.get(style) ?? []), r])
  }
  return [...groups.entries()]
    .map(([style, items]) => ({ style, items }))
    .sort((a, b) => (a.style === NO_STYLE ? 1 : b.style === NO_STYLE ? -1 : a.style.localeCompare(b.style)))
})

function toggle(style: string) {
  const next = new Set(opened.value)
  if (next.has(style)) next.delete(style)
  else next.add(style)
  opened.value = next
}

let typing: ReturnType<typeof setTimeout> | undefined
function onSearch(event: Event) {
  query.value = (event.target as HTMLInputElement).value
  clearTimeout(typing)
  typing = setTimeout(load, 250)
}

const takenElsewhere = (b: Batch) => b.brewId != null && b.brewId !== props.currentBrewId

onMounted(load)
</script>

<template>
  <div class="backdrop" @click.self="emit('close')">
    <div v-focus-first class="modal" role="dialog" aria-modal="true" :aria-label="`Choose a Brewfather ${noun}`" @keydown.esc.stop="emit('close')">
      <header>
        <h2>Choose a Brewfather {{ noun }}</h2>
        <button type="button" class="close" aria-label="Close" @click="emit('close')">✕</button>
      </header>
      <input type="search" :aria-label="`Search ${noun}s`" :placeholder="kind === 'batch' ? 'Name, style or #number' : 'Name or style'" :value="query" @input="onSearch" />
      <p v-if="provider?.lastSuccessAt" class="muted age">Copy from Brewfather {{ formatAge(provider.lastSuccessAt) }}.</p>
      <p v-else-if="provider?.state === 'unconfigured'" class="muted age">Brewfather is not set up, so there is nothing to choose from.</p>

      <p v-if="loading" class="muted">Loading…</p>
      <p v-else-if="failed" class="field-error" role="alert">Could not load the list. <button type="button" @click="load">Retry</button></p>
      <p v-else-if="(kind === 'batch' ? batches : recipes).length === 0" class="muted">Nothing matches.</p>

      <ul v-else-if="kind === 'batch'">
        <li v-for="b in batches" :key="b.id">
          <button type="button" class="pick" :disabled="takenElsewhere(b)" @click="emit('choose', { id: b.id, label: `#${b.batchNo} ${b.name}` })">
            <strong>#{{ b.batchNo }} {{ b.name }}</strong>
            <span class="muted">{{ b.status }}<template v-if="b.brewDate"> · {{ b.brewDate }}</template><template v-if="b.styleName"> · {{ b.styleName }}</template></span>
            <span v-if="takenElsewhere(b)" class="taken">already on the brew list as {{ b.brewName }}</span>
          </button>
        </li>
      </ul>
      <ul v-else class="styles" aria-label="Recipe styles">
        <li v-for="g in styleGroups" :key="g.style">
          <button
            type="button"
            class="style-head"
            :aria-expanded="opened.has(g.style)"
            :aria-controls="`style-${g.style}`"
            @click="toggle(g.style)"
          >
            <span aria-hidden="true">{{ opened.has(g.style) ? '▾' : '▸' }}</span>
            <strong>{{ g.style }}</strong>
            <span class="muted">{{ g.items.length }} {{ g.items.length === 1 ? 'recipe' : 'recipes' }}</span>
          </button>
          <ul v-if="opened.has(g.style)" :id="`style-${g.style}`" class="recipes" :aria-label="`${g.style} recipes`">
            <li v-for="r in g.items" :key="r.id">
              <button type="button" class="pick" @click="emit('choose', { id: r.id, label: r.name })">
                <strong>{{ r.name }}</strong>
                <span v-if="r.abv" class="muted">{{ r.abv }}% ABV</span>
              </button>
            </li>
          </ul>
        </li>
      </ul>
      <button v-if="kind === 'batch' && !loading && !failed && hasMore" type="button" class="more" :disabled="loadingMore" @click="more">
        {{ loadingMore ? 'Loading…' : 'More' }}
      </button>
    </div>
  </div>
</template>

<style scoped>
.backdrop {
  position: fixed;
  inset: 0;
  z-index: 70;
  background: rgb(0 0 0 / 0.45);
  display: grid;
  place-items: center;
  padding: 1rem;
}
.modal {
  background: var(--surface);
  border-radius: 0.9rem;
  width: min(32rem, 100%);
  max-height: calc(100vh - 2rem);
  overflow-y: auto;
  padding: 1rem 1.25rem;
  display: grid;
  gap: 0.6rem;
  align-content: start;
}
header {
  display: flex;
  align-items: center;
  justify-content: space-between;
}
h2,
p {
  margin: 0;
}
h2 {
  font-size: 1.15rem;
}
.close {
  border: none;
  background: transparent;
}
ul {
  list-style: none;
  margin: 0;
  padding: 0;
  display: grid;
  gap: 0.35rem;
}
.pick {
  width: 100%;
  display: grid;
  gap: 0.1rem;
  text-align: left;
}
.style-head {
  width: 100%;
  display: flex;
  gap: 0.5rem;
  align-items: baseline;
  text-align: left;
}
.recipes {
  margin: 0.35rem 0 0.35rem 1rem;
}
.more {
  justify-self: center;
}
.taken {
  color: var(--warn);
  font-size: 0.85rem;
}
.age {
  font-size: 0.85rem;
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
