import { describe, expect, it } from 'vitest'
import type { Competition } from './competitionsApi'
import { dateSteps, nextDateLine } from './competitionDates'

const competition = (over: Partial<Competition> = {}) =>
  ({
    name: 'Winter Open', brewBy: '2026-11-09', conditionBy: '2026-12-04', shippingDeadline: '2027-01-08', entryDeadline: '2026-12-18',
    judgingDate: null, brewByIsManual: true, conditionByIsManual: false, retiredAt: null, ...over,
  }) as Competition

describe('a competition’s dates', () => {
  it('puts the dates in order and marks what has passed, what is next and what is later', () => {
    expect(dateSteps(competition(), '2026-12-11').map((s) => [s.label, s.state, s.edited])).toEqual([
      ['Brew by', 'done', true],
      ['Condition by', 'done', false],
      ['Entries close', 'next', false],
      ['Ship by', 'later', false],
      ['Judging', 'unset', false],
    ])
  })

  it('counts a date that falls today as the next one', () => {
    expect(dateSteps(competition(), '2026-12-18')[2]).toMatchObject({ label: 'Entries close', state: 'next' })
  })

  it('names the nearest date across competitions, leaving archived ones out', () => {
    const spring = competition({ name: 'Spring Classic', brewBy: '2026-12-12', retiredAt: '2026-12-01T00:00:00Z' })

    expect(nextDateLine([spring, competition()], '2026-12-11')).toBe('Next: Winter Open entries close in 7 days')
    expect(nextDateLine([competition()], '2026-12-18')).toBe('Next: Winter Open entries close today')
    expect(nextDateLine([competition()], '2027-02-01')).toBeUndefined()
  })
})
