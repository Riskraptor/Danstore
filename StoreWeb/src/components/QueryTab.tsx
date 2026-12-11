import { useEffect, useRef, useState, type CSSProperties } from 'react';
import { Link, useNavigate, useSearchParams } from 'react-router-dom';
import { ChevronDown, ChevronUp, ExternalLink, Flag, Link as LinkIcon, Loader2, Server, Share2, Star } from 'lucide-react';
import { Button } from './ui/button';
import { Input } from './ui/input';
import { FieldSelect } from './FieldSelect';
import { AdvancedFields } from './AdvancedFields';
import { AppIcon } from './AppIcon';
import { CopyButton } from './CopyButton';
import { RateLimitTimer } from './RateLimitTimer';
import { NotFoundHelp } from './NotFoundHelp';
import { SkeletonProductDetail } from './ui/SkeletonSearchResults';
import { EmptyState } from './ui/EmptyStates';
import { SEO } from './SEO';
import { InstallOptions } from './InstallOptions';
import { ToolExamples } from './ToolExamples';
import { MoreOptionsMenu } from './MoreOptionsMenu';
import { fieldLabelClass, toolFormClass, toolGridClass } from '@/lib/toolStyles';
import { ChartSection } from './ChartSection';
import { ScreenshotGallery, type GalleryTrailer, type Shot } from './ScreenshotGallery';
import { useAddons, useProductDetails } from '@/hooks/useStoreApi';
import { useSession } from '@/contexts/SessionContext';
import { cn, writeClipboard } from '@/lib/utils';
import { absoluteUrl } from '@/lib/site';
import { appDescription, appImage, appJsonLd, appPath, appTitle, storePageUrl } from '@/lib/appSeo';
import { appFacts, danstoreLink, feedbackPath, type AppFacts } from '@/lib/appFacts';
import { heroStyle } from '@/lib/heroColor';
import { detectIdType } from '@/lib/storeIds';
import { mediaHeading } from '@/lib/trailers.js';
import { safeImageUrl, safeLinkUrl, safeMultilineText } from '@/lib/safeUrl';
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

// The app page's section headings, as the Store sets them. The server-rendered
// copy (api/_appPage.js) uses the same classes and words.
const SECTION_TITLE = 'text-subtitle text-foreground';

const Description = ({ text }: { text?: string | null }) => {
  const [expanded, setExpanded] = useState(false);
  const clean = safeMultilineText(text, 6000);
  if (!clean) return null;
  const long = clean.length > 400;
  return (
    <section aria-labelledby="description-heading" className="fluent-card p-5 sm:p-6">
      <h2 id="description-heading" className={SECTION_TITLE}>
        Description
      </h2>
      <p className={cn('mt-3 whitespace-pre-line text-body leading-relaxed text-foreground', !expanded && long && 'line-clamp-6')}>{clean}</p>
      {long && (
        <button
          type="button"
          onClick={() => setExpanded((v) => !v)}
          className="mt-2 flex items-center gap-1 text-[0.8125rem] font-medium text-primary-text hover:underline"
          aria-expanded={expanded}
        >
          {expanded ? (
            <>
              Show less <ChevronUp className="h-3.5 w-3.5" aria-hidden="true" />
            </>
          ) : (
            <>
              Show more <ChevronDown className="h-3.5 w-3.5" aria-hidden="true" />
            </>
          )}
        </button>
      )}
    </section>
  );
};

const Addons = ({ productId, environment }: { productId: string; environment: Environment }) => {
  const [open, setOpen] = useState(false);
  const { data, isLoading, error } = useAddons(productId, open, environment);
  return (
    <section aria-labelledby="addons-heading" className="fluent-card p-5 sm:p-6">
      <div className="flex flex-wrap items-center justify-between gap-3">
        <h2 id="addons-heading" className={SECTION_TITLE}>
          {data ? `Add-ons and DLC (${data.totalAddons})` : 'Add-ons and DLC'}
        </h2>
        {!open && (
          <Button size="sm" variant="outline" onClick={() => setOpen(true)}>
            Show add-ons
          </Button>
        )}
      </div>
      <div className="mt-3">
        {!open && <p className="text-sm text-muted-foreground">Extra content sold or offered for this title.</p>}
        {open && isLoading && <Loader2 className="h-4 w-4 animate-spin text-muted-foreground" aria-label="Loading add-ons" />}
        {open && error && <p className="text-sm text-muted-foreground">We couldn’t load the add-ons. Try again in a moment.</p>}
        {data && data.addons.length === 0 && <p className="text-sm text-muted-foreground">No add-ons are listed in this market.</p>}
        {data && data.addons.length > 0 && (
          <ul className="divide-y divide-border overflow-hidden rounded-md border border-border">
            {data.addons.map((addon) => (
              <li key={addon.productId} className="flex items-center justify-between gap-3 px-3.5 py-2.5">
                <div className="min-w-0">
                  <p className="truncate text-sm">{appFacts(addon).name}</p>
                  <p className="font-mono text-xs text-muted-foreground">{addon.productId}</p>
                </div>
                <Link to={appPath(addon.productId)} className="shrink-0 text-[0.8125rem] text-primary-text hover:underline">
                  Details
                </Link>
              </li>
            ))}
          </ul>
        )}
      </div>
    </section>
  );
};

