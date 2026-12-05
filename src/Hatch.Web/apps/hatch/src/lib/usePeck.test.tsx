import { renderToStaticMarkup } from 'react-dom/server';
import { beforeEach, describe, expect, it, vi } from 'vitest';

const getPeck = vi.fn();
vi.mock('../api/client', () => ({ getPeck: () => getPeck() }));

import { readPeck, usePeck } from './usePeck';

/* No DOM test environment exists, so renderToStaticMarkup runs no effects: the
   render below is only the no-provider default, and the provider's own read is
   the function it calls, tested directly. */
function Probe() {
  return <>{String(usePeck())}</>;
}

describe('usePeck with no provider', () => {
  it('answers false, so no link is drawn', () => {
    expect(renderToStaticMarkup(<Probe />)).toBe('false');
  });
});

describe('readPeck', () => {
  beforeEach(() => getPeck.mockReset());

  it('is true while Peck is on and false while it is off', async () => {
    getPeck.mockResolvedValueOnce({ enabled: true });
    expect(await readPeck()).toBe(true);
    getPeck.mockResolvedValueOnce({ enabled: false });
    expect(await readPeck()).toBe(false);
  });

  it('leaves the link off when the read fails, and throws nothing', async () => {
    getPeck.mockRejectedValueOnce(new Error('503'));
    expect(await readPeck()).toBe(false);
  });
});
