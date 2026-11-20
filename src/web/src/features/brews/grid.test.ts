import { describe, expect, it } from 'vitest'
import vectors from '../../../../../tests/shared/date-vectors.json'
import { isMonday, isoWeekOf } from '../../shared/isoWeek'
import {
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

  it('steps by one week', () => {
    expect(shiftAnchor('12w', '2026-11-18', 1)).toBe('2026-11-25')
    expect(shiftAnchor('12w', '2026-11-18', -1)).toBe('2026-11-11')
  })
})

describe('the other ranges', () => {
  it('each shows a fixed number of weeks with the current week near the start', () => {
    const counts = { month: 5, quarter: 13, half_year: 26, year: 52 } as const
    for (const [kind, weeks] of Object.entries(counts)) {
      const range = rangeFor(kind as keyof typeof counts, '2026-11-18')
      expect(range.weekCount, kind).toBe(weeks)
      expect(indexOfWeek(range, '2026-11-16'), kind).toBeGreaterThanOrEqual(1)
      expect(indexOfWeek(range, '2026-11-16'), kind).toBeLessThan(weeks / 2)
    }
    expect(rangeFor('quarter', '2026-11-18')).toEqual({ from: '2026-10-19', to: '2027-01-11', weekCount: 13 })
  })

  it('every range starts and ends on a Monday', () => {
    for (const kind of ['12w', 'month', 'quarter', 'half_year', 'year'] as const) {
      for (const v of vectors.dates) {
        const range = rangeFor(kind, v.date)
        expect(isMonday(range.from), `${kind} from for ${v.date}`).toBe(true)
        expect(isMonday(range.to), `${kind} to for ${v.date}`).toBe(true)
      }
    }
  })

  it('previous and next move one week on every range, and the window slides with it', () => {
    for (const kind of ['12w', 'month', 'quarter', 'half_year', 'year'] as const) {
      const here = rangeFor(kind, '2026-11-18')
      const next = rangeFor(kind, shiftAnchor(kind, '2026-11-18', 1))
      const back = rangeFor(kind, shiftAnchor(kind, '2026-11-18', -1))
      expect(next.from, kind).toBe(weekAfter(here.from))
      expect(weekAfter(back.from), kind).toBe(here.from)
    }
  })
})

function weekAfter(monday: string): string {
  return new Date(Date.parse(`${monday}T00:00:00Z`) + 7 * 86_400_000).toISOString().slice(0, 10)
}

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
