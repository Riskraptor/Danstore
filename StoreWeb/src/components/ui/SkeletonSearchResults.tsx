import { cn } from '@/lib/utils';
import { Skeleton } from "./skeleton";

/** Placeholder for the search results grid; same shape as a result card. */
export const SkeletonSearchResults = ({ count = 6 }: { count?: number }) => (
  <div className="grid grid-cols-1 gap-4 md:grid-cols-2 xl:grid-cols-3" aria-hidden="true">
    {Array.from({ length: count }).map((_, index) => (
      <div key={index} className="flex gap-4 fluent-card p-4">
        <Skeleton className="h-[60px] w-[60px] shrink-0 rounded-lg" />
        <div className="flex-1 space-y-2 pt-0.5">
          <Skeleton className="h-4 w-3/4" />
          <Skeleton className="h-3 w-1/2" />
          <Skeleton className="h-3 w-1/3" />
          <div className="flex gap-3 pt-2">
            <Skeleton className="h-5 w-14" />
            <Skeleton className="h-5 w-20" />
          </div>
        </div>
      </div>
    ))}
  </div>
);

/** Placeholder for the package list: a header and a group of file rows. */
export const SkeletonPackageTable = ({ rows = 3 }: { rows?: number }) => (
  <div className="space-y-4" aria-hidden="true">
    <div className="flex items-center gap-3 fluent-card p-4">
      <Skeleton className="h-12 w-12 rounded-lg" />
      <div className="flex-1 space-y-2">
        <Skeleton className="h-4 w-48" />
        <Skeleton className="h-3 w-72 max-w-full" />
      </div>
    </div>
    <div className="overflow-hidden fluent-card">
      <div className="border-b border-border px-4 py-3">
        <Skeleton className="h-4 w-24" />
      </div>
      <div className="divide-y divide-border">
        {Array.from({ length: rows }).map((_, index) => (
          <div key={index} className="flex items-center gap-3 px-4 py-3.5">
            <Skeleton className="h-4 w-4 rounded-[4px]" />
            <div className="flex-1 space-y-2">
              <Skeleton className="h-3.5 w-2/5" />
              <Skeleton className="h-3 w-1/3" />
            </div>
            <Skeleton className="h-8 w-24" />
          </div>
        ))}
      </div>
    </div>
  </div>
);

/**
 * Placeholder for an app's details, in the shape of the page that replaces
 * it: on an app's own page (wide) the hero beside the sections on large
 * screens, otherwise one column.
 */
export const SkeletonProductDetail = ({ wide = false }: { wide?: boolean }) => (
  <div className={cn('grid items-start gap-6', wide && 'lg:grid-cols-[minmax(300px,340px)_minmax(0,1fr)] lg:gap-8')} aria-hidden="true">
    <div className="fluent-card p-5 sm:p-6">
      <div className={cn('flex items-start gap-4 sm:gap-5', wide && 'lg:flex-col lg:gap-4')}>
        <Skeleton className="h-[88px] w-[88px] shrink-0 rounded-xl" />
        <div className="w-full flex-1 space-y-2.5 pt-1">
          <Skeleton className="h-7 w-2/3" />
          <Skeleton className="h-3.5 w-1/3" />
          <Skeleton className="h-3.5 w-1/2" />
        </div>
      </div>
      <div className="mt-5 flex flex-wrap gap-2">
        <Skeleton className={cn('h-10 basis-full sm:w-40 sm:basis-auto', wide && 'lg:basis-full')} />
        <Skeleton className="h-10 flex-1 sm:w-32 sm:flex-none" />
        <Skeleton className="h-10 w-24" />
        <Skeleton className="h-10 w-10" />
      </div>
    </div>
    <div className="min-w-0 space-y-6">
      <div>
        <Skeleton className="h-5 w-32" />
        <div className="mt-3 flex gap-3 overflow-hidden">
          <Skeleton className="h-40 w-72 shrink-0 rounded-md sm:h-52 sm:w-96" />
          <Skeleton className="h-40 w-72 shrink-0 rounded-md sm:h-52 sm:w-96" />
        </div>
      </div>
      <div className="fluent-card space-y-2 p-5 sm:p-6">
        <Skeleton className="mb-4 h-5 w-32" />
        <Skeleton className="h-3.5 w-full" />
        <Skeleton className="h-3.5 w-5/6" />
        <Skeleton className="h-3.5 w-4/6" />
      </div>
    </div>
  </div>
);

/** Placeholder for conversion results. */
export const SkeletonConvertResults = () => (
  <div className="max-w-3xl overflow-hidden fluent-card" aria-hidden="true">
    <div className="border-b border-border px-4 py-3.5">
      <Skeleton className="h-4 w-40" />
    </div>
    <div className="divide-y divide-border">
      {Array.from({ length: 4 }).map((_, i) => (
        <div key={i} className="space-y-2 px-4 py-3.5">
          <Skeleton className="h-3 w-28" />
          <Skeleton className="h-4 w-64 max-w-full" />
        </div>
      ))}
    </div>
  </div>
);
