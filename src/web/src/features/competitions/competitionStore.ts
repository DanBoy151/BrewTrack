import { defineStore } from 'pinia'
import { computed, ref } from 'vue'
import { createCommandSession, describeError } from '../../shared/commandSession'
import { browserToday } from '../brews/calendarStore'
import {
  competitionsApi, type Boty, type Competition, type CompetitionEntry, type CompetitionFields, type EntryFields, type MedalTally,
  type ResultFields,
} from './competitionsApi'

/** `null` is "all time" for the medal tally. */
export type YearFilter = number | null

/** The competitions screen's state: the competitions, their entries, the medal tally, Brewer of the Year, and every command that changes them. */
export const useCompetitionStore = defineStore('competitions', () => {
  const competitions = ref<Competition[]>([])
  const entries = ref<CompetitionEntry[]>([])
  const medals = ref<MedalTally | null>(null)
  const boty = ref<Boty | null>(null)
  const showArchived = ref(false)
  const loaded = ref(false)
  const loadError = ref<string | null>(null)

  /** The tally filters: a year (or all time) and an optional competition. */
  const tallyYear = ref<YearFilter>(null)
  const tallyCompetitionId = ref<string | null>(null)
  /** The Brewer of the Year season. It follows the calendar year by default (C10). */
  const botyYear = ref<number>(Number(browserToday().slice(0, 4)))
  let requestNumber = 0

  async function load(): Promise<void> {
    const mine = ++requestNumber
    try {
      const [comps, ents, tally, points] = await Promise.all([
        competitionsApi.list({ includeRetired: showArchived.value }),
        competitionsApi.entries({ includeRetired: true }),
        competitionsApi.medals({ year: tallyYear.value ?? undefined, competitionId: tallyCompetitionId.value ?? undefined }),
        competitionsApi.boty(botyYear.value),
      ])
      if (mine !== requestNumber) return   // a newer request has been made since
      competitions.value = comps
      entries.value = ents
      medals.value = tally
      boty.value = points
      loadError.value = null
      loaded.value = true
    } catch (error) {
      if (mine === requestNumber) loadError.value = describeError(error)
    }
  }

  const session = createCommandSession(load)

  const years = computed(() => medals.value?.years ?? [])
  const entriesOf = (competitionId: string) => entries.value.filter((e) => e.competitionId === competitionId && !e.retiredAt)
  const withdrawnOf = (competitionId: string) => entries.value.filter((e) => e.competitionId === competitionId && !!e.retiredAt)
  const competitionById = (id: string) => competitions.value.find((c) => c.id === id) ?? null

  async function setTallyYear(year: YearFilter): Promise<void> {
    tallyYear.value = year
    await load()
  }

  async function setTallyCompetition(id: string | null): Promise<void> {
    tallyCompetitionId.value = id
    await load()
  }

  async function setBotyYear(year: number): Promise<void> {
    botyYear.value = year
    await load()
  }

  async function setShowArchived(value: boolean): Promise<void> {
    showArchived.value = value
    await load()
  }

  // ---- Commands ---------------------------------------------------------------------------------------------------

  const createCompetition = (fields: CompetitionFields) => session.run(() => competitionsApi.create(fields))
  const updateCompetition = (c: Competition, fields: CompetitionFields) =>
    session.run(() => competitionsApi.update(c.id, { ...fields, version: c.version }))
  const retireCompetition = (c: Competition) => session.run(() => competitionsApi.retire(c.id, c.version))
  const restoreCompetition = (c: Competition) => session.run(() => competitionsApi.restore(c.id, c.version))
  const resetDeadlines = (c: Competition, fields: ('conditionBy' | 'brewBy')[]) =>
    session.run(() => competitionsApi.resetDeadlines(c.id, fields, c.version))

  const addEntry = (fields: EntryFields) => session.run(() => competitionsApi.createEntry(fields))
  const recordResult = (e: CompetitionEntry, fields: ResultFields) =>
    session.run(() => competitionsApi.recordResult(e.id, { ...fields, version: e.version }))
  const withdrawEntry = (e: CompetitionEntry) => session.run(() => competitionsApi.retireEntry(e.id, e.version))
  const restoreEntry = (e: CompetitionEntry) => session.run(() => competitionsApi.restoreEntry(e.id, e.version))
  const addScoresheet = (entryId: string, url: string, title: string | null) =>
    session.run(() => competitionsApi.addScoresheet(entryId, url, title))
  const removeScoresheet = (id: string) => session.run(() => competitionsApi.removeScoresheet(id))

  return {
    competitions, entries, medals, boty, showArchived, loaded, loadError, tallyYear, tallyCompetitionId, botyYear, years,
    toasts: session.toasts, undoStack: session.undoStack, redoStack: session.redoStack, busy: session.busy,
    canUndo: session.canUndo, canRedo: session.canRedo,
    pushToast: session.pushToast, dismissToast: session.dismissToast, undo: session.undo, redo: session.redo,
    load, entriesOf, withdrawnOf, competitionById, setTallyYear, setTallyCompetition, setBotyYear, setShowArchived,
    createCompetition, updateCompetition, retireCompetition, restoreCompetition, resetDeadlines,
    addEntry, recordResult, withdrawEntry, restoreEntry, addScoresheet, removeScoresheet,
  }
})
