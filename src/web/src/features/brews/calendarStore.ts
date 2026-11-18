import { defineStore } from 'pinia'
import { computed, ref } from 'vue'
import { ApiError, NetworkError } from '../../shared/api/errors'
import { addWeeks, type IsoDate } from '../../shared/isoWeek'
import { useSettingsStore } from '../settings/settingsStore'
import { brewsApi, type ApiWarning, type Brew, type BrewFields, type Calendar, type Envelope, type Fermenter, type FermenterFields } from './brewsApi'
import { isRangeKind, rangeFor, shiftAnchor, type RangeKind } from './grid'

const RANGE_KEY = 'brewtrack.calendar.range'

export interface Toast {
  id: number
  kind: 'info' | 'warn' | 'error'
  text: string
  /** When set, the toast offers an Undo for this command. */
  undoCommandId?: string
  /** A "Reload" button, for an edit conflict. */
  reload?: boolean
}

function readStoredRange(): RangeKind | null {
  try {
    const value = localStorage.getItem(RANGE_KEY)
    return isRangeKind(value) ? value : null
  } catch {
    return null   // private window or blocked storage: the setting is used instead
  }
}

function storeRange(kind: RangeKind): void {
  try {
    localStorage.setItem(RANGE_KEY, kind)
  } catch {
    // Not remembering the range is harmless.
  }
}

/** Today in the browser's own time zone, as a date. The server's calendar says which week is current (it uses the configured zone). */
export function browserToday(now: Date = new Date()): IsoDate {
  const y = now.getFullYear()
  const m = String(now.getMonth() + 1).padStart(2, '0')
  const d = String(now.getDate()).padStart(2, '0')
  return `${y}-${m}-${d}`
}

