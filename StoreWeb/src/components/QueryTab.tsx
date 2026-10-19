import { useEffect, useState } from 'react';
import { Link, useNavigate, useSearchParams } from 'react-router-dom';
import { ChevronDown, ChevronUp, ExternalLink, Loader2, Link as LinkIcon, Server, Share2, Star } from 'lucide-react';
import { Button } from './ui/button';
import { Input } from './ui/input';
import { FieldSelect } from './FieldSelect';
import { AppIcon } from './AppIcon';
import { CopyButton } from './CopyButton';
import { RateLimitTimer } from './RateLimitTimer';
import { SkeletonProductDetail } from './ui/SkeletonSearchResults';
import { EmptyState } from './ui/EmptyStates';
import { SEO } from './SEO';
import { InstallOptions } from './InstallOptions';
import { ToolExamples } from './ToolExamples';
import { fieldLabelClass, toolFormClass, toolGridClass } from '@/lib/toolStyles';
import { ChartSection } from './ChartSection';
import { StoreImage } from './StoreImage';
import { useAddons, useProductDetails } from '@/hooks/useStoreApi';
import { useSession } from '@/contexts/SessionContext';
import { copyToClipboard } from '@/lib/utils';
import { absoluteUrl } from '@/lib/site';
import { appDescription, appImage, appJsonLd, appPath, appTitle, storePageUrl, versionOf } from '@/lib/appSeo';
import { detectIdType, formatIdType } from '@/lib/storeIds';
import { describeWindowsVersion, formatBytes } from '@/lib/packages';
import { safeImageUrl, safeLinkUrl, safeText } from '@/lib/safeUrl';
import { ID_TYPES, ENVIRONMENTS, getApiError, type Environment, type IdType, type Product } from '@/services/api';
import { POPULAR_APPS } from '@/lib/discover';

const EXAMPLES = POPULAR_APPS.filter((a) => ['9N0DX20HK701', '9NKSQGP7F2NH', 'XP9KHM4BK9FZ7Q', '9PDXGNCFSCZV'].includes(a.id)).map((a) => ({
  label: a.title,
  value: a.id,
  to: appPath(a.id),
}));

interface QueryTabProps {
  initialProductId?: string;
}

const isIdType = (value: string | null): value is IdType => !!value && ID_TYPES.some((t) => t.id === value);
const isEnvironment = (value: string | null): value is Environment => !!value && ENVIRONMENTS.some((e) => e.id === value);

const formatDate = (value?: string | null) => {
  if (!value) return undefined;
  const d = new Date(value);
  // DisplayCatalog uses 0001-01-01 for "unknown".
  if (Number.isNaN(d.getTime()) || d.getFullYear() < 1990) return undefined;
  return d.toLocaleDateString(undefined, { year: 'numeric', month: 'short', day: 'numeric' });
};

// Capabilities worth explaining; the rest are shown by name.
const CAPABILITY_LABELS: Record<string, string> = {
  runFullTrust: 'Full trust (classic desktop app)',
  internetClient: 'Internet access',
  internetClientServer: 'Internet access, incoming and outgoing',
  privateNetworkClientServer: 'Home and work networks',
  broadFileSystemAccess: 'Access to all files',
  webcam: 'Camera',
  microphone: 'Microphone',
  location: 'Location',
  picturesLibrary: 'Pictures library',
  videosLibrary: 'Videos library',
  musicLibrary: 'Music library',
  documentsLibrary: 'Documents library',
  removableStorage: 'Removable storage',
  bluetooth: 'Bluetooth',
  appointments: 'Calendar',
  contacts: 'Contacts',
  userAccountInformation: 'Account information',
  allowElevation: 'Can request administrator rights',
};

const describePrice = (product: Product) => {
  const display = safeText(product.displayPrice, 24);
  if (display) return display;
  if (!product.price) return undefined;
  if (product.price.amount === 0) return 'Free';
  try {
    return new Intl.NumberFormat(undefined, { style: 'currency', currency: product.price.currency || 'USD' }).format(product.price.amount);
  } catch {
    return String(product.price.amount);
  }
};

const Fact = ({ label, value }: { label: string; value?: string | null }) =>
  value ? (
    <div className="px-4 py-3">
      <dt className="text-xs text-muted-foreground">{label}</dt>
      <dd className="mt-0.5 break-words text-sm text-foreground">{value}</dd>
    </div>
  ) : null;

