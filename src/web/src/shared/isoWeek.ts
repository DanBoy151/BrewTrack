/**
 * The single ISO-week helper for the frontend. It mirrors the backend (BrewTrack.Api.Common.IsoWeek) and both are
 * tested against the same vectors in tests/shared/date-vectors.json.
 *
 * Dates are plain "YYYY-MM-DD" strings and all arithmetic is done in UTC, so the result never depends on the
 * browser's time zone or on daylight saving. Weeks start on Monday.
 */

const DAY_MS = 86_400_000

export type IsoDate = string

function parse(date: IsoDate): Date {
  const match = /^(\d{4})-(\d{2})-(\d{2})$/.exec(date)
  if (!match) throw new Error(`Not a date in YYYY-MM-DD form: ${date}`)
  const [, y, m, d] = match
  const value = new Date(Date.UTC(Number(y), Number(m) - 1, Number(d)))
  if (formatDate(value) !== date) throw new Error(`Not a real calendar date: ${date}`)
  return value
}

export function formatDate(value: Date): IsoDate {
  const y = String(value.getUTCFullYear()).padStart(4, '0')
  const m = String(value.getUTCMonth() + 1).padStart(2, '0')
  const d = String(value.getUTCDate()).padStart(2, '0')
  return `${y}-${m}-${d}`
}

/** Day of week with Monday as 0 and Sunday as 6. */
function mondayBasedDay(value: Date): number {
  return (value.getUTCDay() + 6) % 7
}

export function isMonday(date: IsoDate): boolean {
  return mondayBasedDay(parse(date)) === 0
}

export function mondayOf(date: IsoDate): IsoDate {
  const value = parse(date)
  return formatDate(new Date(value.getTime() - mondayBasedDay(value) * DAY_MS))
}

export function addWeeks(date: IsoDate, weeks: number): IsoDate {
  return formatDate(new Date(parse(date).getTime() + weeks * 7 * DAY_MS))
}

export function isoWeekOf(date: IsoDate): { year: number; week: number } {
  const value = parse(date)
  // The ISO year and week are those of the Thursday of the same week.
  const thursday = new Date(value.getTime() + (3 - mondayBasedDay(value)) * DAY_MS)
  const year = thursday.getUTCFullYear()
  const jan1 = Date.UTC(year, 0, 1)
  const dayOfYear = Math.floor((thursday.getTime() - jan1) / DAY_MS)
  return { year, week: Math.floor(dayOfYear / 7) + 1 }
}

/** For example 2026-W53. Note that 2027-01-01 is still in 2026-W53. */
export function weekLabel(date: IsoDate): string {
  const { year, week } = isoWeekOf(date)
  return `${year}-W${String(week).padStart(2, '0')}`
}

/** The number of ISO weeks in a year: 52 or 53. 28 December is always in the last week. */
export function weeksInYear(isoYear: number): number {
  return isoWeekOf(`${String(isoYear).padStart(4, '0')}-12-28`).week
}

export function mondayOfIsoWeek(isoYear: number, isoWeek: number): IsoDate {
  // 4 January is always in week 1.
  const week1Monday = mondayOf(`${String(isoYear).padStart(4, '0')}-01-04`)
  return addWeeks(week1Monday, isoWeek - 1)
}
