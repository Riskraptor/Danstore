import { isRateLimited, rateLimitRemainingSeconds, setRateLimited } from '@/lib/rateLimit';
import type { Region } from '@/lib/region';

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

/**
 * A request that failed: the server answered with an error status, or no
 * answer came (offline, timed out). `response` has the same shape the UI
 * already reads (`error.response?.status`, `error.response?.data`).
 */
export class ApiError extends Error {
  readonly response?: { status: number; data: unknown };
  constructor(message: string, response?: { status: number; data: unknown }) {
    super(message);
    this.name = 'ApiError';
    this.response = response;
  }
}

// Always a relative path, so requests go through the Vercel/Vite proxy and
// the backend's own address stays hidden.
const API_BASE = '/api';
const TIMEOUT_MS = 60000;

type Params = Record<string, string | number | boolean | null | undefined>;

/** `/api<path>?<params>`, leaving out empty values. */
export const apiUrl = (path: string, params: Params = {}) => {
  const query = new URLSearchParams();
  for (const [key, value] of Object.entries(params)) {
    if (value !== undefined && value !== null) query.append(key, String(value));
  }
  const qs = query.toString();
  return `${API_BASE}${path}${qs ? `?${qs}` : ''}`;
};

/** The body as JSON when it is JSON, otherwise as text. */
const readBody = async (res: Response): Promise<unknown> => {
  const text = await res.text();
  if (!text) return undefined;
  try {
    return JSON.parse(text);
  } catch {
    return text;
  }
};

/**
 * GET a JSON endpoint. While the server's rate-limit window is still open it
 * fails fast instead of sending a request that is certain to be rejected:
 * this stops a burst of retries from each producing its own error and keeps
 * the countdown honest. The server remains the enforcement point.
 */
