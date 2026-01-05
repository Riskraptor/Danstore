import { useState, useRef, useEffect } from 'react';
import { Package, Loader2, Download, Copy, Check, FileArchive, HardDrive, ChevronDown, ChevronRight, Link, Server, History, Trash2, Calendar } from 'lucide-react';
import { SkeletonPackage } from './ui/SkeletonPackage';
import { Button } from './ui/button';
import { Input } from './ui/input';
import { toast } from 'sonner';
import { usePackagesMutation } from '@/hooks/useStoreApi';
import { ID_TYPES, ENVIRONMENTS, type IdType, type Environment, type Package as PackageType } from '@/services/api';
import { useSession } from '@/contexts/SessionContext';


interface PackagesTabProps {
  initialProductId?: string;
}

const PackagesTab = ({ initialProductId }: PackagesTabProps) => {
  const { session, updateTab } = useSession();
  const [inputId, setInputId] = useState(initialProductId || session.packages.inputId);
  const [selectedType, setSelectedType] = useState<IdType>(session.packages.selectedType as IdType);
  const [selectedEnv, setSelectedEnv] = useState<Environment>(session.packages.selectedEnv as Environment);
  const [showTypeDropdown, setShowTypeDropdown] = useState(false);
  const [showEnvDropdown, setShowEnvDropdown] = useState(false);
  const [copiedUrl, setCopiedUrl] = useState<string | null>(null);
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

  // NEW: History State - Updated to include type
  const [history, setHistory] = useState<{ id: string, name: string, date: string, type: IdType }[]>([]);
  const [historyLimit, setHistoryLimit] = useState(10);
  const [showHistory, setShowHistory] = useState(true);

  useEffect(() => {
    const saved = localStorage.getItem('danstore_history');
    const savedLimit = localStorage.getItem('danstore_history_limit');
    if (savedLimit) setHistoryLimit(parseInt(savedLimit));

    if (saved) {
      try {
        setHistory(JSON.parse(saved));
      } catch (e) {
        console.error("Failed to parse history", e);
      }
    }
  }, []);

  const addToHistory = (id: string, type: string, extraName?: string) => {
    // Cast type to IdType to satisfy TS
    const safeType = type as IdType;
    const displayName = extraName ? `${extraName} (${id})` : `${type}: ${id}`;

    // Remove existing entry for this ID to move it to top
    const filtered = history.filter(h => h.id !== id);

    const newEntry = {
      id,
      name: displayName,
      date: new Date().toLocaleDateString(),
      type: safeType
    };

    // Keep up to limit
    const newHistory = [newEntry, ...filtered].slice(0, historyLimit);
    setHistory(newHistory);
    localStorage.setItem('danstore_history', JSON.stringify(newHistory));
  };

  // Auto-trigger search if initialProductId is provided  
  useEffect(() => {
    if (initialProductId) {
      // Read type from URL (passed by Index.tsx) or default to ProductId
      const params = new URLSearchParams(window.location.search);
      const typeFromUrl = params.get('type') as IdType || 'ProductId';

      setInputId(initialProductId);
      setSelectedType(typeFromUrl); // FIX: Use the actual type from navigation
      setSelectedEnv('Production');

      mutate({ id: initialProductId, type: typeFromUrl, environment: 'Production' }, {
        onSuccess: (data) => addToHistory(initialProductId, typeFromUrl, data.name)
      });
    }
  }, [initialProductId]);

  const handleSubmit = (e: React.FormEvent) => {
    e.preventDefault();
    if (!inputId.trim()) return;
    mutate({ id: inputId.trim(), type: selectedType, environment: selectedEnv }, {
      onSuccess: (data) => addToHistory(inputId.trim(), selectedType, data.name)
    });
  };

  const copyUrl = async (url: string, name: string) => {
    try {
      await navigator.clipboard.writeText(url);
      setCopiedUrl(name);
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
      {/* Hero - Always at top, centered */}
      <div className="text-center space-y-3 mb-6">
        <div className="inline-flex items-center gap-1.5 px-3 py-1 rounded-full bg-primary/20 text-primary text-xs font-medium">
          <Package className="h-3 w-3" />
          Package Lookup
        </div>
        <h2 className="text-2xl md:text-3xl font-bold">
          Download <span className="text-gradient">Store Packages</span>
        </h2>
        <p className="text-sm text-muted-foreground max-w-lg mx-auto">
          Get direct download links for APPX, MSIX, and other package types
        </p>
      </div>

      {/* Main Layout: Side Panel + Content */}
      <div className="flex gap-6">
        {/* Left Spacer (for symmetry on large screens) */}
        <div className="hidden xl:block w-48 shrink-0" />

        {/* Main Content Column */}
        <div className="flex-1 min-w-0 space-y-6">
          {/* Form */}
          <form onSubmit={handleSubmit} className="max-w-xl mx-auto space-y-4">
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
              className="w-full"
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

          {/* Loading Skeleton */}
          {isPending && (
            <div className="max-w-4xl mx-auto">
              <SkeletonPackage />
            </div>
          )}

          {/* Error */}
          {error && (
            <div className="max-w-xl mx-auto rounded-lg border border-destructive/30 bg-destructive/10 p-4 text-center text-sm animate-scale-in">
              <p className="text-destructive">Failed to fetch packages. Check your input and try again.</p>
            </div>
          )}

          {/* Results */}
          {data && data.packages && (
            <div className="max-w-4xl mx-auto space-y-4 animate-fade-in-up">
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
                <div className="rounded-xl border border-border bg-card overflow-hidden">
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
                        {filteredPackages.map((pkg: PackageType, idx: number) => (
                          <tr key={idx} className="hover:bg-muted/20 transition-colors">
                            <td className="px-4 py-2.5">
                              <div className="flex items-center gap-2 max-w-[200px] md:max-w-xs">
                                <HardDrive className="h-3.5 w-3.5 text-primary flex-shrink-0" />
                                <code
                                  className="text-xs font-mono truncate cursor-help"
                                  title={pkg.fileName}
                                >
                                  {pkg.name}
                                </code>
                              </div>
                            </td>
                            <td className="px-4 py-2.5">
                              <span className={`inline-flex px-2 py-0.5 text-xs font-medium rounded ${getPackageTypeColor(pkg.type)}`}>
                                {pkg.type}
                              </span>
                            </td>
                            <td className="px-4 py-2.5">
                              <span className="inline-flex px-2 py-0.5 text-xs font-medium rounded bg-secondary/20 text-secondary-foreground border border-secondary/30">
                                {pkg.architecture || 'neutral'}
                              </span>
                            </td>
                            <td className="px-4 py-2.5 text-xs text-muted-foreground">
                              {pkg.version || '-'}
                            </td>
                            <td className="px-4 py-2.5 text-xs text-muted-foreground">
                              {formatFileSize(pkg.size)}
                            </td>
                            <td className="px-4 py-2.5">
                              {pkg.url && (
                                <div className="flex items-center justify-end gap-1.5">
                                  <Button variant="gradient" size="sm" asChild className="h-7 px-2.5 text-xs">
                                    <a href={pkg.url} download>
                                      <Download className="h-3 w-3" />
                                      Download
                                    </a>
                                  </Button>
                                  <Button
                                    variant="ghost"
                                    size="icon-sm"
                                    onClick={() => copyUrl(pkg.url!, pkg.name)}
                                    className="h-7 w-7"
                                  >
                                    {copiedUrl === pkg.name ? (
                                      <Check className="h-3 w-3 text-success" />
                                    ) : (
                                      <Copy className="h-3 w-3" />
                                    )}
                                  </Button>
                                </div>
                              )}
                            </td>
                          </tr>
                        ))}
                      </tbody>
                    </table>
                  </div>
                </div>
              ) : (
                <div className="rounded-xl border border-border bg-card p-8 text-center">
                  <Package className="h-10 w-10 mx-auto mb-3 text-muted-foreground/30" />
                  <p className="text-sm text-muted-foreground">No packages available</p>
                </div>
              )}
            </div>
          )}
        </div>

        {/* Right Side Panel - Premium History */}
        {history.length > 0 && (
          <div className="hidden lg:block w-64 shrink-0">
            <div className="sticky top-4">
              {/* Glassmorphic Container */}
              <div className="relative overflow-hidden rounded-2xl border border-white/10 bg-gradient-to-br from-card/80 via-card/60 to-card/40 backdrop-blur-xl shadow-2xl">
                {/* Decorative gradient orb */}
                <div className="absolute -top-12 -right-12 w-32 h-32 bg-primary/20 rounded-full blur-3xl" />
                <div className="absolute -bottom-8 -left-8 w-24 h-24 bg-accent/20 rounded-full blur-2xl" />

                {/* Header */}
                <div className="relative p-4 border-b border-white/5">
                  <div className="flex items-center justify-between">
                    <div className="flex items-center gap-2">
                      <div className="p-1.5 rounded-lg bg-primary/20">
                        <History className="h-3.5 w-3.5 text-primary" />
                      </div>
                      <div>
                        <h3 className="text-sm font-semibold">Recent</h3>
                        <p className="text-[10px] text-muted-foreground">{history.length} items</p>
                      </div>
                    </div>
                    <button
                      onClick={() => { setHistory([]); localStorage.removeItem('danstore_history'); toast.success('History cleared'); }}
                      className="p-1.5 rounded-lg bg-destructive/10 hover:bg-destructive/20 text-destructive transition-colors"
                      title="Clear all history"
                    >
                      <Trash2 className="h-3 w-3" />
                    </button>
                  </div>
                </div>

                {/* History List */}
                <div className="relative p-3 space-y-2 max-h-[55vh] overflow-y-auto scrollbar-thin">
                  {history.slice(0, 10).map((item, i) => (
                    <button
                      key={i}
                      onClick={() => {
                        setInputId(item.id);
                        const typeToUse = item.type || 'ProductId';
                        setSelectedType(typeToUse);
                        mutate({ id: item.id, type: typeToUse, environment: selectedEnv });
                      }}
                      className="w-full relative group overflow-hidden rounded-xl p-3 text-left transition-all duration-300 hover:scale-[1.02] hover:shadow-lg"
                      style={{
                        background: 'linear-gradient(135deg, hsl(var(--muted)/0.3), hsl(var(--muted)/0.1))',
                      }}
                    >
                      {/* Hover glow effect */}
                      <div className="absolute inset-0 bg-gradient-to-r from-primary/0 via-primary/10 to-primary/0 opacity-0 group-hover:opacity-100 transition-opacity" />

                      {/* Left accent bar */}
                      <div className="absolute left-0 top-1/2 -translate-y-1/2 w-0.5 h-8 bg-gradient-to-b from-primary/50 to-accent/50 rounded-full opacity-0 group-hover:opacity-100 transition-opacity" />

                      <div className="relative flex items-start gap-2">
                        {/* Icon */}
                        <div className="shrink-0 mt-0.5 p-1 rounded-md bg-background/50 group-hover:bg-primary/20 transition-colors">
                          <Package className="h-3 w-3 text-muted-foreground group-hover:text-primary transition-colors" />
                        </div>

                        <div className="min-w-0 flex-1">
                          {/* App Name */}
                          <p className="font-medium text-xs text-foreground line-clamp-2 group-hover:text-primary transition-colors leading-tight">
                            {item.name || 'Unknown App'}
                          </p>

                          {/* ID Badge */}
                          <div className="mt-1.5 flex items-center gap-1.5">
                            <span className="inline-flex items-center px-1.5 py-0.5 rounded text-[9px] font-mono bg-background/50 text-muted-foreground">
                              {item.id.slice(0, 10)}...
                            </span>
                          </div>

                          {/* Date & Type */}
                          <div className="mt-1 flex items-center gap-2 text-[10px] text-muted-foreground">
                            <span className="flex items-center gap-1">
                              <Calendar className="h-2.5 w-2.5" />
                              {item.date}
                            </span>
                            {item.type && (
                              <span className="px-1 py-0.5 rounded bg-accent/10 text-accent text-[8px] font-medium">
                                {item.type}
                              </span>
                            )}
                          </div>
                        </div>

                        {/* Arrow indicator */}
                        <ChevronRight className="shrink-0 h-4 w-4 text-muted-foreground/30 group-hover:text-primary group-hover:translate-x-0.5 transition-all" />
                      </div>
                    </button>
                  ))}
                </div>

                {/* Footer gradient fade */}
                {history.length > 5 && (
                  <div className="absolute bottom-0 left-0 right-0 h-8 bg-gradient-to-t from-card/80 to-transparent pointer-events-none" />
                )}
              </div>
            </div>
          </div>
        )}
      </div>
    </div>
  );
};

export default PackagesTab;

