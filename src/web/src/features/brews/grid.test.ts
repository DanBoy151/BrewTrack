import { describe, expect, it } from 'vitest'
import vectors from '../../../../../tests/shared/date-vectors.json'
import { isMonday, isoWeekOf } from '../../shared/isoWeek'
import {
  addMonths,
  blockLabelParts,
  clampedWeekIndexAt,
  indexOfWeek,
  minColumnWidth,
  monthSpans,
  rangeFor,
  rangeLabel,
  rowIndexAt,
  shiftAnchor,
  weekAtIndex,
  weekIndexAt,
  weekNumberLabel,
} from './grid'

describe('the 12-week range', () => {
  it('starts four weeks before the current week, so today is about a third of the way in', () => {
    const range = rangeFor('12w', '2026-11-18')   // a Wednesday in the week of Monday 16 November

    expect(range).toEqual({ from: '2026-10-19', to: '2027-01-04', weekCount: 12 })
    expect(indexOfWeek(range, '2026-11-16')).toBe(4)
  })

  it('always shows 12 Mondays, and crosses the ISO year boundary with W53 then W01', () => {
    const range = rangeFor('12w', '2026-11-18')
    const labels = Array.from({ length: range.weekCount }, (_, i) => weekNumberLabel(weekAtIndex(range, i)))

    expect(labels).toEqual(['W43', 'W44', 'W45', 'W46', 'W47', 'W48', 'W49', 'W50', 'W51', 'W52', 'W53', 'W01'])
  })

  it('steps by four weeks', () => {
    expect(shiftAnchor('12w', '2026-11-18', 1)).toBe('2026-12-16')
    expect(shiftAnchor('12w', '2026-11-18', -1)).toBe('2026-10-21')
  })
})

describe('the calendar-aligned ranges', () => {
  it('month shows the weeks touching the month', () => {
    // November 2026 starts on a Sunday and ends on a Monday: 26 Oct to 30 Nov is 6 weeks.
    expect(rangeFor('month', '2026-11-18')).toEqual({ from: '2026-10-26', to: '2026-11-30', weekCount: 6 })
    // February 2027 starts on a Monday and ends on a Sunday: exactly 4 weeks.
    expect(rangeFor('month', '2027-02-10')).toEqual({ from: '2027-02-01', to: '2027-02-22', weekCount: 4 })
  })

  it('quarter covers the quarter that holds the anchor', () => {
    const range = rangeFor('quarter', '2026-11-18')   // Q4: 1 Oct to 31 Dec

    expect(range.from).toBe('2026-09-28')
    expect(range.to).toBe('2026-12-28')
    expect(range.weekCount).toBe(14)
  })

  it('half-year and year start in January or July and reach the last week of the period', () => {
    expect(rangeFor('half_year', '2026-11-18')).toMatchObject({ from: '2026-06-29', to: '2026-12-28' })
    expect(rangeFor('half_year', '2026-03-02')).toMatchObject({ from: '2025-12-29', to: '2026-06-29' })
    expect(rangeFor('year', '2026-11-18')).toMatchObject({ from: '2025-12-29', to: '2026-12-28' })
  })

  it('every range starts and ends on a Monday', () => {
    for (const kind of ['12w', 'month', 'quarter', 'half_year', 'year'] as const) {
      for (const v of vectors.dates) {
        const range = rangeFor(kind, v.date)
        expect(isMonday(range.from), `${kind} from for ${v.date}`).toBe(true)
        expect(isMonday(range.to), `${kind} to for ${v.date}`).toBe(true)
        expect(range.weekCount).toBeGreaterThanOrEqual(4)
      }
    }
  })

  it('the year range covers every week that touches the calendar year', () => {
    // 1 January 2027 is a Friday, so the first column is the Monday before it, in 2026's last ISO week.
    const range = rangeFor('year', '2027-06-01')

    expect(range.from).toBe('2026-12-28')
    expect(range.to).toBe('2027-12-27')
    expect(range.weekCount).toBe(53)
    expect(weekNumberLabel(range.from)).toBe('W53')
    expect(rangeFor('year', '2026-06-01').weekCount).toBe(53)
  })

  it('previous and next move by a month, a quarter, a half-year and a year', () => {
    expect(shiftAnchor('month', '2026-11-18', 1)).toBe('2026-12-01')
    expect(shiftAnchor('month', '2026-01-31', -1)).toBe('2025-12-01')   // no 31 December problem
    expect(shiftAnchor('quarter', '2026-11-18', 1)).toBe('2027-02-01')
    expect(rangeFor('quarter', shiftAnchor('quarter', '2026-11-18', 1)).from).toBe('2026-12-28')   // Q1 2027
    expect(rangeFor('half_year', shiftAnchor('half_year', '2026-11-18', 1)).from).toBe('2026-12-28')
    expect(shiftAnchor('year', '2026-11-18', -1)).toBe('2025-11-01')
  })

  it('adds months across a year end', () => {
    expect(addMonths('2026-11-01', 2)).toBe('2027-01-01')
    expect(addMonths('2026-01-01', -1)).toBe('2025-12-01')
  })
})

