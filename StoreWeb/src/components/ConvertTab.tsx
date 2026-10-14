import { useEffect, useState } from 'react';
import { Link, useNavigate, useSearchParams } from 'react-router-dom';
import { ArrowLeftRight, ArrowRight, Check, FileQuestion, Loader2, Package, Wand2 } from 'lucide-react';
import { Button } from './ui/button';
import { Input } from './ui/input';
import { FieldSelect } from './FieldSelect';
import { CopyButton } from './CopyButton';
import { RateLimitTimer } from './RateLimitTimer';
import { SkeletonConvertResults } from './ui/SkeletonSearchResults';
import { EmptyState } from './ui/EmptyStates';
import { useConvert } from '@/hooks/useStoreApi';
import { useSession } from '@/contexts/SessionContext';
import { detectIdType, formatIdType } from '@/lib/storeIds';
import { safeText } from '@/lib/safeUrl';
import { ID_TYPES, getApiError, type IdType } from '@/services/api';

const isIdType = (value: string | null): value is IdType => !!value && ID_TYPES.some((t) => t.id === value);

const ResultRow = ({ label, value, highlight }: { label: string; value?: string | null; highlight?: boolean }) => {
  const text = safeText(value, 200);
  if (!text) return null;
  return (
    <div className={`flex items-center justify-between gap-3 px-4 py-3 ${highlight ? 'bg-primary/5' : ''}`}>
      <div className="min-w-0 flex-1">
        <p className="mb-0.5 text-xs font-medium text-muted-foreground">{label}</p>
        <p className={`break-all font-mono text-sm ${highlight ? 'font-semibold text-primary' : ''}`}>{text}</p>
      </div>
      <CopyButton value={text} label={`Copy ${label}`} className="h-8 w-8" />
    </div>
  );
};

