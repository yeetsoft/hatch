/* Every route the demo answers, in the order they are tried. A request that
   fits none of them is refused in words by the router. */

import type { Route } from './router';
import { routes as board } from './reads/board';
import { routes as chat } from './reads/chat';
import { routes as issues } from './reads/issues';
import { routes as people } from './reads/people';
import { routes as projects } from './reads/projects';
import { routes as runners } from './reads/runners';
import { routes as search } from './reads/search';
import { routes as settings } from './reads/settings';

export const routes: Route[] = [
  ...people,
  ...board,
  ...issues,
  ...search,
  ...runners,
  ...projects,
  ...chat,
  ...settings,
];
