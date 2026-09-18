import axios from 'axios';
import { isRateLimited, rateLimitRemainingSeconds, setRateLimited } from '@/lib/rateLimit';

/** Thrown locally when a request is blocked by an active rate-limit window. */
export class RateLimitedError extends Error {
  readonly status = 429;
  readonly retryAfter: number;
  constructor(retryAfter: number) {
    super('Rate limit reached');
    this.name = 'RateLimitedError';
    this.retryAfter = retryAfter;
  }
}

// Helper to ensure correct API URL format
const getBaseUrl = () => {
  // Always use relative path to route through Vercel/Vite proxy
  // This hides the actual backend URL from the client
  return '/api';
};

const API_BASE = getBaseUrl();

const api = axios.create({
  baseURL: API_BASE,
  timeout: 60000,
});

// ============================================
// Error helpers
// ============================================

export interface ApiErrorShape {
  message?: string;
  error?: string;
  retryAfter?: number;
  status?: number;
}

/**
 * Extracts a typed error description from an unknown thrown value.
 * Use this instead of `(error as any)?.response?...` throughout the UI.
 */
export const getApiError = (err: unknown): ApiErrorShape => {
  if (err instanceof RateLimitedError) {
    return {
      status: 429,
      message: 'You have reached the request limit. Please wait before trying again.',
      retryAfter: err.retryAfter,
    };
  }
  if (axios.isAxiosError(err)) {
    const data = err.response?.data as { message?: string; error?: string; retryAfter?: number } | undefined;
    const status = err.response?.status;
    // Never surface raw 5xx server messages to users — they can contain
    // internal details (config, infrastructure) that mean nothing to a
    // visitor and shouldn't leak. Show a friendly, actionable line instead.
    if (status !== undefined && status >= 500) {
      return {
        status,
        message: 'The server is temporarily unavailable — please try again in a moment.',
        error: data?.error,
        retryAfter: data?.retryAfter,
      };
    }
    return {
      status,
      message: data?.message ?? err.message,
      error: data?.error,
      retryAfter: data?.retryAfter,
    };
  }
  if (err instanceof Error) {
    return { message: err.message };
  }
  return { message: 'Unknown error' };
};

// While the server's rate-limit window is still open, fail fast instead of
// sending a request that is certain to be rejected. This stops a burst of
// retries from each producing its own error, and keeps the countdown honest.
// The server remains the enforcement point; this only avoids pointless traffic.
api.interceptors.request.use((config) => {
  if (isRateLimited()) {
    const retryAfter = rateLimitRemainingSeconds();
    return Promise.reject(
      new RateLimitedError(retryAfter)
    ) as unknown as typeof config;
  }
  return config;
});

// Global Error Handler
api.interceptors.response.use(
  (response) => response,
  (error) => {
    if (axios.isAxiosError(error) && error.response?.status === 429) {
      const data = error.response.data as { retryAfter?: number } | undefined;
      setRateLimited(data?.retryAfter ?? 60);
    }
    return Promise.reject(error);
  }
);

// ============================================
// TYPE DEFINITIONS
// ============================================

export type IdType =
  | 'url'
  | 'ProductId'
  | 'PackageFamilyName'
  | 'ContentId'
  | 'XboxTitleId'
  | 'LegacyXboxProductId'
  | 'LegacyWindowsStoreProductId'
  | 'LegacyWindowsPhoneProductId';

export type Environment =
  | 'Production'
  | 'Int'
  | 'Xbox'
  | 'XboxInt'
  | 'Dev'
  | 'OneP'
  | 'OnePInt';

export type DeviceFamily = 'Desktop' | 'Xbox' | 'Mobile' | 'HoloLens' | 'Team' | 'IoT';
export type PackageFamily = 'Desktop' | 'Mobile' | 'Xbox' | 'ServerCore' | 'IoTCore' | 'HoloLens' | 'Andromeda' | 'Universal' | 'WCOS';

export interface SearchResult {
  productId: string;
  title: string;
  developer?: string;
  publisher?: string;
  thumbnail?: string;
  productKind?: string;
  description?: string;
  shortDescription?: string;
  averageRating?: number;
  ratingCount?: number;
}

export interface SearchResponse {
  totalResults: number;
  results: SearchResult[];
}

