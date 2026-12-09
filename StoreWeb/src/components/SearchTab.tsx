import { useEffect, useMemo, useRef, useState } from 'react';
import { Link, useSearchParams } from 'react-router-dom';
import { ArrowRight, Download, Loader2, Search, SlidersHorizontal, Star, X } from 'lucide-react';
import { Button } from './ui/button';
import { Input } from './ui/input';
import { FieldSelect } from './FieldSelect';
import { RateLimitTimer } from './RateLimitTimer';
import { SkeletonSearchResults } from './ui/SkeletonSearchResults';
import { EmptyState } from './ui/EmptyStates';
import { useSearch } from '@/hooks/useStoreApi';
import { useDebounce } from '@/hooks/useDebounce';
import { useSession } from '@/contexts/SessionContext';
import { ENVIRONMENTS, PACKAGE_FAMILIES, getApiError, type Environment, type PackageFamily, type SearchResult } from '@/services/api';
import { safeText } from '@/lib/safeUrl';
import { AppIcon } from './AppIcon';
import { findProductId, isWin32ProductId } from '@/lib/storeIds';
import { POPULAR_APPS, clearRecentSearches, forgetSearch, readRecentSearches, rememberSearch } from '@/lib/discover';
import { appPath } from '@/lib/appSeo';
import { ChartSection, ListPanel, ListRow } from './ChartSection';
import { useBrowserState } from '@/lib/hydration';
import { LogoMark } from './Logo';

const isEnvironment = (v: string | null): v is Environment => !!v && ENVIRONMENTS.some((e) => e.id === v);
const isFamily = (v: string | null): v is PackageFamily => !!v && PACKAGE_FAMILIES.some((f) => f.id === v);

const productPath = (id: string) => appPath(id);
const packagesPath = (id: string) => `/packages/${encodeURIComponent(id)}?type=ProductId`;

const Badge = ({ children, title }: { children: React.ReactNode; title?: string }) => (
  <span className="rounded border border-border px-1.5 py-px text-[0.6875rem] leading-4 text-muted-foreground" title={title}>
    {children}
  </span>
);

const ResultCard = ({ product }: { product: SearchResult }) => {
  const title = safeText(product.title, 160) ?? 'Untitled app';
  const developer = safeText(product.developer ?? product.publisher, 80);
  const rating =
    typeof product.averageRating === 'number' && product.averageRating > 0 && product.averageRating <= 5
      ? product.averageRating
      : null;
  const price = safeText(product.displayPrice, 24);
  const isGame = product.productKind?.toLowerCase() === 'game';
  const isInstaller = product.isWin32 || isWin32ProductId(product.productId);

  return (
    <article className="fluent-card lift group relative flex gap-4 p-4">
      <AppIcon src={product.thumbnail} size={60} className="rounded-lg" />

      <div className="flex min-w-0 flex-1 flex-col">
        <h3 className="line-clamp-2 text-[0.9375rem] font-medium leading-snug" title={title}>
          {/* The whole card opens the details page; the links below sit above this one. */}
          <Link to={productPath(product.productId)} className="after:absolute after:inset-0 after:rounded-lg focus-visible:outline-none">
            {title}
          </Link>
        </h3>
        {developer && (
          <p className="mt-0.5 truncate text-[0.8125rem] text-muted-foreground" title={developer}>
            {developer}
          </p>
        )}
        <div className="mt-2 flex flex-wrap items-center gap-x-2.5 gap-y-1 text-xs text-muted-foreground">
          {rating !== null && (
            <span className="flex items-center gap-1">
              <Star className="h-3 w-3 fill-warning text-warning" aria-hidden="true" />
              <span className="text-foreground">{rating.toFixed(1)}</span>
              {product.ratingCount ? <span>({String(product.ratingCount)})</span> : null}
            </span>
          )}
          {price && <span>{price}</span>}
          {isGame && <Badge>Game</Badge>}
          {isInstaller && <Badge title="Distributed as the publisher’s installer (exe/msi), not an MSIX package">Installer</Badge>}
        </div>

        {/* Pinned to the bottom, so neighbouring cards line up whatever their badges. */}
        <div className="relative z-10 mt-auto flex items-center gap-1 pt-3.5">
          <Button asChild variant="ghost" size="sm" className="-ml-2 h-7 px-2 text-muted-foreground hover:text-foreground">
            <Link to={productPath(product.productId)}>Details</Link>
          </Button>
          <Button asChild variant="ghost" size="sm" className="h-7 px-2 text-primary hover:text-primary">
            <Link to={packagesPath(product.productId)} aria-label={`Get packages for ${title}`}>
              <Download aria-hidden="true" />
              Packages
            </Link>
          </Button>
        </div>
      </div>
    </article>
  );
};

