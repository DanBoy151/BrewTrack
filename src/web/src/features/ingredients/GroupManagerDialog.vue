<script setup lang="ts">
import { computed, reactive, ref } from 'vue'
import { vFocusFirst } from '../../shared/ui/focusFirst'
import { CATEGORIES, type IngredientGroup, type NeedsGrouping } from './ingredientsApi'
import { useIngredientStore } from './ingredientStore'

/**
 * Where the user says which names are the same thing (D4). Names that match once case, punctuation and bracketed notes are ignored are
 * already counted together. This is for the rest: Fuggle and Fuggles, or two names for one malt. A name goes into an existing group, or
 * gets a group of its own, and a group can be merged into another. Nothing is merged for the user, because different malts can share a base name.
 */
const emit = defineEmits<{ close: [] }>()
const store = useIngredientStore()

const label = computed(() => CATEGORIES.find((c) => c.value === store.category)?.label ?? '')
const chosen = reactive<Record<string, string>>({})   // the group picked for each waiting name
const mergeInto = reactive<Record<string, string>>({})
const renaming = ref<string | null>(null)
const renameValue = ref('')
const newName = ref('')
const submitted = ref(false)

function pick(item: NeedsGrouping): string {
  return chosen[item.key] ?? ''
}

async function assign(item: NeedsGrouping) {
  const groupId = pick(item) || null
  await store.assign(store.category, item.name, groupId)
  delete chosen[item.key]
}

async function addGroup() {
  submitted.value = true
  if (!newName.value.trim()) return
  if (await store.createGroup(store.category, newName.value.trim())) {
    newName.value = ''
    submitted.value = false
  }
}

function startRename(group: IngredientGroup) {
  renaming.value = group.id
  renameValue.value = group.name
}

async function saveRename(group: IngredientGroup) {
  if (!renameValue.value.trim()) return
  if (await store.renameGroup(group, renameValue.value.trim())) renaming.value = null
}

async function merge(group: IngredientGroup) {
  const target = store.groupsInCategory.find((g) => g.id === mergeInto[group.id])
  if (!target) return
  if (await store.mergeGroups(group, target)) delete mergeInto[group.id]
}

const others = (group: IngredientGroup) => store.groupsInCategory.filter((g) => g.id !== group.id)
</script>

