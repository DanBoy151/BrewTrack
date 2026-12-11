import { addWeeks, isoWeekOf, type IsoDate } from '../../shared/isoWeek'
import { assignLanes } from '../brews/lanes'
import { isOk, type CurrentBatch, type Dashboard, type EmptySoon } from './dashboardApi'
import { daysBetween, readingAge, readingIsStale, shortDate } from './dashboardFormat'

/** What the home screen works out from the dashboard response. Pure, so a fixture is all a test needs. */

/** A keg on tap with this share or less of its volume left is running low. */
export const LOW_SHARE = 0.25

export function isLow(remaining: number | null, capacity: number): boolean {
  return remaining !== null && capacity > 0 && remaining / capacity <= LOW_SHARE
}

/** "Wednesday 18 November · Week 47". */
export function todayLine(today: IsoDate): string {
  const date = new Date(`${today}T00:00:00Z`)
  const day = date.toLocaleDateString('en-GB', { weekday: 'long', timeZone: 'UTC' })
  const rest = date.toLocaleDateString('en-GB', { day: 'numeric', month: 'long', timeZone: 'UTC' })
  return `${day} ${rest} · Week ${isoWeekOf(today).week}`
}

const count = (n: number, one: string, many = `${one}s`) => (n === 1 ? one : many)

// ---- The four tiles --------------------------------------------------------------------------------------------

export interface Stat {
  label: string
  value: string | number
  unit?: string
  note: string
  warn?: boolean
  to: string
}

const unread = (label: string, to: string): Stat => ({ label, to, value: '—', note: 'Could not be read', warn: true })

/**
 * The kegs due to run out soon, by fill. This is what says a tap is running low today: the amount left is only known once a scale
 * reports it (the KegKing adapter, a later phase).
 */
export function runningOut(d: Dashboard): Map<string, EmptySoon> {
  return new Map(isOk(d.kegs) ? d.kegs.data.emptySoon.map((e) => [e.fill.id, e]) : [])
}

function tapStat(d: Dashboard): Stat {
  const base = { label: 'On tap', to: '/taps' }
  if (!isOk(d.taps)) return unread(base.label, base.to)
  const taps = d.taps.data.locations.flatMap((l) => l.taps)
  const on = taps.filter((t) => t.current)
  const soon = runningOut(d)
  const low = on.filter((t) => soon.has(t.current!.kegFill.id) || isLow(t.current!.volumeRemainingL, t.current!.kegFill.volumeL)).length
  const empty = taps.length - on.length
  const note = taps.length === 0 ? 'No taps set up yet' : low > 0 ? `${low} running low` : empty > 0 ? `${empty} empty` : 'All pouring'
  return { ...base, value: on.length, unit: `of ${taps.length} ${count(taps.length, 'tap')}`, note, warn: low > 0 }
}

function fermentingStat(d: Dashboard): Stat {
  const base = { label: 'Fermenting', to: '/brews' }
  if (!isOk(d.calendar)) return unread(base.label, base.to)
  const monday = d.currentMonday
  const vessels = d.calendar.data.fermenters.filter((f) => !f.retiredAt)
  const placed = d.calendar.data.brews.filter((b) => b.fermenterId && b.startWeek && b.endWeek && !b.isDone)
  const here = (id: string) => placed.filter((b) => b.fermenterId === id)
  const busy = (id: string) => here(id).some((b) => b.startWeek! <= monday && b.endWeek! > monday)
  const occupied = vessels.filter((f) => busy(f.id)).length
  const free = vessels.find((f) => !busy(f.id))
  let note = 'No fermenters set up yet'
  if (vessels.length > 0) {
    if (!free) note = 'All vessels in use'
    else {
      const next = here(free.id).map((b) => b.startWeek!).filter((start) => start > monday).sort()[0]
      note = next ? `${free.name} free until ${shortDate(next)}` : `${free.name} is free`
    }
  }
  return { ...base, value: occupied, unit: `of ${vessels.length} ${count(vessels.length, 'vessel')}`, note }
}

function loanStat(d: Dashboard): Stat {
  const base = { label: 'Kegs loaned out', to: '/kegs' }
  if (!isOk(d.kegs)) return unread(base.label, base.to)
  const loans = d.kegs.data.loans
  const overdue = loans.filter((l) => l.overdue).length
  const next = loans.map((l) => l.expectedReturn).sort()[0]
  const note = overdue > 0 ? `${overdue} overdue` : next ? `Next due back ${shortDate(next)}` : 'None out'
  return { ...base, value: loans.length, unit: count(loans.length, 'keg'), note, warn: overdue > 0 }
}

function deadlineStat(d: Dashboard): Stat {
  const base = { label: 'Next deadline', to: '/competitions' }
  if (!isOk(d.competitions)) return unread(base.label, base.to)
  const next = [...d.competitions.data.deadlines].sort((a, b) => a.date.localeCompare(b.date))[0]
  if (!next) return { ...base, value: '—', note: 'Nothing in the next 60 days' }
  const days = daysBetween(d.today, next.date)
  const note = `${next.label}, ${shortDate(next.date)}`
  if (days === 0) return { ...base, value: 'Today', note, warn: true }
  return { ...base, value: days, unit: count(days, 'day'), note }
}

export function stats(d: Dashboard): Stat[] {
  return [tapStat(d), fermentingStat(d), loanStat(d), deadlineStat(d)]
}

// ---- Needs attention -------------------------------------------------------------------------------------------

export interface Alert {
  key: string
  tone: 'danger' | 'warn' | 'info'
  title: string
  detail: string
  to: string
}

