import { useEffect, useState } from 'react';
import { Package, Loader2, Link as LinkIcon, Server, Wand2 } from 'lucide-react';
import { useNavigate, useSearchParams } from 'react-router-dom';
import { Button } from './ui/button';
import { Input } from './ui/input';
import { FieldSelect } from './FieldSelect';
import { PackageResults } from './packages/PackageResults';
import { SkeletonPackageTable } from './ui/SkeletonSearchResults';
import { EmptyState } from './ui/EmptyStates';
import { RateLimitTimer } from './RateLimitTimer';
import { usePackages } from '@/hooks/useStoreApi';
import { useSession } from '@/contexts/SessionContext';
import { detectIdType } from '@/lib/storeIds';
import { ID_TYPES, ENVIRONMENTS, getApiError, type IdType, type Environment } from '@/services/api';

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
    <div className="animate-fade-in-up">
      <div className="grid items-start gap-6 lg:grid-cols-[minmax(280px,340px)_minmax(0,1fr)]">
        <form onSubmit={handleSubmit} className="space-y-4 mobile-form lg:sticky lg:top-20">
          <div>
            <label htmlFor="packages-id" className="mb-1.5 block text-xs font-medium text-muted-foreground">
              App, link or identifier
            </label>
            <Input
              id="packages-id"
              type="text"
              placeholder={ID_TYPES.find((t) => t.id === selectedType)?.placeholder || 'Enter identifier...'}
              value={inputId}
              onChange={(e) => onInputChange(e.target.value)}
              className="h-10 font-mono text-sm"
              autoComplete="off"
              spellCheck={false}
            />
            {detected && (
              <p className="mt-1.5 flex items-center gap-1 text-[11px] text-primary" role="status">
                <Wand2 className="h-3 w-3" aria-hidden="true" />
                Detected a {typeLabel}
              </p>
            )}
          </div>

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

          <Button type="submit" size="lg" className="w-full touch-target no-tap-zoom" disabled={isFetching || !inputId.trim()}>
            {isFetching ? (
              <>
                <Loader2 className="h-4 w-4 animate-spin" />
                Fetching…
              </>
            ) : (
              <>
                <Package className="h-4 w-4" />
                Get packages
              </>
            )}
          </Button>
          <p className="text-[11px] leading-relaxed text-muted-foreground">
            Files come straight from Microsoft’s servers. Large apps can take up to a minute the first time.
          </p>
        </form>

        <div className="min-w-0 space-y-4">
          {!urlId && (
            <div className="hidden flex-col items-center justify-center rounded-xl border border-dashed border-border/70 bg-card/40 px-6 py-16 text-center lg:flex">
              <Package className="h-8 w-8 text-muted-foreground/40" aria-hidden="true" />
              <p className="mt-3 text-sm font-medium text-foreground">No lookup yet</p>
              <p className="mt-1 max-w-sm text-xs text-muted-foreground">
                Paste a Microsoft Store link, a Product ID or a package family name and choose “Get packages” to list
                every file Microsoft publishes for that app.
              </p>
            </div>
          )}

          {loading && (
            <div className="mobile-tab-content space-y-3" aria-busy="true">
              <p className="flex items-center gap-2 text-xs text-muted-foreground">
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
                    <RateLimitTimer initialSeconds={apiErr.retryAfter || 60} label="Limit resets in" />
                  </span>
                ) : (
                  apiErr.message || 'Failed to fetch packages. Check your input and try again.'
                )
              }
              onRetry={apiErr.status === 404 ? undefined : () => refetch()}
              retryText="Try again"
            />
          )}

          {data && <PackageResults data={data} refreshing={isFetching} onRefresh={() => refetch()} />}
        </div>
      </div>
    </div>
  );
};

export default PackagesTab;
