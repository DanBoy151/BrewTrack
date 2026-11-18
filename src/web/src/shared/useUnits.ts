import { computed } from 'vue'
import { useSettingsStore } from '../features/settings/settingsStore'
import { formatMeasure, measure, type MeasureKind, type UnitSystem } from './units'

/** The unit system from the settings (metric until they have loaded), and display helpers that follow it. */
export function useUnits() {
  const store = useSettingsStore()
  const system = computed<UnitSystem>(() => store.settings?.['units.system'] ?? 'metric')

  function format(kind: MeasureKind, metricValue: number): string {
    return formatMeasure(measure(kind, metricValue, system.value))
  }

  return { system, format }
}
