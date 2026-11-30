import react from '@vitejs/plugin-react'
import { VitePWA } from 'vite-plugin-pwa'
import { defineConfig } from 'vitest/config'

const ONE_WEEK_SECONDS = 7 * 24 * 60 * 60

export default defineConfig({
  plugins: [
    react(),
    // PWA: el service worker precachea la aplicación (HTML, JS, CSS) para que abra sin conexión.
    VitePWA({
      registerType: 'autoUpdate',
      includeAssets: ['favicon.svg'],
      manifest: {
        name: 'Simon Fleet — Monitoreo de flotas',
        short_name: 'Simon Fleet',
        description: 'Monitoreo IoT de flotas vehiculares en tiempo real.',
        lang: 'es',
        start_url: '/',
        display: 'standalone',
        background_color: '#f4f4f1',
        theme_color: '#1c5cab',
        icons: [{ src: 'favicon.svg', sizes: 'any', type: 'image/svg+xml', purpose: 'any' }],
      },
      workbox: {
        // Incluye .mjs (el worker del mapa) y sube el límite por archivo para no dejar fuera el bundle.
        globPatterns: ['**/*.{js,mjs,css,html,svg}'],
        maximumFileSizeToCacheInBytes: 4 * 1024 * 1024,
        navigateFallback: '/index.html',
        runtimeCaching: [
          {
            // Mapa base (estilo, teselas, tipografías): lo ya visto queda disponible sin conexión.
            urlPattern: ({ url }) => url.hostname === 'tiles.openfreemap.org',
            handler: 'CacheFirst',
            options: {
              cacheName: 'map-tiles',
              expiration: { maxEntries: 2000, maxAgeSeconds: ONE_WEEK_SECONDS },
              cacheableResponse: { statuses: [0, 200] },
            },
          },
        ],
      },
    }),
  ],
  server: { port: 5173, strictPort: true },
  preview: { port: 4173, strictPort: true },
  test: {
    environment: 'jsdom',
    setupFiles: ['./src/test/setup.ts'],
    restoreMocks: true,
  },
})
