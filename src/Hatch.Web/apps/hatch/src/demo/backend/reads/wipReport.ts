/* How full each WIP slice was across a window, how much was parked, and how
   many runners sat idle. Counted from the sample's own column moves and
   human-work flags, the same split `wip.ts` makes for the board's own, today's
   figure: load is issues of the slice's types sitting in a column flagged
   `isWip` at a step's end, and not human work; parked is the human-work ones
   there instead. The epic slice is given a per-runner limit here, which the
   sample's own setting is not, so the demo has one slice of each kind to
   show. Idle runners hold no claim right now - the demo keeps no history of a
   runner's own claims, so the count is the same at every step. */

import type { WipReport, WipReportSlice, WipReportSliceStep, WipReportStep } from '../../../types';
import { runsAs } from '../../../lib/wip';
import { wipSection } from '../../sample/project';
import { hasChildren } from '../cards';
import { get, json, type Route } from '../router';
import type { DemoState } from '../state';
import { holds, staysOf } from './stays';

const MINUTE = 60_000;
const HOUR = 60 * MINUTE;
const DAY = 24 * HOUR;
const iso = (at: number): string => new Date(at).toISOString();

interface Window {
  from: number;
  to: number;
}

/** The window's own steps, hourly up to forty-eight hours and daily past it -
    the same split as the decisions-owed report's. */
function stepsOf(window: Window): { start: number; end: number }[] {
  const length = window.to - window.from;
  const width = length > 48 * HOUR ? DAY : HOUR;
  const steps: { start: number; end: number }[] = [];

  for (let start = window.from; start < window.to; start += width) {
    steps.push({ start, end: Math.min(start + width, window.to) });
  }

  return steps;
}

/** One slice's figure at one step: `load` and `parked` among the issues of its
    types that hold a WIP column at `end`, against the limit this slice is
    given. */
function sliceStepOf(
  issues: { humanWork: string; stays: ReturnType<typeof staysOf> }[],
  wipIds: Set<number>,
  end: number,
  limit: number | null,
  perRunner: number | null,
  runners: number | null,
): WipReportSliceStep {
  const inWip = issues.filter((issue) => issue.stays.some((stay) => wipIds.has(stay.statusId) && holds(stay, end)));
  const parked = inWip.filter((issue) => issue.humanWork === 'human').length;
  const load = inWip.length - parked;

  return { load, parked, limit, perRunner, runners, atLimit: limit !== null && load >= limit };
}

function wipReportOf(state: DemoState, query: URLSearchParams): WipReport {
  const to = Date.parse(query.get('to') ?? '');
  const end = Number.isNaN(to) ? state.now.getTime() : to;
  const from = Date.parse(query.get('from') ?? '');
  const start = Number.isNaN(from) ? end - 7 * DAY : from;
  const window: Window = { from: start, to: Math.max(end, start + 1) };

  const steps = stepsOf(window);
  const wipIds = new Set(wipSection.statusIds);
  const idleRunners = state.runners.filter((runner) => runner.claimKey === null).length;
  const runnerCount = state.runners.length;

  const topSteps: WipReportStep[] = steps.map(({ start, end }) => ({
    start: iso(start),
    end: iso(end),
    idleRunners,
  }));

  const slices: WipReportSlice[] = wipSection.slices.map((setting): WipReportSlice => {
    const issues = state.issues
      .filter((issue) => setting.types.includes(runsAs(issue.type, hasChildren(state, issue))))
      .map((issue) => ({ humanWork: issue.humanWork, stays: staysOf(state, issue) }));

    const isEpicSlice = setting.types.includes('epic');
    const perRunner = isEpicSlice ? 2 : null;
    const runners = isEpicSlice ? runnerCount : null;
    const limit = isEpicSlice ? perRunner! * runners! : setting.limit;

    return {
      types: setting.types,
      steps: steps.map(({ end }) => sliceStepOf(issues, wipIds, end, limit, perRunner, runners)),
    };
  });

  return {
    from: iso(window.from),
    to: iso(window.to),
    stepMinutes: window.to - window.from > 48 * HOUR ? 1440 : 60,
    steps: topSteps,
    slices,
  };
}

export const routes: Route[] = [get('/api/reports/wip', ({ state, query }) => json(wipReportOf(state, query)))];
