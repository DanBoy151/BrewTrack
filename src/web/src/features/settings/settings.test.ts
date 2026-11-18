import { describe, expect, it } from 'vitest'
import { defaultSettings } from '../../test/helpers'
import { changedSettings, isValidTimeZone, validateSettings, type Settings } from './settings'

describe('validateSettings', () => {
  it('accepts the defaults', () => {
    expect(validateSettings(defaultSettings)).toEqual({})
  })

  it.each([
    ['calendar.default_duration_weeks', 0],
    ['calendar.default_duration_weeks', 53],
    ['calendar.default_duration_weeks', 2.5],
    ['sync.interval_minutes', 4],
    ['sync.interval_minutes', 1441],
    ['competition.condition_lead_weeks', -1],
    ['competition.brew_lead_weeks', 27],
    ['notifications.lead_days', 61],
  ] as [keyof Settings, number][])('rejects %s = %s', (key, value) => {
    expect(validateSettings({ [key]: value })[key]).toMatch(/whole number from/)
  })

  it.each([
    ['calendar.default_duration_weeks', 1],
    ['calendar.default_duration_weeks', 52],
    ['sync.interval_minutes', 5],
    ['notifications.lead_days', 0],
  ] as [keyof Settings, number][])('accepts the limit %s = %s', (key, value) => {
    expect(validateSettings({ [key]: value })).toEqual({})
  })

  it('rejects an empty number (an emptied input)', () => {
    expect(validateSettings({ 'sync.interval_minutes': '' as unknown as number })['sync.interval_minutes']).toBeDefined()
  })

  it('rejects an unknown choice for each list', () => {
    const errors = validateSettings({
      'units.system': 'stone' as never,
      'ui.theme': 'blue' as never,
      'calendar.default_range': 'decade' as never,
    })
    expect(Object.keys(errors).sort()).toEqual(['calendar.default_range', 'ui.theme', 'units.system'])
  })

  it('checks the time zone', () => {
    expect(validateSettings({ 'time.zone': 'Australia/Sydney' })).toEqual({})
    expect(validateSettings({ 'time.zone': 'Mars/Olympus' })['time.zone']).toBeDefined()
    expect(validateSettings({ 'time.zone': '' })['time.zone']).toBeDefined()
  })

  it('checks each medal in the points on its own', () => {
    const errors = validateSettings({ 'competition.boty_points': { gold: 3, silver: -1, bronze: 1.5 } })

    expect(Object.keys(errors).sort()).toEqual(['competition.boty_points.bronze', 'competition.boty_points.silver'])
  })

  it('only checks the settings it is given', () => {
    expect(validateSettings({})).toEqual({})
  })
})

describe('isValidTimeZone', () => {
  it('knows real zones and rejects nonsense', () => {
    expect(isValidTimeZone('UTC')).toBe(true)
    expect(isValidTimeZone('Europe/London')).toBe(true)
    expect(isValidTimeZone('Not/AZone')).toBe(false)
    expect(isValidTimeZone('   ')).toBe(false)
  })
})

describe('changedSettings', () => {
  it('is empty when nothing changed', () => {
    expect(changedSettings(defaultSettings, structuredClone(defaultSettings))).toEqual({})
  })

  it('contains only what differs', () => {
    const draft = structuredClone(defaultSettings)
    draft['units.system'] = 'imperial'
    draft['sync.interval_minutes'] = 60

    expect(changedSettings(defaultSettings, draft)).toEqual({ 'units.system': 'imperial', 'sync.interval_minutes': 60 })
  })

  it('treats a changed medal as a change to the whole points setting', () => {
    const draft = structuredClone(defaultSettings)
    draft['competition.boty_points'].gold = 5

    expect(changedSettings(defaultSettings, draft)).toEqual({ 'competition.boty_points': { gold: 5, silver: 2, bronze: 1 } })
  })
})
