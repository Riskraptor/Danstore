import { Fragment, useState, useRef, useEffect } from 'react';
import { Package, Loader2, Download, Copy, Check, FileArchive, HardDrive, ChevronDown, Link, Server } from 'lucide-react';
import { SkeletonPackage } from './ui/SkeletonPackage';
import { SkeletonPackageTable } from './ui/SkeletonSearchResults';
import { Button } from './ui/button';
import { Input } from './ui/input';
import { toast } from 'sonner';
import { useSearchParams } from 'react-router-dom';
import { usePackagesMutation } from '@/hooks/useStoreApi';
import { ID_TYPES, ENVIRONMENTS, getApiError, type IdType, type Environment, type Package as PackageType } from '@/services/api';
import { useSession } from '@/contexts/SessionContext';
import { RateLimitTimer } from './RateLimitTimer';
import { EmptyState, FullPageLoading } from './ui/EmptyStates';
import { safeDownloadUrl, safeText, urlHost } from '@/lib/safeUrl';


interface PackagesTabProps {
  initialProductId?: string;
}

/**
 * Renders one real backend field; renders nothing when the field is absent.
 * Values are passed through safeText, so control characters and bidi overrides
 * (which can disguise a file name) never reach the DOM, and one oversized
 * field cannot take over the row.
 */
const DetailField = ({
  label,
  value,
  mono,
  hint,
}: {
  label: string;
  value?: string | null;
  mono?: boolean;
  hint?: string;
}) => {
  const text = safeText(value);
  if (!text) return null;
  return (
    <div className="min-w-0">
      <dt className="text-[10px] font-medium uppercase tracking-wider text-muted-foreground">
        {label}
      </dt>
      <dd className={`mt-0.5 text-xs break-all text-foreground ${mono ? 'font-mono' : ''}`}>
        {text}
      </dd>
      {hint && <p className="mt-0.5 text-[10px] leading-snug text-muted-foreground">{hint}</p>}
    </div>
  );
};

