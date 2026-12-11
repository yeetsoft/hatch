/* The runners page: who has been heard from, and what went wrong for them. */

import type { RunnerFailures } from '../../../types';
import { runnerActivity } from '../../../lib/runners';
import { get, json, type Route } from '../router';

/** Invented names for a runner not yet made, in the order they are offered. */
const NAMES = ['Aperture', 'Bearing', 'Cuvette', 'Dynamo', 'Ellipse', 'Fulcrum'];

export const routes: Route[] = [
  get('/api/runners', ({ state, query }) =>
    json(
      query.get('live') === 'true'
        ? state.runners.filter((runner) => runnerActivity(runner, state.now) !== 'gone')
        : state.runners,
    ),
  ),
  // Before any `:name`, or "suggest-name" would be taken for a runner.
  get('/api/runners/suggest-name', ({ state }) => {
    const taken = new Set(state.runners.map((runner) => runner.name));
    return json(NAMES.find((name) => !taken.has(name)) ?? `${NAMES[0]} ${state.runners.length + 1}`);
  }),
  get('/api/runners/:name/failures', () => {
    const none: RunnerFailures = { current: [], earlier: [] };
    return json(none);
  }),
];
