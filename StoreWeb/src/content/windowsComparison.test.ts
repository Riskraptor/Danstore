import { describe, expect, it } from 'vitest';
import { WINDOWS_COMPARISON, comparisonHighlights } from './windowsComparison';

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

  it('only headlines results DanStore is ahead on', () => {
    const highlights = comparisonHighlights();
    expect(highlights.length).toBeGreaterThan(0);
    for (const h of highlights) expect(timings.find((row) => row.id === h.id)?.better, h.id).toBe('danstore');
  });
});
