import { defineStore } from 'pinia'
import { computed, ref } from 'vue'
import { createCommandSession, describeError } from '../../shared/commandSession'
import { brewfatherApi, type Override } from '../brewfather/brewfatherApi'
import {
  ingredientsApi, type Category, type Charts, type IngredientGroup, type IngredientReport, type NeedsGrouping, type UsageLine,
} from './ingredientsApi'

/** `null` is every year added together (the overall view). */
export type YearFilter = number | null

/** What an override of a batch changes in this report: the year (brew date) or the style. */
export interface BatchMarks {
  brewDate: Override | null
  styleName: Override | null
}

/** The ingredient dashboard's state: the report for a year or overall, the chart data, the groups and every command that changes them. */
export const useIngredientStore = defineStore('ingredients', () => {
  const report = ref<IngredientReport | null>(null)
  const charts = ref<Charts | null>(null)
  const needsGrouping = ref<NeedsGrouping[]>([])
  const groups = ref<IngredientGroup[]>([])
  const overrides = ref<Override[]>([])
  const year = ref<YearFilter>(null)
  const category = ref<Category>('malt')
  const loaded = ref(false)
  const loadError = ref<string | null>(null)

  /** The row whose batch lines are open, and those lines. */
  const openRef = ref<string | null>(null)
  const lines = ref<UsageLine[]>([])
  const linesLoading = ref(false)
  let requestNumber = 0

  async function load(): Promise<void> {
    const mine = ++requestNumber
    try {
      const [rep, chart, needs, grp, ovr] = await Promise.all([
        ingredientsApi.report(year.value),
        ingredientsApi.charts(year.value),
        ingredientsApi.needsGrouping(),
        ingredientsApi.groups(),
        brewfatherApi.overrides({ entityType: 'bf_batch' }),
      ])
      if (mine !== requestNumber) return   // a newer request has been made since
      report.value = rep
      charts.value = chart
      needsGrouping.value = needs
      groups.value = grp
      overrides.value = ovr
      loadError.value = null
      loaded.value = true
      if (openRef.value) await loadLines()
    } catch (error) {
      if (mine === requestNumber) loadError.value = describeError(error)
    }
  }

  const session = createCommandSession(load)

  const years = computed(() => report.value?.years ?? [])
  const rows = computed(() => report.value?.categories[category.value] ?? [])
  const needsInCategory = computed(() => needsGrouping.value.filter((n) => n.category === category.value))
  const groupsInCategory = computed(() => groups.value.filter((g) => g.category === category.value))
  const hasBatches = computed(() => (report.value?.batches ?? 0) > 0)
  const driftCount = computed(() => overrides.value.filter((o) => o.driftValue != null && (o.field === 'brewDate' || o.field === 'styleName')).length)

  /** The overrides on a batch that change where it lands in this report. */
  function marksOf(batchId: string): BatchMarks {
    const mine = overrides.value.filter((o) => o.entityId === batchId)
    return { brewDate: mine.find((o) => o.field === 'brewDate') ?? null, styleName: mine.find((o) => o.field === 'styleName') ?? null }
  }

  async function setYear(value: YearFilter): Promise<void> {
    year.value = value
    await load()
  }

  function setCategory(value: Category): void {
    category.value = value
    openRef.value = null
    lines.value = []
  }

  async function loadLines(): Promise<void> {
    if (!openRef.value) return
    linesLoading.value = true
    try {
      lines.value = await ingredientsApi.lines(category.value, openRef.value, year.value)
    } catch (error) {
      lines.value = []
      session.pushToast({ kind: 'error', text: describeError(error) })
    } finally {
      linesLoading.value = false
    }
  }

  /** Opens (or closes, when it is already open) the batch lines behind one row, so a total can be traced to its source. */
  async function toggleLines(ref: string): Promise<void> {
    if (openRef.value === ref) {
      openRef.value = null
      lines.value = []
      return
    }
    openRef.value = ref
    await loadLines()
  }

  // ---- Commands ---------------------------------------------------------------------------------------------------

  const createGroup = (cat: Category, name: string) => session.run(() => ingredientsApi.createGroup(cat, name))
  const renameGroup = (g: IngredientGroup, name: string) => session.run(() => ingredientsApi.renameGroup(g.id, name, g.version))
  const deleteGroup = (g: IngredientGroup) => session.run(() => ingredientsApi.deleteGroup(g.id, g.version))
  const mergeGroups = (source: IngredientGroup, target: IngredientGroup) => session.run(() => ingredientsApi.mergeGroups(source.id, target.id))
  const assign = (cat: Category, name: string, groupId: string | null) => session.run(() => ingredientsApi.assign(cat, name, groupId))
  const unassign = (aliasId: string) => session.run(() => ingredientsApi.unassign(aliasId))

  /** Rebuilds the usage from the stored snapshots (after a rule change). It is not a change to undo. */
  async function rederive(): Promise<void> {
    try {
      const result = await ingredientsApi.rederive()
      session.pushToast({ kind: 'info', text: `Rebuilt ${result.lines} ingredient lines from ${result.batches} batches.` })
      await load()
    } catch (error) {
      session.pushToast({ kind: 'error', text: describeError(error) })
    }
  }

  return {
    report, charts, needsGrouping, groups, overrides, year, category, loaded, loadError, years, rows, needsInCategory, groupsInCategory,
    hasBatches, driftCount, openRef, lines, linesLoading,
    toasts: session.toasts, undoStack: session.undoStack, redoStack: session.redoStack, busy: session.busy,
    canUndo: session.canUndo, canRedo: session.canRedo,
    pushToast: session.pushToast, dismissToast: session.dismissToast, undo: session.undo, redo: session.redo,
    load, marksOf, setYear, setCategory, toggleLines, loadLines,
    createGroup, renameGroup, deleteGroup, mergeGroups, assign, unassign, rederive,
  }
})
