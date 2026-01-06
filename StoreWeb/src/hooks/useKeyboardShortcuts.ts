import { useEffect, useCallback } from 'react';

interface ShortcutConfig {
    key: string;
    ctrl?: boolean;
    shift?: boolean;
    alt?: boolean;
    action: () => void;
    description: string;
}

const shortcuts: ShortcutConfig[] = [];
let commandPaletteCallback: (() => void) | null = null;

export const registerShortcut = (config: ShortcutConfig) => {
    const existing = shortcuts.findIndex(
        s => s.key === config.key && s.ctrl === config.ctrl && s.shift === config.shift && s.alt === config.alt
    );
    if (existing >= 0) {
        shortcuts[existing] = config;
    } else {
        shortcuts.push(config);
    }
};

export const setCommandPaletteCallback = (cb: () => void) => {
    commandPaletteCallback = cb;
};

export const getShortcuts = () => [...shortcuts];

export const useKeyboardShortcuts = (
    onOpenCommandPalette?: () => void,
    onNavigate?: (path: string) => void
) => {
    const handleKeyDown = useCallback((event: KeyboardEvent) => {
        const target = event.target as HTMLElement;
        const isInputField = target.tagName === 'INPUT' || target.tagName === 'TEXTAREA' || target.isContentEditable;

        // Command Palette: Ctrl+K or Cmd+K
        if ((event.ctrlKey || event.metaKey) && event.key === 'k') {
            event.preventDefault();
            if (onOpenCommandPalette) onOpenCommandPalette();
            else if (commandPaletteCallback) commandPaletteCallback();
            return;
        }

        // Don't trigger shortcuts when typing in inputs (except Ctrl+K)
        if (isInputField) return;

        // Navigation shortcuts
        if (event.ctrlKey || event.metaKey) {
            switch (event.key) {
                case 'p':
                    event.preventDefault();
                    onNavigate?.('/packages');
                    break;
                case 'q':
                    event.preventDefault();
                    onNavigate?.('/query');
                    break;
                case 'c':
                    // Only if not in selection mode
                    if (!window.getSelection()?.toString()) {
                        event.preventDefault();
                        onNavigate?.('/convert');
                    }
                    break;
                case 'b':
                    event.preventDefault();
                    onNavigate?.('/bulk');
                    break;
            }
        }

        // Quick shortcuts (no modifier)
        if (!event.ctrlKey && !event.metaKey && !event.altKey) {
            switch (event.key) {
                case '/':
                    event.preventDefault();
                    // Focus search input
                    const searchInput = document.querySelector('input[placeholder*="Search"]') as HTMLInputElement;
                    searchInput?.focus();
                    break;
                case 'Escape':
                    // Blur any focused element
                    (document.activeElement as HTMLElement)?.blur();
                    break;
            }
        }

        // Execute registered shortcuts
        for (const shortcut of shortcuts) {
            const ctrlMatch = shortcut.ctrl ? (event.ctrlKey || event.metaKey) : !(event.ctrlKey || event.metaKey);
            const shiftMatch = shortcut.shift ? event.shiftKey : !event.shiftKey;
            const altMatch = shortcut.alt ? event.altKey : !event.altKey;

            if (event.key.toLowerCase() === shortcut.key.toLowerCase() && ctrlMatch && shiftMatch && altMatch) {
                event.preventDefault();
                shortcut.action();
                return;
            }
        }
    }, [onOpenCommandPalette, onNavigate]);

    useEffect(() => {
        document.addEventListener('keydown', handleKeyDown);
        return () => document.removeEventListener('keydown', handleKeyDown);
    }, [handleKeyDown]);
};

// Shortcut descriptions for help display
export const SHORTCUT_DESCRIPTIONS = [
    { keys: ['Ctrl', 'K'], description: 'Open command palette' },
    { keys: ['Ctrl', 'P'], description: 'Go to Packages' },
    { keys: ['Ctrl', 'Q'], description: 'Go to Query' },
    { keys: ['Ctrl', 'C'], description: 'Go to Convert (when not selecting)' },
    { keys: ['Ctrl', 'B'], description: 'Go to Bulk' },
    { keys: ['/'], description: 'Focus search' },
    { keys: ['Esc'], description: 'Unfocus / Close' },
];

export default useKeyboardShortcuts;