// Shown when the Store's live chart cannot be loaded.
const popularDownloads = (
  <ListPanel id="popular-heading" title="Popular downloads">
    {POPULAR_APPS.map((app) => (
      <ListRow
        key={app.id}
        to={packagesPath(app.id)}
        icon={
          <span className="flex h-9 w-9 shrink-0 items-center justify-center rounded-md bg-muted text-muted-foreground">
            <Download className="h-4 w-4" aria-hidden="true" />
          </span>
        }
        name={app.title}
        detail={app.publisher}
      />
    ))}
  </ListPanel>
);

const TOOLS = [
  {
    to: '/packages',
    title: 'Package files',
    text: 'Every MSIX, APPX and dependency Microsoft publishes for an app, with SHA checksums and a PowerShell download script.',
  },
  {
    to: '/query',
    title: 'App details',
    text: 'Publisher, system requirements, declared permissions, screenshots and the winget command for a Store app.',
  },
  {
    to: '/convert',
    title: 'ID converter',
    text: 'Turn a Product ID into a package family name, Windows Update category ID or legacy Store ID, and back.',
  },
];

const fold = (text: string) => text.normalize('NFKD').replace(/[\u0300-\u036f]/g, '').toLowerCase();

/**
 * Whether any result's name or publisher contains a word of the query. The
 * Store answers even gibberish with its nearest titles; those are labelled
 * as closest matches rather than presented as results for the query.
 */
const hasCloseMatch = (results: SearchResult[], query: string) => {
  const words = fold(query)
    .split(/[^\p{L}\p{N}]+/u)
    .filter((w) => w.length >= 2);
  if (words.length === 0) return true;
  return results.some((r) => {
    const text = fold(`${r.title ?? ''} ${r.publisher ?? ''} ${r.developer ?? ''}`);
    return words.some((w) => text.includes(w));
  });
};