const IdRow = ({ label, value }: { label: string; value?: string | null }) => {
  const text = safeText(value, 200);
  if (!text) return null;
  return (
    <div className="flex items-center justify-between gap-2 bg-card px-4 py-3">
      <div className="min-w-0">
        <p className="text-xs text-muted-foreground">{label}</p>
        <p className="mt-0.5 break-all font-mono text-[13px] text-foreground">{text}</p>
      </div>
      <CopyButton value={text} label={`Copy ${label}`} />
    </div>
  );
};

/** A titled panel on the app page. */
const Panel = ({ title, children, action, id }: { title: string; children: React.ReactNode; action?: React.ReactNode; id?: string }) => (
  <section aria-labelledby={id} className="rounded-lg border border-border bg-card">
    <div className="flex items-center justify-between gap-3 px-5 pt-4">
      <h2 id={id} className="text-[15px] font-medium text-foreground">
        {title}
      </h2>
      {action}
    </div>
    <div className="p-5 pt-3">{children}</div>
  </section>
);

/** One screenshot: a 16:9 placeholder until the image arrives, then its own width. */
const Screenshot = ({ src, full, alt }: { src: string; full: string; alt: string }) => {
  const [loaded, setLoaded] = useState(false);
  const [gone, setGone] = useState(false);
  if (gone) return null;
  return (
    <a
      href={full}
      target="_blank"
      rel="noopener noreferrer"
      className={`block h-40 overflow-hidden rounded-md border border-border sm:h-52 ${loaded ? '' : 'shimmer aspect-video'}`}
    >
      <StoreImage
        src={src}
        requestWidth={640}
        alt={alt}
        loading="lazy"
        decoding="async"
        onLoaded={() => setLoaded(true)}
        onUnavailable={() => setGone(true)}
        className="h-full w-auto max-w-none"
      />
    </a>
  );
};

const Description = ({ text }: { text?: string | null }) => {
  const [expanded, setExpanded] = useState(false);
  const clean = safeText(text, 6000);
  if (!clean) return null;
  const long = clean.length > 280;
  return (
    <div>
      <p className={`whitespace-pre-line text-[15px] leading-relaxed text-muted-foreground ${!expanded && long ? 'line-clamp-4' : ''}`}>{clean}</p>
      {long && (
        <button
          type="button"
          onClick={() => setExpanded((v) => !v)}
          className="mt-2 flex items-center gap-1 text-[13px] font-medium text-primary hover:underline"
          aria-expanded={expanded}
        >
          {expanded ? (
            <>
              Show less <ChevronUp className="h-3.5 w-3.5" aria-hidden="true" />
            </>
          ) : (
            <>
              Read more <ChevronDown className="h-3.5 w-3.5" aria-hidden="true" />
            </>
          )}
        </button>
      )}
    </div>
  );
};

const Addons = ({ productId, environment }: { productId: string; environment: Environment }) => {
  const [open, setOpen] = useState(false);
  const { data, isLoading, error } = useAddons(productId, open, environment);
  return (
    <Panel
      id="addons-heading"
      title={data ? `Add-ons and DLC (${data.totalAddons})` : 'Add-ons and DLC'}
      action={
        !open && (
          <Button size="sm" variant="outline" onClick={() => setOpen(true)}>
            Show add-ons
          </Button>
        )
      }
    >
      {!open && <p className="text-sm text-muted-foreground">Extra content sold or offered for this title.</p>}
      {open && isLoading && <Loader2 className="h-4 w-4 animate-spin text-muted-foreground" aria-label="Loading add-ons" />}
      {open && error && <p className="text-sm text-muted-foreground">Add-ons could not be loaded.</p>}
      {data && data.addons.length === 0 && <p className="text-sm text-muted-foreground">No add-ons are listed in this market.</p>}
      {data && data.addons.length > 0 && (
        <ul className="divide-y divide-border overflow-hidden rounded-md border border-border">
          {data.addons.map((addon) => (
            <li key={addon.productId} className="flex items-center justify-between gap-3 px-3.5 py-2.5">
              <div className="min-w-0">
                <p className="truncate text-sm">{safeText(addon.title, 120) ?? addon.productId}</p>
                <p className="font-mono text-xs text-muted-foreground">{addon.productId}</p>
              </div>
              <Link to={appPath(addon.productId)} className="shrink-0 text-[13px] text-primary hover:underline">
                Details
              </Link>
            </li>
          ))}
        </ul>
      )}
    </Panel>
  );
};

interface ProductViewProps {
  product: Product;
  environment: Environment;
  /** On the app's own page (/product/:id) the title is the page's <h1>. */
  isAppPage: boolean;
}

