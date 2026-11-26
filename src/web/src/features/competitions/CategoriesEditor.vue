<script setup lang="ts">
import { computed, ref } from 'vue'
import { BJCP_2021, styleLabel, type BjcpCategory } from './bjcp'

/**
 * The categories a competition judges, and the styles that can be entered in each. Each category is a card with its styles shown
 * as chips. "Choose styles" opens a searchable checklist of the BJCP 2021 styles, grouped by BJCP category, where a style or a
 * whole group is ticked on and off. A competition that takes something the guidelines do not cover can type its own.
 */
export interface CategoryDraft {
  name: string
  styles: string[]
}

const model = defineModel<CategoryDraft[]>({ required: true })

const picking = ref<number | null>(null)
const search = ref('')
const custom = ref('')

const label = (index: number) => model.value[index].name.trim() || `category ${index + 1}`

function addCategory() {
  const index = model.value.length   // the model only catches up after the parent re-renders, so count before adding
  model.value = [...model.value, { name: '', styles: [] }]
  picking.value = index
  search.value = ''
  custom.value = ''
}

function removeCategory(index: number) {
  model.value = model.value.filter((_, i) => i !== index)
  picking.value = null
}

function rename(index: number, name: string) {
  model.value = model.value.map((c, i) => (i === index ? { ...c, name } : c))
}

function setStyles(index: number, styles: string[]) {
  model.value = model.value.map((c, i) => (i === index ? { ...c, styles } : c))
}

function openPicker(index: number) {
  picking.value = picking.value === index ? null : index
  search.value = ''
  custom.value = ''
}

function toggleStyle(index: number, style: string, on: boolean) {
  const have = model.value[index].styles
  setStyles(index, on ? (have.includes(style) ? have : [...have, style]) : have.filter((s) => s !== style))
}

function toggleGroup(index: number, group: BjcpCategory, on: boolean) {
  const labels = group.styles.map(styleLabel)
  const have = model.value[index].styles
  setStyles(index, on ? [...have, ...labels.filter((l) => !have.includes(l))] : have.filter((s) => !labels.includes(s)))
}

function addCustom(index: number) {
  const value = custom.value.trim()
  custom.value = ''
  if (value && !model.value[index].styles.some((s) => s.toLowerCase() === value.toLowerCase())) setStyles(index, [...model.value[index].styles, value])
}

/** The BJCP groups that match the search, each with the styles that match (a group name that matches keeps all its styles). */
const groups = computed(() => {
  const q = search.value.trim().toLowerCase()
  if (!q) return BJCP_2021
  return BJCP_2021.map((g) => ({
    ...g,
    styles: `${g.code} ${g.name}`.toLowerCase().includes(q) ? g.styles : g.styles.filter((s) => styleLabel(s).toLowerCase().includes(q)),
  })).filter((g) => g.styles.length > 0)
})

const groupState = (index: number, group: BjcpCategory) => {
  const have = model.value[index].styles
  const count = group.styles.filter((s) => have.includes(styleLabel(s))).length
  return { checked: count === group.styles.length, indeterminate: count > 0 && count < group.styles.length }
}
</script>

