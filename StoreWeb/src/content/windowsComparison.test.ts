import { describe, expect, it } from 'vitest';
import { WINDOWS_COMPARISON, aheadWord, comparisonHighlights } from './windowsComparison';

describe('Windows comparison data', () => {
  const { timings, features, danStoreVersion, measuredOn } = WINDOWS_COMPARISON;

  it('names the version and the date the numbers belong to', () => {
    expect(danStoreVersion).toMatch(/^\d+\.\d+\.\d+$/);
    expect(measuredOn).toMatch(/^\d{4}-\d{2}-\d{2}$/);
    expect(Number.isNaN(Date.parse(measuredOn))).toBe(false);
  });

  it('fills in every cell', () => {
    for (const row of timings) {
      for (const value of [row.what, row.microsoftStore, row.danStore]) expect(value.trim(), row.id).not.toBe('');
    }
    for (const row of features) expect(row.feature.trim(), row.id).not.toBe('');
  });

  it('gives every row its own id', () => {
    const ids = [...timings, ...features].map((row) => row.id);
    expect(new Set(ids).size).toBe(ids.length);
  });

  it('keeps the rows where the Microsoft Store does better', () => {
    // An honest table: if every row favours DanStore, something was dropped.
    const msWins =
      timings.filter((row) => row.better === 'microsoft').length +
      features.filter((row) => row.microsoftStore.has === 'yes' && row.danStore.has !== 'yes').length;
    expect(msWins).toBeGreaterThan(0);
  });

  it('says what “ahead” means on each row: faster for a time, smaller for a size', () => {
    const word = (id: string) => aheadWord(timings.find((row) => row.id === id)!);
    expect(word('first-byte')).toBe('faster');
    expect(word('install-total')).toBe('faster');
    expect(word('update-size')).toBe('smaller');
    expect(word('install-size')).toBe('smaller');
    // Every size row is in MB, and every row in MB is a size (a time row may mention MB too, after its time).
    for (const row of timings) {
      if (aheadWord(row) === 'smaller') expect(row.danStore, row.id).toMatch(/^\d[\d.]* MB/);
      else expect(row.danStore, row.id).not.toMatch(/^\d[\d.]* MB/);
    }
  });

  it('only headlines results DanStore is ahead on', () => {
    const highlights = comparisonHighlights();
    expect(highlights.length).toBeGreaterThan(0);
    for (const h of highlights) expect(timings.find((row) => row.id === h.id)?.better, h.id).toBe('danstore');
  });
});
