import axios from 'axios';

// Helper to ensure correct API URL format
// Helper to ensure correct API URL format
const getBaseUrl = () => {
  let url = import.meta.env.VITE_API_URL;

  // Fallback to known production URL if env var is missing
  if (!url) url = 'https://danstore-wnl4.onrender.com';

  // Remove trailing slash if present
  if (url.endsWith('/')) url = url.slice(0, -1);

  // Ensure it ends with /api
  return url.endsWith('/api') ? url : `${url}/api`;
};

const API_BASE = getBaseUrl();

const api = axios.create({
  baseURL: API_BASE,
  timeout: 60000,
});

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
  size?: number;
  digest?: string;
}

export interface PackagesResponse {
  productId: string;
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

// ============================================
// API FUNCTIONS
// ============================================

/**
 * Search products in Microsoft Store
 */
export const searchProducts = async (
  query: string,
  family: DeviceFamily = 'Desktop',
  environment?: Environment,
  packageFamily?: PackageFamily
): Promise<SearchResponse> => {
  const { data } = await api.get('/search', {
    params: { query, family, environment, packageFamily }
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
