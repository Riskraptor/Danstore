import { useState, useEffect, useRef } from 'react';
import { FileQuestion, Loader2, Package, Star, Calendar, User, Building2, Tag, ExternalLink, ArrowRight, ChevronDown, ChevronUp, Copy, Check, Server } from 'lucide-react';
import { Button } from './ui/button';
import { Input } from './ui/input';
import { useSearchParams } from 'react-router-dom';
import { useProductMutation } from '@/hooks/useStoreApi';
import { copyToClipboard } from '@/lib/utils';
import { ID_TYPES, ENVIRONMENTS, getApiError, type IdType, type Environment } from '@/services/api';
import { useSession } from '@/contexts/SessionContext';
import { RateLimitTimer } from './RateLimitTimer';
import { SkeletonProductDetail } from './ui/SkeletonSearchResults';
import { EmptyState } from './ui/EmptyStates';
import { safeImageUrl } from '@/lib/safeUrl';

interface QueryTabProps {
  onViewPackages: (productId: string, type?: string) => void;
  initialProductId?: string;
}

const QueryTab = ({ onViewPackages, initialProductId }: QueryTabProps) => {
  const { session, updateTab } = useSession();
  const [searchParams, setSearchParams] = useSearchParams();
  const urlId = searchParams.get('id') ?? '';
  const urlType = searchParams.get('type');
  const urlEnv = searchParams.get('environment');
  const initialType = (urlType && ID_TYPES.some((type) => type.id === urlType))
    ? urlType as IdType
    : (session.query.selectedType as IdType);
  const initialEnv = (urlEnv && ENVIRONMENTS.some((env) => env.id === urlEnv))
    ? urlEnv as Environment
    : (session.query.selectedEnv as Environment);

  const [productId, setProductId] = useState(initialProductId || urlId || session.query.inputId);
  const [selectedType, setSelectedType] = useState<IdType>(initialType);
  const [selectedEnv, setSelectedEnv] = useState<Environment>(initialEnv);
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
    const idToQuery = initialProductId || urlId;
    if (!idToQuery) return;

    setProductId(idToQuery);
    mutate({ id: idToQuery, type: initialType, environment: initialEnv });
  }, [initialProductId, initialEnv, initialType, mutate, urlId]);

  const handleSubmit = (e: React.FormEvent) => {
    e.preventDefault();
    const trimmedId = productId.trim();
    if (!trimmedId) return;
    const next = new URLSearchParams();
    next.set('id', trimmedId);
    next.set('type', selectedType);
    if (selectedEnv !== 'Production') next.set('environment', selectedEnv);
    setSearchParams(next);
    mutate({ id: trimmedId, type: selectedType, environment: selectedEnv });
  };

  const formatDate = (dateString?: string) => {
    if (!dateString) return 'Unknown';
    return new Date(dateString).toLocaleDateString('en-US', { year: 'numeric', month: 'short', day: 'numeric' });
  };

  return (
    <div className="grid items-start gap-6 animate-fade-in-up lg:grid-cols-[minmax(280px,340px)_minmax(0,1fr)]">
      {/* Form — page heading/intro is provided by Index.tsx. On large screens
          it sticks in a left column while the result panel fills the rest. */}
      <form onSubmit={handleSubmit} className="space-y-4 mobile-form lg:sticky lg:top-20">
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
        <Button type="submit" size="lg" className="w-full touch-target no-tap-zoom" disabled={isPending || !productId.trim()}>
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

      {/* Result column — fills the remaining width on large screens. */}
      <div className="min-w-0 space-y-4">
      {/* Idle hint so the result column never reads as an empty half-page. */}
      {!isPending && !error && !data && (
        <div className="hidden lg:flex flex-col items-center justify-center rounded-xl border border-dashed border-border/70 bg-card/40 px-6 py-16 text-center">
          <FileQuestion className="h-8 w-8 text-muted-foreground/40" aria-hidden="true" />
          <p className="mt-3 text-sm font-medium text-foreground">No product queried yet</p>
          <p className="mt-1 max-w-sm text-xs text-muted-foreground">
            Enter a Microsoft Store Product ID (or another identifier type) to see its
            publisher, description and identifiers.
          </p>
        </div>
      )}

      {/* Loading */}
      {isPending && (
        <div className="mobile-tab-content">
          <SkeletonProductDetail />
        </div>
      )}

      {/* Error - Detailed message from API */}
      {error && (() => {
        const apiErr = getApiError(error);
        return (
          <EmptyState
            type={apiErr.status === 429 ? 'rateLimit' : 'error'}
            retryAfter={apiErr.status === 429 ? apiErr.retryAfter : undefined}
            description={apiErr.status === 429 ? (
              <div className="mt-2 text-muted-foreground text-xs">
                <RateLimitTimer
                  initialSeconds={apiErr.retryAfter || 60}
                  label="Limit resets in"
                />
              </div>
            ) : apiErr.message || apiErr.error || 'Failed to find product'}
            onRetry={() => reset()}
            retryText="Try Again"
          />
        );
      })()}

      {/* Result */}
      {data && data.found && (
        <div className="max-w-3xl animate-fade-in-up mobile-tab-content">
          <div className="rounded-xl border border-border bg-card overflow-hidden">
            {safeImageUrl(data.heroImage) && (
              <div className="h-40 relative overflow-hidden">
                <img src={safeImageUrl(data.heroImage)} alt="" className="w-full h-full object-cover opacity-60" />
                <div className="absolute inset-0 bg-gradient-to-t from-card to-transparent" />
              </div>
            )}

            <div className={`p-6 ${data.heroImage ? '-mt-16' : ''} relative`}>
              <div className="flex gap-5">
                <div className="h-24 w-24 rounded-2xl bg-muted border border-border overflow-hidden flex-shrink-0 shadow-xl z-10">
                  {safeImageUrl(data.logoImage) ? (
                    <img src={safeImageUrl(data.logoImage)} alt="" className="h-full w-full object-cover" />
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
                <Button className="flex-1 touch-target no-tap-zoom" onClick={() => onViewPackages(data.productId, selectedType)}>
                  <Package className="h-4 w-4 mr-2" />
                  View Packages
                </Button>
                <Button variant="outline" asChild className="touch-target no-tap-zoom">
                  {/* Encoded so an unexpected id cannot alter the URL shape. */}
                  <a
                    href={`https://www.microsoft.com/store/apps/${encodeURIComponent(data.productId)}`}
                    target="_blank"
                    rel="noopener noreferrer"
                  >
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
                <div className="grid grid-cols-1 md:grid-cols-2 gap-px bg-border rounded-lg overflow-hidden border border-border md:[&>*:last-child:nth-child(odd)]:col-span-2">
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
        <EmptyState
          type="query"
          description={`No product found with ID: ${productId}`}
          actionText="Try Again"
          onAction={() => mutate({ id: productId.trim(), type: selectedType, environment: selectedEnv })}
        />
      )}
      </div>
    </div>
  );
};

// --- Helper Components ---

// "LegacyWindowsStoreProductId" → "Legacy Windows Store Product ID",
// "SRAProductId" → "SRA Product ID" (acronyms stay together).
const formatIdType = (type: string) =>
  type
    .replace(/([a-z0-9])([A-Z])/g, '$1 $2')
    .replace(/([A-Z]+)([A-Z][a-z])/g, '$1 $2')
    .replace(/\bId\b/g, 'ID')
    .trim();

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
