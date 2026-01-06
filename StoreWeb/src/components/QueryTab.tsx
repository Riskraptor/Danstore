import { useState, useEffect, useRef } from 'react';
import { FileQuestion, Loader2, Package, Star, Calendar, User, Building2, Tag, ExternalLink, ArrowRight, ChevronDown, ChevronUp, Copy, Check, Server } from 'lucide-react';
import { Button } from './ui/button';
import { Input } from './ui/input';
import { useProductMutation } from '@/hooks/useStoreApi';
import { copyToClipboard } from '@/lib/utils';
import { ID_TYPES, ENVIRONMENTS, type IdType, type Environment } from '@/services/api';
import { useSession } from '@/contexts/SessionContext';
import { RateLimitTimer } from './RateLimitTimer';

interface QueryTabProps {
  onViewPackages: (productId: string, type?: string) => void;
  initialProductId?: string;
}

const QueryTab = ({ onViewPackages, initialProductId }: QueryTabProps) => {
  const { session, updateTab } = useSession();
  const [productId, setProductId] = useState(initialProductId || session.query.inputId);
  const [selectedType, setSelectedType] = useState<IdType>(session.query.selectedType as IdType);
  const [selectedEnv, setSelectedEnv] = useState<Environment>(session.query.selectedEnv as Environment);
  const [showTypeDropdown, setShowTypeDropdown] = useState(false);
  const [showEnvDropdown, setShowEnvDropdown] = useState(false);

  const typeRef = useRef<HTMLDivElement>(null);
  const envRef = useRef<HTMLDivElement>(null);

  // Close dropdowns on outside click
  useEffect(() => {
    const handleClickOutside = (e: MouseEvent) => {
      if (typeRef.current && !typeRef.current.contains(e.target as Node)) setShowTypeDropdown(false);
      if (envRef.current && !envRef.current.contains(e.target as Node)) setShowEnvDropdown(false);
    };
    document.addEventListener('mousedown', handleClickOutside);
    return () => document.removeEventListener('mousedown', handleClickOutside);
  }, []);

  // Save to session when state changes
  useEffect(() => {
    updateTab('query', { inputId: productId, selectedType, selectedEnv });
  }, [productId, selectedType, selectedEnv]);

  const { mutate, data, isPending, error, reset } = useProductMutation();

  // Auto-query if initial ID provided
  useEffect(() => {
    if (initialProductId) {
      setProductId(initialProductId);
      mutate({ id: initialProductId, type: selectedType, environment: selectedEnv });
    }
  }, [initialProductId]);

  const handleSubmit = (e: React.FormEvent) => {
    e.preventDefault();
    if (productId.trim()) mutate({ id: productId.trim(), type: selectedType, environment: selectedEnv });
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
      <form onSubmit={handleSubmit} className="max-w-xl mx-auto space-y-4">
        {/* Dropdowns Row */}
        <div className="grid grid-cols-2 gap-3">
          {/* ID Type Dropdown */}
          <div className="relative" ref={typeRef}>
            <label className="block text-xs font-medium text-muted-foreground mb-1.5">ID Type</label>
            <button
              type="button"
              onClick={() => setShowTypeDropdown(!showTypeDropdown)}
              className="w-full flex items-center justify-between h-9 px-3 rounded-lg border border-border bg-card hover:border-primary/50 transition-colors text-sm"
            >
              <span>{ID_TYPES.find(t => t.id === selectedType)?.label}</span>
              <ChevronDown className={`h-3.5 w-3.5 transition-transform ${showTypeDropdown ? 'rotate-180' : ''}`} />
            </button>

            {showTypeDropdown && (
              <div className="absolute top-full left-0 right-0 mt-1 bg-popover border border-border rounded-lg shadow-xl z-50 animate-scale-in max-h-48 overflow-y-auto">
                {ID_TYPES.map((type) => (
                  <button
                    key={type.id}
                    type="button"
                    onClick={() => { setSelectedType(type.id); setShowTypeDropdown(false); setProductId(''); reset(); }}
                    className={`w-full text-left px-3 py-2 text-sm hover:bg-muted/50 transition-colors ${selectedType === type.id ? 'bg-success/10 text-success' : ''}`}
                  >
                    {type.label}
                  </button>
                ))}
              </div>
            )}
          </div>

          {/* Environment Dropdown */}
          <div className="relative" ref={envRef}>
            <label className="block text-xs font-medium text-muted-foreground mb-1.5">Environment</label>
            <button
              type="button"
              onClick={() => setShowEnvDropdown(!showEnvDropdown)}
              className="w-full flex items-center justify-between h-9 px-3 rounded-lg border border-border bg-card hover:border-primary/50 transition-colors text-sm"
            >
              <span>{ENVIRONMENTS.find(e => e.id === selectedEnv)?.label}</span>
              <ChevronDown className={`h-3.5 w-3.5 transition-transform ${showEnvDropdown ? 'rotate-180' : ''}`} />
            </button>

            {showEnvDropdown && (
              <div className="absolute top-full left-0 right-0 mt-1 bg-popover border border-border rounded-lg shadow-xl z-50 animate-scale-in max-h-48 overflow-y-auto">
                {ENVIRONMENTS.map((env) => (
                  <button
                    key={env.id}
                    type="button"
                    onClick={() => { setSelectedEnv(env.id); setShowEnvDropdown(false); }}
                    className={`w-full text-left px-3 py-2 text-sm hover:bg-muted/50 transition-colors ${selectedEnv === env.id ? 'bg-success/10 text-success' : ''}`}
                  >
                    <div className="font-medium">{env.label}</div>
                    <div className="text-xs text-muted-foreground">{env.description}</div>
                  </button>
                ))}
              </div>
            )}
          </div>
        </div>

        {/* Input Field */}
        <div>
          <label className="block text-xs font-medium text-muted-foreground mb-1.5">Value</label>
          <div className="relative flex-1">
            <FileQuestion className="absolute left-3 top-1/2 h-4 w-4 -translate-y-1/2 text-muted-foreground" />
            <Input
              type="text"
              placeholder={ID_TYPES.find(t => t.id === selectedType)?.placeholder || "Enter value..."}
              value={productId}
              onChange={(e) => { setProductId(e.target.value); reset(); }}
              className="h-10 pl-9"
            />
          </div>
        </div>

        {/* Submit Button */}
        <Button type="submit" variant="gradient" size="lg" className="w-full" disabled={isPending || !productId.trim()}>
          {isPending ? (
            <>
              <Loader2 className="h-4 w-4 animate-spin" />
              Querying...
            </>
          ) : (
            <>
              <FileQuestion className="h-4 w-4" />
              Query Details
              <ArrowRight className="h-3.5 w-3.5" />
            </>
          )}
        </Button>
      </form>

      {/* Loading */}
      {isPending && (
        <div className="text-center py-12">
          <Loader2 className="h-8 w-8 animate-spin text-primary mx-auto" />
          <p className="text-sm text-muted-foreground mt-3">Looking up product...</p>
        </div>
      )}

      {/* Error - Detailed message from API */}
      {error && (
        <div className="max-w-xl mx-auto rounded-lg border border-destructive/30 bg-destructive/10 p-4 text-center text-sm space-y-2">
          {(error as any)?.response?.status === 429 ? (
            <>
              <div className="flex items-center justify-center gap-2 mb-2">
                <div className="p-2 rounded-full bg-destructive/20">
                  <Server className="h-5 w-5 text-destructive" />
                </div>
              </div>
              <p className="text-destructive font-semibold text-base mb-1">Rate Limit Reached</p>
              <div className="mt-2 text-muted-foreground text-xs">
                <RateLimitTimer
                  initialSeconds={(error as any)?.response?.data?.retryAfter || 60}
                  label="Limit resets in"
                />
              </div>
            </>
          ) : (
            <>
              <p className="text-destructive font-medium">
                {(error as any)?.response?.data?.message
                  || (error as any)?.response?.data?.error
                  || (error as any)?.message
                  || 'Failed to find product'}
              </p>
              <p className="text-destructive/70 text-xs">
                {selectedEnv !== 'Production' && 'Try switching to Production environment, or '}
                check the ID and try again.
              </p>
            </>
          )}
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
                <Button variant="gradient" className="flex-1" onClick={() => onViewPackages(data.productId, selectedType)}>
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
