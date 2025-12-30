import { Package, Search, ArrowLeftRight, FileQuestion, Store, Zap } from 'lucide-react';

interface HeaderProps {
  activeTab: 'packages' | 'search' | 'query' | 'convert';
  onTabChange: (tab: 'packages' | 'search' | 'query' | 'convert') => void;
}

const Header = ({ activeTab, onTabChange }: HeaderProps) => {
  const tabs = [
    { id: 'packages' as const, label: 'Packages', icon: Package },
    { id: 'search' as const, label: 'Search', icon: Search },
    { id: 'query' as const, label: 'Query', icon: FileQuestion },
    { id: 'convert' as const, label: 'Convert', icon: ArrowLeftRight },
  ];

  return (
    <header className="sticky top-0 z-50 w-full border-b border-border bg-card/95 backdrop-blur-sm">
      <div className="container flex h-14 items-center justify-between">
        <div className="flex items-center gap-2.5 cursor-pointer group" onClick={() => onTabChange('packages')}>
          <div className="flex h-8 w-8 items-center justify-center rounded-lg bg-gradient-primary text-primary-foreground shadow-md group-hover:shadow-glow transition-shadow">
            <Store className="h-4 w-4" />
          </div>
          <div>
            <h1 className="text-sm font-bold flex items-center gap-1.5">
              DanStore
              <Zap className="h-3 w-3 text-accent" />
            </h1>
            <p className="text-[10px] text-muted-foreground">Store Explorer</p>
          </div>
        </div>

        <nav className="flex items-center gap-0.5 rounded-lg bg-muted/50 p-1 border border-border/50">
          {tabs.map((tab) => {
            const Icon = tab.icon;
            const isActive = activeTab === tab.id;
            return (
              <button
                key={tab.id}
                onClick={() => onTabChange(tab.id)}
                className={`relative flex items-center gap-1.5 rounded-md px-3 py-1.5 text-xs font-medium transition-all ${isActive
                  ? 'bg-gradient-primary text-primary-foreground shadow-sm'
                  : 'text-muted-foreground hover:text-foreground hover:bg-muted'
                  }`}
              >
                <Icon className="h-3.5 w-3.5" />
                <span className="hidden sm:inline">{tab.label}</span>
              </button>
            );
          })}
        </nav>
      </div>
    </header>
  );
};

export default Header;
