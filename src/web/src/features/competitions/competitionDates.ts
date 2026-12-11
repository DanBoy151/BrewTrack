import type { IsoDate } from '../../shared/isoWeek'
import type { Competition } from './competitionsApi'

/** The dates a competition runs on, earliest first, and where today sits among them. Pure. */

const STEPS = [
  { key: 'brewBy', label: 'Brew by', phrase: 'brew-by date' },
  { key: 'conditionBy', label: 'Condition by', phrase: 'condition-by date' },
  { key: 'shippingDeadline', label: 'Ship by', phrase: 'shipping deadline' },
  { key: 'entryDeadline', label: 'Entries close', phrase: 'entries close' },
  { key: 'judgingDate', label: 'Judging', phrase: 'judging' },
] as const

export interface DateStep {
  key: (typeof STEPS)[number]['key']
  label: string
  date: IsoDate | null
  /** Passed, the earliest still to come, one after that, or not set. */
  state: 'done' | 'next' | 'later' | 'unset'
  /** The user has overridden the proposed date. */
  edited: boolean
}

export function dateSteps(c: Competition, today: IsoDate): DateStep[] {
  const next = STEPS.map((s) => c[s.key]).filter((d): d is IsoDate => !!d && d >= today).sort()[0]
  const steps = STEPS.map(({ key, label }): DateStep => {
    const date = c[key] ?? null
    return {
      key,
      label,
      date,
      state: !date ? 'unset' : date < today ? 'done' : date === next ? 'next' : 'later',
      edited: key === 'brewBy' ? !!c.brewByIsManual : key === 'conditionBy' ? !!c.conditionByIsManual : false,
    }
  })
  // In date order, so the strip reads as progress. Dates that are not set go last.
  return steps.sort((a, b) => (a.date ?? '9999').localeCompare(b.date ?? '9999'))
}

const DAY_MS = 24 * 60 * 60 * 1000

/** "Next: Winter Open entries close in 7 days", across the competitions that are not archived. */
export function nextDateLine(competitions: Competition[], today: IsoDate): string | undefined {
  const upcoming = competitions
    .filter((c) => !c.retiredAt)
    .flatMap((c) => STEPS.map((s) => ({ name: c.name, phrase: s.phrase, date: c[s.key] })))
    .filter((d): d is { name: string; phrase: (typeof STEPS)[number]['phrase']; date: IsoDate } => !!d.date && d.date >= today)
    .sort((a, b) => a.date.localeCompare(b.date))[0]
  if (!upcoming) return undefined
  const days = Math.round((Date.parse(`${upcoming.date}T00:00:00Z`) - Date.parse(`${today}T00:00:00Z`)) / DAY_MS)
  const when = days === 0 ? 'today' : days === 1 ? 'tomorrow' : `in ${days} days`
  return `Next: ${upcoming.name} ${upcoming.phrase} ${when}`
}
