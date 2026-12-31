import type { Issue, Status, TrunkFix } from '../types';

/** Whether a card or issue is named as a failing trunk's fix. Null, absent
    and an empty list all read as none. */
export function hasTrunkFix(fixes: TrunkFix[] | null | undefined): fixes is TrunkFix[] {
  return Array.isArray(fixes) && fixes.length > 0;
}

/** The mark's hover title, in words: which trunk is failing and which checks.
    Where more than one trunk is named, each also names its repository. */
export function trunkFixTitle(fixes: TrunkFix[] | null | undefined): string {
  if (!hasTrunkFix(fixes)) return '';
  const many = fixes.length > 1;
  return fixes
    .map((fix) => {
      const trunk = many ? `${fix.canonical} ${fix.trunk}` : fix.trunk;
      const checks = fix.checks.length > 0 ? ` (${fix.checks.join(', ')})` : '';
      return `Fixes the trunk - ${trunk} is failing${checks}`;
    })
    .join('; ');
}

/** What a ticked box says: which trunk and which checks, for example
    `main: build, test`. Where more than one trunk is named, each also names
    its repository first. */
export function trunkFixSaid(fixes: TrunkFix[] | null | undefined): string {
  if (!hasTrunkFix(fixes)) return '';
  const many = fixes.length > 1;
  return fixes
    .map((fix) => {
      const trunk = many ? `${fix.canonical} ${fix.trunk}` : fix.trunk;
      return fix.checks.length > 0 ? `${trunk}: ${fix.checks.join(', ')}` : trunk;
    })
    .join('; ');
}

/** Why the box cannot be ticked, or null where it can. The reasons come in the
    server's order, so a refusal the page would have drawn is the one the title
    gives. A ticked box is never blocked, so a finished issue can be let go. */
export function trunkFixBlocked(
  issue: Pick<Issue, 'key' | 'type' | 'projectKey' | 'trunkFix' | 'failingTrunks' | 'childKeys' | 'childBeyondScope'>,
  status: Pick<Status, 'isTerminal' | 'isDeferred'> | undefined,
): string | null {
  if (hasTrunkFix(issue.trunkFix)) return null;
  if (issue.type === 'epic' || issue.type === 'ambition') {
    return `${issue.key} is ${issue.type === 'epic' ? 'an epic' : 'an ambition'}, and no session writes code on one`;
  }
  if (issue.type === 'work' && (issue.childKeys.length > 0 || issue.childBeyondScope)) {
    return `${issue.key} has children, and no session writes code on it`;
  }
  if (status?.isTerminal || status?.isDeferred) {
    return `${issue.key} stands in a finished or deferred column, so it cannot fix the trunk`;
  }
  if (!hasTrunkFix(issue.failingTrunks)) {
    return `No trunk of ${issue.projectKey} is failing, so there is nothing for ${issue.key} to fix`;
  }
  return null;
}
