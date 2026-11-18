import { describe, expect, it } from 'vitest'
import { DARK_TEXT, LIGHT_TEXT, contrastRatio, luminance, textColourFor } from './contrast'
import { assignLanes, overlappingIds } from './lanes'

describe('lane assignment for overlapping brews', () => {
  it('puts brews that do not overlap in one lane, and an empty row still has one', () => {
    const layout = assignLanes([
      { id: 'a', start: 0, end: 3 },
      { id: 'b', start: 3, end: 5 },   // adjacent, not overlapping
      { id: 'c', start: 8, end: 9 },
    ])

    expect([...layout.lanes.values()]).toEqual([0, 0, 0])
    expect(layout.laneCount).toBe(1)
    expect(assignLanes([]).laneCount).toBe(1)
  })

  it('stacks two overlapping brews in two lanes', () => {
    const layout = assignLanes([
      { id: 'a', start: 0, end: 3 },
      { id: 'b', start: 2, end: 5 },
    ])

    expect(layout.lanes.get('a')).toBe(0)
    expect(layout.lanes.get('b')).toBe(1)
    expect(layout.laneCount).toBe(2)
  })

  it('reuses a lane once it is free, so the row only grows as much as it must', () => {
    const layout = assignLanes([
      { id: 'a', start: 0, end: 4 },
      { id: 'b', start: 1, end: 3 },
      { id: 'c', start: 3, end: 6 },   // lane 1 is free again at week 3
    ])

    expect(layout.lanes.get('c')).toBe(1)
    expect(layout.laneCount).toBe(2)
  })

  it('needs as many lanes as brews that all overlap at once', () => {
    const layout = assignLanes([
      { id: 'a', start: 0, end: 5 },
      { id: 'b', start: 1, end: 5 },
      { id: 'c', start: 2, end: 5 },
    ])

    expect(layout.laneCount).toBe(3)
    expect(new Set(layout.lanes.values()).size).toBe(3)
  })

  it('is stable: the same input in any order gives the same lanes', () => {
    const input = [
      { id: 'b', start: 1, end: 4 },
      { id: 'a', start: 0, end: 3 },
      { id: 'c', start: 2, end: 6 },
    ]

    expect([...assignLanes(input).lanes].sort()).toEqual([...assignLanes([...input].reverse()).lanes].sort())
  })

  it('handles brews that start before the visible range', () => {
    const layout = assignLanes([
      { id: 'a', start: -3, end: 2 },
      { id: 'b', start: 1, end: 4 },
    ])

    expect(layout.laneCount).toBe(2)
  })

  it('uses the id to break ties between brews that start together', () => {
    const layout = assignLanes([
      { id: 'z', start: 0, end: 2 },
      { id: 'a', start: 0, end: 2 },
    ])

    expect(layout.lanes.get('a')).toBe(0)
    expect(layout.lanes.get('z')).toBe(1)
  })
})

describe('which brews overlap', () => {
  it('lists every brew that overlaps another, and not the others', () => {
    const ids = overlappingIds([
      { id: 'a', start: 0, end: 3 },
      { id: 'b', start: 2, end: 4 },
      { id: 'c', start: 4, end: 6 },   // adjacent to b
      { id: 'd', start: 10, end: 12 },
    ])

    expect([...ids].sort()).toEqual(['a', 'b'])
  })

  it('is empty when nothing overlaps', () => {
    expect(overlappingIds([{ id: 'a', start: 0, end: 1 }]).size).toBe(0)
  })
})

describe('block text colour', () => {
  it('computes WCAG luminance and contrast', () => {
    expect(luminance('#000000')).toBeCloseTo(0, 5)
    expect(luminance('#FFFFFF')).toBeCloseTo(1, 5)
    expect(contrastRatio('#000000', '#FFFFFF')).toBeCloseTo(21, 1)
    expect(contrastRatio('#777777', '#777777')).toBeCloseTo(1, 5)
  })

  it('uses near-black on light colours and white on dark ones', () => {
    expect(textColourFor('#F2D45C')).toBe(DARK_TEXT)   // yellow from the palette
    expect(textColourFor('#C9B79C')).toBe(DARK_TEXT)
    expect(textColourFor('#5B3A2E')).toBe(LIGHT_TEXT)  // brown
    expect(textColourFor('#3F6BB5')).toBe(LIGHT_TEXT)  // blue
  })

  it('reaches WCAG AA (4.5:1) for every palette colour', () => {
    const palette = ['#E9A23B', '#F2D45C', '#7DB87F', '#4FA3A5', '#3F6BB5', '#D987A8', '#D9772B', '#A63D2F', '#5B3A2E', '#8A8F98', '#7B5EA7', '#C9B79C']

    for (const colour of palette) {
      expect(contrastRatio(colour, textColourFor(colour)), colour).toBeGreaterThanOrEqual(4.5)
    }
  })

  it('rejects something that is not a colour', () => {
    expect(() => luminance('red')).toThrow()
  })
})
