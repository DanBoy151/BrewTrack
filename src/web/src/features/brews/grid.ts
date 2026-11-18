import { addWeeks, formatDate, isoWeekOf, mondayOf, type IsoDate } from '../../shared/isoWeek'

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

/** The week where "today" sits about a third of the way in, on the 12-week range (UI Design, U6). */
const WEEKS_BEFORE_TODAY = 4
const TWELVE_WEEKS = 12

function firstOfMonth(date: IsoDate): IsoDate {
  return `${date.slice(0, 7)}-01`
}

/** Adds whole months to the first of the month, so there is never a day that does not exist. */
export function addMonths(date: IsoDate, months: number): IsoDate {
  const [year, month] = date.split('-').map(Number)
  const index = year * 12 + (month - 1) + months
  return `${String(Math.floor(index / 12)).padStart(4, '0')}-${String((index % 12) + 1).padStart(2, '0')}-01`
}

function lastOfMonth(date: IsoDate): IsoDate {
  const next = addMonths(date, 1)
  return formatDate(new Date(Date.parse(`${next}T00:00:00Z`) - 86_400_000))
}

function weeksBetween(from: IsoDate, to: IsoDate): number {
  return Math.round((Date.parse(`${to}T00:00:00Z`) - Date.parse(`${from}T00:00:00Z`)) / (7 * 86_400_000)) + 1
}

function monthsPerPeriod(kind: RangeKind): number {
  return { '12w': 0, month: 1, quarter: 3, half_year: 6, year: 12 }[kind]
}

/**
 * The window for a range around an anchor date. The 12-week range starts four weeks before the anchor week, so
 * "today" is about a third of the way in. The others are calendar-aligned: the weeks touching the month, the quarter,
 * the half-year or the year that contains the anchor.
 */
export function rangeFor(kind: RangeKind, anchor: IsoDate): WeekRange {
  if (kind === '12w') {
    const from = addWeeks(mondayOf(anchor), -WEEKS_BEFORE_TODAY)
    return { from, to: addWeeks(from, TWELVE_WEEKS - 1), weekCount: TWELVE_WEEKS }
  }
  const monthsEach = monthsPerPeriod(kind)
  const [year, month] = anchor.split('-').map(Number)
  const periodStartMonth = Math.floor((month - 1) / monthsEach) * monthsEach
  const periodStart = `${String(year).padStart(4, '0')}-${String(periodStartMonth + 1).padStart(2, '0')}-01`
  const periodEnd = lastOfMonth(addMonths(periodStart, monthsEach - 1))
  const from = mondayOf(periodStart)
  const to = mondayOf(periodEnd)
  return { from, to, weekCount: weeksBetween(from, to) }
}

/** The anchor after pressing previous or next (UI Design, section 3.2: 4 weeks, a month, a quarter, a half-year, a year). */
export function shiftAnchor(kind: RangeKind, anchor: IsoDate, direction: -1 | 1): IsoDate {
  if (kind === '12w') return addWeeks(anchor, 4 * direction)
  return addMonths(firstOfMonth(anchor), monthsPerPeriod(kind) * direction)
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
