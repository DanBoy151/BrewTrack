import type { UnitSystem } from '../../shared/units'
import { shortDate } from '../home/dashboardFormat'
import { formatTotal } from '../ingredients/ingredientsFormat'
import type { PlanRow } from './plannerApi'

export const amount = (value: number, unit: string, system: UnitSystem) => formatTotal({ unit, amount: value }, system)

/** "−4.5 kg" when more has to be bought, "+80 g" when there is some to spare. */
export function differenceText(row: PlanRow, system: UnitSystem): string {
  if (row.difference === null) return '—'
  if (row.difference === 0) return amount(0, row.unit, system)
  return `${row.difference < 0 ? '−' : '+'}${amount(Math.abs(row.difference), row.unit, system)}`
}

/** What is held, or why it cannot be said. */
export function heldText(row: PlanRow, system: UnitSystem): string {
  if (row.status === 'unmatched') return 'not matched to stock'
  if (row.status === 'units_differ') return row.otherHeld.map((t) => formatTotal(t, system)).join(' + ')
  return row.held === null ? '—' : amount(row.held, row.unit, system)
}

/** The date to order by, which is "Now" once it has arrived, and a dash when there is nothing to order by a date. */
export function orderByText(row: PlanRow, today: string): string {
  if (row.orderBy === null) return '—'
  return row.orderBy <= today ? 'Now' : shortDate(row.orderBy)
}

/** Short, or something to check: everything except what is known to be covered. */
export const needsAttention = (row: PlanRow) => row.status !== 'ok'

export interface PlanStat {
  label: string
  value: number
  unit: string
  note: string
  warn?: boolean
}

const unit = (n: number) => (n === 1 ? 'ingredient' : 'ingredients')

/** The planner's three headline numbers: what has to be bought, what cannot be told, and what is covered. */
export function planSummary(rows: PlanRow[], today: string): PlanStat[] {
  const short = rows.filter((r) => r.status === 'short')
  const check = rows.filter((r) => r.status === 'units_differ' || r.status === 'unmatched')
  const ok = rows.length - short.length - check.length
  const first = short.map((r) => r.orderBy).filter((d): d is string => d !== null).sort()[0]
  const shortNote = short.length === 0 ? 'Nothing to buy' : !first ? 'No order date' : first <= today ? 'Order now' : `Order by ${shortDate(first)}`
  return [
    { label: 'Short', value: short.length, unit: unit(short.length), note: shortNote, warn: short.length > 0 },
    { label: 'Needs checking', value: check.length, unit: unit(check.length), note: check.length === 0 ? 'Everything matched' : 'Not matched, or units differ', warn: check.length > 0 },
    { label: 'Enough in stock', value: ok, unit: unit(ok), note: 'Nothing to do' },
  ]
}
