import { describe, expect, it } from 'vitest'
import { dashboardFixture } from '../../test/dashboardMock'
import { isLow, stats, timeline, todayLine } from './homeSummary'

describe('what the home screen works out', () => {
  it('words the date with its ISO week', () => {
    expect(todayLine('2026-12-31')).toBe('Thursday 31 December · Week 53')
    expect(todayLine('2027-01-04')).toBe('Monday 4 January · Week 1')
  })

  it('calls a keg low from a quarter left, and never when the volume is unknown', () => {
    expect(isLow(4.75, 19)).toBe(true)
    expect(isLow(4.8, 19)).toBe(false)
    expect(isLow(null, 19)).toBe(false)
  })

  it('places brews in week columns, cut off at the edges of the five weeks', () => {
    const d = dashboardFixture()
    const [brew] = d.calendar.data!.brews
    d.calendar.data!.brews = [
      { ...brew, id: 'before', startWeek: '2026-11-02', endWeek: '2026-11-23' },
      { ...brew, id: 'after', startWeek: '2026-12-07', endWeek: '2027-01-04' },
      { ...brew, id: 'gone', startWeek: '2026-10-05', endWeek: '2026-10-26' },
    ]

    const [row] = timeline(d).rows

    expect(row.brews.map((b) => [b.id, b.column, b.span, b.planned])).toEqual([
      ['before', 0, 1, false],
      ['after', 3, 2, true],
    ])
  })

  it('stacks brews that overlap on separate lines', () => {
    const d = dashboardFixture()
    const [brew] = d.calendar.data!.brews
    d.calendar.data!.brews = [brew, { ...brew, id: 'b9', startWeek: '2026-11-23', endWeek: '2026-12-07' }]

    const [row] = timeline(d).rows

    expect(row.lanes).toBe(2)
    expect(row.brews.map((b) => b.lane)).toEqual([0, 1])
  })

  it('ties a batch to its brew from either side', () => {
    const d = dashboardFixture()
    d.batches.data!.batches[1].batch.brewId = 'b1'

    const model = timeline(d)

    expect(model.rows[0].brews[0].batch?.batch.name).toBe('Dunkel')
    expect(model.unlinked.map((b) => b.batch.name)).toEqual(['Hazy IPA'])
  })

  it('does not count a brew marked done as filling its vessel', () => {
    const d = dashboardFixture()
    d.calendar.data!.brews[0].isDone = true

    expect(stats(d)[1]).toMatchObject({ value: 0, note: 'Fermzilla is free' })
  })
})
