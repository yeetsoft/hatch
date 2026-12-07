import type { Choice } from './choice';
import type { ListMember, TodoFull } from '../keep/types';
import { agentHolder, agentWords } from './agentOf';
import { NOBODY } from './askedByChoices';

/**
 * "You" for the owner, a name for anyone else, "Nobody yet" for a todo nobody has;
 * "Your agent" or "{name}’s agent" for a todo a member's agent has, where `members` say whose it is.
 * "Your agent has it" where the owner's own row carries the agent's id and it is the assignee's.
 */
export function whoDoesIt(assignee: TodoFull['assignee'], ownerName?: string, members: readonly ListMember[] = []): string {
  const name = assignee?.name;
  if (!name) return 'Nobody yet';
  const holder = agentHolder({ assignee }, members);
  if (holder) {
    const own = holder.name === ownerName && holder.agentId && holder.agentId === assignee?.id;
    return own ? 'Your agent has it' : agentWords(holder, ownerName);
  }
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
