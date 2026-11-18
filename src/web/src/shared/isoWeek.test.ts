import { describe, expect, it } from 'vitest'
import vectors from '../../../../tests/shared/date-vectors.json'
import { addWeeks, isMonday, isoWeekOf, mondayOf, mondayOfIsoWeek, weekLabel, weeksInYear } from './isoWeek'

// The backend tests read the same file, so the two implementations cannot disagree.

describe('ISO week helper, against the shared vectors', () => {
  it.each(vectors.dates)('$date is $label (Monday $monday)', (v) => {
    expect(isoWeekOf(v.date)).toEqual({ year: v.isoYear, week: v.isoWeek })
    expect(weekLabel(v.date)).toBe(v.label)
    expect(mondayOf(v.date)).toBe(v.monday)
    expect(isMonday(v.date)).toBe(v.isMonday)
  })

  it.each(vectors.weeksInYear)('$isoYear has $weeks weeks', (v) => {
    expect(weeksInYear(v.isoYear)).toBe(v.weeks)
  })

  it.each(vectors.addWeeks)('$from plus $weeks weeks is $result', (v) => {
    expect(addWeeks(v.from, v.weeks)).toBe(v.result)
  })

  it.each(vectors.fromIso)('week $isoWeek of $isoYear starts on $monday', (v) => {
    expect(mondayOfIsoWeek(v.isoYear, v.isoWeek)).toBe(v.monday)
  })
})

describe('ISO week helper, edge cases', () => {
  it('puts 2027-01-01 in week 53 of 2026 and 2027-01-04 in week 1 of 2027', () => {
    expect(weekLabel('2027-01-01')).toBe('2026-W53')
    expect(weekLabel('2027-01-04')).toBe('2027-W01')
  })

  it('gives every day of a week the same Monday and label', () => {
    const week = ['2026-12-28', '2026-12-29', '2026-12-30', '2026-12-31', '2027-01-01', '2027-01-02', '2027-01-03']
    for (const day of week) {
      expect(mondayOf(day)).toBe('2026-12-28')
      expect(weekLabel(day)).toBe('2026-W53')
    }
  })

  it('crosses a year boundary when adding weeks', () => {
    expect(addWeeks('2026-12-28', 1)).toBe('2027-01-04')
    expect(addWeeks('2027-01-04', -1)).toBe('2026-12-28')
  })

  it('handles a leap day', () => {
    expect(weekLabel('2020-02-29')).toBe('2020-W09')
    expect(addWeeks('2020-02-24', 1)).toBe('2020-03-02')
  })

  it('rejects input that is not a real date', () => {
    expect(() => isoWeekOf('2026-02-30')).toThrow('Not a real calendar date')
    expect(() => isoWeekOf('18/11/2026')).toThrow('YYYY-MM-DD')
  })

  it('does not depend on the time zone of the machine', () => {
    // All arithmetic is in UTC, so a daylight saving change cannot move a date.
    expect(addWeeks('2026-10-26', 1)).toBe('2026-11-02')
    expect(addWeeks('2026-03-23', 1)).toBe('2026-03-30')
  })
})
