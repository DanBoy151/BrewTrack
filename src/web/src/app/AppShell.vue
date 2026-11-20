<script setup lang="ts">
import { computed, onMounted, onUnmounted } from 'vue'
import { RouterLink, RouterView, useRoute } from 'vue-router'
import { useSettingsStore } from '../features/settings/settingsStore'
import NotificationHost from '../features/competitions/NotificationHost.vue'
import { useNotificationStore } from '../features/competitions/notificationStore'
import ConnectivityBanner from './ConnectivityBanner.vue'
import UnreachableScreen from './UnreachableScreen.vue'
import { useStatusStore } from './statusStore'
import { useThemeStore } from './theme'

const route = useRoute()
const status = useStatusStore()
const settings = useSettingsStore()
const theme = useThemeStore()
const notifications = useNotificationStore()

const themeLabel = computed(() => ({ system: 'System', light: 'Light', dark: 'Dark' })[theme.preference])

onMounted(async () => {
  status.start()
  try {
    await settings.load()
  } catch {
    // The unreachable screen takes over when the server cannot be reached, so there is nothing more to do here.
  }
})
onUnmounted(() => status.stop())
</script>

<template>
  <header class="topbar">
    <span class="wordmark">BrewTrack</span>
    <nav aria-label="Main">
      <RouterLink to="/">Home</RouterLink>
      <RouterLink to="/brews">Brews</RouterLink>
      <RouterLink to="/kegs">Kegs</RouterLink>
      <RouterLink to="/taps">Taps</RouterLink>
      <RouterLink to="/competitions">Competitions</RouterLink>
      <RouterLink to="/ingredients">Ingredient Usage</RouterLink>
      <RouterLink to="/batches">Brewfather</RouterLink>
      <RouterLink to="/notifications" aria-label="Reminders">Reminders<span v-if="notifications.upcomingCount > 0" class="count">{{ notifications.upcomingCount }}</span></RouterLink>
      <RouterLink to="/settings">Settings</RouterLink>
    </nav>
    <button
      type="button"
      class="theme-toggle"
      :aria-label="`Theme: ${themeLabel}. Switch theme`"
      @click="theme.toggle()"
    >
      {{ themeLabel }}
    </button>
  </header>
  <ConnectivityBanner />
  <NotificationHost v-if="status.reachable" />
  <main :class="{ wide: route.meta.wide === true }">
    <UnreachableScreen v-if="!status.reachable" />
    <RouterView v-else />
  </main>
</template>

<style scoped>
.topbar {
  display: flex;
  align-items: center;
  gap: 1.5rem;
  padding: 0.6rem 1rem;
  background: var(--surface);
  border-bottom: 1px solid var(--line);
}
.wordmark {
  font-family: var(--font-heading);
  font-weight: 700;
  font-size: 1.2rem;
  color: var(--accent);
}
nav {
  display: flex;
  gap: 1rem;
  flex: 1;
}
nav a {
  color: var(--muted);
  text-decoration: none;
  padding: 0.25rem 0.5rem;
  border-radius: 0.4rem;
}
nav .count {
  margin-left: 0.35rem;
  background: var(--accent-soft);
  color: var(--accent);
  border-radius: 0.6rem;
  padding: 0 0.4rem;
  font-size: 0.75rem;
  font-weight: 700;
}
nav a.router-link-exact-active {
  color: var(--accent);
  background: var(--accent-soft);
}
.theme-toggle {
  min-width: 5rem;
}
main {
  padding: 1rem;
  max-width: 60rem;
  margin: 0 auto;
}
main.wide {
  max-width: none;
}
</style>
