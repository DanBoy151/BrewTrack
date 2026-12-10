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
