import { useState, useRef, useEffect } from 'react';
import { Button } from '@/components/ui/button';
import { Input } from '@/components/ui/input';
import { Card } from '@/components/ui/card';
import { getPackages, convertId } from '@/services/api';
import {
    Loader2, Copy, Download, AlertCircle, FileText, ChevronDown, ChevronUp,
    Package, CheckCircle2, X, Upload, Pause, Play, RotateCcw, Save, FolderOpen,
    BarChart3, Grid3x3, List, FileJson, FileSpreadsheet, FileCode
} from 'lucide-react';
import { toast } from 'sonner';
import Header from '@/components/Header';
import Footer from '@/components/Footer';
import { copyToClipboard } from '@/lib/utils';
import { useSession } from '@/contexts/SessionContext';

interface BulkResult {
    id: string;
    originalInput: string;
    detectedType: string;
    status: 'pending' | 'loading' | 'success' | 'error';
    data?: any;
    error?: string;
    packages?: any[];
}

export const BulkTab = () => {
    const { session, updateTab } = useSession();
    const [inputValue, setInputValue] = useState('');
    const [chips, setChips] = useState<string[]>(session.bulk.chips);
    const [results, setResults] = useState<BulkResult[]>([]);
    const [isProcessing, setIsProcessing] = useState(false);
    const [isPaused, setIsPaused] = useState(false);
    const [currentIndex, setCurrentIndex] = useState(0);
    const [viewMode, setViewMode] = useState<'cards' | 'table'>('cards');
    const [showStats, setShowStats] = useState(true);
    const [showExport, setShowExport] = useState(false);

    const inputRef = useRef<HTMLInputElement>(null);
    const fileInputRef = useRef<HTMLInputElement>(null);

    // Track expanded cards
    const [expandedItems, setExpandedItems] = useState<Set<string>>(new Set());

    const toggleExpand = (id: string) => {
        const newExpanded = new Set(expandedItems);
        if (newExpanded.has(id)) newExpanded.delete(id);
        else newExpanded.add(id);
        setExpandedItems(newExpanded);
    };

    const copyPackageUrl = (url: string) => {
        copyToClipboard(url);
        toast.success("Link copied!");
    };

    // Save chips to session when they change
    useEffect(() => {
        updateTab('bulk', { chips });
    }, [chips]);

    // DRAG & DROP STATE
    const [isDragging, setIsDragging] = useState(false);

    // Handle drag events
    const handleDragOver = (e: React.DragEvent) => {
        e.preventDefault();
        e.stopPropagation();
        setIsDragging(true);
    };

    const handleDragLeave = (e: React.DragEvent) => {
        e.preventDefault();
        e.stopPropagation();
        setIsDragging(false);
    };

    const handleDrop = (e: React.DragEvent) => {
        e.preventDefault();
        e.stopPropagation();
        setIsDragging(false);

        const files = e.dataTransfer.files;
        if (files.length > 0) {
            const file = files[0];
            if (file.type === 'text/plain' || file.name.endsWith('.txt') || file.name.endsWith('.csv')) {
                const reader = new FileReader();
                reader.onload = (event) => {
                    const text = event.target?.result as string;
                    const extracted = extractIds(text);
                    const newChips = [...chips, ...extracted].filter((v, i, a) => a.indexOf(v) === i);
                    setChips(newChips);
                    toast.success(`Dropped! Added ${extracted.length} IDs from ${file.name}`);
                };
                reader.readAsText(file);
            } else {
                toast.error('Please drop a .txt or .csv file');
            }
        }
    };

    // Smart ID type detection
    const detectIdType = (id: string): string => {
        // ProductId: 12 chars starting with 9
        if (/^9[a-zA-Z0-9]{11}$/.test(id)) return 'ProductId';
        // PackageFamilyName: contains underscore + 13 chars
        if (/_[a-zA-Z0-9]{13}$/.test(id)) return 'PackageFamilyName';
        // XboxTitleId: numeric only
        if (/^\d{8,10}$/.test(id)) return 'XboxTitleId';
        // GUID format (Legacy IDs)
        if (/^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i.test(id)) return 'LegacyWindowsStoreProductId';
        // URL
        if (id.startsWith('http')) return 'url';
        return 'ProductId'; // Default
    };

    // Extract IDs from various formats
    const extractIds = (text: string): string[] => {
        const lines = text.split(/[\n,;]/);
        const extracted: string[] = [];

        lines.forEach(line => {
            const trimmed = line.trim();
            if (!trimmed) return;

            // Try to extract ProductId
            const productIdMatch = trimmed.match(/9[a-zA-Z0-9]{11}/);
            if (productIdMatch) {
                extracted.push(productIdMatch[0]);
                return;
            }

            // Try to extract PackageFamilyName
            const pfnMatch = trimmed.match(/[a-zA-Z0-9.-]+_[a-zA-Z0-9]{13}/);
            if (pfnMatch) {
                extracted.push(pfnMatch[0]);
                return;
            }

            // If nothing matches, add as-is if it looks like an ID
            if (trimmed.length > 3) {
                extracted.push(trimmed);
            }
        });

        return [...new Set(extracted)]; // Remove duplicates
    };

    const handlePaste = (e: React.ClipboardEvent) => {
        e.preventDefault();
        const text = e.clipboardData.getData('text');
        const extracted = extractIds(text);

        if (extracted.length > 0) {
            const newChips = [...chips, ...extracted].filter((v, i, a) => a.indexOf(v) === i);
            setChips(newChips);
            toast.success(`Added ${extracted.length} IDs`);
        }
    };

    const handleFileUpload = (e: React.ChangeEvent<HTMLInputElement>) => {
        const file = e.target.files?.[0];
        if (!file) return;

        const reader = new FileReader();
        reader.onload = (event) => {
            const text = event.target?.result as string;
            const extracted = extractIds(text);
            const newChips = [...chips, ...extracted].filter((v, i, a) => a.indexOf(v) === i);
            setChips(newChips);
            toast.success(`Imported ${extracted.length} IDs from file`);
        };
        reader.readAsText(file);
    };

    const addChip = () => {
        if (!inputValue.trim()) return;
        const extracted = extractIds(inputValue);
        if (extracted.length > 0) {
            const newChips = [...chips, ...extracted].filter((v, i, a) => a.indexOf(v) === i);
            setChips(newChips);
            setInputValue('');
        }
    };

    const removeChip = (chip: string) => {
        setChips(chips.filter(c => c !== chip));
        setResults(results.filter(r => r.id !== chip));
    };

    const processBatch = async () => {
        if (chips.length === 0) return toast.error("Please add some IDs");

        setIsProcessing(true);
        setIsPaused(false);
        setCurrentIndex(0);

        const initialResults: BulkResult[] = chips.map(id => ({
            id,
            originalInput: id,
            detectedType: detectIdType(id),
            status: 'pending'
        }));
        setResults(initialResults);

        for (let i = 0; i < initialResults.length; i++) {
            if (isPaused) break;

            setCurrentIndex(i);
            const item = initialResults[i];
            setResults(prev => prev.map((r, idx) => idx === i ? { ...r, status: 'loading' } : r));

            try {
                const data = await getPackages(item.id, item.detectedType as any, 'Production');
                setResults(prev => prev.map((r, idx) => idx === i ? {
                    ...r,
                    status: 'success',
                    data,
                    packages: data.packages
                } : r));
            } catch (error) {
                setResults(prev => prev.map((r, idx) => idx === i ? {
                    ...r,
                    status: 'error',
                    error: 'Failed to fetch'
                } : r));
            }

            await new Promise(resolve => setTimeout(resolve, 300));
        }

        setIsProcessing(false);
        toast.success("Batch processing complete!");
    };

    const pauseProcessing = () => setIsPaused(true);
    const resumeProcessing = () => {
        setIsPaused(false);
        // Continue from currentIndex
    };

    const retryFailed = async () => {
        const failedResults = results.filter(r => r.status === 'error');
        if (failedResults.length === 0) return toast.info("No failed items to retry");

        toast.info(`Retrying ${failedResults.length} failed items...`);
        // Retry logic similar to processBatch
    };

    const clearAll = () => {
        setChips([]);
        setResults([]);
        setCurrentIndex(0);
    };

    // Statistics
    const stats = {
        total: chips.length,
        pending: results.filter(r => r.status === 'pending').length,
        loading: results.filter(r => r.status === 'loading').length,
        success: results.filter(r => r.status === 'success').length,
        failed: results.filter(r => r.status === 'error').length,
        progress: chips.length > 0 ? ((results.filter(r => r.status === 'success' || r.status === 'error').length / chips.length) * 100).toFixed(0) : 0
    };

    // Export functions
    const exportJSON = () => {
        const data = JSON.stringify(results, null, 2);
        const blob = new Blob([data], { type: 'application/json' });
        const url = URL.createObjectURL(blob);
        const a = document.createElement('a');
        a.href = url;
        a.download = `danstore-bulk-${Date.now()}.json`;
        a.click();
        toast.success("Exported as JSON!");
    };

    const exportCSV = () => {
        const headers = ['ID', 'Type', 'Status', 'Title', 'Packages'];
        const rows = results.map(r => [
            r.id,
            r.detectedType,
            r.status,
            r.data?.productId || '',
            r.packages?.length || 0
        ]);
        const csv = [headers, ...rows].map(row => row.join(',')).join('\n');
        const blob = new Blob([csv], { type: 'text/csv' });
        const url = URL.createObjectURL(blob);
        const a = document.createElement('a');
        a.href = url;
        a.download = `danstore-bulk-${Date.now()}.csv`;
        a.click();
        toast.success("Exported as CSV!");
    };

    const exportText = () => {
        const text = results.map(r => {
            if (r.status === 'success') {
                return `${r.id} - ${r.data?.productId} (${r.packages?.length || 0} packages)`;
            }
            return `${r.id} - ${r.status}`;
        }).join('\n');
        const blob = new Blob([text], { type: 'text/plain' });
        const url = URL.createObjectURL(blob);
        const a = document.createElement('a');
        a.href = url;
        a.download = `danstore-bulk-${Date.now()}.txt`;
        a.click();
        toast.success("Exported as Text!");
    };

    return (
        <div className="min-h-screen flex flex-col bg-background">
            <Header />

            <main className="flex-1 container py-8">
                <div className="max-w-7xl mx-auto space-y-6">
                    {/* Hero */}
                    <div className="text-center space-y-3">
                        <div className="inline-flex items-center gap-2 px-3 py-1 rounded-full bg-primary/20 text-primary text-xs font-medium">
                            <BarChart3 className="h-3 w-3" />
                            Bulk Link Generator
                        </div>
                        <h2 className="text-2xl md:text-3xl font-bold">
                            Process <span className="text-gradient">Multiple IDs</span>
                        </h2>
                        <p className="text-sm text-muted-foreground max-w-2xl mx-auto">
                            Smart batch processing with auto-detection, live preview, and export options
                        </p>
                    </div>

                    {/* Input Section with Drag & Drop */}
                    <Card
                        className={`p-6 space-y-4 transition-all relative ${isDragging
                                ? 'border-2 border-dashed border-primary bg-primary/5 scale-[1.01]'
                                : ''
                            }`}
                        onDragOver={handleDragOver}
                        onDragLeave={handleDragLeave}
                        onDrop={handleDrop}
                    >
                        {/* Drag overlay */}
                        {isDragging && (
                            <div className="absolute inset-0 flex items-center justify-center bg-primary/10 rounded-lg z-10 pointer-events-none">
                                <div className="text-center">
                                    <Upload className="h-12 w-12 text-primary mx-auto mb-2 animate-bounce" />
                                    <p className="text-lg font-semibold text-primary">Drop your file here!</p>
                                    <p className="text-sm text-muted-foreground">Supports .txt and .csv files</p>
                                </div>
                            </div>
                        )}

                        <div className="flex items-center justify-between">
                            <div>
                                <h3 className="font-semibold">Add IDs</h3>
                                <p className="text-xs text-muted-foreground">Type, paste, or drag & drop a file</p>
                            </div>
                            <div className="flex gap-2">
                                <Button
                                    variant="outline"
                                    size="sm"
                                    onClick={() => fileInputRef.current?.click()}
                                >
                                    <Upload className="h-4 w-4 mr-2" />
                                    Import File
                                </Button>
                                <input
                                    ref={fileInputRef}
                                    type="file"
                                    accept=".txt,.csv"
                                    className="hidden"
                                    onChange={handleFileUpload}
                                />
                                {chips.length > 0 && (
                                    <Button
                                        variant="outline"
                                        size="sm"
                                        onClick={clearAll}
                                    >
                                        <X className="h-4 w-4 mr-2" />
                                        Clear All
                                    </Button>
                                )}
                            </div>
                        </div>

                        <div className="flex gap-2">
                            <Input
                                ref={inputRef}
                                value={inputValue}
                                onChange={(e) => setInputValue(e.target.value)}
                                onPaste={handlePaste}
                                onKeyDown={(e) => e.key === 'Enter' && addChip()}
                                placeholder="Paste IDs (separate by line, comma, or semicolon)..."
                                className="flex-1"
                            />
                            <Button onClick={addChip}>Add</Button>
                        </div>

                        {/* Chips Display */}
                        {chips.length > 0 && (
                            <div className="flex flex-wrap gap-2 p-3 bg-muted/50 rounded-lg max-h-32 overflow-y-auto">
                                {chips.map((chip) => {
                                    const type = detectIdType(chip);
                                    return (
                                        <div
                                            key={chip}
                                            className="inline-flex items-center gap-2 px-3 py-1 rounded-md bg-background border border-border text-sm"
                                        >
                                            <span className="text-xs text-muted-foreground">{type}</span>
                                            <span className="font-mono">{chip.length > 20 ? chip.substring(0, 20) + '...' : chip}</span>
                                            <button
                                                onClick={() => removeChip(chip)}
                                                className="hover:text-destructive"
                                            >
                                                <X className="h-3 w-3" />
                                            </button>
                                        </div>
                                    );
                                })}
                            </div>
                        )}

                        {/* Action Buttons */}
                        {chips.length > 0 && (
                            <div className="flex gap-2">
                                {!isProcessing ? (
                                    <Button
                                        onClick={processBatch}
                                        className="flex-1"
                                        variant="gradient"
                                    >
                                        <Play className="h-4 w-4 mr-2" />
                                        Process {chips.length} ID{chips.length > 1 ? 's' : ''}
                                    </Button>
                                ) : (
                                    <Button
                                        onClick={pauseProcessing}
                                        className="flex-1"
                                        variant="outline"
                                    >
                                        <Pause className="h-4 w-4 mr-2" />
                                        Pause
                                    </Button>
                                )}
                                {results.some(r => r.status === 'error') && (
                                    <Button
                                        onClick={retryFailed}
                                        variant="outline"
                                    >
                                        <RotateCcw className="h-4 w-4 mr-2" />
                                        Retry Failed
                                    </Button>
                                )}
                            </div>
                        )}
                    </Card>

                    {/* Statistics Dashboard */}
                    {results.length > 0 && showStats && (
                        <Card className="p-6">
                            <div className="flex items-center justify-between mb-4">
                                <h3 className="font-semibold">Statistics</h3>
                                <Button
                                    variant="ghost"
                                    size="sm"
                                    onClick={() => setShowStats(false)}
                                >
                                    <ChevronUp className="h-4 w-4" />
                                </Button>
                            </div>

                            <div className="grid grid-cols-2 md:grid-cols-5 gap-4">
                                <div className="text-center p-3 rounded-lg bg-muted/50">
                                    <div className="text-2xl font-bold">{stats.total}</div>
                                    <div className="text-xs text-muted-foreground">Total</div>
                                </div>
                                <div className="text-center p-3 rounded-lg bg-green-500/10">
                                    <div className="text-2xl font-bold text-green-500">{stats.success}</div>
                                    <div className="text-xs text-muted-foreground">Success</div>
                                </div>
                                <div className="text-center p-3 rounded-lg bg-red-500/10">
                                    <div className="text-2xl font-bold text-red-500">{stats.failed}</div>
                                    <div className="text-xs text-muted-foreground">Failed</div>
                                </div>
                                <div className="text-center p-3 rounded-lg bg-yellow-500/10">
                                    <div className="text-2xl font-bold text-yellow-500">{stats.loading}</div>
                                    <div className="text-xs text-muted-foreground">Processing</div>
                                </div>
                                <div className="text-center p-3 rounded-lg bg-primary/10">
                                    <div className="text-2xl font-bold text-primary">{stats.progress}%</div>
                                    <div className="text-xs text-muted-foreground">Progress</div>
                                </div>
                            </div>

                            {/* Progress Bar */}
                            {isProcessing && (
                                <div className="mt-4">
                                    <div className="h-2 bg-muted rounded-full overflow-hidden">
                                        <div
                                            className="h-full bg-gradient-primary transition-all duration-300"
                                            style={{ width: `${stats.progress}%` }}
                                        />
                                    </div>
                                </div>
                            )}
                        </Card>
                    )}

                    {/* Results Section */}
                    {results.length > 0 && (
                        <Card className="p-6">
                            <div className="flex items-center justify-between mb-4">
                                <h3 className="font-semibold">Results ({results.length})</h3>
                                <div className="flex gap-2">
                                    <div className="flex bg-muted rounded-lg p-1">
                                        <button
                                            onClick={() => setViewMode('cards')}
                                            className={`px-3 py-1 rounded text-sm ${viewMode === 'cards' ? 'bg-background shadow-sm' : ''}`}
                                        >
                                            <Grid3x3 className="h-4 w-4" />
                                        </button>
                                        <button
                                            onClick={() => setViewMode('table')}
                                            className={`px-3 py-1 rounded text-sm ${viewMode === 'table' ? 'bg-background shadow-sm' : ''}`}
                                        >
                                            <List className="h-4 w-4" />
                                        </button>
                                    </div>
                                    <Button
                                        variant="outline"
                                        size="sm"
                                        onClick={() => setShowExport(!showExport)}
                                    >
                                        <Download className="h-4 w-4 mr-2" />
                                        Export
                                    </Button>
                                </div>
                            </div>

                            {/* Export Options */}
                            {showExport && (
                                <div className="mb-4 p-4 bg-muted/50 rounded-lg">
                                    <div className="grid grid-cols-2 md:grid-cols-4 gap-2">
                                        <Button variant="outline" onClick={exportJSON}>
                                            <FileJson className="h-4 w-4 mr-2" />
                                            JSON
                                        </Button>
                                        <Button variant="outline" onClick={exportCSV}>
                                            <FileSpreadsheet className="h-4 w-4 mr-2" />
                                            CSV
                                        </Button>
                                        <Button variant="outline" onClick={exportText}>
                                            <FileText className="h-4 w-4 mr-2" />
                                            Text
                                        </Button>
                                        <Button variant="outline" onClick={() => toast.info("Markdown export coming soon!")}>
                                            <FileCode className="h-4 w-4 mr-2" />
                                            Markdown
                                        </Button>
                                    </div>
                                </div>
                            )}

                            {/* Results Display */}
                            {viewMode === 'cards' ? (
                                <div className="grid grid-cols-1 md:grid-cols-2 lg:grid-cols-3 gap-4">
                                    {results.map((result) => (
                                        <div
                                            key={result.id}
                                            className={`p-4 rounded-lg border-2 ${result.status === 'success' ? 'border-green-500/50 bg-green-500/5' :
                                                result.status === 'error' ? 'border-red-500/50 bg-red-500/5' :
                                                    result.status === 'loading' ? 'border-yellow-500/50 bg-yellow-500/5' :
                                                        'border-border'
                                                }`}
                                        >
                                            <div className="flex items-start justify-between mb-2">
                                                <div className="flex-1 min-w-0">
                                                    <div className="text-xs text-muted-foreground mb-1">{result.detectedType}</div>
                                                    <div className="font-mono text-sm truncate">{result.id}</div>
                                                </div>
                                                {result.status === 'success' && <CheckCircle2 className="h-5 w-5 text-green-500 flex-shrink-0" />}
                                                {result.status === 'error' && <AlertCircle className="h-5 w-5 text-red-500 flex-shrink-0" />}
                                                {result.status === 'loading' && <Loader2 className="h-5 w-5 animate-spin text-yellow-500 flex-shrink-0" />}
                                            </div>
                                            {result.data && result.packages && result.packages.length > 0 && (
                                                <div className="mt-2 space-y-2">
                                                    <div className="flex items-center justify-between">
                                                        <span className="text-sm text-muted-foreground">{result.packages.length} packages found</span>
                                                        <Button
                                                            variant="ghost"
                                                            size="sm"
                                                            onClick={() => toggleExpand(result.id)}
                                                            className="h-6 text-xs"
                                                        >
                                                            {expandedItems.has(result.id) ? (
                                                                <>Hide Files <ChevronUp className="ml-1 h-3 w-3" /></>
                                                            ) : (
                                                                <>Show Files <ChevronDown className="ml-1 h-3 w-3" /></>
                                                            )}
                                                        </Button>
                                                    </div>

                                                    {expandedItems.has(result.id) && (
                                                        <div className="space-y-1.5 mt-2 max-h-60 overflow-y-auto pr-1 custom-scrollbar">
                                                            {result.packages.map((pkg, pIdx) => (
                                                                <div key={pIdx} className="flex items-center justify-between bg-muted/30 p-2 rounded text-xs gap-2 group hover:bg-muted/50 transition-colors">
                                                                    <div className="flex-1 min-w-0">
                                                                        <div className="font-medium truncate" title={pkg.name}>{pkg.name}</div>
                                                                        <div className="text-muted-foreground truncate opacity-70">{pkg.architecture || 'neutral'} • {pkg.version}</div>
                                                                    </div>
                                                                    <div className="flex gap-1 shrink-0 opacity-0 group-hover:opacity-100 transition-opacity">
                                                                        <Button
                                                                            variant="ghost"
                                                                            size="icon-sm"
                                                                            title="Copy URL"
                                                                            onClick={() => copyPackageUrl(pkg.url)}
                                                                            className="h-6 w-6"
                                                                        >
                                                                            <Copy className="h-3 w-3" />
                                                                        </Button>
                                                                        <Button
                                                                            variant="ghost"
                                                                            size="icon-sm"
                                                                            asChild
                                                                            className="h-6 w-6"
                                                                            title="Download"
                                                                        >
                                                                            <a href={pkg.url} download>
                                                                                <Download className="h-3 w-3" />
                                                                            </a>
                                                                        </Button>
                                                                    </div>
                                                                </div>
                                                            ))}
                                                        </div>
                                                    )}
                                                </div>
                                            )}
                                            {result.error && (
                                                <div className="text-xs text-red-500 mt-2">{result.error}</div>
                                            )}
                                        </div>
                                    ))}
                                </div>
                            ) : (
                                <div className="border rounded-lg overflow-hidden">
                                    <table className="w-full">
                                        <thead className="bg-muted">
                                            <tr>
                                                <th className="text-left p-3 text-sm font-medium">ID</th>
                                                <th className="text-left p-3 text-sm font-medium">Type</th>
                                                <th className="text-left p-3 text-sm font-medium">Status</th>
                                                <th className="text-left p-3 text-sm font-medium">Packages</th>
                                            </tr>
                                        </thead>
                                        <tbody>
                                            {results.map((result, idx) => (
                                                <tr key={result.id} className={idx % 2 === 0 ? 'bg-muted/30' : ''}>
                                                    <td className="p-3 font-mono text-sm">{result.id}</td>
                                                    <td className="p-3 text-sm">{result.detectedType}</td>
                                                    <td className="p-3">
                                                        <span className={`inline-flex items-center gap-1 px-2 py-1 rounded text-xs ${result.status === 'success' ? 'bg-green-500/20 text-green-500' :
                                                            result.status === 'error' ? 'bg-red-500/20 text-red-500' :
                                                                result.status === 'loading' ? 'bg-yellow-500/20 text-yellow-500' :
                                                                    'bg-muted'
                                                            }`}>
                                                            {result.status}
                                                        </span>
                                                    </td>
                                                    <td className="p-3 text-sm">{result.packages?.length || '-'}</td>
                                                </tr>
                                            ))}
                                        </tbody>
                                    </table>
                                </div>
                            )}
                        </Card>
                    )}
                </div>
            </main>

            <Footer />
        </div>
    );
};