export interface ProductImage {
  purpose: string;
  url: string;
  width?: number;
  height?: number;
}

export interface Product {
  found: boolean;
  productId: string;
  title?: string;
  description?: string;
  shortDescription?: string;
  developer?: string;
  publisher?: string;
  releaseDate?: string;
  minimumAge?: number;
  productKind?: string;
  rating?: number;
  ratingCount?: number;
  images?: ProductImage[];
  heroImage?: string;
  logoImage?: string;
  posterImage?: string;
  boxArtImage?: string;
  hasAddons?: boolean;
  categories?: string[];
  price?: string;
  currencyCode?: string;
  // Extended Details
  lastModified?: string;
  productType?: string;
  isMicrosoftProduct?: boolean;
  packageFamilyName?: string;
  wuCategoryId?: string;
  contentId?: string;
  skuId?: string;
  validationData?: {
    PassedValidation: boolean;
    RevisionId: string;
    ValidationResultUri: string;
  };
  alternateIds?: {
    type: string;
    value: string;
  }[];
}

export interface Package {
  name: string;
  fileName?: string;
  type: string;
  version?: string;
  architecture?: string;
  url?: string;
  updateId?: string;
  /** Windows Update resource identifier, returned alongside updateId. */
  resourceId?: string;
  size?: number;
  /**
   * File digest as published by Microsoft's update service. The service does
   * not return which hash algorithm produced it, so the UI must not label it
   * as SHA-256 (or any specific algorithm).
   */
  digest?: string;
}

export interface PackagesResponse {
  productId: string;
  name?: string; // Product name if available
  totalPackages: number;
  packages: Package[];
}

export interface Addon {
  productId: string;
  title: string;
  type: string;
  thumbnail?: string;
  price?: string;
}

export interface AddonsResponse {
  productId: string;
  totalAddons: number;
  addons: Addon[];
}

export interface ConvertResponse {
  productId: string;
  packageFamilyName?: string;
  title?: string;
  productKind?: string;
  contentId?: string;
  alternateIds?: { type: string; value: string }[];
  wuCategoryId?: string;
}

// ----- Donations (Ko-fi) -----
// Payments happen on ko-fi.com; the backend learns about them through
// Ko-fi's webhook and exposes read-only, verified data here.

export interface DonationMilestone {
  /** In `DonationConfigResponse.currency`. */
  amount: number;
  title: string;
  description: string;
  icon?: string | null;
}

export interface DonationGoal {
  amount: number;
  title: string;
}

export interface KofiLinks {
  username: string;
  /** https://ko-fi.com/<username> */
  url: string;
  /** Ko-fi's embeddable payment panel (iframe src). */
  embedUrl: string;
  buttonImageUrl?: string | null;
}

export interface DonationConfigResponse {
  enabled: boolean;
  provider: 'kofi';
  kofi: KofiLinks | null;
  /** ISO-4217 code the goal/milestones are measured in. */
  currency: string;
  /** True when the Ko-fi webhook is configured, so payments confirm live. */
  liveConfirmation: boolean;
  goal: DonationGoal | null;
  milestones: DonationMilestone[];
  customMessage?: string | null;
}

export type DonationKind = 'Donation' | 'Subscription' | 'ShopOrder' | 'Commission';

export interface DonationSupporter {
  name: string;
  amount: number;
  currency: string;
  message?: string | null;
  type: DonationKind;
  tierName?: string | null;
  isSubscription: boolean;
  isFirstSubscriptionPayment: boolean;
  atUtc: string;
  timeAgo: string;
}

export interface DonationSupportersResponse {
  serverTimeUtc: string;
  currency: string;
  liveConfirmation: boolean;
  totals: {
    count: number;
    supporterCount: number;
    subscriptionCount: number;
    /** Verified total in `currency`. */
    raised: number;
    byCurrency: { currency: string; amount: number; count: number }[];
    firstAtUtc?: string | null;
    latestAtUtc?: string | null;
  };
  goal: (DonationGoal & { raised: number; percent: number; reached: boolean }) | null;
  /** Supporters who opted in to being shown publicly, newest first. */
  recent: DonationSupporter[];
  /** Only present when `since` was sent: payments confirmed after it. */
  newSince: { count: number; entries: DonationSupporter[] } | null;
}

// ============================================
// API FUNCTIONS
// ============================================