<template>
  <section class="categories" aria-label="Categories and styles">
    <div class="intro">
      <h3>Categories and styles</h3>
      <p class="muted">
        Add the categories this competition judges and choose the styles in each (BJCP 2021). Only these can be picked when a beer is
        entered. Leave it empty to type a category by hand.
      </p>
    </div>

    <article v-for="(category, index) in model" :key="index" class="category" :aria-label="`Category ${index + 1}`">
      <div class="head">
        <input
          :value="category.name"
          :aria-label="`Name of category ${index + 1}`"
          placeholder="Category name, such as Pale Ales"
          maxlength="120"
          @input="rename(index, ($event.target as HTMLInputElement).value)"
        />
        <button type="button" :aria-label="`Remove ${label(index)}`" @click="removeCategory(index)">Remove</button>
      </div>

      <ul v-if="category.styles.length" class="chips" :aria-label="`Styles in ${label(index)}`">
        <li v-for="style in category.styles" :key="style">
          <span>{{ style }}</span>
          <button type="button" class="x" :aria-label="`Remove ${style} from ${label(index)}`" @click="toggleStyle(index, style, false)">×</button>
        </li>
      </ul>
      <p v-else class="muted none">No styles yet.</p>

      <button
        type="button"
        class="choose"
        :aria-expanded="picking === index"
        :aria-label="`Choose styles for ${label(index)}`"
        @click="openPicker(index)"
      >
        {{ picking === index ? 'Done' : category.styles.length ? 'Choose styles' : '＋ Choose styles' }}
      </button>

      <div v-if="picking === index" class="picker" role="group" :aria-label="`Styles for ${label(index)}`">
        <input v-model="search" type="search" class="search" :aria-label="`Search styles for ${label(index)}`" placeholder="Search styles, such as IPA or 21" />
        <div class="list">
          <p v-if="groups.length === 0" class="muted none">No BJCP style matches “{{ search }}”.</p>
          <div v-for="g in groups" :key="g.code" class="group">
            <label class="group-head">
              <input
                type="checkbox"
                :checked="groupState(index, g).checked"
                :indeterminate="groupState(index, g).indeterminate"
                :aria-label="`All styles in ${g.code}. ${g.name}`"
                @change="toggleGroup(index, g, ($event.target as HTMLInputElement).checked)"
              />
              <strong>{{ g.code }}. {{ g.name }}</strong>
            </label>
            <label v-for="s in g.styles" :key="styleLabel(s)" class="style">
              <input
                type="checkbox"
                :checked="category.styles.includes(styleLabel(s))"
                @change="toggleStyle(index, styleLabel(s), ($event.target as HTMLInputElement).checked)"
              />
              <span>{{ styleLabel(s) }}</span>
            </label>
          </div>
        </div>
        <div class="custom">
          <input
            v-model="custom"
            :aria-label="`Other style for ${label(index)}`"
            placeholder="Not in the list? Type a style"
            maxlength="120"
            @keydown.enter.prevent="addCustom(index)"
          />
          <button type="button" :aria-label="`Add other style to ${label(index)}`" @click="addCustom(index)">Add</button>
        </div>
      </div>
    </article>

    <button type="button" class="add" @click="addCategory">＋ Add a category</button>
  </section>
</template>

<style scoped>
.categories {
  display: grid;
  gap: 0.6rem;
  min-width: 0;
  padding-top: 0.25rem;
  border-top: 1px solid var(--line);
}
h3 {
  margin: 0.4rem 0 0.2rem;
  font-size: 1rem;
}
.intro p,
.none {
  margin: 0;
  font-size: 0.85rem;
}
.category {
  display: grid;
  gap: 0.5rem;
  min-width: 0;
  padding: 0.6rem;
  border: 1px solid var(--line);
  border-radius: 0.6rem;
  background: var(--surface-2);
}
.head,
.custom {
  display: flex;
  gap: 0.4rem;
}
.head input,
.custom input {
  flex: 1;
  min-width: 0;
}
.chips {
  list-style: none;
  margin: 0;
  padding: 0;
  display: flex;
  flex-wrap: wrap;
  gap: 0.3rem;
}
.chips li {
  display: inline-flex;
  align-items: center;
  gap: 0.2rem;
  max-width: 100%;
  background: var(--accent-soft);
  color: var(--accent);
  border-radius: 999px;
  padding: 0 0.2rem 0 0.6rem;
  font-size: 0.85rem;
}
.chips li span {
  overflow-wrap: anywhere;
}
.x {
  border: none;
  background: transparent;
  color: inherit;
  padding: 0 0.35rem;
  font-size: 1rem;
  line-height: 1.4;
}
.choose {
  justify-self: start;
}
.add {
  justify-self: start;
}
.picker {
  display: grid;
  gap: 0.5rem;
  min-width: 0;
  padding: 0.5rem;
  border: 1px solid var(--line);
  border-radius: 0.5rem;
  background: var(--surface);
}
.search {
  width: 100%;
  min-width: 0;
  box-sizing: border-box;
}
.list {
  max-height: 14rem;
  overflow-y: auto;
  display: grid;
  gap: 0.35rem;
  align-content: start;
  padding-right: 0.25rem;
}
.group {
  display: grid;
  gap: 0.1rem;
}
.group-head,
.style {
  display: flex;
  align-items: flex-start;
  gap: 0.45rem;
  cursor: pointer;
}
.style {
  padding-left: 1.4rem;
}
.style span,
.group-head strong {
  overflow-wrap: anywhere;
}
</style>
