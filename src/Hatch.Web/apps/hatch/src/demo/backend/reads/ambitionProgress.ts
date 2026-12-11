/* How far along each ambition is over a period, and the report that gathers
   them. The demo has no history of its capabilities beyond each one's newest
   verdict, so it states no pace and no forecast, and says why. */

import type {
  AmbitionCapabilityCounts,
  AmbitionProgress,
  AmbitionProgressCapability,
  AmbitionProgressNow,
  AmbitionReport,
  AmbitionReportComing,
  AmbitionReportRow,
  AmbitionReportTotals,
  Capability,
  CapabilityStage,
  Issue,
} from '../../../types';
import type { DemoState } from '../state';
import { budgetOf, capabilityStateOf, factsOf, firstSentence, rowOf, servingOf, type Facts } from './ambitionFacts';
import { columnsOf, implementationColumn, reviewColumns } from './columns';
import { childIndexOf, type ChildIndex } from './rollup';

const DAY = 86_400_000;

/** The reader's day for an instant, `YYYY-MM-DD`, on an offset in minutes east of UTC. */
export function dayOf(at: string, offsetMinutes: number): string {
  return new Date(Date.parse(at) + offsetMinutes * 60_000).toISOString().slice(0, 10);
}

function within(at: string | null | undefined, from: number, to: number): boolean {
  if (typeof at !== 'string') return false;
  const time = Date.parse(at);
  return time >= from && time < to;
}

function figuresOf(scope: number, delivered: number): AmbitionProgressNow {
  const remaining = scope - delivered;
  return {
    scope,
    delivered,
    remaining,
    paceSinceStart: null,
    paceRecent: 0,
    likely: null,
    reason: scope > 0 && remaining === 0 ? 'complete' : 'no-pace',
    needs: null,
  };
}

/** When the ambition left the first column, or null where it has not. */
export function startedAtOf(state: DemoState, ambition: Issue): string | null {
  const first = columnsOf(state)[0];
  const left = (state.events[ambition.key] ?? []).filter((event) => event.kind === 'status_changed' && event.payload?.fromId === first?.id);
  return left.length === 0 ? null : left[left.length - 1].at;
}

/** The nearest epic above `issue` that is one of `epics`. */
function servedEpicAbove(state: DemoState, issue: Issue, epics: Set<string>): string | null {
  const byKeyMap = new Map(state.issues.map((other) => [other.key, other]));
  const seen = new Set<string>();
  let at = issue.parentKey === null ? undefined : byKeyMap.get(issue.parentKey);
  while (at !== undefined && !seen.has(at.key)) {
    if (epics.has(at.key)) return at.key;
    seen.add(at.key);
    at = at.parentKey === null ? undefined : byKeyMap.get(at.parentKey);
  }
  return null;
}

function stageOfCapability(state: DemoState, facts: Facts, capability: Capability): CapabilityStage {
  if (capability.state === 'holds') return 'delivered';
  const serving = servingOf(facts, capability);
  if (serving.length === 0) return 'not_started';
  const place = new Map(state.statuses.map((status) => [status.id, status.sortOrder]));
  const reach = (issue: Issue): number => place.get(issue.statusId) ?? 0;
  const review = reviewColumns(state)[0];
  if (review !== undefined && serving.some((epic) => reach(epic) >= review.sortOrder)) return 'in_review';
  const building = implementationColumn(state);
  if (building !== null && serving.some((epic) => reach(epic) >= building.sortOrder)) return 'building';
  return 'planned';
}

