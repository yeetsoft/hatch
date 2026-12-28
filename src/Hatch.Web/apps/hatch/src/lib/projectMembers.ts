/* The list arithmetic behind the Projects page's members cell.

   Operates on ProjectMember[], the shape every read and every write already
   carries - unlike lib/repositories.ts there is no separate write shape here,
   since a member edit is one person at a time rather than a whole-list PUT.
   No DOM, same reasoning as lib/projectKey.ts and lib/repositories.ts. */

import type { Project, ProjectMember } from '../types';

export interface ProjectMembersDraft {
  known: ProjectMember[];
  members: ProjectMember[];
}

export interface ProjectMembersDiff {
  puts: { personId: string; role: string; forgeLogin?: string; preApprovesPullRequests?: boolean }[];
  deletes: string[];
}

/** Both halves start as the project's current members - `known` is what the
    server last said, `members` is what gets edited from here. */
export function openProjectMembersDraft(project: Project): ProjectMembersDraft {
  return { known: project.members, members: project.members };
}

/** The account as the server would keep it: trimmed, with null and blank the same. */
function accountOf(member: ProjectMember | undefined): string {
  return (member?.forgeLogin ?? '').trim();
}

/** The minimal set of writes that would carry `draft.members` back to the
    server: a put for every member whose role, forge account or pre-approval
    switch is new or has changed, a delete for every known member missing from
    the draft. A put carries `forgeLogin` (`""` clears it) only when the
    trimmed account changed, and the switch only when it changed, so a role-only
    change sends the body it always has. A member present in both with nothing
    changed produces neither. */
export function projectMembersDiff(draft: ProjectMembersDraft): ProjectMembersDiff {
  const known = new Map(draft.known.map((m) => [m.personId, m]));
  const puts: ProjectMembersDiff['puts'] = [];
  for (const m of draft.members) {
    const was = known.get(m.personId);
    const account = accountOf(m);
    const accountChanged = account !== accountOf(was);
    const switchChanged = (m.preApprovesPullRequests ?? false) !== (was?.preApprovesPullRequests ?? false);
    if (was && was.role === m.role && !accountChanged && !switchChanged) continue;
    const put: ProjectMembersDiff['puts'][number] = { personId: m.personId, role: m.role };
    if (accountChanged) put.forgeLogin = account;
    if (switchChanged) put.preApprovesPullRequests = m.preApprovesPullRequests ?? false;
    puts.push(put);
  }
  const memberIds = new Set(draft.members.map((m) => m.personId));
  const deletes = draft.known.filter((m) => !memberIds.has(m.personId)).map((m) => m.personId);
  return { puts, deletes };
}

/** Whether any row is `'owner'`. */
export function hasOwner(members: ProjectMember[]): boolean {
  return members.some((m) => m.role === 'owner');
}

/** null, or a sentence, when `personId` is the only `'owner'` in `members` and
    removing it would leave none - the same refusal ProjectsController.DeleteMember
    gives back as a 409. */
export function removeObjection(members: ProjectMember[], personId: string): string | null {
  const member = members.find((m) => m.personId === personId);
  if (member?.role !== 'owner') return null;
  if (members.filter((m) => m.role === 'owner').length > 1) return null;
  return 'Would be left with no owner.';
}

/** null, or a sentence, when `personId` is the only `'owner'` in `members` and
    re-roling it to anything but `'owner'` would leave none - the same refusal
    ProjectsController.PutMember gives back as a 409. */
export function roleObjection(members: ProjectMember[], personId: string, role: string): string | null {
  if (role === 'owner') return null;
  const member = members.find((m) => m.personId === personId);
  if (member?.role !== 'owner') return null;
  if (members.filter((m) => m.role === 'owner').length > 1) return null;
  return 'Would be left with no owner.';
}

/** `members` with `personId` removed, or unchanged when `removeObjection` objects. */
export function withoutMember(members: ProjectMember[], personId: string): ProjectMember[] {
  if (removeObjection(members, personId) !== null) return members;
  return members.filter((m) => m.personId !== personId);
}

/** `members` with `personId` re-roled to `role`, or unchanged when `roleObjection` objects. */
export function reroled(members: ProjectMember[], personId: string, role: string): ProjectMember[] {
  if (roleObjection(members, personId, role) !== null) return members;
  return members.map((m) => (m.personId === personId ? { ...m, role } : m));
}

/** Appends `person` at `role`, or re-roles it in place when its id is already present. */
export function withMember(
  members: ProjectMember[],
  person: { id: string; name: string },
  role: string,
): ProjectMember[] {
  if (members.some((m) => m.personId === person.id)) {
    return members.map((m) => (m.personId === person.id ? { ...m, role } : m));
  }
  return [...members, { personId: person.id, name: person.name, role }];
}

/** `members` with `personId`'s forge account set to `text`, as typed. A text that
    trims to nothing also switches pre-approval off, so a clear never meets the
    server's 400 for a switch with no account. */
export function withForgeLogin(members: ProjectMember[], personId: string, text: string): ProjectMember[] {
  const blank = text.trim() === '';
  return members.map((m) =>
    m.personId === personId
      ? { ...m, forgeLogin: text, preApprovesPullRequests: blank ? false : m.preApprovesPullRequests }
      : m,
  );
}

/** `members` with `personId`'s pre-approval set to `on`, or unchanged when
    `on` and `preApprovalObjection` objects. */
export function withPreApproval(members: ProjectMember[], personId: string, on: boolean): ProjectMember[] {
  const member = members.find((m) => m.personId === personId);
  if (!member) return members;
  if (on && preApprovalObjection(member) !== null) return members;
  return members.map((m) => (m.personId === personId ? { ...m, preApprovesPullRequests: on } : m));
}

/** null, or a sentence, when `member` has no forge account and so cannot be
    pre-approved - the same refusal the members route gives back as a 400. */
export function preApprovalObjection(member: ProjectMember): string | null {
  return accountOf(member) === '' ? 'Needs a forge account.' : null;
}
