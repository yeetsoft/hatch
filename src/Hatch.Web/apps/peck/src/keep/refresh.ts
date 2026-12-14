import type { Api } from './api';
import type { Commit, KeepDb } from './db';
import { sessionIn } from './workSession';
import type { Failure, HeardName, KeptList, KeptProject, ListFull, ListSummary } from './types';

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
    const [projected, me, working, ...answers] = await Promise.all([
      api.call<unknown>('/api/projects'),
      api.readMe(),
      api.call<unknown>('/api/me/work-sessions/running'),
      ...summaries.map((summary) =>
        api.call<unknown>(`/api/lists/${encodeURIComponent(summary.key)}/full`, held.get(summary.key)?.mark),
      ),
    ]);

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

    // The projects a ticket may be filed into, key and name only. A read that failed, or answered anything
    // else, leaves the last list as it was and costs the refresh nothing.
    const projects = projectsFrom(projected);
    if (projects) changes.projects = projects;

    // The session running, on this or another device. A read that failed or answered anything else leaves the copy as it was.
    const running = working.kind === 'ok' ? sessionIn(working.body) : undefined;
    if (running !== undefined && (running === null || running.endedAt === null)) {
      changes.workSession = running === null ? null : { id: running.id, startedAt: running.startedAt };
    }

    // Only what Hatch's own list says takes a list off the phone.
    const named = new Set(summaries.map((summary) => summary.key));
    changes.remove = [...held.keys()].filter((key) => !named.has(key));

    // Who is there, and whether they keep a clock. With no owner on the phone a failed read fails the refresh;
    // with one, a failure is ignored and the last value stands.
    if (!hasOwner) {
      if (me.kind === 'failed') return fail(me.reason);
      changes.owner = me.owner;
    }
    if (me.kind === 'ok' && me.clock !== undefined) changes.clock = me.clock;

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

/** `key` and `name` of every board in an answer from `GET /api/projects`, or undefined where it is not that. A list is never kept. */
function projectsFrom(answer: { kind: string; body?: unknown }): KeptProject[] | undefined {
  if (answer.kind !== 'ok' || !Array.isArray(answer.body)) return undefined;
  const items: unknown[] = answer.body;
  if (!items.every((item) => isObject(item) && typeof item.key === 'string' && typeof item.name === 'string')) return undefined;
  return (items as Record<string, unknown>[])
    .filter((item) => item.kind !== 'list')
    .map((item) => ({ key: item.key as string, name: item.name as string }));
}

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
