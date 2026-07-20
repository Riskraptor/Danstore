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
      includeAssets: ['favicon.ico', 'robots.txt', 'pwa-192x192.png', 'pwa-512x512.png'],
      manifest: {
        name: 'DanStore - Microsoft Store Explorer',
        short_name: 'DanStore',
        description: 'The most powerful way to browse and download from the Microsoft Store. Advanced search, package management, and direct downloads.',
        theme_color: '#3b82f6',
        background_color: '#0f172a',
        display: 'standalone',
        orientation: 'portrait-primary',
        categories: ['utilities', 'productivity', 'developer tools'],
        start_url: '/',
        scope: '/',
        icons: [
          {
            src: '/pwa-192x192.png',
            sizes: '192x192',
            type: 'image/png',
          },
          {
            src: '/pwa-512x512.png',
            sizes: '512x512',
            type: 'image/png',
          },
          {
            src: '/pwa-512x512.png',
            sizes: '512x512',
            type: 'image/png',
            purpose: 'any maskable',
          },
        ],
        screenshots: [
          {
            src: '/pwa-512x512.png',
            sizes: '512x512',
            type: 'image/png',
            form_factor: 'wide',
            label: 'DanStore Home'
          }
        ]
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
  };
});
