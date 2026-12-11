/** The settings the app knows, and the same validation rules the API applies (Data Model, section 3.1). */

export type UnitsSystem = 'metric' | 'imperial'
export type ThemePreference = 'system' | 'light' | 'dark'
export type CalendarRange = '12w' | 'month' | 'quarter' | 'half_year' | 'year'

export interface BotyPoints {
  gold: number
  silver: number
  bronze: number
}

export interface Settings {
  'units.system': UnitsSystem
  'ui.theme': ThemePreference
  'time.zone': string
  'calendar.default_range': CalendarRange
  'calendar.default_duration_weeks': number
  'sync.interval_minutes': number
  'competition.condition_lead_weeks': number
  'competition.brew_lead_weeks': number
  'competition.boty_points': BotyPoints
  'notifications.lead_days': number
  'planning.order_lead_weeks': number
}

export type SettingKey = keyof Settings

export const THEME_ORDER: ThemePreference[] = ['system', 'light', 'dark']

export const UNIT_OPTIONS: { value: UnitsSystem; label: string }[] = [
  { value: 'metric', label: 'Metric (litres, grams, °C)' },
  { value: 'imperial', label: 'Imperial (US gallons, ounces, °F)' },
]

export const THEME_OPTIONS: { value: ThemePreference; label: string }[] = [
  { value: 'system', label: 'Follow the system' },
  { value: 'light', label: 'Light' },
  { value: 'dark', label: 'Dark' },
]

export const RANGE_OPTIONS: { value: CalendarRange; label: string }[] = [
  { value: '12w', label: '12 weeks' },
  { value: 'month', label: 'Month' },
  { value: 'quarter', label: 'Quarter' },
  { value: 'half_year', label: 'Half year' },
  { value: 'year', label: 'Year' },
]

/** A whole number within limits, as the API requires. */
interface IntRule {
  min: number
  max: number
}

const INT_RULES: Partial<Record<SettingKey, IntRule>> = {
  'calendar.default_duration_weeks': { min: 1, max: 52 },
  'sync.interval_minutes': { min: 5, max: 1440 },
  'competition.condition_lead_weeks': { min: 0, max: 26 },
  'competition.brew_lead_weeks': { min: 0, max: 26 },
  'notifications.lead_days': { min: 0, max: 60 },
  'planning.order_lead_weeks': { min: 0, max: 26 },
}

function isWholeNumber(value: unknown): value is number {
  return typeof value === 'number' && Number.isInteger(value)
}

export function isValidTimeZone(zone: string): boolean {
  if (!zone.trim()) return false
  try {
    new Intl.DateTimeFormat('en', { timeZone: zone })
    return true
  } catch {
    return false
  }
}

/** Returns a message per invalid field, keyed by setting key (and "competition.boty_points.gold" and so on). */
export function validateSettings(draft: Partial<Settings>): Record<string, string> {
  const errors: Record<string, string> = {}

  for (const [key, rule] of Object.entries(INT_RULES) as [SettingKey, IntRule][]) {
    if (!(key in draft)) continue
    const value = draft[key]
    if (!isWholeNumber(value) || value < rule.min || value > rule.max) {
      errors[key] = `Must be a whole number from ${rule.min} to ${rule.max}.`
    }
  }

  if ('units.system' in draft && !UNIT_OPTIONS.some((o) => o.value === draft['units.system'])) {
    errors['units.system'] = 'Choose metric or imperial.'
  }
  if ('ui.theme' in draft && !THEME_OPTIONS.some((o) => o.value === draft['ui.theme'])) {
    errors['ui.theme'] = 'Choose a theme.'
  }
  if ('calendar.default_range' in draft && !RANGE_OPTIONS.some((o) => o.value === draft['calendar.default_range'])) {
    errors['calendar.default_range'] = 'Choose a range.'
  }
  if ('time.zone' in draft && !isValidTimeZone(draft['time.zone'] ?? '')) {
    errors['time.zone'] = 'Must be a time zone such as Australia/Sydney or UTC.'
  }
  if ('competition.boty_points' in draft) {
    const points = draft['competition.boty_points']
    for (const medal of ['gold', 'silver', 'bronze'] as const) {
      const value = points?.[medal]
      if (!isWholeNumber(value) || value < 0) {
        errors[`competition.boty_points.${medal}`] = 'Must be a whole number of zero or more.'
      }
    }
  }
  return errors
}

/** Only the settings whose value differs from the saved ones, so a save never rewrites what you did not touch. */
export function changedSettings(saved: Settings, draft: Settings): Partial<Settings> {
  const changes: Record<string, unknown> = {}
  for (const key of Object.keys(draft) as SettingKey[]) {
    if (JSON.stringify(draft[key]) !== JSON.stringify(saved[key])) changes[key] = draft[key]
  }
  return changes as Partial<Settings>
}
