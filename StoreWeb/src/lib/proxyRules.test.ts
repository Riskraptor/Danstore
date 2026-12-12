import { describe, expect, it } from 'vitest';
import { allowsWithoutOrigin } from '../../api/_feedbackAccess.js';

const APP = 'DanStore/1.2.0 (Windows)';
const BROWSER = 'Mozilla/5.0 (Windows NT 10.0; Win64; x64) Chrome/130.0';

describe('allowsWithoutOrigin', () => {
  it('lets the app post a report', () => {
    expect(allowsWithoutOrigin('POST', '/api/feedback', APP)).toBe(true);
  });
  it('lets the app check whether reports can be filed', () => {
    expect(allowsWithoutOrigin('GET', '/api/feedback/status', APP)).toBe(true);
  });
  it('ignores a query string', () => {
    expect(allowsWithoutOrigin('GET', '/api/feedback/status?x=1', APP)).toBe(true);
  });
  it('refuses a browser user agent', () => {
    expect(allowsWithoutOrigin('POST', '/api/feedback', BROWSER)).toBe(false);
    expect(allowsWithoutOrigin('POST', '/api/feedback', '')).toBe(false);
    expect(allowsWithoutOrigin('POST', '/api/feedback', 'NotDanStore/1.0')).toBe(false);
  });
  it('refuses every other endpoint', () => {
    expect(allowsWithoutOrigin('GET', '/api/search', APP)).toBe(false);
    expect(allowsWithoutOrigin('GET', '/api/feedbackx', APP)).toBe(false);
  });
  it('refuses the wrong method for the endpoint', () => {
    expect(allowsWithoutOrigin('GET', '/api/feedback', APP)).toBe(false);
    expect(allowsWithoutOrigin('POST', '/api/feedback/status', APP)).toBe(false);
  });
  it('refuses a path that normalises to somewhere else', () => {
    expect(allowsWithoutOrigin('POST', '/api/feedback/../packages', APP)).toBe(false);
    expect(allowsWithoutOrigin('GET', '/api/feedback/status/../../packages', APP)).toBe(false);
    expect(allowsWithoutOrigin('GET', '/api/feedback/%2e%2e/packages', APP)).toBe(false);
    expect(allowsWithoutOrigin('GET', '/api/feedback%2fstatus', APP)).toBe(false);
    expect(allowsWithoutOrigin('GET', '/api/feedback' + String.fromCharCode(92) + '..' + String.fromCharCode(92) + 'packages', APP)).toBe(false);
  });
});
