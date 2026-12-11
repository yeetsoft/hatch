/* Who is at the browser, who else there is, and the calls the page makes about itself. */

import type { AuthMe, Revision } from '../../../types';
import { any, get, json, noContent, type Route } from '../router';

/** The grant the demo's browser holds. Only the Users page reads it, to mark
    "this browser"; `me.canSignOut` is false, so no sign-out button follows. */
const GRANT: AuthMe = { grantId: 'demo-grant', personId: 'person-ada' };

const REVISION: Revision = { revision: 'demo', sequence: 0, builtAt: null, client: null, cluster: null };

export const routes: Route[] = [
  // The page's own log, swallowed: it is for the server, and there is none.
  any('/api/ui-logs', () => noContent()),
  get('/api/me', ({ state }) => json(state.me)),
  get('/api/auth/me', () => json(GRANT)),
  get('/api/hatch-revision', () => json(REVISION)),
  get('/api/people', ({ state }) => json(state.people)),
  get('/api/people/:id/sessions', () => json([])),
  get('/api/scopes', () => json([])),
];
