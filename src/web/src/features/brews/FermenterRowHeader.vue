<script setup lang="ts">
import { onBeforeUnmount, ref, watch } from 'vue'
import UnitDisplay from '../../shared/ui/UnitDisplay.vue'
import type { Fermenter } from './brewsApi'

/** The sticky name cell of a fermenter row: name, capacity, small icons, and a menu (UI Design, section 3.1). */
defineProps<{ fermenter: Fermenter; canMoveUp: boolean; canMoveDown: boolean }>()
const emit = defineEmits<{ edit: []; retire: []; restore: []; up: []; down: [] }>()

const open = ref(false)
const root = ref<HTMLElement | null>(null)

// The menu closes when the user clicks or taps anywhere outside it, and when focus moves out of it by keyboard.
function onOutside(event: Event) {
  if (root.value && !root.value.contains(event.target as Node)) open.value = false
}
function onFocusOut(event: FocusEvent) {
  const next = event.relatedTarget as Node | null
  if (next && root.value && !root.value.contains(next)) open.value = false
}
watch(open, (isOpen) => {
  if (isOpen) document.addEventListener('pointerdown', onOutside, true)
  else document.removeEventListener('pointerdown', onOutside, true)
})
onBeforeUnmount(() => document.removeEventListener('pointerdown', onOutside, true))

function choose(action: 'edit' | 'retire' | 'restore' | 'up' | 'down') {
  open.value = false
  if (action === 'edit') emit('edit')
  else if (action === 'retire') emit('retire')
  else if (action === 'restore') emit('restore')
  else if (action === 'up') emit('up')
  else emit('down')
}
</script>

<template>
  <div ref="root" class="header" :class="{ retired: !!fermenter.retiredAt }" @focusout="onFocusOut" @keydown.esc="open = false">
    <div class="top">
      <span class="name" :title="fermenter.name">{{ fermenter.name }}</span>
      <button type="button" class="menu-button" :aria-label="`Actions for ${fermenter.name}`" aria-haspopup="true" :aria-expanded="open" @click="open = !open">⋮</button>
    </div>
    <div class="meta">
      <UnitDisplay kind="volume" :value="fermenter.capacityL" />
      <span v-if="fermenter.tempControlled" title="Temperature controlled" aria-label="Temperature controlled">🌡</span>
      <span v-if="fermenter.pressureCapable" title="Pressure capable" aria-label="Pressure capable">⏚</span>
      <span v-if="fermenter.retiredAt" class="tag">Retired</span>
    </div>
    <div v-if="open" class="menu" role="menu">
      <button type="button" role="menuitem" @click="choose('edit')">Edit</button>
      <button v-if="!fermenter.retiredAt" type="button" role="menuitem" :disabled="!canMoveUp" @click="choose('up')">Move up</button>
      <button v-if="!fermenter.retiredAt" type="button" role="menuitem" :disabled="!canMoveDown" @click="choose('down')">Move down</button>
      <button v-if="!fermenter.retiredAt" type="button" role="menuitem" @click="choose('retire')">Retire</button>
      <button v-else type="button" role="menuitem" @click="choose('restore')">Restore</button>
    </div>
  </div>
</template>

<style scoped>
.header {
  position: relative;
  min-width: 0;
  padding: 0.4rem 0.6rem;
  display: grid;
  gap: 0.15rem;
  align-content: center;
  height: 100%;
}
.top {
  min-width: 0;
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 0.25rem;
}
.name {
  min-width: 0;
  font-weight: 600;
  white-space: nowrap;
  overflow: hidden;
  text-overflow: ellipsis;
}
.meta {
  min-width: 0;
  overflow: hidden;
  white-space: nowrap;
  display: flex;
  gap: 0.4rem;
  color: var(--muted);
  font-size: 0.8rem;
  align-items: center;
}
.retired .name {
  color: var(--muted);
  font-style: italic;
}
.tag {
  font-size: 0.7rem;
  border: 1px solid var(--line-strong);
  border-radius: 0.3rem;
  padding: 0 0.3rem;
}
.menu-button {
  flex: none;
  padding: 0 0.4rem;
  border: none;
  background: transparent;
  min-height: 1.6rem;
}
.menu {
  position: absolute;
  top: 100%;
  left: 0.5rem;
  z-index: 30;
  display: grid;
  min-width: 9rem;
  background: var(--surface);
  border: 1px solid var(--line-strong);
  border-radius: 0.5rem;
  box-shadow: 0 6px 20px rgb(0 0 0 / 0.25);
  padding: 0.25rem;
}
.menu button {
  text-align: left;
  border: none;
  background: transparent;
}
@media (max-width: 40rem) {
  .menu-button {
    min-height: 44px;
    min-width: 44px;
  }
}
</style>
