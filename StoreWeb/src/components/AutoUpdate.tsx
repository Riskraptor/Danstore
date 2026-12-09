import { useEffect, useRef } from 'react';
import { notify } from '@/lib/notify';

/** Never ask more often than this, however often the tab regains focus. */
const MIN_CHECK_INTERVAL_MS = 5 * 60 * 1000;

/**
 * Reloads into a new release when one is deployed. It checks when the page
 * opens and when the visitor comes back to the tab (not on a timer while the
 * page sits in the background), and keeps their settings (theme, region,
 * recent searches) across the reload.
 */
export const AutoUpdate = () => {
    const lastVersionRef = useRef<number | null>(null);

    useEffect(() => {
        let lastCheck = 0;

        const checkVersion = async () => {
            if (document.visibilityState !== 'visible') return;
            const now = Date.now();
            if (lastVersionRef.current !== null && now - lastCheck < MIN_CHECK_INTERVAL_MS) return;
            lastCheck = now;
            try {
                // Add timestamp to prevent caching the version file itself
                const res = await fetch(`/version.json?t=${now}`);
                if (!res.ok) return;

                const data = await res.json();
                const currentVersion = data.version;

                if (lastVersionRef.current !== null && lastVersionRef.current !== currentVersion) {
                    notify.info('Updating DanStore', 'A new version is out. Reloading…');

                    // Drop the service worker so the reload fetches the new release.
                    if ('serviceWorker' in navigator) {
                        const registrations = await navigator.serviceWorker.getRegistrations();
                        for (const registration of registrations) {
                            await registration.unregister();
                        }
                    }

                    window.location.reload();
                }

                lastVersionRef.current = currentVersion;
            } catch {
                // Offline or blocked: try again next time.
            }
        };

        void checkVersion();
        const onReturn = () => void checkVersion();
        document.addEventListener('visibilitychange', onReturn);
        window.addEventListener('focus', onReturn);
        return () => {
            document.removeEventListener('visibilitychange', onReturn);
            window.removeEventListener('focus', onReturn);
        };
    }, []);

    return null;
};
