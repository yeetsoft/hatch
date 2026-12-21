import { describe, expect, it, vi } from 'vitest';
import type { ReactNode } from 'react';
import { prerender } from 'react-dom/static';
import appSource from '../App.tsx?raw';
import { MeContext } from '../lib/useMe';
import type { Me } from '../types';
import { HomeRoute } from './HomeRoute';

/* The real pages need a router and fetches neither is given here, so each is
   mocked to a marker only HomeRoute's own choice could draw. */
vi.mock('./BoardPage', () => ({ BoardPage: () => <div>the board marker</div> }));
vi.mock('./AmbitionsPage', () => ({ AmbitionsPage: () => <div>the ambitions marker</div> }));
vi.mock('./ReadinessPage', () => ({ ReadinessPage: () => <div>the readiness marker</div> }));

const meOf = (home?: Me['home']): Me => ({
  kind: 'person',
  name: 'Ada',
  role: 'user',
  configured: true,
  canSignOut: true,
  canSignIn: false,
  home,
});

/* A page is a lazy chunk now (lazyPages.ts), which a one-shot render cannot wait
   for; `prerender` waits for every Suspense boundary to settle. */
const markup = async (node: ReactNode): Promise<string> => {
  const { prelude } = await prerender(node);
  return await new Response(prelude).text();
};

const renderAs = (me: Me | null, settled: boolean): Promise<string> =>
  markup(
    <MeContext.Provider value={{ me, isAdmin: false, settled }}>
      <HomeRoute />
    </MeContext.Provider>,
  );

describe('the board has its own address', () => {
  it('mounts BoardPage at /board in App, outside HomeRoute, so it draws whatever the home screen', () => {
    expect(appSource).toContain('<Route path="/board" element={<BoardPage />} />');
    expect(appSource).toContain('<Route path="/" element={<HomeRoute />} />');
    expect(appSource).not.toContain('<Route path="/board" element={<HomeRoute');
  });
});

describe('HomeRoute', () => {
  it('draws nothing before the first read has settled', async () => {
    expect(await renderAs(null, false)).toBe('');
    expect(await renderAs(meOf('ambitions'), false)).toBe('');
  });

  it('draws Ambitions once settled for a person whose home is ambitions', async () => {
    const html = await renderAs(meOf('ambitions'), true);
    expect(html).toContain('the ambitions marker');
    expect(html).not.toContain('the board marker');
  });

  it('draws Readiness once settled for a person whose home is readiness', async () => {
    const html = await renderAs(meOf('readiness'), true);
    expect(html).toContain('the readiness marker');
    expect(html).not.toContain('the board marker');
  });

  it('draws the board for board, for no home, and for nobody answered', async () => {
    expect(await renderAs(meOf('board'), true)).toContain('the board marker');
    expect(await renderAs(meOf(undefined), true)).toContain('the board marker');
    expect(await renderAs(null, true)).toContain('the board marker');
  });
});