const SearchTab = () => {
  const { updateTab } = useSession();
  const [searchParams, setSearchParams] = useSearchParams();
  const urlQuery = searchParams.get('q') ?? '';
  const urlEnv = searchParams.get('environment');
  const urlFamily = searchParams.get('packageFamily');

  // The address is the search: "/" is always the home page (the logo and
  // the Search link lead there), and a shared or bookmarked link reopens
  // its own search, never the last one typed in this tab.
  const urlEnvironment: Environment = isEnvironment(urlEnv) ? urlEnv : 'Production';
  const urlPackageFamily: PackageFamily = isFamily(urlFamily) ? urlFamily : 'Desktop';
  const [query, setQuery] = useState(urlQuery);
  const [selectedEnv, setSelectedEnv] = useState<Environment>(urlEnvironment);
  const [selectedFamily, setSelectedFamily] = useState<PackageFamily>(urlPackageFamily);

  // Follow the address when it changes from outside the search box: the
  // logo, back and forward, or the command palette.
  useEffect(() => {
    setQuery((current) => (current.trim() === urlQuery ? current : urlQuery));
    setSelectedEnv(urlEnvironment);
    setSelectedFamily(urlPackageFamily);
  }, [urlQuery, urlEnvironment, urlPackageFamily]);
  const [showFilters, setShowFilters] = useState(selectedEnv !== 'Production' || selectedFamily !== 'Desktop');
  // Kept in this browser, so the home page's build-time HTML has none.
  const [recent, setRecent] = useBrowserState<string[]>(readRecentSearches, []);
  const inputRef = useRef<HTMLInputElement>(null);

  const debouncedQuery = useDebounce(query.trim(), 400);
  // A pasted Store link or product ID goes straight to that app.
  const linkedId = findProductId(query);
  const searchable = linkedId ? '' : debouncedQuery;

  const { data, isLoading, isFetchingNextPage, hasNextPage, fetchNextPage, error, refetch } = useSearch(
    searchable,
    selectedEnv,
    selectedFamily
  );
  const results = useMemo(() => {
    // Pages can overlap at their edges; show each product once.
    const seen = new Set<string>();
    return (data?.pages ?? []).flatMap((p) => p.results).filter((r) => !seen.has(r.productId) && seen.add(r.productId));
  }, [data]);

  useEffect(() => {
    updateTab('search', { query, selectedEnv, selectedPackageFamily: selectedFamily });
  }, [query, selectedEnv, selectedFamily, updateTab]);

  // What the visitor types or picks goes into the address straight away
  // (replacing the entry, so typing doesn't fill the history). Only these
  // handlers write it: an effect would also fire when the address changed
  // from outside, and put the old search back.
  const update = (next: { query?: string; env?: Environment; family?: PackageFamily }) => {
    const q = next.query ?? query;
    const env = next.env ?? selectedEnv;
    const family = next.family ?? selectedFamily;
    if (next.query !== undefined) setQuery(q);
    if (next.env) setSelectedEnv(env);
    if (next.family) setSelectedFamily(family);
    const params = new URLSearchParams();
    if (q.trim()) params.set('q', q.trim());
    if (env !== 'Production') params.set('environment', env);
    if (family !== 'Desktop') params.set('packageFamily', family);
    setSearchParams(params, { replace: true });
  };
  const setSearchQuery = (value: string) => update({ query: value });

  // Remember searches that found something.
  useEffect(() => {
    if (searchable && results.length > 0) setRecent(rememberSearch(searchable));
  }, [searchable, results.length, setRecent]);

  const apiErr = error ? getApiError(error) : null;

  return (
    <div className="space-y-6">
      <div className="max-w-3xl">
        <div className="flex gap-2">
          <div className="relative flex flex-1 items-center rounded-md border border-input bg-control shadow-card transition-[border-color,box-shadow] focus-within:border-ring focus-within:ring-[3px] focus-within:ring-ring/20">
            <Search className="ml-4 h-[18px] w-[18px] shrink-0 text-muted-foreground" aria-hidden="true" />
            <Input
              ref={inputRef}
              type="search"
              placeholder="Search apps and games, or paste a Store link…"
              value={query}
              onChange={(e) => setSearchQuery(e.target.value)}
              className="h-12 border-0 bg-transparent px-3 text-base shadow-none focus-visible:ring-0 md:text-base [&::-webkit-search-cancel-button]:appearance-none"
              aria-label="Search Windows apps"
              enterKeyHint="search"
              autoComplete="off"
            />
            {isLoading && searchable && <Loader2 className="mr-2 h-4 w-4 shrink-0 animate-spin text-muted-foreground" aria-hidden="true" />}
            {query && (
              <button
                type="button"
                onClick={() => {
                  setSearchQuery('');
                  inputRef.current?.focus();
                }}
                className="mr-2 flex h-8 w-8 shrink-0 items-center justify-center rounded-md text-muted-foreground hover:bg-accent hover:text-foreground"
                aria-label="Clear search"
              >
                <X className="h-4 w-4" aria-hidden="true" />
              </button>
            )}
          </div>
          <Button
            type="button"
            variant="outline"
            className={`h-12 w-12 shrink-0 rounded-md px-0 shadow-card ${showFilters ? 'bg-accent' : ''}`}
            onClick={() => setShowFilters((v) => !v)}
            aria-expanded={showFilters}
            aria-label="Search filters"
            title="Search filters"
          >
            <SlidersHorizontal className="h-4 w-4" aria-hidden="true" />
          </Button>
        </div>

        {!query && (
          <p className="mt-2.5 text-[0.8125rem] text-muted-foreground">
            You can also paste a link like <span className="font-mono text-xs text-foreground">apps.microsoft.com/detail/9N0DX20HK701</span> or a
            Product ID.
          </p>
        )}

        {showFilters && (
          <div className="fluent-card mt-3 grid gap-4 p-4 sm:grid-cols-2">
            <FieldSelect
              id="search-env"
              label="Environment"
              value={selectedEnv}
              options={ENVIRONMENTS.map((e) => ({ id: e.id, label: e.label, description: e.description }))}
              onChange={(env) => update({ env })}
            />
            <FieldSelect
              id="search-family"
              label="Device family"
              value={selectedFamily}
              options={PACKAGE_FAMILIES.map((f) => ({ id: f.id, label: f.label }))}
              onChange={(family) => update({ family })}
            />
          </div>
        )}

        {linkedId && (
          <div className="fluent-card mt-3 flex flex-col gap-3 p-4 sm:flex-row sm:items-center">
            <div className="min-w-0 flex-1">
              <p className="text-sm font-medium">Microsoft Store app detected</p>
              <p className="mt-0.5 font-mono text-xs text-muted-foreground">{linkedId}</p>
            </div>
            <div className="flex gap-2">
              <Button asChild variant="outline" size="sm">
                <Link to={productPath(linkedId)}>Details</Link>
              </Button>
              <Button asChild size="sm">
                <Link to={packagesPath(linkedId)}>
                  Get packages <ArrowRight aria-hidden="true" />
                </Link>
              </Button>
            </div>
          </div>
        )}
      </div>

      {!searchable && !linkedId && (
        <div className="space-y-10 pt-2">
          {recent.length > 0 && (
            <section aria-labelledby="recent-heading">
              <div className="mb-3 flex items-center gap-3">
                <h2 id="recent-heading" className="text-sm font-semibold text-foreground">
                  Recent searches
                </h2>
                <button type="button" onClick={() => setRecent(clearRecentSearches())} className="text-[0.8125rem] text-muted-foreground hover:text-foreground">
                  Clear
                </button>
              </div>
              <ul className="flex flex-wrap gap-2">
                {recent.map((r) => (
                  <li key={r} className="flex items-center rounded-md border border-border bg-control text-[0.8125rem] shadow-card">
                    <button type="button" onClick={() => setSearchQuery(r)} className="py-1 pl-2.5 pr-1 hover:text-primary">
                      {r}
                    </button>
                    <button
                      type="button"
                      onClick={() => setRecent(forgetSearch(r))}
                      className="mr-1 flex h-5 w-5 items-center justify-center rounded text-muted-foreground hover:bg-accent hover:text-foreground"
                      aria-label={`Remove ${r} from recent searches`}
                    >
                      <X className="h-3 w-3" aria-hidden="true" />
                    </button>
                  </li>
                ))}
              </ul>
            </section>
          )}

          <div className="grid gap-6 lg:grid-cols-2">
            <ChartSection id="top-free-heading" title="Top free apps" chart="top-free" media="apps" fallback={popularDownloads} />
            <ChartSection id="trending-games-heading" title="Trending games" chart="trending" media="games" />
          </div>

          <section
            aria-labelledby="windows-app-heading"
            className="fluent-card relative isolate flex flex-col gap-4 overflow-hidden p-5 sm:flex-row sm:items-center sm:gap-5 sm:p-6"
          >
            {/* The accent glow the desktop app's hero has, kept faint. */}
            <span
              aria-hidden="true"
              className="pointer-events-none absolute -right-24 -top-28 -z-10 h-72 w-72 bg-[radial-gradient(closest-side,hsl(var(--primary)/0.14),transparent)]"
            />
            <LogoMark size={44} />
            <div className="min-w-0 flex-1">
              <h2 id="windows-app-heading" className="text-base font-semibold text-foreground">
                DanStore for Windows
              </h2>
              <p className="mt-1 text-sm leading-relaxed text-muted-foreground">
                A desktop app that installs and updates Store apps in one click, without a Microsoft account. Free, for Windows
                10 and 11.
              </p>
            </div>
            <Button asChild className="self-start sm:self-auto">
              <Link to="/windows">
                Get the app <ArrowRight aria-hidden="true" />
              </Link>
            </Button>
          </section>

          <section aria-labelledby="tools-heading">
            <h2 id="tools-heading" className="text-sm font-semibold text-foreground">
              More tools
            </h2>
            <ul className="mt-3 grid gap-4 md:grid-cols-3">
              {TOOLS.map((tool) => (
                <li key={tool.to}>
                  <Link
                    to={tool.to}
                    className="fluent-card lift group flex h-full flex-col p-5 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-ring"
                  >
                    <span className="flex items-center justify-between text-[0.9375rem] font-medium text-foreground">
                      {tool.title}
                      <ArrowRight className="h-4 w-4 text-muted-foreground transition-transform group-hover:translate-x-0.5 group-hover:text-foreground" aria-hidden="true" />
                    </span>
                    <span className="mt-1.5 text-sm leading-relaxed text-muted-foreground">{tool.text}</span>
                  </Link>
                </li>
              ))}
            </ul>
          </section>
        </div>
      )}

      {searchable && (
        <div>
          {isLoading && <SkeletonSearchResults count={9} />}

          {apiErr && (
            <EmptyState
              type={apiErr.status === 429 ? 'rateLimit' : 'error'}
              retryAfter={apiErr.status === 429 ? apiErr.retryAfter : undefined}
              description={
                apiErr.status === 429 ? (
                  <span className="mt-1 block opacity-80">
                    <RateLimitTimer initialSeconds={apiErr.retryAfter ?? 60} label="Please wait" />
                  </span>
                ) : (
                  apiErr.message || apiErr.error || 'An unknown error occurred. Please check your connection.'
                )
              }
              onRetry={() => refetch()}
              retryText="Try again"
            />
          )}

          {!isLoading && !apiErr && results.length > 0 && (
            <>
              <p className="mb-4 text-[0.8125rem] text-muted-foreground" aria-live="polite">
                {!hasCloseMatch(results, searchable)
                  ? `Nothing matches “${searchable}”. Closest matches:`
                  : hasNextPage
                    ? `Showing the first ${results.length} results for “${searchable}”`
                    : `${results.length} ${results.length === 1 ? 'result' : 'results'} for “${searchable}”`}
              </p>
              <div className="grid grid-cols-1 gap-4 md:grid-cols-2 xl:grid-cols-3">
                {results.map((product) => (
                  <ResultCard key={product.productId} product={product} />
                ))}
              </div>
              {hasNextPage && (
                <div className="mt-8 flex justify-center">
                  <Button variant="outline" onClick={() => fetchNextPage()} disabled={isFetchingNextPage} className="min-w-[160px]">
                    {isFetchingNextPage ? <Loader2 className="h-4 w-4 animate-spin" aria-hidden="true" /> : null}
                    Load more
                  </Button>
                </div>
              )}
            </>
          )}

          {!isLoading && !apiErr && data && results.length === 0 && (
            <EmptyState
              type="search"
              description={`No results found for “${searchable}”. Try another name, or paste the app’s Store link.`}
              actionText="Clear search"
              onAction={() => setSearchQuery('')}
            />
          )}
        </div>
      )}
    </div>
  );
};

export default SearchTab;
