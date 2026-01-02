import { useState, useEffect } from 'react';
import { FileQuestion, Loader2, Package, Star, Calendar, User, Building2, Tag, ExternalLink, ArrowRight, ChevronDown, ChevronUp, Copy, Check } from 'lucide-react';
import { Button } from './ui/button';
import { Input } from './ui/input';
import { useProductMutation } from '@/hooks/useStoreApi';
import { copyToClipboard } from '@/lib/utils';

interface QueryTabProps {
  onViewPackages: (productId: string) => void;
  initialProductId?: string;
}

const QueryTab = ({ onViewPackages, initialProductId }: QueryTabProps) => {
  const [productId, setProductId] = useState(initialProductId || '');

  const { mutate, data, isPending, error, reset } = useProductMutation();

  // Auto-query if initial ID provided
  useEffect(() => {
    if (initialProductId) {
      setProductId(initialProductId);
      mutate(initialProductId);
    }
  }, [initialProductId, mutate]); // Add mutate to dependency array if stable, or verify useProductMutation reference stability.

  const handleSubmit = (e: React.FormEvent) => {
    e.preventDefault();
    if (productId.trim()) mutate(productId.trim());
  };

  const formatDate = (dateString?: string) => {
    if (!dateString) return 'Unknown';
    return new Date(dateString).toLocaleDateString('en-US', { year: 'numeric', month: 'short', day: 'numeric' });
  };

  return (
    <div className="space-y-6 animate-fade-in-up">
      {/* Hero */}
      <div className="text-center space-y-3">
        <div className="inline-flex items-center gap-1.5 px-3 py-1 rounded-full bg-success/20 text-success text-xs font-medium">
          <FileQuestion className="h-3 w-3" />
          Product Query
        </div>
        <h2 className="text-2xl md:text-3xl font-bold">
          Query <span className="text-gradient">Product Details</span>
        </h2>
        <p className="text-sm text-muted-foreground max-w-lg mx-auto">
          Look up detailed information about any product by ID
        </p>
      </div>

      {/* Form */}
      <form onSubmit={handleSubmit} className="max-w-xl mx-auto">
        <div className="flex gap-2">
          <div className="relative flex-1">
            <FileQuestion className="absolute left-3 top-1/2 h-4 w-4 -translate-y-1/2 text-muted-foreground" />
            <Input
              type="text"
              placeholder="Enter Product ID (e.g., 9wzdncrfj3tj)"
              value={productId}
              onChange={(e) => { setProductId(e.target.value); reset(); }}
              className="h-10 pl-9"
            />
          </div>
          <Button type="submit" variant="gradient" size="lg" disabled={isPending || !productId.trim()}>
            {isPending ? <Loader2 className="h-4 w-4 animate-spin" /> : 'Query'}
          </Button>
        </div>
      </form>

      {/* Loading */}
      {isPending && (
        <div className="text-center py-12">
          <Loader2 className="h-8 w-8 animate-spin text-primary mx-auto" />
          <p className="text-sm text-muted-foreground mt-3">Looking up product...</p>
        </div>
      )}

      {/* Error */}
      {error && (
        <div className="max-w-xl mx-auto rounded-lg border border-destructive/30 bg-destructive/10 p-4 text-center text-sm">
          <p className="text-destructive">Failed to find product. Check the ID and try again.</p>
        </div>
      )}

      {/* Result */}
      {data && data.found && (
        <div className="max-w-2xl mx-auto animate-fade-in-up mt-12 mb-20">
          <div className="rounded-xl border border-border bg-card overflow-hidden">
            {data.heroImage && (
              <div className="h-40 relative overflow-hidden">
                <img src={data.heroImage} alt="" className="w-full h-full object-cover opacity-60" />
                <div className="absolute inset-0 bg-gradient-to-t from-card to-transparent" />
              </div>
            )}

            <div className={`p-6 ${data.heroImage ? '-mt-16' : ''} relative`}>
              <div className="flex gap-5">
                <div className="h-24 w-24 rounded-2xl bg-muted border border-border overflow-hidden flex-shrink-0 shadow-xl z-10">
                  {data.logoImage ? (
                    <img src={data.logoImage} alt={data.title} className="h-full w-full object-cover" />
                  ) : (
                    <div className="flex h-full w-full items-center justify-center bg-card">
                      <Package className="h-10 w-10 text-muted-foreground/30" />
                    </div>
                  )}
                </div>
                <div className="flex-1 min-w-0 pt-8">
                  <h3 className="text-2xl font-bold truncate">{data.title}</h3>
                  <div className="flex flex-wrap items-center gap-x-4 gap-y-1 mt-1.5 text-sm text-muted-foreground">
                    {data.developer && (
                      <span className="flex items-center gap-1.5">
                        <User className="h-3.5 w-3.5" />
                        {data.developer}
                      </span>
                    )}
                    {data.publisher && data.publisher !== data.developer && (
                      <span className="flex items-center gap-1.5">
                        <Building2 className="h-3.5 w-3.5" />
                        {data.publisher}
                      </span>
                    )}
                  </div>
                </div>
              </div>

              {/* Stats */}
              <div className="flex flex-wrap gap-2.5 mt-6">
                {data.rating && (
                  <div className="flex items-center gap-1.5 rounded-lg bg-warning/10 px-3 py-1.5 text-xs font-medium border border-warning/10">
                    <Star className="h-3.5 w-3.5 text-warning fill-warning" />
                    <span className="text-warning">{data.rating.toFixed(1)}</span>
                    <span className="text-muted-foreground/70 border-l border-warning/20 pl-1.5 ml-0.5">{data.ratingCount?.toLocaleString()}</span>
                  </div>
                )}
                <div className="flex items-center gap-1.5 rounded-lg bg-primary/10 px-3 py-1.5 text-xs font-medium border border-primary/10">
                  <Tag className="h-3.5 w-3.5 text-primary" />
                  <span className="text-primary">{data.productKind || 'App'}</span>
                </div>
                {data.releaseDate && (
                  <div className="flex items-center gap-1.5 rounded-lg bg-muted px-3 py-1.5 text-xs font-medium border border-border">
                    <Calendar className="h-3.5 w-3.5 text-muted-foreground" />
                    <span className="text-muted-foreground">{formatDate(data.releaseDate)}</span>
                  </div>
                )}
              </div>

              {/* Description with Read More */}
              <DescriptionWithReadMore text={data.description} />

              {/* Action Buttons */}
              <div className="flex gap-3 mt-6">
                <Button variant="gradient" className="flex-1" onClick={() => onViewPackages(data.productId)}>
                  <Package className="h-4 w-4 mr-2" />
                  View Packages
                </Button>
                <Button variant="outline" asChild>
                  <a href={`https://www.microsoft.com/store/apps/${data.productId}`} target="_blank" rel="noopener noreferrer">
                    <ExternalLink className="h-4 w-4 mr-2" />
                    Open Store
                  </a>
                </Button>
              </div>

              {/* Advanced Details Table */}
              <div className="mt-8 pt-8 border-t border-border">
                <h4 className="text-sm font-semibold mb-4 flex items-center gap-2">
                  <FileQuestion className="h-4 w-4 text-primary" />
                  Advanced Details
                </h4>
                <div className="grid grid-cols-1 md:grid-cols-2 gap-px bg-border rounded-lg overflow-hidden border border-border">
                  <DetailItem label="Product ID" value={data.productId} />
                  <DetailItem label="Package Family Name" value={data.packageFamilyName} copyable />
                  <DetailItem label="Category ID" value={data.wuCategoryId} copyable />
                  <DetailItem label="Content ID" value={data.contentId} copyable />
                  <DetailItem label="Last Modified" value={formatDate(data.lastModified)} />
                  <DetailItem label="Product Type" value={data.productType} />
                  <DetailItem label="Microsoft Listing" value={data.isMicrosoftProduct ? 'Yes' : 'No'} highlight={data.isMicrosoftProduct} />
                  <DetailItem label="Validation" value={data.validationData?.RevisionId ? `Revision: ${data.validationData.RevisionId}` : 'Unknown'} />

                  {/* Legacy IDs */}
                  {data.alternateIds?.map((id) => (
                    <DetailItem key={id.type} label={formatIdType(id.type)} value={id.value} copyable />
                  ))}
                </div>
              </div>

            </div>
          </div>
        </div>
      )}

      {/* Not Found */}
      {data && !data.found && (
        <div className="max-w-xl mx-auto rounded-xl border border-border bg-card p-8 text-center">
          <Package className="h-10 w-10 mx-auto mb-3 text-muted-foreground/30" />
          <p className="font-medium mb-1">Product Not Found</p>
          <p className="text-sm text-muted-foreground">No product found with ID: {productId}</p>
        </div>
      )}
    </div>
  );
};