interface AppHeroProps {
  product: Product;
  facts: AppFacts;
  environment: Environment;
  /** On the app's own page the title is the page's <h1>, and on wide screens the hero is a column of its own. */
  isAppPage: boolean;
}

/**
 * The top of the app page, as in the Microsoft Store: icon, name, publisher
 * and rating, then Open in DanStore, Get packages, Share and the "…" menu.
 * Tinted with the app's own colour when the listing has a real one; the
 * text and buttons then take colours that read on it (lib/heroColor.js).
 */
const AppHero = ({ product, facts, environment, isAppPage }: AppHeroProps) => {
  const Heading = isAppPage ? 'h1' : 'h2';
  const tint = heroStyle(product);
  // On a tint the link colour is pulled towards the text colour to read (on some, all the
  // way): an underline keeps links looking like links.
  const linkClass = cn('text-primary-text hover:underline', tint && 'underline underline-offset-2');
  const [note, setNote] = useState<string | null>(null);
  const noteTimer = useRef<number>();
  useEffect(() => () => window.clearTimeout(noteTimer.current), []);

  const pageUrl = absoluteUrl(appPath(product.productId));
  const packagesHref = `/packages/${encodeURIComponent(product.productId)}?type=ProductId${environment !== 'Production' ? `&environment=${environment}` : ''}`;

  const say = (text: string) => {
    setNote(text);
    window.clearTimeout(noteTimer.current);
    noteTimer.current = window.setTimeout(() => setNote(null), 4000);
  };

  const copyLink = async () => say((await writeClipboard(pageUrl)) ? 'Link copied' : 'Couldn’t copy the link');

  const share = async () => {
    if (typeof navigator.share === 'function') {
      try {
        await navigator.share({ title: facts.name, text: `${facts.name} on DanStore`, url: pageUrl });
        return;
      } catch (err) {
        // Closed without sharing: nothing to say. Anything else: copy instead.
        if ((err as Error)?.name === 'AbortError') return;
      }
    }
    await copyLink();
  };

  return (
    <section
      data-testid="app-hero"
      aria-labelledby="app-name"
      className={cn(
        'animate-fade-in rounded-lg border border-border p-5 sm:p-6',
        isAppPage && 'lg:sticky lg:top-20',
        tint ? 'text-foreground' : 'bg-card text-card-foreground',
      )}
      style={tint ? ({ backgroundColor: tint.backgroundColor, ...tint.vars } as CSSProperties) : undefined}
    >
      <div className={cn('flex items-start gap-4 sm:gap-5', isAppPage && 'lg:flex-col lg:gap-4')}>
        <AppIcon src={product.logoImage ?? product.posterImage} size={88} />
        <div className="min-w-0 flex-1">
          <Heading id="app-name" className="break-words text-title text-foreground">
            {facts.name}
          </Heading>
          {facts.publisher && (
            <Link
              data-testid="app-publisher"
              to={`/?q=${encodeURIComponent(facts.publisher)}`}
              className={cn('mt-1 inline-block text-sm', linkClass)}
            >
              {facts.publisher}
            </Link>
          )}
          {facts.rating && (
            <p data-testid="app-rating" className="mt-2 flex flex-wrap items-center gap-x-1.5 text-sm text-foreground">
              <Star className="h-4 w-4 shrink-0 fill-warning text-warning" aria-hidden="true" />
              <span className="sr-only">Rated</span>
              <span className="font-semibold">{facts.rating.value}</span>
              <span className="sr-only">out of 5</span>
              {facts.rating.count && <span className="text-muted-foreground">{facts.rating.count}</span>}
            </p>
          )}
          {facts.details.length > 0 && <p className="mt-1 text-sm text-muted-foreground">{facts.details.join(' · ')}</p>}
        </div>
      </div>

      <div data-testid="app-actions" className="mt-5 flex flex-wrap gap-2">
        <Button asChild size="lg" className={cn('basis-full sm:basis-auto', isAppPage && 'lg:basis-full')}>
          <a href={danstoreLink(product.productId)}>Open in DanStore</a>
        </Button>
        <Button asChild variant="outline" size="lg" className={cn('flex-1 sm:flex-none', isAppPage && 'lg:flex-1')}>
          <Link to={packagesHref}>Get packages</Link>
        </Button>
        <Button type="button" variant="outline" size="lg" onClick={share}>
          <Share2 aria-hidden="true" />
          Share
        </Button>
        <MoreOptionsMenu
          items={[
            { label: 'Microsoft Store', href: storePageUrl(product.productId), external: true, icon: <ExternalLink /> },
            { label: 'Copy link', onSelect: copyLink, icon: <LinkIcon /> },
            { label: 'Report this app', href: feedbackPath(product), icon: <Flag /> },
          ]}
        />
      </div>
      {/* Always present, so screen readers announce what appears in it. */}
      <p role="status" className="text-[0.8125rem] text-foreground">
        {note && <span className="mt-2 block">{note}</span>}
      </p>
      <p className="mt-4 text-xs text-muted-foreground">
        Don’t have DanStore yet?{' '}
        <Link to="/windows" className={linkClass}>
          Get it for Windows
        </Link>
      </p>
    </section>
  );
};

