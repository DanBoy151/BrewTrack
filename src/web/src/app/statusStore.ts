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
  /** Providers that are having trouble. One that is not set up, or has not synced yet, is not trouble. */
  const unhealthyProviders = computed(() => providers.value.filter((p) => p.state === 'degraded' || p.state === 'down'))
  const refreshing = ref<Record<string, boolean>>({})
  /** How long to wait between looks at the status while a sync runs, and how many looks to give it. */
  const pollMs = ref(1500)
  const maxPolls = ref(120)

  function provider(id: string) {
    return providers.value.find((p) => p.id === id) ?? null
  }

  /** Whether a sync of this provider is running, here or anywhere (the scheduler, another tab). */
  function isSyncing(id: string): boolean {
    return refreshing.value[id] === true || provider(id)?.syncing === true
  }

  /**
   * Asks for a sync now and keeps watching the status until it has finished, so the banner and the "updated" time are honest.
   * A second request while one runs starts nothing (the server runs one sync at a time).
   */
  async function refreshProvider(id: string): Promise<void> {
    if (isSyncing(id)) return
    refreshing.value = { ...refreshing.value, [id]: true }
    try {
      await api.refreshProvider(id)
      for (let i = 0; i < maxPolls.value; i++) {
        await refresh()
        if (provider(id)?.syncing !== true) break
        await new Promise((resolve) => setTimeout(resolve, pollMs.value))
      }
    } catch (error) {
      reachable.value = !(error instanceof NetworkError)
    } finally {
      refreshing.value = { ...refreshing.value, [id]: false }
      await refresh()
    }
  }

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

  return { status, reachable, providers, unhealthyProviders, pollMs, maxPolls, provider, isSyncing, refreshProvider, refresh, start, stop }
})
