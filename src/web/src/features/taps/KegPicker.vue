<script setup lang="ts">
import { vFocusFirst } from '../../shared/ui/focusFirst'
import UnitDisplay from '../../shared/ui/UnitDisplay.vue'
import type { AvailableFill } from './tapStore'

/**
 * Choose a keg to put on a tap. This is the tap-based alternative to dragging a keg onto the tap, so the board works
 * on a phone or without a pointer (UI Design, section 7). Kegs already on another tap are listed too: choosing one moves it.
 */
defineProps<{ tapName: string; available: AvailableFill[] }>()
const emit = defineEmits<{ choose: [fill: AvailableFill]; close: [] }>()
</script>

<template>
  <div class="backdrop" @click.self="emit('close')">
    <div class="modal" v-focus-first role="dialog" aria-modal="true" :aria-label="`Put a keg on ${tapName}`" @keydown.esc.stop="emit('close')">
      <header>
        <h2>Put a keg on {{ tapName }}</h2>
        <button type="button" class="close" aria-label="Close" @click="emit('close')">✕</button>
      </header>
      <p v-if="available.length === 0" class="muted">There are no kegs with beer in them. Record a fill on the Kegs page first.</p>
      <ul v-else class="list">
        <li v-for="a in available" :key="a.fill.id">
          <button type="button" class="pick" @click="emit('choose', a)">
            <span class="swatch" :style="{ background: a.fill.colour ?? 'var(--line-strong)' }" aria-hidden="true" />
            <span class="beer">{{ a.fill.beer }}</span>
            <span class="muted">{{ a.kegName }} · <UnitDisplay kind="volume" :value="a.fill.volumeL" /> · {{ a.fill.status }}<template v-if="a.onTap"> · on {{ a.onTap.name }}</template></span>
          </button>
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
  width: min(30rem, 100%);
  max-height: calc(100vh - 2rem);
  overflow-y: auto;
  padding: 1rem 1.25rem;
  display: grid;
  gap: 0.75rem;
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
h2 {
  font-size: 1.15rem;
}
.close {
  border: none;
  background: transparent;
}
.list {
  list-style: none;
  margin: 0;
  padding: 0;
  display: grid;
  gap: 0.4rem;
}
.pick {
  width: 100%;
  display: grid;
  grid-template-columns: auto 1fr;
  gap: 0.1rem 0.6rem;
  text-align: left;
  align-items: center;
}
.pick .muted {
  grid-column: 2;
  font-size: 0.85rem;
}
.swatch {
  width: 1rem;
  height: 1rem;
  border-radius: 50%;
  grid-row: 1 / span 2;
  border: 1px solid var(--line-strong);
}
.beer {
  font-weight: 600;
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