const ConvertTab = () => {
  const { session, updateTab } = useSession();
  const navigate = useNavigate();
  const [searchParams] = useSearchParams();
  const urlId = searchParams.get('id') ?? '';
  const urlType = searchParams.get('type');
  const requestType: IdType = isIdType(urlType) ? urlType : 'ProductId';

  const [inputId, setInputId] = useState(urlId || session.convert.inputId);
  const [selectedType, setSelectedType] = useState<IdType>(
    urlId ? requestType : isIdType(session.convert.selectedType) ? session.convert.selectedType : 'ProductId'
  );
  const [detected, setDetected] = useState<IdType | null>(null);

  useEffect(() => {
    if (!urlId) return;
    setInputId(urlId);
    setSelectedType(requestType);
  }, [urlId, requestType]);

  useEffect(() => {
    updateTab('convert', { inputId, selectedType });
  }, [inputId, selectedType, updateTab]);

  const { data, error, isPending, isFetching, refetch } = useConvert(urlId ? { id: urlId, type: requestType } : null);

  const onInputChange = (value: string) => {
    setInputId(value);
    const guess = detectIdType(value);
    if (guess && guess !== selectedType && !(guess === 'ProductId' && selectedType === 'url')) {
      setSelectedType(guess);
      setDetected(guess);
    } else if (!guess) {
      setDetected(null);
    }
  };

  const handleSubmit = (e: React.FormEvent) => {
    e.preventDefault();
    const id = inputId.trim();
    if (!id) return;
    if (id === urlId && selectedType === requestType) {
      refetch();
      return;
    }
    navigate(`/convert?${new URLSearchParams({ id, type: selectedType }).toString()}`);
  };

  const apiErr = error ? getApiError(error) : null;
  // Rows already shown explicitly are not repeated from alternateIds.
  const alternates = (data?.alternateIds ?? []).filter((a) => a.type !== 'LegacyProductId');

  return (
    <div className="grid items-start gap-6 animate-fade-in-up lg:grid-cols-[minmax(280px,340px)_minmax(0,1fr)]">
      <form onSubmit={handleSubmit} className="space-y-4 mobile-form lg:sticky lg:top-20">
        <div>
          <label htmlFor="convert-id" className="mb-1.5 block text-xs font-medium text-muted-foreground">
            Identifier to convert
          </label>
          <Input
            id="convert-id"
            type="text"
            placeholder={ID_TYPES.find((t) => t.id === selectedType)?.placeholder || 'Enter value...'}
            value={inputId}
            onChange={(e) => onInputChange(e.target.value)}
            className="h-10 font-mono text-sm"
            autoComplete="off"
            spellCheck={false}
          />
          {detected && (
            <p className="mt-1.5 flex items-center gap-1 text-[11px] text-primary" role="status">
              <Wand2 className="h-3 w-3" aria-hidden="true" />
              Detected a {ID_TYPES.find((t) => t.id === detected)?.label}
            </p>
          )}
        </div>

        <FieldSelect
          id="convert-type"
          label="It is a…"
          value={selectedType}
          options={ID_TYPES.map((t) => ({ id: t.id, label: t.label }))}
          onChange={(v) => {
            setSelectedType(v);
            setDetected(null);
          }}
        />

        <Button type="submit" size="lg" className="w-full touch-target no-tap-zoom" disabled={isFetching || !inputId.trim()}>
          {isFetching ? (
            <>
              <Loader2 className="h-4 w-4 animate-spin" />
              Converting…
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

      <div className="min-w-0 space-y-4">
        {!urlId && (
          <div className="hidden flex-col items-center justify-center rounded-xl border border-dashed border-border/70 bg-card/40 px-6 py-16 text-center lg:flex">
            <ArrowLeftRight className="h-8 w-8 text-muted-foreground/40" aria-hidden="true" />
            <p className="mt-3 text-sm font-medium text-foreground">Nothing converted yet</p>
            <p className="mt-1 max-w-sm text-xs text-muted-foreground">
              Enter any identifier to see all of its equivalents: Product ID, package family name, Windows Update category
              and the legacy Windows Phone, Windows 8 and Xbox IDs.
            </p>
          </div>
        )}

        {urlId && isPending && (
          <div className="mobile-tab-content">
            <SkeletonConvertResults />
          </div>
        )}

        {apiErr && !data && (
          <EmptyState
            type={apiErr.status === 429 ? 'rateLimit' : apiErr.status === 404 ? 'convert' : 'error'}
            retryAfter={apiErr.status === 429 ? apiErr.retryAfter : undefined}
            description={
              apiErr.status === 429 ? (
                <RateLimitTimer initialSeconds={apiErr.retryAfter || 60} className="justify-center text-xs text-destructive/80" />
              ) : apiErr.status === 404 ? (
                `No app was found for “${urlId}” as a ${ID_TYPES.find((t) => t.id === requestType)?.label ?? 'identifier'}.`
              ) : (
                'Failed to convert. Check your input and try again.'
              )
            }
            onRetry={apiErr.status === 404 ? undefined : () => refetch()}
            retryText="Try again"
          />
        )}

        {data && (
          <div className="max-w-3xl overflow-hidden rounded-xl border border-border bg-card shadow-lg animate-scale-in mobile-tab-content">
            <div className="flex flex-wrap items-center justify-between gap-3 border-b border-border bg-muted/50 px-4 py-3">
              <h3 className="flex min-w-0 items-center gap-2 font-semibold">
                <Check className="h-4 w-4 shrink-0 text-success" aria-hidden="true" />
                <span className="truncate">{safeText(data.title, 120) ?? 'Conversion results'}</span>
              </h3>
              <div className="flex gap-2">
                <Button asChild size="sm" variant="outline" className="h-8">
                  <Link to={`/product/${encodeURIComponent(data.productId)}?type=ProductId`}>
                    <FileQuestion className="h-3.5 w-3.5" aria-hidden="true" /> Details
                  </Link>
                </Button>
                <Button asChild size="sm" className="h-8">
                  <Link to={`/packages/${encodeURIComponent(data.productId)}?type=ProductId`}>
                    <Package className="h-3.5 w-3.5" aria-hidden="true" /> Packages
                  </Link>
                </Button>
              </div>
            </div>
            <div className="divide-y divide-border">
              <ResultRow label="Product ID" value={data.productId} highlight />
              <ResultRow label="Package family name" value={data.packageFamilyName} />
              <ResultRow label="Windows Update category ID" value={data.wuCategoryId} />
              {alternates.map((id) => (
                <ResultRow key={`${id.type}-${id.value}`} label={formatIdType(id.type)} value={id.value} />
              ))}
            </div>
            {data.isWin32 && (
              <p className="border-t border-border px-4 py-3 text-xs text-muted-foreground">
                This is a Win32 app: the Store installs it from the publisher’s installer, so it has no package family name
                or Windows Update IDs.
              </p>
            )}
          </div>
        )}
      </div>
    </div>
  );
};

export default ConvertTab;
