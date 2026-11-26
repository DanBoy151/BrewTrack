<script setup lang="ts">
import { computed } from 'vue'
import BrewBlock from './BrewBlock.vue'
import type { DragMode } from './dragController'
import { indexOfWeek, weekAtIndex, weekNumberLabel, type RangeKind, type WeekRange } from './grid'
import type { LaneLayout } from './lanes'
import type { Brew } from './brewsApi'

/**
 * Draws the brew blocks of one fermenter row, each in its sub-lane (UI Design, section 9.1), plus the ghost that
 * shows where a drag would land.
 */
const props = defineProps<{
  range: WeekRange
  kind: RangeKind
  fermenterName: string
  brews: Brew[]
  layout: LaneLayout
  selectedId: string | null
  /** The brew being dragged: its original stays faint until the drop. */
  draggingId?: string | null
  /** For each overlapping brew, what it overlaps, in words. */
  overlapNotes: Map<string, string>
  ghost: { start: number; duration: number; blocked: boolean; note: string | null; brew: Pick<Brew, 'id' | 'name' | 'style' | 'colour' | 'isDone'> | null; kind: 'drag' | 'new' } | null
}>()

const emit = defineEmits<{
  press: [brew: Brew, mode: DragMode, event: PointerEvent]
  open: [brew: Brew]
  key: [brew: Brew, event: KeyboardEvent]
  duplicate: [brew: Brew]
  unschedule: [brew: Brew]
  delete: [brew: Brew]
  viewBatch: [brew: Brew]
  viewRecipe: [brew: Brew]
}>()

function span(brew: Brew) {
  const start = indexOfWeek(props.range, brew.startWeek!)
  return { start, duration: brew.durationWeeks! }
}

function position(brew: Brew): string {
  const last = weekAtIndex(props.range, indexOfWeek(props.range, brew.startWeek!) + brew.durationWeeks! - 1)
  return `${props.fermenterName}, weeks ${weekNumberLabel(brew.startWeek!).slice(1)} to ${weekNumberLabel(last).slice(1)}`
}

const ghostBrew = computed(() => props.ghost?.brew ?? { id: 'new', name: 'New brew', style: null, colour: '#1E5C85', isDone: false })
</script>

<template>
  <div class="layer" data-testid="brew-layer">
    <BrewBlock
      v-for="brew in brews"
      :key="brew.id"
      :brew="brew"
      :start="span(brew).start"
      :duration="span(brew).duration"
      :week-count="range.weekCount"
      :lane="layout.lanes.get(brew.id) ?? 0"
      :kind="kind"
      :selected="selectedId === brew.id"
      :faded="draggingId === brew.id"
      :overlap-note="overlapNotes.get(brew.id) ?? null"
      :position="position(brew)"
      @press="(mode, e) => emit('press', brew, mode, e)"
      @open="emit('open', brew)"
      @key="(e) => emit('key', brew, e)"
      @duplicate="emit('duplicate', brew)"
      @unschedule="emit('unschedule', brew)"
      @delete="emit('delete', brew)"
      @view-batch="emit('viewBatch', brew)"
      @view-recipe="emit('viewRecipe', brew)"
    />
    <BrewBlock
      v-if="ghost"
      :brew="ghostBrew"
      :start="ghost.start"
      :duration="ghost.duration"
      :week-count="range.weekCount"
      :lane="0"
      :kind="kind"
      :ghost="ghost.kind"
      :blocked="ghost.blocked"
      :overlap-note="ghost.note"
      position=""
    />
  </div>
</template>

<style scoped>
.layer {
  position: absolute;
  inset: 0;
  pointer-events: none;
}
.layer :deep(.brew-block) {
  pointer-events: auto;
}
</style>