const get = async <T,>(path: string, params?: Params): Promise<T> => {
  if (isRateLimited()) throw new RateLimitedError(rateLimitRemainingSeconds());

  const controller = new AbortController();
  const timer = setTimeout(() => controller.abort(), TIMEOUT_MS);
  let res: Response;
  try {
    res = await fetch(apiUrl(path, params), { headers: { Accept: 'application/json' }, signal: controller.signal });
  } catch {
    throw new ApiError(controller.signal.aborted ? `timeout of ${TIMEOUT_MS}ms exceeded` : 'Network Error');
  } finally {
    clearTimeout(timer);
  }

  const data = await readBody(res).catch(() => undefined);
  if (!res.ok) {
    if (res.status === 429) {
      setRateLimited((data as { retryAfter?: number } | undefined)?.retryAfter ?? 60);
    }
    throw new ApiError(`Request failed with status code ${res.status}`, { status: res.status, data });
  }
  return data as T;
};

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
  if (err instanceof ApiError) {
    const data = (typeof err.response?.data === 'object' ? err.response.data : undefined) as
      | { message?: string; error?: string; retryAfter?: number }
      | undefined;
    const status = err.response?.status;
    // Never surface raw 5xx server messages to users: they can contain
    // internal details (config, infrastructure) that mean nothing to a
    // visitor and shouldn't leak. Show a friendly, actionable line instead.
    if (status !== undefined && status >= 500) {
      return {
        status,
        message: 'The server is temporarily unavailable. Please try again in a moment.',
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

export type PackageFamily = 'Desktop' | 'Mobile' | 'Xbox' | 'ServerCore' | 'IoTCore' | 'HoloLens' | 'Andromeda' | 'Universal' | 'WCOS';

export interface SearchResult {
  productId: string;
  title: string;
  developer?: string;
  publisher?: string;
  thumbnail?: string;
  productKind?: string;
  description?: string;
  packageFamilyName?: string;
  averageRating?: number | null;
  /** Count as Microsoft formats it on search cards ("8K") or a plain number. */
  ratingCount?: string | number | null;
  price?: number | null;
  displayPrice?: string | null;
  categories?: string[];
  /** Win32 (XP...) Store app: distributed as the publisher's installer, not MSIX. */
  isWin32?: boolean;
}

export interface SearchResponse {
  totalResults: number;
  results: SearchResult[];
  /** Pass back as `cursor` to load the next page (storefront search only). */
  nextCursor?: string | null;
  source?: 'storefront' | 'displaycatalog';
}

export type ChartId = 'top-free' | 'top-grossing' | 'trending';
export type ChartMedia = 'apps' | 'games';

export interface ChartResponse {
  chart: ChartId;
  media: ChartMedia;
  totalResults: number;
  /** Chart entries in chart order, in the same shape as search results. */
  results: SearchResult[];
}

export interface ProductImage {
  purpose: string;
  url: string;
  width?: number;
  height?: number;
}

/**
 * A trailer, numbered by its place in the list (from 1) as the Windows app
 * numbers it: /watch/{productId}/{n} plays trailer n.
 */
export interface ProductTrailer {
  /** The Store's title for it: often a long description of the picture. */
  title: string;
  /** Its picture. */
  image: string;
  width?: number | null;
  height?: number | null;
  /** The HLS playlist (.m3u8) browsers play. */
  hls: string;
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
  /** Always a list from the backend (empty when there are none); missing from older answers. */
  trailers?: ProductTrailer[];
  heroImage?: string;
  logoImage?: string;
  posterImage?: string;
  boxArtImage?: string;
  hasAddons?: boolean;
  category?: string | null;
  price?: { amount: number; currency?: string | null } | null;
  displayPrice?: string | null;
  architectures?: string[];
  capabilities?: string[];
  /** Lowest Windows version the current package supports, e.g. "10.0.19041.0". */
  minWindowsVersion?: string | null;
  platform?: string | null;
  downloadSize?: number | null;
  installSize?: number | null;
  /** Full name of the newest published package. */
  currentPackage?: string | null;
  lastUpdated?: string | null;
  websiteUrl?: string | null;
  supportUrl?: string | null;
  privacyUrl?: string | null;
  isWin32?: boolean;
  /** The colour the Store tints the app's page with: "#RRGGBB", nearly always "#FFFFFF" (none). */
  backgroundColor?: string | null;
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
  /** Package identity name, e.g. "Microsoft.VCLibs.140.00.UWPDesktop". */
  name: string;
  /** What the file should be saved as (the CDN serves it under a GUID). */
  fileName?: string;
  /** File type: "appx", "msixbundle", ... or an installer type for Win32 apps. */
  type: string;
  version?: string;
  architecture?: string;
  url?: string;
  updateId?: string;
  /** Windows Update resource identifier, returned alongside updateId. */
  resourceId?: string;
  size?: number;
  /** File digest as published by Microsoft (base64 for Windows Update files). */
  digest?: string;
  /** Algorithm of the digest as reported by Microsoft ("SHA1", "SHA256"); absent when unreported. */
  digestAlgorithm?: string | null;
  /** The digest as lower-case hex: the form Get-FileHash prints. */
  digestHex?: string | null;
  revisionNumber?: string | null;
  /** When Microsoft last modified the file (ISO). */
  modified?: string | null;
  /** Framework dependency (VCLibs, UI.Xaml, .NET Native ...). */
  isFramework?: boolean;
  isBundle?: boolean;
  /** Architectures of the packages inside a bundle. */
  bundledArchitectures?: string[];
  minWindowsVersion?: string | null;
  /** When this signed link stops working (ISO). */
  expiresAt?: string | null;
  // Win32 installers only
  installerType?: string | null;
  scope?: string | null;
  locale?: string | null;
  silentSwitch?: string | null;
}

export interface PackagesResponse {
  productId: string;
  name?: string;
  packageFamilyName?: string | null;
  /** Identity name of the app itself, to tell it apart from its dependencies. */
  mainPackageName?: string | null;
  logoImage?: string | null;
  /** "windowsupdate" for MSIX packages, "storefront" for Win32 installers. */
  source?: 'windowsupdate' | 'storefront';
  generatedAt?: string;
  /** Earliest expiry among the signed links (ISO); null when they don't expire. */
  linksExpireAt?: string | null;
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
  packageFamilyName?: string | null;
  title?: string;
  productKind?: string;
  contentId?: string;
  alternateIds?: { type: string; value: string }[];
  wuCategoryId?: string | null;
  isWin32?: boolean;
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

/** The Store market and language a request is made in (the API defaults to US English). */
const regionParams = (region?: Region) => (region ? { market: region.market, lang: region.lang } : {});

/**
 * Search products in Microsoft Store
 */
export const searchProducts = async (
  query: string,
  environment?: Environment,
  packageFamily?: PackageFamily,
  cursor?: string | null,
  region?: Region
): Promise<SearchResponse> => {
  return get('/search', { query, environment, packageFamily, cursor: cursor || undefined, ...regionParams(region) });
};

/**
 * One of the Microsoft Store's charts (top free, top grossing, trending) for
 * apps or games, in chart order.
 */
export const getChart = async (
  chart: ChartId,
  media: ChartMedia,
  size = 24,
  region?: Region
): Promise<ChartResponse> => {
  return get('/charts', { chart, media, size, ...regionParams(region) });
};

/**
 * Get product details by ID
 */
export const getProduct = async (
  id: string,
  type?: IdType,
  environment?: Environment,
  region?: Region
): Promise<Product> => {
  return get('/query', { id, type, environment, ...regionParams(region) });
};

/**
 * Get downloadable packages for a product
 */
export const getPackages = async (
  id: string,
  type: IdType = 'ProductId',
  environment: Environment = 'Production',
  region?: Region
): Promise<PackagesResponse> => {
  return get('/packages', { id, type, environment, ...regionParams(region) });
};

/**
 * Get addons/DLCs for a product
 */
export const getAddons = async (id: string, environment?: Environment, region?: Region): Promise<AddonsResponse> => {
  return get('/addons', { id, environment, ...regionParams(region) });
};

/**
 * Convert between different ID types
 */
export const convertId = async (
  id: string,
  type: IdType = 'ProductId'
): Promise<ConvertResponse> => {
  return get('/convert', { id, type });
};

export const getDonationConfig = async (): Promise<DonationConfigResponse> => {
  return get('/donate');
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
  return get('/donate/supporters', { since, limit });
};

// ============================================
// CONSTANTS
// ============================================

export const ID_TYPES: { id: IdType; label: string; placeholder: string }[] = [
  { id: 'ProductId', label: 'Product ID', placeholder: '9N0DX20HK701 or a Store link' },
  { id: 'url', label: 'Store web link', placeholder: 'https://apps.microsoft.com/detail/9N0DX20HK701' },
  { id: 'PackageFamilyName', label: 'Package Family Name', placeholder: 'Microsoft.WindowsTerminal_8wekyb3d8bbwe' },
  { id: 'ContentId', label: 'Content ID', placeholder: '12345678-1234-1234-1234-123456789012' },
  { id: 'XboxTitleId', label: 'Xbox Title ID', placeholder: '1234567890' },
  { id: 'LegacyXboxProductId', label: 'Legacy Xbox Product ID', placeholder: '12345678-1234-1234-1234-123456789012' },
  { id: 'LegacyWindowsStoreProductId', label: 'Legacy Windows Store Product ID', placeholder: '12345678-1234-1234-1234-123456789012' },
  { id: 'LegacyWindowsPhoneProductId', label: 'Legacy Windows Phone Product ID', placeholder: '12345678-1234-1234-1234-123456789012' },
];

export const ENVIRONMENTS: { id: Environment; label: string; description: string }[] = [
  { id: 'Production', label: 'Production', description: 'The live Microsoft Store (what everyone uses)' },
  { id: 'Int', label: 'Int', description: 'Microsoft-internal test ring' },
  { id: 'Xbox', label: 'Xbox', description: 'Xbox Store catalog' },
  { id: 'XboxInt', label: 'Xbox Int', description: 'Microsoft-internal Xbox test ring' },
  { id: 'Dev', label: 'Dev', description: 'Microsoft-internal development ring' },
  { id: 'OneP', label: 'One P', description: 'Microsoft first-party ring' },
  { id: 'OnePInt', label: 'One P Int', description: 'Microsoft-internal first-party test ring' },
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
