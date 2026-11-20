import { addWeeks, isoWeekOf, mondayOf, type IsoDate } from '../../shared/isoWeek'

/** The five ranges of the range switch (UI Design, section 3.2). The values are the setting `calendar.default_range`. */
export type RangeKind = '12w' | 'month' | 'quarter' | 'half_year' | 'year'

export const RANGE_KINDS: { kind: RangeKind; label: string }[] = [
  { kind: '12w', label: '12 wks' },
  { kind: 'month', label: 'Month' },
  { kind: 'quarter', label: 'Quarter' },
  { kind: 'half_year', label: 'Half' },
  { kind: 'year', label: 'Year' },
]

export function isRangeKind(value: unknown): value is RangeKind {
  return RANGE_KINDS.some((r) => r.kind === value)
}

export interface WeekRange {
  /** The first Monday shown. */
  from: IsoDate
  /** The last Monday shown (inclusive). */
  to: IsoDate
  weekCount: number
}

/**
 * How many weeks each range shows, and how many of them come before the current week, so "today" sits about a third of the way
 * in (UI Design, U6). Every range is a window that slides one week at a time with previous and next.
 */
const WINDOWS: Record<RangeKind, { weeks: number; before: number }> = {
  '12w': { weeks: 12, before: 4 },
  month: { weeks: 5, before: 1 },
  quarter: { weeks: 13, before: 4 },
  half_year: { weeks: 26, before: 8 },
  year: { weeks: 52, before: 17 },
}

/** The window for a range around an anchor date. It starts on a Monday and always shows the same number of weeks. */
export function rangeFor(kind: RangeKind, anchor: IsoDate): WeekRange {
  const { weeks, before } = WINDOWS[kind]
  const from = addWeeks(mondayOf(anchor), -before)
  return { from, to: addWeeks(from, weeks - 1), weekCount: weeks }
}

/** The anchor after pressing previous or next: one week, whatever the range. */
export function shiftAnchor(_kind: RangeKind, anchor: IsoDate, direction: -1 | 1): IsoDate {
  return addWeeks(anchor, direction)
}

/** A text label for the toolbar, such as "Nov 2026 – Jan 2027". */
export function rangeLabel(range: WeekRange): string {
  const fmt = (date: IsoDate) => {
    const d = new Date(`${date}T00:00:00Z`)
    return d.toLocaleDateString('en-GB', { month: 'short', year: 'numeric', timeZone: 'UTC' })
  }
  const start = fmt(range.from)
  const end = fmt(range.to)
  return start === end ? start : `${start} – ${end}`
}

/** The smallest a week column may get on each range (UI Design, section 3.2). The grid scrolls sideways below this. */
export function minColumnWidth(kind: RangeKind, phone = false): number {
  const widths: Record<RangeKind, number> = { '12w': phone ? 56 : 64, month: phone ? 56 : 64, quarter: 48, half_year: 32, year: 20 }
  return widths[kind]
}

/** What each range prints inside a block (UI Design, section 3.2). */
export function blockLabelParts(kind: RangeKind): { style: boolean; duration: boolean } {
  return kind === '12w' || kind === 'month' ? { style: true, duration: true } : { style: false, duration: false }
}

// ---- Pixels to weeks and rows -----------------------------------------------------------------------------------

export interface GridGeometry {
  /** Left edge of the first week column, in the same units as the pointer position. */
  left: number
  /** Width of one week column. */
  columnWidth: number
  weekCount: number
  /** Top and bottom of each row, in order. Rows are different heights when overlaps add lanes. */
  rows: { top: number; bottom: number }[]
}

/** The week index under an x position, or null outside the columns. */
export function weekIndexAt(x: number, geometry: Pick<GridGeometry, 'left' | 'columnWidth' | 'weekCount'>): number | null {
  const index = Math.floor((x - geometry.left) / geometry.columnWidth)
  return index >= 0 && index < geometry.weekCount ? index : null
}

/** Like weekIndexAt, but stays inside the grid while the pointer is beyond its sides (used while dragging). */
export function clampedWeekIndexAt(x: number, geometry: Pick<GridGeometry, 'left' | 'columnWidth' | 'weekCount'>): number {
  const index = Math.floor((x - geometry.left) / geometry.columnWidth)
  return Math.min(Math.max(index, 0), geometry.weekCount - 1)
}

/** The row index under a y position, or null outside the rows. */
export function rowIndexAt(y: number, geometry: Pick<GridGeometry, 'rows'>): number | null {
  const index = geometry.rows.findIndex((r) => y >= r.top && y < r.bottom)
  return index === -1 ? null : index
}

/** The Monday for a week index in a range. */
export function weekAtIndex(range: WeekRange, index: number): IsoDate {
  return addWeeks(range.from, index)
}

/** The index of a Monday in a range. It may be negative or beyond the end for brews that start or finish out of view. */
export function indexOfWeek(range: WeekRange, week: IsoDate): number {
  return Math.round((Date.parse(`${week}T00:00:00Z`) - Date.parse(`${range.from}T00:00:00Z`)) / (7 * 86_400_000))
}

// ---- Header ------------------------------------------------------------------------------------------------------

export interface MonthSpan {
  month: string
  label: string
  /** The first week index and how many weeks the month spans. */
  start: number
  span: number
}

/** Groups consecutive weeks of the same month for the top header row. */
export function monthSpans(weeks: { weekStart: IsoDate; month: string }[]): MonthSpan[] {
  const spans: MonthSpan[] = []
  weeks.forEach((week, index) => {
    const last = spans[spans.length - 1]
    if (last && last.month === week.month) {
      last.span++
      return
    }
    const date = new Date(`${week.weekStart}T00:00:00Z`)
    const name = date.toLocaleDateString('en-GB', { month: 'short', timeZone: 'UTC' })
    // The year is spelled out for the first month and wherever it changes, so W53 then W01 never looks like a mistake.
    const showYear = spans.length === 0 || spans[spans.length - 1].month.slice(0, 4) !== week.month.slice(0, 4)
    spans.push({ month: week.month, label: showYear ? `${name} ${week.month.slice(0, 4)}` : name, start: index, span: 1 })
  })
  return spans
}

export function weekNumberLabel(week: IsoDate): string {
  return `W${String(isoWeekOf(week).week).padStart(2, '0')}`
}

export function dayOfMonth(week: IsoDate): number {
  return Number(week.slice(8, 10))
}
