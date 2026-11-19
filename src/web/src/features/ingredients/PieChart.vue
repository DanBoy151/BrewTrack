<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, ref, watch } from 'vue'
import { mountPie, type ChartHandle } from './chartRenderer'
import { pieOption, sliceText, type Slice } from './ingredientsFormat'

/**
 * One pie chart with a legend that says the same thing in words, so the chart is never the only way to read the numbers. The legend
 * shows every wedge with its amount and share, in the wedge's colour. If the chart cannot be drawn, the legend is still there.
 */
const props = defineProps<{ title: string; slices: Slice[]; format: (value: number) => string }>()

const element = ref<HTMLElement | null>(null)
const failed = ref(false)
let handle: ChartHandle | null = null

function theme() {
  const style = getComputedStyle(document.documentElement)
  return { text: style.getPropertyValue('--text').trim() || '#131a24', surface: style.getPropertyValue('--surface').trim() || '#ffffff' }
}

const option = computed(() => pieOption(props.slices, props.format, theme()))
const legend = computed(() =>
  props.slices.map((slice, i) => ({
    key: `${slice.name}-${i}`,
    text: sliceText(slice, props.format),
    colour: option.value.series[0].data[i].itemStyle.color,
  })),
)

onMounted(async () => {
  if (!element.value || props.slices.length === 0) return
  try {
    handle = await mountPie(element.value, option.value)
  } catch {
    failed.value = true   // no canvas (a very old browser, or a test): the legend carries it
  }
})

watch(option, async (next) => {
  if (handle) handle.update(next)
  else if (element.value && props.slices.length > 0 && !failed.value) {
    try {
      handle = await mountPie(element.value, next)
    } catch {
      failed.value = true
    }
  }
})

onBeforeUnmount(() => handle?.dispose())
</script>

<template>
  <figure class="pie" :aria-label="title">
    <figcaption>{{ title }}</figcaption>
    <p v-if="slices.length === 0" class="muted empty">Nothing to chart yet.</p>
    <template v-else>
      <div v-show="!failed" ref="element" class="canvas" aria-hidden="true" />
      <ul class="legend">
        <li v-for="item in legend" :key="item.key">
          <span class="swatch" :style="{ background: item.colour }" aria-hidden="true" />
          <span>{{ item.text }}</span>
        </li>
      </ul>
    </template>
  </figure>
</template>

<style scoped>
.pie {
  margin: 0;
  display: grid;
  gap: 0.5rem;
}
figcaption {
  font-weight: 600;
}
.canvas {
  width: 100%;
  height: 16rem;
}
.legend {
  list-style: none;
  margin: 0;
  padding: 0;
  display: grid;
  gap: 0.2rem;
  font-size: 0.9rem;
}
.legend li {
  display: flex;
  align-items: center;
  gap: 0.5rem;
}
.swatch {
  width: 0.75rem;
  height: 0.75rem;
  border-radius: 0.2rem;
  flex: none;
}
.empty {
  margin: 0;
}
</style>
