import { formatAge } from '../../shared/format'
import type { IsoDate } from '../../shared/isoWeek'
import type { Dashboard, EmptySoon, CurrentBatch } from './dashboardApi'

const DAY_MS = 24 * 60 * 60 * 1000

/** "16 Nov": a date with no year and no time zone to get wrong (the server already gave it in the display zone). */
export function shortDate(date: IsoDate): string {
  return new Date(`${date}T00:00:00Z`).toLocaleDateString('en-GB', { day: 'numeric', month: 'short', timeZone: 'UTC' })
}

/** Whole days from one date to another. Positive when `to` is later. */
export function daysBetween(from: IsoDate, to: IsoDate): number {
  return Math.round((new Date(`${to}T00:00:00Z`).getTime() - new Date(`${from}T00:00:00Z`).getTime()) / DAY_MS)
}

/** "today", "tomorrow", "in 5 days", "yesterday", "3 days ago". */
export function relativeDay(date: IsoDate, today: IsoDate): string {
  const n = daysBetween(today, date)
  if (n === 0) return 'today'
  if (n === 1) return 'tomorrow'
  if (n === -1) return 'yesterday'
  return n > 0 ? `in ${n} days` : `${-n} days ago`
}

/** How long ago a reading was taken, from the server's clock so the screen and the data agree. */
export function readingAge(at: string, generatedAt: string): string {
  return formatAge(at, new Date(generatedAt))
}

/** Readings are typed in by hand, so a week with none is worth pointing out. */
export const STALE_READING_DAYS = 7

export function readingIsStale(at: string, generatedAt: string): boolean {
  return new Date(generatedAt).getTime() - new Date(at).getTime() >= STALE_READING_DAYS * DAY_MS
}

/** "SG 1.012" (three decimals, the way a hydrometer reads), or nothing when there is no gravity. */
export function sgText(sg: number | null): string | null {
  return sg === null ? null : `SG ${sg.toFixed(3)}`
}

/** What the batch widget says under a batch: the latest reading and its age, or that there is none. Not a chart: readings are sparse. */
export function latestReadingText(batch: CurrentBatch, generatedAt: string, temperature: (celsius: number) => string): string {
  const latest = batch.latest
  if (!latest) return 'No readings yet'
  const parts = [sgText(latest.sg), latest.temp === null ? null : temperature(latest.temp)].filter((p): p is string => p !== null)
  const age = readingAge(latest.at, generatedAt)
  return parts.length > 0 ? `${parts.join(' · ')}, ${age}` : `Reading ${age}`
}

/** "Empty week of 30 Nov", or for a keg that should have run out already, "Should have run out the week of 9 Nov". */
export function emptySoonText(item: EmptySoon): string {
  return item.late ? `Should have run out the week of ${shortDate(item.lastWeek)}` : `Runs out the week of ${shortDate(item.lastWeek)}`
}

export function loanText(loan: { expectedReturn: string; overdue: boolean; daysOverdue: number }): string {
  if (loan.overdue) return `${loan.daysOverdue} ${loan.daysOverdue === 1 ? 'day' : 'days'} overdue (was due ${shortDate(loan.expectedReturn)})`
  return `Due back ${shortDate(loan.expectedReturn)}`
}

/** Brewfather being unhealthy is the one thing that makes the batch widget stale rather than wrong. */
export function brewfatherTrouble(dashboard: Dashboard): boolean {
  const providers = dashboard.providers.data ?? []
  return providers.some((p) => p.id === 'brewfather' && (p.state === 'degraded' || p.state === 'down'))
}
