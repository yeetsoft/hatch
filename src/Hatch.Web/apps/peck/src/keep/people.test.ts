import { IDBFactory } from 'fake-indexeddb';
import { describe, expect, it, vi } from 'vitest';
import { openKeepDb } from './db';
import { createKeep } from './keep';
import { aSignInPage, createHatch, fakeSession, hatchSays, summary } from './testKit';

const AT = Date.UTC(2026, 11, 5, 9, 14);

function setup(options: { onLine?: () => boolean } = {}) {
  const hatch = createHatch();
  const factory = new IDBFactory();
  const keep = createKeep({ fetch: hatch.fetch, indexedDB: factory, session: fakeSession(), onLine: options.onLine, now: () => new Date(AT) });
  const when = (call: string, answer: () => Response) => void hatch.state.answers.set(call, answer);
  const sent = (method: string, path: string) => hatch.fetch.mock.calls.find(([called, init]) => called === path && init?.method === method)?.[1];
  return { hatch, factory, keep, when, sent };
}

describe('making a list', () => {
  it('makes it, brings it onto the phone, and remembers it as the one used last', async () => {
    const { hatch, factory, keep, when, sent } = setup();
    hatch.hold('AAA', 'a1');
    await keep.refresh();
    when('POST /api/lists', () => {
      hatch.hold('NEW', 'n1', []);
      return hatchSays(201, summary('NEW'));
    });

    expect(await keep.makeList('new', 'A new one')).toEqual({ kind: 'ok' });

    expect(JSON.parse(String(sent('POST', '/api/lists')?.body))).toEqual({ key: 'new', name: 'A new one' });
    const db = await openKeepDb(factory);
    expect((await db.readLists()).map((row) => row.key)).toEqual(['AAA', 'NEW']);
    db.close();
    expect(await keep.lastList()).toBe('NEW');
  });

  it('offline, fetches nothing, queues nothing and tells nobody', async () => {
    const { hatch, keep } = setup({ onLine: () => false });
    const told = vi.fn();
    keep.subscribe(told);

    expect(await keep.makeList('NEW', 'A new one')).toEqual({ kind: 'no-signal' });
    expect(await keep.addMember('AAA', 'p2')).toEqual({ kind: 'no-signal' });
    expect(await keep.removeMember('AAA', 'p2')).toEqual({ kind: 'no-signal' });
    expect(await keep.readPeople()).toBeNull();

    expect(hatch.fetch).not.toHaveBeenCalled();
    expect(told).not.toHaveBeenCalled();
    expect(await keep.readChanges()).toEqual([]);
  });

  it('hands back the sentence Hatch refused with, and changes nothing', async () => {
    const { hatch, keep, when } = setup();
    hatch.hold('AAA', 'a1');
    await keep.refresh();
    when('POST /api/lists', () => hatchSays(409, 'NEW is already taken'));

    expect(await keep.makeList('NEW', 'A new one')).toEqual({ kind: 'refused', status: 409, sentence: 'NEW is already taken' });

    expect(await keep.lastList()).toBeUndefined();
  });

  it('marks the phone refused where Hatch does not know who is asking', async () => {
    const { keep, when } = setup();
    when('POST /api/lists', () => hatchSays(401));

    expect(await keep.makeList('NEW', 'A new one')).toEqual({ kind: 'signed-out' });
    expect(keep.signedOut()).toBe(true);
  });

  it('is no signal for a sign-in page in the way, and nothing is remembered', async () => {
    const { keep, when } = setup();
    when('POST /api/lists', () => aSignInPage());

    expect(await keep.makeList('NEW', 'A new one')).toEqual({ kind: 'no-signal' });
    expect(await keep.lastList()).toBeUndefined();
  });
});

describe('changing a list’s people', () => {
  it('adds a person as a member and refreshes, so the new people come in', async () => {
    const { hatch, keep, when, sent } = setup();
    hatch.hold('AAA', 'a1');
    await keep.refresh();
    when('PUT /api/lists/AAA/members/p2', () => {
      hatch.hold('AAA', 'a2');
      return hatchSays(200, []);
    });
    const before = hatch.callsTo('/api/lists/AAA/full').length;

    expect(await keep.addMember('AAA', 'p2')).toEqual({ kind: 'ok' });

    expect(hatch.callsTo('/api/lists/AAA/full').length).toBe(before + 1);
    expect((await keep.readList('AAA'))?.mark).toBe('a2');
    expect(sent('PUT', '/api/lists/AAA/members/p2')).toMatchObject({ body: JSON.stringify({ role: 'member' }) });
  });

  it('removes a person, or hands back the sentence of a refusal', async () => {
    const { hatch, keep, when } = setup();
    hatch.hold('AAA', 'a1');
    await keep.refresh();
    when('DELETE /api/lists/AAA/members/p1', () => hatchSays(409, 'AAA would be left with no owner'));
    when('DELETE /api/lists/AAA/members/p2', () => hatchSays(200, []));

    expect(await keep.removeMember('AAA', 'p1')).toEqual({ kind: 'refused', status: 409, sentence: 'AAA would be left with no owner' });
    expect(await keep.removeMember('AAA', 'p2')).toEqual({ kind: 'ok' });
  });

  it('hands back the sentence of a 403 for somebody who is not the owner', async () => {
    const { hatch, keep, when } = setup();
    hatch.hold('AAA', 'a1', undefined, 'member');
    await keep.refresh();
    when('PUT /api/lists/AAA/members/p2', () => hatchSays(403, 'only a list’s owner may add or remove its members'));

    expect(await keep.addMember('AAA', 'p2')).toEqual({ kind: 'refused', status: 403, sentence: 'only a list’s owner may add or remove its members' });
  });
});

