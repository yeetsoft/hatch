/* The cards for keys the page already knows, read by key.

   An issue page names other issues it draws a row for - what it waits on, what
   waits on it, what it was filed from, the epics serving its capabilities -
   and each of those is a key it holds already. This reads exactly those cards
   from `GET /api/board/cards`, rather than the whole board to look them up in.

   The staleness guard is `createLedger`, as lib/usePickerLookup.ts has it: an
   answer to keys the page has since moved on from is never drawn. */

import { useEffect, useMemo, useRef, useState } from 'react';
import { getBoardCards } from '../api/client';
import { message } from './errors';
import { createLedger } from './refresh';
import type { IssueCard } from '../types';

const NONE: Map<string, IssueCard> = new Map();

/** The keys as the read asks for them: each once, in a fixed order, so the same
    set in another order is not another request. */
export const wantedKeys = (keys: readonly string[]): string[] => [...new Set(keys)].sort();

/**
 * @param keys The keys to draw cards for; none asks nothing. A card the server
 *             leaves out - a key that does not exist, or one out of the
 *             reader's scope - is absent from `byKey`, and the row draws the
 *             bare key.
 * @param stamp Read the same keys again when this changes - a board read, for a
 *             card that must stay as fresh as the board does.
 * @returns    `byKey`, the cards held so far - kept while a newer set is being
 *             read, so a row does not flash away - and `error`, set only while
 *             there is nothing held to draw from.
 */
export function useBoardCards(keys: readonly string[], stamp?: unknown): { byKey: Map<string, IssueCard>; error: string | null } {
  const signature = wantedKeys(keys).join(',');
  const wanted = useMemo(() => (signature ? signature.split(',') : []), [signature]);

  const [byKey, setByKey] = useState<Map<string, IssueCard>>(() => new Map());
  const [error, setError] = useState<string | null>(null);
  const held = useRef(false);
  const ledger = useRef(createLedger());

  useEffect(() => {
    if (wanted.length === 0) {
      // Whatever is still out is for keys the page no longer wants.
      ledger.current.invalidate();
      return;
    }

    const abort = new AbortController();
    const ticket = ledger.current.begin();
    getBoardCards(wanted, abort.signal).then(
      (cards) => {
        if (!ledger.current.isCurrent(ticket)) return;
        held.current = true;
        setByKey(new Map(cards.map((card) => [card.key, card])));
        setError(null);
      },
      (err: unknown) => {
        if (!ledger.current.isCurrent(ticket) || abort.signal.aborted) return;
        if (!held.current) setError(message(err));
      },
    );
    return () => abort.abort();
  }, [wanted, stamp]);

  // Nothing wanted is nothing held, whatever an older set left behind.
  return wanted.length === 0 ? { byKey: NONE, error: null } : { byKey, error };
}
