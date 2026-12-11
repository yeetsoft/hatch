/* What more than one write needs: the clock, a numbered event at the head of an
   issue's history, and the issue a path names. A write changes `ctx.state` and
   nothing else, so the sample is never touched and a reload starts afresh. */

import type { Issue, IssueEventKind } from '../../../types';
import { notFound } from '../router';
import type { RouteContext } from '../router';
import type { DemoState } from '../state';

/** The real clock, not the moment the page loaded: a thing made now is dated now. */
export function nowIso(): string {
  return new Date().toISOString();
}

export function issueOf(state: DemoState, key: string): Issue | undefined {
  return state.issues.find((candidate) => candidate.key === key);
}

/** The issue the path names, or the 404 that says there is none. */
export function withIssue(handle: (issue: Issue, ctx: RouteContext) => Response): (ctx: RouteContext) => Response {
  return (ctx) => {
    const key = ctx.params.key;
    const issue = issueOf(ctx.state, key);
    return issue === undefined ? notFound(`There is no issue ${key}.`) : handle(issue, ctx);
  };
}

function highestEventId(state: DemoState): number {
  let highest = 0;
  for (const events of Object.values(state.events)) {
    for (const event of events) highest = Math.max(highest, event.id);
  }
  return highest;
}

/** Writes an event on `key`, newest first, as the API answers them. */
export function addEvent(state: DemoState, key: string, kind: IssueEventKind, payload: Record<string, unknown> | null, at: string): void {
  const event = { id: highestEventId(state) + 1, actor: state.me.name, kind, payload, at };
  state.events[key] = [event, ...(state.events[key] ?? [])];
}

/** The number after the last dash of a key such as `CAFE-12`, or 0. */
export function numberOf(key: string): number {
  const number = Number(key.slice(key.lastIndexOf('-') + 1));
  return Number.isInteger(number) ? number : 0;
}
