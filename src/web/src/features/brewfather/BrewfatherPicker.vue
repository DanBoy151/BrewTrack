<script setup lang="ts">
import { computed, onMounted, ref } from 'vue'
import { useStatusStore } from '../../app/statusStore'
import { formatAge } from '../../shared/format'
import { vFocusFirst } from '../../shared/ui/focusFirst'
import { brewfatherApi, type Batch, type Recipe } from './brewfatherApi'

/**
 * Choose a Brewfather batch or recipe to link a brew to. It searches the cached copy, so it works while Brewfather is down, and says
 * how old the copy is. A batch that already belongs to another brew cannot be chosen, because a batch belongs to one brew.
 */
const props = defineProps<{ kind: 'batch' | 'recipe'; currentBrewId?: string | null }>()
const emit = defineEmits<{ choose: [item: { id: string; label: string }]; close: [] }>()

const status = useStatusStore()
const query = ref('')
const batches = ref<Batch[]>([])
const recipes = ref<Recipe[]>([])
const loading = ref(true)
const failed = ref(false)

const provider = computed(() => status.provider('brewfather'))
const noun = computed(() => (props.kind === 'batch' ? 'batch' : 'recipe'))

async function load() {
  loading.value = true
  try {
    const q = query.value.trim() || undefined
    if (props.kind === 'batch') batches.value = await brewfatherApi.batches({ q })
    else recipes.value = await brewfatherApi.recipes(q)
    failed.value = false
  } catch {
    failed.value = true
  } finally {
    loading.value = false
  }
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
      <ul v-else>
        <li v-for="r in recipes" :key="r.id">
          <button type="button" class="pick" @click="emit('choose', { id: r.id, label: r.name })">
            <strong>{{ r.name }}</strong>
            <span class="muted"><template v-if="r.styleName">{{ r.styleName }}</template><template v-if="r.abv"> · {{ r.abv }}% ABV</template></span>
          </button>
        </li>
      </ul>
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
