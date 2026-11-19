<script setup lang="ts">
import { computed, onMounted, ref } from 'vue'
import { vFocusFirst } from '../../shared/ui/focusFirst'
import { brewfatherApi, OVERRIDE_FIELDS, type Override } from './brewfatherApi'
import { useBatchStore } from './batchStore'

/**
 * Everything where Brewfather has changed something the user had overridden, in one list, so each can be settled: keep my value, or
 * use Brewfather's (V4 and V24). Each choice is its own undoable command, and nothing is decided for the user.
 */
const emit = defineEmits<{ close: [] }>()
const store = useBatchStore()

const recipeNames = ref<Record<string, string>>({})

function labelOf(o: Override): string {
  const field = OVERRIDE_FIELDS[o.entityType as 'bf_batch' | 'bf_recipe']?.find((f) => f.field === o.field)?.label ?? o.field
  if (o.entityType === 'bf_batch') {
    const batch = store.batches.find((b) => b.id === o.entityId)
    return `${batch ? `#${batch.batchNo} ${batch.name}` : 'A batch'}: ${field}`
  }
  return `${recipeNames.value[o.entityId] ?? 'A recipe'}: ${field}`
}

const items = computed(() => store.drifted)

onMounted(async () => {
  if (items.value.some((o) => o.entityType === 'bf_recipe')) {
    try {
      recipeNames.value = Object.fromEntries((await brewfatherApi.recipes()).map((r) => [r.id, r.name]))
    } catch {
      // Without names the list still says which field.
    }
  }
})
</script>

<template>
  <div class="backdrop" @click.self="emit('close')">
    <div v-focus-first class="modal" role="dialog" aria-modal="true" aria-label="Changes to review" @keydown.esc.stop="emit('close')">
      <header>
        <h2>Changes to review</h2>
        <button type="button" class="close" aria-label="Close" @click="emit('close')">✕</button>
      </header>
      <p class="muted">Brewfather has changed things you had edited. Nothing changes until you choose.</p>
      <p v-if="items.length === 0" class="muted">Nothing to review.</p>
      <ul v-else>
        <li v-for="o in items" :key="o.id">
          <strong>{{ labelOf(o) }}</strong>
          <span>You have <em>{{ o.value }}</em>. Brewfather now says <em>{{ o.driftValue }}</em>.</span>
          <span class="row">
            <button type="button" :disabled="store.busy" :aria-label="`Keep mine for ${labelOf(o)}`" @click="store.keepOverride(o)">Keep mine</button>
            <button type="button" class="primary" :disabled="store.busy" :aria-label="`Use Brewfather's for ${labelOf(o)}`" @click="store.clearOverride(o)">Use Brewfather's</button>
          </span>
        </li>
      </ul>
    </div>
  </div>
</template>

<style scoped>
.backdrop {
  position: fixed;
  inset: 0;
  z-index: 60;
  background: rgb(0 0 0 / 0.45);
  display: grid;
  place-items: center;
  padding: 1rem;
}
.modal {
  background: var(--surface);
  border-radius: 0.9rem;
  width: min(34rem, 100%);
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
.close {
  border: none;
  background: transparent;
}
ul {
  list-style: none;
  margin: 0;
  padding: 0;
  display: grid;
  gap: 0.5rem;
}
li {
  display: grid;
  gap: 0.25rem;
  padding: 0.5rem 0.75rem;
  border: 1px solid var(--warn-line);
  background: var(--warn-bg);
  border-radius: 0.6rem;
  color: var(--warn);
}
.row {
  display: flex;
  gap: 0.5rem;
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
  button {
    min-height: 44px;
  }
}
</style>
