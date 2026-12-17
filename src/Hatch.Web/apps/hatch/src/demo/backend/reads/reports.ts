/* The report reads, joined: the timeline, the cumulative flow, the board
   health, and the activity, changelog, consumption, rework, decisions-owed,
   WIP and time-split reports. */

import type { Route } from '../router';
import { routes as activityReport } from './activityReport';
import { routes as boardHealth } from './boardHealth';
import { routes as changelogReport } from './changelogReport';
import { routes as consumptionReport } from './consumptionReport';
import { routes as decisionsReport } from './decisionsReport';
import { routes as flowReports } from './flowReports';
import { routes as reworkReport } from './reworkReport';
import { routes as timeSplitReport } from './timeSplitReport';
import { routes as wipReport } from './wipReport';

export const routes: Route[] = [...flowReports, ...boardHealth, ...activityReport, ...changelogReport, ...consumptionReport, ...reworkReport, ...decisionsReport, ...wipReport, ...timeSplitReport];
