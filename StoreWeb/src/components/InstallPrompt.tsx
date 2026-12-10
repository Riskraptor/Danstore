import { useState, useEffect } from 'react';
import { X } from 'lucide-react';
import { LogoMark } from './Logo';
import { Button } from './ui/button';
import { currentPlatform } from '@/lib/appPopup';

interface BeforeInstallPromptEvent extends Event {
    prompt: () => Promise<void>;
    userChoice: Promise<{ outcome: 'accepted' | 'dismissed' }>;
}

export const InstallPrompt = () => {
    const [deferredPrompt, setDeferredPrompt] = useState<BeforeInstallPromptEvent | null>(null);
    const [showPrompt, setShowPrompt] = useState(false);
    const [isInstalled, setIsInstalled] = useState(false);

    useEffect(() => {
        // Windows visitors (and those whose system can't be told) are offered
        // the DanStore app instead (AppPopup), in the same corner: only one
        // card is ever on screen.
        if (currentPlatform() !== 'other') return;

        // Check if already installed
        if (window.matchMedia('(display-mode: standalone)').matches) {
            setIsInstalled(true);
            return;
        }

        // Check if dismissed recently
        const dismissed = localStorage.getItem('danstore-install-dismissed');
        if (dismissed) {
            const dismissedTime = parseInt(dismissed);
            const daysSinceDismissed = (Date.now() - dismissedTime) / (1000 * 60 * 60 * 24);
            if (daysSinceDismissed < 7) return; // Don't show for 7 days after dismissal
        }

        const handler = (e: Event) => {
            e.preventDefault();
            setDeferredPrompt(e as BeforeInstallPromptEvent);
            // Show prompt after a short delay
            setTimeout(() => setShowPrompt(true), 3000);
        };

        window.addEventListener('beforeinstallprompt', handler);

        // Listen for successful install
        window.addEventListener('appinstalled', () => {
            setIsInstalled(true);
            setShowPrompt(false);
            setDeferredPrompt(null);
        });

        return () => window.removeEventListener('beforeinstallprompt', handler);
    }, []);

    const handleInstall = async () => {
        if (!deferredPrompt) return;

        deferredPrompt.prompt();
        const { outcome } = await deferredPrompt.userChoice;

        if (outcome === 'accepted') {
            setShowPrompt(false);
        }
        setDeferredPrompt(null);
    };

    const handleDismiss = () => {
        setShowPrompt(false);
        localStorage.setItem('danstore-install-dismissed', Date.now().toString());
    };

    if (!showPrompt || isInstalled) return null;

    return (
        <div className="animate-fade-in fixed bottom-4 left-4 right-4 z-50 md:left-auto md:right-4 md:w-80" role="dialog" aria-labelledby="install-title">
            <div className="rounded-lg border border-border bg-popover p-4 shadow-flyout">
                <div className="flex items-start gap-3">
                    <LogoMark size={36} />
                    <div className="min-w-0 flex-1">
                        <h2 id="install-title" className="text-sm font-semibold">Install DanStore</h2>
                        <p className="mt-0.5 text-[0.8125rem] leading-snug text-muted-foreground">
                            Open it from your Start menu or home screen, in its own window.
                        </p>
                    </div>
                    <button
                        type="button"
                        onClick={handleDismiss}
                        className="-mr-1 -mt-1 rounded-md p-1 text-muted-foreground hover:bg-accent hover:text-foreground"
                        aria-label="Dismiss"
                    >
                        <X className="h-4 w-4" aria-hidden="true" />
                    </button>
                </div>
                <div className="mt-4 flex gap-2">
                    <Button variant="outline" size="sm" className="flex-1" onClick={handleDismiss}>
                        Not now
                    </Button>
                    <Button size="sm" className="flex-1" onClick={handleInstall}>
                        Install
                    </Button>
                </div>
            </div>
        </div>
    );
};
