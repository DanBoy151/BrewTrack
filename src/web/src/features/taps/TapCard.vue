<script setup lang="ts">
import { computed, ref } from 'vue'
import FloatingMenu from '../../shared/ui/FloatingMenu.vue'
import KegGlass from '../../shared/ui/KegGlass.vue'
import StatusChip from '../../shared/ui/StatusChip.vue'
import UnitDisplay from '../../shared/ui/UnitDisplay.vue'
import { useUnits } from '../../shared/useUnits'
import type { Brew } from '../brews/brewsApi'
import type { BoardTap } from './tapsApi'

/**
 * One tap on the board: what is pouring, what is queued next, and the actions for both (UI Design, keg and tap screens).
 * Every action here works without dragging: "Put keg on…" is the tap-based alternative to dragging a keg onto the card.
 */
const props = defineProps<{
  tap: BoardTap
  brews: Brew[]
  /** The name of the keg being dragged over this card, to say what a drop would do. */
  dropHint?: string | null
  /** The tap this card is highlighted as the target of a drag. */
  dropActive?: boolean
  /** Which part of the card a drag is over: putting the keg on the tap, or queueing it. */
  dropZone?: 'pour' | 'queue' | null
  /** The colour of the tap's location, which tints the card so a glance says where the tap is. */
  colour?: string | null
}>()
const emit = defineEmits<{
  put: []
  clear: []
  history: []
  addToQueue: [brewId: string, indicativeDate: string | null]
  removeFromQueue: [itemId: string]
  moveInQueue: [itemId: string, direction: -1 | 1]
}>()

const BREW_STATE_TEXT: Record<string, string> = {
  planned: 'Planned',
  fermenting: 'Fermenting',
  ready: 'Ready',
  unscheduled: 'Not scheduled',
}

const { format } = useUnits()

const menuOpen = ref(false)
const moreButton = ref<HTMLElement | null>(null)

function choose(action: 'clear' | 'history') {
  menuOpen.value = false
  if (action === 'clear') emit('clear')
  else emit('history')
}

const adding = ref(false)
const brewId = ref('')
const date = ref('')

const current = computed(() => props.tap.current ?? null)

/** "18 Nov", the day the keg went on. */
function since(at: string): string {
  return new Date(at).toLocaleDateString('en-GB', { day: 'numeric', month: 'short' }).replace(',', '')
}
const queue = computed(() => props.tap.queue)

function add() {
  if (!brewId.value) return
  emit('addToQueue', brewId.value, date.value || null)
  brewId.value = ''
  date.value = ''
  adding.value = false
}
</script>

