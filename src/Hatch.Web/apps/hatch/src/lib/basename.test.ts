import { afterEach, describe, expect, it, vi } from 'vitest';
import { APP_BASENAME, fullHref, hrefWithin, isBoardPath, routerBasename } from './basename';

describe('routerBasename', () => {
  it('is always the root, whatever the pathname', () => {
    expect(routerBasename('/')).toBe('/');
    expect(routerBasename('/issues/AER-12')).toBe('/');
    expect(routerBasename('/apps/hatch/')).toBe('/');
    expect(routerBasename('/apps/hatchery/')).toBe('/');
  });
});

describe('hrefWithin', () => {
  it('changes nothing - the only basename there is now is the root', () => {
    expect(hrefWithin(APP_BASENAME, '/issues/AER-12')).toBe('/issues/AER-12');
    expect(hrefWithin('/', '/issues/AER-12')).toBe('/issues/AER-12');
  });
});

describe('hrefWithin under a sub-path', () => {
  it('puts the base in front of the path', () => {
    expect(hrefWithin('/hatch/demo', '/')).toBe('/hatch/demo/');
    expect(hrefWithin('/hatch/demo', '/issues/A-1')).toBe('/hatch/demo/issues/A-1');
  });

  it('does not double the slash when the base still has its own', () => {
    expect(hrefWithin('/hatch/demo/', '/issues/A-1')).toBe('/hatch/demo/issues/A-1');
    expect(hrefWithin('/hatch/demo/', '/')).toBe('/hatch/demo/');
  });
});

describe('the basename a build was given', () => {
  afterEach(() => {
    vi.unstubAllEnvs();
    vi.resetModules();
  });

  async function loadUnder(base: string) {
    vi.stubEnv('BASE_URL', base);
    vi.resetModules();
    return import('./basename');
  }

  it('is the root for a real build', async () => {
    const mod = await loadUnder('/');
    expect(mod.APP_BASENAME).toBe('/');
    expect(mod.routerBasename('/issues/A-1')).toBe('/');
  });

  it('drops the trailing slash of a sub-path', async () => {
    const mod = await loadUnder('/hatch/demo/');
    expect(mod.APP_BASENAME).toBe('/hatch/demo');
    expect(mod.routerBasename('/hatch/demo/plan')).toBe('/hatch/demo');
  });

  it('builds a full address under the sub-path', async () => {
    const mod = await loadUnder('/hatch/demo/');
    expect(mod.fullHref('https://home.example', '/hatch/demo/plan', '/issues/HA-1')).toBe(
      'https://home.example/hatch/demo/issues/HA-1'
    );
  });

  it('tells a board path the same way under any base', async () => {
    const mod = await loadUnder('/hatch/demo/');
    expect(mod.isBoardPath('/plan')).toBe(true);
    expect(mod.isBoardPath('/issues/A-1?x=1')).toBe(true);
    expect(mod.isBoardPath('/hatch/demo/plan')).toBe(false);
  });
});

describe('fullHref', () => {
  it('is origin plus path, regardless of what the pathname carries', () => {
    expect(fullHref('https://hatch.example', '/issues/HA-446', '/issues/HA-446')).toBe(
      'https://hatch.example/issues/HA-446'
    );
    expect(fullHref('https://home.example', '/apps/hatch/issues/HA-446', '/issues/HA-446')).toBe(
      'https://home.example/issues/HA-446'
    );
  });
});

describe('isBoardPath', () => {
  it('is true for the root and for every route App.tsx mounts', () => {
    expect(isBoardPath('/')).toBe(true);
    expect(isBoardPath('/plan')).toBe(true);
    expect(isBoardPath('/issues/AER-12')).toBe(true);
    expect(isBoardPath('/issues/AER-12?x=1')).toBe(true);
    expect(isBoardPath('/issues/AER-12#x')).toBe(true);
    expect(isBoardPath('/docs/getting-started')).toBe(true);
  });

  it('is false for a path with no segment this app owns', () => {
    expect(isBoardPath('/apps/hatch')).toBe(false);
    expect(isBoardPath('/apps/hatchery/x')).toBe(false);
    expect(isBoardPath('https://cli.github.com/')).toBe(false);
    expect(isBoardPath('//example.com/plan')).toBe(false);
    expect(isBoardPath('')).toBe(false);
  });
});
