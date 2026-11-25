<script setup lang="ts">
import BaseDialog from '../../shared/ui/BaseDialog.vue'
import { computed, onMounted, ref } from 'vue'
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
  <BaseDialog label="Changes to review" width="34rem" @close="emit('close')">
    <template #title>Changes to review</template>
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
  </BaseDialog>
</template>

<style scoped>
h2,
p {
  margin: 0;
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
  button {
    min-height: 44px;
  }
}
</style>
