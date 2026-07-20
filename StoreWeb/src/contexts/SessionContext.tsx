import { createContext, useContext, useState, useEffect, useRef, ReactNode, useCallback } from 'react';

// Define the shape of our global session state
interface SessionState {
    search: {
        query: string;
        selectedEnv: string;
        selectedPackageFamily: string;
        // eslint-disable-next-line @typescript-eslint/no-explicit-any
        results?: any;
    };
    query: {
        inputId: string;
        selectedType: string;
        selectedEnv: string;
        // eslint-disable-next-line @typescript-eslint/no-explicit-any
        results?: any;
    };
    packages: {
        inputId: string;
        selectedType: string;
        selectedEnv: string;
        filterText: string;
        selectedTypeFilter: string;
        // eslint-disable-next-line @typescript-eslint/no-explicit-any
        results?: any;
    };
    convert: {
        inputId: string;
        selectedType: string;
        // eslint-disable-next-line @typescript-eslint/no-explicit-any
        results?: any;
    };
    bulk: {
        chips: string[];
        // eslint-disable-next-line @typescript-eslint/no-explicit-any
        results?: any;
    };
}

const STORAGE_KEY = 'danstore_session';
const PERSIST_DEBOUNCE_MS = 300;

const defaultState: SessionState = {
    search: { query: '', selectedEnv: 'Production', selectedPackageFamily: 'Desktop' },
    query: { inputId: '', selectedType: 'ProductId', selectedEnv: 'Production' },
    packages: { inputId: '', selectedType: 'ProductId', selectedEnv: 'Production', filterText: '', selectedTypeFilter: 'All' },
    convert: { inputId: '', selectedType: 'ProductId' },
    bulk: { chips: [] },
};

interface SessionContextType {
    session: SessionState;
    updateTab: <K extends keyof SessionState>(tab: K, data: Partial<SessionState[K]>) => void;
    clearTab: <K extends keyof SessionState>(tab: K) => void;
    clearAll: () => void;
}

const SessionContext = createContext<SessionContextType | undefined>(undefined);

export const SessionProvider = ({ children }: { children: ReactNode }) => {
    const [session, setSession] = useState<SessionState>(() => {
        try {
            const stored = sessionStorage.getItem(STORAGE_KEY);
            if (!stored) return defaultState;
            const parsed = JSON.parse(stored);
            // Merge in case the shape evolved between deploys.
            return { ...defaultState, ...parsed };
        } catch {
            return defaultState;
        }
    });

    // Debounce sessionStorage writes — fast typing in the search box otherwise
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
        <SessionContext.Provider value={{ session, updateTab, clearTab, clearAll }}>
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
