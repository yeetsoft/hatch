import type { Api } from './api';
import type { Commit, KeepDb } from './db';
import type { Failure, HeardName, KeptList, ListFull, ListSummary } from './types';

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

    // The names each list has heard from, for every list whose whole copy is new, or whose copy never had them.
    // Asked in parallel with no mark: the route has none to compare against.
    const heards = await Promise.all(
      answers.map((answer, index) => {
        const summary = summaries[index];
        const needed = answer.kind === 'ok' || (answer.kind === 'unchanged' && held.get(summary.key)?.heard === undefined);
        return needed ? api.call<unknown>(`/api/lists/${encodeURIComponent(summary.key)}/heard`) : null;
      }),
    );

    const at = now().getTime();
    const changes: Commit = { put: [], touch: [], remove: [] };

    for (const [index, answer] of answers.entries()) {
      const summary = summaries[index];
      const before = held.get(summary.key);
      if (answer.kind === 'failed') return fail(answer.reason);
      // Gone from this person since /lists was read: the next /lists settles it.
      if (answer.kind === 'missing') continue;

      let heard: HeardName[] | undefined = before?.heard;
      const asked = heards[index];
      if (asked) {
        if (asked.kind === 'failed') return fail(asked.reason);
        if (asked.kind === 'ok') {
          if (!isHeard(asked.body)) return fail('hatch-failing');
          heard = asked.body;
        } else if (asked.kind !== 'missing') return fail('hatch-failing');
        // A 404 keeps the names the copy had.
      }

      if (answer.kind === 'unchanged') {
        if (!before) continue;
        if (asked && heard !== undefined) {
          // `touch` cannot carry the names, so a copy that gains them is put whole.
          changes.put.push({ ...before, myRole: summary.myRole, list: summary, answeredAt: at, heard });
        } else {
          changes.touch.push({ list: summary, answeredAt: at });
        }
        continue;
      }
      if (!isFull(answer.body)) return fail('hatch-failing');
      const madeKeys = prunedMadeKeys(before?.madeKeys, answer.body);
      changes.put.push({
        key: summary.key,
        myRole: summary.myRole,
        mark: answer.body.mark,
        answeredAt: at,
        list: summary,
        full: answer.body,
        ...(madeKeys && { madeKeys }),
        ...(heard && { heard }),
      });
    }

    // Only what Hatch's own list says takes a list off the phone.
    const named = new Set(summaries.map((summary) => summary.key));
    changes.remove = [...held.keys()].filter((key) => !named.has(key));

    if (!hasOwner) {
      const owner = await api.readOwner();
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

/** `madeKeys` kept across a refresh, with an id whose key Hatch no longer shows (gone from both `open` and `closed`) dropped. */
function prunedMadeKeys(madeKeys: Record<string, string> | undefined, full: ListFull): Record<string, string> | undefined {
  if (!madeKeys) return undefined;
  const present = new Set([...full.open, ...full.closed].map((todo) => todo.key));
  const kept = Object.fromEntries(Object.entries(madeKeys).filter(([, key]) => present.has(key)));
  return Object.keys(kept).length > 0 ? kept : undefined;
}

const isObject = (value: unknown): value is Record<string, unknown> => typeof value === 'object' && value !== null;

const isHeard = (value: unknown): value is HeardName[] =>
  Array.isArray(value) && value.every((one) => isObject(one) && typeof one.name === 'string');

const isSummary = (value: unknown): value is ListSummary =>
  isObject(value) && typeof value.key === 'string' && typeof value.myRole === 'string' && Array.isArray(value.members);

const isFull = (value: unknown): value is ListFull =>
  isObject(value) &&
  typeof value.key === 'string' &&
  typeof value.mark === 'string' &&
  Array.isArray(value.members) &&
  Array.isArray(value.open) &&
  Array.isArray(value.closed);
