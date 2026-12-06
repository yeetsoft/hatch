import type { ShownList } from '../keep';

/** Lists by name, case-blind, a tie broken by key, so the order is the same on every phone. */
export function byName<T extends Pick<ShownList, 'key'> & { full: Pick<ShownList['full'], 'name'> }>(lists: readonly T[]): T[] {
  return [...lists].sort((a, b) => a.full.name.toLowerCase().localeCompare(b.full.name.toLowerCase()) || (a.key < b.key ? -1 : a.key > b.key ? 1 : 0));
}

/**
 * The key `/peck/` opens: the last list used where the phone still holds it,
 * else the first list by name, else undefined where the phone holds none.
 */
export function listToOpen(lists: readonly (Pick<ShownList, 'key'> & { full: Pick<ShownList['full'], 'name'> })[], last: string | undefined): string | undefined {
  if (last !== undefined && lists.some((list) => list.key === last)) return last;
  return byName(lists)[0]?.key;
}
