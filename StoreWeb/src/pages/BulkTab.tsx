import { useState } from 'react';
import { Button } from '@/components/ui/button';
import { Textarea } from '@/components/ui/textarea';
import { Card } from '@/components/ui/card';
import { useMutation } from '@tanstack/react-query';
import { fetchPackages } from '@/services/api';
import { Loader2, Copy, Check, Download, AlertCircle } from 'lucide-react';
import { toast } from 'sonner';

export const BulkTab = () => {
    const [input, setInput] = useState('');
    const [results, setResults] = useState<any[]>([]);

    // We process IDs sequentially or in parallel? Parallel is faster but might hit rate limits.
    // Let's do sequential for safety for now, or small batches.
    const [isProcessing, setIsProcessing] = useState(false);

    const processIds = async () => {
        const ids = input.split(/[\n,]+/).map(s => s.trim()).filter(Boolean);
        if (ids.length === 0) return toast.error("Please enter some IDs");

        setIsProcessing(true);
        setResults([]);

        const newResults = [];

        for (const id of ids) {
            try {
                // Determine type (simple guess)
                const type = id.length > 20 ? 'PackageFamilyName' : 'ProductId';

                // Fetch
                const data = await fetchPackages({ id, type, environment: 'Production' });
                newResults.push({ id, status: 'success', count: data.packages.length, productId: data.productId });
            } catch (e) {
                newResults.push({ id, status: 'error' });
            }
            setResults([...newResults]); // Progressive update
        }

        setIsProcessing(false);
        toast.success(`Processed ${ids.length} items`);
    };

    return (
        <div className="max-w-4xl mx-auto space-y-8 animate-fade-in p-6">
            <div className="text-center space-y-4">
                <h1 className="text-4xl font-bold tracking-tight bg-gradient-to-r from-primary to-purple-600 bg-clip-text text-transparent">
                    Bulk Generator
                </h1>
                <p className="text-muted-foreground max-w-2xl mx-auto">
                    Paste a list of Product IDs or PackageFamilyNames (one per line) to generate links for all of them at once.
                </p>
            </div>

            <Card className="p-6 border-border/50 shadow-lg backdrop-blur-sm bg-card/50">
                <div className="space-y-4">
                    <label className="text-sm font-medium">Input IDs (One per line)</label>
                    <Textarea
                        placeholder="9WZDNCRFJ3P6&#10;Microsoft.WindowsTerminal_8wekyb3d8bbwe"
                        rows={8}
                        className="font-mono text-sm"
                        value={input}
                        onChange={(e) => setInput(e.target.value)}
                    />
                    <Button onClick={processIds} disabled={isProcessing} className="w-full">
                        {isProcessing ? <Loader2 className="w-4 h-4 mr-2 animate-spin" /> : <Download className="w-4 h-4 mr-2" />}
                        {isProcessing ? 'Processing Batch...' : 'Generate All Links'}
                    </Button>
                </div>
            </Card>

            {results.length > 0 && (
                <div className="space-y-2">
                    <h3 className="font-semibold">Results</h3>
                    <div className="grid gap-2">
                        {results.map((res, i) => (
                            <div key={i} className={`p-3 rounded border flex items-center justify-between ${res.status === 'success' ? 'bg-green-500/10 border-green-500/20' : 'bg-red-500/10 border-red-500/20'}`}>
                                <span className="font-mono text-sm">{res.id}</span>
                                {res.status === 'success' ? (
                                    <div className="flex items-center gap-2">
                                        <span className="text-xs text-green-500 font-medium">Found {res.count} packages</span>
                                        <a href={`/?id=${res.id}`} target="_blank" className="text-xs text-primary underline">View</a>
                                    </div>
                                ) : (
                                    <span className="text-xs text-red-500 flex items-center gap-1"><AlertCircle className="w-3 h-3" /> Not Found</span>
                                )}
                            </div>
                        ))}
                    </div>
                </div>
            )}
        </div>
    );
};
