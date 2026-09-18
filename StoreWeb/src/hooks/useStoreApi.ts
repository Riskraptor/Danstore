import { useQuery, useMutation } from '@tanstack/react-query';
import * as api from '../services/api';
import type { DeviceFamily, IdType, Environment, PackageFamily } from '../services/api';

export const useSearch = (
  query: string,
  environment?: Environment,
  packageFamily?: PackageFamily
) => {
  return useQuery({
    queryKey: ['search', query, environment, packageFamily],
    queryFn: () => api.searchProducts(query, environment, packageFamily),
    enabled: query.length > 0,
    staleTime: 30 * 60 * 1000,
    retry: 2,
  });
};

export const useProduct = (id: string, enabled: boolean = true) => {
  return useQuery({
    queryKey: ['product', id],
    queryFn: () => api.getProduct(id),
    enabled: enabled && !!id,
    staleTime: 60 * 60 * 1000,
    retry: 2,
  });
};

export const usePackages = (id: string, type: IdType, environment: Environment, enabled: boolean = false) => {
  return useQuery({
    queryKey: ['packages', id, type, environment],
    queryFn: () => api.getPackages(id, type, environment),
    enabled: enabled && !!id,
    staleTime: 60 * 60 * 1000,
    retry: 2,
  });
};

export const useAddons = (id: string, enabled: boolean = true) => {
  return useQuery({
    queryKey: ['addons', id],
    queryFn: () => api.getAddons(id),
    enabled: enabled && !!id,
    staleTime: 60 * 60 * 1000,
    retry: 2,
  });
};

export const useConvert = (id: string, type: IdType, enabled: boolean = false) => {
  return useQuery({
    queryKey: ['convert', id, type],
    queryFn: () => api.convertId(id, type),
    enabled: enabled && !!id,
    staleTime: 60 * 60 * 1000,
    retry: 2,
  });
};

// Mutation hooks for imperative calls
export const usePackagesMutation = () => {
  return useMutation({
    mutationFn: ({ id, type, environment }: { id: string; type: IdType; environment: Environment }) =>
      api.getPackages(id, type, environment),
  });
};

export const useConvertMutation = () => {
  return useMutation({
    mutationFn: ({ id, type }: { id: string; type: IdType }) =>
      api.convertId(id, type),
  });
};

export const useProductMutation = () => {
  return useMutation({
    mutationFn: ({ id, type, environment }: { id: string; type?: IdType; environment?: Environment }) =>
      api.getProduct(id, type, environment),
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
