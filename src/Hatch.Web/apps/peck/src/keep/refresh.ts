import type { Api, CallFailure } from './api';
import type { Commit, KeepDb } from './db';
import type { Failure, KeptList, ListFull, ListSummary, Owner } from './types';

export type Outcome = { kind: 'committed' } | { kind: 'failed'; reason: Failure };

export type RefreshDeps = {
  api: Api;
  db: () => Promise<KeepDb>;
  now: () => Date;
};

/**
 * One refresh: every list the person is in, each asked for with the mark the
 * phone holds. Everything is held in memory until every call has answered, and
 * then written in one transaction, so a refresh that fails or is cut off leaves
 * the last copy whole. A refresh already running is the one anybody else gets.
 */
export function createRefresh({ api, db, now }: RefreshDeps): () => Promise<Outcome> {
  let running: Promise<Outcome> | null = null;

  async function run(): Promise<Outcome> {
    let keep: KeepDb;
    let held: Map<string, KeptList>;
    let hasOwner: boolean;
    try {
      keep = await db();
      held = new Map((await keep.readLists()).map((row) => [row.key, row]));
      hasOwner = (await keep.readMeta('owner')) !== undefined;
    } catch {
      return { kind: 'failed', reason: 'storage' };
    }

    const listed = await api.call<unknown>('/api/lists');
    if (listed.kind === 'failed') return fail(listed.reason);
    if (listed.kind !== 'ok' || !Array.isArray(listed.body) || !listed.body.every(isSummary)) return fail('hatch-failing');
    const summaries = listed.body as ListSummary[];

    // In list order, so that when several calls fail the reason is the same one every time.
    const answers = await Promise.all(
      summaries.map((summary) =>
        api.call<unknown>(`/api/lists/${encodeURIComponent(summary.key)}/full`, held.get(summary.key)?.mark),
      ),
    );

    const at = now().getTime();
    const changes: Commit = { put: [], touch: [], remove: [] };

    for (const [index, answer] of answers.entries()) {
      const summary = summaries[index];
      if (answer.kind === 'failed') return fail(answer.reason);
      // Gone from this person since /lists was read: the next /lists settles it.
      if (answer.kind === 'missing') continue;
      if (answer.kind === 'unchanged') {
        if (held.has(summary.key)) changes.touch.push({ list: summary, answeredAt: at });
        continue;
      }
      if (!isFull(answer.body)) return fail('hatch-failing');
      changes.put.push({
        key: summary.key,
        myRole: summary.myRole,
        mark: answer.body.mark,
        answeredAt: at,
        list: summary,
        full: answer.body,
      });
    }

    // Only what Hatch's own list says takes a list off the phone.
    const named = new Set(summaries.map((summary) => summary.key));
    changes.remove = [...held.keys()].filter((key) => !named.has(key));

    if (!hasOwner) {
      const owner = await readOwner(api);
      if (owner.kind === 'failed') return fail(owner.reason);
      changes.owner = owner.owner;
    }

    try {
      await keep.commit(changes);
    } catch {
      return { kind: 'failed', reason: 'storage' };
    }
    return { kind: 'committed' };
  }

  return () => (running ??= run().finally(() => (running = null)));
}

const fail = (reason: Failure): Outcome => ({ kind: 'failed', reason });

async function readOwner(api: Api): Promise<{ kind: 'ok'; owner: Owner } | { kind: 'failed'; reason: CallFailure }> {
  const me = await api.call<{ kind?: unknown; name?: unknown } | null>('/api/me');
  if (me.kind === 'failed') return me;
  // A 204, or a kind of none, is a browser Hatch cannot name.
  if (me.kind !== 'ok' || me.body === null || me.body.kind === 'none') return { kind: 'failed', reason: 'signed-out' };
  if (typeof me.body.kind !== 'string' || typeof me.body.name !== 'string' || me.body.name === '') {
    return { kind: 'failed', reason: 'hatch-failing' };
  }
  return { kind: 'ok', owner: { kind: me.body.kind, name: me.body.name } };
}

const isObject = (value: unknown): value is Record<string, unknown> => typeof value === 'object' && value !== null;

const isSummary = (value: unknown): value is ListSummary =>
  isObject(value) && typeof value.key === 'string' && typeof value.myRole === 'string' && Array.isArray(value.members);

const isFull = (value: unknown): value is ListFull =>
  isObject(value) &&
  typeof value.key === 'string' &&
  typeof value.mark === 'string' &&
  Array.isArray(value.members) &&
  Array.isArray(value.open) &&
  Array.isArray(value.closed);
