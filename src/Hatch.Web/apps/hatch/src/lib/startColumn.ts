/* The column a new issue starts in: which columns the New issue dialog offers,
   which of them the chosen project's caller may not pick, which one is in
   force, and what - if anything - the filing sends.

   Mirrors the gates CreateIssueAsync meets for a named statusId: a deferred or
   terminal column is refused, a protected one is an owner's or approver's. The
   WIP section is left to the server, which alone knows how full it is, and its
   sentence is shown as it arrives. The merge gate does not apply: a new issue
   has no pull request to lack. */

import type { Project, Status } from '../types';

/** The columns an issue may be born in, in board order: neither parked on the
    shelf nor a done column. The leftmost is `[0]`. */
export function startColumns(statuses: Status[]): Status[] {
  return statuses.filter((s) => !s.isDeferred && !s.isTerminal).sort((a, b) => a.sortOrder - b.sortOrder);
}

/** Why a new issue may not start in `column` for this project, or null where
    it may. A project not found fails closed, the same as a non-approver. */
export function startBlocked(column: Status, project: Pick<Project, 'canApprove'> | null | undefined): string | null {
  return column.isProtected && !project?.canApprove ? 'Only an owner or approver may move work in here' : null;
}

/** The column in force: the pick, while it is still offered and still allowed,
    otherwise the leftmost. Kept as picked and clamped on the way out, so
    changing the project needs no effect and switching back restores the pick. */
export function startInForce(
  starts: Status[],
  pick: number | null,
  project: Pick<Project, 'canApprove'> | null | undefined,
): number | null {
  const picked = starts.find((s) => s.id === pick && startBlocked(s, project) === null);
  return picked?.id ?? starts[0]?.id ?? null;
}

/** What the filing sends as `statusId`: the column in force, unless it is the
    leftmost, which is what the server does for a request that names none -
    so an untouched dialog sends exactly what it always has. */
export function statusIdToFile(starts: Status[], inForce: number | null): number | undefined {
  return inForce !== null && inForce !== starts[0]?.id ? inForce : undefined;
}
