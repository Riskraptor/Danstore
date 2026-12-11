import { describe, expect, it } from 'vitest';
import { PAGE_UPDATED, formatMonth } from './pageDates';

describe('page dates', () => {
  it('are real ISO dates', () => {
    for (const [page, date] of Object.entries(PAGE_UPDATED)) {
      expect(date, page).toMatch(/^\d{4}-\d{2}-\d{2}$/);
      expect(Number.isNaN(new Date(`${date}T00:00:00Z`).getTime()), page).toBe(false);
    }
    expect(formatMonth('2026-12-11')).toBe('December 2026');
  });

  // Their wording changed on 11 December 2026 (round B1: plainer words, the
  // 200-character note), so the pages and sitemap.xml must not say earlier.
  it('date the Windows and Feedback pages from their last wording change', () => {
    expect(PAGE_UPDATED['/windows'] >= '2026-12-11').toBe(true);
    expect(PAGE_UPDATED['/feedback'] >= '2026-12-11').toBe(true);
  });
});
