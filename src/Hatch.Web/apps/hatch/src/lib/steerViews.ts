/* The views of the Steer list a person picks from: the seven every person has, and the ones they saved. Nothing here
   touches React or the DOM. */

import type { SavedReadinessView } from '../types';
import { PLAIN_VIEW, namesSteer, readView, sameView, writeView } from './steerView';
import type { SteerFilter, SteerView } from './steerView';

export interface BuiltInView {
  slug: string;
  name: string;
  view: SteerView;
}

const builtIn = (slug: string, name: string, filter: SteerFilter): BuiltInView => ({
  slug,
  name,
  view: { ...PLAIN_VIEW, filters: [filter] },
});

export const BUILT_IN_VIEWS: readonly BuiltInView[] = [
  builtIn('waiting-on-me', 'Waiting on me', 'waiting-on-person'),
  builtIn('climbing', 'Climbing', 'climbing'),
  builtIn('waiting-to-climb', 'Waiting to climb', 'waiting-to-climb'),
  builtIn('at-rest', 'At rest', 'at-rest'),
  builtIn('proposals', 'Proposals', 'has-proposal'),
  builtIn('started-by-agents', 'Started by agents this week', 'started-by-agent'),
  builtIn('much-used', 'Much used but at rest', 'much-used-at-rest'),
];

/** The server's own limits on a saved view. */
export const MOST_VIEW_NAME = 60;
export const MOST_VIEWS = 50;

/** The sentence refusing a name, or null where it is good. `renamingId` is the view being renamed, which may keep its
    own name and adds nothing to the count. */
export function nameProblem(name: string, views: readonly SavedReadinessView[], renamingId?: string): string | null {
  const wanted = name.trim();
  if (wanted.length < 1 || wanted.length > MOST_VIEW_NAME) return `A view's name is from 1 to ${MOST_VIEW_NAME} characters.`;
  if (views.some((v) => v.id !== renamingId && v.name.toLowerCase() === wanted.toLowerCase())) {
    return 'You already have a view with that name.';
  }
  if (renamingId === undefined && views.length >= MOST_VIEWS) return `A person may keep at most ${MOST_VIEWS} views.`;
  return null;
}

/** How a choice of the view to open at is written. */
export const builtKey = (slug: string): string => `built:${slug}`;
export const savedKey = (id: string): string => `saved:${id}`;

const viewOfSaved = (saved: SavedReadinessView): SteerView => readView(new URLSearchParams(saved.query));

/** The view a kept choice names, or null where there is none or it names nothing still here. */
export function resolveOpening(opens: string | null | undefined, views: readonly SavedReadinessView[]): SteerView | null {
  if (!opens) return null;

  const built = BUILT_IN_VIEWS.find((b) => builtKey(b.slug) === opens);
  if (built) return built.view;

  const saved = views.find((v) => savedKey(v.id) === opens);
  return saved ? viewOfSaved(saved) : null;
}

/** The address to go to so the page opens at `view`, or null where the address already says something about the list,
    or the view writes nothing. */
export function openingAddress(params: URLSearchParams, view: SteerView): URLSearchParams | null {
  if (namesSteer(params)) return null;

  const next = writeView(params, view, 1);
  return next.toString() === params.toString() ? null : next;
}

export type MatchedView =
  | { kind: 'saved'; key: string; name: string; saved: SavedReadinessView }
  | { kind: 'built'; key: string; name: string };

/** The one view the list is showing: a saved one first, else a built-in. Much used but at rest matches whichever number
    counts as use. */
export function matchingView(view: SteerView, saved: readonly SavedReadinessView[]): MatchedView | null {
  const own = saved.find((v) => sameView(viewOfSaved(v), view));
  if (own) return { kind: 'saved', key: savedKey(own.id), name: own.name, saved: own };

  const built = BUILT_IN_VIEWS.find((b) => sameView(b.view, { ...view, used: '' }));
  return built ? { kind: 'built', key: builtKey(built.slug), name: built.name } : null;
}