const InfoTerm = ({ children }: { children: React.ReactNode }) => <dt className="text-sm font-semibold text-foreground">{children}</dt>;

/** "Additional information", in the Store's grid: only what the listing gives, then Report this app. */
const AdditionalInfo = ({ product, facts }: { product: Product; facts: AppFacts }) => {
  const links = facts.links.map((link) => ({ ...link, href: safeLinkUrl(link.url) })).filter((link) => link.href);
  return (
    <section aria-labelledby="additional-info-heading" className="fluent-card p-5 sm:p-6">
      <h2 id="additional-info-heading" className={SECTION_TITLE}>
        Additional information
      </h2>
      <dl className="mt-4 grid grid-cols-2 gap-x-4 gap-y-5 sm:gap-x-6 xl:grid-cols-3">
        {facts.info.map(({ label, value }) => (
          <div key={label}>
            <InfoTerm>{label}</InfoTerm>
            <dd className="mt-1 break-words text-sm text-muted-foreground">{value}</dd>
          </div>
        ))}
        {links.length > 0 && (
          <div>
            <InfoTerm>Publisher info</InfoTerm>
            <dd className="mt-1 text-sm">
              <ul className="space-y-1">
                {links.map(({ label, href }) => (
                  <li key={label}>
                    <a href={href!} target="_blank" rel="noopener noreferrer nofollow" className="text-primary-text hover:underline">
                      {label}
                    </a>
                  </li>
                ))}
              </ul>
            </dd>
          </div>
        )}
        {facts.permissions.length > 0 && (
          <div>
            <InfoTerm>This app can</InfoTerm>
            <dd className="mt-1 text-sm text-muted-foreground">
              <ul className="space-y-1">
                {facts.permissions.map((p) => (
                  <li key={p}>{p}</li>
                ))}
              </ul>
            </dd>
          </div>
        )}
        <div>
          <InfoTerm>Product ID</InfoTerm>
          <dd className="mt-1 flex items-center gap-1">
            <span data-testid="product-id" className="select-all font-mono text-sm text-foreground">
              {facts.id}
            </span>
            <CopyButton value={facts.id} label="Copy Product ID" />
          </dd>
        </div>
      </dl>
      {/* Most people only need the Product ID, above; the rest wait here, closed. */}
      {facts.identifiers.length > 0 && (
        <details className="group mt-6 border-t border-border pt-5">
          <summary className="flex cursor-pointer list-none items-center gap-2 rounded-sm text-sm font-semibold text-foreground focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-ring [&::-webkit-details-marker]:hidden">
            Technical details
            <ChevronDown className="h-4 w-4 text-muted-foreground transition-transform group-open:rotate-180" aria-hidden="true" />
          </summary>
          <div className="mt-3 grid gap-4 md:grid-cols-2">
            {facts.identifiers.map(({ label, value }) => (
              <div key={`${label}-${value}`} className="flex min-w-0 items-start justify-between gap-2">
                <div className="min-w-0">
                  <p className="text-xs text-muted-foreground">{label}</p>
                  <p className="mt-0.5 break-all font-mono text-[0.8125rem] text-foreground">{value}</p>
                </div>
                <CopyButton value={value} label={`Copy ${label}`} />
              </div>
            ))}
          </div>
        </details>
      )}
      <Link to={feedbackPath(product)} className="mt-6 inline-flex items-center gap-2 text-sm text-primary-text hover:underline">
        <Flag className="h-4 w-4" aria-hidden="true" />
        Report this app
      </Link>
    </section>
  );
};

