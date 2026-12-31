/* The board and the small lookups that sit beside it: columns, the WIP
   section, lists, and who an issue may be given to. */

import type { AssigneeDirectory, Board, IssueCard, TerminalCount } from '../../../types';
import { runsAs } from '../../../lib/wip';
import { wipSection } from '../../sample/project';
import { cardsOf } from '../cards';
import { badRequest, get, json, type Route } from '../router';
import type { DemoState } from '../state';
import { wipOf } from '../wip';

/**
 * The board with its parked cards sent apart, as `GET /api/board?parked=` does: they leave `issues`, are counted by
 * column and project, and with `cards` come back in board order, each column's share cut at `columnCards` unless
 * `fullColumns` names it. A story its epic draws as a dot goes where its epic goes - never counted, never cut -
 * and stays in `issues` where its epic is not parked, paused or not.
 */
function sendApart(
  state: DemoState, query: URLSearchParams, parked: 'counts' | 'cards',
): { issues: IssueCard[]; counts: TerminalCount[]; cards?: IssueCard[] } {
  const all = cardsOf(state);
  const byKey = new Map(all.map((card) => [card.key, card]));
  const parents = new Set(all.map((card) => card.parentKey));
  const runsAsOf = (card: IssueCard) => runsAs(card.type, parents.has(card.key));
  const isDot = (card: IssueCard): boolean =>
    runsAsOf(card) === 'story' && state.project.storiesOnEpics && card.parentKey !== null
    && ['epic', 'work'].includes(byKey.get(card.parentKey)?.type ?? '');
  const leaves = (card: IssueCard): boolean =>
    isDot(card) ? byKey.get(card.parentKey ?? '')?.parked != null : card.parked != null;
  const apart = all.filter(leaves);

  const counted = new Map<string, TerminalCount>();
  for (const card of apart.filter((candidate) => !isDot(candidate))) {
    const id = `${card.statusId}/${card.projectKey}`;
    const entry = counted.get(id) ?? { statusId: card.statusId, projectKey: card.projectKey, count: 0 };
    entry.count += 1;
    counted.set(id, entry);
  }
  const counts = [...counted.values()].sort((a, b) => a.statusId - b.statusId || (a.projectKey < b.projectKey ? -1 : a.projectKey > b.projectKey ? 1 : 0));
  const issues = all.filter((card) => !leaves(card));
  if (parked === 'counts') return { issues, counts };

  const limit = Number(query.get('columnCards'));
  const full = new Set((query.get('fullColumns') ?? '').split(',').map((piece) => Number(piece.trim())));
  const kept = new Map<number, number>();
  const cards = apart.filter((card) => {
    if (!query.has('columnCards') || !(limit >= 1) || isDot(card) || full.has(card.statusId)) return true;
    const n = kept.get(card.statusId) ?? 0;
    if (n >= limit) return false;
    kept.set(card.statusId, n + 1);
    return true;
  });
  return { issues, counts, cards };
}

export const routes: Route[] = [
  get('/api/board', ({ state, query }) => {
    const parked = query.get('parked');
    if (parked !== null && parked !== 'counts' && parked !== 'cards') return badRequest(`parked is counts or cards - not '${parked}'`);
    const apart = parked === null ? null : sendApart(state, query, parked);

    const board: Board = {
      statuses: state.statuses,
      issues: apart?.issues ?? cardsOf(state),
      wip: wipOf(state),
      doneHorizonHours: null,
      pastHorizon: [],
      normals: [],
      at: state.now.toISOString(),
      ...(apart === null ? {} : { parkedCounts: apart.counts }),
      ...(apart?.cards === undefined ? {} : { parkedCards: apart.cards }),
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