const ProductView = ({ product, environment, isAppPage }: ProductViewProps) => {
  const Heading = isAppPage ? 'h1' : 'h2';
  const title = safeText(product.title, 160) ?? product.productId;
  const developer = safeText(product.developer, 100);
  const publisher = safeText(product.publisher, 100);
  const rating = typeof product.rating === 'number' && product.rating > 0 && product.rating <= 5 ? product.rating : null;
  // Remembered by URL, so the next app looked up gets its own chance.
  const [failedHero, setFailedHero] = useState<string | null>(null);
  const [loadedHero, setLoadedHero] = useState<string | null>(null);
  const hero = safeImageUrl(product.heroImage) && product.heroImage !== failedHero ? product.heroImage : null;
  const screenshots = (product.images ?? [])
    .filter((i) => i.purpose?.toLowerCase() === 'screenshot')
    .map((i) => ({ src: i.url, full: safeImageUrl(i.url) }))
    .filter((i): i is { src: string; full: string } => !!i.full)
    .slice(0, 10);
  const price = describePrice(product);
  const isGame = product.productKind?.toLowerCase() === 'game';
  const updated = formatDate(product.lastUpdated ?? product.lastModified);
  const released = formatDate(product.releaseDate);
  const currentVersion = versionOf(product.currentPackage);
  const shareUrl = absoluteUrl(`/share/${encodeURIComponent(product.productId)}`);
  const storeUrl = storePageUrl(product.productId);
  const website = safeLinkUrl(product.websiteUrl);
  const support = safeLinkUrl(product.supportUrl);
  const privacy = safeLinkUrl(product.privacyUrl);

  const share = async () => {
    if (typeof navigator.share === 'function') {
      try {
        await navigator.share({ title, text: `${title} on DanStore`, url: shareUrl });
        return;
      } catch (err) {
        if ((err as Error)?.name === 'AbortError') return;
      }
    }
    copyToClipboard(shareUrl, 'Link copied');
  };

  const capabilities = (product.capabilities ?? []).filter((c) => !c.includes('.'));
  const category = safeText(product.category, 40) ?? (isGame ? 'Game' : 'App');
  const meta = [category, price, product.isWin32 ? 'Installer (exe/msi)' : null, updated ? `Updated ${updated}` : null].filter(
    (m): m is string => !!m,
  );

  return (
    <div className="space-y-4">
      {/* Matches what api/app/[id].js serves to crawlers for this page. Apps
          from test environments are not real Store listings: kept out of search. */}
      <SEO
        title={appTitle(product)}
        description={appDescription(product)}
        path={appPath(product.productId)}
        image={appImage(product)}
        jsonLd={environment === 'Production' ? appJsonLd(product) : undefined}
        noindex={environment !== 'Production'}
      />
      <div className="animate-fade-in overflow-hidden rounded-lg border border-border bg-card">
        {hero && (
          <div className={`h-32 overflow-hidden border-b border-border sm:h-44 ${loadedHero === hero ? 'bg-muted' : 'shimmer'}`}>
            <StoreImage
              key={hero}
              src={hero}
              requestWidth={1200}
              minNaturalWidth={600}
              onUnavailable={() => setFailedHero(hero)}
              onLoaded={() => setLoadedHero(hero)}
              className="h-full w-full object-cover"
            />
          </div>
        )}
        <div className="p-5 sm:p-6">
          <div className="flex flex-col gap-4 sm:flex-row sm:items-start sm:gap-5">
            <AppIcon
              src={product.logoImage ?? product.posterImage}
              size={88}
              className={`rounded-2xl border border-border bg-card ${hero ? '-mt-14 sm:-mt-16' : ''}`}
            />
            <div className="min-w-0 flex-1">
              <Heading className="text-2xl tracking-[-0.02em] text-foreground sm:text-[28px]">{title}</Heading>
              {(developer || publisher) && (
                <p className="mt-1 text-sm text-muted-foreground">
                  {developer ?? publisher}
                  {developer && publisher && publisher !== developer && <> · Published by {publisher}</>}
                </p>
              )}
              <p className="mt-3 text-[13px] leading-6 text-muted-foreground">
                {rating !== null && (
                  <span className="whitespace-nowrap">
                    <Star className="-mt-0.5 mr-1 inline h-3.5 w-3.5 fill-warning text-warning" aria-hidden="true" />
                    <span className="font-medium text-foreground">{rating.toFixed(1)}</span>
                    {product.ratingCount ? ` (${product.ratingCount.toLocaleString()} ratings)` : null}
                  </span>
                )}
                {meta.map((m, i) => (
                  <span key={m}>
                    {(rating !== null || i > 0) && (
                      <>
                        {' '}
                        <span className="mx-1 opacity-60" aria-hidden="true">
                          ·
                        </span>{' '}
                      </>
                    )}
                    <span className="whitespace-nowrap">{m}</span>
                  </span>
                ))}
              </p>
            </div>
          </div>

          <div className="mt-5 flex flex-wrap gap-2">
            <Button asChild className="flex-1 sm:flex-none">
              <Link to={`/packages/${encodeURIComponent(product.productId)}?type=ProductId${environment !== 'Production' ? `&environment=${environment}` : ''}`}>
                Get packages
              </Link>
            </Button>
            <Button variant="outline" asChild>
              <a href={storeUrl} target="_blank" rel="noopener noreferrer" aria-label="Microsoft Store (opens in a new tab)">
                <span>
                  <span className="hidden sm:inline">Microsoft </span>Store
                </span>
                <ExternalLink className="opacity-60" aria-hidden="true" />
              </a>
            </Button>
            <Button variant="ghost" onClick={share} className="px-3 sm:px-4" aria-label="Share">
              <Share2 aria-hidden="true" />
              <span className="hidden sm:inline">Share</span>
            </Button>
          </div>

          <div className="mt-6 border-t border-border pt-5">
            <Description text={product.description ?? product.shortDescription} />
          </div>
        </div>
      </div>

      <InstallOptions productId={product.productId} />

      {screenshots.length > 0 && (
        <Panel id="screenshots-heading" title="Screenshots">
          <ul className="scrollbar-none -mx-5 flex snap-x gap-3 overflow-x-auto px-5 pb-1">
            {screenshots.map((shot, i) => (
              <li key={shot.src} className="shrink-0 snap-start">
                <Screenshot src={shot.src} full={shot.full} alt={`${title} screenshot ${i + 1}`} />
              </li>
            ))}
          </ul>
        </Panel>
      )}

      <Panel id="requirements-heading" title="Requirements and package">
        <dl className="grid grid-cols-1 gap-px overflow-hidden rounded-md border border-border bg-border sm:grid-cols-2 sm:[&>*:last-child:nth-child(odd)]:col-span-2 [&>*]:bg-card">
          <Fact label="Requires" value={describeWindowsVersion(product.minWindowsVersion)} />
          <Fact label="Architectures" value={product.architectures?.length ? product.architectures.join(', ') : undefined} />
          <Fact label="Download size" value={product.downloadSize ? formatBytes(product.downloadSize) : undefined} />
          <Fact label="Installed size" value={product.installSize ? formatBytes(product.installSize) : undefined} />
          <Fact label="Current version" value={currentVersion} />
          <Fact label="First released" value={released} />
        </dl>
        {capabilities.length > 0 && (
          <div className="mt-5">
            <h3 className="text-[13px] font-medium text-foreground">Permissions it declares</h3>
            <ul className="mt-2 flex flex-wrap gap-1.5">
              {capabilities.map((c) => (
                <li key={c} className="rounded border border-border px-2 py-0.5 text-xs text-muted-foreground" title={c}>
                  {CAPABILITY_LABELS[c] ?? c}
                </li>
              ))}
            </ul>
          </div>
        )}
        {(website || support || privacy) && (
          <div className="mt-5 flex flex-wrap gap-x-5 gap-y-1 text-[13px]">
            {website && (
              <a href={website} target="_blank" rel="noopener noreferrer nofollow" className="text-primary hover:underline">
                Publisher website
              </a>
            )}
            {support && (
              <a href={support} target="_blank" rel="noopener noreferrer nofollow" className="text-primary hover:underline">
                Support
              </a>
            )}
            {privacy && (
              <a href={privacy} target="_blank" rel="noopener noreferrer nofollow" className="text-primary hover:underline">
                Privacy policy
              </a>
            )}
          </div>
        )}
      </Panel>

      <Panel id="identifiers-heading" title="Identifiers">
        <div className="grid grid-cols-1 gap-px overflow-hidden rounded-md border border-border bg-border md:grid-cols-2 md:[&>*:last-child:nth-child(odd)]:col-span-2">
          <IdRow label="Product ID" value={product.productId} />
          <IdRow label="Package family name" value={product.packageFamilyName} />
          <IdRow label="Windows Update category ID" value={product.wuCategoryId} />
          <IdRow label="SKU ID" value={product.skuId} />
          {product.alternateIds?.map((id) => (
            <IdRow key={`${id.type}-${id.value}`} label={formatIdType(id.type)} value={id.value} />
          ))}
        </div>
      </Panel>

      {product.hasAddons && <Addons productId={product.productId} environment={environment} />}

      {environment === 'Production' && (
        <div className="pt-4">
          <ChartSection
            id="related-apps"
            title={isGame ? 'Popular games on the Store' : 'Popular apps on the Store'}
            chart="top-free"
            media={isGame ? 'games' : 'apps'}
            excludeId={product.productId}
            limit={8}
            columns={2}
          />
        </div>
      )}
    </div>
  );
};

