/* The runners page: who has been heard from, and what went wrong for them. */

import type { Part, RunnerFailures } from '../../../types';
import { liveSessions, runnerActivity } from '../../../lib/runners';
import { get, json, notFound, type Route } from '../router';

/** Invented names for a runner not yet made, in the order they are offered. */
const NAMES = ['Aperture', 'Bearing', 'Cuvette', 'Dynamo', 'Ellipse', 'Fulcrum'];

export const routes: Route[] = [
  get('/api/runners', ({ state, query }) => {
    const listed =
      query.get('live') === 'true'
        ? state.runners.filter((runner) => runnerActivity(runner, state.now) !== 'gone')
        : state.runners;
    // `ended=false` is the board's poll: the same rows, each with its live sessions alone.
    return json(
      query.get('ended') === 'false'
        ? listed.map((runner) => ({ ...runner, sessions: liveSessions(runner, state.now) }))
        : listed,
    );
  }),
  // Before any `:name`, or "suggest-name" would be taken for a runner.
  get('/api/runners/suggest-name', ({ state }) => {
    const taken = new Set(state.runners.map((runner) => runner.name));
    return json(NAMES.find((name) => !taken.has(name)) ?? `${NAMES[0]} ${state.runners.length + 1}`);
  }),
  // One runner whole, every session it has had: the page reads the one it has picked.
  get('/api/runners/:name', ({ state, params }) => {
    const runner = state.runners.find((candidate) => candidate.name === params.name);
    return runner === undefined ? notFound(`There is no runner called ${params.name}.`) : json(runner);
  }),
  // The board's part, named for the demo runner whose session says it takes no passes.
  get('/api/parts/board', () => {
    const part: Part = { name: 'board', runner: 'Nimbus', runnerTakes: { state: 'cannot', why: 'its agent runs with no tools' } };
    return json(part);
  }),
  get('/api/runners/:name/failures', () => {
    const none: RunnerFailures = { current: [], earlier: [] };
    return json(none);
  }),
];
