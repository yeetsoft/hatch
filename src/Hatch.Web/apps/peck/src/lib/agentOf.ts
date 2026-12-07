import type { ListMember, TodoFull } from '../keep/types';

/**
 * The member whose agent has this todo: its assignee is a key, and the key's
 * name is the one that member's agent goes by. Undefined for a todo a person
 * or nobody has, and for a key that is nobody's agent here - one that no longer
 * reaches the list reads as nobody's from Hatch itself.
 */
export function agentHolder(todo: Pick<TodoFull, 'assignee'>, members: readonly ListMember[]): ListMember | undefined {
  const assignee = todo.assignee;
  if (!assignee || assignee.kind !== 'key') return undefined;
  return members.find((member) => member.agent != null && member.agent === assignee.name);
}

/** Whether the reader's own agent has this todo: `ownerName` is the list's owner, as the rest of Peck reads them. */
export function ownAgentHas(todo: Pick<TodoFull, 'assignee'>, members: readonly ListMember[], ownerName?: string): boolean {
  if (ownerName === undefined) return false;
  return agentHolder(todo, members)?.name === ownerName;
}

/**
 * When the agent was given the todo, for "how long the agent has had it": the
 * hand-over's own time where the todo carries one, else the newest event that
 * gave it to a key, else when the todo was made.
 */
export function heldSince(todo: Pick<TodoFull, 'given' | 'events' | 'createdAt'>): string {
  if (todo.given) return todo.given.at;
  let newest: { at: string; time: number } | undefined;
  for (const event of todo.events ?? []) {
    if (event.kind !== 'assignee_changed') continue;
    const to = (event.payload as { to?: { kind?: string } | null } | null)?.to;
    if (to?.kind !== 'key') continue;
    const time = Date.parse(event.at);
    if (!Number.isNaN(time) && (!newest || time > newest.time)) newest = { at: event.at, time };
  }
  return newest?.at ?? todo.createdAt;
}

/** What a todo's holder is called: "Your agent" for the reader's own, "{name}’s agent" for another member's. */
export function agentWords(holder: ListMember, ownerName?: string): string {
  return holder.name === ownerName ? 'Your agent' : `${holder.name}’s agent`;
}