/**
 * Search products in Microsoft Store
 */
export const searchProducts = async (
  query: string,
  environment?: Environment,
  packageFamily?: PackageFamily
): Promise<SearchResponse> => {
  const { data } = await api.get('/search', {
    params: { query, environment, packageFamily }
  });
  return data;
};

/**
 * Get product details by ID
 */
export const getProduct = async (
  id: string,
  type?: IdType,
  environment?: Environment
): Promise<Product> => {
  const { data } = await api.get('/query', {
    params: { id, type, environment }
  });
  return data;
};

/**
 * Get downloadable packages for a product
 */
export const getPackages = async (
  id: string,
  type: IdType = 'ProductId',
  environment: Environment = 'Production'
): Promise<PackagesResponse> => {
  const { data } = await api.get('/packages', {
    params: { id, type, environment }
  });
  return data;
};

/**
 * Get addons/DLCs for a product
 */
export const getAddons = async (id: string): Promise<AddonsResponse> => {
  const { data } = await api.get('/addons', {
    params: { id }
  });
  return data;
};

/**
 * Convert between different ID types
 */
export const convertId = async (
  id: string,
  type: IdType = 'ProductId'
): Promise<ConvertResponse> => {
  const { data } = await api.get('/convert', {
    params: { id, type }
  });
  return data;
};

export const getDonationConfig = async (): Promise<DonationConfigResponse> => {
  const { data } = await api.get('/donate');
  return data;
};

/**
 * Verified totals, goal progress and the public supporter wall. Pass the
 * ISO timestamp of when the page opened as `since` to learn about payments
 * Ko-fi confirmed after that moment.
 */
export const getDonationSupporters = async (
  since?: string,
  limit = 12
): Promise<DonationSupportersResponse> => {
  const { data } = await api.get('/donate/supporters', {
    params: { since, limit },
  });
  return data;
};

// ============================================
// CONSTANTS
// ============================================

export const ID_TYPES: { id: IdType; label: string; placeholder: string }[] = [
  { id: 'url', label: 'URL (link)', placeholder: 'https://www.microsoft.com/store/apps/9wzdncrfj3tj' },
  { id: 'ProductId', label: 'Product ID', placeholder: '9wzdncrfj3tj' },
  { id: 'PackageFamilyName', label: 'Package Family Name', placeholder: 'Microsoft.Netflix_8wekyb3d8bbwe' },
  { id: 'ContentId', label: 'Content ID', placeholder: 'a]b]c]d' },
  { id: 'XboxTitleId', label: 'Xbox Title ID', placeholder: '1234567890' },
  { id: 'LegacyXboxProductId', label: 'Legacy Xbox Product ID', placeholder: '12345678-1234-1234-1234-123456789012' },
  { id: 'LegacyWindowsStoreProductId', label: 'Legacy Windows Store Product ID', placeholder: '12345678-1234-1234-1234-123456789012' },
  { id: 'LegacyWindowsPhoneProductId', label: 'Legacy Windows Phone Product ID', placeholder: '12345678-1234-1234-1234-123456789012' },
];

export const ENVIRONMENTS: { id: Environment; label: string; description: string }[] = [
  { id: 'Production', label: 'Production', description: 'Live Microsoft Store' },
  { id: 'Int', label: 'Int', description: 'Integration environment' },
  { id: 'Xbox', label: 'Xbox', description: 'Xbox Store' },
  { id: 'XboxInt', label: 'Xbox Int', description: 'Xbox Integration' },
  { id: 'Dev', label: 'Dev', description: 'Development environment' },
  { id: 'OneP', label: 'One P', description: 'First Party' },
  { id: 'OnePInt', label: 'One P Int', description: 'First Party Integration' },
];

export const DEVICE_FAMILIES: { id: DeviceFamily; label: string; icon: string }[] = [
  { id: 'Desktop', label: 'Desktop', icon: 'Monitor' },
  { id: 'Xbox', label: 'Xbox', icon: 'Gamepad2' },
  { id: 'Mobile', label: 'Mobile', icon: 'Smartphone' },
  { id: 'HoloLens', label: 'HoloLens', icon: 'Glasses' },
  { id: 'Team', label: 'Team', icon: 'Users' },
  { id: 'IoT', label: 'IoT', icon: 'Cpu' },
];

