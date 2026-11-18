import { describe, expect, it } from 'vitest'
import { formatAge } from './format'

const now = new Date('2026-11-18T12:00:00Z')

describe('formatAge', () => {
  it.each([
    ['2026-11-18T11:59:30Z', 'just now'],
    ['2026-11-18T11:59:00Z', '1 minute ago'],
    ['2026-11-18T11:15:00Z', '45 minutes ago'],
    ['2026-11-18T11:00:00Z', '1 hour ago'],
    ['2026-11-18T10:00:00Z', '2 hours ago'],
    ['2026-11-17T12:00:00Z', '1 day ago'],
    ['2026-11-11T12:00:00Z', '7 days ago'],
  ])('%s reads as "%s"', (from, expected) => {
    expect(formatAge(from, now)).toBe(expected)
  })

  it('never reports a negative age for a time slightly in the future', () => {
    expect(formatAge('2026-11-18T12:00:30Z', now)).toBe('just now')
  })
})
