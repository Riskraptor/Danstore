import { useEffect, useState } from 'react';
import { Package, Search, FileQuestion, ArrowLeftRight, AlertCircle, Server, Database, WifiOff } from 'lucide-react';
import { Button } from './button';

/** Tracks browser connectivity so an error can name the likely cause. */
const useIsOffline = () => {
  const [offline, setOffline] = useState(
    () => typeof navigator !== 'undefined' && navigator.onLine === false
  );
  useEffect(() => {
    const on = () => setOffline(false);
    const off = () => setOffline(true);
    window.addEventListener('online', on);
    window.addEventListener('offline', off);
    return () => {
      window.removeEventListener('online', on);
      window.removeEventListener('offline', off);
    };
  }, []);
  return offline;
};

interface EmptyStateProps {
  type?: 'search' | 'packages' | 'query' | 'convert' | 'error' | 'rateLimit' | 'general';
  title?: string;
  description?: string | React.ReactNode;
  icon?: React.ElementType;
  actionText?: string;
  onAction?: () => void;
  retryText?: string;
  onRetry?: () => void;
  retryAfter?: number;
  className?: string;
}

/**
 * Standardized empty state component for consistent UX
 */
export const EmptyState = ({
  type = 'general',
  title,
  description,
  icon: Icon,
  actionText,
  onAction,
  retryText,
  onRetry,
  retryAfter,
  className = '',
}: EmptyStateProps) => {
  // Default configurations for different types
  const defaults = {
    search: {
      title: 'No Results Found',
      description: 'Try a different search term or check your filters',
      icon: Search,
    },
    packages: {
      title: 'No Packages Found',
      description: 'No packages available for this product ID',
      icon: Package,
    },
    query: {
      title: 'Product Not Found',
      description: 'Could not find a product with the specified ID',
      icon: FileQuestion,
    },
    convert: {
      title: 'No Conversion Results',
      description: 'Unable to convert the provided ID',
      icon: ArrowLeftRight,
    },
    error: {
      title: 'Something Went Wrong',
      description: 'An error occurred while processing your request',
      icon: AlertCircle,
    },
    rateLimit: {
      title: 'Rate Limit Reached',
      description: 'You have made too many requests. Please wait before trying again.',
      icon: Server,
    },
    general: {
      title: 'No Data Available',
      description: 'There is no data to display at this time',
      icon: Database,
    },
  };

  const isOffline = useIsOffline();
  const config = defaults[type];

  // A failed request while the browser reports no connection is almost always
  // the connection, not the service — say so instead of a generic error.
  const offlineError = isOffline && type === 'error';
  const FinalIcon = offlineError ? WifiOff : Icon || config.icon;
  const finalTitle = offlineError ? 'You appear to be offline' : title || config.title;
  const finalDescription = offlineError
    ? 'Check your internet connection and try again — nothing was sent.'
    : description || config.description;

  const tone = offlineError || type === 'error'
    ? 'text-destructive'
    : type === 'rateLimit'
      ? 'text-warning'
      : 'text-muted-foreground/40';
  const ring = offlineError || type === 'error'
    ? 'bg-destructive/10 border-destructive/20'
    : type === 'rateLimit'
      ? 'bg-warning/10 border-warning/20'
      : 'bg-muted/50 border-border';

  return (
    <div className={`text-center py-12 px-6 animate-fade-in ${className}`} role="status">
      <div className="mb-5">
        <div className={`inline-flex items-center justify-center w-16 h-16 rounded-2xl border ${ring}`}>
          <FinalIcon className={`w-7 h-7 ${tone}`} aria-hidden="true" />
        </div>
      </div>

      <h3 className="text-base font-semibold text-foreground mb-1.5">{finalTitle}</h3>
      <p className="text-sm text-muted-foreground max-w-sm mx-auto mb-6">{finalDescription}</p>
      
      <div className="flex flex-col sm:flex-row gap-3 justify-center">
        {onAction && actionText && (
          <Button variant="gradient" onClick={onAction} className="min-w-[140px]">
            {actionText}
          </Button>
        )}
        
        {onRetry && retryText && (
          <Button 
            variant={onAction ? "outline" : "gradient"} 
            onClick={onRetry}
            className="min-w-[140px]"
            disabled={retryAfter !== undefined && retryAfter > 0}
          >
            {retryAfter !== undefined && retryAfter > 0 ? `Try again in ${Math.ceil(retryAfter)}s` : retryText}
          </Button>
        )}
      </div>
    </div>
  );
};

/**
 * Compact empty state for smaller containers
 */
export const EmptyStateCompact = ({
  type = 'general',
  title,
  description,
  icon: Icon,
  className = '',
}: Omit<EmptyStateProps, 'actionText' | 'onAction' | 'retryText' | 'onRetry' | 'retryAfter'>) => {
  const defaults = {
    search: { title: 'No results', icon: Search },
    packages: { title: 'No packages', icon: Package },
    query: { title: 'No data', icon: FileQuestion },
    convert: { title: 'No results', icon: ArrowLeftRight },
    error: { title: 'Error', icon: AlertCircle },
    general: { title: 'No data', icon: Database },
  };

  const config = defaults[type];
  const FinalIcon = Icon || config.icon;
  const finalTitle = title || config.title;
  const finalDescription = description;

  return (
    <div className={`text-center py-8 px-4 animate-fade-in ${className}`}>
      <FinalIcon className="w-8 h-8 mx-auto mb-3 text-muted-foreground/30" />
      <p className="text-sm font-medium text-muted-foreground">{finalTitle}</p>
      {finalDescription && (
        <p className="text-xs text-muted-foreground/70 mt-1">{finalDescription}</p>
      )}
    </div>
  );
};

/**
 * Full page loading state with optional message
 */
export const FullPageLoading = ({ 
  message = 'Loading...', 
  className = '' 
}: { 
  message?: string; 
  className?: string; 
}) => {
  return (
    <div className={`flex-1 flex flex-col items-center justify-center py-16 ${className}`}>
      <div className="animate-spin rounded-full h-12 w-12 border-4 border-primary border-t-transparent mb-4" />
      <p className="text-primary font-medium animate-pulse">{message}</p>
    </div>
  );
};

/**
 * Inline loading state for smaller sections
 */
export const InlineLoading = ({ 
  message = 'Loading...', 
  className = '' 
}: { 
  message?: string; 
  className?: string; 
}) => {
  return (
    <div className={`flex items-center justify-center gap-2 py-6 ${className}`}>
      <div className="animate-spin rounded-full h-5 w-5 border-2 border-primary border-t-transparent" />
      <p className="text-sm text-muted-foreground">{message}</p>
    </div>
  );
};