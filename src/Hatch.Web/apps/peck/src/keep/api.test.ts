import { describe, expect, it, vi } from 'vitest';
import { createApi } from './api';
import { aSignInPage, hatchSays } from './testKit';

describe('post', () => {
  it('sends the body as JSON, same-origin, and answers ok with the body', async () => {
    const fetch = vi.fn(async (_input: RequestInfo | URL, _init?: RequestInit) =>
      hatchSays(200, { results: [{ id: '1', outcome: 'written' }] }),
    );
    const api = createApi(fetch);

    const result = await api.post<{ results: unknown[] }>('/api/todos/changes', { changes: [{ id: '1' }] });

    expect(result).toEqual({ kind: 'ok', body: { results: [{ id: '1', outcome: 'written' }] } });
    const [path, init] = fetch.mock.calls[0];
    expect(path).toBe('/api/todos/changes');
    expect(init).toMatchObject({
      method: 'POST',
      credentials: 'same-origin',
      headers: { Accept: 'application/json', 'Content-Type': 'application/json' },
      body: JSON.stringify({ changes: [{ id: '1' }] }),
    });
  });

  it('is unauthorized on a 401', async () => {
    const api = createApi(async () => hatchSays(401));
    expect(await api.post('/x', {})).toEqual({ kind: 'unauthorized' });
  });

  it('is unauthorized on a 403 pending approval, and failed on another refusal', async () => {
    const pending = createApi(async () => hatchSays(403, { error: 'pending_approval' }));
    expect(await pending.post('/x', {})).toEqual({ kind: 'unauthorized' });

    const other = createApi(async () => hatchSays(403, { error: 'peck_off' }));
    expect(await other.post('/x', {})).toEqual({ kind: 'failed' });
  });

  it('is unreadable on a 400, taking a JSON string sentence', async () => {
    const api = createApi(async () => hatchSays(400, 'send it again, differently'));
    expect(await api.post('/x', {})).toEqual({ kind: 'unreadable', sentence: 'send it again, differently' });
  });

  it('is unreadable on a 400, taking plain text the same way', async () => {
    const api = createApi(async () => new Response('plain refusal', { status: 400, headers: { 'Hatch-Revision': 'x' } }));
    expect(await api.post('/x', {})).toEqual({ kind: 'unreadable', sentence: 'plain refusal' });
  });

  it('is unreadable with a default sentence where Hatch gives none', async () => {
    const api = createApi(async () => new Response(null, { status: 400, headers: { 'Hatch-Revision': 'x' } }));
    expect(await api.post('/x', {})).toEqual({ kind: 'unreadable', sentence: 'Hatch could not read this change' });
  });

  const unhappy: [string, () => Promise<Response>][] = [
    ['a fetch that throws', () => Promise.reject(new TypeError('Failed to fetch'))],
    ['an answer with no Hatch-Revision', async () => aSignInPage()],
    ['a 500', async () => hatchSays(500)],
    ['a body that is not JSON', async () => new Response('<oops>', { status: 200, headers: { 'Hatch-Revision': 'x' } })],
  ];

  it.each(unhappy)('is failed for %s', async (_, answer) => {
    const api = createApi(answer);
    expect(await api.post('/x', {})).toEqual({ kind: 'failed' });
  });
});

describe('signOut', () => {
  it('posts to the sign-out route, same-origin', async () => {
    const fetch = vi.fn(async (_input: RequestInfo | URL, _init?: RequestInit) => hatchSays(204));
    const api = createApi(fetch);

    expect(await api.signOut()).toBe(true);

    const [path, init] = fetch.mock.calls[0];
    expect(path).toBe('/api/auth/sign-out');
    expect(init).toMatchObject({ method: 'POST', credentials: 'same-origin' });
  });

  it.each([
    ['a 204', () => hatchSays(204)],
    ['a 401', () => hatchSays(401)],
    ['a 500', () => hatchSays(500)],
  ])('counts %s as read, since it carries Hatch-Revision', async (_, answer) => {
    const api = createApi(async () => answer());
    expect(await api.signOut()).toBe(true);
  });

  it.each([
    ['an answer with no Hatch-Revision', async () => aSignInPage()],
    ['a fetch that throws', () => Promise.reject(new TypeError('Failed to fetch'))],
  ])('is not read for %s', async (_, answer) => {
    const api = createApi(answer);
    expect(await api.signOut()).toBe(false);
  });
});
