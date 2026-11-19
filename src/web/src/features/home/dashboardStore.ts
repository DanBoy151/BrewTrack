import { defineStore } from 'pinia'
import { ref } from 'vue'
import { dashboardApi, type Dashboard } from './dashboardApi'
import { ApiError } from '../../shared/api/errors'

/**
 * The home screen's data. It is read-only: nothing here writes. A failure of the whole request keeps the last good copy on the screen
 * (and says so), while a failure of one widget arrives inside the response and is shown by that widget alone.
 */
export const useDashboardStore = defineStore('dashboard', () => {
  const dashboard = ref<Dashboard | null>(null)
  const loading = ref(false)
  /** Set when the last request failed outright. The previous copy, if any, is still in `dashboard`. */
  const error = ref<string | null>(null)

  async function load(): Promise<void> {
    loading.value = true
    try {
      dashboard.value = await dashboardApi.get()
      error.value = null
    } catch (cause) {
      error.value = cause instanceof ApiError ? cause.message : 'The home screen could not be loaded.'
    } finally {
      loading.value = false
    }
  }

  return { dashboard, loading, error, load }
})
