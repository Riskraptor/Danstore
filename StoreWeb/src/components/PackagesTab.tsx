import { Suspense, lazy, useEffect, useState } from 'react';
import { Loader2, Link as LinkIcon, Server } from 'lucide-react';
import { useNavigate, useSearchParams } from 'react-router-dom';
import { Button } from './ui/button';
import { Input } from './ui/input';
import { FieldSelect } from './FieldSelect';
import { AdvancedFields } from './AdvancedFields';
import { ToolExamples } from './ToolExamples';
import { fieldLabelClass, toolFormClass, toolGridClass } from '@/lib/toolStyles';
import { SkeletonPackageTable } from './ui/SkeletonSearchResults';
import { EmptyState } from './ui/EmptyStates';
import { RateLimitTimer } from './RateLimitTimer';
import { NotFoundHelp } from './NotFoundHelp';
import { SEO } from './SEO';
import { safeText } from '@/lib/safeUrl';
import { usePackages } from '@/hooks/useStoreApi';
import { useSession } from '@/contexts/SessionContext';
import { detectIdType } from '@/lib/storeIds';
import { ID_TYPES, ENVIRONMENTS, getApiError, type IdType, type Environment } from '@/services/api';

const EXAMPLES = [
  { label: 'Windows Terminal', value: '9N0DX20HK701' },
  { label: 'WhatsApp', value: '9NKSQGP7F2NH' },
  { label: 'Python 3.12', value: '9NCVDN91XZQP' },
  { label: 'App Installer (winget)', value: '9NBLGGH4NNS1' },
].map((e) => ({ ...e, to: `/packages?id=${e.value}&type=ProductId` }));

// The results table (with its checkboxes and switch) loads with the first
// lookup instead of with the page; the lookup itself takes far longer.
const loadPackageResults = () => import('./packages/PackageResults');
const PackageResults = lazy(loadPackageResults);

interface PackagesTabProps {
  initialProductId?: string;
}

const isIdType = (value: string | null): value is IdType => !!value && ID_TYPES.some((t) => t.id === value);
const isEnvironment = (value: string | null): value is Environment => !!value && ENVIRONMENTS.some((e) => e.id === value);

