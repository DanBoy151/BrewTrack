<script setup lang="ts">
defineProps<{ canUndo: boolean; canRedo: boolean }>()
const emit = defineEmits<{ undo: []; redo: []; history: [] }>()
</script>

<template>
  <div class="undo-bar" role="group" aria-label="Undo and history">
    <button type="button" :disabled="!canUndo" title="Undo (Ctrl+Z)" @click="emit('undo')">↶ Undo</button>
    <button type="button" :disabled="!canRedo" title="Redo (Ctrl+Shift+Z)" @click="emit('redo')">↷ Redo</button>
    <button type="button" aria-label="History" title="Change history" @click="emit('history')">🕘</button>
  </div>
</template>

<style scoped>
.undo-bar {
  display: flex;
  gap: 0.35rem;
}
@media (max-width: 40rem) {
  button {
    min-height: 44px;
    min-width: 44px;
  }
}
</style>
