import { useEffect, useMemo, useRef, useState } from 'react';
import { Link, useSearchParams } from 'react-router-dom';
import { ArrowRight, Clock, Gamepad2, Loader2, Package, Search, SlidersHorizontal, Star, X, Zap } from 'lucide-react';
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
import { ChartSection } from './ChartSection';

const isEnvironment = (v: string | null): v is Environment => !!v && ENVIRONMENTS.some((e) => e.id === v);
const isFamily = (v: string | null): v is PackageFamily => !!v && PACKAGE_FAMILIES.some((f) => f.id === v);

const productPath = (id: string) => appPath(id);
const packagesPath = (id: string) => `/packages/${encodeURIComponent(id)}?type=ProductId`;

const ResultCard = ({ product }: { product: SearchResult }) => {
  const title = safeText(product.title, 160) ?? 'Untitled app';
  const developer = safeText(product.developer ?? product.publisher, 80);
  const rating =
    typeof product.averageRating === 'number' && product.averageRating > 0 && product.averageRating <= 5
      ? product.averageRating
      : null;
  const price = safeText(product.displayPrice, 24);
  const isGame = product.productKind?.toLowerCase() === 'game';

  return (
    <article className="group relative flex gap-3 rounded-xl border border-border bg-card p-3 transition-all duration-200 hover:border-primary/50 hover:shadow-md">
      <AppIcon src={product.thumbnail} size={72} className="rounded-lg" />

      <div className="flex min-w-0 flex-1 flex-col">
        <h3 className="line-clamp-2 text-sm font-semibold leading-snug" title={title}>
          {/* The whole card opens the details page; the buttons below sit above this link. */}
          <Link to={productPath(product.productId)} className="after:absolute after:inset-0 after:rounded-xl focus-visible:outline-none">
            {title}
          </Link>
        </h3>
        <div className="mt-0.5 flex min-w-0 flex-wrap items-center gap-x-2 gap-y-0.5 text-[11px] text-muted-foreground">
          {developer && <span className="truncate" title={developer}>{developer}</span>}
          {rating !== null && (
            <span className="flex shrink-0 items-center gap-0.5">
              <Star className="h-3 w-3 fill-warning text-warning" aria-hidden="true" />
              {rating.toFixed(1)}
              {product.ratingCount ? <span className="opacity-70">({String(product.ratingCount)})</span> : null}
            </span>
          )}
        </div>
        <div className="mt-1 flex flex-wrap gap-1">
          {price && <span className="rounded bg-muted px-1.5 py-px text-[10px] font-medium text-muted-foreground">{price}</span>}
          {isGame && (
            <span className="flex items-center gap-1 rounded bg-accent/15 px-1.5 py-px text-[10px] font-medium text-accent">
              <Gamepad2 className="h-3 w-3" aria-hidden="true" /> Game
            </span>
          )}
          {(product.isWin32 || isWin32ProductId(product.productId)) && (
            <span className="rounded bg-warning/15 px-1.5 py-px text-[10px] font-medium text-warning" title="Distributed as the publisher’s installer (exe/msi), not an MSIX package">
              Installer
            </span>
          )}
        </div>

        <div className="relative z-10 mt-auto flex gap-2 pt-2">
          <Button asChild variant="ghost" className="h-8 flex-1 border border-input bg-background text-xs hover:bg-accent">
            <Link to={productPath(product.productId)}>Details</Link>
          </Button>
          <Button asChild variant="ghost" className="h-8 flex-1 bg-primary/10 text-xs text-primary hover:bg-primary/20 hover:text-primary">
            <Link to={packagesPath(product.productId)} aria-label={`Get packages for ${title}`}>
              Get
            </Link>
          </Button>
        </div>
      </div>
    </article>
  );
};

