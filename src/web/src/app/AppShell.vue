<script setup lang="ts">
import { computed, onMounted, onUnmounted, ref, watch } from 'vue'
import { RouterLink, RouterView, useRoute } from 'vue-router'
import { useSettingsStore } from '../features/settings/settingsStore'
import NotificationHost from '../features/competitions/NotificationHost.vue'
import { useNotificationStore } from '../features/competitions/notificationStore'
import { formatAge } from '../shared/format'
import ConnectivityBanner from './ConnectivityBanner.vue'
import NavIcon, { type NavIconName } from './NavIcon.vue'
import UnreachableScreen from './UnreachableScreen.vue'
import { useStatusStore } from './statusStore'
import { useThemeStore } from './theme'

/**
 * The frame around every screen. There is one set of navigation links, laid out by screen width: a sidebar with labels on a
 * wide screen, a rail of icons with small labels on a tablet, and a bar along the bottom of a phone, where the links that do
 * not fit open from "More".
 */
const route = useRoute()
const status = useStatusStore()
const settings = useSettingsStore()
const theme = useThemeStore()
const notifications = useNotificationStore()

interface NavItem {
  to: string
  label: string
  icon: NavIconName
}

/** Always on show, including in a phone's bottom bar. */
const PRIMARY: NavItem[] = [
  { to: '/', label: 'Home', icon: 'home' },
  { to: '/brews', label: 'Brews', icon: 'brews' },
  { to: '/kegs', label: 'Kegs', icon: 'kegs' },
  { to: '/taps', label: 'Taps', icon: 'taps' },
]
/** Behind "More" on a phone. */
const SECONDARY: NavItem[] = [
  { to: '/competitions', label: 'Competitions', icon: 'competitions' },
  { to: '/ingredients', label: 'Ingredient Usage', icon: 'ingredients' },
  { to: '/planner', label: 'Order Planner', icon: 'planner' },
  { to: '/batches', label: 'Brewfather', icon: 'batches' },
  { to: '/notifications', label: 'Reminders', icon: 'reminders' },
]
const SETTINGS: NavItem = { to: '/settings', label: 'Settings', icon: 'settings' }

const moreOpen = ref(false)
const nav = ref<HTMLElement | null>(null)
const inMore = computed(() => [...SECONDARY, SETTINGS].some((item) => item.to === route.path))

// The menu closes by itself when a page is chosen, when the screen is pressed outside it, and on Escape.
watch(() => route.fullPath, () => (moreOpen.value = false))
function onPress(event: PointerEvent) {
  const target = event.target as Element
  if (moreOpen.value && (!nav.value?.contains(target) || target.classList.contains('scrim'))) moreOpen.value = false
}
function onKey(event: KeyboardEvent) {
  if (event.key === 'Escape' && moreOpen.value) moreOpen.value = false
}

const themeLabel = computed(() => ({ system: 'System', light: 'Light', dark: 'Dark' })[theme.preference])

const brewfatherAge = computed(() => {
  const provider = status.provider('brewfather')
  return provider?.lastSuccessAt ? formatAge(provider.lastSuccessAt) : null
})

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
  <nav ref="nav" class="app-nav" aria-label="Main">
    <div class="brand">
      <span class="wordmark">BrewTrack</span>
      <span class="mark" aria-hidden="true">BT</span>
    </div>

    <RouterLink v-for="item in PRIMARY" :key="item.to" :to="item.to" class="item">
      <NavIcon :name="item.icon" />
      <span class="label">{{ item.label }}</span>
    </RouterLink>

    <button
      type="button"
      class="item more-toggle"
      :class="{ active: inMore }"
      :aria-expanded="moreOpen"
      aria-controls="nav-more"
      @click="moreOpen = !moreOpen"
    >
      <NavIcon name="more" />
      <span class="label">More</span>
    </button>

    <div v-if="moreOpen" class="scrim" aria-hidden="true" />
    <div id="nav-more" class="more" :class="{ open: moreOpen }">
      <RouterLink
        v-for="item in SECONDARY"
        :key="item.to"
        :to="item.to"
        class="item"
        :aria-label="item.to === '/notifications' ? item.label : undefined"
      >
        <NavIcon :name="item.icon" />
        <span class="label">{{ item.label }}</span>
        <span v-if="item.to === '/notifications' && notifications.upcomingCount > 0" class="count">{{ notifications.upcomingCount }}</span>
      </RouterLink>

      <div class="foot">
        <p v-if="brewfatherAge" class="sync">Brewfather synced {{ brewfatherAge }}</p>
        <RouterLink :to="SETTINGS.to" class="item">
          <NavIcon :name="SETTINGS.icon" />
          <span class="label">{{ SETTINGS.label }}</span>
        </RouterLink>
        <button type="button" class="item theme-toggle" :aria-label="`Theme: ${themeLabel}. Switch theme`" @click="theme.toggle()">
          <NavIcon name="theme" />
          <span class="label"><span class="prefix">Theme: </span>{{ themeLabel }}</span>
        </button>
      </div>
    </div>
  </nav>

  <div class="app-content" :class="{ fit: route.meta.fit === true && status.reachable }">
    <ConnectivityBanner />
    <main :class="{ wide: route.meta.wide === true }">
      <UnreachableScreen v-if="!status.reachable" />
      <RouterView v-else />
    </main>
  </div>
  <NotificationHost v-if="status.reachable" />
</template>