export const useCalendarStore = defineStore('calendar', () => {
  const settings = useSettingsStore()

  const kind = ref<RangeKind>('12w')
  const anchor = ref<IsoDate>(browserToday())
  const calendar = ref<Calendar | null>(null)
  const loading = ref(false)
  const loadError = ref<string | null>(null)
  const selectedId = ref<string | null>(null)
  const toasts = ref<Toast[]>([])
  const undoStack = ref<string[]>([])
  const redoStack = ref<string[]>([])
  const busy = ref(false)

  let nextToast = 1
  let requestNumber = 0

  const range = computed(() => rangeFor(kind.value, anchor.value))
  const fermenters = computed<Fermenter[]>(() => calendar.value?.fermenters ?? [])
  const activeFermenters = computed(() => fermenters.value.filter((f) => !f.retiredAt))
  const brews = computed<Brew[]>(() => calendar.value?.brews ?? [])
  const unscheduled = computed<Brew[]>(() => calendar.value?.unscheduled ?? [])
  const overlapCount = computed(() => calendar.value?.overlaps.length ?? 0)
  const selectedBrew = computed(
    () => [...brews.value, ...unscheduled.value].find((b) => b.id === selectedId.value) ?? null,
  )
  const canUndo = computed(() => undoStack.value.length > 0 && !busy.value)
  const canRedo = computed(() => redoStack.value.length > 0 && !busy.value)
  /** The Monday of the current week, as the server sees it (null until the first load). */
  const currentWeek = computed(() => calendar.value?.weeks.find((w) => w.isCurrent)?.weekStart ?? null)

  // ---- Range and loading ----------------------------------------------------------------------------------------

  /** Picks the remembered range, or the default from settings, and puts today in view. Does not load. */
  function initialise(today: IsoDate = browserToday()): void {
    const fromSetting = settings.settings?.['calendar.default_range']
    kind.value = readStoredRange() ?? (isRangeKind(fromSetting) ? fromSetting : '12w')
    anchor.value = today
  }

  async function load(): Promise<void> {
    const mine = ++requestNumber
    loading.value = true
    try {
      const { from, to } = range.value
      const result = await brewsApi.calendar(from, to)
      if (mine !== requestNumber) return   // a newer request has been made since
      calendar.value = result
      loadError.value = null
    } catch (error) {
      if (mine !== requestNumber) return
      loadError.value = describe(error)
    } finally {
      if (mine === requestNumber) loading.value = false
    }
  }

  async function setRange(next: RangeKind): Promise<void> {
    kind.value = next
    storeRange(next)
    await load()
  }

  async function shift(direction: -1 | 1): Promise<void> {
    anchor.value = shiftAnchor(kind.value, anchor.value, direction)
    await load()
  }

  async function goToToday(today: IsoDate = browserToday()): Promise<void> {
    anchor.value = today
    await load()
  }

  // ---- Toasts ---------------------------------------------------------------------------------------------------

  function pushToast(toast: Omit<Toast, 'id'>): number {
    const id = nextToast++
    toasts.value = [...toasts.value, { ...toast, id }]
    return id
  }

  function dismissToast(id: number): void {
    toasts.value = toasts.value.filter((t) => t.id !== id)
  }

  function describe(error: unknown): string {
    if (error instanceof ApiError) return error.detail ?? error.title
    if (error instanceof NetworkError) return 'Cannot reach BrewTrack.'
    return 'Something went wrong.'
  }

  function warn(warnings: ApiWarning[], commandId: string): void {
    for (const w of warnings) pushToast({ kind: 'warn', text: w.message, undoCommandId: commandId })
  }

  // ---- Running a command ----------------------------------------------------------------------------------------

  /**
   * Runs one command. On success the command goes on the undo stack (and the redo stack is cleared), warnings become
   * toasts with an Undo, and the calendar is reloaded so overlaps are recomputed by the server. On failure the
   * screen is put back to what the server says, and the toast says why.
   */
  async function run<T>(action: () => Promise<Envelope<T>>, options: { optimistic?: () => void } = {}): Promise<Envelope<T> | null> {
    // The state is a reactive proxy (which structuredClone refuses), and it is plain JSON, so a round trip copies it.
    const snapshot = calendar.value ? (JSON.parse(JSON.stringify(calendar.value)) as Calendar) : null
    options.optimistic?.()
    busy.value = true
    try {
      const envelope = await action()
      undoStack.value = [...undoStack.value, envelope.commandId]
      redoStack.value = []
      warn(envelope.warnings, envelope.commandId)
      await load()
      return envelope
    } catch (error) {
      calendar.value = snapshot   // roll the optimistic change back straight away
      if (error instanceof ApiError && error.code === 'CONCURRENCY_CONFLICT') {
        pushToast({ kind: 'error', text: `${error.title}.`, reload: true })
      } else {
        pushToast({ kind: 'error', text: describe(error) })
      }
      await load()
      return null
    } finally {
      busy.value = false
    }
  }

  function patchBrew(id: string, change: (brew: Brew) => void): void {
    const target = calendar.value?.brews.find((b) => b.id === id) ?? calendar.value?.unscheduled.find((b) => b.id === id)
    if (target) change(target)
  }

  // ---- Brew commands --------------------------------------------------------------------------------------------

  function createBrew(fields: BrewFields) {
    return run(() => brewsApi.createBrew(fields))
  }

  function updateBrew(brew: Brew, fields: BrewFields & { colour: string }) {
    return run(() => brewsApi.updateBrew(brew.id, { ...fields, version: brew.version }))
  }

  function moveBrew(brew: Brew, fermenterId: string, startWeek: IsoDate) {
    return run(() => brewsApi.moveBrew(brew.id, { fermenterId, startWeek, version: brew.version }), {
      optimistic: () =>
        patchBrew(brew.id, (b) => {
          const weeks = b.durationWeeks ?? settings.settings?.['calendar.default_duration_weeks'] ?? 3
          b.fermenterId = fermenterId
          b.startWeek = startWeek
          b.durationWeeks = weeks
          b.endWeek = addWeeks(startWeek, weeks)
        }),
    })
  }

  function resizeBrew(brew: Brew, startWeek: IsoDate, durationWeeks: number) {
    return run(() => brewsApi.resizeBrew(brew.id, { startWeek, durationWeeks, version: brew.version }), {
      optimistic: () =>
        patchBrew(brew.id, (b) => {
          b.startWeek = startWeek
          b.durationWeeks = durationWeeks
          b.endWeek = addWeeks(startWeek, durationWeeks)
        }),
    })
  }

  function unscheduleBrew(brew: Brew) {
    return run(() => brewsApi.unscheduleBrew(brew.id, brew.version))
  }

  function duplicateBrew(brew: Brew) {
    return run(() => brewsApi.duplicateBrew(brew.id))
  }

  async function deleteBrew(brew: Brew) {
    const result = await run(() => brewsApi.deleteBrew(brew.id, brew.version))
    if (result) {
      if (selectedId.value === brew.id) selectedId.value = null
      // No confirmation dialog: the toast offers Undo (UI Design, U3).
      pushToast({ kind: 'info', text: `Deleted ${brew.name}.`, undoCommandId: result.commandId })
    }
    return result
  }

  // ---- Fermenter commands ---------------------------------------------------------------------------------------

  function createFermenter(fields: FermenterFields) {
    return run(() => brewsApi.createFermenter(fields))
  }

  function updateFermenter(fermenter: Fermenter, fields: FermenterFields) {
    return run(() => brewsApi.updateFermenter(fermenter.id, { ...fields, version: fermenter.version }))
  }

  function retireFermenter(fermenter: Fermenter) {
    return run(() => brewsApi.retireFermenter(fermenter.id, fermenter.version))
  }

  function restoreFermenter(fermenter: Fermenter) {
    return run(() => brewsApi.restoreFermenter(fermenter.id, fermenter.version))
  }

  function reorderFermenters(ids: string[]) {
    return run(() => brewsApi.reorderFermenters(ids))
  }

  // ---- Undo and redo --------------------------------------------------------------------------------------------

  /** Undoes the most recent command of this session, or the one a toast names. */
  async function undo(commandId?: string): Promise<boolean> {
    const target = commandId ?? undoStack.value[undoStack.value.length - 1]
    if (!target) return false
    busy.value = true
    try {
      const envelope = await brewsApi.undo(target)
      undoStack.value = undoStack.value.filter((id) => id !== target)
      redoStack.value = [...redoStack.value, envelope.commandId]
      warn(envelope.warnings, envelope.commandId)
      await load()
      return true
    } catch (error) {
      if (error instanceof ApiError && error.code === 'UNDO_CONFLICT') {
        // It can never be undone now, so it leaves the stack and the user is not stuck on it.
        undoStack.value = undoStack.value.filter((id) => id !== target)
        pushToast({ kind: 'error', text: 'That was changed elsewhere, so it cannot be undone. Reload to see the latest.', reload: true })
      } else {
        pushToast({ kind: 'error', text: describe(error) })
      }
      return false
    } finally {
      busy.value = false
    }
  }

  /** Redo is an undo of the undo (API Outline, section 2.5). */
  async function redo(): Promise<boolean> {
    const target = redoStack.value[redoStack.value.length - 1]
    if (!target) return false
    busy.value = true
    try {
      const envelope = await brewsApi.undo(target)
      redoStack.value = redoStack.value.slice(0, -1)
      undoStack.value = [...undoStack.value, envelope.commandId]
      warn(envelope.warnings, envelope.commandId)
      await load()
      return true
    } catch (error) {
      if (error instanceof ApiError && error.code === 'UNDO_CONFLICT') {
        redoStack.value = redoStack.value.slice(0, -1)
        pushToast({ kind: 'error', text: 'That was changed elsewhere, so it cannot be redone. Reload to see the latest.', reload: true })
      } else {
        pushToast({ kind: 'error', text: describe(error) })
      }
      return false
    } finally {
      busy.value = false
    }
  }

  function select(id: string | null): void {
    selectedId.value = id
  }

  return {
    kind, anchor, calendar, loading, loadError, selectedId, toasts, undoStack, redoStack, busy,
    range, fermenters, activeFermenters, brews, unscheduled, overlapCount, selectedBrew, canUndo, canRedo, currentWeek,
    initialise, load, setRange, shift, goToToday, pushToast, dismissToast, select,
    createBrew, updateBrew, moveBrew, resizeBrew, unscheduleBrew, duplicateBrew, deleteBrew,
    createFermenter, updateFermenter, retireFermenter, restoreFermenter, reorderFermenters,
    undo, redo,
  }
})

