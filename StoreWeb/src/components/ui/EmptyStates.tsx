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

/** Empty, error and rate-limit states for the results area of every tool. */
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
      title: 'No results',
      description: 'Try a different name, or check the filters.',
      icon: Search,
    },
    packages: {
      title: 'No packages found',
      description: 'Microsoft lists no downloadable packages for this app.',
      icon: Package,
    },
    query: {
      title: 'App not found',
      description: 'No app matches that identifier.',
      icon: FileQuestion,
    },
    convert: {
      title: 'Nothing to convert',
      description: 'That identifier did not match any app.',
      icon: ArrowLeftRight,
    },
    error: {
      title: 'Something went wrong',
      description: 'The request could not be completed.',
      icon: AlertCircle,
    },
    rateLimit: {
      title: 'Too many requests',
      description: 'Please wait a moment before trying again.',
      icon: Server,
    },
    general: {
      title: 'Nothing to show',
      description: 'There is nothing here yet.',
      icon: Database,
    },
  };

  const isOffline = useIsOffline();
  const config = defaults[type];

  // A failed request while the browser reports no connection is almost always
  // the connection, not the service: say so instead of a generic error.
  const offlineError = isOffline && type === 'error';
  const FinalIcon = offlineError ? WifiOff : Icon || config.icon;
  const finalTitle = offlineError ? 'You appear to be offline' : title || config.title;
  const finalDescription = offlineError
    ? 'Check your internet connection and try again. Nothing was sent.'
    : description || config.description;

  const tone = offlineError || type === 'error'
    ? 'text-destructive'
    : type === 'rateLimit'
      ? 'text-warning'
      : 'text-muted-foreground';

  return (
    <div className={`animate-fade-in rounded-lg border border-border bg-card px-6 py-12 text-center ${className}`} role="status">
      <FinalIcon className={`mx-auto h-6 w-6 ${tone}`} aria-hidden="true" />
      <h3 className="mt-3 text-[0.9375rem] font-medium text-foreground">{finalTitle}</h3>
      <div className="mx-auto mt-1.5 max-w-md text-sm text-muted-foreground">{finalDescription}</div>

      {((onAction && actionText) || (onRetry && retryText)) && (
        <div className="mt-6 flex flex-col justify-center gap-2 sm:flex-row">
          {onAction && actionText && <Button onClick={onAction}>{actionText}</Button>}
          {onRetry && retryText && (
            <Button
              variant={onAction ? 'outline' : 'default'}
              onClick={onRetry}
              disabled={retryAfter !== undefined && retryAfter > 0}
            >
              {retryAfter !== undefined && retryAfter > 0 ? `Try again in ${Math.ceil(retryAfter)}s` : retryText}
            </Button>
          )}
        </div>
      )}
    </div>
  );
};
