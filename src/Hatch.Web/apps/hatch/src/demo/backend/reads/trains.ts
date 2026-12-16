/* The merge trains. The demo has no merge train to run - nothing in it is approved, and a ticket in review
   is not drawn - so each project answers as a quiet one: its trunk, who drives it, and a line saying there
   is nothing to merge. */

import type { Train, TrainsRead } from '../../../types';
import { get, json, type Route } from '../router';

export const routes: Route[] = [
  get('/api/trains', ({ state }) => {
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
        mergeIntervalSeconds: driver ? 5 : null,
      },
      approved: [],
      review: [],
      reviewCount: 0,
      boards: [],
    };
    const read: TrainsRead = { trains: [train], bounds: { runnerGoneSeconds: 90, watchSeconds: 600, shareSeconds: 5 } };
    return json(read);
  }),
];
