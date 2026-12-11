import { describe, expect, it } from 'vitest';
import { mediaHeading, pickStartLevel, shortTrailerTitle, trailerLabel, watchPath } from './trailers.js';

// The rungs of a Store trailer, in the order the playlist lists them (Halo Infinite, December 2026).
const halo = [
  { width: 640, height: 360, bitrate: 1_200_000 },
  { width: 960, height: 540, bitrate: 2_000_000 },
  { width: 320, height: 180, bitrate: 300_000 },
  { width: 1920, height: 1080, bitrate: 8_000_000 },
  { width: 1280, height: 720, bitrate: 4_000_000 },
  { width: 1920, height: 1080, bitrate: 6_000_000 },
  { width: 480, height: 270, bitrate: 600_000 },
  { width: 1280, height: 720, bitrate: 3_000_000 },
];

describe('the trailer’s first quality', () => {
  it('is the 720p rung, the cheaper one when there are two', () => {
    expect(pickStartLevel(halo)).toBe(7);
  });

  it('is the next one above 720p when there is no 720p', () => {
    expect(pickStartLevel(halo.filter((l) => l.height !== 720))).toBe(4); // the 6 Mbps 1080p
    expect(pickStartLevel([{ height: 360, bitrate: 1 }, { height: 1440, bitrate: 3 }, { height: 900, bitrate: 2 }])).toBe(2);
  });

  it('is the biggest one when none reaches 720p', () => {
    expect(pickStartLevel([{ height: 360, bitrate: 1 }, { height: 540, bitrate: 2 }, { height: 180, bitrate: 0.5 }])).toBe(1);
  });

  it('is left to the player when the playlist gives no sizes', () => {
    expect(pickStartLevel([{ bitrate: 1 }, { bitrate: 2 }])).toBe(-1);
    expect(pickStartLevel([])).toBe(-1);
  });
});

describe('trailer names', () => {
  it('number the trailer among the app’s trailers', () => {
    expect(trailerLabel(1, 2)).toBe('Trailer 1 of 2');
    expect(trailerLabel(2, 2)).toBe('Trailer 2 of 2');
    expect(trailerLabel(1, 1)).toBe('Trailer');
  });

  it('keep the Store’s own title only when it is short (60 characters or fewer)', () => {
    expect(shortTrailerTitle('  Halo Infinite - Campaign  ')).toBe('Halo Infinite - Campaign');
    expect(shortTrailerTitle('x'.repeat(60))).toBe('x'.repeat(60));
    expect(shortTrailerTitle('x'.repeat(61))).toBeUndefined();
    expect(shortTrailerTitle('   ')).toBeUndefined();
    expect(shortTrailerTitle(undefined)).toBeUndefined();
  });

  it('title the app page’s row by what is in it', () => {
    expect(mediaHeading(2, 5)).toBe('Trailers and screenshots');
    expect(mediaHeading(1, 0)).toBe('Trailers');
    expect(mediaHeading(0, 5)).toBe('Screenshots');
  });

  it('link to DanStore’s trailer page, as the Windows app opens it', () => {
    expect(watchPath('9pp5g1f0c2b6', 1)).toBe('/watch/9PP5G1F0C2B6/1');
  });
});
