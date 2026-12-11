/* One actor's events over a range: what they did, to which issues, as a rate
   along an axis, and bracketed into the sessions it adds up to. */

import type { ActivityEvent, ActivityKindCount, ActivityReport, ActivityReportIssue, ActivitySeriesPoint, ActivitySession } from '../../../types';
import { cardOf } from '../cards';
import { countOf, numbersOf } from '../filters';
import { get, json, type Route } from '../router';
import type { DemoState } from '../state';

const MINUTE = 60_000;
const HOUR = 60 * MINUTE;
const DAY = 24 * HOUR;
const MOST_EVENTS = 200;
/** The most buckets one read draws; a longer range keeps its newest. */
const MOST_BUCKETS = 400;
const iso = (at: number): string => new Date(at).toISOString();

function timeOf(query: URLSearchParams, name: string, fallback: number): number {
  const at = Date.parse(query.get(name) ?? '');
  return Number.isNaN(at) ? fallback : at;
}

/** A whole number within bounds, or the fallback. */
function boundedOf(query: URLSearchParams, name: string, fallback: number, min: number, max: number): number {
  const value = countOf(query, name, fallback);
  return value >= min && value <= max ? value : fallback;
}

/** Counts by kind, most first, then by name. */
function kindsOf(events: { kind: string }[]): ActivityKindCount[] {
  const counts = new Map<string, number>();
  for (const event of events) counts.set(event.kind, (counts.get(event.kind) ?? 0) + 1);
  return [...counts.entries()].map(([kind, count]) => ({ kind, count })).sort((a, b) => b.count - a.count || a.kind.localeCompare(b.kind));
}

function sessionsOf(events: ActivityEvent[], gapMinutes: number, leadMinutes: number): ActivitySession[] {
  const ascending = [...events].sort((a, b) => Date.parse(a.at) - Date.parse(b.at) || a.id - b.id);
  const runs: ActivityEvent[][] = [];
  for (const event of ascending) {
    const run = runs[runs.length - 1];
    const previous = run?.[run.length - 1];
    if (run !== undefined && previous !== undefined && Date.parse(event.at) - Date.parse(previous.at) <= gapMinutes * MINUTE) run.push(event);
    else runs.push([event]);
  }
  return runs
    .map((run) => {
      const from = Date.parse(run[0].at);
      const to = Date.parse(run[run.length - 1].at);
      return {
        from: iso(from),
        to: iso(to),
        events: run.length,
        issueKeys: [...new Set(run.map((event) => event.issueKey))],
        estimatedMinutes: Math.round((to - from) / MINUTE) + leadMinutes,
      };
    })
    .reverse();
}

function reportOf(state: DemoState, query: URLSearchParams): Response {
  const actor = query.get('actor');
  if (actor === null || actor === '') return json({ error: 'An actor is required.' }, 400);

  const to = timeOf(query, 'to', state.now.getTime());
  const from = timeOf(query, 'from', to - 14 * DAY);
  const projectIds = numbersOf(query, 'projectId');
  const offsetRaw = Number(query.get('offsetMinutes'));
  const offsetMinutes = Number.isFinite(offsetRaw) ? Math.trunc(offsetRaw) : 0;
  const windowDays = boundedOf(query, 'window', 7, 1, 90);
  const gapMinutes = boundedOf(query, 'gap', 30, 1, 1440);
  const leadMinutes = boundedOf(query, 'lead', 15, 0, 240);

  const byKeyMap = new Map(state.issues.map((issue) => [issue.key, issue]));
  const mine: ActivityEvent[] = Object.entries(state.events)
    .flatMap(([issueKey, events]) => events.map((event) => ({ ...event, issueKey })))
    .filter((event) => {
      const issue = byKeyMap.get(event.issueKey);
      if (issue === undefined || event.actor !== actor) return false;
      if (projectIds.length > 0 && !projectIds.includes(issue.projectId)) return false;
      const at = Date.parse(event.at);
      return at >= from && at < to;
    })
    .sort((a, b) => Date.parse(b.at) - Date.parse(a.at) || b.id - a.id);

  const issues: ActivityReportIssue[] = [...new Set(mine.map((event) => event.issueKey))].flatMap((key) => {
    const issue = byKeyMap.get(key);
    if (issue === undefined) return [];
    const events = mine.filter((event) => event.issueKey === key);
    return [{ issue: cardOf(state, issue), first: events[events.length - 1].at, last: events[0].at, count: events.length, kinds: kindsOf(events) }];
  });
  issues.sort((a, b) => Date.parse(b.last) - Date.parse(a.last) || a.issue.key.localeCompare(b.issue.key, undefined, { numeric: true }));

  const sessions = sessionsOf(mine, gapMinutes, leadMinutes);
  const bucket = to - from <= DAY ? 'hour' : 'day';
  const size = bucket === 'hour' ? HOUR : DAY;
  const shift = offsetMinutes * MINUTE;
  const lastEnd = Math.ceil((to + shift) / size) * size - shift;
  const firstStart = Math.max(Math.floor((from + shift) / size) * size - shift, lastEnd - MOST_BUCKETS * size);

  const starts: number[] = [];
  for (let start = firstStart; start < lastEnd; start += size) starts.push(start);
  const events = starts.map((start) => mine.filter((event) => Date.parse(event.at) >= start && Date.parse(event.at) < start + size).length);
  const hours = starts.map(
    (start) =>
      sessions
        .filter((session) => Date.parse(session.from) >= start && Date.parse(session.from) < start + size)
        .reduce((sum, session) => sum + session.estimatedMinutes, 0) / 60,
  );
  const width = windowDays * (DAY / size);
  const trailing = (values: number[], at: number): number => {
    const slice = values.slice(Math.max(0, at - width + 1), at + 1);
    return slice.reduce((sum, value) => sum + value, 0) / slice.length;
  };
  const series: ActivitySeriesPoint[] = starts.map((start, at) => ({
    at: iso(start),
    events: events[at],
    hours: hours[at],
    rollingEvents: trailing(events, at),
    rollingHours: trailing(hours, at),
  }));

  const report: ActivityReport = {
    actor,
    from: iso(from),
    to: iso(to),
    total: mine.length,
    kinds: kindsOf(mine),
    issues,
    events: mine.slice(0, MOST_EVENTS),
    truncated: mine.length > MOST_EVENTS,
    bucket,
    offsetMinutes,
    series,
    sessions,
    estimate: {
      sessions: sessions.length,
      minutes: sessions.reduce((sum, session) => sum + session.estimatedMinutes, 0),
      gapMinutes,
      leadMinutes,
      windowDays,
    },
  };
  return json(report);
}

export const routes: Route[] = [get('/api/reports/activity', ({ state, query }) => reportOf(state, query))];
