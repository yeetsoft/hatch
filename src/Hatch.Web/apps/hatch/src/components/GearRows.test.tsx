import { describe, expect, it, vi } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import { MemoryRouter } from 'react-router-dom';
import { GearRows } from './GearRows';

vi.mock('../lib/useMe', () => ({ useMe: () => ({ me: null, isAdmin: false }) }));
vi.mock('../lib/useRevision', () => ({ useRevision: () => null }));

describe('GearRows', () => {
  it('links to Settings and Docs, and to no page of the nav', () => {
    const html = renderToStaticMarkup(
      <MemoryRouter>
        <GearRows />
      </MemoryRouter>,
    );
    expect([...html.matchAll(/href="([^"]*)"/g)].map((m) => m[1])).toEqual(['/settings', '/docs']);
  });
});
