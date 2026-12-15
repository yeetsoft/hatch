/* The report reads, joined: the timeline, the cumulative flow, the board
   health, and the activity, changelog and consumption reports. */

import type { Route } from '../router';
import { routes as activityReport } from './activityReport';
import { routes as boardHealth } from './boardHealth';
import { routes as changelogReport } from './changelogReport';
import { routes as consumptionReport } from './consumptionReport';
import { routes as flowReports } from './flowReports';

export const routes: Route[] = [...flowReports, ...boardHealth, ...activityReport, ...changelogReport, ...consumptionReport];
