import { defineStore } from 'pinia'
import { computed, ref } from 'vue'
import { createCommandSession, describeError } from '../../shared/commandSession'
import type { IsoDate } from '../../shared/isoWeek'
import { kegsApi, type KegFill } from '../kegs/kegsApi'
import {
  tapsApi, type BoardTap, type Lookup, type LookupKind, type QueueItem, type Tap, type TapBoard, type TapFields,
} from './tapsApi'

/** The kegs that could go on a tap: a fill that is not emptied. */
export interface AvailableFill {
  fill: KegFill
  kegName: string
  /** The tap it is on now, if any. */
  onTap: { id: string; name: string } | null
}

/** The tap board screen's state: what is on each tap, each tap's queue, and every command that changes them. */
export const useTapStore = defineStore('taps', () => {
  const board = ref<TapBoard | null>(null)
  const available = ref<AvailableFill[]>([])
  const loading = ref(false)
  const loadError = ref<string | null>(null)
  let requestNumber = 0

  async function load(): Promise<void> {
    const mine = ++requestNumber
    loading.value = true
    try {
      const [result, fills, kegs] = await Promise.all([tapsApi.board(), kegsApi.fills(), kegsApi.kegs(true)])
      if (mine !== requestNumber) return
      board.value = result
      const kegNames = new Map(kegs.map((k) => [k.id, k.name]))
      const onTap = new Map<string, { id: string; name: string }>()
      for (const location of result.locations) {
        for (const t of location.taps) if (t.current) onTap.set(t.current.kegFill.id, { id: t.tap.id, name: t.tap.name })
      }
      available.value = fills
        .filter((f) => f.status !== 'emptied')
        .map((fill) => ({ fill, kegName: kegNames.get(fill.kegId) ?? 'Keg', onTap: onTap.get(fill.id) ?? null }))
        // Filled kegs first, then planned ones, each by keg name.
        .sort((a, b) => Number(b.fill.status === 'filled') - Number(a.fill.status === 'filled') || a.kegName.localeCompare(b.kegName))
      loadError.value = null
    } catch (error) {
      if (mine === requestNumber) loadError.value = describeError(error)
    } finally {
      if (mine === requestNumber) loading.value = false
    }
  }

  const session = createCommandSession(load)

  /** Beer that is ready to pour (filled kegs), and beer still planned. Planned beer can only be queued, never put on a tap. */
  const ready = computed(() => available.value.filter((a) => a.fill.status === 'filled'))
  const planned = computed(() => available.value.filter((a) => a.fill.status !== 'filled'))

  const locations = computed(() => board.value?.locations ?? [])
  const allTaps = computed<BoardTap[]>(() => locations.value.flatMap((l) => l.taps))
  const tapCount = computed(() => allTaps.value.length)

  // ---- Putting kegs on taps -------------------------------------------------------------------------------------

  /**
   * Puts a keg on a tap. A tap that already has a keg is replaced and a keg that is on another tap is moved: the screen
   * asks the user first (UI Design, K9) and passes that choice here.
   */
  function assign(tapId: string, fillId: string, options: { moveFromTap?: boolean; replace?: boolean } = {}) {
    return session.run(() => tapsApi.assign(tapId, fillId, { replace: true, ...options }))
  }

  const clear = (tapId: string) => session.run(() => tapsApi.clear(tapId))

  // ---- Queue ----------------------------------------------------------------------------------------------------

  const addToQueue = (tapId: string, brewId: string, indicativeDate: IsoDate | null = null) =>
    session.run(() => tapsApi.addToQueue(tapId, { brewId, indicativeDate }))

  /** Queues a keg's beer for a tap, remembering which keg it is in. The fill must belong to a brew. */
  const queueFill = (tapId: string, fill: KegFill) =>
    session.run(() => tapsApi.addToQueue(tapId, { brewId: fill.brewId as string, kegFillId: fill.id }))

  const removeFromQueue = (item: QueueItem) => session.run(() => tapsApi.removeQueueItem(item.id, item.version))

  const updateQueueItem = (item: QueueItem, indicativeDate: IsoDate | null) =>
    session.run(() => tapsApi.updateQueueItem(item.id, { kegFillId: item.kegFillId ?? null, indicativeDate, notes: null, tapId: null, version: item.version }))

  /** Moves a queue item up or down one place. */
  function moveQueueItem(tap: BoardTap, itemId: string, direction: -1 | 1) {
    const ids = tap.queue.map((q) => q.id)
    const index = ids.indexOf(itemId)
    const target = index + direction
    if (index < 0 || target < 0 || target >= ids.length) return Promise.resolve(null)
    ;[ids[index], ids[target]] = [ids[target], ids[index]]
    return session.run(() => tapsApi.reorderQueue(tap.tap.id, ids))
  }

  // ---- Taps -----------------------------------------------------------------------------------------------------

  const createTap = (fields: TapFields) => session.run(() => tapsApi.createTap(fields))
  const updateTap = (tap: Tap, fields: TapFields) => session.run(() => tapsApi.updateTap(tap.id, { ...fields, version: tap.version }))
  const retireTap = (tap: { id: string; version: string }) => session.run(() => tapsApi.retireTap(tap.id, tap.version))
  const restoreTap = (tap: Tap) => session.run(() => tapsApi.restoreTap(tap.id, tap.version))
  const reorderTaps = (items: { id: string; locationId: string }[]) => session.run(() => tapsApi.reorderTaps(items))

  // ---- Locations and types --------------------------------------------------------------------------------------

  const createLookup = (kind: LookupKind, name: string, colour?: string | null) => session.run(() => tapsApi.createLookup(kind, name, colour))
  const renameLookup = (kind: LookupKind, row: Lookup, name: string, colour?: string | null) =>
    session.run(() => tapsApi.renameLookup(kind, row.id, name, row.version, colour))
  const retireLookup = (kind: LookupKind, row: Lookup) => session.run(() => tapsApi.retireLookup(kind, row.id, row.version))
  const restoreLookup = (kind: LookupKind, row: Lookup) => session.run(() => tapsApi.restoreLookup(kind, row.id, row.version))
  const reorderLookups = (kind: LookupKind, ids: string[]) => session.run(() => tapsApi.reorderLookups(kind, ids))

  return {
    board, available, ready, planned, loading, loadError,
    locations, allTaps, tapCount,
    toasts: session.toasts, undoStack: session.undoStack, redoStack: session.redoStack, busy: session.busy,
    canUndo: session.canUndo, canRedo: session.canRedo,
    load, pushToast: session.pushToast, dismissToast: session.dismissToast, undo: session.undo, redo: session.redo,
    assign, clear, addToQueue, queueFill, removeFromQueue, updateQueueItem, moveQueueItem,
    createTap, updateTap, retireTap, restoreTap, reorderTaps,
    createLookup, renameLookup, retireLookup, restoreLookup, reorderLookups,
  }
})
