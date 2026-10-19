import { useEffect, useState } from 'react';
import { Link, useNavigate, useSearchParams } from 'react-router-dom';
import { Loader2 } from 'lucide-react';
import { Button } from './ui/button';
import { Input } from './ui/input';
import { FieldSelect } from './FieldSelect';
import { CopyButton } from './CopyButton';
import { ToolExamples } from './ToolExamples';
import { fieldLabelClass, toolFormClass, toolGridClass } from '@/lib/toolStyles';
import { RateLimitTimer } from './RateLimitTimer';
import { SkeletonConvertResults } from './ui/SkeletonSearchResults';
import { EmptyState } from './ui/EmptyStates';
import { useConvert } from '@/hooks/useStoreApi';
import { useSession } from '@/contexts/SessionContext';
import { detectIdType, formatIdType } from '@/lib/storeIds';
import { safeText } from '@/lib/safeUrl';
import { ID_TYPES, getApiError, type IdType } from '@/services/api';
import { appPath } from '@/lib/appSeo';

const isIdType = (value: string | null): value is IdType => !!value && ID_TYPES.some((t) => t.id === value);

// Windows Terminal, under three of its identifiers.
const EXAMPLES = [
  { label: 'Product ID', value: '9N0DX20HK701', type: 'ProductId' },
  { label: 'Package family name', value: 'Microsoft.WindowsTerminal_8wekyb3d8bbwe', type: 'PackageFamilyName' },
  { label: 'Xbox title ID', value: '1907601028', type: 'XboxTitleId' },
].map((e) => ({ label: e.label, value: e.value, to: `/convert?${new URLSearchParams({ id: e.value, type: e.type }).toString()}` }));

const ResultRow = ({ label, value, highlight }: { label: string; value?: string | null; highlight?: boolean }) => {
  const text = safeText(value, 200);
  if (!text) return null;
  return (
    <div className="flex items-center justify-between gap-3 px-4 py-3">
      <div className="min-w-0 flex-1">
        <p className="mb-0.5 text-xs text-muted-foreground">{label}</p>
        <p className={`break-all font-mono text-sm ${highlight ? 'font-medium text-foreground' : 'text-foreground'}`}>{text}</p>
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
    <div className={toolGridClass}>
      <form onSubmit={handleSubmit} className={`${toolFormClass} ${urlId ? 'order-last lg:order-first' : ''}`}>
        <div>
          <label htmlFor="convert-id" className={fieldLabelClass}>
            Identifier to convert
          </label>
          <Input
            id="convert-id"
            type="text"
            placeholder={ID_TYPES.find((t) => t.id === selectedType)?.placeholder || 'Enter value...'}
            value={inputId}
            onChange={(e) => onInputChange(e.target.value)}
            className="font-mono text-sm md:text-sm"
            autoComplete="off"
            spellCheck={false}
          />
          {detected && (
            <p className="mt-1.5 text-xs text-muted-foreground" role="status">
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

        <Button type="submit" size="lg" className="w-full no-tap-zoom" disabled={isFetching || !inputId.trim()}>
          {isFetching ? (
            <>
              <Loader2 className="animate-spin" aria-hidden="true" />
              Converting…
            </>
          ) : (
            'Convert'
          )}
        </Button>
      </form>

      <div className="min-w-0 space-y-4">
        {!urlId && (
          <ToolExamples
            title="One app, many identifiers"
            description="Microsoft identifies the same app in several ways: a Product ID in Store links, a package family name on the PC, a Windows Update category ID for its files, and older IDs from Windows 8, Windows Phone and Xbox. Enter any one to see the rest."
            examples={EXAMPLES}
          />
        )}

        {urlId && isPending && <SkeletonConvertResults />}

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
          <div className="animate-fade-in max-w-3xl overflow-hidden rounded-lg border border-border bg-card">
            <div className="flex flex-wrap items-center justify-between gap-3 border-b border-border px-4 py-3">
              <h2 className="min-w-0 truncate text-[15px] font-medium">{safeText(data.title, 120) ?? 'Conversion results'}</h2>
              <div className="flex gap-2">
                <Button asChild size="sm" variant="outline">
                  <Link to={appPath(data.productId)}>Details</Link>
                </Button>
                <Button asChild size="sm">
                  <Link to={`/packages/${encodeURIComponent(data.productId)}?type=ProductId`}>Packages</Link>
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
              <p className="border-t border-border bg-muted/40 px-4 py-3 text-[13px] text-muted-foreground">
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
