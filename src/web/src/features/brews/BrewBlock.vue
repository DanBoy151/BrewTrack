<script setup lang="ts">
import { computed, ref } from 'vue'
import FloatingMenu from '../../shared/ui/FloatingMenu.vue'
import { textColourFor } from './contrast'
import { blockLabelParts, type RangeKind } from './grid'
import type { DragMode } from './dragController'

/**
 * One brew on the calendar (UI Design, section 4): a body to drag, edge handles to resize, a label that fits the
 * width, and a menu. It reports what the user did; the page decides what that means.
 */
export interface BlockBrew {
  id: string
  name: string
  style: string | null
  colour: string
  isDone: boolean
  /** The Brewfather batch and recipe this brew is linked to, and the batch's status, which the block shows. */
  bfBatchId?: string | null
  bfRecipeId?: string | null
  bfBatchStatus?: string | null
}

const props = defineProps<{
  brew: BlockBrew
  /** First week index (can be negative) and length in weeks. */
  start: number
  duration: number
  weekCount: number
  lane: number
  kind: RangeKind
  selected?: boolean
  /** Plain-language note when this brew overlaps another, for example "Overlaps Saison in Bucket A (W47–W48)". */
  overlapNote?: string | null
  /** A faint stand-in while dragging, or the live preview of the editor. */
  ghost?: 'drag' | 'new' | null
  /** The ghost would break a rule (it is over a retired fermenter). */
  blocked?: boolean
  /** The original block stays faint in place while it is being dragged (UI Design, section 5.2). */
  faded?: boolean
  /** One line for screen readers: where the brew is. */
  position: string
}>()

const emit = defineEmits<{
  press: [mode: DragMode, event: PointerEvent]
  open: []
  key: [event: KeyboardEvent]
  duplicate: []
  unschedule: []
  delete: []
  viewBatch: []
  viewRecipe: []
}>()

const LANE_HEIGHT_REM = 2.75
const menuOpen = ref(false)
const menuButton = ref<HTMLElement | null>(null)

const clippedLeft = computed(() => props.start < 0)
const clippedRight = computed(() => props.start + props.duration > props.weekCount)
const visibleStart = computed(() => Math.max(props.start, 0))
const visibleEnd = computed(() => Math.min(props.start + props.duration, props.weekCount))

const style = computed(() => ({
  left: `${(visibleStart.value / props.weekCount) * 100}%`,
  width: `${((visibleEnd.value - visibleStart.value) / props.weekCount) * 100}%`,
  top: `${props.lane * LANE_HEIGHT_REM + 0.25}rem`,
  height: `${LANE_HEIGHT_REM - 0.25}rem`,
  background: props.brew.colour,
  color: textColourFor(props.brew.colour),
}))

const parts = computed(() => blockLabelParts(props.kind))
const narrow = computed(() => visibleEnd.value - visibleStart.value < 1)
const short = computed(() => visibleEnd.value - visibleStart.value <= 2)
const durationLabel = computed(() => `${props.duration} wk${props.duration === 1 ? '' : 's'}`)

const label = computed(() => {
  const bits = [props.brew.name, props.position]
  if (props.brew.isDone) bits.push('done')
  if (props.brew.bfBatchStatus) bits.push(`Brewfather: ${props.brew.bfBatchStatus}`)
  if (props.overlapNote) bits.push(`Warning: ${props.overlapNote}`)
  return bits.join(', ')
})

function onBodyPress(event: PointerEvent) {
  if (props.ghost) return
  if (event.button !== 0 && event.pointerType === 'mouse') return
  emit('press', 'move', event)
}

function onHandlePress(mode: DragMode, event: PointerEvent) {
  if (event.button !== 0 && event.pointerType === 'mouse') return
  emit('press', mode, event)
}

function choose(action: 'open' | 'duplicate' | 'unschedule' | 'delete' | 'viewBatch' | 'viewRecipe') {
  menuOpen.value = false
  if (action === 'open') emit('open')
  else if (action === 'viewBatch') emit('viewBatch')
  else if (action === 'viewRecipe') emit('viewRecipe')
  else if (action === 'duplicate') emit('duplicate')
  else if (action === 'unschedule') emit('unschedule')
  else emit('delete')
}
</script>

<template>
  <div
    class="brew-block"
    :class="{
      selected,
      faded,
      done: brew.isDone,
      short,
      overlap: !!overlapNote,
      ghost: !!ghost,
      'ghost-new': ghost === 'new',
      blocked,
      'clipped-left': clippedLeft,
      'clipped-right': clippedRight,
    }"
    :style="style"
    :role="ghost ? 'presentation' : 'gridcell'"
    :tabindex="ghost ? undefined : 0"
    :aria-label="ghost ? undefined : label"
    :aria-selected="ghost ? undefined : !!selected"
    :aria-hidden="ghost ? true : undefined"
    :title="overlapNote ?? brew.name"
    :data-brew-id="ghost ? undefined : brew.id"
    @pointerdown.stop="onBodyPress"
    @keydown="emit('key', $event)"
    @dblclick.stop="emit('open')"
  >
    <span
      v-if="!ghost"
      class="handle left"
      aria-hidden="true"
      data-handle="start"
      @pointerdown.stop="onHandlePress('resize-start', $event)"
    />
    <span class="body">
      <span v-if="overlapNote" class="warn-icon" aria-hidden="true">⚠</span>
      <span v-if="!narrow" class="text">
        <span class="name">{{ brew.name }}</span>
        <span v-if="parts.style || parts.duration || brew.bfBatchStatus" class="sub">
          <template v-if="parts.style && brew.style">{{ brew.style }}</template>
          <template v-if="parts.duration"> {{ durationLabel }}</template>
          <template v-if="brew.bfBatchStatus"> <span class="bf-status" data-testid="bf-status">{{ brew.bfBatchStatus }}</span></template>
        </span>
      </span>
    </span>
    <button
      v-if="!ghost && !narrow"
      ref="menuButton"
      type="button"
      class="menu-button"
      aria-label="Brew actions"
      aria-haspopup="true"
      :aria-expanded="menuOpen"
      @pointerdown.stop
      @click.stop="menuOpen = !menuOpen"
    >
      ⋮
    </button>
    <span
      v-if="!ghost"
      class="handle right"
      aria-hidden="true"
      data-handle="end"
      @pointerdown.stop="onHandlePress('resize-end', $event)"
    />
    <FloatingMenu v-if="!ghost" :open="menuOpen" :anchor="menuButton" :label="`Actions for ${brew.name}`" @close="menuOpen = false">
      <button type="button" role="menuitem" @click.stop="choose('open')">Edit</button>
      <button v-if="brew.bfBatchId" type="button" role="menuitem" @click.stop="choose('viewBatch')">View batch</button>
      <button v-if="brew.bfRecipeId" type="button" role="menuitem" @click.stop="choose('viewRecipe')">View recipe</button>
      <button type="button" role="menuitem" @click.stop="choose('duplicate')">Duplicate</button>
      <button type="button" role="menuitem" @click.stop="choose('unschedule')">Move to unscheduled</button>
      <button type="button" role="menuitem" class="danger" @click.stop="choose('delete')">Delete</button>
    </FloatingMenu>
  </div>
