/* What the demo's sample must be, whatever else it grows into: a board with
   every column, type and runner state on it, legal in the way the real API is
   legal, and dated as recent. */

import { describe, expect, it } from 'vitest';
import { ISSUE_TYPES, LEGAL_PARENT_TYPES } from '../../types';
import { runnerActivity } from '../../lib/runners';
import { sample, resolveSample } from './index';
import { allStrings } from './walk';

const DAY = 86_400_000;
const now = new Date('2031-03-14T09:30:00Z');
const resolved = resolveSample(sample, now);
const byKey = new Map(resolved.issues.map((issue) => [issue.key, issue]));

describe('the board', () => {
  it('has a card in every column, Draft to Done', () => {
    for (const status of resolved.statuses) {
      expect(resolved.issues.some((issue) => issue.statusId === status.id), status.name).toBe(true);
    }
    expect(resolved.statuses.map((s) => s.name)).toEqual(['Draft', 'Breakdown', 'Backlog', 'To Do', 'In Progress', 'In Review', 'Done']);
    expect(resolved.statuses.filter((s) => s.isTerminal).map((s) => s.name)).toEqual(['Done']);
  });

  it('has every issue type but the screening, the shaping and work, and about forty issues', () => {
    // Nothing files a screening, a shaping or a work ticket yet (HA-3730, HA-3863, HA-3855), and a sample one would shift the CAFE- keys the write tests name.
    for (const type of ISSUE_TYPES.filter((t) => t !== 'screening' && t !== 'shaping' && t !== 'work')) {
      expect(resolved.issues.some((issue) => issue.type === type), type).toBe(true);
    }
    expect(resolved.issues.length).toBeGreaterThanOrEqual(38);
    expect(resolved.issues.length).toBeLessThanOrEqual(42);
    expect(resolved.project.issueCount).toBe(resolved.issues.length);
  });

  it('numbers issues CAFE-n, once each', () => {
    const keys = resolved.issues.map((issue) => issue.key);
    expect(new Set(keys).size).toBe(keys.length);
    for (const key of keys) expect(key).toMatch(/^CAFE-\d+$/);
    expect(resolved.issues.every((issue) => issue.projectKey === resolved.project.key)).toBe(true);
  });

  it('hangs every issue under a parent the API would accept', () => {
    for (const issue of resolved.issues) {
      if (issue.parentKey === null) continue;
      const parent = byKey.get(issue.parentKey);
      expect(parent, `${issue.key} names a parent that exists`).toBeDefined();
      expect(LEGAL_PARENT_TYPES[issue.type], `${issue.key} under ${issue.parentKey}`).toContain(parent?.type);
    }
  });

  it('keeps children and dependents in step with the edges that declare them', () => {
    for (const issue of resolved.issues) {
      expect(issue.childKeys).toEqual(resolved.issues.filter((o) => o.parentKey === issue.key).map((o) => o.key));
      expect(issue.dependentKeys).toEqual(resolved.issues.filter((o) => o.dependsOnKeys.includes(issue.key)).map((o) => o.key));
    }
  });

  it('only waits on issues that exist, and never in a circle', () => {
    for (const issue of resolved.issues) {
      for (const target of issue.dependsOnKeys) expect(byKey.has(target), `${issue.key} waits on ${target}`).toBe(true);
    }
    const visiting = new Set<string>();
    const done = new Set<string>();
    const visit = (key: string): void => {
      if (done.has(key)) return;
      expect(visiting.has(key), `a dependency circle through ${key}`).toBe(false);
      visiting.add(key);
      for (const next of byKey.get(key)?.dependsOnKeys ?? []) visit(next);
      visiting.delete(key);
      done.add(key);
    };
    for (const issue of resolved.issues) visit(issue.key);
    expect(resolved.issues.some((issue) => issue.dependsOnKeys.length > 0)).toBe(true);
  });
});

