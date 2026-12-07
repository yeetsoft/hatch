export const fold = (text: string): string => text.normalize('NFD').replace(/\p{M}+/gu, '').toLowerCase();

/** The most people the search shows at once. */
export const MOST_FOUND = 6;

/**
 * Who a list could add, found by typing part of a name: people who are not in
 * it already, whose name holds what was typed, accents and capitals aside.
 * Nothing typed finds nobody, so the list of everyone is never drawn.
 */
export function findPeople<T extends { id: string; name: string }>(people: readonly T[], inList: readonly string[], typed: string): T[] {
  const wanted = fold(typed.trim());
  if (wanted === '') return [];
  const taken = new Set(inList);
  return people
    .filter((person) => !taken.has(person.id) && fold(person.name).includes(wanted))
    .sort((a, b) => a.name.localeCompare(b.name))
    .slice(0, MOST_FOUND);
}
