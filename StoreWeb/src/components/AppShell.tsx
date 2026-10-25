import { Suspense, lazy, useEffect, useState } from 'react';
import { setCommandPaletteCallback, useKeyboardShortcuts } from '@/hooks/useKeyboardShortcuts';
import RateLimitBanner from './RateLimitBanner';
import { TopProgress } from './TopProgress';

interface AppShellProps {
    children: React.ReactNode;
}

// Loaded the first time it opens (Ctrl+K or the header's search button),
// so its code stays out of every page's first download.
const CommandPalette = lazy(() => import('./CommandPalette'));

export const AppShell = ({ children }: AppShellProps) => {
    const [commandPaletteOpen, setCommandPaletteOpen] = useState(false);
    const [paletteLoaded, setPaletteLoaded] = useState(false);

    // The header's search button opens it through this callback.
    useEffect(() => {
        setCommandPaletteCallback(() => setCommandPaletteOpen(true));
        return () => setCommandPaletteCallback(() => {});
    }, []);

    useEffect(() => {
        if (commandPaletteOpen) setPaletteLoaded(true);
    }, [commandPaletteOpen]);
    // Register keyboard shortcuts
    useKeyboardShortcuts(() => setCommandPaletteOpen(true));

    return (
        <>
            <TopProgress />
            <RateLimitBanner />
            {children}
            {paletteLoaded && (
                <Suspense fallback={null}>
                    <CommandPalette open={commandPaletteOpen} onOpenChange={setCommandPaletteOpen} />
                </Suspense>
            )}
        </>
    );
};

export default AppShell;
