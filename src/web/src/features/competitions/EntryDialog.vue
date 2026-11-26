<script setup lang="ts">
import BaseDialog from '../../shared/ui/BaseDialog.vue'
import { computed, onMounted, reactive, ref } from 'vue'
import { brewfatherApi, type Batch } from '../brewfather/brewfatherApi'
import { brewsApi, type Brew } from '../brews/brewsApi'
import type { Competition } from './competitionsApi'
import { useCompetitionStore } from './competitionStore'

/**
 * Enter a beer in a competition. The beer is a brew, or a Brewfather batch that was never planned in the app, in which case a
 * brew is made from it (V14). A beer can be in several competitions and a competition can take several entries.
 */
const props = defineProps<{ competition: Competition }>()
const emit = defineEmits<{ close: [] }>()

const store = useCompetitionStore()
const brews = ref<Brew[]>([])
const batches = ref<Batch[]>([])
const loadFailed = ref(false)
const submitted = ref(false)
const form = reactive({ source: 'brew' as 'brew' | 'batch', brewId: '', batchId: '', category: '', style: '', notes: '' })

/** The categories the competition set up. With none, the category is typed by hand. */
const configured = computed(() => props.competition.categories ?? [])
const styleOptions = computed(() => configured.value.find((x) => x.name === form.category)?.styles ?? [])

onMounted(async () => {
  try {
    const [b, bf] = await Promise.all([brewsApi.brews(), brewfatherApi.batches().catch(() => [] as Batch[])])
    brews.value = b
    batches.value = bf.filter((x) => !x.brewId)   // a batch that already has a brew is entered through that brew
  } catch {
    loadFailed.value = true
  }
})

const errors = computed(() => {
  const result: Record<string, string> = {}
  if (form.source === 'brew' && !form.brewId) result.beer = 'Choose a beer.'
  if (form.source === 'batch' && !form.batchId) result.beer = 'Choose a batch.'
  return result
})

async function save() {
  submitted.value = true
  if (Object.keys(errors.value).length > 0) return
  const result = await store.addEntry({
    competitionId: props.competition.id,
    brewId: form.source === 'brew' ? form.brewId : null,
    bfBatchId: form.source === 'batch' ? form.batchId : null,
    category: form.category.trim() || null,
    style: configured.value.length ? form.style || null : null,
    notes: form.notes.trim() || null,
  })
  if (result) emit('close')
}
</script>

<template>
  <BaseDialog label="Enter a beer" width="26rem" @close="emit('close')">
    <template #title>Enter a beer <span class="muted">· {{ competition.name }}</span></template>
      <p v-if="loadFailed" class="field-error" role="alert">Could not load your beers.</p>

      <form class="form" novalidate @submit.prevent="save">
        <div class="tabs" role="group" aria-label="Where the beer comes from">
          <label><input v-model="form.source" type="radio" value="brew" /> A brew</label>
          <label><input v-model="form.source" type="radio" value="batch" /> A Brewfather batch</label>
        </div>
        <label v-if="form.source === 'brew'">
          Beer
          <select v-model="form.brewId" :aria-invalid="submitted && !!errors.beer">
            <option value="">Choose…</option>
            <option v-for="b in brews" :key="b.id" :value="b.id">{{ b.name }}</option>
          </select>
          <span v-if="submitted && errors.beer" class="field-error">{{ errors.beer }}</span>
        </label>
        <label v-else>
          Batch
          <select v-model="form.batchId" :aria-invalid="submitted && !!errors.beer">
            <option value="">Choose…</option>
            <option v-for="b in batches" :key="b.id" :value="b.id">{{ b.batchNo ? `#${b.batchNo} ` : '' }}{{ b.name }}</option>
          </select>
          <span v-if="submitted && errors.beer" class="field-error">{{ errors.beer }}</span>
          <span class="muted">A brew is made from the batch so it can be tracked here.</span>
        </label>
        <template v-if="configured.length">
          <label>
            Category
            <select v-model="form.category" @change="form.style = ''">
              <option value="">No category</option>
              <option v-for="x in configured" :key="x.name" :value="x.name">{{ x.name }}</option>
            </select>
          </label>
          <label v-if="form.category">
            Style
            <select v-model="form.style">
              <option value="">No style</option>
              <option v-for="s in styleOptions" :key="s" :value="s">{{ s }}</option>
            </select>
            <span v-if="styleOptions.length === 0" class="muted">This category has no styles set up.</span>
          </label>
        </template>
        <label v-else>
          Category
          <input v-model="form.category" />
        </label>
        <label>
          Notes
          <textarea v-model="form.notes" rows="2" />
        </label>
        <div class="row">
          <span class="spacer" />
          <button type="button" @click="emit('close')">Cancel</button>
          <button type="submit" class="primary">Enter beer</button>
        </div>
      </form>
  </BaseDialog>
</template>

<style scoped>
h2 {
  margin: 0;
  font-size: 1.15rem;
}
.form {
  display: grid;
  gap: 0.6rem;
}
label {
  display: grid;
  gap: 0.2rem;
}
.tabs {
  display: flex;
  gap: 1rem;
}
.tabs label {
  display: flex;
  align-items: center;
  gap: 0.35rem;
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
}
</style>
