import { existsSync, readFileSync, readdirSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
import { describe, expect, it } from 'vitest';
import { SCREENSHOTS, SCREENSHOT_ALT, SCREENSHOT_SLOTS, SCREENSHOT_VERSION, SMALL_WIDTH, type ScreenshotSlot } from './windowsScreenshots';
import { WINDOWS_COMPARISON } from './windowsComparison';

const dir = fileURLToPath(new URL('../../public/screenshots/windows/', import.meta.url));

/** Pixel size of a PNG or WebP file, from its header. */
const imageSize = (file: string): { width: number; height: number } | null => {
  const buf = readFileSync(file);
  if (buf.toString('ascii', 1, 4) === 'PNG') return { width: buf.readUInt32BE(16), height: buf.readUInt32BE(20) };
  if (buf.toString('ascii', 0, 4) === 'RIFF' && buf.toString('ascii', 8, 12) === 'WEBP') {
    const chunk = buf.toString('ascii', 12, 16);
    if (chunk === 'VP8X') return { width: 1 + buf.readUIntLE(24, 3), height: 1 + buf.readUIntLE(27, 3) };
    if (chunk === 'VP8 ') return { width: buf.readUInt16LE(26) & 0x3fff, height: buf.readUInt16LE(28) & 0x3fff };
    if (chunk === 'VP8L') {
      const b = buf.subarray(21, 25);
      return { width: 1 + (((b[1] & 0x3f) << 8) | b[0]), height: 1 + (((b[3] & 0xf) << 10) | (b[2] << 2) | ((b[1] & 0xc0) >> 6)) };
    }
  }
  return null;
};

describe('Windows app screenshots', () => {
  const listed = Object.entries(SCREENSHOTS) as [ScreenshotSlot, NonNullable<(typeof SCREENSHOTS)[ScreenshotSlot]>][];

  it('lists only the slots the page knows', () => {
    for (const [slot] of listed) expect(SCREENSHOT_SLOTS).toContain(slot);
  });

  it('has every listed file, at the listed size', () => {
    for (const [slot, file] of listed) {
      const full = `${dir}${slot}.${file.format}`;
      expect(existsSync(full), `${slot}.${file.format} is listed in windowsScreenshots.ts but missing`).toBe(true);
      expect(imageSize(full), `${slot}.${file.format}`).toEqual({ width: file.width, height: file.height });
      if (file.small) {
        const small = `${dir}${slot}-${SMALL_WIDTH}.${file.format}`;
        expect(existsSync(small), `${slot}-${SMALL_WIDTH}.${file.format} is missing`).toBe(true);
        expect(imageSize(small)?.width, `${slot}-${SMALL_WIDTH}.${file.format}`).toBe(SMALL_WIDTH);
      }
    }
  });

  it('says which DanStore version they show, from the site’s one app version, and names no other', () => {
    expect(SCREENSHOT_VERSION).toBe(WINDOWS_COMPARISON.danStoreVersion);
    expect(SCREENSHOT_VERSION).toMatch(/^\d+\.\d+\.\d+$/);
    const versions = /\d+\.\d+(?:\.\d+)+/g;
    for (const slot of SCREENSHOT_SLOTS) {
      const alt = SCREENSHOT_ALT[slot];
      expect(alt, slot).toContain(`DanStore ${SCREENSHOT_VERSION} for Windows`);
      expect(alt.match(versions), `${slot}: ${alt}`).toEqual([SCREENSHOT_VERSION]);
    }
    // The folder's README points at that one version instead of writing its own down.
    const readme = readFileSync(`${dir}README.md`, 'utf8');
    expect(readme.match(versions), 'README.md names a version: point at danStoreVersion instead').toBeNull();
    expect(readme).toContain('danStoreVersion');
  });

  it('lists every screenshot in the folder, so none is left unused', () => {
    for (const name of readdirSync(dir)) {
      if (name === 'README.md') continue;
      const match = /^(.+?)(-640)?\.(webp|png)$/.exec(name);
      expect(match, `unexpected file ${name}: see the README in public/screenshots/windows`).not.toBeNull();
      const [, slot, small, format] = match!;
      const file = SCREENSHOTS[slot as ScreenshotSlot];
      expect(file, `${name} is in the folder but not listed in windowsScreenshots.ts`).toBeDefined();
      expect(file?.format, name).toBe(format);
      if (small) expect(file?.small, `${name} is there but the slot isn't marked small: true`).toBe(true);
    }
  });
});