</template>

<style scoped>
.brew-block {
  position: absolute;
  display: flex;
  align-items: center;
  border-radius: 0.45rem;
  /* A thin outline keeps blocks visible against the background in dark mode (UI Design, section 12). */
  outline: 1px solid color-mix(in srgb, currentColor 35%, transparent);
  outline-offset: -1px;
  cursor: grab;
  user-select: none;
  /* Quick swipes must scroll the calendar: only a held touch becomes a drag (UI Design, section 7.1). */
  touch-action: pan-x pan-y;
  overflow: visible;
  min-width: 0;
}
.brew-block.selected {
  outline: 2px solid var(--accent);
  outline-offset: 1px;
}
.brew-block.faded {
  opacity: 0.3;
}
.brew-block.done {
  filter: saturate(0.55);
  opacity: 0.85;
}
.brew-block.overlap {
  /* Never colour alone: amber dashed outline, a warning icon and text in the tooltip and label. */
  outline: 2px dashed var(--warn-line);
  outline-offset: 1px;
}
.brew-block.ghost {
  opacity: 0.55;
  pointer-events: none;
  z-index: 6;
}
.brew-block.ghost-new {
  background: var(--accent-soft) !important;
  color: var(--accent) !important;
  outline: 2px dashed var(--accent);
}
.brew-block.blocked {
  outline: 2px solid var(--danger);
  cursor: not-allowed;
}
.brew-block:active:not(.ghost) {
  cursor: grabbing;
}
.body {
  display: flex;
  align-items: center;
  gap: 0.3rem;
  flex: 1;
  min-width: 0;
  padding: 0 0.5rem;
  overflow: hidden;
}
.warn-icon {
  flex: none;
}
.text {
  display: grid;
  line-height: 1.15;
  min-width: 0;
}
.name {
  font-weight: 600;
  font-size: 0.85rem;
  white-space: nowrap;
  overflow: hidden;
  text-overflow: ellipsis;
}
.bf-status {
  font-weight: 600;
  padding: 0 0.3rem;
  border-radius: 999px;
  border: 1px solid color-mix(in srgb, currentColor 50%, transparent);
}
.sub {
  font-size: 0.7rem;
  opacity: 0.85;
  white-space: nowrap;
  overflow: hidden;
  text-overflow: ellipsis;
}
.menu-button {
  flex: none;
  /* Keeps clear of the resize handle on the right edge, which would otherwise take clicks meant for the button. */
  margin-right: 0.5rem;
  padding: 0 0.35rem;
  background: transparent;
  border: none;
  color: inherit;
  min-height: 1.6rem;
}
.menu-button:hover:not(:disabled) {
  background: color-mix(in srgb, currentColor 18%, transparent);
}
.handle {
  position: absolute;
  top: 0;
  bottom: 0;
  width: 0.6rem;
  cursor: ew-resize;
  touch-action: none;
}
.handle.left {
  left: -0.15rem;
  border-radius: 0.45rem 0 0 0.45rem;
}
.handle.right {
  right: -0.15rem;
  border-radius: 0 0.45rem 0.45rem 0;
}
.handle:hover {
  background: color-mix(in srgb, currentColor 25%, transparent);
}
/* A bigger target on touch screens (at least 44 px, UI Design, section 7.1). */
@media (pointer: coarse) {
  /* The resize handles reach well inside the block, so the menu button gets its own room and sits above them. */
  .menu-button {
    position: relative;
    z-index: 2;
    margin-right: 1.5rem;
    min-width: 2.5rem;
    min-height: 2.5rem;
    font-size: 1.2rem;
  }
  /* On a short block that room would put the button under a tap on the middle, which is meant to select the brew. */
  .short .menu-button {
    min-width: 2rem;
    margin-right: 0.25rem;
  }
  .handle {
    width: 2.75rem;
  }
  .handle.left {
    left: -1.4rem;
  }
  .handle.right {
    right: -1.4rem;
  }
}
.clipped-left {
  border-top-left-radius: 0;
  border-bottom-left-radius: 0;
}
.clipped-right {
  border-top-right-radius: 0;
  border-bottom-right-radius: 0;
}
@media (prefers-reduced-motion: reduce) {
  .brew-block {
    transition: none;
  }
}
</style>
