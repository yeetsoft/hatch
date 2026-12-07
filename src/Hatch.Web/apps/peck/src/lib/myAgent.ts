import type { ListMember } from '../keep/types';

/** The key a person has let into a list as their agent: its id, which a hand-off names, and its name. */
export type MyAgent = { id: string; name: string };

/**
 * The owner's agent in a list, read off the owner's own row (found by name, as Sort reads the owner). Null
 * unless the row carries both the agent's name and its id: Hatch gives the id on the caller's row alone, and
 * a copy of the list kept before agents has neither.
 */
export function myAgent(members: readonly ListMember[] | null | undefined, ownerName: string | undefined): MyAgent | null {
  if (!members || ownerName === undefined) return null;
  const own = members.find((member) => member.name === ownerName);
  return own?.agent && own.agentId ? { id: own.agentId, name: own.agent } : null;
}
