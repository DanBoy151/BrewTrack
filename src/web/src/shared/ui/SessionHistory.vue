<script setup lang="ts">
import { vCloseOnOutside } from './closeOnOutside'
import { vFocusFirst } from './focusFirst'
import { onMounted, ref } from 'vue'
import { historyPage, type HistoryEntry } from '../api/commands'

/**
 * The change history for the entities a screen cares about, newest first, including earlier sessions (UI Design, section 5.4).
 * It reads the audit log. Only the most recent command of this session can be undone from here.
 */
const props = defineProps<{ entityTypes: string[]; latestCommandId?: string; canUndo: boolean; title?: string }>()
const emit = defineEmits<{ close: []; undo: [] }>()

const entries = ref<HistoryEntry[]>([])
const loading = ref(true)
const failed = ref(false)

async function load() {
  loading.value = true
  try {
    const page = await historyPage(200)
    // The log holds every module's changes, so only the ones this screen is about are shown.
    entries.value = page.items.filter((e) => props.entityTypes.includes(e.entityType))
    failed.value = false
  } catch {
    failed.value = true
  } finally {
    loading.value = false
  }
}

function time(at: string): string {
  return new Date(at).toLocaleString('en-GB', { day: 'numeric', month: 'short', hour: '2-digit', minute: '2-digit' })
}

async function undo() {
  emit('undo')
}

defineExpose({ load })
onMounted(load)
</script>

<template>
  <aside class="drawer" v-focus-first v-close-on-outside="() => emit('close')" role="dialog" aria-label="Change history" @keydown.esc.stop="emit('close')">
    <header>
      <h2>{{ title ?? 'History' }}</h2>
      <button type="button" class="close" aria-label="Close" @click="emit('close')">✕</button>
    </header>
    <p v-if="loading" class="muted">Loading…</p>
    <p v-else-if="failed" class="field-error" role="alert">Could not load the history. <button type="button" @click="load">Retry</button></p>
    <p v-else-if="entries.length === 0" class="muted">Nothing has changed yet.</p>
    <ul v-else>
      <li v-for="e in entries" :key="e.id" :class="{ undone: e.undone }">
        <span class="summary">{{ e.summary }}</span>
        <span class="muted when">{{ time(e.at) }}<template v-if="e.undone"> · undone</template></span>
        <button v-if="e.commandId === latestCommandId && canUndo" type="button" @click="undo">Undo</button>
      </li>
    </ul>
  </aside>
</template>

<style scoped>
.drawer {
  position: fixed;
  top: 0;
  right: 0;
  bottom: 0;
  width: min(26rem, 100vw);
  z-index: var(--z-drawer);
  background: var(--surface);
  border-left: 1px solid var(--line-strong);
  box-shadow: -4px 0 18px rgb(0 0 0 / 0.2);
  padding: 1rem;
  overflow-y: auto;
  display: grid;
  align-content: start;
  gap: 0.75rem;
}
header {
  display: flex;
  align-items: center;
  justify-content: space-between;
}
h2 {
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
  gap: 0.4rem;
}
li {
  display: grid;
  grid-template-columns: 1fr auto;
  gap: 0.1rem 0.6rem;
  padding: 0.45rem 0.6rem;
  border: 1px solid var(--line);
  border-radius: 0.6rem;
}
li.undone .summary {
  text-decoration: line-through;
  color: var(--muted);
}
.when {
  font-size: 0.85rem;
  grid-column: 1;
}
li button {
  grid-column: 2;
  grid-row: 1 / span 2;
  align-self: center;
}
@media (max-width: 40rem) {
  button {
    min-height: 44px;
    min-width: 44px;
  }
}
</style>
