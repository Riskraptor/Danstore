// Types for trailers.js (plain JavaScript so api/_appPage.js can import it).

export function watchPath(productId: string, n: number): string;
export function trailerLabel(n: number, count: number): string;
export function mediaHeading(trailers: number, screenshots: number): string;
export function shortTrailerTitle(title: string | null | undefined): string | undefined;
export function pickStartLevel(levels: ReadonlyArray<{ height?: number; bitrate: number }>): number;
