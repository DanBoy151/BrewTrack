/**
 * Display conversion between metric and imperial. The API always sends metric (litres, grams, degrees Celsius);
 * conversion happens only here, for display (Architecture, section 6.3). Imperial means US units: US gallons,
 * ounces and pounds, degrees Fahrenheit.
 */

export type UnitSystem = 'metric' | 'imperial'

export interface Measure {
  value: number
  unit: string
}

const LITRES_PER_US_GALLON = 3.785411784
const GRAMS_PER_OUNCE = 28.349523125
const GRAMS_PER_POUND = 453.59237

/** Rounds half away from zero to a number of decimals (avoids the 1.005 floating point trap). */
export function round(value: number, decimals: number): number {
  const magnitude = Math.abs(value)
  // Shifting the decimal point as text avoids 1.005 * 100 being 100.49999999999999.
  const text = String(magnitude)
  const rounded = text.includes('e')
    ? Math.round(magnitude * 10 ** decimals) / 10 ** decimals
    : Number(`${Math.round(Number(`${text}e${decimals}`))}e-${decimals}`)
  return value < 0 ? -rounded : rounded
}

export function volume(litres: number, system: UnitSystem): Measure {
  return system === 'metric'
    ? { value: round(litres, 1), unit: 'L' }
    : { value: round(litres / LITRES_PER_US_GALLON, 2), unit: 'gal' }
}

/** Small amounts stay in grams or ounces; larger ones become kilograms or pounds. */
export function weight(grams: number, system: UnitSystem): Measure {
  if (system === 'metric') {
    return Math.abs(grams) >= 1000
      ? { value: round(grams / 1000, 2), unit: 'kg' }
      : { value: round(grams, 1), unit: 'g' }
  }
  return Math.abs(grams) >= GRAMS_PER_POUND
    ? { value: round(grams / GRAMS_PER_POUND, 2), unit: 'lb' }
    : { value: round(grams / GRAMS_PER_OUNCE, 1), unit: 'oz' }
}

export function temperature(celsius: number, system: UnitSystem): Measure {
  return system === 'metric'
    ? { value: round(celsius, 1), unit: '°C' }
    : { value: round((celsius * 9) / 5 + 32, 1), unit: '°F' }
}

export function formatMeasure(measure: Measure): string {
  // Temperatures read "18.5 °C", everything else "20 L".
  return `${measure.value} ${measure.unit}`
}

export type MeasureKind = 'volume' | 'weight' | 'temperature'

export function measure(kind: MeasureKind, metricValue: number, system: UnitSystem): Measure {
  switch (kind) {
    case 'volume':
      return volume(metricValue, system)
    case 'weight':
      return weight(metricValue, system)
    case 'temperature':
      return temperature(metricValue, system)
  }
}

/** A volume typed in the display unit, back to litres for the API. */
export function volumeToMetric(value: number, system: UnitSystem): number {
  return system === 'metric' ? round(value, 2) : round(value * LITRES_PER_US_GALLON, 2)
}

/** Litres as the number to show in an input in the display unit, and that unit's name. */
export function volumeForInput(litres: number, system: UnitSystem): { value: number; unit: string } {
  return system === 'metric'
    ? { value: round(litres, 2), unit: 'L' }
    : { value: round(litres / LITRES_PER_US_GALLON, 2), unit: 'gal' }
}
