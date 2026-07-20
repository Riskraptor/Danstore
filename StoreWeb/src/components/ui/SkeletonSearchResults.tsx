import { Skeleton } from "./skeleton";

/**
 * Skeleton loader for search results grid
 * Shows a grid of loading cards to match the search results layout
 */
export const SkeletonSearchResults = ({ count = 6 }: { count?: number }) => {
  return (
    <div className="grid grid-cols-2 sm:grid-cols-3 md:grid-cols-4 lg:grid-cols-5 xl:grid-cols-6 gap-3">
      {Array.from({ length: count }).map((_, index) => (
        <div key={index} className="group rounded-xl border border-border bg-card p-2 flex flex-col">
          <div className="aspect-square rounded-lg bg-muted/50 overflow-hidden mb-3 relative p-2">
            <Skeleton className="h-full w-full" />
          </div>
          <div className="flex-1 min-w-0 space-y-1">
            <Skeleton className="h-4 w-3/4" />
            <Skeleton className="h-3 w-1/2" />
          </div>
          <div className="mt-3 grid grid-cols-2 gap-2">
            <Skeleton className="h-8" />
            <Skeleton className="h-8" />
          </div>
        </div>
      ))}
    </div>
  );
};

/**
 * Skeleton loader for package table rows
 */
export const SkeletonPackageTable = ({ rows = 3 }: { rows?: number }) => {
  return (
    <div className="rounded-xl border border-border bg-card overflow-hidden">
      <div className="overflow-x-auto">
        <table className="w-full text-sm">
          <thead className="border-b border-border bg-muted/30">
            <tr>
              <th className="px-4 py-2.5 text-left font-medium text-muted-foreground w-1/3">
                <Skeleton className="h-4 w-20" />
              </th>
              <th className="px-4 py-2.5 text-left font-medium text-muted-foreground w-20">
                <Skeleton className="h-4 w-12" />
              </th>
              <th className="px-4 py-2.5 text-left font-medium text-muted-foreground w-24">
                <Skeleton className="h-4 w-16" />
              </th>
              <th className="px-4 py-2.5 text-left font-medium text-muted-foreground w-32">
                <Skeleton className="h-4 w-20" />
              </th>
              <th className="px-4 py-2.5 text-left font-medium text-muted-foreground w-20">
                <Skeleton className="h-4 w-12" />
              </th>
              <th className="px-4 py-2.5 text-right font-medium text-muted-foreground w-32">
                <Skeleton className="h-4 w-16" />
              </th>
            </tr>
          </thead>
          <tbody className="divide-y divide-border">
            {Array.from({ length: rows }).map((_, index) => (
              <tr key={index} className="hover:bg-muted/20 transition-colors">
                <td className="px-4 py-2.5">
                  <Skeleton className="h-4 w-40" />
                </td>
                <td className="px-4 py-2.5">
                  <Skeleton className="h-4 w-16 mx-auto" />
                </td>
                <td className="px-4 py-2.5">
                  <Skeleton className="h-4 w-12 mx-auto" />
                </td>
                <td className="px-4 py-2.5">
                  <Skeleton className="h-4 w-24" />
                </td>
                <td className="px-4 py-2.5">
                  <Skeleton className="h-4 w-12 mx-auto" />
                </td>
                <td className="px-4 py-2.5">
                  <div className="flex items-center justify-end gap-1.5">
                    <Skeleton className="h-8 w-16" />
                    <Skeleton className="h-8 w-8 rounded" />
                  </div>
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
    </div>
  );
};

/**
 * Skeleton loader for product detail card
 */
export const SkeletonProductDetail = () => {
  return (
    <div className="max-w-2xl mx-auto rounded-xl border border-border bg-card overflow-hidden">
      <div className="h-40 relative overflow-hidden">
        <Skeleton className="w-full h-full" />
      </div>
      <div className="p-6 -mt-16 relative">
        <div className="flex gap-5">
          <div className="h-24 w-24 rounded-2xl bg-muted border border-border overflow-hidden flex-shrink-0 shadow-xl z-10">
            <Skeleton className="h-full w-full" />
          </div>
          <div className="flex-1 min-w-0 pt-8">
            <Skeleton className="h-6 w-3/4 mb-2" />
            <div className="flex flex-wrap items-center gap-x-4 gap-y-1 mt-1.5">
              <Skeleton className="h-4 w-20" />
              <Skeleton className="h-4 w-24" />
            </div>
          </div>
        </div>
        <div className="flex flex-wrap gap-2.5 mt-6">
          <Skeleton className="h-6 w-20 rounded-lg" />
          <Skeleton className="h-6 w-16 rounded-lg" />
          <Skeleton className="h-6 w-28 rounded-lg" />
        </div>
        <div className="mt-6 space-y-2">
          <Skeleton className="h-4 w-full" />
          <Skeleton className="h-4 w-5/6" />
          <Skeleton className="h-4 w-4/6" />
        </div>
      </div>
    </div>
  );
};

/**
 * Skeleton loader for conversion results
 */
export const SkeletonConvertResults = () => {
  return (
    <div className="max-w-2xl mx-auto rounded-xl border border-border bg-card overflow-hidden shadow-lg">
      <div className="bg-muted/50 px-6 py-4 border-b border-border flex items-center justify-between">
        <Skeleton className="h-4 w-32" />
        <Skeleton className="h-4 w-24" />
      </div>
      <div className="divide-y divide-border">
        {Array.from({ length: 4 }).map((_, index) => (
          <div key={index} className="flex items-center justify-between p-4">
            <div className="flex-1 min-w-0 pr-4">
              <Skeleton className="h-3 w-20 mb-1" />
              <Skeleton className="h-4 w-48" />
            </div>
            <Skeleton className="h-8 w-8 rounded" />
          </div>
        ))}
      </div>
    </div>
  );
};