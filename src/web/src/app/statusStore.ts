import { defineStore } from 'pinia'
import { computed, ref } from 'vue'
import { api, type StatusResponse } from '../shared/api/client'
import { NetworkError } from '../shared/api/errors'

export const REFRESH_INTERVAL_MS = 60_000

/**
 * What the status banner reads. "Reachable" is about BrewTrack's own server: if it cannot be reached the whole
 * app shows a simple "cannot reach BrewTrack" screen. Provider health (Brewfather and others) is separate and only
 * disables the features that need live data. There is no offline data cache (Architecture, section 2.1).
 */
export const useStatusStore = defineStore('status', () => {
  const status = ref<StatusResponse | null>(null)
  const reachable = ref(true)
  let timer: ReturnType<typeof setInterval> | undefined

  const providers = computed(() => status.value?.providers ?? [])
  const unhealthyProviders = computed(() => providers.value.filter((p) => p.state !== 'healthy'))

  async function refresh(): Promise<void> {
    try {
      status.value = await api.status()
      reachable.value = true
    } catch (error) {
      // An error response means the server answered, so it is reachable. Only a transport failure is not.
      reachable.value = !(error instanceof NetworkError)
    }
  }

  function onVisible(): void {
    if (document.visibilityState === 'visible') void refresh()
  }

  /** Refreshes now, then every minute and whenever the window comes back into view. */
  function start(): void {
    stop()
    void refresh()
    timer = setInterval(() => void refresh(), REFRESH_INTERVAL_MS)
    document.addEventListener('visibilitychange', onVisible)
  }

  function stop(): void {
    if (timer !== undefined) clearInterval(timer)
    timer = undefined
    document.removeEventListener('visibilitychange', onVisible)
  }

  return { status, reachable, providers, unhealthyProviders, refresh, start, stop }
})
