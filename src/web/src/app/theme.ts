import { defineStore } from 'pinia'
import { computed, ref, watchEffect } from 'vue'
import { THEME_ORDER, type ThemePreference } from '../features/settings/settings'
import { useSettingsStore } from '../features/settings/settingsStore'

export type EffectiveTheme = 'light' | 'dark'

/**
 * Light, dark, or follow the system (Architecture, section 7). The choice is the ui.theme setting. The result is
 * written to the data-theme attribute on the root element, where the CSS tokens switch on it.
 */
export const useThemeStore = defineStore('theme', () => {
  const settings = useSettingsStore()
  const query = typeof matchMedia === 'function' ? matchMedia('(prefers-color-scheme: dark)') : null
  const systemPrefersDark = ref(query?.matches ?? false)

  const preference = computed<ThemePreference>(() => settings.settings?.['ui.theme'] ?? 'system')
  const effective = computed<EffectiveTheme>(() =>
    preference.value === 'system' ? (systemPrefersDark.value ? 'dark' : 'light') : preference.value,
  )

  query?.addEventListener('change', (event) => {
    systemPrefersDark.value = event.matches
  })

  watchEffect(() => {
    document.documentElement.dataset.theme = effective.value
  })

  /** Cycles system, light, dark and saves the choice. */
  async function toggle(): Promise<void> {
    const next = THEME_ORDER[(THEME_ORDER.indexOf(preference.value) + 1) % THEME_ORDER.length]
    await settings.update({ 'ui.theme': next })
  }

  return { preference, effective, toggle }
})
