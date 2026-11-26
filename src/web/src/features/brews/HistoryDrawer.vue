<script setup lang="ts">
import { onMounted, ref } from 'vue'
import { vCloseOnOutside } from '../../shared/ui/closeOnOutside'
import { brewsApi, type HistoryEntry } from './brewsApi'
import { useCalendarStore } from './calendarStore'

/**
 * The change history for brews and fermenters, newest first, including earlier sessions (UI Design, section 5.4).
 * It reads the audit log. Only the most recent command of this session can be undone from here.
 */
const emit = defineEmits<{ close: [] }>()
const store = useCalendarStore()

const entries = ref<HistoryEntry[]>([])
const loading = ref(true)
const failed = ref(false)

async function load() {
  loading.value = true
  try {
    const page = await brewsApi.history(100)
    // The log also holds settings changes, which do not belong on the calendar.
    entries.value = page.items.filter((e) => e.entityType === 'brew' || e.entityType === 'fermenter')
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

const latest = () => store.undoStack[store.undoStack.length - 1]

async function undo() {
  await store.undo()
  await load()
}

onMounted(load)
</script>

<template>
  <aside class="drawer" v-close-on-outside="() => emit('close')" role="dialog" aria-label="Change history" @keydown.esc.stop="emit('close')">
    <header>
      <h2>History</h2>
      <button type="button" class="close" aria-label="Close" @click="emit('close')">✕</button>
    </header>
    <p v-if="loading" class="muted">Loading…</p>
    <p v-else-if="failed" class="field-error" role="alert">Could not load the history. <button type="button" @click="load">Retry</button></p>
    <p v-else-if="entries.length === 0" class="muted">Nothing has changed yet.</p>
    <ul v-else>
      <li v-for="e in entries" :key="e.id" :class="{ undone: e.undone }">
        <span class="summary">{{ e.summary }}</span>
        <span class="muted when">{{ time(e.at) }}<template v-if="e.undone"> · undone</template></span>
        <button v-if="e.commandId === latest() && store.canUndo" type="button" @click="undo">Undo</button>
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
  z-index: var(--z-drawer);
  width: min(24rem, 100vw);
  background: var(--surface);
  border-left: 1px solid var(--line-strong);
  box-shadow: -6px 0 24px rgb(0 0 0 / 0.2);
  padding: 0.75rem 1rem;
  overflow-y: auto;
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
  padding: 0;
  display: grid;
  gap: 0.5rem;
}
li {
  display: grid;
  gap: 0.15rem;
  padding: 0.5rem 0.6rem;
  border: 1px solid var(--line);
  border-radius: 0.6rem;
}
li.undone .summary {
  text-decoration: line-through;
  color: var(--muted);
}
.when {
  font-size: 0.8rem;
}
li button {
  justify-self: start;
}
</style>