export const PACKAGE_FAMILIES: { id: PackageFamily; label: string }[] = [
  { id: 'Desktop', label: 'Desktop' },
  { id: 'Mobile', label: 'Mobile' },
  { id: 'Xbox', label: 'Xbox' },
  { id: 'ServerCore', label: 'ServerCore' },
  { id: 'IoTCore', label: 'IoTCore' },
  { id: 'HoloLens', label: 'HoloLens' },
  { id: 'Andromeda', label: 'Andromeda' },
  { id: 'Universal', label: 'Universal' },
  { id: 'WCOS', label: 'WCOS' },
];

// ============================================
// POWER UPGRADE: Multi-Market Support
// ============================================

export type Market =
  | 'US' | 'GB' | 'CA' | 'AU' | 'NZ'  // English-speaking
  | 'DE' | 'AT' | 'CH'                 // German-speaking
  | 'FR' | 'BE'                        // French-speaking
  | 'ES' | 'MX' | 'AR'                 // Spanish-speaking
  | 'IT' | 'PT' | 'BR'                 // Romance languages
  | 'NL' | 'PL' | 'RU' | 'TR'          // Other European
  | 'JP' | 'KR' | 'CN' | 'TW' | 'HK'   // Asian markets
  | 'IN' | 'ID' | 'TH' | 'SG' | 'MY'   // South/Southeast Asian
  | 'SA' | 'AE' | 'IL';                // Middle East

export type Language =
  | 'en' | 'de' | 'fr' | 'es' | 'it' | 'pt'
  | 'nl' | 'pl' | 'ru' | 'tr'
  | 'ja' | 'ko' | 'zh' | 'ar' | 'he'
  | 'hi' | 'th' | 'id' | 'ms';

export const MARKETS: { id: Market; label: string; flag: string }[] = [
  { id: 'US', label: 'United States', flag: '🇺🇸' },
  { id: 'GB', label: 'United Kingdom', flag: '🇬🇧' },
  { id: 'CA', label: 'Canada', flag: '🇨🇦' },
  { id: 'AU', label: 'Australia', flag: '🇦🇺' },
  { id: 'DE', label: 'Germany', flag: '🇩🇪' },
  { id: 'FR', label: 'France', flag: '🇫🇷' },
  { id: 'ES', label: 'Spain', flag: '🇪🇸' },
  { id: 'IT', label: 'Italy', flag: '🇮🇹' },
  { id: 'NL', label: 'Netherlands', flag: '🇳🇱' },
  { id: 'JP', label: 'Japan', flag: '🇯🇵' },
  { id: 'KR', label: 'South Korea', flag: '🇰🇷' },
  { id: 'CN', label: 'China', flag: '🇨🇳' },
  { id: 'TW', label: 'Taiwan', flag: '🇹🇼' },
  { id: 'BR', label: 'Brazil', flag: '🇧🇷' },
  { id: 'MX', label: 'Mexico', flag: '🇲🇽' },
  { id: 'IN', label: 'India', flag: '🇮🇳' },
  { id: 'RU', label: 'Russia', flag: '🇷🇺' },
  { id: 'PL', label: 'Poland', flag: '🇵🇱' },
  { id: 'TR', label: 'Turkey', flag: '🇹🇷' },
  { id: 'SA', label: 'Saudi Arabia', flag: '🇸🇦' },
  { id: 'AE', label: 'UAE', flag: '🇦🇪' },
  { id: 'SG', label: 'Singapore', flag: '🇸🇬' },
];

export const LANGUAGES: { id: Language; label: string }[] = [
  { id: 'en', label: 'English' },
  { id: 'de', label: 'Deutsch' },
  { id: 'fr', label: 'Français' },
  { id: 'es', label: 'Español' },
  { id: 'it', label: 'Italiano' },
  { id: 'pt', label: 'Português' },
  { id: 'nl', label: 'Nederlands' },
  { id: 'pl', label: 'Polski' },
  { id: 'ru', label: 'Русский' },
  { id: 'tr', label: 'Türkçe' },
  { id: 'ja', label: '日本語' },
  { id: 'ko', label: '한국어' },
  { id: 'zh', label: '中文' },
  { id: 'ar', label: 'العربية' },
  { id: 'hi', label: 'हिन्दी' },
  { id: 'th', label: 'ไทย' },
];
