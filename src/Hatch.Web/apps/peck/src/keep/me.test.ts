import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

const answer = (status: number, body?: unknown) =>
  new Response(body === undefined ? null : JSON.stringify(body), { status });

describe('readMe', () => {
  const replace = vi.fn();
  const fetch = vi.fn();

  beforeEach(() => {
    // The shared sign-in remembers that it is leaving, so each test needs a fresh module.
    vi.resetModules();
    replace.mockReset();
    fetch.mockReset();
    vi.stubGlobal('location', { pathname: '/peck/lists/FERN', search: '', replace });
    vi.stubGlobal('fetch', fetch);
  });

  afterEach(() => {
    vi.unstubAllGlobals();
  });

  const read = async () => (await import('./me')).readMe();

  it('asks Hatch with the browser’s own cookie', async () => {
    fetch.mockResolvedValue(answer(204));

    await read();

    expect(fetch).toHaveBeenCalledWith('/api/me', { credentials: 'same-origin' });
  });

  it.each(['person', 'local'])('names a %s', async (kind) => {
    fetch.mockResolvedValue(answer(200, { kind, name: 'friend' }));

    expect(await read()).toEqual({ kind: 'named', name: 'friend' });
    expect(replace).not.toHaveBeenCalled();
  });

  it('reads a 204 as signed out', async () => {
    fetch.mockResolvedValue(answer(204));

    expect(await read()).toEqual({ kind: 'signed-out' });
  });

  it('reads kind none as signed out', async () => {
    fetch.mockResolvedValue(answer(200, { kind: 'none', name: '' }));

    expect(await read()).toEqual({ kind: 'signed-out' });
  });

  it('reads a 401 as refused, and leaves the choice of where to go to the page', async () => {
    fetch.mockResolvedValue(answer(401));

    expect(await read()).toEqual({ kind: 'refused' });
    expect(replace).not.toHaveBeenCalled();
  });

  it('reads a person waiting for approval as refused, and does not send them anywhere either', async () => {
    fetch.mockResolvedValue(answer(403, { error: 'pending_approval' }));

    expect(await read()).toEqual({ kind: 'refused' });
    expect(replace).not.toHaveBeenCalled();
  });

  it.each([
    ['another refusal', answer(403, { error: 'not_admin' })],
    ['a server error', answer(500)],
    ['an answer with no name', answer(200, { kind: 'person' })],
    ['an answer that is not JSON', new Response('<!doctype html>', { status: 200 })],
  ])('reads %s as an error', async (_, response) => {
    fetch.mockResolvedValue(response);

    expect(await read()).toEqual({ kind: 'error' });
    expect(replace).not.toHaveBeenCalled();
  });

  it('reads a fetch that throws as an error', async () => {
    fetch.mockRejectedValue(new TypeError('offline'));

    expect(await read()).toEqual({ kind: 'error' });
  });
});
