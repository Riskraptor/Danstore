import { useEffect, useState } from 'react';
import { Link, useNavigate, useSearchParams } from 'react-router-dom';
import {
  ArrowRight,
  Building2,
  Calendar,
  ChevronDown,
  ChevronUp,
  Cpu,
  ExternalLink,
  FileQuestion,
  Gamepad2,
  Globe,
  HardDrive,
  Link as LinkIcon,
  Loader2,
  Package,
  Puzzle,
  Server,
  Share2,
  Shield,
  Star,
  Tag,
  User,
  Wand2,
} from 'lucide-react';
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

const Fact = ({ icon: Icon, label, value }: { icon: React.ElementType; label: string; value?: string | null }) =>
  value ? (
    <div className="flex items-start gap-2.5 rounded-lg border border-border bg-muted/20 px-3 py-2">
      <Icon className="mt-0.5 h-4 w-4 shrink-0 text-muted-foreground" aria-hidden="true" />
      <div className="min-w-0">
        <p className="text-[10px] font-medium uppercase tracking-wider text-muted-foreground">{label}</p>
        <p className="break-words text-sm">{value}</p>
      </div>
    </div>
  ) : null;

const IdRow = ({ label, value }: { label: string; value?: string | null }) => {
  const text = safeText(value, 200);
  if (!text) return null;
  return (
    <div className="flex items-center justify-between gap-2 bg-card px-3 py-2.5">
      <div className="min-w-0">
        <p className="text-[10px] font-medium uppercase tracking-wider text-muted-foreground">{label}</p>
        <p className="break-all font-mono text-xs">{text}</p>
      </div>
      <CopyButton value={text} label={`Copy ${label}`} />
    </div>
  );
};

