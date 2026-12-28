import { describe, expect, it, vi } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import { createPath, type To } from 'react-router-dom';
import { ReadinessRedirect } from './readinessRedirect';

/* No jsdom, and a server render never runs Navigate's effect. So Navigate is
   swapped for a marker that prints where it was told to go and whether it
   replaces the entry, and the location is the one the old address would hold. */
vi.mock('react-router-dom', async (importOriginal) => ({
  ...(await importOriginal<typeof import('react-router-dom')>()),
  useLocation: () => ({ pathname: '/readiness', search: '?scope=AER&area=7', hash: '#x', state: null, key: 'k' }),
  Navigate: ({ to, replace }: { to: To; replace?: boolean }) => (
    <p data-replace={String(!!replace)}>{typeof to === 'string' ? to : createPath(to)}</p>
  ),
}));

describe('ReadinessRedirect', () => {
  it('sends /readiness to /portfolio with its query and hash kept, replacing the entry', () => {
    expect(renderToStaticMarkup(<ReadinessRedirect />)).toBe('<p data-replace="true">/portfolio?scope=AER&amp;area=7#x</p>');
  });
});
