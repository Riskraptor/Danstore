import { useState } from 'react';
import { useNavigate } from 'react-router-dom';
import { useKeyboardShortcuts } from '@/hooks/useKeyboardShortcuts';
import CommandPalette from './CommandPalette';

interface AppShellProps {
    children: React.ReactNode;
}

export const AppShell = ({ children }: AppShellProps) => {
    const [commandPaletteOpen, setCommandPaletteOpen] = useState(false);
    const navigate = useNavigate();

    // Register keyboard shortcuts
    useKeyboardShortcuts(
        () => setCommandPaletteOpen(true),
        (path) => navigate(path)
    );

    return (
        <>
            {children}
            <CommandPalette
                open={commandPaletteOpen}
                onOpenChange={setCommandPaletteOpen}
            />
        </>
    );
};

export default AppShell;
