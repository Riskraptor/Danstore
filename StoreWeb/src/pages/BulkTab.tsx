import { useState, useRef, useEffect } from 'react';
import { Button } from '@/components/ui/button';
import { Card } from '@/components/ui/card';
import { getPackages } from '@/services/api';
import { Loader2, Copy, Download, AlertCircle, FileText, ChevronDown, ChevronUp, Package, CheckCircle2, X } from 'lucide-react';
import { toast } from 'sonner';
import Header from '@/components/Header';
import Footer from '@/components/Footer';
import { copyToClipboard } from '@/lib/utils';

interface BulkResult {
    id: string;
    originalInput: string;
    status: 'pending' | 'loading' | 'success' | 'error';
    data?: any;
    error?: string;
    packages?: any[];
}

export const BulkTab = () => {
    const [inputValue, setInputValue] = useState('');
    const [chips, setChips] = useState<string[]>([]);
    const [results, setResults] = useState<BulkResult[]>([]);
    const [isProcessing, setIsProcessing] = useState(false);
    const [expandedRows, setExpandedRows] = useState<Set<string>>(new Set());
    const inputRef = useRef<HTMLInputElement>(null);

    // Smart Regex to extract potential IDs
    const extractIds = (text: string) => {
        const regex = /\b([9][a-zA-Z0-9]{11})\b|\b([a-zA-Z0-9.-]+_[a-zA-Z0-9]{13})\b/g;
        const matches = text.match(regex) || [];
        return [...new Set(matches)];
    };

    const handleInputChange = (e: React.ChangeEvent<HTMLInputElement>) => {
        setInputValue(e.target.value);
    };

    const handleKeyDown = (e: React.KeyboardEvent<HTMLInputElement>) => {
        if (['Enter', ',', ' '].includes(e.key)) {
            e.preventDefault();
            addChipsFromInput();
        } else if (e.key === 'Backspace' && !inputValue && chips.length > 0) {
            setChips(chips.slice(0, -1));
        }
    };

    const addChipsFromInput = () => {
        if (!inputValue.trim()) return;

        const extracted = extractIds(inputValue);
        if (extracted.length > 0) {
            const newChips = [...chips, ...extracted].filter((v, i, a) => a.indexOf(v) === i);
            setChips(newChips);
            setInputValue('');
        } else {
            if (inputValue.trim().length > 3) {
                if (!chips.includes(inputValue.trim())) {
                    setChips([...chips, inputValue.trim()]);
                }
                setInputValue('');
            }
        }
    };

    const handlePaste = (e: React.ClipboardEvent) => {
        e.preventDefault();
        const text = e.clipboardData.getData('text');
        const extracted = extractIds(text);

        if (extracted.length > 0) {
            const newChips = [...chips, ...extracted].filter((v, i, a) => a.indexOf(v) === i);
            setChips(newChips);
            toast.success(`added ${extracted.length} items`);
        } else {
            setInputValue(text);
        }
    };

    const removeChip = (chip: string) => {
        setChips(chips.filter(c => c !== chip));
    };

    const processBatch = async () => {
        if (chips.length === 0) return toast.error("Please add some IDs");

        setIsProcessing(true);
        const initialResults: BulkResult[] = chips.map(id => ({ id, originalInput: id, status: 'pending' }));
        setResults(initialResults);

        for (let i = 0; i < initialResults.length; i++) {
            const item = initialResults[i];
            setResults(prev => prev.map((r, idx) => idx === i ? { ...r, status: 'loading' } : r));

            try {
                const type = item.id.includes('_') ? 'PackageFamilyName' : 'ProductId';
                const data = await getPackages(item.id, type, 'Production');

                setResults(prev => prev.map((r, idx) => idx === i ? {
                    ...r,
                    status: 'success',
                    data: { title: data.productId },
                    packages: data.packages
                } : r));
            } catch (e) {
                setResults(prev => prev.map((r, idx) => idx === i ? { ...r, status: 'error', error: 'Failed' } : r));
            }
        }
        setIsProcessing(false);
        toast.success(`Processed ${chips.length} items`);
    };

    const toggleExpand = (id: string) => {
        const newSet = new Set(expandedRows);
        if (newSet.has(id)) newSet.delete(id);
        else newSet.add(id);
        setExpandedRows(newSet);
    };

    const copyLinks = (pkgList: any[]) => {
        if (!pkgList) return;
        const links = pkgList.map(p => p.url).join('\n');
        copyToClipboard(links);
    };

    const downloadTxt = () => {
        const allLinks = results
            .filter(r => r.status === 'success' && r.packages)
            .flatMap(r => r.packages?.map(p => p.url))
            .join('\n');

        if (!allLinks) return toast.error("No links generated yet");

        const blob = new Blob([allLinks], { type: 'text/plain' });
        const url = URL.createObjectURL(blob);
        const a = document.createElement('a');
        a.href = url;
        a.download = `danstore_bulk_${new Date().toISOString().slice(0, 10)}.txt`;
        a.click();
    };

    return (
        <div className="min-h-screen flex flex-col bg-background">
            <div className="fixed inset-0 overflow-hidden pointer-events-none">
                <div className="absolute -top-40 -left-40 w-80 h-80 bg-primary/5 rounded-full blur-3xl" />
                <div className="absolute top-1/2 -right-40 w-80 h-80 bg-accent/5 rounded-full blur-3xl" />
            </div>

            <Header />

            <main className="flex-1 container py-8 max-w-5xl mx-auto space-y-8 animate-fade-in relative">
                <div className="text-center space-y-4">
                    <h1 className="text-4xl md:text-5xl font-bold tracking-tight bg-gradient-to-r from-primary to-purple-600 bg-clip-text text-transparent">
                        Bulk Generator
                    </h1>
                    <p className="text-muted-foreground text-lg max-w-2xl mx-auto">
                        Extract IDs from logs or type them to generate links instantly.
                    </p>
                </div>

                <Card className="p-1 shadow-2xl border-primary/20 bg-background/60 backdrop-blur-xl">
                    <div className="p-6 space-y-6">
                        {/* Modern Chip Input Area */}
                        <div className="min-h-[120px] bg-muted/30 rounded-xl border border-primary/10 focus-within:border-primary/50 focus-within:ring-2 focus-within:ring-primary/20 transition-all p-2 flex flex-wrap content-start gap-2 cursor-text" onClick={() => inputRef.current?.focus()}>
                            {chips.map(chip => (
                                <div key={chip} className="flex items-center gap-1 bg-background border border-border px-2.5 py-1 rounded-md text-sm font-mono shadow-sm animate-in zoom-in-50 duration-200 group">
                                    {chip}
                                    <button onClick={(e) => { e.stopPropagation(); removeChip(chip); }} className="text-muted-foreground hover:text-destructive transition-colors">
                                        <X className="w-3.5 h-3.5" />
                                    </button>
                                </div>
                            ))}
                            <input
                                ref={inputRef}
                                type="text"
                                className="flex-1 min-w-[200px] bg-transparent border-none outline-none text-sm p-1 font-mono placeholder:font-sans placeholder:text-muted-foreground"
                                placeholder={chips.length === 0 ? "Paste messy text or type ID and press Enter..." : "Add more..."}
                                value={inputValue}
                                onChange={handleInputChange}
                                onKeyDown={handleKeyDown}
                                onPaste={handlePaste}
                            />
                        </div>

                        <div className="flex gap-4">
                            <Button size="lg" onClick={processBatch} disabled={isProcessing || chips.length === 0} className="flex-1 shadow-lg shadow-primary/25">
                                {isProcessing ? <Loader2 className="w-5 h-5 mr-2 animate-spin" /> : <Package className="w-5 h-5 mr-2" />}
                                {isProcessing ? `Processing ${chips.length} Items...` : `Generate Links (${chips.length})`}
                            </Button>
                            {results.some(r => r.status === 'success') && (
                                <Button variant="outline" size="lg" onClick={downloadTxt}>
                                    <Download className="w-4 h-4 mr-2" />
                                    Export .txt
                                </Button>
                            )}
                        </div>
                    </div>
                </Card>

                {/* Results List */}
                {results.length > 0 && (
                    <div className="space-y-4 animate-in slide-in-from-bottom-4 fade-in duration-500">
                        <div className="grid gap-3">
                            {results.map((res, i) => (
                                <div key={i} className="group">
                                    <div
                                        className={`
                                            p-4 rounded-lg border flex items-center justify-between transition-all cursor-pointer
                                            ${res.status === 'success' ? 'bg-card hover:border-primary/50' : ''}
                                            ${res.status === 'error' ? 'bg-destructive/5 border-destructive/20' : ''}
                                            ${res.status === 'loading' ? 'bg-muted/50' : ''}
                                        `}
                                        onClick={() => res.status === 'success' && toggleExpand(res.id)}
                                    >
                                        <div className="flex items-center gap-4">
                                            {res.status === 'loading' && <Loader2 className="w-5 h-5 animate-spin text-muted-foreground" />}
                                            {res.status === 'success' && <CheckCircle2 className="w-5 h-5 text-green-500" />}
                                            {res.status === 'error' && <AlertCircle className="w-5 h-5 text-destructive" />}
                                            {res.status === 'pending' && <div className="w-5 h-5 rounded-full border-2 border-muted" />}

                                            <div className="flex flex-col">
                                                <span className="font-mono font-medium">{res.id}</span>
                                                {res.status === 'success' && (
                                                    <span className="text-xs text-muted-foreground">{res.packages?.length} packages</span>
                                                )}
                                                {res.status === 'error' && <span className="text-xs text-destructive">Failed to load</span>}
                                            </div>
                                        </div>

                                        {res.status === 'success' && (
                                            <div className="flex items-center gap-2">
                                                <Button variant="ghost" size="sm" onClick={(e) => { e.stopPropagation(); copyLinks(res.packages || []); }}>
                                                    <Copy className="w-4 h-4" />
                                                </Button>
                                                {expandedRows.has(res.id) ? <ChevronUp className="w-4 h-4 text-muted-foreground" /> : <ChevronDown className="w-4 h-4 text-muted-foreground" />}
                                            </div>
                                        )}
                                    </div>

                                    {/* Inline Results Expansion */}
                                    {expandedRows.has(res.id) && res.packages && (
                                        <div className="mt-1 ml-4 border-l-2 border-primary/20 pl-4 space-y-2 animate-in slide-in-from-top-2">
                                            {res.packages.map((pkg: any, idx: number) => (
                                                <div key={idx} className="flex items-center justify-between p-2 bg-muted/30 rounded text-sm hover:bg-muted/50">
                                                    <div className="flex flex-col overflow-hidden">
                                                        <span className="font-medium truncate max-w-[300px] md:max-w-[500px]" title={pkg.name}>{pkg.name}</span>
                                                        <span className="text-xs text-muted-foreground">{pkg.architecture} • {pkg.version}</span>
                                                    </div>
                                                    <a href={pkg.url} className="shrink-0">
                                                        <Button size="sm" variant="secondary" className="h-8">
                                                            <Download className="w-3 h-3 mr-1" /> Download
                                                        </Button>
                                                    </a>
                                                </div>
                                            ))}
                                        </div>
                                    )}
                                </div>
                            ))}
                        </div>
                    </div>
                )}
            </main>
            <Footer />
        </div>
    );
};