// Shown when the Store's live chart cannot be loaded.
const popularDownloads = (
  <section aria-labelledby="popular-heading">
    <h2 id="popular-heading" className="mb-2 text-xs font-semibold uppercase tracking-wide text-muted-foreground">
      Popular downloads
    </h2>
    <ul className="grid grid-cols-1 gap-2 sm:grid-cols-2 lg:grid-cols-3 xl:grid-cols-4">
      {POPULAR_APPS.map((app) => (
        <li key={app.id}>
          <Link
            to={packagesPath(app.id)}
            className="flex items-center gap-3 rounded-xl border border-border bg-card px-3 py-2.5 transition-colors hover:border-primary/50 hover:bg-muted/30"
          >
            <span className="flex h-8 w-8 shrink-0 items-center justify-center rounded-lg bg-primary/10 text-primary">
              <Package className="h-4 w-4" aria-hidden="true" />
            </span>
            <span className="min-w-0">
              <span className="block truncate text-sm font-medium">{app.title}</span>
              <span className="block truncate text-[11px] text-muted-foreground">{app.publisher}</span>
            </span>
          </Link>
        </li>
      ))}
    </ul>
  </section>
);

const SearchTab = () => {
  const { session, updateTab } = useSession();
  const [searchParams, setSearchParams] = useSearchParams();
  const urlQuery = searchParams.get('q') ?? '';
  const urlEnv = searchParams.get('environment');
  const urlFamily = searchParams.get('packageFamily');

  const [query, setQuery] = useState(urlQuery || session.search.query);
  const [selectedEnv, setSelectedEnv] = useState<Environment>(
    isEnvironment(urlEnv) ? urlEnv : isEnvironment(session.search.selectedEnv) ? session.search.selectedEnv : 'Production'
  );
  const [selectedFamily, setSelectedFamily] = useState<PackageFamily>(
    isFamily(urlFamily) ? urlFamily : isFamily(session.search.selectedPackageFamily) ? session.search.selectedPackageFamily : 'Desktop'
  );
  const [showFilters, setShowFilters] = useState(selectedEnv !== 'Production' || selectedFamily !== 'Desktop');
  const [recent, setRecent] = useState<string[]>(() => readRecentSearches());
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

  useEffect(() => {
    const next = new URLSearchParams();
    if (query.trim()) next.set('q', query.trim());
    if (selectedEnv !== 'Production') next.set('environment', selectedEnv);
    if (selectedFamily !== 'Desktop') next.set('packageFamily', selectedFamily);
    setSearchParams(next, { replace: true });
  }, [query, selectedEnv, selectedFamily, setSearchParams]);

  // Remember searches that found something.
  useEffect(() => {
    if (searchable && results.length > 0) setRecent(rememberSearch(searchable));
  }, [searchable, results.length]);

  const apiErr = error ? getApiError(error) : null;

  return (
    <div className="space-y-4 animate-fade-in-up">
      <div className="flex gap-2">
        <div className="relative flex flex-1 items-center rounded-xl border border-border bg-card shadow-sm transition-all focus-within:border-primary/60 focus-within:ring-2 focus-within:ring-primary/20">
          <Search className="ml-3.5 h-4 w-4 shrink-0 text-muted-foreground" aria-hidden="true" />
          <Input
            ref={inputRef}
            type="search"
            placeholder="Search apps and games, or paste a Store link…"
            value={query}
            onChange={(e) => setQuery(e.target.value)}
            className="h-11 border-0 bg-transparent text-base shadow-none focus-visible:ring-0"
            aria-label="Search Windows apps"
            enterKeyHint="search"
            autoComplete="off"
          />
          {isLoading && searchable && <Loader2 className="mr-2 h-4 w-4 shrink-0 animate-spin text-primary" aria-hidden="true" />}
          {query && (
            <button
              type="button"
              onClick={() => {
                setQuery('');
                inputRef.current?.focus();
              }}
              className="mr-1.5 flex h-8 w-8 shrink-0 items-center justify-center rounded-md text-muted-foreground hover:bg-muted hover:text-foreground"
              aria-label="Clear search"
            >
              <X className="h-4 w-4" aria-hidden="true" />
            </button>
          )}
        </div>
        <Button
          type="button"
          variant="outline"
          className="h-11 w-11 shrink-0 rounded-xl border px-0"
          onClick={() => setShowFilters((v) => !v)}
          aria-expanded={showFilters}
          aria-label="Search filters"
          title="Search filters"
        >
          <SlidersHorizontal className="h-4 w-4" aria-hidden="true" />
        </Button>
      </div>

      {showFilters && (
        <div className="grid gap-3 rounded-xl border border-border bg-card/50 p-3 sm:grid-cols-2 lg:max-w-xl">
          <FieldSelect
            id="search-env"
            label="Environment"
            value={selectedEnv}
            options={ENVIRONMENTS.map((e) => ({ id: e.id, label: e.label, description: e.description }))}
            onChange={setSelectedEnv}
          />
          <FieldSelect
            id="search-family"
            label="Device family"
            value={selectedFamily}
            options={PACKAGE_FAMILIES.map((f) => ({ id: f.id, label: f.label }))}
            onChange={setSelectedFamily}
          />
        </div>
      )}

      {linkedId && (
        <div className="flex flex-col gap-3 rounded-xl border border-primary/30 bg-primary/[0.06] p-4 sm:flex-row sm:items-center">
          <div className="flex min-w-0 flex-1 items-center gap-3">
            <span className="flex h-9 w-9 shrink-0 items-center justify-center rounded-lg bg-primary/15 text-primary">
              <Zap className="h-4 w-4" aria-hidden="true" />
            </span>
            <div className="min-w-0">
              <p className="text-sm font-semibold">Microsoft Store app detected</p>
              <p className="font-mono text-xs text-muted-foreground">{linkedId}</p>
            </div>
          </div>
          <div className="flex gap-2">
            <Button asChild variant="outline" size="sm" className="h-9">
              <Link to={productPath(linkedId)}>Details</Link>
            </Button>
            <Button asChild size="sm" className="h-9">
              <Link to={packagesPath(linkedId)}>
                Get packages <ArrowRight className="h-3.5 w-3.5" aria-hidden="true" />
              </Link>
            </Button>
          </div>
        </div>
      )}

      {!searchable && !linkedId && (
        <div className="space-y-6 pt-2">
          {recent.length > 0 && (
            <section aria-labelledby="recent-heading">
              <div className="mb-2 flex items-center justify-between">
                <h2 id="recent-heading" className="flex items-center gap-1.5 text-xs font-semibold uppercase tracking-wide text-muted-foreground">
                  <Clock className="h-3.5 w-3.5" aria-hidden="true" /> Recent searches
                </h2>
                <button type="button" onClick={() => setRecent(clearRecentSearches())} className="text-[11px] text-muted-foreground hover:text-foreground hover:underline">
                  Clear
                </button>
              </div>
              <ul className="flex flex-wrap gap-2">
                {recent.map((r) => (
                  <li key={r} className="flex items-center rounded-full border border-border bg-card text-xs">
                    <button type="button" onClick={() => setQuery(r)} className="py-1.5 pl-3 pr-1.5 hover:text-primary">
                      {r}
                    </button>
                    <button
                      type="button"
                      onClick={() => setRecent(forgetSearch(r))}
                      className="mr-1 flex h-5 w-5 items-center justify-center rounded-full text-muted-foreground hover:bg-muted hover:text-foreground"
                      aria-label={`Remove ${r} from recent searches`}
                    >
                      <X className="h-3 w-3" aria-hidden="true" />
                    </button>
                  </li>
                ))}
              </ul>
            </section>
          )}

          <ChartSection id="top-free-heading" title="Top free apps" chart="top-free" media="apps" fallback={popularDownloads} />
          <ChartSection id="trending-games-heading" title="Trending games" chart="trending" media="games" limit={8} />
        </div>
      )}

      {searchable && (
        <div className="mobile-tab-content mt-2">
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
              <p className="mb-3 text-xs text-muted-foreground" aria-live="polite">
                {results.length} {results.length === 1 ? 'result' : 'results'} for “{searchable}”
              </p>
              <div className="grid grid-cols-1 gap-3 sm:grid-cols-2 xl:grid-cols-3">
                {results.map((product) => (
                  <ResultCard key={product.productId} product={product} />
                ))}
              </div>
              {hasNextPage && (
                <div className="mt-5 flex justify-center">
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
              onAction={() => setQuery('')}
            />
          )}
        </div>
      )}
    </div>
  );
};

export default SearchTab;
