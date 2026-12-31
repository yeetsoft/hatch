/* Every route the demo answers, in the order they are tried. The writes come
   first; a write the demo does not keep fits none of them and is refused in
   words by the router. */

import type { Route } from './router';
import { routes as activity } from './reads/activity';
import { routes as ambitions } from './reads/ambitions';
import { routes as attention } from './reads/attention';
import { routes as board } from './reads/board';
import { routes as chat } from './reads/chat';
import { routes as conversations } from './reads/conversations';
import { routes as issues } from './reads/issues';
import { routes as people } from './reads/people';
import { routes as plan } from './reads/plan';
import { routes as projects } from './reads/projects';
import { routes as readiness } from './reads/readiness';
import { routes as reports } from './reads/reports';
import { routes as runners } from './reads/runners';
import { routes as search } from './reads/search';
import { routes as settings } from './reads/settings';
import { routes as split } from './reads/split';
import { routes as trains } from './reads/trains';
import { routes as work } from './reads/work';
import { routes as workLog } from './reads/workLog';
import { routes as capabilities } from './writes/capabilities';
import { routes as comments } from './writes/comments';
import { routes as issueWrites } from './writes/issues';
import { routes as readinessViews } from './writes/readinessViews';
import { routes as todos } from './writes/todos';

export const routes: Route[] = [
  ...issueWrites,
  ...comments,
  ...capabilities,
  ...todos,
  ...readinessViews,
  ...people,
  ...board,
  ...split,
  ...issues,
  ...search,
  ...runners,
  ...projects,
  ...chat,
  ...conversations,
  ...settings,
  ...plan,
  ...ambitions,
  ...readiness,
  ...activity,
  ...attention,
  ...work,
  ...trains,
  ...workLog,
  ...reports,
];