/** Overdue loans first, then things about to run out or go stale, then empty taps with something waiting. */
export function alerts(d: Dashboard): Alert[] {
  const result: Alert[] = []
  if (isOk(d.kegs)) {
    for (const l of [...d.kegs.data.loans].filter((l) => l.overdue).sort((a, b) => b.daysOverdue - a.daysOverdue)) {
      result.push({
        key: `loan-${l.id}`,
        tone: 'danger',
        title: `${l.kegName} is ${l.daysOverdue} ${count(l.daysOverdue, 'day')} overdue`,
        detail: `Loaned to ${l.borrower}, due back ${shortDate(l.expectedReturn)}`,
        to: '/kegs',
      })
    }
    for (const e of d.kegs.data.emptySoon) {
      result.push({
        key: `empty-${e.fill.id}`,
        tone: 'warn',
        title: e.late ? `${e.fill.beer} should have run out` : `${e.fill.beer} runs out the week of ${shortDate(e.lastWeek)}`,
        detail: [e.kegName, e.onTap ? `on ${e.onTap.tapName}` : null, e.late ? `expected the week of ${shortDate(e.lastWeek)}` : null]
          .filter(Boolean)
          .join(' · '),
        to: '/kegs',
      })
    }
  }
  if (isOk(d.batches)) {
    for (const b of d.batches.data.batches) {
      if (!b.latest || !readingIsStale(b.latest.at, d.generatedAt)) continue
      result.push({
        key: `reading-${b.batch.id}`,
        tone: 'warn',
        title: `${b.batch.name} reading is old`,
        detail: `Last taken ${readingAge(b.latest.at, d.generatedAt)}`,
        to: '/batches',
      })
    }
  }
  if (isOk(d.taps)) {
    for (const location of d.taps.data.locations) {
      for (const t of location.taps) {
        if (t.current || t.queue.length === 0) continue
        result.push({ key: `tap-${t.tap.id}`, tone: 'info', title: `${t.tap.name} is empty`, detail: `${t.queue[0].beerName} is queued`, to: '/taps' })
      }
    }
  }
  return result
}

/** The names of the sources behind "Needs attention" that could not be read, so silence is never taken for "all is well". */
export function unreadSources(d: Dashboard): string[] {
  return [
    isOk(d.kegs) ? null : 'kegs',
    isOk(d.batches) ? null : 'batches',
    isOk(d.taps) ? null : 'taps',
  ].filter((s): s is string => s !== null)
}

// ---- The fermenter timeline ------------------------------------------------------------------------------------

export interface TimelineBrew {
  id: string
  name: string
  colour: string
  style: string | null
  /** The first week column it covers (0 is this week), how many it covers, and which line it sits on when brews overlap. */
  column: number
  span: number
  lane: number
  /** Not started yet. */
  planned: boolean
  startWeek: IsoDate
  /** The last week it is in the vessel. */
  lastWeek: IsoDate
  /** How far through its time in the vessel it is today, from 0 to 1. */
  progress: number
  batch: CurrentBatch | null
}

export interface TimelineRow {
  id: string
  name: string
  capacityL: number
  lanes: number
  brews: TimelineBrew[]
}

export interface Timeline {
  weeks: { start: IsoDate; week: number; current: boolean }[]
  rows: TimelineRow[]
  /** Fermenting batches that no brew in the timeline stands for. */
  unlinked: CurrentBatch[]
}

export function timeline(d: Dashboard): Timeline {
  const batches = isOk(d.batches) ? d.batches.data.batches : []
  if (!isOk(d.calendar)) return { weeks: [], rows: [], unlinked: batches }
  const { weeks, fermenters, brews } = d.calendar.data
  if (weeks.length === 0) return { weeks: [], rows: [], unlinked: batches }

  const first = weeks[0].weekStart
  const weekIndex = (date: IsoDate) => Math.round(daysBetween(first, date) / 7)
  const shown = new Set<string>()

  const rows = fermenters.map((f): TimelineRow => {
    const here = brews
      .filter((b) => b.fermenterId === f.id && b.startWeek && b.endWeek)
      .map((b) => ({ brew: b, start: weekIndex(b.startWeek!), end: weekIndex(b.endWeek!) }))
      .filter((b) => b.end > 0 && b.start < weeks.length)
    const { lanes, laneCount } = assignLanes(here.map((b) => ({ id: b.brew.id, start: b.start, end: b.end })))
    return {
      id: f.id,
      name: f.name,
      capacityL: f.capacityL,
      lanes: laneCount,
      brews: here
        .sort((a, b) => a.start - b.start)
        .map(({ brew, start, end }) => {
          const batch = batches.find((x) => x.batch.brewId === brew.id || x.batch.id === brew.bfBatchId) ?? null
          if (batch) shown.add(batch.batch.id)
          const column = Math.max(0, start)
          const total = daysBetween(brew.startWeek!, brew.endWeek!)
          return {
            id: brew.id,
            name: brew.name,
            colour: brew.colour,
            style: brew.style,
            column,
            span: Math.min(weeks.length, end) - column,
            lane: lanes.get(brew.id) ?? 0,
            planned: brew.startWeek! > d.today,
            startWeek: brew.startWeek!,
            lastWeek: addWeeks(brew.endWeek!, -1),
            progress: total > 0 ? Math.min(1, Math.max(0, daysBetween(brew.startWeek!, d.today) / total)) : 0,
            batch,
          }
        }),
    }
  })

  return {
    weeks: weeks.map((w) => ({ start: w.weekStart, week: w.isoWeek, current: w.isCurrent })),
    rows,
    unlinked: batches.filter((b) => !shown.has(b.batch.id)),
  }
}
