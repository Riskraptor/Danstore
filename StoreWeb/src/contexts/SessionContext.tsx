import { createContext, useContext, useState, useEffect, ReactNode } from 'react';

// Define the shape of our global session state
interface SessionState {
    search: {
        query: string;
        family: string;
        selectedEnv: string;
        selectedPackageFamily: string;
        results?: any;
    };
    query: {
        inputId: string;
        selectedType: string;
        selectedEnv: string;
        results?: any;
    };
    packages: {
        inputId: string;
        selectedType: string;
        selectedEnv: string;
        filterText: string;
        selectedTypeFilter: string;
        results?: any;
    };
    convert: {
        inputId: string;
        selectedType: string;
        results?: any;
    };
    bulk: {
        chips: string[];
        results?: any;
    };
}

const defaultState: SessionState = {
    search: { query: '', family: 'Desktop', selectedEnv: 'Production', selectedPackageFamily: 'Desktop' },
    query: { inputId: '', selectedType: 'ProductId', selectedEnv: 'Production' },
    packages: { inputId: '', selectedType: 'ProductId', selectedEnv: 'Production', filterText: '', selectedTypeFilter: 'All' },
    convert: { inputId: '', selectedType: 'ProductId' },
    bulk: { chips: [] },
};

interface SessionContextType {
    session: SessionState;
    updateTab: (tab: keyof SessionState, data: Partial<SessionState[typeof tab]>) => void;
    clearTab: (tab: keyof SessionState) => void;
    clearAll: () => void;
}

const SessionContext = createContext<SessionContextType | undefined>(undefined);

export const SessionProvider = ({ children }: { children: ReactNode }) => {
    const [session, setSession] = useState<SessionState>(() => {
        // Load from sessionStorage on mount
        try {
            const stored = sessionStorage.getItem('danstore_session');
            return stored ? JSON.parse(stored) : defaultState;
        } catch {
            return defaultState;
        }
    });

    // Save to sessionStorage whenever session changes
    useEffect(() => {
        try {
            sessionStorage.setItem('danstore_session', JSON.stringify(session));
        } catch (error) {
            console.error('Failed to save session:', error);
        }
    }, [session]);

    const updateTab = (tab: keyof SessionState, data: Partial<SessionState[typeof tab]>) => {
        setSession(prev => ({
            ...prev,
            [tab]: { ...prev[tab], ...data }
        }));
    };

    const clearTab = (tab: keyof SessionState) => {
        setSession(prev => ({
            ...prev,
            [tab]: defaultState[tab]
        }));
    };

    const clearAll = () => {
        setSession(defaultState);
        sessionStorage.removeItem('danstore_session');
    };

    return (
        <SessionContext.Provider value={{ session, updateTab, clearTab, clearAll }}>
            {children}
        </SessionContext.Provider>
    );
};

export const useSession = () => {
    const context = useContext(SessionContext);
    if (!context) {
        throw new Error('useSession must be used within SessionProvider');
    }
    return context;
};
