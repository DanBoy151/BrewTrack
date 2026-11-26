import { defineStore } from 'pinia'
import { computed, ref } from 'vue'
import { createCommandSession, describeError } from '../../shared/commandSession'
import { addWeeks, mondayOf, type IsoDate } from '../../shared/isoWeek'
import { browserToday } from '../brews/calendarStore'
import {
  kegsApi, type FillFields, type FillStatus, type Keg, type KegFields, type KegFill, type KegGrid, type KegLoan, type LoanFields,
} from './kegsApi'

export const GRID_WEEKS = 8

/** The widths the keg grid can show: the default eight weeks, then a quarter, half a year and a year (as on the brew calendar). */
export const GRID_RANGES = [
  { weeks: GRID_WEEKS, label: '8 wks' },
  { weeks: 13, label: 'Quarter' },
  { weeks: 26, label: 'Half' },
  { weeks: 52, label: 'Year' },
] as const

/** The Monday a fresh grid starts on: one week before the current one, so this week is the second column and last week gives context. */
export function defaultGridStart(today: IsoDate = browserToday()): IsoDate {
  return addWeeks(mondayOf(today), -1)
}

/** The keg grid screen's state: the eight-week window, the kegs in it and every command that changes them. */
export const useKegStore = defineStore('kegs', () => {
  const from = ref<IsoDate>(defaultGridStart())
  const grid = ref<KegGrid | null>(null)
  const loading = ref(false)
  const loadError = ref<string | null>(null)
  const showRetired = ref(false)
  const weekCount = ref<number>(GRID_WEEKS)
  let requestNumber = 0

  async function load(): Promise<void> {
    const mine = ++requestNumber
    loading.value = true
    try {
      const result = await kegsApi.grid(from.value, weekCount.value, showRetired.value)
      if (mine !== requestNumber) return   // a newer request has been made since
      grid.value = result
      loadError.value = null
    } catch (error) {
      if (mine === requestNumber) loadError.value = describeError(error)
    } finally {
      if (mine === requestNumber) loading.value = false
    }
  }

  const session = createCommandSession(load)

  const rows = computed(() => grid.value?.rows ?? [])
  const weeks = computed(() => grid.value?.weeks ?? [])
  const currentWeek = computed(() => weeks.value.find((w) => w.isCurrent)?.weekStart ?? null)
  const overdueCount = computed(() => rows.value.filter((r) => r.loan?.overdue).length)

  function initialise(today: IsoDate = browserToday()): void {
    from.value = defaultGridStart(today)
  }

  /** Moves the window by whole weeks (the screen steps by four) and reloads. */
  async function shift(weeksToMove: number): Promise<void> {
    from.value = addWeeks(from.value, weeksToMove)
    await load()
  }

  async function goToToday(today: IsoDate = browserToday()): Promise<void> {
    from.value = defaultGridStart(today)
    await load()
  }

  async function setWeekCount(count: number): Promise<void> {
    weekCount.value = count
    await load()
  }

  async function setShowRetired(value: boolean): Promise<void> {
    showRetired.value = value
    await load()
  }

  // ---- Keg commands ---------------------------------------------------------------------------------------------

  const createKeg = (fields: KegFields) => session.run(() => kegsApi.createKeg(fields))
  const updateKeg = (keg: Keg, fields: KegFields) => session.run(() => kegsApi.updateKeg(keg.id, { ...fields, version: keg.version }))
  const retireKeg = (keg: Keg) => session.run(() => kegsApi.retireKeg(keg.id, keg.version))
  const restoreKeg = (keg: Keg) => session.run(() => kegsApi.restoreKeg(keg.id, keg.version))
  const reorderKegs = (ids: string[]) => session.run(() => kegsApi.reorderKegs(ids))

  // ---- Fill commands --------------------------------------------------------------------------------------------

  const createFill = (fields: FillFields, status: FillStatus = 'planned') => session.run(() => kegsApi.createFill({ ...fields, status }))

  const updateFill = (fill: KegFill, fields: FillFields, status: FillStatus, emptiedWeek: IsoDate | null = null) =>
    session.run(() => kegsApi.updateFill(fill.id, { ...fields, status, emptiedWeek, version: fill.version }))

  const emptyFill = (fill: KegFill, emptiedWeek: IsoDate | null = null) =>
    session.run(() => kegsApi.emptyFill(fill.id, fill.version, emptiedWeek))

  /** Removing a mistaken fill. No dialog: the toast offers Undo (UI Design, U3). */
  async function deleteFill(fill: KegFill) {
    const result = await session.run(() => kegsApi.deleteFill(fill.id, fill.version))
    if (result) session.pushToast({ kind: 'info', text: `Removed the fill of ${fill.beer}.`, undoCommandId: result.commandId })
    return result
  }

  // ---- Loan commands --------------------------------------------------------------------------------------------

  const loanKeg = (keg: Keg, fields: LoanFields) => session.run(() => kegsApi.loanKeg(keg.id, fields))
  const updateLoan = (loan: KegLoan, fields: LoanFields) => session.run(() => kegsApi.updateLoan(loan.id, { ...fields, version: loan.version }))
  const returnLoan = (loan: KegLoan, returnedOn: IsoDate | null = null) => session.run(() => kegsApi.returnLoan(loan.id, loan.version, returnedOn))

  return {
    from, grid, loading, loadError, showRetired, weekCount,
    rows, weeks, currentWeek, overdueCount,
    toasts: session.toasts, undoStack: session.undoStack, redoStack: session.redoStack, busy: session.busy,
    canUndo: session.canUndo, canRedo: session.canRedo,
    initialise, load, shift, goToToday, setShowRetired, setWeekCount,
    pushToast: session.pushToast, dismissToast: session.dismissToast, undo: session.undo, redo: session.redo,
    createKeg, updateKeg, retireKeg, restoreKeg, reorderKegs,
    createFill, updateFill, emptyFill, deleteFill,
    loanKeg, updateLoan, returnLoan,
  }
})