const PackagesTab = ({ initialProductId }: PackagesTabProps) => {
  const { session, updateTab } = useSession();
  const [searchParams, setSearchParams] = useSearchParams();
  const urlId = searchParams.get('id') ?? '';
  const urlType = searchParams.get('type');
  const urlEnv = searchParams.get('environment');
  const initialType = (urlType && ID_TYPES.some((type) => type.id === urlType))
    ? urlType as IdType
    : (session.packages.selectedType as IdType || 'ProductId');
  const initialEnv = (urlEnv && ENVIRONMENTS.some((env) => env.id === urlEnv))
    ? urlEnv as Environment
    : (session.packages.selectedEnv as Environment || 'Production');

  const [inputId, setInputId] = useState(initialProductId || urlId || session.packages.inputId);
  const [selectedType, setSelectedType] = useState<IdType>(initialType);
  const [selectedEnv, setSelectedEnv] = useState<Environment>(initialEnv);
  const [showTypeDropdown, setShowTypeDropdown] = useState(false);
  const [showEnvDropdown, setShowEnvDropdown] = useState(false);
  const [copiedUrl, setCopiedUrl] = useState<string | null>(null);
  // Only one details row is open at a time, so the table stays readable.
  // Keyed by row position rather than by any package field: packages can share
  // a name (architecture variants) and can even share a download URL, and any
  // colliding key expands several rows at once.
  const [expandedRow, setExpandedRow] = useState<number | null>(null);
  const [filterText, setFilterText] = useState(session.packages.filterText);

  // NEW: Filter Type State
  const [selectedTypeFilter, setSelectedTypeFilter] = useState(session.packages.selectedTypeFilter);
  const [showTypeFilterDropdown, setShowTypeFilterDropdown] = useState(false);

  // ADVANCED FILTERS
  const [archFilter, setArchFilter] = useState<string>('All');
  const [sortBy, setSortBy] = useState<'name' | 'size' | 'type'>('name');

  // Save to session when state changes
  useEffect(() => {
    updateTab('packages', { inputId, selectedType, selectedEnv, filterText, selectedTypeFilter });
  }, [inputId, selectedType, selectedEnv, filterText, selectedTypeFilter]);

  const typeFilterRef = useRef<HTMLDivElement>(null);

  const typeRef = useRef<HTMLDivElement>(null);
  const envRef = useRef<HTMLDivElement>(null);

  // Close dropdowns on outside click
  useEffect(() => {
    const handleClickOutside = (e: MouseEvent) => {
      if (typeRef.current && !typeRef.current.contains(e.target as Node)) setShowTypeDropdown(false);
      if (envRef.current && !envRef.current.contains(e.target as Node)) setShowEnvDropdown(false);
      if (typeFilterRef.current && !typeFilterRef.current.contains(e.target as Node)) setShowTypeFilterDropdown(false);
    };
    document.addEventListener('mousedown', handleClickOutside);
    return () => document.removeEventListener('mousedown', handleClickOutside);
  }, []);

  const { mutate, data, isPending, error, reset } = usePackagesMutation();

  // The open details row is tracked by position, so collapse it whenever the
  // rows are re-ordered or re-filtered — otherwise the same index would reveal
  // a different package's details.
  useEffect(() => {
    setExpandedRow(null);
  }, [data, filterText, selectedTypeFilter, archFilter, sortBy]);

  const uniqueTypes = data?.packages
    ? ['All', ...Array.from(new Set(data.packages.map(p => p.type)))]
    : ['All'];

  const uniqueArchs = data?.packages
    ? ['All', ...Array.from(new Set(data.packages.map(p => p.architecture || 'neutral')))]
    : ['All'];

  const filteredPackages = data?.packages
    .filter(pkg => {
      const matchesText = !filterText ||
        pkg.name.toLowerCase().includes(filterText.toLowerCase()) ||
        pkg.type.toLowerCase().includes(filterText.toLowerCase());

      const matchesType = selectedTypeFilter === 'All' || pkg.type === selectedTypeFilter;
      const matchesArch = archFilter === 'All' || (pkg.architecture || 'neutral') === archFilter;

      return matchesText && matchesType && matchesArch;
    })
    .sort((a, b) => {
      switch (sortBy) {
        case 'size':
          return (b.size || 0) - (a.size || 0);
        case 'type':
          return a.type.localeCompare(b.type);
        case 'name':
        default:
          return a.name.localeCompare(b.name);
      }
    });

  // Auto-trigger search if initialProductId is provided  
  useEffect(() => {
    const idToQuery = initialProductId || urlId;
    if (!idToQuery) return;

    setInputId(idToQuery);
    setSelectedType(initialType);
    setSelectedEnv(initialEnv);

    mutate({ id: idToQuery, type: initialType, environment: initialEnv });
  }, [initialEnv, initialProductId, initialType, mutate, urlId]);

  const handleSubmit = (e: React.FormEvent) => {
    e.preventDefault();
    const trimmedId = inputId.trim();
    if (!trimmedId) return;

    const next = new URLSearchParams();
    next.set('id', trimmedId);
    next.set('type', selectedType);
    if (selectedEnv !== 'Production') next.set('environment', selectedEnv);
    setSearchParams(next);
    mutate({ id: trimmedId, type: selectedType, environment: selectedEnv });
  };

  const copyUrl = async (url: string) => {
    try {
      await navigator.clipboard.writeText(url);
      // Key the "copied" state by the unique download URL, not the package
      // name — architecture variants (arm64/x64/x86) share the same name, so
      // keying by name lit up the checkmark on every matching row at once.
      setCopiedUrl(url);
      toast.success('URL copied!');
      setTimeout(() => setCopiedUrl(null), 2000);
    } catch (err) {
      toast.error('Failed to copy');
    }
  };

  const formatFileSize = (bytes?: number) => {
    if (!bytes) return '-';
    const sizes = ['B', 'KB', 'MB', 'GB'];
    const i = Math.floor(Math.log(bytes) / Math.log(1024));
    return `${(bytes / Math.pow(1024, i)).toFixed(1)} ${sizes[i]}`;
  };

  const getPackageTypeColor = (type: string) => {
    const colors: Record<string, string> = {
      'appx': 'bg-primary/20 text-primary',
      'msix': 'bg-success/20 text-success',
      'appxbundle': 'bg-accent/20 text-accent',
      'msixbundle': 'bg-warning/20 text-warning',
    };
    return colors[type.toLowerCase()] || 'bg-muted text-muted-foreground';
  };

  const currentType = ID_TYPES.find(t => t.id === selectedType);
  const currentEnv = ENVIRONMENTS.find(e => e.id === selectedEnv);

  return (
    <div className="animate-fade-in-up">
      {/* Main Content — page heading/intro is provided by Index.tsx. On large
          screens the form sits in a sticky left column and results fill the
          remaining width, so wide viewports aren't half-empty and the page
          scrolls far less than when the two were stacked. */}
      <div className="grid items-start gap-6 lg:grid-cols-[minmax(280px,340px)_minmax(0,1fr)]">
        {/* Form */}
        <form onSubmit={handleSubmit} className="space-y-4 mobile-form lg:sticky lg:top-20">
          {/* Type Selector */}
          <div className="relative" ref={typeRef}>
            <label className="block text-xs font-medium text-muted-foreground mb-1.5">Type</label>
            <button
              type="button"
              onClick={() => { setShowTypeDropdown(!showTypeDropdown); setShowEnvDropdown(false); }}
              className="w-full flex items-center justify-between h-9 px-3 rounded-lg border border-border bg-card hover:border-primary/50 transition-colors text-sm"
            >
              <span className="flex items-center gap-2">
                <Link className="h-3.5 w-3.5 text-primary" />
                {currentType?.label}
              </span>
              <ChevronDown className={`h-3.5 w-3.5 transition-transform ${showTypeDropdown ? 'rotate-180' : ''}`} />
            </button>

            {showTypeDropdown && (
              <div className="absolute top-full left-0 right-0 mt-1 bg-popover border border-border rounded-lg shadow-xl z-50 animate-scale-in max-h-48 overflow-y-auto">
                {ID_TYPES.map((type) => (
                  <button
                    key={type.id}
                    type="button"
                    onClick={() => { setSelectedType(type.id); setShowTypeDropdown(false); setInputId(''); reset(); }}
                    className={`w-full text-left px-3 py-2 text-sm hover:bg-muted/50 transition-colors ${selectedType === type.id ? 'bg-primary/10 text-primary' : ''}`}
                  >
                    {type.label}
                  </button>
                ))}
              </div>
            )}
          </div>

          {/* ID Input */}
          <div>
            <label className="block text-xs font-medium text-muted-foreground mb-1.5">ID</label>
            <Input
              type="text"
              placeholder={currentType?.placeholder || 'Enter identifier...'}
              value={inputId}
              onChange={(e) => setInputId(e.target.value)}
              className="h-10"
            />
          </div>

          {/* Environment Selector */}
          <div className="relative" ref={envRef}>
            <label className="block text-xs font-medium text-muted-foreground mb-1.5">Environment</label>
            <button
              type="button"
              onClick={() => { setShowEnvDropdown(!showEnvDropdown); setShowTypeDropdown(false); }}
              className="w-full flex items-center justify-between h-9 px-3 rounded-lg border border-border bg-card hover:border-primary/50 transition-colors text-sm"
            >
              <span className="flex items-center gap-2">
                <Server className="h-3.5 w-3.5 text-accent" />
                {currentEnv?.label}
              </span>
              <ChevronDown className={`h-3.5 w-3.5 transition-transform ${showEnvDropdown ? 'rotate-180' : ''}`} />
            </button>

            {showEnvDropdown && (
              <div className="absolute top-full left-0 right-0 mt-1 bg-popover border border-border rounded-lg shadow-xl z-50 animate-scale-in">
                {ENVIRONMENTS.map((env) => (
                  <button
                    key={env.id}
                    type="button"
                    onClick={() => { setSelectedEnv(env.id); setShowEnvDropdown(false); }}
                    className={`w-full text-left px-3 py-2 text-sm hover:bg-muted/50 transition-colors ${selectedEnv === env.id ? 'bg-accent/10 text-accent' : ''}`}
                  >
                    {env.label}
                  </button>
                ))}
              </div>
            )}
          </div>

          {/* Submit Button */}
          <Button
            type="submit"
            variant="gradient"
            size="lg"
            className="w-full touch-target no-tap-zoom"
            disabled={isPending || !inputId.trim()}
          >
            {isPending ? (
              <>
                <Loader2 className="h-4 w-4 animate-spin" />
                Fetching...
              </>
            ) : (
              <>
                <Package className="h-4 w-4" />
                Get Packages
              </>
            )}
          </Button>
        </form>

        {/* Results column — fills the remaining width on large screens. */}
        <div className="min-w-0 space-y-4">
        {/* Idle hint so the results column never reads as an empty half-page. */}
        {!isPending && !error && !data && (
          <div className="hidden lg:flex flex-col items-center justify-center rounded-xl border border-dashed border-border/70 bg-card/40 px-6 py-16 text-center">
            <Package className="h-8 w-8 text-muted-foreground/40" aria-hidden="true" />
            <p className="mt-3 text-sm font-medium text-foreground">No lookup yet</p>
            <p className="mt-1 max-w-sm text-xs text-muted-foreground">
              Enter a Product ID, Package Family Name or other identifier and choose
              “Get Packages” to list the packages Microsoft publishes for that app.
            </p>
          </div>
        )}

        {/* Loading Skeleton */}
        {isPending && (
          <div className="mobile-tab-content">
            <SkeletonPackageTable rows={5} />
          </div>
        )}

        {/* Error - Show detailed message from API */}
        {error && (() => {
          const apiErr = getApiError(error);
          return (
            <EmptyState
              type={apiErr.status === 429 ? 'rateLimit' : 'error'}
              retryAfter={apiErr.status === 429 ? apiErr.retryAfter : undefined}
              description={apiErr.status === 429 ? (
                <div className="mt-2 text-muted-foreground text-xs">
                  <RateLimitTimer
                    initialSeconds={apiErr.retryAfter || 60}
                    label="Limit resets in"
                  />
                </div>
              ) : apiErr.message || apiErr.error || 'Failed to fetch packages. Check your input and try again.'}
              onRetry={() => {
                // Actually re-run the request — reset() alone only cleared
                // the error UI, so "Try Again" used to do nothing.
                reset();
                const retryId = inputId.trim();
                if (retryId) mutate({ id: retryId, type: selectedType, environment: selectedEnv });
              }}
              retryText="Try Again"
            />
          );
        })()}

        {/* Results */}
        {data && data.packages && (
          <div className="space-y-4 animate-fade-in-up">
            {/* Header with count */}
            <div className="flex flex-col md:flex-row md:items-center justify-between gap-4">
              <div className="flex items-center gap-2">
                <FileArchive className="h-4 w-4 text-primary" />
                <h3 className="font-semibold">Found {data.totalPackages} Packages</h3>
                {filteredPackages && filteredPackages.length !== data.totalPackages && (
                  <span className="text-xs text-muted-foreground">
                    (showing {filteredPackages.length})
                  </span>
                )}
              </div>

              {/* Filters Row */}
              <div className="flex items-center gap-2 flex-wrap">
                {/* Sort Dropdown */}
                <select
                  value={sortBy}
                  onChange={(e) => setSortBy(e.target.value as 'name' | 'size' | 'type')}
                  className="h-9 px-2 rounded-lg border border-border bg-card text-sm cursor-pointer hover:border-primary/50 transition-colors"
                >
                  <option value="name">Sort: Name</option>
                  <option value="size">Sort: Size</option>
                  <option value="type">Sort: Type</option>
                </select>

                {/* Type Filter Dropdown */}
                <div className="relative" ref={typeFilterRef}>
                  <button
                    onClick={() => setShowTypeFilterDropdown(!showTypeFilterDropdown)}
                    className="h-9 px-3 flex items-center gap-2 rounded-lg border border-border bg-card hover:border-primary/50 transition-colors text-sm min-w-[100px] justify-between"
                  >
                    <span className="truncate max-w-[80px]">{selectedTypeFilter}</span>
                    <ChevronDown className="h-3.5 w-3.5 opacity-50 flex-shrink-0" />
                  </button>

                  {showTypeFilterDropdown && (
                    <div className="absolute top-full right-0 mt-1 bg-popover border border-border rounded-lg shadow-xl z-50 animate-scale-in min-w-[140px] max-h-60 overflow-y-auto">
                      {uniqueTypes.map(type => (
                        <button
                          key={type}
                          onClick={() => { setSelectedTypeFilter(type); setShowTypeFilterDropdown(false); }}
                          className={`w-full text-left px-3 py-2 text-sm hover:bg-muted/50 transition-colors ${selectedTypeFilter === type ? 'bg-primary/10 text-primary' : ''}`}
                        >
                          {type}
                        </button>
                      ))}
                    </div>
                  )}
                </div>

                <Input
                  placeholder="Search..."
                  value={filterText}
                  onChange={(e) => setFilterText(e.target.value)}
                  className="w-32 h-9 text-sm"
                />
              </div>
            </div>

            {/* Architecture Filter Pills */}
            <div className="flex items-center gap-2 flex-wrap">
              <span className="text-xs text-muted-foreground font-medium">Arch:</span>
              {uniqueArchs.map(arch => (
                <button
                  key={arch}
                  onClick={() => setArchFilter(arch)}
                  className={`px-3 py-1 rounded-full text-xs font-medium transition-all ${archFilter === arch
                    ? 'bg-primary text-primary-foreground shadow-sm'
                    : 'bg-muted/50 text-muted-foreground hover:bg-muted hover:text-foreground'
                    }`}
                >
                  {arch}
                </button>
              ))}

              {/* Quick Reset */}
              {(archFilter !== 'All' || selectedTypeFilter !== 'All' || filterText) && (
                <button
                  onClick={() => { setArchFilter('All'); setSelectedTypeFilter('All'); setFilterText(''); }}
                  className="px-2 py-1 rounded-full text-xs font-medium text-destructive hover:bg-destructive/10 transition-colors"
                >
                  Reset Filters
                </button>
              )}
            </div>

            {filteredPackages && filteredPackages.length > 0 ? (
              <div className="rounded-xl border border-border bg-card overflow-hidden mobile-scroll">
                <div className="overflow-x-auto">
                  <table className="w-full text-sm">
                    <thead className="border-b border-border bg-muted/30">
                      <tr>
                        <th className="px-4 py-2.5 text-left font-medium text-muted-foreground">Package Name</th>
                        <th className="px-4 py-2.5 text-left font-medium text-muted-foreground w-20">Type</th>
                        <th className="px-4 py-2.5 text-left font-medium text-muted-foreground w-24">Arch</th>
                        <th className="px-4 py-2.5 text-left font-medium text-muted-foreground w-32">Version</th>
                        <th className="px-4 py-2.5 text-left font-medium text-muted-foreground w-20">Size</th>
                        <th className="px-4 py-2.5 text-right font-medium text-muted-foreground w-32">Actions</th>
                      </tr>
                    </thead>
                    <tbody className="divide-y divide-border">
                      {filteredPackages.map((pkg: PackageType, idx: number) => {
                        const isExpanded = expandedRow === idx;
                        const detailsId = `pkg-details-${idx}`;
                        // Never put an unvalidated upstream URL in an href: a
                        // javascript:/data: URL would execute, and an
                        // off-domain https URL would turn a DanStore download
                        // button into a link to someone else's binary.
                        const downloadUrl = safeDownloadUrl(pkg.url);
                        const packageName = safeText(pkg.name, 120) ?? 'Unknown package';
                        return (
                        <Fragment key={`${pkg.url || pkg.name}|${idx}`}>
                        <tr className="hover:bg-muted/20 transition-colors">
                          <td className="px-4 py-2.5">
                            <div className="flex items-center gap-1.5 max-w-[220px] md:max-w-sm">
                              <button
                                type="button"
                                onClick={() => setExpandedRow(isExpanded ? null : idx)}
                                aria-expanded={isExpanded}
                                aria-controls={detailsId}
                                title={isExpanded ? 'Hide package details' : 'Show package details'}
                                className="flex h-6 w-6 shrink-0 items-center justify-center rounded text-muted-foreground hover:bg-muted hover:text-foreground transition-colors focus:outline-none focus-visible:ring-2 focus-visible:ring-ring"
                              >
                                <ChevronDown
                                  className={`h-3.5 w-3.5 transition-transform duration-200 ${isExpanded ? 'rotate-0' : '-rotate-90'}`}
                                  aria-hidden="true"
                                />
                                <span className="sr-only">
                                  {isExpanded ? 'Hide details for' : 'Show details for'} {packageName}
                                </span>
                              </button>
                              <HardDrive className="h-3.5 w-3.5 text-primary flex-shrink-0" aria-hidden="true" />
                              <code
                                className="text-xs font-mono truncate cursor-help"
                                title={safeText(pkg.fileName)}
                              >
                                {packageName}
                              </code>
                            </div>
                          </td>
                          <td className="px-4 py-2.5">
                            <span className={`inline-flex px-2 py-0.5 text-xs font-medium rounded ${getPackageTypeColor(pkg.type)}`}>
                              {safeText(pkg.type, 24) ?? 'unknown'}
                            </span>
                          </td>
                          <td className="px-4 py-2.5">
                            <span className="inline-flex px-2 py-0.5 text-xs font-medium rounded bg-secondary/20 text-secondary-foreground border border-secondary/30">
                              {safeText(pkg.architecture, 16) ?? 'neutral'}
                            </span>
                          </td>
                          <td className="px-4 py-2.5 text-xs text-muted-foreground">
                            {safeText(pkg.version, 40) ?? '-'}
                          </td>
                          <td className="px-4 py-2.5 text-xs text-muted-foreground">
                            {formatFileSize(pkg.size)}
                          </td>
                          <td className="px-4 py-2.5">
                            {downloadUrl ? (
                              <div className="flex items-center justify-end gap-1.5">
                                <Button variant="gradient" size="sm" asChild className="h-8 px-3 text-xs touch-target no-tap-zoom">
                                  {/* A plain link to the unmodified URL, so a
                                      download manager can capture it and a
                                      browser without one downloads normally.
                                      target=_blank keeps this page intact if an
                                      extension intercepts and cancels the
                                      navigation; rel=noopener is safe here
                                      because, unlike noreferrer, it does not
                                      strip the Referer the CDN may expect. */}
                                  <a
                                    href={downloadUrl}
                                    download
                                    target="_blank"
                                    rel="noopener"
                                  >
                                    <Download className="h-3 w-3" />
                                    Download
                                  </a>
                                </Button>
                                <Button
                                  variant="ghost"
                                  size="icon-sm"
                                  onClick={() => copyUrl(downloadUrl)}
                                  aria-label={`Copy download link for ${packageName}`}
                                  className="h-8 w-8 touch-target no-tap-zoom"
                                >
                                  {copiedUrl === downloadUrl ? (
                                    <Check className="h-3 w-3 text-success" />
                                  ) : (
                                    <Copy className="h-3 w-3" />
                                  )}
                                </Button>
                              </div>
                            ) : (
                              <p className="text-right text-[11px] text-muted-foreground" title="DanStore only links to packages served by Microsoft.">
                                No verified link
                              </p>
                            )}
                          </td>
                        </tr>
                        {isExpanded && (
                          <tr id={detailsId} className="bg-muted/20">
                            <td colSpan={6} className="px-4 py-3">
                              <dl className="grid grid-cols-1 gap-x-6 gap-y-2.5 sm:grid-cols-2">
                                <DetailField label="Full file name" value={pkg.fileName} />
                                <DetailField label="Source" value={urlHost(downloadUrl)} />
                                <DetailField label="Update ID" value={pkg.updateId} mono />
                                <DetailField label="Resource ID" value={pkg.resourceId} mono />
                                <DetailField
                                  label="File digest"
                                  value={pkg.digest}
                                  mono
                                  hint="As published by Microsoft's update service. The hash algorithm is not reported by the service."
                                />
                                {/* Only a verified Microsoft URL is shown, so the
                                    displayed link always matches the download. */}
                                <DetailField
                                  label="Download URL"
                                  value={downloadUrl}
                                  mono
                                  hint="If a download manager intercepts the button and nothing starts, copy this link and paste it into your downloader, or right-click the button and choose “Save link as”."
                                />
                              </dl>
                            </td>
                          </tr>
                        )}
                        </Fragment>
                        );
                      })}
                    </tbody>
                  </table>
                </div>
              </div>
            ) : (
              <EmptyState 
                type="packages" 
                actionText="Try Again"
                onAction={() => mutate({ id: inputId, type: selectedType, environment: selectedEnv })}
              />
            )}
          </div>
        )}
        </div>
      </div>
    </div>
  );
};

export default PackagesTab;
