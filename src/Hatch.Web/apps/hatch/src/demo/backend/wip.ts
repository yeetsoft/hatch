/* How full the WIP section is, worked out from the sample. A simplified model:
   the only reason an issue is parked here is that it is human work, the first
   of the reasons Hatch itself knows. Nothing in the sample needs the others. */

import type { IssueType, Wip, WipSlice } from '../../types';
import { keepsRunnersOff } from '../../lib/humanWork';
import { runsAs } from '../../lib/wip';
import { wipSection } from '../sample/project';
import { hasChildren } from './cards';
import type { DemoState } from './state';

const HUMAN_WORK = 'it is human work';

export function wipOf(state: DemoState): Wip {
  const inWipColumn = new Set(state.statuses.filter((status) => status.isWip).map((status) => status.id));
  const slice = (types: IssueType[]): WipSlice => {
    const of = state.issues.filter((issue) => types.includes(runsAs(issue.type, hasChildren(state, issue))));
    const parkedIssues = of
      .filter((issue) => keepsRunnersOff(issue.humanWork))
      .map((issue) => ({ key: issue.key, title: issue.title, why: HUMAN_WORK }));
    const parkedKeys = new Set(parkedIssues.map((parked) => parked.key));
    const load = of.filter((issue) => !parkedKeys.has(issue.key) && inWipColumn.has(issue.statusId)).length;
    const limit = wipSection.slices.find((setting) => setting.types.join() === types.join())?.limit ?? null;
    return { types, limit, perRunner: null, runners: null, load, claimedInbound: 0, parked: parkedIssues.length, parkedIssues };
  };
  return { statusIds: wipSection.statusIds, slices: [slice(['story', 'bug']), slice(['epic'])] };
}
