import { screen } from '@testing-library/vue'
import { describe, expect, it } from 'vitest'
import { defineComponent, h } from 'vue'
import { loadSettings, mockApi, renderWithApp } from '../../test/helpers'
import UnitDisplay from './UnitDisplay.vue'

function host(kind: 'volume' | 'weight' | 'temperature', value: number) {
  return defineComponent({ render: () => h(UnitDisplay, { kind, value }) })
}

describe('UnitDisplay', () => {
  it('shows metric until the settings say otherwise', async () => {
    await renderWithApp(host('volume', 20))
    expect(screen.getByText('20 L')).toBeInTheDocument()
  })

  it('shows the metric value when the setting is metric', async () => {
    mockApi({ 'units.system': 'metric' })
    await renderWithApp(host('weight', 5500))
    await loadSettings()
    expect(await screen.findByText('5.5 kg')).toBeInTheDocument()
  })

  it('converts to imperial and keeps the metric value as a tooltip', async () => {
    mockApi({ 'units.system': 'imperial' })
    await renderWithApp(host('volume', 18.92706))
    await loadSettings()
    const shown = await screen.findByText('5 gal')
    expect(shown).toHaveAttribute('title', '18.9 L')
  })

  it('converts temperatures', async () => {
    mockApi({ 'units.system': 'imperial' })
    await renderWithApp(host('temperature', 20))
    await loadSettings()
    expect(await screen.findByText('68 °F')).toBeInTheDocument()
  })
})
