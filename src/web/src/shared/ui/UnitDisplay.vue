<script setup lang="ts">
import { computed } from 'vue'
import { formatMeasure, measure, type MeasureKind } from '../units'
import { useUnits } from '../useUnits'

/** Shows a metric value in the user's unit system. Values from the API are always metric. */
const props = defineProps<{ kind: MeasureKind; value: number }>()

const { system } = useUnits()
const shown = computed(() => formatMeasure(measure(props.kind, props.value, system.value)))
const original = computed(() => formatMeasure(measure(props.kind, props.value, 'metric')))
</script>

<template>
  <span class="unit-display" :title="system === 'imperial' ? original : undefined">{{ shown }}</span>
</template>

<style scoped>
.unit-display {
  font-variant-numeric: tabular-nums;
}
</style>
