import { defineStore } from 'pinia'
import { computed, ref } from 'vue'
import { describeError } from '../../shared/commandSession'
import { competitionsApi, type AppNotification } from './competitionsApi'

/**
 * Deadline reminders. The server creates them as deadlines come within the lead time, and a pop-up appears once per
 * reminder (V17): it is marked shown as soon as it is on screen, so reloading the page does not bring it back. A deadline
 * that has passed stays in the list without a pop-up (V23).
 */
export const useNotificationStore = defineStore('notifications', () => {
  const items = ref<AppNotification[]>([])
  /** The pop-ups on screen now. They are dismissed by the user and not shown again after a reload. */
  const popups = ref<AppNotification[]>([])
  const loaded = ref(false)
  const loadError = ref<string | null>(null)

  const upcomingCount = computed(() => items.value.filter((n) => !n.passed).length)

  /** Fetches the list, and puts any reminder that has not been shown yet on screen and marks it shown. */
  async function load(): Promise<void> {
    try {
      const all = await competitionsApi.notifications(false)
      items.value = all
      loadError.value = null
      loaded.value = true

      const fresh = all.filter((n) => n.popUp && !popups.value.some((p) => p.id === n.id))
      if (fresh.length > 0) {
        popups.value = [...popups.value, ...fresh]
        try {
          await competitionsApi.markShown(fresh.map((n) => n.id))
        } catch {
          // If marking fails the pop-up may appear again on the next load, which is better than losing it.
        }
      }
    } catch (error) {
      loadError.value = describeError(error)
    }
  }

  function dismiss(id: string): void {
    popups.value = popups.value.filter((p) => p.id !== id)
  }

  function dismissAll(): void {
    popups.value = []
  }

  return { items, popups, loaded, loadError, upcomingCount, load, dismiss, dismissAll }
})
