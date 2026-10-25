import { defineConfig, loadEnv, type Plugin } from "vite";
import react from "@vitejs/plugin-react-swc";
import { VitePWA } from 'vite-plugin-pwa';
import path from "path";


/**
 * Preloads the body font (IBM Plex Sans 400, Latin) on every page, so text
 * doesn't wait for the stylesheet to be parsed before its font is requested.
 * The file name carries a content hash, so it is looked up in the build.
 */
const preloadBodyFont = (): Plugin => ({
  name: 'danstore-preload-body-font',
  apply: 'build',
  transformIndexHtml: {
    order: 'post',
    handler(html, ctx) {
      const font = Object.keys(ctx.bundle ?? {}).find((file) => /ibm-plex-sans-latin-400-normal-[\w-]+\.woff2$/.test(file));
      if (!font) return html;
      return {
        html,
        tags: [{ tag: 'link', attrs: { rel: 'preload', href: `/${font}`, as: 'font', type: 'font/woff2', crossorigin: '' }, injectTo: 'head' }],
      };
    },
  },
});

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
    preloadBodyFont(),

    VitePWA({
      registerType: 'autoUpdate',
      // Registered in src/main.tsx, which catches the failure some browsers
      // report when service workers are blocked; the generated registerSW.js
      // left it as an unhandled error on every page.
      injectRegister: false,
      strategies: 'injectManifest',
      srcDir: 'src',
      filename: 'sw.js',
      manifestFilename: 'manifest.webmanifest',
      includeAssets: ['robots.txt', 'favicon.svg', 'favicon-32x32.png', 'apple-touch-icon.png', 'pwa-192x192.png', 'pwa-512x512.png', 'pwa-maskable-512x512.png'],
      manifest: {
        name: 'DanStore',
        short_name: 'DanStore',
        description: 'Search the Microsoft Store and download the MSIX and APPX files Microsoft publishes for each app.',
        id: '/',
        // The same white as the page's own theme-color, so an installed
        // window's title bar matches the header.
        theme_color: '#ffffff',
        background_color: '#ffffff',
        display: 'standalone',
        display_override: ['window-controls-overlay', 'standalone'],
        orientation: 'portrait-primary',
        categories: ['utilities', 'productivity', 'developer tools'],
        start_url: '/',
        scope: '/',
        lang: 'en-GB',
        dir: 'ltr',
        related_applications: [],
        prefer_related_applications: false,
        // Shown in the richer install dialog of Chrome and Edge.
        screenshots: [
          { src: '/screenshots/wide.png', sizes: '1280x800', type: 'image/png', form_factor: 'wide', label: 'Searching the Microsoft Store' },
          { src: '/screenshots/narrow.png', sizes: '780x1688', type: 'image/png', form_factor: 'narrow', label: 'An app’s package files on a phone' },
        ],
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
          // The command palette loads on first use; its library goes with it.
          if (/[\\/]node_modules[\\/]cmdk[\\/]/.test(id)) return undefined;
          if (/[\\/]node_modules[\\/](react|react-dom|scheduler|react-router|react-router-dom|@remix-run)[\\/]/.test(id)) return 'react';
          return 'vendor';
        },
      },
    },
  },
  };
});
