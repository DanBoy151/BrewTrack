import { describe, expect, it } from 'vitest'
import { formatMeasure, measure, round, temperature, volume, weight } from './units'

describe('round', () => {
  it('rounds half away from zero without the floating point trap', () => {
    expect(round(1.005, 2)).toBe(1.01)
    expect(round(2.5, 0)).toBe(3)
    expect(round(-2.5, 0)).toBe(-3)
    expect(round(0, 2)).toBe(0)
  })
})

describe('volume', () => {
  it('shows litres in metric', () => {
    expect(volume(20, 'metric')).toEqual({ value: 20, unit: 'L' })
    expect(volume(19.96, 'metric')).toEqual({ value: 20, unit: 'L' })
  })

  it('converts to US gallons in imperial', () => {
    expect(volume(18.92706, 'imperial')).toEqual({ value: 5, unit: 'gal' })
    expect(volume(0, 'imperial')).toEqual({ value: 0, unit: 'gal' })
  })
})

describe('weight', () => {
  it('keeps small amounts in grams and uses kilograms from 1000 g', () => {
    expect(weight(28, 'metric')).toEqual({ value: 28, unit: 'g' })
    expect(weight(999.9, 'metric')).toEqual({ value: 999.9, unit: 'g' })
    expect(weight(1000, 'metric')).toEqual({ value: 1, unit: 'kg' })
    expect(weight(5500, 'metric')).toEqual({ value: 5.5, unit: 'kg' })
  })

  it('uses ounces below a pound and pounds from there', () => {
    expect(weight(28.349523125, 'imperial')).toEqual({ value: 1, unit: 'oz' })
    expect(weight(100, 'imperial')).toEqual({ value: 3.5, unit: 'oz' })
    expect(weight(453.59237, 'imperial')).toEqual({ value: 1, unit: 'lb' })
    expect(weight(5000, 'imperial')).toEqual({ value: 11.02, unit: 'lb' })
  })
})

describe('temperature', () => {
  it('converts Celsius to Fahrenheit', () => {
    expect(temperature(18.5, 'metric')).toEqual({ value: 18.5, unit: '°C' })
    expect(temperature(0, 'imperial')).toEqual({ value: 32, unit: '°F' })
    expect(temperature(100, 'imperial')).toEqual({ value: 212, unit: '°F' })
    expect(temperature(-40, 'imperial')).toEqual({ value: -40, unit: '°F' })
  })
})

describe('measure and formatMeasure', () => {
  it('dispatches on the kind of measure', () => {
    expect(measure('volume', 20, 'metric').unit).toBe('L')
    expect(measure('weight', 20, 'metric').unit).toBe('g')
    expect(measure('temperature', 20, 'metric').unit).toBe('°C')
  })

  it('formats as value then unit', () => {
    expect(formatMeasure(volume(20, 'metric'))).toBe('20 L')
    expect(formatMeasure(weight(5500, 'metric'))).toBe('5.5 kg')
    expect(formatMeasure(temperature(18.5, 'imperial'))).toBe('65.3 °F')
  })
})
