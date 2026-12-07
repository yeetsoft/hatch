import type { ChangeInput } from '../keep/changes';
import type { ShownList } from '../keep';

type Full = ShownList['full'];

const placedOpen = (full: Full) => full.open.filter((todo) => !todo.inInbox);

export type SortChoice = 'today' | 'later';

/**
 * The changes that place the inbox todo `key` beside the line: `today` just
 * above it, moving the line to stand under the todo just placed, so it reads
 * as today's; `later` just below it, leaving the line where it was.
 *
 * `laterAnchor` is the key the walk's last `later` left beside, or null where
 * none has yet; `today` always reads the line itself (`full.todayAfterKey`),
 * since each one moves it. Reading `laterAnchor` instead for `later` is what
 * keeps several sent the same way in one walk standing in the order sorted -
 * the first sorted stands first - rather than each landing back at the line,
 * ahead of the one before it.
 */
export function sortPlace(full: Full, key: string, choice: SortChoice, laterAnchor: string | null): ChangeInput[] {
  const placed = placedOpen(full);
  const anchor = choice === 'today' ? full.todayAfterKey : (laterAnchor ?? full.todayAfterKey);
  const at = anchor === null ? -1 : placed.findIndex((todo) => todo.key === anchor);

  const above = at >= 0 ? [placed[at].key] : [];
  const below = at + 1 < placed.length ? [placed[at + 1].key] : [];

  const changes: ChangeInput[] = [{ kind: 'place', todo: key, above, below }];
  if (choice === 'today') changes.push({ kind: 'today', list: full.key, after: key });
  return changes;
}