<template>
  <div class="backdrop" @click.self="emit('close')">
    <div class="modal" v-focus-first role="dialog" aria-modal="true" aria-label="Group names" @keydown.esc.stop="emit('close')">
      <header>
        <h2>Group names <span class="muted">· {{ label }}</span></h2>
        <button type="button" class="close" aria-label="Close" @click="emit('close')">✕</button>
      </header>

      <div class="tabs" role="group" aria-label="Category">
        <button
          v-for="c in CATEGORIES"
          :key="c.value"
          type="button"
          :class="{ on: c.value === store.category }"
          :aria-pressed="c.value === store.category"
          @click="store.setCategory(c.value)"
        >
          {{ c.label }}
        </button>
      </div>

      <section aria-label="Needs grouping">
        <h3>Needs grouping <span class="muted">({{ store.needsInCategory.length }})</span></h3>
        <p v-if="store.needsInCategory.length === 0" class="muted">Every name here has a group.</p>
        <ul v-else class="names">
          <li v-for="item in store.needsInCategory" :key="item.key">
            <div class="what">
              <strong>{{ item.name }}</strong>
              <span class="muted"> · {{ item.batches }} batch{{ item.batches === 1 ? '' : 'es' }}</span>
              <span v-if="item.variants.length > 1" class="muted"> · also written {{ item.variants.filter((v) => v !== item.name).join(', ') }}</span>
            </div>
            <div class="how">
              <select
                :aria-label="`Group for ${item.name}`"
                :value="pick(item)"
                @change="chosen[item.key] = ($event.target as HTMLSelectElement).value"
              >
                <option value="">Its own group</option>
                <option v-for="g in store.groupsInCategory" :key="g.id" :value="g.id">{{ g.name }}</option>
              </select>
              <button type="button" class="primary" :aria-label="`Assign ${item.name}`" @click="assign(item)">Assign</button>
            </div>
          </li>
        </ul>
      </section>

      <section aria-label="Groups">
        <h3>Groups <span class="muted">({{ store.groupsInCategory.length }})</span></h3>
        <p v-if="store.groupsInCategory.length === 0" class="muted">No groups yet.</p>
        <ul class="groups">
          <li v-for="g in store.groupsInCategory" :key="g.id" :aria-label="`Group ${g.name}`">
            <div class="head">
              <template v-if="renaming === g.id">
                <input v-model="renameValue" :aria-label="`New name for ${g.name}`" @keydown.enter.prevent="saveRename(g)" />
                <button type="button" class="primary" @click="saveRename(g)">Save name</button>
                <button type="button" @click="renaming = null">Cancel</button>
              </template>
              <template v-else>
                <strong>{{ g.name }}</strong>
                <button type="button" :aria-label="`Rename ${g.name}`" @click="startRename(g)">Rename</button>
                <button type="button" :aria-label="`Delete ${g.name}`" :disabled="g.aliases.length > 0" :title="g.aliases.length ? 'Remove or merge its names first' : ''" @click="store.deleteGroup(g)">Delete</button>
              </template>
            </div>
            <ul class="aliases">
              <li v-for="a in g.aliases" :key="a.id">
                <span>{{ a.key }}</span>
                <button type="button" :aria-label="`Remove ${a.key} from ${g.name}`" @click="store.unassign(a.id)">Remove</button>
              </li>
              <li v-if="g.aliases.length === 0" class="muted">No names yet.</li>
            </ul>
            <div v-if="others(g).length" class="merge">
              <select :aria-label="`Merge ${g.name} into`" :value="mergeInto[g.id] ?? ''" @change="mergeInto[g.id] = ($event.target as HTMLSelectElement).value">
                <option value="">Merge into…</option>
                <option v-for="o in others(g)" :key="o.id" :value="o.id">{{ o.name }}</option>
              </select>
              <button type="button" :aria-label="`Merge ${g.name}`" :disabled="!mergeInto[g.id]" @click="merge(g)">Merge</button>
            </div>
          </li>
        </ul>
        <form class="new" novalidate @submit.prevent="addGroup">
          <label>
            New group
            <input v-model="newName" placeholder="Group name" :aria-invalid="submitted && !newName.trim()" />
          </label>
          <button type="submit">Add group</button>
        </form>
        <span v-if="submitted && !newName.trim()" class="field-error">Give the group a name.</span>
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
  width: min(40rem, 100%);
  max-height: calc(100vh - 2rem);
  overflow-y: auto;
  padding: 1rem 1.25rem;
  display: grid;
  gap: 0.9rem;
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
  margin: 0 0 0.4rem;
  font-size: 1rem;
}
.close {
  border: none;
  background: transparent;
}
.tabs {
  display: flex;
  flex-wrap: wrap;
  gap: 0.35rem;
}
.tabs .on {
  background: var(--accent);
  color: var(--on-accent);
}
.names,
.groups,
.aliases {
  list-style: none;
  margin: 0;
  padding: 0;
  display: grid;
  gap: 0.5rem;
}
.names > li {
  display: grid;
  gap: 0.35rem;
  padding: 0.5rem 0;
  border-top: 1px solid var(--line);
}
.how,
.head,
.merge,
.new {
  display: flex;
  gap: 0.5rem;
  align-items: center;
  flex-wrap: wrap;
}
.groups > li {
  border: 1px solid var(--line);
  border-radius: 0.6rem;
  padding: 0.6rem 0.75rem;
  display: grid;
  gap: 0.4rem;
}
.aliases {
  gap: 0.25rem;
  font-size: 0.9rem;
}
.aliases li {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 0.5rem;
}
.new {
  margin-top: 0.6rem;
}
.new label {
  display: flex;
  align-items: center;
  gap: 0.5rem;
}
.field-error {
  color: var(--danger);
  font-size: 0.85rem;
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
}
</style>
