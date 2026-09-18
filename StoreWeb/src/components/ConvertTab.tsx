import { useState, useRef, useEffect } from 'react';
import { RateLimitTimer } from './RateLimitTimer';
import { ArrowLeftRight, Loader2, Copy, Check, ChevronDown, ArrowRight } from 'lucide-react';
import { Button } from './ui/button';
import { Input } from './ui/input';
import { toast } from 'sonner';
import { useConvertMutation } from '@/hooks/useStoreApi';
import { ID_TYPES, getApiError, type IdType } from '@/services/api';
import { useSession } from '@/contexts/SessionContext';
import { copyToClipboard } from '@/lib/utils';
import { SkeletonConvertResults } from './ui/SkeletonSearchResults';
import { EmptyState } from './ui/EmptyStates';

const ConvertTab = () => {
  const { session, updateTab } = useSession();
  const [inputId, setInputId] = useState(session.convert.inputId);
  const [selectedType, setSelectedType] = useState<IdType>(session.convert.selectedType as IdType);
  const [showDropdown, setShowDropdown] = useState(false);
  const [copiedField, setCopiedField] = useState<string | null>(null);

  const dropdownRef = useRef<HTMLDivElement>(null);

  // Save to session when state changes
  useEffect(() => {
    updateTab('convert', { inputId, selectedType });
  }, [inputId, selectedType]);

  useEffect(() => {
    const handleClickOutside = (e: MouseEvent) => {
      if (dropdownRef.current && !dropdownRef.current.contains(e.target as Node)) setShowDropdown(false);
    };
    document.addEventListener('mousedown', handleClickOutside);
    return () => document.removeEventListener('mousedown', handleClickOutside);
  }, []);

  const { mutate, data, isPending, error, reset } = useConvertMutation();

  const handleSubmit = (e: React.FormEvent) => {
    e.preventDefault();
    if (!inputId.trim()) return;
    mutate({ id: inputId.trim(), type: selectedType });
  };

  const handleCopy = async (text: string, field: string) => {
    await copyToClipboard(text);
    setCopiedField(field);
    setTimeout(() => setCopiedField(null), 2000);
  };

  const currentType = ID_TYPES.find(t => t.id === selectedType);

  return (
    <div className="grid items-start gap-6 animate-fade-in-up lg:grid-cols-[minmax(280px,340px)_minmax(0,1fr)]">
      {/* Form — page heading/intro is provided by Index.tsx. On large screens
          it sticks in a left column while results fill the rest. */}
      <form onSubmit={handleSubmit} className="space-y-4 mobile-form lg:sticky lg:top-20">
        {/* Type Selector */}
        <div className="relative" ref={dropdownRef}>
          <label className="block text-xs font-medium text-muted-foreground mb-1.5">Input Type</label>
          <button
            type="button"
            onClick={() => setShowDropdown(!showDropdown)}
            className="w-full flex items-center justify-between h-9 px-3 rounded-lg border border-border bg-card hover:border-primary/50 transition-colors text-sm"
          >
            <span>{currentType?.label}</span>
            <ChevronDown className={`h-3.5 w-3.5 transition-transform ${showDropdown ? 'rotate-180' : ''}`} />
          </button>

          {showDropdown && (
            <div className="absolute top-full left-0 right-0 mt-1 bg-popover border border-border rounded-lg shadow-xl z-50 animate-scale-in max-h-48 overflow-y-auto">
              {ID_TYPES.map((type) => (
                <button
                  key={type.id}
                  type="button"
                  onClick={() => { setSelectedType(type.id); setShowDropdown(false); setInputId(''); reset(); }}
                  className={`w-full text-left px-3 py-2 text-sm hover:bg-muted/50 transition-colors ${selectedType === type.id ? 'bg-warning/10 text-warning' : ''}`}
                >
                  {type.label}
                </button>
              ))}
            </div>
          )}
        </div>

        {/* Input */}
        <div>
          <label className="block text-xs font-medium text-muted-foreground mb-1.5">Value</label>
          <Input
            type="text"
            placeholder={currentType?.placeholder || 'Enter value...'}
            value={inputId}
            onChange={(e) => { setInputId(e.target.value); reset(); }}
            className="h-10"
          />
        </div>

        {/* Submit */}
        <Button type="submit" size="lg" className="w-full touch-target no-tap-zoom" disabled={isPending || !inputId.trim()}>
          {isPending ? (
            <>
              <Loader2 className="h-4 w-4 animate-spin" />
              Converting...
            </>
          ) : (
            <>
              <ArrowLeftRight className="h-4 w-4" />
              Convert
              <ArrowRight className="h-3.5 w-3.5" />
            </>
          )}
        </Button>
      </form>

      {/* Results column — fills the remaining width on large screens. */}
      <div className="min-w-0 space-y-4">
      {/* Idle hint so the results column never reads as an empty half-page. */}
      {!isPending && !error && !data && (
        <div className="hidden lg:flex flex-col items-center justify-center rounded-xl border border-dashed border-border/70 bg-card/40 px-6 py-16 text-center">
          <ArrowLeftRight className="h-8 w-8 text-muted-foreground/40" aria-hidden="true" />
          <p className="mt-3 text-sm font-medium text-foreground">Nothing converted yet</p>
          <p className="mt-1 max-w-sm text-xs text-muted-foreground">
            Enter an identifier to see its equivalents — Product ID, Package Family Name
            and other Microsoft Store identifier formats.
          </p>
        </div>
      )}

      {/* Loading */}
      {isPending && (
        <div className="mobile-tab-content">
          <SkeletonConvertResults />
        </div>
      )}

      {/* Error */}
      {error && (() => {
        const apiErr = getApiError(error);
        return (
          <EmptyState
            type={apiErr.status === 429 ? 'rateLimit' : 'error'}
            retryAfter={apiErr.status === 429 ? apiErr.retryAfter : undefined}
            description={apiErr.status === 429 ? (
              <RateLimitTimer
                initialSeconds={apiErr.retryAfter || 60}
                className="text-destructive/80 text-xs justify-center"
              />
            ) : 'Failed to convert. Check your input and try again.'}
            onRetry={() => reset()}
            retryText="Try Again"
          />
        );
      })()}

      {/* Results */}
      {data && (
        <div className="max-w-3xl rounded-xl border border-border bg-card overflow-hidden animate-scale-in shadow-lg mobile-tab-content mobile-scroll">
          <div className="bg-muted/50 px-6 py-4 border-b border-border flex items-center justify-between">
            <h3 className="font-semibold flex items-center gap-2">
              <Check className="h-4 w-4 text-green-500" />
              Conversion Results
            </h3>
            {data.title && <span className="text-sm text-muted-foreground truncate max-w-[200px]">{data.title}</span>}
          </div>

          <div className="divide-y divide-border">
            {/* Explicit Fields */}
            {data.productId && <TableResultRow label="Product ID" value={data.productId} onCopy={() => handleCopy(data.productId, 'pid')} isCopied={copiedField === 'pid'} highlight />}
            {data.packageFamilyName && <TableResultRow label="Package Family Name" value={data.packageFamilyName} onCopy={() => handleCopy(data.packageFamilyName!, 'pfn')} isCopied={copiedField === 'pfn'} />}
            {data.wuCategoryId && <TableResultRow label="WuCategory ID" value={data.wuCategoryId} onCopy={() => handleCopy(data.wuCategoryId!, 'wuid')} isCopied={copiedField === 'wuid'} />}

            {/* Dynamic Alternate IDs */}
            {data.alternateIds?.map((id, idx) => (
              // Filter out ones we already showed if desired, or just show all
              id.type !== 'LegacyProductId' && ( // LegacyProductId is often redundant or specific if we show ProductID
                <TableResultRow
                  key={`${id.type}-${idx}`}
                  label={formatIdType(id.type)}
                  value={id.value}
                  onCopy={() => handleCopy(id.value, id.type)}
                  isCopied={copiedField === id.type}
                />
              )
            ))}

            {/* Legacy Fallback if alternateIds is empty/missing */}
            {!data.alternateIds && data.contentId && <TableResultRow label="Content ID" value={data.contentId} onCopy={() => handleCopy(data.contentId!, 'cid')} isCopied={copiedField === 'cid'} />}
          </div>
        </div>
      )}
      </div>
    </div>
  );
};

