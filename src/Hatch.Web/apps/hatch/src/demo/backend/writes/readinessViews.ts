/* A person's saved views of the Steer list, and which one the list opens with. */

import { readView, viewQuery } from '../../../lib/steerView';
import type { SavedReadinessViews } from '../../../types';
import { badRequest, conflict, get, json, notFound, write, type Route } from '../router';
import type { DemoState } from '../state';
import { has, textField } from './body';

const ROOT = '/api/me/readiness-views';
const KEYS = ['filter', 'used', 'search', 'order', 'desc'];

/** The sentence refusing a name for the view `id`, or null where it is good. */
function nameRefusal(state: DemoState, name: string, id?: string): Response | null {
  if (name.length < 1 || name.length > 60) return badRequest("a view's name is from 1 to 60 characters");
  const taken = state.readinessViews.views.some((v) => v.id !== id && v.name.toLowerCase() === name.toLowerCase());
  return taken ? conflict('you already have a view with that name') : null;
}

function answer(state: DemoState, next: Partial<SavedReadinessViews>): Response {
  state.readinessViews = { ...state.readinessViews, ...next };
  return json(state.readinessViews);
}

let made = 0;

export const routes: Route[] = [
  get(ROOT, ({ state }) => json(state.readinessViews)),

  write('POST', ROOT, ({ state, body }) => {
    const name = (textField(body, 'name') ?? '').trim();
    const refusal = nameRefusal(state, name);
    if (refusal !== null) return refusal;

    const query = new URLSearchParams(textField(body, 'query') ?? '');
    const unknown = [...query.keys()].find((key) => !KEYS.includes(key));
    if (unknown !== undefined) return badRequest(`a view cannot hold '${unknown}'; it holds only: ${KEYS.join(', ')}`);
    if (state.readinessViews.views.length >= 50) return badRequest('a person may keep at most 50 views');

    made += 1;
    const id = `00000000-0000-4000-8000-${String(made).padStart(12, '0')}`;
    return answer(state, { views: [...state.readinessViews.views, { id, name, query: viewQuery(readView(query)) }] });
  }),

  write('PUT', `${ROOT}/opens`, ({ state, body }) => {
    if (!has(body, 'open')) return badRequest('say what the list opens with in open, or null for none');
    const open = textField(body, 'open');
    if (open !== null && !/^built:[a-z-]{1,40}$/.test(open) && !state.readinessViews.views.some((v) => `saved:${v.id}` === open)) {
      return badRequest('the list opens with saved:<id>, built:<slug> or null');
    }
    return answer(state, { opens: open });
  }),

  write('PATCH', `${ROOT}/:id`, ({ params, state, body }) => {
    const view = state.readinessViews.views.find((v) => v.id === params.id);
    if (view === undefined) return notFound('There is no such view.');
    const name = (textField(body, 'name') ?? '').trim();
    const refusal = nameRefusal(state, name, view.id);
    if (refusal !== null) return refusal;
    return answer(state, { views: state.readinessViews.views.map((v) => (v.id === view.id ? { ...v, name } : v)) });
  }),

  write('DELETE', `${ROOT}/:id`, ({ params, state }) => {
    if (!state.readinessViews.views.some((v) => v.id === params.id)) return notFound('There is no such view.');
    return answer(state, {
      views: state.readinessViews.views.filter((v) => v.id !== params.id),
      opens: state.readinessViews.opens === `saved:${params.id}` ? null : state.readinessViews.opens,
    });
  }),
];
