<script setup lang="ts">
/** The line icons used by the main navigation. Decorative: the link or button next to one always carries the words. */
const PATHS = {
  home: 'M3 11l9-8 9 8M5 10v10h14V10',
  brews: 'M4 6h16v14H4zM4 10h16M8 3v4M16 3v4',
  kegs: 'M7 3h10c2 3 2 15 0 18H7C5 18 5 6 7 3zM5.8 8h12.4M5.8 16h12.4',
  taps: 'M5 8h10v4h4v4M9 8V4M6 4h6M19 20v.5',
  competitions: 'M8 4h8v5a4 4 0 01-8 0zM8 6H4c0 3 2 4 4 4M16 6h4c0 3-2 4-4 4M12 13v4M8 20h8',
  ingredients: 'M5 20V11M12 20V4M19 20v-6',
  planner: 'M5 4h14v17H5zM8 9h8M8 13h8M8 17h5',
  batches: 'M9 3h6M10 3v6l-5 9a2 2 0 002 3h10a2 2 0 002-3l-5-9V3',
  reminders: 'M6 16V10a6 6 0 0112 0v6l2 2H4zM10 21h4',
  settings: 'M4 7h10M18 7h2M4 17h2M10 17h10M14 4v6M6 14v6',
  theme: 'M12 3a9 9 0 100 18zM12 3a9 9 0 010 18',
  more: 'M5 12h.5M12 12h.5M19 12h.5',
}

export type NavIconName = keyof typeof PATHS

defineProps<{ name: NavIconName }>()
</script>

<template>
  <svg viewBox="0 0 24 24" width="22" height="22" aria-hidden="true" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round">
    <path :d="PATHS[name]" />
  </svg>
</template>