<template>
  <article
    class="tap"
    :class="{ drop: dropActive, retired: !!tap.tap.retiredAt, tinted: !!colour }"
    :style="colour ? { '--location-colour': colour } : undefined"
    :data-tap-drop="tap.tap.id"
    :aria-label="tap.tap.name"
  >
    <header>
      <h3>{{ tap.tap.name }}</h3>
      <span class="type muted">{{ tap.tap.typeName }}</span>
      <StatusChip v-if="!current" class="state-chip">Empty</StatusChip>
    </header>

    <div class="zone" :class="{ over: dropActive && dropZone === 'pour' }" data-tap-zone="pour">
      <div v-if="current" class="pouring">
        <!-- A glass once a scale says how much is left; until then the beer's colour. -->
        <KegGlass
          v-if="current.volumeRemainingL !== null"
          :label="`${format('volume', current.volumeRemainingL)} of ${format('volume', current.kegFill.volumeL)} left`"
          :remaining="current.volumeRemainingL"
          :capacity="current.kegFill.volumeL"
          :colour="current.beer.colour"
        />
        <span v-else class="swatch" :style="{ background: current.beer.colour ?? 'var(--line-strong)' }" aria-hidden="true" />
        <div class="beer">
          <strong>{{ current.beer.name }}</strong>
          <span v-if="current.beer.style" class="muted">{{ current.beer.style }}</span>
          <span v-if="current.volumeRemainingL !== null" class="left">{{ format('volume', current.volumeRemainingL) }} left</span>
          <span class="muted small">{{ current.kegFill.kegName }} · <UnitDisplay kind="volume" :value="current.kegFill.volumeL" /> · since {{ since(current.since) }}</span>
        </div>
      </div>
      <p v-else class="nothing muted">Nothing on tap.</p>

      <p v-if="dropActive && dropHint" class="hint" role="status">{{ dropHint }}</p>

      <div class="actions">
        <button type="button" class="put" :class="{ primary: !current }" @click="emit('put')">Put keg on…</button>
        <button
          ref="moreButton"
          type="button"
          class="more"
          :aria-label="`More actions for ${tap.tap.name}`"
          aria-haspopup="true"
          :aria-expanded="menuOpen"
          @click="menuOpen = !menuOpen"
        >
          ⋯
        </button>
        <FloatingMenu :open="menuOpen" :anchor="moreButton" :label="`Actions for ${tap.tap.name}`" @close="menuOpen = false">
          <button v-if="current" type="button" role="menuitem" @click="choose('clear')">Take off</button>
          <button type="button" role="menuitem" @click="choose('history')">History</button>
        </FloatingMenu>
      </div>
    </div>

    <section class="queue" :class="{ over: dropActive && dropZone === 'queue' }" aria-label="Queue" data-tap-zone="queue">
      <h4>Next</h4>
      <ol v-if="queue.length" class="items">
        <li v-for="(item, i) in queue" :key="item.id">
          <span class="swatch small" :style="{ background: item.colour ?? 'var(--line-strong)' }" aria-hidden="true" />
          <span class="name">{{ item.beerName }}</span>
          <span class="state" :class="item.brewState">{{ BREW_STATE_TEXT[item.brewState] ?? item.brewState }}</span>
          <span v-if="item.indicativeDate" class="muted when">{{ item.indicativeDate }}</span>
          <span class="order">
            <button type="button" :aria-label="`Move ${item.beerName} up`" :disabled="i === 0" @click="emit('moveInQueue', item.id, -1)">▲</button>
            <button type="button" :aria-label="`Move ${item.beerName} down`" :disabled="i === queue.length - 1" @click="emit('moveInQueue', item.id, 1)">▼</button>
            <button type="button" :aria-label="`Remove ${item.beerName} from the queue`" @click="emit('removeFromQueue', item.id)">✕</button>
          </span>
        </li>
      </ol>
      <p v-else class="muted">Nothing queued.</p>

      <form v-if="adding" class="add" @submit.prevent="add">
        <label>
          Beer
          <select v-model="brewId" :aria-label="`Beer to queue on ${tap.tap.name}`">
            <option value="" disabled>Choose a brew…</option>
            <option v-for="b in brews" :key="b.id" :value="b.id">{{ b.name }}</option>
          </select>
        </label>
        <label>
          <span>Around <span class="muted">(optional)</span></span>
          <input v-model="date" type="date" />
        </label>
        <div class="row">
          <button type="button" @click="adding = false">Cancel</button>
          <button type="submit" class="primary" :disabled="!brewId">Queue it</button>
        </div>
      </form>
      <button v-else type="button" class="quiet" @click="adding = true">＋ Queue a beer</button>
    </section>
  </article>
</template>

