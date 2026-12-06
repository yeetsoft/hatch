import type { Choice } from './choice';
import type { ListMember, TodoFull } from '../keep/types';
import { NOBODY } from './askedByChoices';

/** "You" for the owner, a name for anyone else, "Nobody yet" for a todo nobody has. */
export function whoDoesIt(assignee: TodoFull['assignee'], ownerName?: string): string {
  const name = assignee?.name;
  if (!name) return 'Nobody yet';
  return name === ownerName ? 'You' : name;
}

/** The list's people, "You" for the owner, then Nobody; whoever has the todo now is marked. */
export function whoChoices(members: readonly ListMember[], assignee: TodoFull['assignee'], ownerName?: string): Choice[] {
  return [
    ...members.map((member) => ({
      id: member.personId,
      label: member.name === ownerName ? 'You' : member.name,
      current: assignee?.id === member.personId,
    })),
    { id: NOBODY, label: 'Nobody', current: !assignee },
  ];
}
