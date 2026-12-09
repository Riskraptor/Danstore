import { createContext, useContext, useState, useEffect, useRef, ReactNode, useCallback } from 'react';
import { useStartedHydrating } from '@/lib/hydration';

// Define the shape of our global session state
interface SessionState {
    search: {
        query: string;
        selectedEnv: string;
        selectedPackageFamily: string;
    };
    query: {
        inputId: string;
        selectedType: string;
        selectedEnv: string;
    };
    packages: {
        inputId: string;
        selectedType: string;
        selectedEnv: string;
        filterText: string;
        selectedTypeFilter: string;
    };
    convert: {
        inputId: string;
        selectedType: string;
    };
}

const STORAGE_KEY = 'danstore_session';
const PERSIST_DEBOUNCE_MS = 300;

const defaultState: SessionState = {
    search: { query: '', selectedEnv: 'Production', selectedPackageFamily: 'Desktop' },
    query: { inputId: '', selectedType: 'ProductId', selectedEnv: 'Production' },
    packages: { inputId: '', selectedType: 'ProductId', selectedEnv: 'Production', filterText: '', selectedTypeFilter: 'All' },
    convert: { inputId: '', selectedType: 'ProductId' },
};

interface SessionContextType {
    session: SessionState;
    /**
     * Changes when a page rendered at build time restores what was typed
     * before a reload. The tools read the session once, when they mount, so
     * they are keyed on this to pick it up.
     */
    restoreKey: number;
    updateTab: <K extends keyof SessionState>(tab: K, data: Partial<SessionState[K]>) => void;
    clearTab: <K extends keyof SessionState>(tab: K) => void;
    clearAll: () => void;
}

const SessionContext = createContext<SessionContextType | undefined>(undefined);

/** What was typed before the page reloaded, or `defaultState` itself if nothing was. */
const readSavedSession = (): SessionState => {
    try {
        const stored = sessionStorage.getItem(STORAGE_KEY);
        if (!stored) return defaultState;
        const parsed = JSON.parse(stored);
        // Merge in case the shape evolved between deploys.
        return { ...defaultState, ...parsed };
    } catch {
        return defaultState;
    }
};

export const SessionProvider = ({ children }: { children: ReactNode }) => {
    // Pages rendered at build time start empty, as their HTML does, and
    // restore the saved session once React has started.
    const startedHydrating = useStartedHydrating();
    const [session, setSession] = useState<SessionState>(() => (startedHydrating ? defaultState : readSavedSession()));
    const [restoreKey, setRestoreKey] = useState(0);
    useEffect(() => {
        if (!startedHydrating) return;
        const saved = readSavedSession();
        if (saved === defaultState) return;
        setSession(saved);
        setRestoreKey(1);
    }, [startedHydrating]);

    // Debounce sessionStorage writes: fast typing in the search box otherwise
    // triggers a setItem on every keystroke.
    const persistTimer = useRef<number | null>(null);
    useEffect(() => {
        if (persistTimer.current !== null) {
            window.clearTimeout(persistTimer.current);
        }
        persistTimer.current = window.setTimeout(() => {
            try {
                sessionStorage.setItem(STORAGE_KEY, JSON.stringify(session));
            } catch (error) {
                console.error('Failed to save session:', error);
            }
        }, PERSIST_DEBOUNCE_MS);

        return () => {
            if (persistTimer.current !== null) {
                window.clearTimeout(persistTimer.current);
            }
        };
    }, [session]);

    const updateTab = useCallback(<K extends keyof SessionState>(tab: K, data: Partial<SessionState[K]>) => {
        setSession(prev => ({
            ...prev,
            [tab]: { ...prev[tab], ...data },
        }));
    }, []);

    const clearTab = useCallback(<K extends keyof SessionState>(tab: K) => {
        setSession(prev => ({
            ...prev,
            [tab]: defaultState[tab],
        }));
    }, []);

    const clearAll = useCallback(() => {
        setSession(defaultState);
        try {
            sessionStorage.removeItem(STORAGE_KEY);
        } catch {
            // ignore
        }
    }, []);

    return (
        <SessionContext.Provider value={{ session, restoreKey, updateTab, clearTab, clearAll }}>
            {children}
        </SessionContext.Provider>
    );
};

// eslint-disable-next-line react-refresh/only-export-components
export const useSession = () => {
    const context = useContext(SessionContext);
    if (!context) {
        throw new Error('useSession must be used within SessionProvider');
    }
    return context;
};
