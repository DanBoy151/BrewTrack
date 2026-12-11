<script setup lang="ts">
import { computed } from 'vue'
import { textColourFor } from './contrast'
import type { Brew } from './brewsApi'

/**
 * Brews with no calendar slot (UI Design, section 2). Drag one onto the grid to schedule it, or tap it to open the
 * editor and choose a fermenter and week there.
 */
const props = defineProps<{ brews: Brew[]; open: boolean }>()
const emit = defineEmits<{
  'update:open': [open: boolean]
  press: [brew: Brew, event: PointerEvent]
  edit: [brew: Brew]
}>()

const count = computed(() => props.brews.length)

function onPress(brew: Brew, event: PointerEvent) {
  if (event.button !== 0 && event.pointerType === 'mouse') return
  emit('press', brew, event)
}
</script>

<template>
  <section v-if="open" class="tray" aria-label="Unscheduled brews">
    <header>
      <h2>Unscheduled ({{ count }})</h2>
      <button type="button" aria-label="Close tray" @click="emit('update:open', false)">✕</button>
    </header>
    <p v-if="count === 0" class="muted">Every brew has a place on the calendar.</p>
    <ul v-else>
      <li v-for="b in brews" :key="b.id">
        <button
          type="button"
          class="chip"
          :style="{ background: b.colour, color: textColourFor(b.colour) }"
          :aria-label="`${b.name}. Drag onto the calendar to schedule, or press Enter to edit`"
          :data-brew-id="b.id"
          @pointerdown="onPress(b, $event)"
          @keydown.enter.prevent="emit('edit', b)"
        >
          {{ b.name }}
        </button>
      </li>
    </ul>
    <p v-if="count > 0" class="muted hint">Drag a brew onto the grid, or tap it to choose a fermenter and week.</p>
  </section>
</template>

<style scoped>
.tray {
  background: var(--surface);
  border: 1px solid var(--line);
  border-radius: 0.75rem;
  padding: 0.6rem 0.9rem;
}
header {
  display: flex;
  align-items: center;
  justify-content: space-between;
}
h2 {
  margin: 0;
  font-size: 1rem;
}
header button {
  border: none;
  background: transparent;
}
ul {
  list-style: none;
  padding: 0;
  margin: 0.5rem 0 0;
  display: flex;
  flex-wrap: wrap;
  gap: 0.5rem;
}
/* Beside the grid the chips are a list down the side. */
@media (min-width: 90rem) {
  ul {
    flex-direction: column;
  }
  .chip {
    width: 100%;
    text-align: left;
  }
}
.chip {
  border: 1px solid color-mix(in srgb, currentColor 35%, transparent);
  font-weight: 600;
  cursor: grab;
  touch-action: pan-x pan-y;
  user-select: none;
  min-height: 2.2rem;
}
.hint {
  margin: 0.5rem 0 0;
  font-size: 0.85rem;
}
@media (max-width: 40rem) {
  .chip {
    min-height: 44px;
  }
}
</style>
