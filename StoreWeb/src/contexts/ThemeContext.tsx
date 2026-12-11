import { createContext, useContext, useEffect, useState, ReactNode } from 'react';
import { useBrowserState } from '@/lib/hydration';

type Theme = 'dark' | 'light' | 'system';

interface ThemeContextType {
    theme: Theme;
    setTheme: (theme: Theme) => void;
    resolvedTheme: 'dark' | 'light';
}

const ThemeContext = createContext<ThemeContextType | undefined>(undefined);

const STORAGE_KEY = 'danstore-theme';

/** The theme the visitor picked; storage can be unavailable (private mode). */
const readSavedTheme = (): Theme => {
    try {
        const saved = localStorage.getItem(STORAGE_KEY);
        return saved === 'dark' || saved === 'light' ? saved : 'system';
    } catch {
        return 'system';
    }
};

export function ThemeProvider({ children }: { children: ReactNode }) {
    // Pages rendered at build time follow the system theme (CSS does that
    // before any script runs); a saved choice applies once React has started.
    const [theme, setThemeState] = useBrowserState<Theme>(readSavedTheme, 'system');

    const [resolvedTheme, setResolvedTheme] = useState<'dark' | 'light'>('dark');

    useEffect(() => {
        const root = window.document.documentElement;

        const applyTheme = (newTheme: 'dark' | 'light') => {
            root.classList.remove('light', 'dark');
            root.classList.add(newTheme);
            setResolvedTheme(newTheme);

            // Browser chrome follows the page. index.html has one tag per
            // system scheme; a chosen theme overrides both.
            document.querySelectorAll('meta[name="theme-color"]').forEach((meta) => {
                meta.setAttribute('content', newTheme === 'dark' ? '#202228' : '#f7f9fc');
            });
        };

        if (theme === 'system') {
            const systemTheme = window.matchMedia('(prefers-color-scheme: dark)').matches ? 'dark' : 'light';
            applyTheme(systemTheme);

            // Listen for system theme changes
            const mediaQuery = window.matchMedia('(prefers-color-scheme: dark)');
            const handler = (e: MediaQueryListEvent) => applyTheme(e.matches ? 'dark' : 'light');
            mediaQuery.addEventListener('change', handler);
            return () => mediaQuery.removeEventListener('change', handler);
        } else {
            applyTheme(theme);
        }
    }, [theme]);

    const setTheme = (newTheme: Theme) => {
        try {
            localStorage.setItem(STORAGE_KEY, newTheme);
        } catch {
            // Not saved; the choice still applies until the page is closed.
        }
        setThemeState(newTheme);
    };

    return (
        <ThemeContext.Provider value={{ theme, setTheme, resolvedTheme }}>
            {children}
        </ThemeContext.Provider>
    );
}

export function useTheme() {
    const context = useContext(ThemeContext);
    if (context === undefined) {
        throw new Error('useTheme must be used within a ThemeProvider');
    }
    return context;
}
