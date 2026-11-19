<script setup lang="ts">
import { computed, ref } from 'vue'
import type { Override } from './brewfatherApi'

/**
 * One field that can be overridden (decisions V4 and V24). It shows the value that counts (the override if there is one,
 * otherwise Brewfather's), says when it is the user's own, and offers to go back to Brewfather's. When Brewfather has changed
 * the field since the override was made, it asks which to keep, field by field. Nothing is ever applied automatically.
 */
const props = defineProps<{
  label: string
  kind: 'text' | 'date'
  effective: string | null
  upstream: string | null
  override: Override | null
  busy?: boolean
}>()
const emit = defineEmits<{ set: [value: string]; clear: []; keep: [] }>()

const editing = ref(false)
const value = ref('')
const submitted = ref(false)

const drift = computed(() => props.override?.driftValue ?? null)
const empty = computed(() => value.value.trim() === '')

function startEdit() {
  value.value = props.effective ?? ''
  submitted.value = false
  editing.value = true
}

function save() {
  submitted.value = true
  if (empty.value) return
  emit('set', value.value.trim())
  editing.value = false
}
</script>

<template>
  <div class="field" :data-field="label">
    <div class="line">
      <span class="label">{{ label }}</span>
      <template v-if="!editing">
        <strong class="value">{{ effective ?? '—' }}</strong>
        <span v-if="override" class="badge own" title="You set this. Brewfather says something else.">edited</span>
        <span v-if="drift" class="badge drift">changed in Brewfather</span>
        <span class="spacer" />
        <button type="button" :disabled="busy" :aria-label="`Edit ${label}`" @click="startEdit">Edit</button>
        <button v-if="override && !drift" type="button" :disabled="busy" :aria-label="`Use Brewfather's ${label}`" @click="emit('clear')">Use Brewfather's</button>
      </template>
    </div>

    <p v-if="override && !editing" class="says muted">Brewfather says: {{ upstream ?? '—' }}</p>

    <form v-if="editing" class="edit" novalidate @submit.prevent="save">
      <input v-model="value" :type="kind" :aria-label="`${label} (your value)`" :aria-invalid="submitted && empty" />
      <button type="submit" class="primary">Save</button>
      <button type="button" @click="editing = false">Cancel</button>
      <span v-if="submitted && empty" class="field-error">A value is required. To go back to Brewfather's, use "Use Brewfather's".</span>
    </form>

    <div v-if="drift && !editing" class="resolve" role="group" :aria-label="`${label} changed in Brewfather`">
      <p>Brewfather now says <strong>{{ drift }}</strong>. You have <strong>{{ override?.value }}</strong>.</p>
      <div class="row">
        <button type="button" :disabled="busy" @click="emit('keep')">Keep mine</button>
        <button type="button" class="primary" :disabled="busy" @click="emit('clear')">Use Brewfather's</button>
      </div>
    </div>
  </div>
</template>

<style scoped>
.field {
  display: grid;
  gap: 0.25rem;
  padding: 0.4rem 0;
  border-bottom: 1px solid var(--line);
}
.line {
  display: flex;
  flex-wrap: wrap;
  gap: 0.4rem 0.6rem;
  align-items: center;
}
.label {
  width: 6rem;
  color: var(--muted);
}
.spacer {
  flex: 1;
}
.badge {
  font-size: 0.75rem;
  padding: 0 0.45rem;
  border-radius: 999px;
  border: 1px solid var(--line-strong);
}
.badge.own {
  border-color: var(--accent);
  color: var(--accent);
}
.badge.drift {
  border-color: var(--warn-line);
  background: var(--warn-bg);
  color: var(--warn);
}
.says,
p {
  margin: 0;
}
.says {
  font-size: 0.85rem;
  padding-left: 6.6rem;
}
.edit {
  display: flex;
  flex-wrap: wrap;
  gap: 0.4rem;
  align-items: center;
}
.resolve {
  border: 1px solid var(--warn-line);
  background: var(--warn-bg);
  color: var(--warn);
  border-radius: 0.6rem;
  padding: 0.5rem 0.75rem;
  display: grid;
  gap: 0.4rem;
}
.row {
  display: flex;
  gap: 0.5rem;
}
@media (max-width: 40rem) {
  button,
  input {
    min-height: 44px;
  }
  .says {
    padding-left: 0;
  }
}
</style>