describe('reading who could be added', () => {
  it('reads the people Hatch lists for an assignee, and only the people', async () => {
    const { keep, when } = setup();
    when('GET /api/assignees', () =>
      hatchSays(200, {
        me: { kind: 'person', id: 'p1', name: 'Mary' },
        assignees: [
          { kind: 'person', id: 'p1', name: 'Mary' },
          { kind: 'key', id: 'k1', name: 'a runner' },
          { kind: 'person', id: 'p2', name: 'Theo' },
        ],
      }),
    );

    expect(await keep.readPeople()).toEqual([
      { id: 'p1', name: 'Mary' },
      { id: 'p2', name: 'Theo' },
    ]);
  });

  it('reads nobody where Hatch will not say', async () => {
    const { keep, when } = setup();
    when('GET /api/assignees', () => hatchSays(500));

    expect(await keep.readPeople()).toBeNull();
  });
});

describe('reading the caller’s own keys', () => {
  it('keeps the live keys that are the caller’s own, by yours, apiKeyId and revokedAt', async () => {
    const { keep, when } = setup();
    when('GET /api/runners', () =>
      hatchSays(200, [
        { name: 'Loop One', yours: true, apiKeyId: 'k1', revokedAt: null },
        { name: 'Loop Two', yours: true, apiKeyId: 'k2', revokedAt: '2099-01-01T00:00:00+00:00' },
        { name: 'Loop Revoked', yours: true, apiKeyId: 'k3', revokedAt: '2020-01-01T00:00:00+00:00' },
        { name: 'Somebody Else’s', yours: false, apiKeyId: 'k4', revokedAt: null },
        { name: 'No key of its own', yours: true, apiKeyId: null, revokedAt: null },
      ]),
    );

    expect(await keep.readOwnKeys()).toEqual([
      { id: 'k1', name: 'Loop One' },
      { id: 'k2', name: 'Loop Two' },
    ]);
  });

  it('reads nothing where Hatch will not say', async () => {
    const { keep, when } = setup();
    when('GET /api/runners', () => hatchSays(500));

    expect(await keep.readOwnKeys()).toBeNull();
  });

  it('offline, reads nothing and fetches nothing', async () => {
    const { hatch, keep } = setup({ onLine: () => false });

    expect(await keep.readOwnKeys()).toBeNull();
    expect(hatch.fetch).not.toHaveBeenCalled();
  });
});

describe('changing a list’s agent', () => {
  it('lets a key in, by its apiKeyId, and refreshes so the new agent comes in', async () => {
    const { hatch, keep, when, sent } = setup();
    hatch.hold('AAA', 'a1');
    await keep.refresh();
    when('PUT /api/lists/AAA/agent', () => {
      hatch.hold('AAA', 'a2');
      return hatchSays(200, []);
    });
    const before = hatch.callsTo('/api/lists/AAA/full').length;

    expect(await keep.putAgent('AAA', 'k1')).toEqual({ kind: 'ok' });

    expect(hatch.callsTo('/api/lists/AAA/full').length).toBe(before + 1);
    expect((await keep.readList('AAA'))?.mark).toBe('a2');
    expect(sent('PUT', '/api/lists/AAA/agent')).toMatchObject({ body: JSON.stringify({ apiKeyId: 'k1' }) });
  });

  it('takes it out, or hands back the sentence of a refusal', async () => {
    const { hatch, keep, when } = setup();
    hatch.hold('AAA', 'a1');
    await keep.refresh();
    when('DELETE /api/lists/AAA/agent', () => hatchSays(200, []));
    when('PUT /api/lists/AAA/agent', () => hatchSays(400, 'there is no such key'));

    expect(await keep.removeAgent('AAA')).toEqual({ kind: 'ok' });
    expect(await keep.putAgent('AAA', 'k9')).toEqual({ kind: 'refused', status: 400, sentence: 'there is no such key' });
  });

  it('offline, fetches nothing and is no signal', async () => {
    const { hatch, keep } = setup({ onLine: () => false });

    expect(await keep.putAgent('AAA', 'k1')).toEqual({ kind: 'no-signal' });
    expect(await keep.removeAgent('AAA')).toEqual({ kind: 'no-signal' });
    expect(hatch.fetch).not.toHaveBeenCalled();
  });
});
