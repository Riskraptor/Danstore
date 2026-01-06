import { useState, useEffect } from 'react';
import { Command } from 'cmdk';
import { useNavigate } from 'react-router-dom';
import {
    Search,
    Package,
    FileText,
    RefreshCw,
    Layers,
    Download,
    Moon,
    Sun,
    Settings,
    Keyboard,
    X
} from 'lucide-react';
import { setCommandPaletteCallback, SHORTCUT_DESCRIPTIONS } from '@/hooks/useKeyboardShortcuts';

interface CommandPaletteProps {
    open: boolean;
    onOpenChange: (open: boolean) => void;
}

const CommandPalette = ({ open, onOpenChange }: CommandPaletteProps) => {
    const navigate = useNavigate();
    const [search, setSearch] = useState('');
    const [showShortcuts, setShowShortcuts] = useState(false);

    // Register this as the command palette opener
    useEffect(() => {
        setCommandPaletteCallback(() => onOpenChange(true));
        return () => setCommandPaletteCallback(() => { });
    }, [onOpenChange]);

    const runCommand = (command: () => void) => {
        onOpenChange(false);
        command();
    };

    const commands = [
        {
            group: 'Navigation',
            items: [
                { icon: Search, label: 'Search', shortcut: '/', action: () => navigate('/') },
                { icon: Package, label: 'Packages', shortcut: 'Ctrl+P', action: () => navigate('/packages') },
                { icon: FileText, label: 'Query', shortcut: 'Ctrl+Q', action: () => navigate('/query') },
                { icon: RefreshCw, label: 'Convert', shortcut: 'Ctrl+C', action: () => navigate('/convert') },
                { icon: Layers, label: 'Bulk', shortcut: 'Ctrl+B', action: () => navigate('/bulk') },
            ]
        },
        {
            group: 'Actions',
            items: [
                {
                    icon: Download,
                    label: 'Export History',
                    action: () => {
                        const history = localStorage.getItem('danstore_history');
                        const session = sessionStorage.getItem('danstore_session');
                        const data = { history: JSON.parse(history || '[]'), session: JSON.parse(session || '{}'), exportedAt: new Date().toISOString() };
                        const blob = new Blob([JSON.stringify(data, null, 2)], { type: 'application/json' });
                        const url = URL.createObjectURL(blob);
                        const a = document.createElement('a');
                        a.href = url;
                        a.download = `danstore-backup-${new Date().toISOString().split('T')[0]}.json`;
                        a.click();
                        URL.revokeObjectURL(url);
                    }
                },
                {
                    icon: Keyboard,
                    label: 'Keyboard Shortcuts',
                    action: () => setShowShortcuts(true)
                },
            ]
        }
    ];

    if (!open) return null;

    return (
        <div className="fixed inset-0 z-50">
            {/* Backdrop */}
            <div
                className="absolute inset-0 bg-black/50 backdrop-blur-sm"
                onClick={() => onOpenChange(false)}
            />

            {/* Command Dialog */}
            <div className="absolute left-1/2 top-[20%] -translate-x-1/2 w-full max-w-lg">
                <Command className="rounded-xl border border-border bg-popover shadow-2xl overflow-hidden animate-scale-in">
                    <div className="flex items-center border-b border-border px-3">
                        <Search className="h-4 w-4 text-muted-foreground mr-2" />
                        <Command.Input
                            placeholder="Type a command or search..."
                            value={search}
                            onValueChange={setSearch}
                            className="flex h-12 w-full bg-transparent text-sm outline-none placeholder:text-muted-foreground"
                        />
                        <button
                            onClick={() => onOpenChange(false)}
                            className="p-1.5 rounded-md hover:bg-muted transition-colors"
                        >
                            <X className="h-4 w-4 text-muted-foreground" />
                        </button>
                    </div>

                    <Command.List className="max-h-80 overflow-y-auto p-2">
                        <Command.Empty className="py-6 text-center text-sm text-muted-foreground">
                            No results found.
                        </Command.Empty>

                        {commands.map((group) => (
                            <Command.Group key={group.group} heading={group.group} className="mb-2">
                                <div className="px-2 py-1.5 text-xs font-medium text-muted-foreground">
                                    {group.group}
                                </div>
                                {group.items.map((item) => (
                                    <Command.Item
                                        key={item.label}
                                        value={item.label}
                                        onSelect={() => runCommand(item.action)}
                                        className="flex items-center gap-3 px-3 py-2.5 rounded-lg cursor-pointer text-sm hover:bg-muted transition-colors aria-selected:bg-muted"
                                    >
                                        <item.icon className="h-4 w-4 text-muted-foreground" />
                                        <span className="flex-1">{item.label}</span>
                                        {item.shortcut && (
                                            <span className="text-xs text-muted-foreground bg-muted px-1.5 py-0.5 rounded">
                                                {item.shortcut}
                                            </span>
                                        )}
                                    </Command.Item>
                                ))}
                            </Command.Group>
                        ))}
                    </Command.List>

                    <div className="border-t border-border px-3 py-2 flex items-center justify-between text-xs text-muted-foreground">
                        <span>Press <kbd className="px-1.5 py-0.5 rounded bg-muted font-mono">Esc</kbd> to close</span>
                        <span className="flex items-center gap-1">
                            <kbd className="px-1.5 py-0.5 rounded bg-muted font-mono">↑↓</kbd> to navigate
                            <kbd className="px-1.5 py-0.5 rounded bg-muted font-mono">↵</kbd> to select
                        </span>
                    </div>
                </Command>

                {/* Shortcuts Help Modal */}
                {showShortcuts && (
                    <div className="fixed inset-0 z-[60] flex items-center justify-center">
                        <div className="absolute inset-0 bg-black/50" onClick={() => setShowShortcuts(false)} />
                        <div className="relative bg-popover rounded-xl border border-border p-6 w-full max-w-md shadow-2xl animate-scale-in">
                            <h3 className="text-lg font-semibold mb-4 flex items-center gap-2">
                                <Keyboard className="h-5 w-5 text-primary" />
                                Keyboard Shortcuts
                            </h3>
                            <div className="space-y-3">
                                {SHORTCUT_DESCRIPTIONS.map((shortcut, idx) => (
                                    <div key={idx} className="flex items-center justify-between">
                                        <span className="text-sm text-muted-foreground">{shortcut.description}</span>
                                        <div className="flex gap-1">
                                            {shortcut.keys.map((key, i) => (
                                                <kbd key={i} className="px-2 py-1 rounded bg-muted text-xs font-mono">
                                                    {key}
                                                </kbd>
                                            ))}
                                        </div>
                                    </div>
                                ))}
                            </div>
                            <button
                                onClick={() => setShowShortcuts(false)}
                                className="mt-4 w-full py-2 rounded-lg bg-primary text-primary-foreground text-sm font-medium hover:bg-primary/90 transition-colors"
                            >
                                Got it!
                            </button>
                        </div>
                    </div>
                )}
            </div>
        </div>
    );
};

export default CommandPalette;
