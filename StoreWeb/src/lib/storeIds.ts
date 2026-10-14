import type { IdType } from '@/services/api';

/**
 * Store product IDs: 12 characters starting with 9 (MSIX/UWP apps) or 14
 * starting with XP (Win32 apps). Matched as a whole token so the other
 * segments of a Store link never match. Mirrors StoreIds.cs on the backend.
 * (Written without a lookbehind, which Safari only supports from 16.4: a
 * regex literal it can't parse would stop the whole bundle from loading.)
 */
const PRODUCT_ID = /(?:^|[^A-Za-z0-9])(9[A-Za-z0-9]{11}|[Xx][Pp][A-Za-z0-9]{12})(?![A-Za-z0-9])/;
// Name_PublisherId, where the publisher ID is 13 lower-case base32 characters.
const PACKAGE_FAMILY_NAME = /^[A-Za-z0-9.-]{3,}_[a-z0-9]{13}$/;

/** The first Store product ID in the text (a bare ID or any Store link), upper-cased. */
export const findProductId = (text: string | null | undefined): string | null => {
  if (!text) return null;
  const match = PRODUCT_ID.exec(text);
  return match ? match[1].toUpperCase() : null;
};

export const isWin32ProductId = (id: string | null | undefined): boolean =>
  !!id && id.length === 14 && id.toUpperCase().startsWith('XP');

/** True when the text is a link that points at a Store listing. */
export const isStoreLink = (text: string): boolean =>
  /^(https?:\/\/|ms-windows-store:)/i.test(text.trim()) && findProductId(text) !== null;

/**
 * Infers the identifier type of pasted text, or null when it is ambiguous.
 * Only unambiguous shapes are recognised (a GUID, for example, could be any
 * of four legacy ID types), so a guess never silently changes what the
 * visitor asked for.
 */
export const detectIdType = (text: string): IdType | null => {
  const value = text.trim();
  if (!value) return null;
  if (/^(https?:\/\/|ms-windows-store:)/i.test(value)) return findProductId(value) ? 'ProductId' : null;
  if (findProductId(value) === value.toUpperCase()) return 'ProductId';
  if (PACKAGE_FAMILY_NAME.test(value)) return 'PackageFamilyName';
  return null;
};

/**
 * Display label for a catalog identifier type, acronyms kept together:
 * "LegacyWindowsStoreProductId" → "Legacy Windows Store Product ID",
 * "SRAProductId" → "SRA Product ID".
 */
export const formatIdType = (type: string) =>
  type
    .replace(/([a-z0-9])([A-Z])/g, '$1 $2')
    .replace(/([A-Z]+)([A-Z][a-z])/g, '$1 $2')
    .replace(/\bId\b/g, 'ID')
    .trim();
