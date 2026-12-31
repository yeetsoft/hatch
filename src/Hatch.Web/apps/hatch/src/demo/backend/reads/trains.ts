/* The merge trains. The demo has no merge train to run - nothing in it is approved, and a ticket in review
   is not drawn - so each project answers as a quiet one: its trunk, who drives it, and a line saying there
   is nothing to merge. */

import type { Train, TrainRunner, TrainTest, TrainsRead } from '../../../types';
import { get, json, type Route } from '../router';
import type { DemoState } from '../state';

/* The tests the real board asks a runner, in its order, under its names. */
const TESTS: TrainTest[] = [
  { id: 'heard', name: 'Heard from' },
  { id: 'loop', name: 'A loop' },
  { id: 'agent', name: 'Agent up' },
  { id: 'forge', name: 'Forge works' },
  { id: 'checkout', name: 'Has a checkout' },
  { id: 'merge', name: 'May merge' },
  { id: 'passed-over', name: 'Not passed over' },
];

/** What `GET /api/trains` answers: the one place the demo says which lamp a project's train wears, so the
    attention read's list of standing trains cannot say something else. */
export function trainsOf(state: DemoState): TrainsRead {
  const driver = state.runners.find((runner) => runner.drives.includes(state.project.key)) ?? null;
  /* Every runner passes every test; the one that drives says so, and the others say they could. */
  const runners: TrainRunner[] = state.runners.map((runner) => {
    const drives = runner.drives.includes(state.project.key);
    return {
      name: runner.name,
      runningSince: runner.firstSeenAt,
      lastHeardAt: runner.lastSeenAt,
      checks: TESTS.map(() => 'passed'),
      drives,
      result: drives ? `Drives. It is the only runner that can drive ${state.project.key}.` : 'Can drive. Another runner has run longer.',
    };
  });
  const train: Train = {
    project: state.project.key,
    lamp: 'empty',
    next: 'Nothing is approved or in review.',
    landsOnTrunk: false,
    approvedCount: 0,
    trunks: [{ repository: 'demo', trunk: 'main', build: 'passes', sha: null, failing: [], fixKey: null, arrival: null }],
    driver: {
      name: driver?.name ?? null,
      lastHeardAt: driver?.lastSeenAt ?? null,
      lastAct: null,
      nextInLine: null,
      lastWords: null,
      mergeIntervalSeconds: driver ? 5 : null,
    },
    approved: [],
    parked: [],
    review: [],
    reviewCount: 0,
    boards: [],
    election: {
      runners,
      watch: {
        watching: false,
        sentence: `The board is not watching a head on ${state.project.key}.`,
        headKey: null,
        readySince: null,
        lastPassedOver: null,
        lastPassedOverAt: null,
        nextPassOverAt: null,
        passOvers: 0,
        boundSeconds: 600,
      },
      /* The demo takes no writes: a press would only be refused, so every press is drawn greyed, with this sentence. */
      press: { may: false, refusal: 'The demo takes no changes, so nothing here can be pressed.' },
    },
  };
  return { trains: [train], bounds: { runnerGoneSeconds: 90, watchSeconds: 600, shareSeconds: 5 }, tests: TESTS };
}

export const routes: Route[] = [get('/api/trains', ({ state }) => json(trainsOf(state)))];