describe('what a ticket can carry', () => {
  it('has a due date, a future ready date, a stalled mark and a dangerous flag', () => {
    expect(resolved.issues.some((issue) => issue.dueAt !== null && Date.parse(issue.dueAt) > now.getTime())).toBe(true);
    expect(resolved.issues.some((issue) => issue.readyAt !== null && Date.parse(issue.readyAt) > now.getTime())).toBe(true);
    const stalled = resolved.issues.filter((issue) => issue.stalledAt !== null);
    expect(stalled.length).toBeGreaterThanOrEqual(1);
    for (const issue of stalled) expect(issue.stalledWhy, issue.key).toBeTruthy();
    const dangerous = resolved.issues.filter((issue) => issue.dangerous !== null);
    expect(dangerous.length).toBeGreaterThanOrEqual(1);
    for (const issue of dangerous) {
      expect(issue.dangerous?.length, issue.key).toBeLessThan(200);
      expect(issue.dangerousOwn, issue.key).toBe(issue.dangerous);
    }
  });

  it('has task lists to tick, and a to-do tied to an issue', () => {
    const boxes = resolved.issues.filter((issue) => /- \[[ x]\] /.test(`${issue.description}\n${issue.specification}`));
    expect(boxes.length).toBeGreaterThanOrEqual(3);
    expect(resolved.issues.some((issue) => (issue.todos ?? []).length > 0)).toBe(true);
    const known = new Set(resolved.todos.map((todo) => todo.key));
    for (const issue of resolved.issues) for (const todo of issue.todos ?? []) expect(known.has(todo.key), todo.key).toBe(true);
  });

  it('asks one question that is still open, with two or more options', () => {
    const open = resolved.questions.filter((q) => q.answers.length === 0 && (q.options?.length ?? 0) >= 2);
    expect(open.length).toBeGreaterThanOrEqual(1);
    for (const q of resolved.questions) {
      expect(q.options?.filter((o) => o.recommended).length ?? 0, `question ${q.id}`).toBeLessThanOrEqual(1);
    }
    expect(resolved.questions.some((q) => q.answers.length > 0)).toBe(true);
  });

  it('writes each question twice, as a question and as a comment with the same id', () => {
    for (const q of resolved.questions) {
      const written = (resolved.comments[q.issueKey] ?? []).find((c) => c.id === q.id);
      expect(written?.kind, `question ${q.id}`).toBe('question');
      expect(written?.body).toBe(q.body);
      expect(q.issueTitle).toBe(byKey.get(q.issueKey)?.title);
      for (const answer of q.answers) {
        expect(answer.kind).toBe('answer');
        expect(answer.answersId).toBe(q.id);
      }
    }
  });

  it('has comments, events or sessions on most issues, and numbers each once', () => {
    const busy = resolved.issues.filter(
      (issue) =>
        (resolved.comments[issue.key] ?? []).length > 0 ||
        (resolved.events[issue.key] ?? []).length > 1 ||
        (resolved.workLogs[issue.key]?.own.sessions ?? 0) > 0,
    );
    expect(busy.length).toBeGreaterThanOrEqual(30);
    expect(resolved.issues.filter((issue) => (resolved.comments[issue.key] ?? []).length > 0).length).toBeGreaterThanOrEqual(30);
    const commentIds = Object.values(resolved.comments).flat().map((c) => c.id);
    expect(new Set(commentIds).size).toBe(commentIds.length);
    const eventIds = Object.values(resolved.events).flat().map((e) => e.id);
    expect(new Set(eventIds).size).toBe(eventIds.length);
    for (const key of Object.keys(resolved.events)) expect(byKey.has(key), key).toBe(true);
  });

  it('lists events newest first, with the creation last', () => {
    for (const issue of resolved.issues) {
      const events = resolved.events[issue.key];
      const times = events.map((e) => Date.parse(e.at));
      expect([...times].sort((a, b) => b - a), issue.key).toEqual(times);
      expect(events[events.length - 1].kind, issue.key).toBe('created');
    }
  });

  it('adds up each work log from its sessions, and each epic from everything beneath it', () => {
    for (const [key, log] of Object.entries(resolved.workLogs)) {
      expect(log.own.sessions, key).toBe(log.entries.length);
      expect(log.totals.sessions, key).toBeGreaterThanOrEqual(log.own.sessions);
      expect(log.totals.totalTokens, key).toBeGreaterThanOrEqual(log.own.totalTokens);
      for (const entry of log.entries) {
        expect(entry.totalTokens).toBe(entry.inputTokens + entry.outputTokens + entry.cacheCreationTokens + entry.cacheReadTokens);
        expect(Date.parse(entry.endedAt)).toBeGreaterThan(Date.parse(entry.startedAt));
      }
    }
    expect(resolved.workLogs['CAFE-1'].totals.sessions).toBeGreaterThan(resolved.workLogs['CAFE-1'].own.sessions);
  });
});

