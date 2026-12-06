import type { ShownTodo } from '../keep';

/** `skipped` with each key once, at its last position: skipping a key already in it moves it to the end again, rather than adding a second one. */
function lastOccurrenceEach(skipped: readonly string[]): string[] {
  const seen = new Set<string>();
  const deduped: string[] = [];
  for (let i = skipped.length - 1; i >= 0; i--) {
    const key = skipped[i];
    if (seen.has(key)) continue;
    seen.add(key);
    deduped.unshift(key);
  }
  return deduped;
}

/**
 * `inbox`, oldest first, with every key in `skipped` moved to the end, in
 * the order it was skipped, so a todo set aside with Skip comes back once
 * everybody else in the walk is through. A key `inbox` no longer holds -
 * placed, given away or otherwise gone - is left out.
 */
export function sortWalk(inbox: readonly ShownTodo[], skipped: readonly string[]): ShownTodo[] {
  const byKey = new Map(inbox.map((todo) => [todo.key, todo]));
  const skippedHere = lastOccurrenceEach(skipped).filter((key) => byKey.has(key));
  const head = inbox.filter((todo) => !skippedHere.includes(todo.key));
  return [...head, ...skippedHere.flatMap((key) => byKey.get(key) ?? [])];
}
