import type { ReactNode } from 'react';
import { Link } from 'react-router-dom';
import { AppIcon } from './AppIcon';
import { Skeleton } from './ui/skeleton';
import { useChart } from '@/hooks/useStoreApi';
import { appPath } from '@/lib/appSeo';
import { safeText } from '@/lib/safeUrl';
import type { ChartId, ChartMedia } from '@/services/api';

interface ChartSectionProps {
  id: string;
  title: string;
  chart: ChartId;
  media: ChartMedia;
  limit?: number;
  /** Leave this app out (the page it is shown on). */
  excludeId?: string;
  /** Shown instead when the chart cannot be loaded. */
  fallback?: ReactNode;
}

/** A Microsoft Store chart as a grid of links to app pages. */
export const ChartSection = ({ id, title, chart, media, limit = 12, excludeId, fallback = null }: ChartSectionProps) => {
  const { data, isPending, isError } = useChart(chart, media, limit + 1);
  const exclude = excludeId?.toUpperCase();
  const apps = (data?.results ?? []).filter((a) => a.productId.toUpperCase() !== exclude).slice(0, limit);

  if (isError || (!isPending && apps.length === 0)) return <>{fallback}</>;

  return (
    <section aria-labelledby={id}>
      <h2 id={id} className="mb-2 text-xs font-semibold uppercase tracking-wide text-muted-foreground">
        {title}
      </h2>
      <ul className="grid grid-cols-1 gap-2 sm:grid-cols-2 lg:grid-cols-3 xl:grid-cols-4">
        {isPending
          ? Array.from({ length: Math.min(limit, 8) }, (_, i) => (
              <li key={i} className="flex items-center gap-3 rounded-xl border border-border bg-card px-3 py-2.5" aria-hidden="true">
                <Skeleton className="h-10 w-10 rounded-lg" />
                <div className="flex-1 space-y-1.5">
                  <Skeleton className="h-3 w-3/4" />
                  <Skeleton className="h-2.5 w-1/2" />
                </div>
              </li>
            ))
          : apps.map((app, i) => {
              const name = safeText(app.title, 80) ?? app.productId;
              const by = safeText(app.publisher ?? app.developer, 60);
              const price = safeText(app.displayPrice, 16);
              return (
                <li key={app.productId}>
                  <Link
                    to={appPath(app.productId)}
                    className="flex items-center gap-3 rounded-xl border border-border bg-card px-3 py-2.5 transition-colors hover:border-primary/50 hover:bg-muted/30"
                  >
                    <span className="w-4 shrink-0 text-right text-[11px] font-semibold tabular-nums text-muted-foreground">{i + 1}</span>
                    <AppIcon src={app.thumbnail} size={40} className="rounded-lg" />
                    <span className="min-w-0 flex-1">
                      <span className="block truncate text-sm font-medium">{name}</span>
                      <span className="block truncate text-[11px] text-muted-foreground">
                        {[by, price].filter(Boolean).join(' · ')}
                      </span>
                    </span>
                  </Link>
                </li>
              );
            })}
      </ul>
    </section>
  );
};
