import { defineStore } from 'pinia'
import { computed, ref } from 'vue'
import { createCommandSession, describeError } from '../../shared/commandSession'
import { ingredientsApi, type Category } from '../ingredients/ingredientsApi'
import { plannerApi, type PlanBrew, type PlanRow, type Requirements, type StockName } from './plannerApi'

export const SELECTION_KEY = 'brewtrack.planner.selection'

function savedSelection(): string[] {
  try {
    const value: unknown = JSON.parse(localStorage.getItem(SELECTION_KEY) ?? '[]')
    return Array.isArray(value) ? value.filter((x): x is string => typeof x === 'string') : []
  } catch {
    return []
  }
}

/** The order planner's state: the brews that can be chosen, which are ticked (remembered in this browser) and what they need. */
export const usePlannerStore = defineStore('planner', () => {
  const brews = ref<PlanBrew[]>([])
  const currentWeek = ref('')
  const leadWeeks = ref(0)
  const selected = ref<string[]>(savedSelection())
  const requirements = ref<Requirements | null>(null)
  const loaded = ref(false)
  const loadError = ref<string | null>(null)
  let requestNumber = 0

  const selectable = computed(() => brews.value.filter((b) => b.source !== null))
  /** The ticked brews that can still be planned: one that has since been brewed or deleted drops out. */
  const chosen = computed(() => selectable.value.filter((b) => selected.value.includes(b.id)))

  async function loadRequirements(mine: number): Promise<void> {
    const ids = chosen.value.map((b) => b.id)
    const result = ids.length === 0 ? null : await plannerApi.requirements(ids)
    if (mine !== requestNumber) return   // the choice has changed since
    requirements.value = result
    loadError.value = null
  }

  async function load(): Promise<void> {
    const mine = ++requestNumber
    try {
      const list = await plannerApi.brews()
      if (mine !== requestNumber) return
      brews.value = list.brews
      currentWeek.value = list.currentWeek
      leadWeeks.value = list.orderLeadWeeks
      await loadRequirements(mine)
      if (mine === requestNumber) loaded.value = true
    } catch (error) {
      if (mine === requestNumber) loadError.value = describeError(error)
    }
  }

  async function select(ids: string[]): Promise<void> {
    selected.value = ids
    localStorage.setItem(SELECTION_KEY, JSON.stringify(ids))
    const mine = ++requestNumber
    try {
      await loadRequirements(mine)
    } catch (error) {
      if (mine === requestNumber) loadError.value = describeError(error)
    }
  }

  const toggle = (id: string) =>
    select(selected.value.includes(id) ? selected.value.filter((x) => x !== id) : [...selected.value, id])

  /** Every scheduled brew starting within this many weeks of the current one. */
  function selectWeeks(weeks: number): Promise<void> {
    const end = new Date(`${currentWeek.value}T00:00:00Z`)
    end.setUTCDate(end.getUTCDate() + weeks * 7)
    const before = end.toISOString().slice(0, 10)
    return select(selectable.value.filter((b) => b.startWeek !== null && b.startWeek < before).map((b) => b.id))
  }

  const selectAll = () => select(selectable.value.map((b) => b.id))
  const selectNone = () => select([])

  const session = createCommandSession(load)

  const latestCommandId = computed(() => session.undoStack.value[session.undoStack.value.length - 1])

  /**
   * Says that an ingredient and a stock item are the same thing, using the ingredient dashboard's groups: whichever of the two is
   * already in a group, the other joins it. When neither is, the stock item gets a group first.
   */
  async function match(row: PlanRow, stock: StockName): Promise<void> {
    const category = row.category as Category
    if (row.groupId) {
      await session.run(() => ingredientsApi.assign(category, stock.name, row.groupId))
      return
    }
    let groupId = stock.groupId
    if (!groupId) {
      const created = await session.run(() => ingredientsApi.assign(category, stock.name, null))
      if (!created) return
      groupId = created.data.id
    }
    await session.run(() => ingredientsApi.assign(category, row.name, groupId))
  }

  return {
    brews, currentWeek, leadWeeks, selected, requirements, loaded, loadError, selectable, chosen, latestCommandId,
    toasts: session.toasts, busy: session.busy, canUndo: session.canUndo, canRedo: session.canRedo,
    dismissToast: session.dismissToast, undo: session.undo, redo: session.redo,
    load, toggle, selectWeeks, selectAll, selectNone, match,
  }
})
