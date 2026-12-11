import { describe, expect, it } from 'vitest'
import type { GridRow } from './kegsApi'
import { kegSummary, matchesFilter } from './kegSummary'

function row(name: string, state: Partial<Pick<GridRow, 'onTap' | 'loan' | 'current'>> & { retired?: boolean } = {}): GridRow {
  const { retired, ...rest } = state
  return { keg: { id: name, name, retiredAt: retired ? '2026-01-01T00:00:00Z' : null }, onTap: null, loan: null, current: null, cells: [], ...rest } as unknown as GridRow
}

const beer = { fillId: 'f', beer: 'Stout', colour: null, filledWeek: '2026-11-16' }
const tap = { tapId: 't', tapName: 'Tap 1', fillId: 'f' }
const loan = (overdue: boolean) => ({ id: 'l', borrower: 'Sam', dateOut: '2026-11-01', expectedReturn: '2026-11-10', overdue })

const rows = [
  row('On tap', { onTap: tap, current: beer }),
  row('Full', { current: beer }),
  row('Empty'),
  row('Lent', { loan: loan(true), current: beer }),
  row('Old', { retired: true }),
]

describe('sorting the kegs', () => {
  it.each([
    ['all', ['On tap', 'Full', 'Empty', 'Lent', 'Old']],
    ['onTap', ['On tap']],
    ['full', ['Full']],
    ['empty', ['Empty']],
    ['loaned', ['Lent']],
  ] as const)('shows the kegs that are %s', (filter, expected) => {
    expect(rows.filter((r) => matchesFilter(r, filter)).map((r) => r.keg.name)).toEqual(expected)
  })

  it('counts each state once, leaves retired kegs out, and flags an overdue loan', () => {
    expect(kegSummary(rows).map((t) => [t.label, t.value, t.note])).toEqual([
      ['On tap', 1, 'On tap'],
      ['Full and ready', 1, 'Full'],
      ['Empty', 1, 'Empty'],
      ['Loaned out', 1, '1 overdue'],
    ])
  })

  it('names only the first few of a long list', () => {
    const many = ['A', 'B', 'C', 'D', 'E'].map((n) => row(n))

    expect(kegSummary(many)[2].note).toBe('A, B, C and 2 more')
  })
})
