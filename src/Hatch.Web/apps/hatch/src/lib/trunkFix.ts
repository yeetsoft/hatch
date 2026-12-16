import type { TrunkFix } from '../types';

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
