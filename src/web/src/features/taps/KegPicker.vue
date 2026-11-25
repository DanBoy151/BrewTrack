<script setup lang="ts">
import BaseDialog from '../../shared/ui/BaseDialog.vue'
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
  <BaseDialog :label="`Put a keg on ${tapName}`" width="30rem" @close="emit('close')">
    <template #title>Put a keg on {{ tapName }}</template>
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
  </BaseDialog>
</template>

<style scoped>
h2,
p {
  margin: 0;
}
h2 {
  font-size: 1.15rem;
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
  button {
    min-height: 44px;
  }
}
</style>
