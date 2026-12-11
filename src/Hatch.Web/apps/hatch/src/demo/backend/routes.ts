/* Every route the demo answers, in the order they are tried. A request that
   fits none of them is refused in words by the router. */

import type { Route } from './router';
import { routes as activity } from './reads/activity';
import { routes as ambitions } from './reads/ambitions';
import { routes as attention } from './reads/attention';
import { routes as board } from './reads/board';
import { routes as chat } from './reads/chat';
import { routes as issues } from './reads/issues';
import { routes as people } from './reads/people';
import { routes as plan } from './reads/plan';
import { routes as projects } from './reads/projects';
import { routes as reports } from './reads/reports';
import { routes as runners } from './reads/runners';
import { routes as search } from './reads/search';
import { routes as settings } from './reads/settings';
import { routes as work } from './reads/work';
import { routes as workLog } from './reads/workLog';

export const routes: Route[] = [
  ...people,
  ...board,
  ...issues,
  ...search,
  ...runners,
  ...projects,
  ...chat,
  ...settings,
  ...plan,
  ...ambitions,
  ...activity,
  ...attention,
  ...work,
  ...workLog,
  ...reports,
];
