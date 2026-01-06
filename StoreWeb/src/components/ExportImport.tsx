import { useState, useRef } from 'react';
import { Download, Upload, Check, AlertCircle } from 'lucide-react';
import { Button } from './ui/button';
import { toast } from 'sonner';

interface ExportImportProps {
    onImport?: () => void;
}

export const ExportImport = ({ onImport }: ExportImportProps) => {
    const [importing, setImporting] = useState(false);
    const fileInputRef = useRef<HTMLInputElement>(null);

    const handleExport = () => {
        try {
            const history = localStorage.getItem('danstore_history');
            const session = sessionStorage.getItem('danstore_session');
            const historyLimit = localStorage.getItem('danstore_history_limit');
            const historyDays = localStorage.getItem('danstore_history_days');

            const exportData = {
                version: '2.0.0',
                exportedAt: new Date().toISOString(),
                data: {
                    history: history ? JSON.parse(history) : [],
                    session: session ? JSON.parse(session) : {},
                    settings: {
                        historyLimit: historyLimit ? parseInt(historyLimit) : 20,
                        historyDays: historyDays ? parseInt(historyDays) : 30,
                    }
                }
            };

            const blob = new Blob([JSON.stringify(exportData, null, 2)], { type: 'application/json' });
            const url = URL.createObjectURL(blob);
            const a = document.createElement('a');
            a.href = url;
            a.download = `danstore-backup-${new Date().toISOString().split('T')[0]}.json`;
            document.body.appendChild(a);
            a.click();
            document.body.removeChild(a);
            URL.revokeObjectURL(url);

            toast.success('Data exported successfully!', {
                description: 'Your history and settings have been saved.',
                icon: <Check className="h-4 w-4" />
            });
        } catch (error) {
            toast.error('Export failed', {
                description: 'Could not export your data. Please try again.',
                icon: <AlertCircle className="h-4 w-4" />
            });
        }
    };

    const handleImport = (event: React.ChangeEvent<HTMLInputElement>) => {
        const file = event.target.files?.[0];
        if (!file) return;

        setImporting(true);
        const reader = new FileReader();

        reader.onload = (e) => {
            try {
                const content = e.target?.result as string;
                const importData = JSON.parse(content);

                // Validate structure
                if (!importData.data || !importData.version) {
                    throw new Error('Invalid backup file format');
                }

                // Import history
                if (importData.data.history && Array.isArray(importData.data.history)) {
                    localStorage.setItem('danstore_history', JSON.stringify(importData.data.history));
                }

                // Import session
                if (importData.data.session) {
                    sessionStorage.setItem('danstore_session', JSON.stringify(importData.data.session));
                }

                // Import settings
                if (importData.data.settings) {
                    if (importData.data.settings.historyLimit) {
                        localStorage.setItem('danstore_history_limit', importData.data.settings.historyLimit.toString());
                    }
                    if (importData.data.settings.historyDays) {
                        localStorage.setItem('danstore_history_days', importData.data.settings.historyDays.toString());
                    }
                }

                toast.success('Data imported successfully!', {
                    description: `Imported from backup created on ${new Date(importData.exportedAt).toLocaleDateString()}`,
                    icon: <Check className="h-4 w-4" />
                });

                // Trigger refresh
                onImport?.();

                // Reload to apply changes
                setTimeout(() => window.location.reload(), 1000);
            } catch (error) {
                toast.error('Import failed', {
                    description: 'Invalid backup file. Please check the file and try again.',
                    icon: <AlertCircle className="h-4 w-4" />
                });
            } finally {
                setImporting(false);
                // Reset file input
                if (fileInputRef.current) fileInputRef.current.value = '';
            }
        };

        reader.onerror = () => {
            toast.error('Import failed', {
                description: 'Could not read the file. Please try again.',
                icon: <AlertCircle className="h-4 w-4" />
            });
            setImporting(false);
        };

        reader.readAsText(file);
    };

    return (
        <div className="flex items-center gap-2">
            <Button
                variant="outline"
                size="sm"
                onClick={handleExport}
                className="gap-2"
            >
                <Download className="h-3.5 w-3.5" />
                Export
            </Button>

            <input
                ref={fileInputRef}
                type="file"
                accept=".json"
                onChange={handleImport}
                className="hidden"
                id="import-file"
            />
            <Button
                variant="outline"
                size="sm"
                onClick={() => fileInputRef.current?.click()}
                disabled={importing}
                className="gap-2"
            >
                <Upload className="h-3.5 w-3.5" />
                {importing ? 'Importing...' : 'Import'}
            </Button>
        </div>
    );
};

export default ExportImport;
