<script setup lang="ts">
import { computed } from 'vue'
import { isoWeekOf } from '../../shared/isoWeek'
import type { Brew } from './brewsApi'

/**
 * The touch action bar pinned to the bottom of the screen when a block is tapped (UI Design, section 7.2). Every
 * drag has a tap-based equivalent here: a week earlier or later, the previous or next fermenter, shorter or longer.
 */
const props = defineProps<{
  brew: Brew
  fermenterName: string
  canUp: boolean
  canDown: boolean
}>()

const emit = defineEmits<{
  earlier: []
  later: []
  up: []
  down: []
  shorter: []
  longer: []
  edit: []
  delete: []
  close: []
}>()

const span = computed(() => {
  if (!props.brew.startWeek || !props.brew.durationWeeks) return 'Unscheduled'
  const last = new Date(`${props.brew.endWeek}T00:00:00Z`)
  last.setUTCDate(last.getUTCDate() - 7)
  const from = isoWeekOf(props.brew.startWeek).week
  const to = isoWeekOf(last.toISOString().slice(0, 10)).week
  const pad = (n: number) => String(n).padStart(2, '0')
  return from === to ? `W${pad(from)}` : `W${pad(from)}–W${pad(to)}`
})
const placed = computed(() => props.brew.fermenterId !== null)
</script>

<template>
  <div class="action-bar" role="toolbar" :aria-label="`Actions for ${brew.name}`">
    <div class="summary">
      <strong>{{ brew.name }}</strong>
      <span class="muted"> · {{ fermenterName || 'Unscheduled' }} · {{ span }}</span>
      <button type="button" class="close" aria-label="Deselect" @click="emit('close')">✕</button>
    </div>
    <div class="buttons">
      <button type="button" :disabled="!placed" @click="emit('earlier')">◀ Week</button>
      <button type="button" :disabled="!placed" @click="emit('later')">Week ▶</button>
      <button type="button" :disabled="!placed || !canUp" @click="emit('up')">▲ Fermenter</button>
      <button type="button" :disabled="!placed || !canDown" @click="emit('down')">▼ Fermenter</button>
      <button type="button" :disabled="!placed || (brew.durationWeeks ?? 1) <= 1" @click="emit('shorter')">− Shorter</button>
      <button type="button" :disabled="!placed" @click="emit('longer')">＋ Longer</button>
      <button type="button" class="primary" @click="emit('edit')">Edit</button>
      <button type="button" class="danger" @click="emit('delete')">Delete</button>
    </div>
  </div>
</template>

<style scoped>
.action-bar {
  position: fixed;
  left: var(--nav-left);
  right: 0;
  bottom: var(--nav-bottom);
  z-index: var(--z-bar);
  background: var(--surface);
  border-top: 1px solid var(--line-strong);
  box-shadow: 0 -4px 16px rgb(0 0 0 / 0.18);
  padding: 0.6rem 0.75rem calc(0.6rem + env(safe-area-inset-bottom));
  display: grid;
  gap: 0.5rem;
}
.summary {
  display: flex;
  align-items: center;
  gap: 0.25rem;
}
.close {
  margin-left: auto;
  border: none;
  background: transparent;
}
.summary strong {
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}
.summary .muted {
  white-space: nowrap;
}
.buttons {
  display: grid;
  grid-template-columns: repeat(4, 1fr);
  gap: 0.4rem;
}
.buttons button,
.close {
  min-height: 44px;
  min-width: 44px;
}
.buttons button {
  padding-inline: 0.3rem;
  font-size: 0.9rem;
  white-space: nowrap;
}
@media (min-width: 40rem) {
  .buttons {
    display: flex;
    flex-wrap: wrap;
    justify-content: center;
  }
}
</style>