// Helper
// "LegacyWindowsStoreProductId" → "Legacy Windows Store Product ID",
// "SRAProductId" → "SRA Product ID" (acronyms stay together).
const formatIdType = (type: string) =>
  type
    .replace(/([a-z0-9])([A-Z])/g, '$1 $2')
    .replace(/([A-Z]+)([A-Z][a-z])/g, '$1 $2')
    .replace(/\bId\b/g, 'ID')
    .trim();

interface TableResultRowProps {
  label: string;
  value: string;
  onCopy: () => void;
  isCopied: boolean;
  highlight?: boolean;
}

const TableResultRow = ({ label, value, onCopy, isCopied, highlight }: TableResultRowProps) => (
  <div className={`flex items-center justify-between p-4 hover:bg-muted/30 transition-colors group ${highlight ? 'bg-primary/5' : ''}`}>
    <div className="flex-1 min-w-0 pr-4">
      <p className="text-xs font-medium text-muted-foreground mb-1">{label}</p>
      <p className={`text-sm font-mono break-all ${highlight ? 'text-primary font-semibold' : ''}`}>{value}</p>
    </div>
    <Button
      variant="ghost"
      size="icon-sm"
      onClick={onCopy}
      className="h-8 w-8 opacity-0 group-hover:opacity-100 transition-opacity"
      title="Copy value"
    >
      {isCopied ? <Check className="h-4 w-4 text-green-500" /> : <Copy className="h-4 w-4" />}
    </Button>
  </div>
);

export default ConvertTab;
