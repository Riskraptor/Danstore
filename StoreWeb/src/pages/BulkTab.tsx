import { useState } from 'react';
import { Button } from '@/components/ui/button';
import { Textarea } from '@/components/ui/textarea';
import { Card } from '@/components/ui/card';
import { getPackages } from '@/services/api';
import { Loader2, Copy, Download, AlertCircle, FileText, ChevronDown, ChevronUp, Package, CheckCircle2 } from 'lucide-react';
import { toast } from 'sonner';
import Header from '@/components/Header';
import Footer from '@/components/Footer';

interface BulkResult {
    id: string;
    originalInput: string;
    status: 'pending' | 'loading' | 'success' | 'error';
    data?: any;
    error?: string;
    packages?: any[];
}

export const BulkTab = () => {
    const [input, setInput] = useState('');
    const [results, setResults] = useState<BulkResult[]>([]);
    const [isProcessing, setIsProcessing] = useState(false);
    const [expandedRows, setExpandedRows] = useState<Set<string>>(new Set());

    // Smart Regex to extract potential IDs (Product ID, PFN, etc)
    const extractIds = (text: string) => {
        // Matches: 
        // 1. Product IDs (12 alphanumeric, often starting with 9) -> [a-zA-Z0-9]{12}
        // 2. PackageFamilyNames (Name_PublisherId) -> [a-zA-Z0-9.-]+_[a-zA-Z0-9]{13}
        const regex = /\b([9][a-zA-Z0-9]{11})\b|\b([a-zA-Z0-9.-]+_[a-zA-Z0-9]{13})\b/g;
        const matches = text.match(regex) || [];
        return [...new Set(matches)]; // Unique only
    };

    const processBatch = async () => {
        const ids = extractIds(input);
        if (ids.length === 0) {
            // Fallback to simple line split if regex fails tailored user input
            const fallbackIds = input.split(/[\n,]+/).map(s => s.trim()).filter(x => x.length > 5);
            if (fallbackIds.length === 0) return toast.error("No valid IDs found. Please paste Product IDs or PackageFamilyNames.");
            ids.push(...fallbackIds);
        }

        setIsProcessing(true);
        // Initialize results state
        const initialResults: BulkResult[] = ids.map(id => ({ id, originalInput: id, status: 'pending' }));
        setResults(initialResults);

        // Process sequentially to be nice to the API
        for (let i = 0; i < initialResults.length; i++) {
            const item = initialResults[i];

            // Update status to loading
            setResults(prev => prev.map((r, idx) => idx === i ? { ...r, status: 'loading' } : r));

            try {
                // Heuristic for type
                const type = item.id.includes('_') ? 'PackageFamilyName' : 'ProductId';
                const data = await getPackages(item.id, type, 'Production');

                setResults(prev => prev.map((r, idx) => idx === i ? {
                    ...r,
                    status: 'success',
                    data: { title: data.productId }, // We don't get title from getPackages usually, just packages. 
                    packages: data.packages
                } : r));
            } catch (e) {
                setResults(prev => prev.map((r, idx) => idx === i ? { ...r, status: 'error', error: 'Failed to fetch' } : r));
            }
        }
        setIsProcessing(false);
        toast.success(`Processed ${ids.length} items`);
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
        navigator.clipboard.writeText(links);
        toast.success("Copied download links to clipboard");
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
                    <h1 className="text-5xl font-bold tracking-tight bg-gradient-to-r from-primary to-purple-600 bg-clip-text text-transparent">
                        Advanced Mass Link Generator
                    </h1>
                    <p className="text-muted-foreground text-lg max-w-2xl mx-auto">
                        Paste logs, lists, or dirty text. We'll extract the Product IDs and generate direct download links instantly.
                    </p>
                </div>

                <Card className="p-1 shadow-2xl border-primary/20 bg-background/60 backdrop-blur-xl">
                    <div className="p-6 space-y-4">
                        <div className="flex justify-between items-center">
                            <label className="text-sm font-semibold flex items-center gap-2">
                                <FileText className="w-4 h-4 text-primary" />
                                Input Data
                            </label>
                            <span className="text-xs text-muted-foreground">
                                Detects Product IDs (9WZ...) and PackageFamilyNames
                            </span>
                        </div>
                        <Textarea
                            placeholder="Example: check these apps: 9WZDNCRFJ3P6, Microsoft.WindowsTerminal_8wekyb3d8bbwe..."
                            rows={6}
                            className="font-mono text-sm bg-muted/30 focus:bg-background transition-colors border-primary/10 focus:border-primary"
                            value={input}
                            onChange={(e) => setInput(e.target.value)}
                        />
                        <div className="flex gap-4">
                            <Button size="lg" onClick={processBatch} disabled={isProcessing} className="flex-1 shadow-lg shadow-primary/25">
                                {isProcessing ? <Loader2 className="w-5 h-5 mr-2 animate-spin" /> : <Package className="w-5 h-5 mr-2" />}
                                {isProcessing ? 'Processing Batch...' : 'Generate Links'}
                            </Button>
                            {results.length > 0 && (
                                <Button variant="outline" size="lg" onClick={downloadTxt}>
                                    <Download className="w-4 h-4 mr-2" />
                                    Export All to .txt
                                </Button>
                            )}
                        </div>
                    </div>
                </Card>

                {results.length > 0 && (
                    <div className="space-y-4 animate-in slide-in-from-bottom-4 fade-in duration-500">
                        <div className="flex items-center justify-between">
                            <h3 className="text-xl font-bold flex items-center gap-2">
                                Results <span className="bg-primary/10 text-primary text-xs px-2 py-1 rounded-full">{results.filter(r => r.status === 'success').length}/{results.length}</span>
                            </h3>
                        </div>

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
                                                    <span className="text-xs text-muted-foreground">{res.packages?.length} packages found</span>
                                                )}
                                                {res.status === 'error' && (
                                                    <span className="text-xs text-destructive">{res.error}</span>
                                                )}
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

