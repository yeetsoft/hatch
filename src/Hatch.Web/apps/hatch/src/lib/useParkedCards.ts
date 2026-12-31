/* The cards a board dialog draws its rows from, with the parked tickets the
   board left out added. The board is not sent a parked card while its lot is
   closed, so a queue or a train row naming one is read by key. */

import { useMemo } from 'react';
import { useBoardCards } from './useBoardCards';
import type { IssueCard } from '../types';

/**
 * @param cards The page's own cards.
 * @param wanted The keys the dialog has rows for - none while it is closed, or
 *               where the board holds every parked card already.
 * @returns `cards`, and each wanted card outside them that is parked.
 */
export function useParkedCards(cards: readonly IssueCard[], wanted: readonly string[]): readonly IssueCard[] {
  const held = useMemo(() => new Set(cards.map((card) => card.key)), [cards]);
  const { byKey } = useBoardCards(wanted.filter((key) => !held.has(key)));
  const parked = [...byKey.values()].filter((card) => card.parked && !held.has(card.key));
  return parked.length === 0 ? cards : [...cards, ...parked];
}
