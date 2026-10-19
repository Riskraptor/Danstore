import { useEffect, useRef } from 'react';
import { useToast } from "@/hooks/use-toast";

export const AutoUpdate = () => {
    const { toast } = useToast();
    const lastVersionRef = useRef<number | null>(null);

    useEffect(() => {
        const checkVersion = async () => {
            try {
                // Add timestamp to prevent caching the version file itself
                const res = await fetch(`/version.json?t=${Date.now()}`);
                if (!res.ok) return;

                const data = await res.json();
                const currentVersion = data.version;

                if (lastVersionRef.current !== null && lastVersionRef.current !== currentVersion) {
                    console.log("New version detected! Forcing update...");

                    toast({
                        title: "Updating DanStore",
                        description: "A new version is out. Reloading…",
                    });

                    // AGGRESSIVE CACHE CLEARING
                    if ('serviceWorker' in navigator) {
                        const registrations = await navigator.serviceWorker.getRegistrations();
                        for (const registration of registrations) {
                            await registration.unregister();
                        }
                    }

                    localStorage.clear();
                    sessionStorage.clear();

                    // Force Hard Reload from Server (bypass cache)
                    window.location.reload();
                }

                lastVersionRef.current = currentVersion;
            } catch (error) {
                console.error("Version check failed", error);
            }
        };

        // Check immediately
        checkVersion();

        // Check every 30 seconds
        const interval = setInterval(checkVersion, 30000);
        return () => clearInterval(interval);
    }, [toast]);

    return null;
};
