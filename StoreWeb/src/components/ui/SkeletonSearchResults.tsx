import { Skeleton } from "./skeleton";

/** Placeholder for the search results grid; same shape as a result card. */
export const SkeletonSearchResults = ({ count = 6 }: { count?: number }) => (
  <div className="grid grid-cols-1 gap-4 md:grid-cols-2 xl:grid-cols-3" aria-hidden="true">
    {Array.from({ length: count }).map((_, index) => (
      <div key={index} className="flex gap-4 rounded-lg border border-border bg-card p-4">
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
    <div className="flex items-center gap-3 rounded-lg border border-border bg-card p-4">
      <Skeleton className="h-12 w-12 rounded-lg" />
      <div className="flex-1 space-y-2">
        <Skeleton className="h-4 w-48" />
        <Skeleton className="h-3 w-72 max-w-full" />
      </div>
    </div>
    <div className="overflow-hidden rounded-lg border border-border bg-card">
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

/** Placeholder for an app's details. */
export const SkeletonProductDetail = () => (
  <div className="space-y-4" aria-hidden="true">
    <div className="rounded-lg border border-border bg-card p-5 sm:p-6">
      <div className="flex gap-5">
        <Skeleton className="h-20 w-20 shrink-0 rounded-xl" />
        <div className="flex-1 space-y-2.5 pt-1">
          <Skeleton className="h-6 w-2/3" />
          <Skeleton className="h-3.5 w-1/3" />
          <Skeleton className="h-3.5 w-1/2" />
        </div>
      </div>
      <div className="mt-6 flex gap-2">
        <Skeleton className="h-9 w-32" />
        <Skeleton className="h-9 w-36" />
      </div>
      <div className="mt-6 space-y-2">
        <Skeleton className="h-3.5 w-full" />
        <Skeleton className="h-3.5 w-5/6" />
        <Skeleton className="h-3.5 w-4/6" />
      </div>
    </div>
    <div className="rounded-lg border border-border bg-card p-5">
      <Skeleton className="h-4 w-40" />
      <Skeleton className="mt-4 h-10 w-full" />
    </div>
  </div>
);

/** Placeholder for conversion results. */
export const SkeletonConvertResults = () => (
  <div className="max-w-3xl overflow-hidden rounded-lg border border-border bg-card" aria-hidden="true">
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