// --- Helper Components ---

const formatIdType = (type: string) => {
  return type.replace(/([A-Z])/g, ' $1').trim();
};

const DescriptionWithReadMore = ({ text }: { text?: string }) => {
  const [isExpanded, setIsExpanded] = useState(false);
  if (!text) return null;

  return (
    <div className="mt-6">
      <div className={`text-sm text-muted-foreground leading-relaxed ${!isExpanded ? 'line-clamp-3' : ''}`}>
        {text}
      </div>
      {text.length > 150 && (
        <button
          onClick={() => setIsExpanded(!isExpanded)}
          className="mt-2 text-xs font-medium text-primary hover:underline flex items-center gap-1"
        >
          {isExpanded ? (
            <>Read Less <ChevronUp className="h-3 w-3" /></>
          ) : (
            <>Read More <ChevronDown className="h-3 w-3" /></>
          )}
        </button>
      )}
    </div>
  );
};

interface DetailItemProps {
  label: string;
  value?: string | number | null;
  copyable?: boolean;
  highlight?: boolean;
}

const DetailItem = ({ label, value, copyable, highlight }: DetailItemProps) => {
  const [copied, setCopied] = useState(false);

  if (!value) return null;

  const handleCopy = () => {
    if (!value) return;
    copyToClipboard(value.toString());
    setCopied(true);
    setTimeout(() => setCopied(false), 2000);
  };

  return (
    <div className="flex flex-col p-3 bg-card hover:bg-muted/30 transition-colors">
      <span className="text-[10px] font-medium text-muted-foreground uppercase tracking-wider mb-1">{label}</span>
      <div className="flex items-center gap-2 justify-between">
        <span className={`text-sm font-medium ${highlight ? 'text-primary' : ''} truncate font-mono`}>
          {value}
        </span>
        {copyable && (
          <button onClick={handleCopy} className="text-muted-foreground hover:text-primary transition-colors">
            {copied ? <Check className="h-3.5 w-3.5" /> : <Copy className="h-3.5 w-3.5" />}
          </button>
        )}
      </div>
    </div>
  );
};

export default QueryTab;
