import { describe, expect, it } from 'vitest';
import { siteHomeFrom } from './siteHome';
import { isInertHref } from './links';

const BASE = '/hatch/demo/';

describe('isInertHref', () => {
  it('is true for the paths the demo has no answer for', () => {
    for (const href of ['/peck/', '/auth/?r=x', '/api/x', '/hatch/', '/hatch/demo-x']) {
      expect(isInertHref(href, BASE), href).toBe(true);
    }
  });

  it('is false for a board path, which the router answers', () => {
    expect(isInertHref('/docs/x', BASE)).toBe(false);
    // The Runner page is a route of the app (App.tsx), so the router answers it.
    expect(isInertHref('/runner', BASE)).toBe(false);
    expect(isInertHref('/', BASE)).toBe(false);
    expect(isInertHref('/issues/HA-1#c', BASE)).toBe(false);
  });

  it('is false for a path already under the base', () => {
    expect(isInertHref('/hatch/demo/plan', BASE)).toBe(false);
    expect(isInertHref('/hatch/demo/', BASE)).toBe(false);
    expect(isInertHref('/hatch/demo', BASE)).toBe(false);
    expect(isInertHref('/hatch/demo/plan', '/hatch/demo')).toBe(false);
  });

  it('is false for what is not a path on this origin', () => {
    expect(isInertHref('https://example.com/', BASE)).toBe(false);
    expect(isInertHref('//example.com/', BASE)).toBe(false);
    expect(isInertHref('#frag', BASE)).toBe(false);
    expect(isInertHref('', BASE)).toBe(false);
    expect(isInertHref('mailto:a@example.com', BASE)).toBe(false);
  });

  it('treats everything that is not a board path as inert at the root', () => {
    expect(isInertHref('/peck/', '/')).toBe(true);
    expect(isInertHref('/plan', '/')).toBe(false);
  });
});

describe('siteHomeFrom', () => {
  it('drops the demo segment', () => {
    expect(siteHomeFrom('/hatch/demo/')).toBe('/hatch/');
    expect(siteHomeFrom('/hatch/demo')).toBe('/hatch/');
    expect(siteHomeFrom('/demo/')).toBe('/');
  });

  it('leaves a base with no demo segment as it is', () => {
    expect(siteHomeFrom('/')).toBe('/');
    expect(siteHomeFrom('/hatch/')).toBe('/hatch/');
  });
});
