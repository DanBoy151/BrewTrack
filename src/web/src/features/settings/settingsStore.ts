import { defineStore } from 'pinia'
import { ref } from 'vue'
import { api } from '../../shared/api/client'
import type { Settings } from './settings'

export const useSettingsStore = defineStore('settings', () => {
  const settings = ref<Settings | null>(null)
  const loading = ref(false)

  async function load(): Promise<void> {
    loading.value = true
    try {
      settings.value = (await api.settings()) as unknown as Settings
    } finally {
      loading.value = false
    }
  }

  /** Saves the given changes as one command and keeps the values the server returns. */
  async function update(changes: Partial<Settings>): Promise<void> {
    settings.value = (await api.patchSettings(changes)) as unknown as Settings
  }

  return { settings, loading, load, update }
})
