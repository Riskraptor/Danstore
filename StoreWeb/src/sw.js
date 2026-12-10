import { cleanupOutdatedCaches, createHandlerBoundToURL, precacheAndRoute } from 'workbox-precaching';
import { clientsClaim } from 'workbox-core';
import { NavigationRoute, registerRoute } from 'workbox-routing';
import { CacheFirst, NetworkFirst, StaleWhileRevalidate } from 'workbox-strategies';
import { ExpirationPlugin } from 'workbox-expiration';
import { CacheableResponsePlugin } from 'workbox-cacheable-response';

// ============================================
// POWER UPGRADE: Enhanced Service Worker v2.0
// ============================================

// Cleanup old caches
cleanupOutdatedCaches();

// Precache the app shell only: app-shell.html, the scripts every page starts
// with and the icons (vite.config.ts lists them). Everything else is cached
// the first time it is used, by the routes below.
precacheAndRoute(self.__WB_MANIFEST);

// Construct a new service worker and claim clients immediately
self.skipWaiting();
clientsClaim();

// SPA navigation fallback: serve the precached app shell (the built
// index.html with an empty #root; index.html itself holds the prerendered
// home page) for page navigations (deep links, refreshes) so the app loads instantly
// and keeps working offline. /api/* must hit the server, /share/* must
// reach the OG-preview function, the app sitemap is generated on the
// server, the download page and its sandboxed download frame are pages of
// their own, and /downloads/ holds files (the Windows app's installers),
// so those are excluded.
registerRoute(
    new NavigationRoute(createHandlerBoundToURL('/app-shell.html'), {
        denylist: [/^\/api\//, /^\/share\//, /^\/sitemap-apps\.xml$/, /^\/download\.html/, /^\/download-frame\.html$/, /^\/downloads\//],
    })
);

// ============================================
// Runtime Caching Strategies
// ============================================

// Cache images with CacheFirst strategy (long expiration)
registerRoute(
    ({ request }) => request.destination === 'image',
    new CacheFirst({
        cacheName: 'danstore-images-v2',
        plugins: [
            new CacheableResponsePlugin({ statuses: [0, 200] }),
            new ExpirationPlugin({
                maxEntries: 100,
                maxAgeSeconds: 30 * 24 * 60 * 60, // 30 days
            }),
        ],
    })
);

// Cache fonts
registerRoute(
    ({ request }) => request.destination === 'font',
    new CacheFirst({
        cacheName: 'danstore-fonts-v2',
        plugins: [
            new CacheableResponsePlugin({ statuses: [0, 200] }),
            new ExpirationPlugin({
                maxEntries: 10,
                maxAgeSeconds: 365 * 24 * 60 * 60, // 1 year
            }),
        ],
    })
);

// Cache CSS and JS with StaleWhileRevalidate: the scripts loaded on demand
// (the command palette, the package table, ...) are kept from their first use.
// Every deploy names its files anew, so the cache is capped: the oldest go
// once it holds 40, and none is kept past 30 days.
registerRoute(
    ({ request }) =>
        request.destination === 'script' ||
        request.destination === 'style',
    new StaleWhileRevalidate({
        cacheName: 'danstore-static-v2',
        plugins: [
            new CacheableResponsePlugin({ statuses: [0, 200] }),
            new ExpirationPlugin({
                maxEntries: 40,
                maxAgeSeconds: 30 * 24 * 60 * 60, // 30 days
            }),
        ],
    })
);

// Cache API GET responses with NetworkFirst (fresh data preferred).
// Mutations (POST /api/packages/batch) bypass workbox by default but we
// match explicitly for safety.
registerRoute(
    ({ url, request }) => request.method === 'GET' && url.pathname.startsWith('/api/'),
    new NetworkFirst({
        cacheName: 'danstore-api-v2',
        networkTimeoutSeconds: 10,
        plugins: [
            new CacheableResponsePlugin({ statuses: [0, 200] }),
            new ExpirationPlugin({
                maxEntries: 50,
                maxAgeSeconds: 5 * 60, // 5 minutes
            }),
        ],
    })
);

// Listen for messages from the client
self.addEventListener('message', (event) => {
    if (event.data && event.data.type === 'SKIP_WAITING') {
        self.skipWaiting();
    }
});

// Push notification support (infrastructure ready)
self.addEventListener('push', (event) => {
    if (event.data) {
        const data = event.data.json();
        const options = {
            body: data.body || 'New update available',
            icon: '/logo.svg',
            badge: '/logo.svg',
            vibrate: [100, 50, 100],
            data: {
                url: data.url || '/',
            },
        };
        event.waitUntil(
            self.registration.showNotification(data.title || 'DanStore', options)
        );
    }
});

// Handle notification clicks
self.addEventListener('notificationclick', (event) => {
    event.notification.close();
    const url = event.notification.data?.url || '/';
    event.waitUntil(
        self.clients.matchAll({ type: 'window' }).then((clients) => {
            for (const client of clients) {
                if (client.url === url && 'focus' in client) {
                    return client.focus();
                }
            }
            return self.clients.openWindow(url);
        })
    );
});
