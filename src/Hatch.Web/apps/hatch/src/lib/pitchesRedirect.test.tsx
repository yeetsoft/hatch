import { describe, expect, it, vi } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import { createPath, type To } from 'react-router-dom';
import { PitchesRedirect } from './pitchesRedirect';

/* No jsdom, and a server render never runs Navigate's effect. So Navigate is swapped for a marker that prints where it
   was told to go and whether it replaces the entry, and the location is the one an old link would hold. */
vi.mock('react-router-dom', async (importOriginal) => ({
  ...(await importOriginal<typeof import('react-router-dom')>()),
  useLocation: () => ({ pathname: '/pitches', search: '?scope=AER&view=decided', hash: '', state: null, key: 'k' }),
  Navigate: ({ to, replace }: { to: To; replace?: boolean }) => (
    <p data-replace={String(!!replace)}>{typeof to === 'string' ? to : createPath(to)}</p>
  ),
}));

describe('PitchesRedirect', () => {
  it('sends /pitches to the Proposals view on /portfolio, replacing the entry', () => {
    expect(renderToStaticMarkup(<PitchesRedirect />)).toBe(
      '<p data-replace="true">/portfolio?scope=AER&amp;filter=has-proposal&amp;decided=1</p>',
    );
  });
});
