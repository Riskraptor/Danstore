import { defineConfig, loadEnv, type Plugin } from "vite";
import react from "@vitejs/plugin-react-swc";
import { VitePWA } from 'vite-plugin-pwa';
import path from "path";

/**
 * dist/app-shell.html: the built index.html with an empty #root. The service
 * worker answers page visits with it and api/app/[id].js builds app pages
 * from it, because scripts/prerender.mjs then fills index.html itself with
 * the home page. Emitted here, not copied later, so the service worker's
 * precache list includes it.
 */
const appShell = (): Plugin => ({
  name: 'danstore-app-shell',
  apply: 'build',
  // After Vite has added the HTML entries to the bundle.
  enforce: 'post',
  generateBundle(_options, bundle) {
    const index = bundle['index.html'];
    if (index?.type !== 'asset') return;
    this.emitFile({ type: 'asset', fileName: 'app-shell.html', source: index.source });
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
    appShell(),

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
      // Precached with the shell (below), with the manifest's own icons.
      includeAssets: ['favicon.svg', 'favicon-32x32.png', 'apple-touch-icon.png'],
      // The service worker precaches only the app shell: app-shell.html (its
      // styles inlined by scripts/prerender.mjs) and the scripts every page
      // starts with, plus the icons. Every other page, and the scripts loaded
      // on demand, are cached the first time they're used (src/sw.js), so a
      // first visit doesn't download the whole site in the background.
      injectManifest: {
        globPatterns: ['app-shell.html', 'assets/{main,react,vendor}-*.js'],
        // The pages rendered to HTML are served fresh, never precached.
        globIgnores: ['**/node_modules/**/*', '**/!(app-shell).html'],
      },
      manifest: {
        name: 'DanStore',
        short_name: 'DanStore',
        description: 'Search the Microsoft Store and download the MSIX and APPX files Microsoft publishes for each app.',
        id: '/',
        // The same colour as the page's own light theme-color (the header
        // over the page background), so an installed window's title bar
        // matches it.
        theme_color: '#f7f9fc',
        background_color: '#eef1f6',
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
    // One stylesheet for the whole site, linked from the HTML only. Every
    // page carries it inline (scripts/prerender.mjs), so lazy chunks (the
    // command palette, the toaster, ...) must not list it as a dependency:
    // Vite would add it as a <link> and download it a second time.
    cssCodeSplit: false,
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
          // Libraries only lazy chunks use go with those chunks, not into
          // vendor (which every page loads): the command palette (cmdk), the
          // toaster (sonner), the package results table (checkbox, switch)
          // and the trailer player (hls.js, loaded when a trailer plays).
          if (/[\\/]node_modules[\\/](cmdk|sonner|hls\.js|@radix-ui[\\/]react-(checkbox|switch))[\\/]/.test(id)) return undefined;
          if (/[\\/]node_modules[\\/](react|react-dom|scheduler|react-router|react-router-dom|@remix-run)[\\/]/.test(id)) return 'react';
          return 'vendor';
        },
      },
    },
  },
  };
});
