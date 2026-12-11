import type { ReactNode, Ref } from 'react';
import { Link } from 'react-router-dom';
import { AppIcon } from './AppIcon';
import { Skeleton } from './ui/skeleton';
import { useChart } from '@/hooks/useStoreApi';
import { useInView } from '@/hooks/useInView';
import { useRegion } from '@/contexts/RegionContext';
import { appPath } from '@/lib/appSeo';
import { marketName } from '@/lib/region';
import { safeText } from '@/lib/safeUrl';
import type { ChartId, ChartMedia } from '@/services/api';

interface ChartSectionProps {
  id: string;
  title: string;
  chart: ChartId;
  media: ChartMedia;
  limit?: number;
  /** Lay the list out in two columns from small screens up. */
  columns?: 1 | 2;
  /** Leave this app out (the page it is shown on). */
  excludeId?: string;
  /** Shown instead when the chart cannot be loaded. */
  fallback?: ReactNode;
  /** Load the chart (and its icons) only once the visitor scrolls to it. */
  whenVisible?: boolean;
}

/** A titled panel holding a ranked list of apps. */
export const ListPanel = ({
  id,
  title,
  meta,
  columns = 1,
  panelRef,
  children,
}: {
  id: string;
  title: string;
  meta?: string;
  columns?: 1 | 2;
  panelRef?: Ref<HTMLElement>;
  children: ReactNode;
}) => (
  <section ref={panelRef} aria-labelledby={id} className="fluent-card">
    <div className="flex items-baseline justify-between gap-3 border-b border-border px-4 py-3">
      <h2 id={id} className="text-sm font-semibold text-foreground">
        {title}
      </h2>
      {meta && <span className="truncate text-xs text-muted-foreground">{meta}</span>}
    </div>
    <ol className={`grid gap-x-2 p-1.5 ${columns === 2 ? 'sm:grid-cols-2' : ''}`}>{children}</ol>
  </section>
);

/** One row of a ListPanel: rank, icon, name and a line of detail. */
export const ListRow = ({ to, rank, icon, name, detail }: { to: string; rank?: number; icon: ReactNode; name: string; detail?: string }) => (
  <li>
    <Link
      to={to}
      className="flex items-center gap-3 rounded-md px-2.5 py-2 transition-colors hover:bg-accent focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-ring"
    >
      {rank !== undefined && <span className="w-5 shrink-0 text-right font-mono text-xs text-muted-foreground">{rank}</span>}
      {icon}
      <span className="min-w-0 flex-1">
        <span className="block truncate text-sm font-medium text-foreground">{name}</span>
        {detail && <span className="block truncate text-xs text-muted-foreground">{detail}</span>}
      </span>
    </Link>
  </li>
);

/** A Microsoft Store chart as a ranked list of links to app pages. */
export const ChartSection = ({ id, title, chart, media, limit = 10, columns = 1, excludeId, fallback = null, whenVisible = false }: ChartSectionProps) => {
  // Until then the panel holds its place with placeholder rows.
  const [panelRef, inView] = useInView<HTMLElement>(whenVisible);
  const { data, isPending, isError } = useChart(chart, media, limit + 1, !whenVisible || inView);
  const { region } = useRegion();
  const exclude = excludeId?.toUpperCase();
  // Each app keeps its place in the chart: leaving one out must not renumber the rest.
  const apps = (data?.results ?? [])
    .map((app, i) => ({ app, rank: i + 1 }))
    .filter(({ app }) => app.productId.toUpperCase() !== exclude)
    .slice(0, limit);

  if (isError || (!isPending && apps.length === 0)) return <>{fallback}</>;

  return (
    <ListPanel id={id} title={title} meta={`Microsoft Store, ${marketName(region.market)}`} columns={columns} panelRef={panelRef}>
      {isPending
        ? Array.from({ length: Math.min(limit, 8) }, (_, i) => (
            <li key={i} className="flex items-center gap-3 px-2.5 py-2" aria-hidden="true">
              <Skeleton className="h-3 w-5" />
              <Skeleton className="h-9 w-9 rounded-md" />
              <div className="flex-1 space-y-1.5">
                <Skeleton className="h-3 w-2/3" />
                <Skeleton className="h-2.5 w-1/3" />
              </div>
            </li>
          ))
        : apps.map(({ app, rank }) => {
            const name = safeText(app.title, 80) ?? app.productId;
            const by = safeText(app.publisher ?? app.developer, 60);
            const price = safeText(app.displayPrice, 16);
            return (
              <ListRow
                key={app.productId}
                to={appPath(app.productId)}
                rank={rank}
                icon={<AppIcon src={app.thumbnail} size={36} className="rounded-md" />}
                name={name}
                detail={[by, price].filter(Boolean).join(' · ')}
              />
            );
          })}
    </ListPanel>
  );
};