export function progressOf(state: DemoState, facts: Facts, from: string, to: string, offsetMinutes: number): AmbitionProgress {
  const { ambition, capabilities } = facts;
  const start = Date.parse(from);
  const end = Date.parse(to);
  const row = rowOf(state, facts);
  const holding = capabilities.filter((capability) => capability.state === 'holds');
  const holdingAt = (capability: (typeof capabilities)[number]): string | null => capability.newestVerdict?.at ?? null;

  const servedKeys = new Set(capabilities.flatMap((capability) => capability.servedBy));
  const served = state.issues.filter((issue) => servedKeys.has(issue.key));
  const positionsOf = (key: string): number[] => capabilities.filter((capability) => capability.servedBy.includes(key)).map((capability) => capability.position);
  const delivered = holding
    .filter((capability) => within(holdingAt(capability), start, end))
    .map((capability) => ({ id: capability.id, position: capability.position, statement: capability.statement, day: dayOf(capability.newestVerdict?.at ?? to, offsetMinutes) }));
  const epics = served
    .filter((epic) => within(epic.closedAt, start, end))
    .map((epic) => ({
      key: epic.key,
      title: epic.title,
      closedAt: epic.closedAt ?? to,
      releaseNote: epic.releaseNote,
      serves: positionsOf(epic.key),
      servesHolding: holding.filter((capability) => capability.servedBy.includes(epic.key)).map((capability) => capability.position),
    }));
  const stories = state.issues
    .filter((issue) => (issue.type === 'story' || issue.type === 'bug') && within(issue.closedAt, start, end))
    .flatMap((issue) => {
      const epicKey = servedEpicAbove(state, issue, servedKeys);
      return epicKey === null ? [] : [{ key: issue.key, title: issue.title, closedAt: issue.closedAt ?? to, epicKey, releaseNote: issue.releaseNote }];
    });

  const days = [...new Set(delivered.map((one) => one.day))].sort();
  const deliveries = days.map((day) => {
    const those = capabilities.filter((capability) => delivered.some((one) => one.id === capability.id && one.day === day));
    return {
      day,
      count: those.length,
      capabilities: those.map((capability) => ({ id: capability.id, position: capability.position, statement: capability.statement, name: capability.name })),
      landed: epics.filter((epic) => dayOf(epic.closedAt, offsetMinutes) === day).map((epic) => ({ key: epic.key, title: epic.title })),
    };
  });

  const progressCapabilities: AmbitionProgressCapability[] = capabilities.map((capability) => {
    const dot = capabilityStateOf(facts, capability);
    return {
      id: capability.id,
      position: capability.position,
      shortName: capability.shortName,
      stage: stageOfCapability(state, facts, capability),
      waitsOnPerson: dot === 'waiting',
      epicKeys: servingOf(facts, capability).map((epic) => epic.key),
      statement: capability.statement,
      state: dot,
    };
  });

  return {
    key: ambition.key,
    projectKey: ambition.projectKey,
    title: ambition.title,
    startedAt: startedAtOf(state, ambition),
    from,
    to,
    now: figuresOf(capabilities.length, holding.length),
    atStart: figuresOf(capabilities.length, holding.filter((capability) => Date.parse(holdingAt(capability) ?? to) < start).length),
    moved: null,
    // No record of the scope moving, so nothing to say why it did.
    because: [],
    period: { delivered, epics, stories },
    deliveries,
    scopeSteps: [],
    openEpics: row.open.map((epic) => ({
      key: epic.key,
      title: epic.title,
      filedOn: dayOf(state.issues.find((issue) => issue.key === epic.key)?.createdAt ?? to, offsetMinutes),
      statusId: epic.statusId,
      statusName: epic.statusName,
      waitsOnPerson: epic.waitsOnPerson,
      why: epic.why,
      serves: epic.serves,
    })),
    capabilities: progressCapabilities,
    summary: firstSentence(ambition.description),
    readAt: state.now.toISOString(),
  };
}

function countsOf(row: ReturnType<typeof rowOf>): AmbitionCapabilityCounts {
  return { total: row.capabilities, holds: row.holds, inFlight: row.inFlight, waitsOnPerson: row.waitsOnPerson, notStarted: row.notStarted };
}

/** The report over `ambitions`: those under way get a row, and those that have not started are listed as coming up. */
export function reportOf(state: DemoState, ambitions: Issue[], from: string, to: string, offsetMinutes: number): AmbitionReport {
  const index: ChildIndex = childIndexOf(state);
  const rows: AmbitionReportRow[] = [];
  const comingUp: AmbitionReportComing[] = [];
  const total: AmbitionCapabilityCounts = { total: 0, holds: 0, inFlight: 0, waitsOnPerson: 0, notStarted: 0 };
  const totals: AmbitionReportTotals = {
    capabilities: total,
    deliveredInPeriod: 0,
    openEpics: 0,
    shippedEpics: 0,
    shippedStories: 0,
    next: null,
    spentUsd: 0,
    budgetUsd: 0,
    withoutBudget: 0,
    unpricedSessions: 0,
  };

  for (const ambition of ambitions) {
    const facts = factsOf(state, ambition, index);
    const row = rowOf(state, facts, index);
    if (row.stage === 'ready' || row.stage === 'draft') {
      comingUp.push({ key: ambition.key, projectKey: ambition.projectKey, title: ambition.title, stage: row.stage, capabilities: row.capabilities, summary: row.summary });
      continue;
    }
    const since = from === 'start' ? (startedAtOf(state, ambition) ?? ambition.createdAt) : from;
    const progress = progressOf(state, facts, since, to, offsetMinutes);
    const budget = budgetOf(state, ambition.key);
    const counts = countsOf(row);
    rows.push({
      progress,
      finishedOn: row.stage === 'done' && typeof ambition.closedAt === 'string' ? dayOf(ambition.closedAt, offsetMinutes) : null,
      capabilities: counts,
      budget,
      stage: row.stage,
      reason: null,
    });
    total.total += counts.total;
    total.holds += counts.holds;
    total.inFlight += counts.inFlight;
    total.waitsOnPerson += counts.waitsOnPerson;
    total.notStarted += counts.notStarted;
    totals.deliveredInPeriod += progress.period.delivered.length;
    totals.openEpics += progress.openEpics.length;
    totals.shippedEpics += progress.period.epics.length;
    totals.shippedStories += progress.period.stories.length;
    totals.spentUsd += budget.spentUsd;
    totals.budgetUsd += budget.budgetUsd ?? 0;
    totals.withoutBudget += budget.budgetUsd === null ? 1 : 0;
    totals.unpricedSessions += budget.unpricedSessions;
  }
  totals.spentUsd = Math.round(totals.spentUsd * 100) / 100;
  return { to, readAt: state.now.toISOString(), ambitions: rows, totals, comingUp, summary: null };
}

/** The period a progress read covers: the query's, else the two weeks up to now. */
export function periodOf(query: URLSearchParams, now: Date): { from: string; to: string } {
  const to = Date.parse(query.get('to') ?? '');
  const end = Number.isNaN(to) ? now.getTime() : to;
  const from = Date.parse(query.get('from') ?? '');
  return { from: new Date(Number.isNaN(from) ? end - 14 * DAY : from).toISOString(), to: new Date(end).toISOString() };
}
