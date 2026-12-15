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

describe('send', () => {
  it('sends the method and the JSON body, same-origin, and answers ok with the body', async () => {
    const fetch = vi.fn(async (_input: RequestInfo | URL, _init?: RequestInit) => hatchSays(201, { key: 'ABC' }));
    const api = createApi(fetch);

    expect(await api.send('POST', '/api/lists', { key: 'ABC', name: 'Home' })).toEqual({ kind: 'ok', body: { key: 'ABC' } });

    const [path, init] = fetch.mock.calls[0];
    expect(path).toBe('/api/lists');
    expect(init).toMatchObject({
      method: 'POST',
      credentials: 'same-origin',
      headers: { Accept: 'application/json', 'Content-Type': 'application/json' },
      body: JSON.stringify({ key: 'ABC', name: 'Home' }),
    });
  });

  it('answers ok with a null body on a 204, as a delete does', async () => {
    expect(await createApi(async () => hatchSays(204)).send('DELETE', '/x')).toEqual({ kind: 'ok', body: null });
  });

  it('sends a DELETE with no body and no content type', async () => {
    const fetch = vi.fn(async (_input: RequestInfo | URL, _init?: RequestInit) => hatchSays(200, []));
    await createApi(fetch).send('DELETE', '/api/lists/ABC/members/p1');

    const [, init] = fetch.mock.calls[0];
    expect(init?.body).toBeUndefined();
    expect(init?.headers).toEqual({ Accept: 'application/json' });
  });

  it.each([
    [400, 'a list needs a name'],
    [403, 'only a list’s owner may add or remove its members'],
    [409, 'ABC is already taken'],
  ])('is refused on a %s, with the sentence Hatch gave as a JSON string', async (status, sentence) => {
    const api = createApi(async () => hatchSays(status, sentence));
    expect(await api.send('POST', '/x', {})).toEqual({ kind: 'refused', status, sentence });
  });

  it('takes a plain-text sentence the same way', async () => {
    const api = createApi(async () => new Response('ABC is already taken', { status: 409, headers: { 'Hatch-Revision': 'x' } }));
    expect(await api.send('POST', '/x', {})).toEqual({ kind: 'refused', status: 409, sentence: 'ABC is already taken' });
  });

  it('is unauthorized on a 401, and on a 403 pending approval', async () => {
    expect(await createApi(async () => hatchSays(401)).send('POST', '/x', {})).toEqual({ kind: 'unauthorized' });
    expect(await createApi(async () => hatchSays(403, { error: 'pending_approval' })).send('POST', '/x', {})).toEqual({ kind: 'unauthorized' });
  });

  it.each([
    ['a fetch that throws', () => Promise.reject(new TypeError('Failed to fetch'))],
    ['an answer with no Hatch-Revision', async () => aSignInPage()],
  ])('is no signal for %s', async (_, answer) => {
    expect(await createApi(answer).send('POST', '/x', {})).toEqual({ kind: 'no-signal' });
  });

  it.each([
    ['a 500', async () => hatchSays(500)],
    ['a 404', async () => hatchSays(404)],
    ['a body that is not JSON', async () => new Response('<oops>', { status: 200, headers: { 'Hatch-Revision': 'x' } })],
  ])('is failed for %s', async (_, answer) => {
    expect(await createApi(answer).send('POST', '/x', {})).toEqual({ kind: 'failed' });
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

describe('upload', () => {
  const form = () => {
    const body = new FormData();
    body.append('file', new Blob(['hello'], { type: 'text/plain' }), 'hello.txt');
    return body;
  };

  it('posts the form as it is, with no Content-Type so the browser writes the boundary', async () => {
    const fetch = vi.fn(async (_input: RequestInfo | URL, _init?: RequestInit) => hatchSays(200, { id: 'a1', fileName: 'hello.txt', contentType: 'text/plain' }));
    const body = form();

    const result = await createApi(fetch).upload<{ id: string }>('/api/attachments', body);

    expect(result).toEqual({ kind: 'ok', body: { id: 'a1', fileName: 'hello.txt', contentType: 'text/plain' } });
    const [path, init] = fetch.mock.calls[0];
    expect(path).toBe('/api/attachments');
    expect(init).toMatchObject({ method: 'POST', credentials: 'same-origin', headers: { Accept: 'application/json' } });
    expect(init?.body).toBe(body);
    expect(Object.keys(init?.headers as Record<string, string>)).not.toContain('Content-Type');
  });

  it('is unauthorized on a 401 and on a 403 pending approval', async () => {
    expect(await createApi(async () => hatchSays(401)).upload('/x', form())).toEqual({ kind: 'unauthorized' });
    expect(await createApi(async () => hatchSays(403, { error: 'pending_approval' })).upload('/x', form())).toEqual({ kind: 'unauthorized' });
  });

  it.each([400, 403, 409])('is refused on a %s, with the sentence Hatch gave', async (status) => {
    const api = createApi(async () => hatchSays(status, 'that file is empty'));
    expect(await api.upload('/x', form())).toEqual({ kind: 'refused', status, sentence: 'that file is empty' });
  });

  it('is no-signal for a fetch that throws, and for an answer with no Hatch-Revision', async () => {
    expect(await createApi(() => Promise.reject(new TypeError('Failed to fetch'))).upload('/x', form())).toEqual({ kind: 'no-signal' });
    expect(await createApi(async () => aSignInPage()).upload('/x', form())).toEqual({ kind: 'no-signal' });
  });

  it('is failed for a 500, and for a body that is not JSON', async () => {
    expect(await createApi(async () => hatchSays(500)).upload('/x', form())).toEqual({ kind: 'failed' });
    expect(await createApi(async () => new Response('<oops>', { status: 200, headers: { 'Hatch-Revision': 'x' } })).upload('/x', form())).toEqual({ kind: 'failed' });
  });
});
