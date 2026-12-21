/* The board and the small lookups that sit beside it: columns, the WIP
   section, lists, and who an issue may be given to. */

import type { AssigneeDirectory, Board } from '../../../types';
import { wipSection } from '../../sample/project';
import { cardsOf } from '../cards';
import { get, json, type Route } from '../router';
import { wipOf } from '../wip';

export const routes: Route[] = [
  get('/api/board', ({ state }) => {
    const board: Board = {
      statuses: state.statuses,
      issues: cardsOf(state),
      wip: wipOf(state),
      doneHorizonHours: null,
      pastHorizon: [],
      normals: [],
      at: state.now.toISOString(),
    };
    return json(board);
  }),
  // The card for each key asked for that the sample holds, as the real read leaves out the rest.
  get('/api/board/cards', ({ state, query }) => {
    const wanted = new Set((query.get('keys') ?? '').split(',').map((key) => key.trim()).filter(Boolean));
    return json(cardsOf(state, state.issues.filter((issue) => wanted.has(issue.key))));
  }),
  get('/api/statuses', ({ state }) => json(state.statuses)),
  get('/api/wip', () => json(wipSection)),
  get('/api/lists', ({ state }) => json(state.lists)),
  get('/api/assignees', ({ state }) => {
    const directory: AssigneeDirectory = {
      me: { kind: 'person', id: 'person-ada', name: state.me.name },
      assignees: state.people.map((person) => ({ kind: 'person', id: person.id, name: person.name })),
    };
    return json(directory);
  }),
];