<style scoped>
/* Wide screens: a sidebar down the left. Its width is --nav-left (style.css), which anything fixed to the screen also respects. */
.app-nav {
  position: fixed;
  inset: 0 auto 0 0;
  z-index: var(--z-topbar);
  width: var(--nav-left);
  display: flex;
  flex-direction: column;
  gap: 0.2rem;
  padding: calc(1rem + env(safe-area-inset-top)) 0.75rem calc(0.75rem + env(safe-area-inset-bottom));
  overflow-y: auto;
  overscroll-behavior: contain;
  background: var(--surface);
  border-right: 1px solid var(--line);
}
.brand {
  flex: none;
  padding: 0 0.75rem 0.75rem;
  font-family: var(--font-heading);
  font-weight: 700;
  font-size: 1.3rem;
  color: var(--accent);
}
.mark,
.scrim {
  display: none;
}
.item {
  flex: none;
  position: relative;
  display: flex;
  align-items: center;
  gap: 0.75rem;
  min-height: 2.75rem;
  padding: 0.35rem 0.75rem;
  border: none;
  border-radius: 0.65rem;
  background: transparent;
  color: var(--muted);
  font-weight: 500;
  line-height: 1.2;
  text-align: left;
  text-decoration: none;
}
.item svg {
  flex: none;
}
/* Only a phone has "More". Two classes, so this wins over .item above. */
.item.more-toggle {
  display: none;
}
.item:hover {
  background: var(--surface-2);
}
.item.router-link-exact-active {
  color: var(--accent);
  background: var(--accent-soft);
}
.count {
  margin-left: auto;
  background: var(--accent-soft);
  color: var(--accent);
  border-radius: 0.6rem;
  padding: 0 0.4rem;
  font-size: 0.75rem;
  font-weight: 700;
}
.more {
  flex: 1;
  display: flex;
  flex-direction: column;
  gap: 0.2rem;
}
.foot {
  margin-top: auto;
  display: flex;
  flex-direction: column;
  gap: 0.2rem;
  padding-top: 0.5rem;
  border-top: 1px solid var(--line);
}
.sync {
  margin: 0;
  padding: 0 0.75rem 0.25rem;
  font-size: 0.8rem;
  color: var(--muted);
}

.app-content {
  margin-left: var(--nav-left);
  padding-bottom: var(--nav-bottom);
}
main {
  padding: 1rem;
  max-width: 60rem;
  margin: 0 auto;
}
main.wide {
  max-width: none;
}
/*
 * A screen marked "fit" is exactly as tall as the window and shares that height among its parts, which scroll on their own. Not on a
 * very short window (a phone on its side), where the parts would be squeezed to nothing: there the page scrolls as usual.
 */
@media (min-height: 36.01rem) {
  .app-content.fit {
    display: flex;
    flex-direction: column;
    height: 100vh;
    height: 100dvh;
  }
  .app-content.fit main {
    flex: 1;
    display: flex;
    flex-direction: column;
    width: 100%;
    min-height: 0;
  }
}

/* Tablets and small laptops: a narrow rail, each icon with its name underneath. */
@media (max-width: 74.99rem) {
  .app-nav {
    padding-inline: 0.25rem;
    padding-top: calc(0.5rem + env(safe-area-inset-top));
    gap: 0.1rem;
  }
  .brand {
    padding: 0 0 0.4rem;
    text-align: center;
  }
  .wordmark,
  .prefix,
  .sync {
    display: none;
  }
  .mark {
    display: inline;
  }
  .item {
    flex-direction: column;
    justify-content: center;
    gap: 0.15rem;
    min-height: 3.25rem;
    padding: 0.3rem 0.1rem;
    font-size: 0.7rem;
    font-weight: 600;
    text-align: center;
  }
  .more {
    gap: 0.1rem;
  }
  .count {
    position: absolute;
    top: 0.2rem;
    right: 0.5rem;
  }
}

/* Phones: a bar along the bottom with the everyday screens, and the rest in a sheet that opens above it. */
@media (max-width: 43.74rem) {
  .app-nav {
    inset: auto 0 0 0;
    width: auto;
    height: var(--nav-bottom);
    display: grid;
    grid-template-columns: repeat(5, 1fr);
    align-items: start;
    gap: 0;
    padding: 0.35rem 0.25rem env(safe-area-inset-bottom);
    overflow: visible;
    border-right: 0;
    border-top: 1px solid var(--line);
  }
  .brand {
    display: none;
  }
  .item.more-toggle {
    display: flex;
  }
  .more-toggle.active,
  .more-toggle[aria-expanded='true'] {
    color: var(--accent);
    background: var(--accent-soft);
  }
  .scrim {
    display: block;
    position: fixed;
    inset: 0 0 var(--nav-bottom) 0;
    background: rgb(8 12 18 / 0.5);
  }
  .more {
    display: none;
    position: absolute;
    bottom: 100%;
    left: 0;
    right: 0;
    max-height: calc(100vh - var(--nav-bottom) - 1rem);
    max-height: calc(100dvh - var(--nav-bottom) - 1rem);
    overflow-y: auto;
    overscroll-behavior: contain;
    padding: 0.75rem 0.75rem 0.5rem;
    background: var(--surface);
    border-top: 1px solid var(--line-strong);
    border-radius: 1.25rem 1.25rem 0 0;
    box-shadow: 0 -12px 30px rgb(0 0 0 / 0.25);
  }
  .more.open {
    display: flex;
  }
  .more .item {
    flex-direction: row;
    justify-content: flex-start;
    gap: 0.9rem;
    min-height: 3.25rem;
    padding-inline: 0.9rem;
    font-size: 1.05rem;
    font-weight: 500;
    text-align: left;
  }
  .more .count {
    position: static;
  }
  .more .sync {
    display: block;
  }
  .more .prefix {
    display: inline;
  }
  main {
    padding: 0.75rem;
  }
}
</style>