const QueryTab = ({ initialProductId }: QueryTabProps) => {
  const { session, updateTab } = useSession();
  const navigate = useNavigate();
  const [searchParams] = useSearchParams();

  const urlId = searchParams.get('id') ?? initialProductId ?? '';
  const urlType = searchParams.get('type');
  const urlEnv = searchParams.get('environment');
  // Links from search results carry type=ProductId; a bare /product/<id>
  // link means a product ID too, never whatever type the form last used.
  const requestType: IdType = isIdType(urlType) ? urlType : 'ProductId';
  const requestEnv: Environment = isEnvironment(urlEnv) ? urlEnv : 'Production';

  const [inputId, setInputId] = useState(urlId || session.query.inputId);
  const [selectedType, setSelectedType] = useState<IdType>(
    urlId ? requestType : isIdType(session.query.selectedType) ? session.query.selectedType : 'ProductId'
  );
  const [selectedEnv, setSelectedEnv] = useState<Environment>(
    urlId ? requestEnv : isEnvironment(session.query.selectedEnv) ? session.query.selectedEnv : 'Production'
  );
  const [detected, setDetected] = useState<IdType | null>(null);

  useEffect(() => {
    if (!urlId) return;
    setInputId(urlId);
    setSelectedType(requestType);
    setSelectedEnv(requestEnv);
  }, [urlId, requestType, requestEnv]);

  useEffect(() => {
    updateTab('query', { inputId, selectedType, selectedEnv });
  }, [inputId, selectedType, selectedEnv, updateTab]);

  const { data, error, isPending, isFetching, refetch } = useProductDetails(
    urlId ? { id: urlId, type: requestType, environment: requestEnv } : null
  );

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
    if (id === urlId && selectedType === requestType && selectedEnv === requestEnv) {
      refetch();
      return;
    }
    const next = new URLSearchParams({ id, type: selectedType });
    if (selectedEnv !== 'Production') next.set('environment', selectedEnv);
    navigate(`/query?${next.toString()}`);
  };

  const apiErr = error ? getApiError(error) : null;

  return (
    <div className={toolGridClass}>
      <form onSubmit={handleSubmit} className={`${toolFormClass} ${urlId ? 'order-last lg:order-first' : ''}`}>
        <div>
          <label htmlFor="query-id" className={fieldLabelClass}>
            App, link or identifier
          </label>
          <Input
            id="query-id"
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
          id="query-type"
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
          id="query-env"
          label="Environment"
          value={selectedEnv}
          options={ENVIRONMENTS.map((e) => ({ id: e.id, label: e.label, description: e.description }))}
          onChange={setSelectedEnv}
          icon={Server}
        />

        <Button type="submit" size="lg" className="w-full no-tap-zoom" disabled={isFetching || !inputId.trim()}>
          {isFetching ? (
            <>
              <Loader2 className="animate-spin" aria-hidden="true" />
              Looking up…
            </>
          ) : (
            'Look up app'
          )}
        </Button>
      </form>

      <div className="min-w-0 space-y-4">
        {!urlId && (
          <ToolExamples
            title="Everything the Store knows about an app"
            description="Paste a Microsoft Store link, a Product ID or a package family name to see the publisher, system requirements, declared permissions, screenshots, the winget command and every identifier Microsoft uses for the app."
            examples={EXAMPLES}
          />
        )}

        {urlId && isPending && <SkeletonProductDetail />}

        {apiErr && !data && (
          <EmptyState
            type={apiErr.status === 429 ? 'rateLimit' : apiErr.status === 404 ? 'query' : 'error'}
            retryAfter={apiErr.status === 429 ? apiErr.retryAfter : undefined}
            description={
              apiErr.status === 429 ? (
                <span className="mt-2 block text-xs text-muted-foreground">
                  <RateLimitTimer initialSeconds={apiErr.retryAfter || 60} label="Limit resets in" />
                </span>
              ) : apiErr.status === 404 ? (
                `Nothing was found for “${urlId}” as a ${ID_TYPES.find((t) => t.id === requestType)?.label ?? 'identifier'} in ${requestEnv}.`
              ) : (
                apiErr.message || 'Failed to look up this app.'
              )
            }
            onRetry={apiErr.status === 404 ? undefined : () => refetch()}
            retryText="Try again"
          />
        )}

        {data?.found && <ProductView product={data} environment={requestEnv} isAppPage={!!initialProductId} />}
      </div>
    </div>
  );
};

export default QueryTab;