describe('labels and widths', () => {
  it('labels a span of months', () => {
    expect(rangeLabel(rangeFor('12w', '2026-11-18'))).toBe('Oct 2026 – Jan 2027')
    expect(rangeLabel({ from: '2026-11-02', to: '2026-11-23', weekCount: 4 })).toBe('Nov 2026')
  })

  it('narrows columns as the range widens', () => {
    expect(['12w', 'month', 'quarter', 'half_year', 'year'].map((k) => minColumnWidth(k as never))).toEqual([64, 64, 48, 32, 20])
    expect(minColumnWidth('12w', true)).toBe(56)
  })

  it('prints style and duration only on the two shortest ranges', () => {
    expect(blockLabelParts('12w')).toEqual({ style: true, duration: true })
    expect(blockLabelParts('quarter')).toEqual({ style: false, duration: false })
  })
})

describe('pixels to weeks and rows', () => {
  const geometry = {
    left: 100,
    columnWidth: 50,
    weekCount: 12,
    rows: [
      { top: 0, bottom: 60 },
      { top: 60, bottom: 150 },
      { top: 150, bottom: 210 },
    ],
  }

  it('finds the week column under an x position', () => {
    expect(weekIndexAt(100, geometry)).toBe(0)
    expect(weekIndexAt(149, geometry)).toBe(0)
    expect(weekIndexAt(150, geometry)).toBe(1)
    expect(weekIndexAt(699, geometry)).toBe(11)
  })

  it('is null outside the columns', () => {
    expect(weekIndexAt(99, geometry)).toBeNull()
    expect(weekIndexAt(700, geometry)).toBeNull()
  })

  it('clamps while dragging beyond the sides', () => {
    expect(clampedWeekIndexAt(-500, geometry)).toBe(0)
    expect(clampedWeekIndexAt(5000, geometry)).toBe(11)
    expect(clampedWeekIndexAt(320, geometry)).toBe(4)
  })

  it('finds the row even when rows are different heights', () => {
    expect(rowIndexAt(0, geometry)).toBe(0)
    expect(rowIndexAt(59, geometry)).toBe(0)
    expect(rowIndexAt(60, geometry)).toBe(1)
    expect(rowIndexAt(149, geometry)).toBe(1)
    expect(rowIndexAt(150, geometry)).toBe(2)
    expect(rowIndexAt(210, geometry)).toBeNull()
    expect(rowIndexAt(-1, geometry)).toBeNull()
  })

  it('converts between a week index and a Monday, in both directions, at each range', () => {
    for (const kind of ['12w', 'month', 'quarter', 'half_year', 'year'] as const) {
      const range = rangeFor(kind, '2026-11-18')
      for (let i = 0; i < range.weekCount; i++) {
        expect(indexOfWeek(range, weekAtIndex(range, i))).toBe(i)
      }
    }
  })

  it('gives indexes outside the range for brews that start or end out of view', () => {
    const range = rangeFor('12w', '2026-11-18')

    expect(indexOfWeek(range, '2026-10-05')).toBe(-2)
    expect(indexOfWeek(range, '2027-02-01')).toBe(15)
  })
})

describe('the header', () => {
  const weeks = (starts: string[]) =>
    starts.map((weekStart) => ({ weekStart, month: weekStart.slice(0, 7) }))

  it('groups weeks by month, with the year on the first and wherever it changes', () => {
    const spans = monthSpans(weeks(['2026-11-23', '2026-11-30', '2026-12-07', '2026-12-14', '2026-12-21', '2026-12-28', '2027-01-04', '2027-01-11']))

    expect(spans.map((s) => [s.label, s.start, s.span])).toEqual([
      ['Nov 2026', 0, 2],
      ['Dec', 2, 4],
      ['Jan 2027', 6, 2],
    ])
  })

  it('labels week numbers from the shared ISO helper, including week 53 then week 1', () => {
    for (const v of vectors.dates.filter((d) => d.isMonday)) {
      expect(weekNumberLabel(v.date)).toBe(`W${String(v.isoWeek).padStart(2, '0')}`)
      expect(isoWeekOf(v.date).week).toBe(v.isoWeek)
    }
    expect(weekNumberLabel('2026-12-28')).toBe('W53')
    expect(weekNumberLabel('2027-01-04')).toBe('W01')
  })
})
