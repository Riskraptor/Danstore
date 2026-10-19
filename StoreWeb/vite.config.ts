import { defineConfig, loadEnv } from "vite";
import react from "@vitejs/plugin-react-swc";
import { VitePWA } from 'vite-plugin-pwa';
import path from "path";


// https://vitejs.dev/config/
export default defineConfig(({ mode }) => {
  // Load env from .env / .env.local / .env.<mode>.local etc.
  const env = loadEnv(mode, process.cwd(), '');

  // Backend URL (defaults to deployed Render instance for convenience).
  const proxyTarget = env.VITE_DEV_PROXY_TARGET || 'https://danstore-218d.onrender.com';

  // Shared secret MUST come from the developer's local env; never ship it.
  // If absent during dev, the proxy will still work (backend will 403),
  // and the developer is expected to set VITE_DEV_API_SECRET in a local .env.
  const devSecret = env.VITE_DEV_API_SECRET || '';

  return {
  server: {
    host: "::",
    port: 5173,
    proxy: {
      '/api': {
        target: proxyTarget,
        changeOrigin: true,
        secure: true,
        headers: devSecret ? { 'X-DanStore-Secret': devSecret } : {},
      }
    }
  },
  plugins: [
    react(),

    VitePWA({
      registerType: 'autoUpdate',
      strategies: 'injectManifest',
      srcDir: 'src',
      filename: 'sw.js',
      manifestFilename: 'manifest.webmanifest',
      includeAssets: ['robots.txt', 'favicon.svg', 'favicon-32x32.png', 'apple-touch-icon.png', 'pwa-192x192.png', 'pwa-512x512.png', 'pwa-maskable-512x512.png', 'sitemap.xml'],
      manifest: {
        name: 'DanStore',
        short_name: 'DanStore',
        description: 'Search the Microsoft Store and download the MSIX and APPX files Microsoft publishes for each app.',
        theme_color: '#0E5DD3',
        background_color: '#ffffff',
        display: 'standalone',
        display_override: ['window-controls-overlay', 'standalone'],
        orientation: 'portrait-primary',
        categories: ['utilities', 'productivity', 'developer tools'],
        start_url: '/',
        scope: '/',
        lang: 'en-US',
        dir: 'ltr',
        related_applications: [],
        prefer_related_applications: false,
        icons: [
          {
            src: '/pwa-192x192.png',
            sizes: '192x192',
            type: 'image/png',
            purpose: 'any',
          },
          {
            src: '/pwa-512x512.png',
            sizes: '512x512',
            type: 'image/png',
            purpose: 'any',
          },
          {
            src: '/pwa-maskable-512x512.png',
            sizes: '512x512',
            type: 'image/png',
            purpose: 'maskable',
          },
        ],
        shortcuts: [
          {
            name: 'Search Apps',
            short_name: 'Search',
            description: 'Search Microsoft Store apps',
            url: '/?tab=search',
            icons: [
              {
                src: '/pwa-192x192.png',
                sizes: '192x192',
                type: 'image/png',
              }
            ]
          },
          {
            name: 'Packages',
            short_name: 'Packages',
            description: 'Look up package details for an app',
            url: '/packages',
            icons: [
              {
                src: '/pwa-192x192.png',
                sizes: '192x192',
                type: 'image/png',
              }
            ]
          }
        ],
        share_target: {
          action: '/share',
          method: 'POST',
          enctype: 'multipart/form-data',
          params: {
            title: 'name',
            text: 'description',
            url: 'link',
          }
        }
      },
      workbox: {
        cleanupOutdatedCaches: true,
        skipWaiting: true,
        clientsClaim: true,
      },
      devOptions: {
        enabled: true,
        type: 'module',
      },
    })
  ].filter(Boolean),
  resolve: {
    alias: {
      "@": path.resolve(__dirname, "./src"),
    },
  },
  build: {
    rollupOptions: {
      // The app, and the page Download buttons open in a new tab.
      input: {
        main: path.resolve(__dirname, 'index.html'),
        download: path.resolve(__dirname, 'download.html'),
      },
      output: {
        // Third-party code changes far less often than the app, so it gets
        // its own long-cached files: after a deploy, returning visitors only
        // download the app chunk again. These are static imports, loaded
        // up front with the entry, never on demand.
        manualChunks(id) {
          if (!id.includes('node_modules')) return undefined;
          // Sentry is imported on demand (only with a DSN): leave it to its own lazy chunk.
          if (/[\\/]node_modules[\\/]@sentry(-internal)?[\\/]/.test(id)) return undefined;
          // Font stylesheets go with each page's CSS: the download page uses
          // them too, and must not pull in the app's JavaScript with them.
          if (/[\\/]node_modules[\\/]@fontsource[\\/]/.test(id)) return undefined;
          if (/[\\/]node_modules[\\/](react|react-dom|scheduler|react-router|react-router-dom|@remix-run)[\\/]/.test(id)) return 'react';
          return 'vendor';
        },
      },
    },
  },
  };
});
