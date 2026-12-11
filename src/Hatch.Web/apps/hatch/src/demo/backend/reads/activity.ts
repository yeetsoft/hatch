/* The trail across every issue, newest first, a page at a time. */

import type { ActivityEvent, ActivityPage } from '../../../types';
import { countOf, numbersOf } from '../filters';
import { get, json, type Route } from '../router';

const DEFAULT_LIMIT = 50;
const MAX_LIMIT = 500;

export const routes: Route[] = [
  get('/api/activity', ({ state, query }) => {
    const projectIds = numbersOf(query, 'projectId');
    const projectOf = new Map(state.issues.map((issue) => [issue.key, issue.projectId]));
    const all: ActivityEvent[] = Object.entries(state.events)
      .flatMap(([issueKey, events]) => events.map((event) => ({ ...event, issueKey })))
      .filter((event) => {
        const project = projectOf.get(event.issueKey);
        return projectIds.length === 0 || (project !== undefined && projectIds.includes(project));
      })
      .sort((a, b) => Date.parse(b.at) - Date.parse(a.at) || b.id - a.id);

    const offset = countOf(query, 'offset', 0);
    const limit = Math.min(MAX_LIMIT, Math.max(1, countOf(query, 'limit', DEFAULT_LIMIT)));
    const page: ActivityPage = { events: all.slice(offset, offset + limit), hasMore: offset + limit < all.length };
    return json(page);
  }),
];
