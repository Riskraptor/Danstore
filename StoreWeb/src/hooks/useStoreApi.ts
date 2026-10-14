import { useInfiniteQuery, useQuery } from '@tanstack/react-query';
import * as api from '../services/api';
import type { IdType, Environment, PackageFamily } from '../services/api';

/** Store search, one page at a time ("Load more" fetches the next cursor). */
export const useSearch = (
  query: string,
  environment?: Environment,
  packageFamily?: PackageFamily
) => {
  return useInfiniteQuery({
    queryKey: ['search', query, environment, packageFamily],
    queryFn: ({ pageParam }) => api.searchProducts(query, environment, packageFamily, pageParam),
    initialPageParam: null as string | null,
    getNextPageParam: (last) => last.nextCursor ?? null,
    enabled: query.length > 0,
    staleTime: 30 * 60 * 1000,
    retry: 2,
  });
};

/** Product details for one lookup (null = nothing requested yet). */
export const useProductDetails = (request: LookupRequest | null) => {
  return useQuery({
    queryKey: ['product', request?.id, request?.type, request?.environment],
    queryFn: () => api.getProduct(request!.id, request!.type, request!.environment),
    enabled: !!request?.id,
    staleTime: 30 * 60 * 1000,
    refetchOnWindowFocus: false,
    retry: (failureCount, error) => failureCount < 1 && [502, 503, 504].includes(statusOf(error) ?? 0),
  });
};

export interface LookupRequest {
  id: string;
  type: IdType;
  environment: Environment;
}

const statusOf = (error: unknown): number | undefined =>
  (error as { response?: { status?: number }; status?: number } | null)?.response?.status ??
  (error as { status?: number } | null)?.status;

/**
 * Packages for one lookup (null = nothing requested yet). Microsoft's links
 * expire within minutes, so results are treated as stale after one minute
 * and dropped from memory soon after; the page offers a refresh when they
 * expire. Lookups are slow upstream, so only a gateway failure (the backend
 * waking up) is retried, once.
 */
export const usePackages = (request: LookupRequest | null) => {
  return useQuery({
    queryKey: ['packages', request?.id, request?.type, request?.environment],
    queryFn: () => api.getPackages(request!.id, request!.type, request!.environment),
    enabled: !!request?.id,
    staleTime: 60 * 1000,
    gcTime: 10 * 60 * 1000,
    refetchOnWindowFocus: false,
    retry: (failureCount, error) => failureCount < 1 && [502, 503, 504].includes(statusOf(error) ?? 0),
  });
};

export const useAddons = (id: string, enabled: boolean = true, environment?: Environment) => {
  return useQuery({
    queryKey: ['addons', id, environment],
    queryFn: () => api.getAddons(id, environment),
    enabled: enabled && !!id,
    staleTime: 60 * 60 * 1000,
    retry: 2,
  });
};

/** Identifier conversion for one lookup (null = nothing requested yet). */
export const useConvert = (request: Omit<LookupRequest, 'environment'> | null) => {
  return useQuery({
    queryKey: ['convert', request?.id, request?.type],
    queryFn: () => api.convertId(request!.id, request!.type),
    enabled: !!request?.id,
    staleTime: 60 * 60 * 1000,
    refetchOnWindowFocus: false,
    retry: (failureCount, error) => failureCount < 1 && [502, 503, 504].includes(statusOf(error) ?? 0),
  });
};

export const useDonationConfig = () => {
  return useQuery({
    queryKey: ['donation-config'],
    queryFn: () => api.getDonationConfig(),
    // The backend can cold-start (~30-60s on Render's free tier), so retry
    // generously with backoff instead of surfacing a scary error right away.
    staleTime: 10 * 60 * 1000,
    gcTime: 60 * 60 * 1000,
    retry: 3,
    retryDelay: (attempt) => Math.min(2000 * 2 ** attempt, 15000),
    refetchOnWindowFocus: false,
  });
};

/**
 * The verified supporter feed. While a visitor is paying on Ko-fi the donate
 * page polls this (with `since` = when the page opened) so the moment the
 * webhook confirms the payment, the page can say thank you.
 */
export const useDonationSupporters = (
  since?: string,
  options: { enabled?: boolean; refetchInterval?: number | false } = {}
) => {
  return useQuery({
    queryKey: ['donation-supporters', since ?? null],
    queryFn: () => api.getDonationSupporters(since),
    enabled: options.enabled ?? true,
    staleTime: 5 * 1000,
    refetchInterval: options.refetchInterval ?? false,
    refetchIntervalInBackground: false,
    refetchOnWindowFocus: true,
    retry: 2,
    retryDelay: (attempt) => Math.min(2000 * 2 ** attempt, 15000),
  });
};
