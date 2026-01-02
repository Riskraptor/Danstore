import { useEffect, useRef } from 'react';

export const AutoUpdate = () => {
    const versionRef = useRef<string | null>(null);

    useEffect(() => {
        const checkVersion = async () => {
            try {
                // Add timestamp to prevent caching of the version file itself
                const res = await fetch(`/version.json?t=${Date.now()}`);
                if (!res.ok) return;

                const data = await res.json();
                const serverVersion = data.version;

                console.log('[AutoUpdate] Server:', serverVersion, 'Client:', versionRef.current);

                // Initialize version on first load
                if (!versionRef.current) {
                    versionRef.current = serverVersion;
                    return;
                }

                // If version mismatch, aggressive cleanup and reload
                if (serverVersion !== versionRef.current) {
                    console.log('[AutoUpdate] New version detected! Refreshing...');

                    // 1. Clear Service Worker Caches
                    if ('caches' in window) {
                        const cacheNames = await caches.keys();
                        await Promise.all(cacheNames.map(name => caches.delete(name)));
                    }

                    // 2. Unregister Service Workers
                    if ('serviceWorker' in navigator) {
                        const registrations = await navigator.serviceWorker.getRegistrations();
                        for (const registration of registrations) {
                            await registration.unregister();
                        }
                    }

                    // 3. Clear Storage (Session & Logic)
                    localStorage.clear();
                    sessionStorage.clear();

                    // 4. Update Reference (just in case)
                    versionRef.current = serverVersion;

                    // 5. Hard Reload
                    window.location.reload();
                }
            } catch (err) {
                console.error('[AutoUpdate] Check failed:', err);
            }
        };

        // Check immediately
        checkVersion();

        // Poll every 60 seconds
        const interval = setInterval(checkVersion, 60 * 1000);
        return () => clearInterval(interval);
    }, []);

    return null; // Renderless component
};
