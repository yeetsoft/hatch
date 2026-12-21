/* The cards above an issue, read one at a time up its parents.

   The chain has no list of keys to ask for up front - each card names only its
   own parent, and the depth is not known - so this climbs: ask for the parent,
   then for the parent's parent, until a card has none or a key does not come
   back. The cards are then what `originChain` (lib/contribution.ts) reads, and
   what the dependency picker's ancestor exclusion walks, exactly as the
   board's cards were. */

import { useEffect, useState } from 'react';
import { getBoardCards } from '../api/client';
import type { IssueCard } from '../types';

/** Nobody nests fifty deep; it is the loop's own stop, besides the `seen` set. */
export const MAX_ANCESTORS = 50;

/**
 * Reads `parentKey`'s card, then its parent's, and so on.
 *
 * Stops at a miss (a card the server leaves out), at a key already met, which
 * is the loop guard `excludedKeys` has for the same reason, or at
 * `MAX_ANCESTORS`. The caller's `read` is given so a test can stand in for the
 * network.
 */
export async function climbParents(
  parentKey: string | null,
  read: (keys: string[], signal?: AbortSignal) => Promise<IssueCard[]> = getBoardCards,
  signal?: AbortSignal,
): Promise<IssueCard[]> {
  const cards: IssueCard[] = [];
  const seen = new Set<string>();
  let at = parentKey;
  while (at !== null && !seen.has(at) && cards.length < MAX_ANCESTORS) {
    seen.add(at);
    const found = (await read([at], signal)).find((card) => card.key === at);
    if (!found) break;
    cards.push(found);
    at = found.parentKey;
  }
  return cards;
}

/**
 * The cards above an issue, nearest first, as far as they could be read. Empty
 * until the first answer, and where a read fails: a missing ancestor is a row
 * not drawn, never an error on the page.
 */
export function useOriginAncestors(parentKey: string | null): { cards: IssueCard[] } {
  const [held, setHeld] = useState<{ parentKey: string | null; cards: IssueCard[] }>({ parentKey: null, cards: [] });

  useEffect(() => {
    if (parentKey === null) return;
    const abort = new AbortController();
    climbParents(parentKey, getBoardCards, abort.signal).then(
      (cards) => {
        if (!abort.signal.aborted) setHeld({ parentKey, cards });
      },
      () => {},
    );
    return () => abort.abort();
  }, [parentKey]);

  // An answer for another parent is not this issue's chain.
  return { cards: held.parentKey === parentKey ? held.cards : [] };
}
