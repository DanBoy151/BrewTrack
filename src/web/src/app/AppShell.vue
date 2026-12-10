<script setup lang="ts">
import { computed, onMounted, onUnmounted, ref, watch } from 'vue'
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

const navOpen = ref(false)
const topbar = ref<HTMLElement | null>(null)

// The menu closes by itself when a page is chosen, when the screen is pressed outside it, and on Escape.
watch(() => route.fullPath, () => (navOpen.value = false))
function onPress(event: PointerEvent) {
  if (navOpen.value && topbar.value && !topbar.value.contains(event.target as Node)) navOpen.value = false
}
function onKey(event: KeyboardEvent) {
  if (event.key === 'Escape' && navOpen.value) navOpen.value = false
}

const themeLabel = computed(() => ({ system: 'System', light: 'Light', dark: 'Dark' })[theme.preference])

onMounted(async () => {
  document.addEventListener('pointerdown', onPress, true)
  document.addEventListener('keydown', onKey)
  status.start()
  try {
    await settings.load()
  } catch {
    // The unreachable screen takes over when the server cannot be reached, so there is nothing more to do here.
  }
})
onUnmounted(() => {
  document.removeEventListener('pointerdown', onPress, true)
  document.removeEventListener('keydown', onKey)
  status.stop()
})
</script>

<template>
  <header ref="topbar" class="topbar">
    <span class="wordmark">BrewTrack</span>
    <button
      type="button"
      class="nav-toggle"
      :aria-expanded="navOpen"
      aria-controls="main-nav"
      :aria-label="navOpen ? 'Close menu' : 'Open menu'"
      @click="navOpen = !navOpen"
    >
      <svg viewBox="0 0 24 24" width="22" height="22" aria-hidden="true" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round">
        <path v-if="!navOpen" d="M4 7h16M4 12h16M4 17h16" />
        <path v-else d="M6 6l12 12M18 6L6 18" />
      </svg>
    </button>
    <nav id="main-nav" aria-label="Main" :class="{ open: navOpen }">
      <RouterLink to="/">Home</RouterLink>
      <RouterLink to="/brews">Brews</RouterLink>
      <RouterLink to="/kegs">Kegs</RouterLink>
      <RouterLink to="/taps">Taps</RouterLink>
      <RouterLink to="/competitions">Competitions</RouterLink>
      <RouterLink to="/ingredients">Ingredient Usage</RouterLink>
      <RouterLink to="/planner">Order Planner</RouterLink>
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
  position: sticky;
  top: 0;
  z-index: var(--z-topbar);
  display: flex;
  align-items: center;
  gap: 0.75rem;
  padding: 0.6rem 1rem;
  padding-top: calc(0.6rem + env(safe-area-inset-top));
  background: var(--surface);
  border-bottom: 1px solid var(--line);
}
.wordmark {
  font-family: var(--font-heading);
  font-weight: 700;
  font-size: 1.2rem;
  color: var(--accent);
}
.nav-toggle {
  display: none;
  place-items: center;
  width: 2.75rem;
  height: 2.75rem;
  padding: 0;
  margin-left: auto;
  order: 3;
}
nav {
  display: flex;
  gap: 0.15rem;
  flex: 1;
}
nav a {
  color: var(--muted);
  text-decoration: none;
  padding: 0.25rem 0.45rem;
  border-radius: 0.4rem;
  white-space: nowrap;
}
nav a:hover {
  background: var(--surface-2);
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
/* A tablet held sideways, or a small laptop: the links stay in the bar, a little smaller so they all fit. */
@media (max-width: 80rem) {
  nav a {
    font-size: 0.9rem;
    padding-inline: 0.35rem;
  }
}
/* Narrower screens: the links collapse into a menu that drops down from the bar and fits the screen, scrolling inside itself if it must. */
@media (max-width: 70rem) {
  .topbar {
    gap: 0.5rem;
    padding-inline: 0.75rem;
  }
  .nav-toggle {
    display: grid;
  }
  .theme-toggle {
    order: 2;
    margin-left: auto;
    min-width: 0;
  }
  .nav-toggle {
    margin-left: 0;
  }
  nav {
    display: none;
    position: absolute;
    top: 100%;
    left: 0;
    right: 0;
    flex-direction: column;
    gap: 0.15rem;
    padding: 0.5rem 0.75rem calc(0.75rem + env(safe-area-inset-bottom));
    max-height: calc(100vh - 3.5rem);
    max-height: calc(100dvh - 3.5rem);
    overflow-y: auto;
    overscroll-behavior: contain;
    background: var(--surface);
    border-bottom: 1px solid var(--line-strong);
    box-shadow: 0 16px 30px rgb(0 0 0 / 0.25);
  }
  nav.open {
    display: flex;
  }
  nav a {
    display: flex;
    align-items: center;
    min-height: 3rem;
    padding: 0.4rem 0.9rem;
    font-size: 1.05rem;
  }
}
@media (max-width: 40rem) {
  main {
    padding: 0.75rem;
  }
}
</style>
