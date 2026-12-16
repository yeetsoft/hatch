/* The merge trains. The demo has no merge train to run - nothing in it is approved, and a ticket in review
   is not drawn - so each project answers as a quiet one: its trunk, who drives it, and a line saying there
   is nothing to merge. */

import type { Train, TrainsRead } from '../../../types';
import { get, json, type Route } from '../router';
import type { DemoState } from '../state';

/** What `GET /api/trains` answers: the one place the demo says which lamp a project's train wears, so the
    attention read's list of standing trains cannot say something else. */
export function trainsOf(state: DemoState): TrainsRead {
  const driver = state.runners.find((runner) => runner.drives.includes(state.project.key)) ?? null;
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
    },
    approved: [],
    review: [],
    reviewCount: 0,
    boards: [],
  };
  return { trains: [train], bounds: { runnerGoneSeconds: 90, watchSeconds: 600, shareSeconds: 5 } };
}

export const routes: Route[] = [get('/api/trains', ({ state }) => json(trainsOf(state)))];
