import { useEffect, useRef } from 'react';
import { useRegisterSW } from 'virtual:pwa-register/react';

export const AutoUpdate = () => {
    const versionRef = useRef<string | null>(null);

    // Use Vite PWA hook for enhanced control
    const {
        updateServiceWorker,
    } = useRegisterSW({
        onRegistered(r) {
            console.log('SW Registered:', r);
            if (r) {
                // Check for updates periodically
                setInterval(() => {
                    r.update();
                }, 60 * 1000);
            }
        },
        onRegisterError(error) {
            console.log('SW registration error', error);
        },
    });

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

                    // 1. Send SKIP_WAITING to SW
                    if ('serviceWorker' in navigator && navigator.serviceWorker.controller) {
                        navigator.serviceWorker.controller.postMessage({ type: 'SKIP_WAITING' });
                    }

                    // 2. Clear Storage (Session & Logic)
                    localStorage.clear();
                    sessionStorage.clear();

                    // 3. Trigger SW update via hook
                    await updateServiceWorker(true);

                    // 4. Update Reference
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
    }, [updateServiceWorker]);

    return null; // Renderless component
};