const Description = ({ text }: { text?: string | null }) => {
  const [expanded, setExpanded] = useState(false);
  const clean = safeText(text, 6000);
  if (!clean) return null;
  const long = clean.length > 280;
  return (
    <div>
      <p className={`whitespace-pre-line text-sm leading-relaxed text-muted-foreground ${!expanded && long ? 'line-clamp-4' : ''}`}>{clean}</p>
      {long && (
        <button
          type="button"
          onClick={() => setExpanded((v) => !v)}
          className="mt-1.5 flex items-center gap-1 text-xs font-medium text-primary hover:underline"
          aria-expanded={expanded}
        >
          {expanded ? (
            <>
              Show less <ChevronUp className="h-3 w-3" />
            </>
          ) : (
            <>
              Read more <ChevronDown className="h-3 w-3" />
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
    <section className="rounded-xl border border-border bg-card p-4">
      <div className="flex items-center justify-between gap-3">
        <h4 className="flex items-center gap-2 text-sm font-semibold">
          <Puzzle className="h-4 w-4 text-primary" aria-hidden="true" />
          Add-ons and DLC
          {data && <span className="font-normal text-muted-foreground">({data.totalAddons})</span>}
        </h4>
        {!open && (
          <Button size="sm" variant="outline" className="h-8" onClick={() => setOpen(true)}>
            Show add-ons
          </Button>
        )}
      </div>
      {open && isLoading && <Loader2 className="mt-3 h-4 w-4 animate-spin text-muted-foreground" aria-label="Loading add-ons" />}
      {open && error && <p className="mt-3 text-xs text-muted-foreground">Add-ons could not be loaded.</p>}
      {data && data.addons.length === 0 && <p className="mt-3 text-xs text-muted-foreground">No add-ons are listed in this market.</p>}
      {data && data.addons.length > 0 && (
        <ul className="mt-3 divide-y divide-border overflow-hidden rounded-lg border border-border">
          {data.addons.map((addon) => (
            <li key={addon.productId} className="flex items-center justify-between gap-3 bg-card px-3 py-2">
              <div className="min-w-0">
                <p className="truncate text-sm">{safeText(addon.title, 120) ?? addon.productId}</p>
                <p className="font-mono text-[11px] text-muted-foreground">{addon.productId}</p>
              </div>
              <Link to={appPath(addon.productId)} className="shrink-0 text-xs text-primary hover:underline">
                Details
              </Link>
            </li>
          ))}
        </ul>
      )}
    </section>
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

  return (
    <div className="space-y-4 animate-fade-in-up mobile-tab-content">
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
      <div className="overflow-hidden rounded-xl border border-border bg-card">
        {hero && (
          <div className="relative h-36 overflow-hidden sm:h-44">
            <StoreImage
              key={hero}
              src={hero}
              requestWidth={1200}
              minNaturalWidth={600}
              onUnavailable={() => setFailedHero(hero)}
              className="h-full w-full object-cover opacity-60"
            />
            <div className="absolute inset-0 bg-gradient-to-t from-card to-transparent" />
          </div>
        )}
        <div className={`relative p-5 sm:p-6 ${hero ? '-mt-14' : ''}`}>
          <div className="flex flex-col gap-4 sm:flex-row sm:items-end">
            <AppIcon src={product.logoImage ?? product.posterImage} size={96} className="rounded-2xl border border-border bg-card shadow-xl" />
            <div className="min-w-0 flex-1">
              <Heading className="text-xl font-bold sm:text-2xl">{title}</Heading>
              <div className="mt-1 flex flex-wrap items-center gap-x-4 gap-y-1 text-sm text-muted-foreground">
                {developer && (
                  <span className="flex items-center gap-1.5">
                    <User className="h-3.5 w-3.5" aria-hidden="true" />
                    {developer}
                  </span>
                )}
                {publisher && publisher !== developer && (
                  <span className="flex items-center gap-1.5">
                    <Building2 className="h-3.5 w-3.5" aria-hidden="true" />
                    {publisher}
                  </span>
                )}
              </div>
            </div>
          </div>

          <div className="mt-5 flex flex-wrap gap-2">
            {rating !== null && (
              <span className="flex items-center gap-1.5 rounded-lg border border-warning/20 bg-warning/10 px-3 py-1.5 text-xs font-medium">
                <Star className="h-3.5 w-3.5 fill-warning text-warning" aria-hidden="true" />
                <span className="text-warning">{rating.toFixed(1)}</span>
                {product.ratingCount ? (
                  <span className="border-l border-warning/20 pl-1.5 text-muted-foreground">{product.ratingCount.toLocaleString()} ratings</span>
                ) : null}
              </span>
            )}
            <span className="flex items-center gap-1.5 rounded-lg border border-primary/10 bg-primary/10 px-3 py-1.5 text-xs font-medium text-primary">
              {isGame ? <Gamepad2 className="h-3.5 w-3.5" aria-hidden="true" /> : <Tag className="h-3.5 w-3.5" aria-hidden="true" />}
              {safeText(product.category, 40) ?? (isGame ? 'Game' : 'App')}
            </span>
            {price && <span className="rounded-lg border border-border bg-muted px-3 py-1.5 text-xs font-medium">{price}</span>}
            {product.isWin32 && (
              <span className="rounded-lg border border-warning/20 bg-warning/10 px-3 py-1.5 text-xs font-medium text-warning">
                Installer (exe/msi)
              </span>
            )}
            {updated && (
              <span className="flex items-center gap-1.5 rounded-lg border border-border bg-muted px-3 py-1.5 text-xs text-muted-foreground">
                <Calendar className="h-3.5 w-3.5" aria-hidden="true" />
                Updated {updated}
              </span>
            )}
          </div>

          <div className="mt-5 flex flex-wrap gap-2">
            <Button asChild className="flex-1 sm:flex-none">
              <Link to={`/packages/${encodeURIComponent(product.productId)}?type=ProductId${environment !== 'Production' ? `&environment=${environment}` : ''}`}>
                <Package className="h-4 w-4" aria-hidden="true" />
                Get packages
              </Link>
            </Button>
            <Button variant="outline" asChild>
              <a href={storeUrl} target="_blank" rel="noopener noreferrer">
                <ExternalLink className="h-4 w-4" aria-hidden="true" />
                Microsoft Store
              </a>
            </Button>
            <Button variant="outline" onClick={share}>
              <Share2 className="h-4 w-4" aria-hidden="true" />
              Share
            </Button>
          </div>

          <div className="mt-6">
            <Description text={product.description ?? product.shortDescription} />
          </div>
        </div>
      </div>

      <InstallOptions productId={product.productId} />

      {screenshots.length > 0 && (
        <section aria-label="Screenshots" className="rounded-xl border border-border bg-card p-4">
          <h4 className="mb-3 text-sm font-semibold">Screenshots</h4>
          <ul className="flex snap-x gap-3 overflow-x-auto pb-2">
            {screenshots.map((shot, i) => (
              <li key={shot.src} className="shrink-0 snap-start">
                <a href={shot.full} target="_blank" rel="noopener noreferrer" className="block overflow-hidden rounded-lg border border-border">
                  <StoreImage
                    src={shot.src}
                    requestWidth={640}
                    alt={`${title} screenshot ${i + 1}`}
                    loading="lazy"
                    decoding="async"
                    className="h-40 w-auto max-w-none sm:h-48"
                  />
                </a>
              </li>
            ))}
          </ul>
        </section>
      )}

      <section className="rounded-xl border border-border bg-card p-4">
        <h4 className="mb-3 text-sm font-semibold">Requirements and package</h4>
        <div className="grid grid-cols-1 gap-2 sm:grid-cols-2">
          <Fact icon={Shield} label="Requires" value={describeWindowsVersion(product.minWindowsVersion)} />
          <Fact icon={Cpu} label="Architectures" value={product.architectures?.length ? product.architectures.join(', ') : undefined} />
          <Fact icon={HardDrive} label="Download size" value={product.downloadSize ? formatBytes(product.downloadSize) : undefined} />
          <Fact icon={HardDrive} label="Installed size" value={product.installSize ? formatBytes(product.installSize) : undefined} />
          <Fact icon={Package} label="Current version" value={currentVersion} />
          <Fact icon={Calendar} label="First released" value={released} />
        </div>
        {product.capabilities && product.capabilities.filter((c) => !c.includes('.')).length > 0 && (
          <div className="mt-4">
            <p className="mb-2 text-[10px] font-medium uppercase tracking-wider text-muted-foreground">Permissions it declares</p>
            <ul className="flex flex-wrap gap-1.5">
              {product.capabilities
                .filter((c) => !c.includes('.'))
                .map((c) => (
                  <li key={c} className="rounded-full border border-border bg-muted/30 px-2.5 py-0.5 text-[11px]" title={c}>
                    {CAPABILITY_LABELS[c] ?? c}
                  </li>
                ))}
            </ul>
          </div>
        )}
        {(website || support || privacy) && (
          <div className="mt-4 flex flex-wrap gap-x-4 gap-y-1 text-xs">
            {website && (
              <a href={website} target="_blank" rel="noopener noreferrer nofollow" className="flex items-center gap-1 text-primary hover:underline">
                <Globe className="h-3.5 w-3.5" aria-hidden="true" /> Publisher website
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
      </section>

      <section className="rounded-xl border border-border bg-card p-4">
        <h4 className="mb-3 text-sm font-semibold">Identifiers</h4>
        <div className="grid grid-cols-1 gap-px overflow-hidden rounded-lg border border-border bg-border md:grid-cols-2 md:[&>*:last-child:nth-child(odd)]:col-span-2">
          <IdRow label="Product ID" value={product.productId} />
          <IdRow label="Package family name" value={product.packageFamilyName} />
          <IdRow label="Windows Update category ID" value={product.wuCategoryId} />
          <IdRow label="SKU ID" value={product.skuId} />
          {product.alternateIds?.map((id) => (
            <IdRow key={`${id.type}-${id.value}`} label={formatIdType(id.type)} value={id.value} />
          ))}
        </div>
      </section>

      {product.hasAddons && <Addons productId={product.productId} environment={environment} />}

      {environment === 'Production' && (
        <div className="pt-2">
          <ChartSection
            id="related-apps"
            title={isGame ? 'Popular games on the Store' : 'Popular apps on the Store'}
            chart="top-free"
            media={isGame ? 'games' : 'apps'}
            excludeId={product.productId}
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
    <div className="grid items-start gap-6 animate-fade-in-up lg:grid-cols-[minmax(280px,340px)_minmax(0,1fr)]">
      <form onSubmit={handleSubmit} className="space-y-4 mobile-form lg:sticky lg:top-20">
        <div>
          <label htmlFor="query-id" className="mb-1.5 block text-xs font-medium text-muted-foreground">
            App, link or identifier
          </label>
          <div className="relative">
            <FileQuestion className="absolute left-3 top-1/2 h-4 w-4 -translate-y-1/2 text-muted-foreground" aria-hidden="true" />
            <Input
              id="query-id"
              type="text"
              placeholder={ID_TYPES.find((t) => t.id === selectedType)?.placeholder || 'Enter value...'}
              value={inputId}
              onChange={(e) => onInputChange(e.target.value)}
              className="h-10 pl-9 font-mono text-sm"
              autoComplete="off"
              spellCheck={false}
            />
          </div>
          {detected && (
            <p className="mt-1.5 flex items-center gap-1 text-[11px] text-primary" role="status">
              <Wand2 className="h-3 w-3" aria-hidden="true" />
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

        <Button type="submit" size="lg" className="w-full touch-target no-tap-zoom" disabled={isFetching || !inputId.trim()}>
          {isFetching ? (
            <>
              <Loader2 className="h-4 w-4 animate-spin" />
              Looking up…
            </>
          ) : (
            <>
              <FileQuestion className="h-4 w-4" />
              Look up app
              <ArrowRight className="h-3.5 w-3.5" />
            </>
          )}
        </Button>
      </form>

      <div className="min-w-0 space-y-4">
        {!urlId && (
          <div className="hidden flex-col items-center justify-center rounded-xl border border-dashed border-border/70 bg-card/40 px-6 py-16 text-center lg:flex">
            <FileQuestion className="h-8 w-8 text-muted-foreground/40" aria-hidden="true" />
            <p className="mt-3 text-sm font-medium text-foreground">No app looked up yet</p>
            <p className="mt-1 max-w-sm text-xs text-muted-foreground">
              Paste a Microsoft Store link, Product ID or package family name to see the app’s publisher, requirements,
              permissions and every identifier Microsoft uses for it.
            </p>
          </div>
        )}

        {urlId && isPending && (
          <div className="mobile-tab-content">
            <SkeletonProductDetail />
          </div>
        )}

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
