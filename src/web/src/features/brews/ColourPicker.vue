<script setup lang="ts">
import { ref, watch } from 'vue'
import { useDismissable } from '../../shared/useDismissable'
import { PALETTE } from './palette'

/** A swatch that opens a popup with the palette as quick choices and a free hex input (UI Design, section 4.2). */
const props = defineProps<{ modelValue: string }>()
const emit = defineEmits<{ 'update:modelValue': [colour: string] }>()

const open = ref(false)
const root = ref<HTMLElement | null>(null)
const { onFocusOut } = useDismissable(root, open)
const hex = ref(props.modelValue)
const invalid = ref(false)

watch(() => props.modelValue, (value) => {
  hex.value = value
  invalid.value = false
})

function pick(colour: string) {
  emit('update:modelValue', colour.toUpperCase())
  open.value = false
}

function onHex(event: Event) {
  const value = (event.target as HTMLInputElement).value.trim()
  hex.value = value
  invalid.value = !/^#[0-9a-f]{6}$/i.test(value)
  if (!invalid.value) emit('update:modelValue', value.toUpperCase())
}
</script>

<template>
  <div ref="root" class="colour-picker" @focusout="onFocusOut">
    <button
      type="button"
      class="swatch-button"
      :aria-expanded="open"
      aria-haspopup="true"
      :aria-label="`Colour ${modelValue}`"
      @click="open = !open"
    >
      <span class="swatch" :style="{ background: modelValue }" />
      <span>{{ modelValue }}</span>
      <span aria-hidden="true">▾</span>
    </button>
    <div v-if="open" class="popup" role="dialog" aria-label="Choose a colour" @keydown.esc.stop="open = false">
      <div class="palette">
        <button
          v-for="colour in PALETTE"
          :key="colour"
          type="button"
          class="palette-swatch"
          :class="{ chosen: colour.toUpperCase() === modelValue.toUpperCase() }"
          :style="{ background: colour }"
          :aria-label="`Use ${colour}`"
          :aria-pressed="colour.toUpperCase() === modelValue.toUpperCase()"
          @click="pick(colour)"
        />
      </div>
      <label class="hex">
        Hex
        <input :value="hex" maxlength="7" spellcheck="false" :aria-invalid="invalid" @input="onHex" />
      </label>
      <p v-if="invalid" class="field-error">Use a colour like #3A86FF.</p>
    </div>
  </div>
</template>

<style scoped>
.colour-picker {
  position: relative;
}
.swatch-button {
  display: inline-flex;
  align-items: center;
  gap: 0.5rem;
}
.swatch {
  width: 1.1rem;
  height: 1.1rem;
  border-radius: 0.25rem;
  border: 1px solid var(--line-strong);
}
.popup {
  position: absolute;
  z-index: 20;
  top: calc(100% + 0.25rem);
  left: 0;
  background: var(--surface);
  border: 1px solid var(--line-strong);
  border-radius: 0.6rem;
  padding: 0.7rem;
  box-shadow: 0 6px 20px rgb(0 0 0 / 0.2);
  display: grid;
  gap: 0.6rem;
  width: 14rem;
}
.palette {
  display: grid;
  grid-template-columns: repeat(6, 1fr);
  gap: 0.4rem;
}
.palette-swatch {
  aspect-ratio: 1;
  padding: 0;
  border-radius: 0.35rem;
  min-width: 1.6rem;
  min-height: 1.6rem;
}
.palette-swatch.chosen {
  outline: 2px solid var(--accent);
  outline-offset: 2px;
}
.hex {
  display: grid;
  gap: 0.2rem;
  font-size: 0.85rem;
  color: var(--muted);
}
</style>
