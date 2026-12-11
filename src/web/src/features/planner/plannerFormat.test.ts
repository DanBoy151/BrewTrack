import { describe, expect, it } from 'vitest'
import type { PlanRow } from './plannerApi'
import { planSummary } from './plannerFormat'

const row = (status: string, orderBy: string | null = null) => ({ status, orderBy }) as PlanRow

describe('the planner’s headline numbers', () => {
  it('counts what is short, what needs checking and what is covered, with the first date to order by', () => {
    const rows = [row('short', '2026-12-21'), row('short', '2026-12-14'), row('unmatched'), row('units_differ'), row('ok')]

    expect(planSummary(rows, '2026-12-11').map((t) => [t.label, t.value, t.note])).toEqual([
      ['Short', 2, 'Order by 14 Dec'],
      ['Needs checking', 2, 'Not matched, or units differ'],
      ['Enough in stock', 1, 'Nothing to do'],
    ])
  })

  it('says to order now once the date has arrived, and that there is nothing to buy otherwise', () => {
    expect(planSummary([row('short', '2026-12-01')], '2026-12-11')[0].note).toBe('Order now')
    expect(planSummary([row('ok')], '2026-12-11')[0]).toMatchObject({ note: 'Nothing to buy', warn: false })
  })
})