const PackagesTab = ({ initialProductId }: PackagesTabProps) => {
  const { session, updateTab } = useSession();
  const navigate = useNavigate();
  const [searchParams] = useSearchParams();

  // The URL is the single source of truth for what is being looked up, so a
  // link (or a refresh) reproduces the page, and back/forward just work.
  const urlId = searchParams.get('id') ?? initialProductId ?? '';
  const urlType = searchParams.get('type');
  const urlEnv = searchParams.get('environment');
  const requestType: IdType = isIdType(urlType) ? urlType : 'ProductId';
  const requestEnv: Environment = isEnvironment(urlEnv) ? urlEnv : 'Production';

  const [inputId, setInputId] = useState(urlId || session.packages.inputId);
  const [selectedType, setSelectedType] = useState<IdType>(
    urlId ? requestType : isIdType(session.packages.selectedType) ? session.packages.selectedType : 'ProductId'
  );
  const [selectedEnv, setSelectedEnv] = useState<Environment>(
    urlId ? requestEnv : isEnvironment(session.packages.selectedEnv) ? session.packages.selectedEnv : 'Production'
  );
  const [detected, setDetected] = useState<IdType | null>(null);

  // Keep the form in step with the URL (back/forward, links from other tabs).
  useEffect(() => {
    if (!urlId) return;
    setInputId(urlId);
    setSelectedType(requestType);
    setSelectedEnv(requestEnv);
  }, [urlId, requestType, requestEnv]);

  useEffect(() => {
    updateTab('packages', { inputId, selectedType, selectedEnv });
  }, [inputId, selectedType, selectedEnv, updateTab]);

  const { data, error, isPending, isFetching, refetch } = usePackages(
    urlId ? { id: urlId, type: requestType, environment: requestEnv } : null
  );
  const loading = !!urlId && isPending;

  // Fetch the results table while Windows Update is still answering.
  useEffect(() => {
    if (urlId) void loadPackageResults().catch(() => {});
  }, [urlId]);

  const onInputChange = (value: string) => {
    setInputId(value);
    // Pasting a Store link or a package family name picks the right type,
    // so visitors don't have to know which identifier they're holding.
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
    const next = new URLSearchParams({ id, type: selectedType });
    if (selectedEnv !== 'Production') next.set('environment', selectedEnv);
    if (id === urlId && selectedType === requestType && selectedEnv === requestEnv) {
      refetch();
      return;
    }
    navigate(`/packages?${next.toString()}`);
  };

  const apiErr = error ? getApiError(error) : null;
  const errorBody = (error as { response?: { data?: { message?: string; downloadProhibited?: boolean } } } | null)?.response?.data;
  const typeLabel = ID_TYPES.find((t) => t.id === selectedType)?.label;

  return (
    <div className={toolGridClass}>
      <form onSubmit={handleSubmit} className={`${toolFormClass} ${urlId ? 'order-last lg:order-first' : ''}`}>
        <div>
          <label htmlFor="packages-id" className={fieldLabelClass}>
            App, link or identifier
          </label>
          <Input
            id="packages-id"
            type="text"
            placeholder={ID_TYPES.find((t) => t.id === selectedType)?.placeholder || 'Enter identifier...'}
            value={inputId}
            onChange={(e) => onInputChange(e.target.value)}
            className="font-mono text-sm md:text-sm"
            autoComplete="off"
            spellCheck={false}
          />
          {detected && (
            <p className="mt-1.5 text-xs text-muted-foreground" role="status">
              Detected a {typeLabel}
            </p>
          )}
        </div>

        <AdvancedFields
          id="packages-advanced"
          forceOpen={selectedEnv !== 'Production' || !['ProductId', 'url', 'PackageFamilyName'].includes(selectedType)}
          summary={`${ID_TYPES.find((t) => t.id === selectedType)?.label ?? selectedType} · ${selectedEnv}`}
        >
          <FieldSelect
            id="packages-type"
            label="Identifier type"
            value={selectedType}
            options={ID_TYPES.map((t) => ({ id: t.id, label: t.label }))}
            onChange={(v) => {
              setSelectedType(v);
              setDetected(null);
            }}
            icon={LinkIcon}
          />

          <FieldSelect
            id="packages-env"
            label="Environment"
            value={selectedEnv}
            options={ENVIRONMENTS.map((e) => ({ id: e.id, label: e.label, description: e.description }))}
            onChange={setSelectedEnv}
            icon={Server}
          />
        </AdvancedFields>

        <Button type="submit" size="lg" className="w-full no-tap-zoom" disabled={isFetching || !inputId.trim()}>
          {isFetching ? (
            <>
              <Loader2 className="animate-spin" aria-hidden="true" />
              Fetching…
            </>
          ) : (
            'Get packages'
          )}
        </Button>
        <p className="text-xs leading-relaxed text-muted-foreground">
          Files come straight from Microsoft’s servers. Large apps can take up to a minute the first time.
        </p>
      </form>

      <div className="min-w-0 space-y-4">
        {!urlId && (
          <ToolExamples
            title="Every file behind a Store app"
            description="Paste a Microsoft Store link, a Product ID or a package family name. You get the app package, each dependency, their checksums, and the exact set your PC needs, with links that download straight from Microsoft."
            examples={EXAMPLES}
          />
        )}

        {loading && (
          <div className="space-y-3" aria-busy="true">
            <p className="flex items-center gap-2 text-[0.8125rem] text-muted-foreground">
              <Loader2 className="h-3.5 w-3.5 animate-spin" aria-hidden="true" />
              Asking Windows Update for this app’s files…
            </p>
            <SkeletonPackageTable rows={5} />
          </div>
        )}

        {apiErr && !data && (
          <EmptyState
            type={apiErr.status === 429 ? 'rateLimit' : apiErr.status === 404 ? 'packages' : 'error'}
            title={errorBody?.downloadProhibited ? 'Downloads not offered' : undefined}
            retryAfter={apiErr.status === 429 ? apiErr.retryAfter : undefined}
            description={
              apiErr.status === 429 ? (
                <span className="mt-2 block text-xs text-muted-foreground">
                  <RateLimitTimer initialSeconds={apiErr.retryAfter || 60} label="You can search again in" />
                </span>
              ) : apiErr.status === 404 && !errorBody?.downloadProhibited ? (
                <NotFoundHelp id={urlId} typeLabel={ID_TYPES.find((t) => t.id === requestType)?.label} />
              ) : (
                // The publisher's refusal is the API's own plain sentence; any other error's text can be raw.
                errorBody?.downloadProhibited && errorBody.message
                  ? errorBody.message
                  : 'We couldn’t load this app’s packages. Check your connection and try again.'
              )
            }
            onRetry={apiErr.status === 404 ? undefined : () => refetch()}
            retryText="Try again"
          />
        )}

        {data && (
          <>
            {/* Each app's package page has its own title (shared links and tabs). */}
            <SEO
              title={`${safeText(data.name, 80) ?? data.productId} packages (${data.productId})`}
              description={`Download the package files Microsoft publishes for ${safeText(data.name, 80) ?? data.productId}: the app and each dependency, with SHA-256 checksums, straight from Microsoft’s servers.`}
              path={`/packages/${encodeURIComponent(data.productId)}`}
            />
            <Suspense fallback={<SkeletonPackageTable rows={5} />}>
              <PackageResults data={data} refreshing={isFetching} onRefresh={() => refetch()} />
            </Suspense>
          </>
        )}
      </div>
    </div>
  );
};

export default PackagesTab;
