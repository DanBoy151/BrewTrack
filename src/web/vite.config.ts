/// <reference types="vitest/config" />
import vue from '@vitejs/plugin-vue'
import { defineConfig } from 'vite'
import { VitePWA } from 'vite-plugin-pwa'

// The API runs on this port when started with `dotnet run` (see launchSettings.json).
const apiTarget = process.env.BREWTRACK_API ?? 'http://localhost:5295'

export default defineConfig({
  plugins: [
    vue(),
    // Installable PWA. Only the app shell is cached: there is no offline data cache and no offline editing
    // (Architecture, section 2.1). API calls always go to the network.
    VitePWA({
      registerType: 'autoUpdate',
      includeAssets: ['favicon.svg'],
      manifest: {
        name: 'BrewTrack',
        short_name: 'BrewTrack',
        description: 'Home brewery planning and dashboard',
        theme_color: '#1E5C85',
        background_color: '#F3F5F8',
        display: 'standalone',
        start_url: '/',
        icons: [
          { src: 'icon-192.png', sizes: '192x192', type: 'image/png' },
          { src: 'icon-512.png', sizes: '512x512', type: 'image/png' },
          { src: 'icon-512.png', sizes: '512x512', type: 'image/png', purpose: 'maskable' },
        ],
      },
      workbox: {
        globPatterns: ['**/*.{js,css,html,svg,png,woff2}'],
        navigateFallback: '/index.html',
        navigateFallbackDenylist: [/^\/api\//, /^\/health$/],
        runtimeCaching: [],
      },
    }),
  ],
  server: {
    proxy: {
      '/api': apiTarget,
      '/health': apiTarget,
    },
  },
  test: {
    environment: 'jsdom',
    setupFiles: ['./src/test/setup.ts'],
    include: ['src/**/*.test.ts'],
    css: false,
    coverage: {
      provider: 'v8',
      include: ['src/**/*.{ts,vue}'],
      exclude: ['src/**/*.test.ts', 'src/test/**', 'src/shared/api/schema.d.ts', 'src/main.ts'],
      reporter: ['text-summary', 'lcov'],
    },
  },
})