interface ProductViewProps {
  product: Product;
  environment: Environment;
  /** On the app's own page (/product/:id) the title is the page's <h1>. */
  isAppPage: boolean;
}

/**
 * An app, laid out like its Microsoft Store page: the hero on the left (on
 * top on narrow screens), then screenshots, description, winget, additional
 * information, add-ons and related apps. The details tool (/query) shows
 * the same in one column beside its form.
 */
const ProductView = ({ product, environment, isAppPage }: ProductViewProps) => {
  const facts = appFacts(product);
  const screenshots: Shot[] = (product.images ?? [])
    .filter((i) => i.purpose?.toLowerCase() === 'screenshot' && !!safeImageUrl(i.url))
    .map((i) => ({ src: i.url, width: i.width, height: i.height }));
  // Kept in the backend's order, unfiltered: trailer n here is /watch/{id}/{n} and the Windows app's trailer n.
  const trailers: GalleryTrailer[] = (product.trailers ?? []).map((t) => ({
    image: t.image,
    hls: t.hls,
    width: t.width ?? undefined,
    height: t.height ?? undefined,
  }));
  const isGame = product.productKind?.toLowerCase() === 'game';

  return (
    <div className={cn('grid items-start gap-6', isAppPage && 'lg:grid-cols-[minmax(300px,340px)_minmax(0,1fr)] lg:gap-8')}>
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
      <AppHero product={product} facts={facts} environment={environment} isAppPage={isAppPage} />

      <div className="min-w-0 space-y-6">
        {(screenshots.length > 0 || trailers.length > 0) && (
          <section aria-labelledby="screenshots-heading">
            <h2 id="screenshots-heading" className={SECTION_TITLE}>
              {mediaHeading(trailers.length, screenshots.length)}
            </h2>
            <div className="mt-3">
              <ScreenshotGallery shots={screenshots} trailers={trailers} title={facts.name} />
            </div>
          </section>
        )}

        <Description text={product.description ?? product.shortDescription} />

        <InstallOptions productId={product.productId} headingClassName={SECTION_TITLE} className="sm:p-6" />

        <AdditionalInfo product={product} facts={facts} />

        {product.hasAddons && <Addons productId={product.productId} environment={environment} />}

        {environment === 'Production' && (
          // Loaded only when the visitor scrolls down to it.
          <ChartSection
            id="related-apps"
            title={isGame ? 'Popular games on the Store' : 'Popular apps on the Store'}
            chart="top-free"
            media={isGame ? 'games' : 'apps'}
            excludeId={product.productId}
            limit={8}
            columns={2}
            whenVisible
          />
        )}
      </div>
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
  const isAppPage = !!initialProductId;

  const results = (
    <>
      {urlId && isPending && <SkeletonProductDetail wide={isAppPage} />}

      {apiErr && !data && (
        <EmptyState
          type={apiErr.status === 429 ? 'rateLimit' : apiErr.status === 404 ? 'query' : 'error'}
          retryAfter={apiErr.status === 429 ? apiErr.retryAfter : undefined}
          description={
            apiErr.status === 429 ? (
              <span className="mt-2 block text-xs text-muted-foreground">
                <RateLimitTimer initialSeconds={apiErr.retryAfter || 60} label="You can search again in" />
              </span>
            ) : apiErr.status === 404 ? (
              <NotFoundHelp id={urlId} typeLabel={ID_TYPES.find((t) => t.id === requestType)?.label} />
            ) : (
              // Never the error's own text: it can be raw (an exception, "status code 400").
              'We couldn’t load this app. Check your connection and try again.'
            )
          }
          onRetry={apiErr.status === 404 ? undefined : () => refetch()}
          retryText="Try again"
        />
      )}

      {data?.found && <ProductView product={data} environment={requestEnv} isAppPage={isAppPage} />}
    </>
  );

  // An app's own page is the app, as in the Store: no lookup form beside it.
  if (isAppPage) return <div className="min-w-0">{results}</div>;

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

        <AdvancedFields
          id="query-advanced"
          forceOpen={selectedEnv !== 'Production' || !['ProductId', 'url', 'PackageFamilyName'].includes(selectedType)}
          summary={`${ID_TYPES.find((t) => t.id === selectedType)?.label ?? selectedType} · ${selectedEnv}`}
        >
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
        </AdvancedFields>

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
        {results}
      </div>
    </div>
  );
};

export default QueryTab;
