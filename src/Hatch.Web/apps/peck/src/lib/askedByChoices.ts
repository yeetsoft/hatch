import type { Choice } from './choice';

/** The id of the choice that clears a field; no name can be it. */
export const NOBODY = '\u0000nobody';

/** The longest a name is kept, as Hatch bounds it. */
export const ADD_NAME_LIMIT = 240;

/** The names to choose from, as given, with Nobody last; the name that asked now is marked. */
export function askedByChoices(askers: readonly string[], current: string | null): Choice[] {
  return [
    ...askers.map((name) => ({ id: name, label: name, current: name === current })),
    { id: NOBODY, label: 'Nobody', current: current === null },
  ];
}

/** A name typed into the box, trimmed; null for none, which Add does not take. */
export function nameToAdd(typed: string): string | null {
  const name = typed.trim();
  return name === '' ? null : name.slice(0, ADD_NAME_LIMIT);
}
