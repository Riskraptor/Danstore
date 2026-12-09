import { createElement } from 'react';
import { renderToString } from 'react-dom/server';
import { describe, expect, it, vi } from 'vitest';
import { canHydrate, useBrowserState, useHydrated } from './hydration';

describe('canHydrate', () => {
  it('hydrates the page the HTML was rendered for', () => {
    expect(canHydrate('/windows', '/windows', '')).toBe(true);
    expect(canHydrate('/', '/', '')).toBe(true);
  });

  it('ignores analytics parameters, which change nothing on the page', () => {
    expect(canHydrate('/windows', '/windows', '?utm_source=whatsapp&utm_medium=share')).toBe(true);
    expect(canHydrate('/', '/', '?fbclid=abc')).toBe(true);
  });

  it('draws from scratch when the HTML is another page or the query string changes the page', () => {
    expect(canHydrate(null, '/product/9NKSQGP7F2NH', '')).toBe(false);
    expect(canHydrate('/packages', '/packages/9NKSQGP7F2NH', '')).toBe(false);
    expect(canHydrate('/', '/user/demo', '')).toBe(false);
    expect(canHydrate('/__not-found__', '/no-such-page', '')).toBe(false);
    expect(canHydrate('/', '/', '?q=whatsapp')).toBe(false);
    expect(canHydrate('/packages', '/packages', '?id=9NKSQGP7F2NH&utm_source=x')).toBe(false);
  });
});

describe('build-time rendering', () => {
  it('renders browser state as its build-time value, without reading the browser', () => {
    const read = vi.fn(() => 'saved');
    const Probe = () => {
      const [value] = useBrowserState(read, 'default');
      return createElement('span', null, `${value} ${useHydrated() ? 'client' : 'build'}`);
    };
    expect(renderToString(createElement(Probe))).toBe('<span>default build</span>');
    expect(read).not.toHaveBeenCalled();
  });
});
