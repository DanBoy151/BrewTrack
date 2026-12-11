import type { GridRow } from './kegsApi'

/** What the keg screen says about the kegs as they are now, whatever weeks the grid is showing. Pure. */

export type KegFilter = 'all' | 'onTap' | 'full' | 'empty' | 'loaned'

export const KEG_FILTERS: readonly { value: KegFilter; label: string }[] = [
  { value: 'all', label: 'All' },
  { value: 'onTap', label: 'On tap' },
  { value: 'full', label: 'Full' },
  { value: 'empty', label: 'Empty' },
  { value: 'loaned', label: 'Loaned' },
]

/** Full means filled and ready to pour: not on a tap, not out on loan. A retired keg is only listed under "All". */
export function matchesFilter(row: GridRow, filter: KegFilter): boolean {
  if (filter === 'all') return true
  if (row.keg.retiredAt) return false
  if (filter === 'onTap') return !!row.onTap
  if (filter === 'loaned') return !!row.loan
  if (row.onTap || row.loan) return false
  return filter === 'full' ? !!row.current : !row.current
}

export interface KegStat {
  label: string
  value: number
  unit: string
  note: string
  warn?: boolean
}

const unit = (n: number) => (n === 1 ? 'keg' : 'kegs')

/** A few names, then how many more, so a big cellar does not stretch its tile. */
function names(rows: GridRow[], none: string): string {
  if (rows.length === 0) return none
  const shown = rows.slice(0, 3).map((r) => r.keg.name).join(', ')
  return rows.length > 3 ? `${shown} and ${rows.length - 3} more` : shown
}

export function kegSummary(rows: GridRow[]): KegStat[] {
  const of = (filter: KegFilter) => rows.filter((r) => !r.keg.retiredAt && matchesFilter(r, filter))
  const onTap = of('onTap')
  const full = of('full')
  const empty = of('empty')
  const loaned = of('loaned')
  const overdue = loaned.filter((r) => r.loan!.overdue).length
  return [
    { label: 'On tap', value: onTap.length, unit: unit(onTap.length), note: names(onTap, 'Nothing on tap') },
    { label: 'Full and ready', value: full.length, unit: unit(full.length), note: names(full, 'None waiting') },
    { label: 'Empty', value: empty.length, unit: unit(empty.length), note: names(empty, 'None to fill') },
    {
      label: 'Loaned out', value: loaned.length, unit: unit(loaned.length),
      note: overdue > 0 ? `${overdue} overdue` : names(loaned, 'None out'), warn: overdue > 0,
    },
  ]
}
