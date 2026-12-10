// Types for appFacts.js (plain JavaScript so api/_appPage.js can import it).

export interface AppFactRow {
  label: string;
  value: string;
}

export interface AppFacts {
  id: string;
  name: string;
  publisher: string | null;
  rating: { value: string; count: string | null } | null;
  details: string[];
  info: AppFactRow[];
  links: { label: string; url: string }[];
  permissions: string[];
  identifiers: AppFactRow[];
}

export const CAPABILITY_LABELS: Record<string, string>;
export const WINGET_HELP: string;
export function cleanText(value: unknown, max?: number): string;
export function formatDate(value: unknown): string | null;
export function formatSize(bytes: unknown): string | null;
export function formatCount(n: number): string;
export function describeWindowsVersion(version?: string | null): string | null;
export function formatIdType(type: string): string;
export function danstoreLink(productId: string): string;
export function feedbackPath(product: { productId: string; title?: string | null }): string;
export function describePrice(product: object): string | null;
// eslint-disable-next-line @typescript-eslint/no-explicit-any
export function appFacts(product: any): AppFacts;
