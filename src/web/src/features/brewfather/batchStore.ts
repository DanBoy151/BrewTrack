import { defineStore } from 'pinia'
import { computed, ref } from 'vue'
import { createCommandSession, describeError } from '../../shared/commandSession'
import { brewfatherApi, type Batch, type BatchDetail, type Override, type OverrideTarget } from './brewfatherApi'

/** The Brewfather batches screen's state: the cached batches, the filters, the open batch and every command that changes overrides. */
export const useBatchStore = defineStore('batches', () => {
  const batches = ref<Batch[]>([])
  const loaded = ref(false)
  const loading = ref(false)
  const loadError = ref<string | null>(null)
  const status = ref('')
  const query = ref('')
  const linked = ref<'' | 'linked' | 'unlinked'>('')
  const showHidden = ref(false)
  const selected = ref<BatchDetail | null>(null)
  const selectedId = ref<string | null>(null)
  const drifted = ref<Override[]>([])
  let requestNumber = 0

  async function loadBatches(): Promise<void> {
    const mine = ++requestNumber
    loading.value = true
    try {
      const [rows, drift] = await Promise.all([
        brewfatherApi.batches({
          status: status.value || undefined,
          q: query.value.trim() || undefined,
          linked: linked.value === '' ? undefined : linked.value === 'linked',
          includeHidden: showHidden.value || undefined,
        }),
        brewfatherApi.overrides({ drifted: true }),
      ])
      if (mine !== requestNumber) return
      batches.value = rows
      drifted.value = drift
      loaded.value = true
      loadError.value = null
      if (selectedId.value) await openBatch(selectedId.value)
    } catch (error) {
      if (mine === requestNumber) loadError.value = describeError(error)
    } finally {
      if (mine === requestNumber) loading.value = false
    }
  }

  const session = createCommandSession(loadBatches)

  const driftCount = computed(() => drifted.value.length)
  const statuses = computed(() => ['Planning', 'Brewing', 'Fermenting', 'Conditioning', 'Completed', 'Archived'])

  async function openBatch(id: string): Promise<void> {
    selectedId.value = id
    try {
      selected.value = await brewfatherApi.batch(id)
    } catch (error) {
      selected.value = null
      selectedId.value = null
      session.pushToast({ kind: 'error', text: describeError(error) })
    }
  }

  function closeBatch(): void {
    selectedId.value = null
    selected.value = null
  }

  async function setFilters(next: { status?: string; query?: string; linked?: '' | 'linked' | 'unlinked'; showHidden?: boolean }): Promise<void> {
    if (next.status !== undefined) status.value = next.status
    if (next.query !== undefined) query.value = next.query
    if (next.linked !== undefined) linked.value = next.linked
    if (next.showHidden !== undefined) showHidden.value = next.showHidden
    await loadBatches()
  }

  const setOverride = (target: OverrideTarget, entityId: string, field: string, value: string) =>
    session.run(() => brewfatherApi.setOverride(target, entityId, field, value))

  /** "Keep mine": the user's value stays and Brewfather's new value becomes the baseline. */
  const keepOverride = (override: Override) => session.run(() => brewfatherApi.keepOverride(override.id, override.version))

  /** "Use Brewfather's": drops the override, so the field reads as Brewfather says. Also how an ordinary override is cleared. */
  const clearOverride = (override: Override) => session.run(() => brewfatherApi.clearOverride(override.id, override.version))

  /** Makes a brew from a batch, or finds the one already linked to it. */
  async function brewFromBatch(batch: Batch) {
    const result = await session.run(() => brewfatherApi.createBrewFromBatch(batch.id))
    if (result) session.pushToast({ kind: 'info', text: `${result.data.name} is on the brew list, not yet on the calendar.`, undoCommandId: result.commandId })
    return result
  }

  return {
    batches, loaded, loading, loadError, status, query, linked, showHidden, selected, selectedId, drifted, driftCount, statuses,
    toasts: session.toasts, undoStack: session.undoStack, redoStack: session.redoStack, busy: session.busy,
    canUndo: session.canUndo, canRedo: session.canRedo,
    loadBatches, openBatch, closeBatch, setFilters,
    pushToast: session.pushToast, dismissToast: session.dismissToast, undo: session.undo, redo: session.redo,
    setOverride, keepOverride, clearOverride, brewFromBatch,
  }
})