<style scoped>
.tap {
  display: grid;
  gap: 0.55rem;
  align-content: start;
  padding: 0.8rem 0.9rem;
  border: 1px solid var(--line);
  border-radius: var(--radius-card);
  background: var(--surface);
}
.tap.tinted {
  background: color-mix(in srgb, var(--location-colour) 16%, var(--surface));
  border-color: color-mix(in srgb, var(--location-colour) 55%, var(--line));
}
/* On a tinted card the buttons are a lighter version of the card colour, with a small shadow so they read as buttons. */
.tap.tinted button:not(.primary) {
  background: color-mix(in srgb, var(--location-colour) 5%, var(--surface));
  border-color: color-mix(in srgb, var(--location-colour) 45%, var(--line-strong));
  box-shadow: 0 1px 2px rgb(0 0 0 / 0.28), inset 0 1px 0 rgb(255 255 255 / 0.4);
}
.tap.tinted button:not(.primary):hover:not(:disabled) {
  background: color-mix(in srgb, var(--location-colour) 12%, var(--surface));
}
.tap.tinted button:not(.primary):active:not(:disabled) {
  box-shadow: inset 0 1px 2px rgb(0 0 0 / 0.3);
}
.zone {
  display: grid;
  gap: 0.55rem;
  border-radius: 0.6rem;
}
.zone.over,
.queue.over {
  outline: 2px dashed var(--accent);
  outline-offset: 2px;
  background: var(--accent-soft);
}
.tap.drop {
  border-color: var(--accent);
  box-shadow: 0 0 0 3px var(--accent-soft);
}
.tap.retired {
  background: var(--surface-2);
}
header {
  display: flex;
  align-items: baseline;
  gap: 0.5rem;
}
h3,
h4,
p {
  margin: 0;
}
h4 {
  font-size: 0.9rem;
  color: var(--muted);
}
.pouring {
  display: flex;
  gap: 0.75rem;
  --glass-width: 2.75rem;
  --glass-height: 5.5rem;
}
.swatch {
  flex: none;
  align-self: stretch;
  width: 0.6rem;
  border-radius: 0.3rem;
}
.swatch.small {
  align-self: center;
  width: 0.8rem;
  height: 0.8rem;
  border: 1px solid var(--line-strong);
  border-radius: 50%;
}
.beer {
  display: grid;
  align-content: start;
  gap: 0.05rem;
  min-width: 0;
}
.beer strong {
  font-family: var(--font-heading);
  font-size: 1.15rem;
  line-height: 1.25;
  overflow-wrap: anywhere;
}
.small {
  font-size: 0.85rem;
}
.left {
  font-weight: 600;
}
.hint {
  color: var(--accent);
  font-weight: 600;
}
.actions {
  display: flex;
  gap: 0.4rem;
}
.put {
  flex: 1;
}
.more {
  min-width: 2.75rem;
}
.state-chip {
  margin-left: auto;
}
.quiet {
  background: transparent;
}
.queue {
  display: grid;
  gap: 0.4rem;
  border-top: 1px solid var(--line);
  padding-top: 0.5rem;
  justify-items: start;
}
.items {
  list-style: none;
  margin: 0;
  padding: 0;
  display: grid;
  gap: 0.3rem;
  width: 100%;
}
.items li {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: 0.25rem 0.45rem;
  padding: 0.2rem 0.4rem;
  border: 1px solid var(--line);
  border-radius: 0.5rem;
}
.name {
  flex: 1 1 7rem;
  font-weight: 600;
}
.state {
  font-size: 0.78rem;
  padding: 0 0.4rem;
  border-radius: 999px;
  border: 1px solid var(--line-strong);
}
.state.ready {
  border-color: var(--accent);
  color: var(--accent);
}
.when {
  font-size: 0.85rem;
}
.order {
  display: flex;
  gap: 0.15rem;
}
.order button {
  padding: 0 0.35rem;
  min-height: 1.5rem;
}
.add {
  display: grid;
  gap: 0.5rem;
  width: 100%;
}
.add label {
  display: grid;
  gap: 0.2rem;
}
.row {
  display: flex;
  gap: 0.5rem;
  justify-content: flex-end;
}
@media (max-width: 40rem) {
  button,
  select,
  input {
    min-height: 44px;
  }
  .order button {
    min-width: 44px;
  }
}
</style>
