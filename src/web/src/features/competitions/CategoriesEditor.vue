<script setup lang="ts">
import { computed, ref } from 'vue'
import { BJCP_2021, styleLabel } from './bjcp'

/**
 * The categories a competition judges, and the styles that can be entered in each. Styles come from the BJCP 2021 guidelines, and
 * a competition that takes something the guidelines do not cover (mead, cider, a house style) can type its own.
 */
export interface CategoryDraft {
  name: string
  styles: string[]
}

const model = defineModel<CategoryDraft[]>({ required: true })
const custom = ref<Record<number, string>>({})

const label = (index: number) => model.value[index].name.trim() || `category ${index + 1}`

function addCategory() {
  model.value = [...model.value, { name: '', styles: [] }]
}

function removeCategory(index: number) {
  model.value = model.value.filter((_, i) => i !== index)
}

function rename(index: number, name: string) {
  model.value = model.value.map((c, i) => (i === index ? { ...c, name } : c))
}

function addStyles(index: number, styles: string[]) {
  const have = model.value[index].styles
  const added: string[] = []
  for (const style of styles.map((s) => s.trim())) {
    if (style && ![...have, ...added].some((s) => s.toLowerCase() === style.toLowerCase())) added.push(style)
  }
  if (added.length) model.value = model.value.map((c, i) => (i === index ? { ...c, styles: [...c.styles, ...added] } : c))
}

const addStyle = (index: number, style: string) => addStyles(index, [style])

function addBjcpCategory(index: number, code: string) {
  const group = BJCP_2021.find((g) => g.code === code)
  if (group) addStyles(index, group.styles.map(styleLabel))
}

function removeStyle(index: number, style: string) {
  model.value = model.value.map((c, i) => (i === index ? { ...c, styles: c.styles.filter((s) => s !== style) } : c))
}

function addCustom(index: number) {
  addStyle(index, custom.value[index] ?? '')
  custom.value[index] = ''
}

/** The styles of the BJCP list that this category does not already have. */
const groups = computed(() =>
  model.value.map((category) =>
    BJCP_2021.map((g) => ({ ...g, styles: g.styles.filter((s) => !category.styles.includes(styleLabel(s))) })).filter((g) => g.styles.length > 0),
  ),
)
</script>

<template>
  <fieldset class="categories">
    <legend>Categories and styles</legend>
    <p class="muted hint">
      Set up the categories this competition judges and the styles in each (BJCP 2021). When a beer is entered, only these can be chosen.
      Leave it empty to type a category by hand.
    </p>

    <div v-for="(category, index) in model" :key="index" class="category" role="group" :aria-label="`Category ${index + 1}`">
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
          {{ style }}
          <button type="button" class="x" :aria-label="`Remove ${style} from ${label(index)}`" @click="removeStyle(index, style)">×</button>
        </li>
      </ul>
      <p v-else class="muted none">No styles yet.</p>

      <div class="adders">
        <select
          :aria-label="`Add a BJCP style to ${label(index)}`"
          :value="''"
          @change="(e) => { addStyle(index, (e.target as HTMLSelectElement).value); (e.target as HTMLSelectElement).value = '' }"
        >
          <option value="">Add a BJCP style…</option>
          <optgroup v-for="g in groups[index]" :key="g.code" :label="`${g.code}. ${g.name}`">
            <option v-for="s in g.styles" :key="styleLabel(s)" :value="styleLabel(s)">{{ styleLabel(s) }}</option>
          </optgroup>
        </select>
        <select
          :aria-label="`Add every style in a BJCP category to ${label(index)}`"
          :value="''"
          @change="(e) => { addBjcpCategory(index, (e.target as HTMLSelectElement).value); (e.target as HTMLSelectElement).value = '' }"
        >
          <option value="">Add a whole BJCP category…</option>
          <option v-for="g in BJCP_2021" :key="g.code" :value="g.code">{{ g.code }}. {{ g.name }}</option>
        </select>
      </div>
      <div class="adders">
        <input
          v-model="custom[index]"
          :aria-label="`Other style for ${label(index)}`"
          placeholder="Another style, typed in"
          maxlength="120"
          @keydown.enter.prevent="addCustom(index)"
        />
        <button type="button" :aria-label="`Add other style to ${label(index)}`" @click="addCustom(index)">Add</button>
      </div>
    </div>

    <div>
      <button type="button" @click="addCategory">Add a category</button>
    </div>
  </fieldset>
</template>

<style scoped>
.categories {
  display: grid;
  gap: 0.6rem;
  border: 1px solid var(--line);
  border-radius: 0.6rem;
  padding: 0.6rem 0.75rem;
}
legend {
  padding: 0 0.35rem;
  color: var(--muted);
}
.hint,
.none {
  margin: 0;
  font-size: 0.85rem;
}
.category {
  display: grid;
  gap: 0.45rem;
  padding: 0.55rem;
  border: 1px solid var(--line);
  border-radius: 0.5rem;
  background: var(--surface-2);
}
.head,
.adders {
  display: flex;
  gap: 0.4rem;
}
.head input,
.adders input,
.adders select {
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
  gap: 0.25rem;
  background: var(--accent-soft);
  color: var(--accent);
  border-radius: 999px;
  padding: 0 0.2rem 0 0.6rem;
  font-size: 0.85rem;
}
.x {
  border: none;
  background: transparent;
  color: inherit;
  padding: 0 0.35rem;
  font-size: 1rem;
  line-height: 1.4;
}
@media (max-width: 40rem) {
  .adders {
    flex-wrap: wrap;
  }
}
</style>
