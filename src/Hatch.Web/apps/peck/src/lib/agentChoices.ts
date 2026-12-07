import type { Choice } from './choice';
import type { OwnKey } from '../keep';

/** The id of the choice that takes the agent out; no key's id can be it. */
export const NO_AGENT = 'none';

/**
 * The caller's own keys to choose an agent from, then None, last. Member rows carry the agent's
 * name alone, never its id, so the current choice is found by matching `agentName` against a
 * key's name.
 */
export function agentChoices(keys: readonly OwnKey[], agentName: string | null): Choice[] {
  return [
    ...keys.map((key) => ({ id: key.id, label: key.name, current: key.name === agentName })),
    { id: NO_AGENT, label: 'None', current: agentName === null },
  ];
}