describe('the pages beyond the board', () => {
  it('shows runners that are working, idle, waiting on usage and gone', () => {
    const states = new Set(resolved.runners.map((runner) => runnerActivity(runner, now)));
    expect([...states].sort()).toEqual(['exhausted', 'gone', 'idle', 'working']);
  });

  it('names a runner for every claimed issue, and an issue for every working runner', () => {
    for (const issue of resolved.issues.filter((i) => i.claim !== null)) {
      const runner = resolved.runners.find((r) => r.name === issue.claim?.runner);
      expect(runner?.claimKey, issue.key).toBe(issue.key);
    }
    for (const runner of resolved.runners.filter((r) => r.claimKey !== null)) {
      expect(byKey.get(runner.claimKey ?? '')?.claim?.runner, runner.name).toBe(runner.name);
    }
  });

  it('has four or five people, one of them the admin the demo signs in as', () => {
    expect(resolved.people.length).toBeGreaterThanOrEqual(4);
    expect(resolved.people.length).toBeLessThanOrEqual(5);
    const admin = resolved.people.find((person) => person.name === resolved.me.name);
    expect(admin?.role).toBe('admin');
    expect(resolved.me.role).toBe('admin');
  });

  it('fills dreams, capabilities, lists and playbooks', () => {
    expect(resolved.dreams.length).toBeGreaterThanOrEqual(3);
    expect(resolved.lists.length).toBeGreaterThanOrEqual(2);
    for (const todo of resolved.todos) expect(resolved.lists.some((list) => list.key === todo.listKey), todo.key).toBe(true);
    for (const [key, list] of Object.entries(resolved.capabilities)) {
      expect(byKey.get(key)?.type, key).toBe('ambition');
      expect(list.length).toBeGreaterThanOrEqual(3);
      for (const capability of list) for (const epic of capability.servedBy) expect(byKey.get(epic)?.type, epic).toBe('epic');
    }
    const columns = new Set(resolved.statuses.map((s) => s.id));
    expect(resolved.playbooks.length).toBeGreaterThanOrEqual(4);
    for (const playbook of resolved.playbooks) {
      expect(columns.has(playbook.fromStatusId) && columns.has(playbook.toStatusId), `playbook ${playbook.id}`).toBe(true);
      expect(['haiku', 'sonnet', 'opus', 'fable'], `playbook ${playbook.id}`).toContain(playbook.model);
    }
  });

  it('builds a work ticket the way it builds a story, To Do to In Progress and In Progress to In Review', () => {
    // No work ticket is in the sample (HA-3855), so the playbook rows are checked directly: a story
    // on each row is the proof that a work ticket, which the row names beside it, would be built the same way.
    const byName = new Map(resolved.statuses.map((s) => [s.name, s.id]));
    const toInProgress = resolved.playbooks.find((p) => p.fromStatusId === byName.get('To Do') && p.toStatusId === byName.get('In Progress'));
    const toInReview = resolved.playbooks.find((p) => p.fromStatusId === byName.get('In Progress') && p.toStatusId === byName.get('In Review'));
    expect(toInProgress?.types, 'To Do -> In Progress').toContain('work');
    expect(toInProgress?.types, 'To Do -> In Progress').toContain('story');
    expect(toInReview?.types, 'In Progress -> In Review').toContain('work');
    expect(toInReview?.types, 'In Progress -> In Review').toContain('story');
  });
});

describe('time', () => {
  const dates = (value: unknown): number[] =>
    allStrings(value)
      .filter((s) => /^\d{4}-\d\d-\d\dT/.test(s))
      .map((s) => Date.parse(s));

  it('leaves no marker behind once resolved', () => {
    expect(allStrings(resolved).filter((s) => s.startsWith('@'))).toEqual([]);
  });

  it('reads as recent whenever the page loads', () => {
    for (const load of [new Date('2026-12-10T00:00:00Z'), new Date('2031-03-14T09:30:00Z'), new Date('2044-07-01T23:59:00Z')]) {
      const { knownFailures, ...rest } = resolveSample(sample, load);
      const when = dates(rest);
      expect(when.length).toBeGreaterThan(100);
      expect(Math.min(...when)).toBeGreaterThanOrEqual(load.getTime() - 60 * DAY);
      expect(Math.max(...when)).toBeLessThanOrEqual(load.getTime() + 30 * DAY);

      // A known failure goes stale after 90 days, so the sample holds one older than that.
      const confirmed = knownFailures.map((f) => Date.parse(f.confirmedAt));
      expect(Math.min(...confirmed)).toBeGreaterThanOrEqual(load.getTime() - 180 * DAY);
      expect(Math.max(...confirmed)).toBeLessThanOrEqual(load.getTime());
    }
  });

  it('keeps the frozen sample as it was', () => {
    expect(allStrings(sample).some((s) => s.startsWith('@-'))).toBe(true);
  });

  it('refuses a marker with a typo', () => {
    for (const bad of ['@-3x', '@3h', '@-h', '@-3 h', '@now', '@']) {
      expect(() => resolveSample({ at: bad }, now), bad).toThrow();
    }
    expect(resolveSample({ at: '@-90m' }, now).at).toBe('2031-03-14T08:00:00.000Z');
    expect(resolveSample({ at: '@+2d' }, now).at).toBe('2031-03-16T09:30:00.000Z');
  });
});
