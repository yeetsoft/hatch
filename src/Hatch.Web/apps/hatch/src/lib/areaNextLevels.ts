/* The page that reads what a session drafted for one area: which drafts there are, what has been decided of each, the
   footer's counted sentence and the level the goal would be raised to. Nothing here touches React or the DOM. */

import type { LevelLabel } from './readinessLadder';
import type { ReadinessArea, ReadinessCapability } from '../types';

/** What a person has done with a draft on this page. Keeping writes nothing, editing takes the draft over, and dropping
    removes it. */
export type Decision = 'kept' | 'edited' | 'dropped';

/** A draft as the page first found it, held so a card stays on screen after a write has made it something else. */
export interface DraftEntry {
  id: number;
  level: number;
  shortName: string;
}

/** One card: the draft as it stands now, with what has been decided of it. `capability` is null once it is no longer in
    the area, which reads as dropped whatever was clicked. */
export interface DraftCard {
  id: number;
  level: number;
  shortName: string;
  capability: ReadinessCapability | null;
  decision: Decision | null;
}

/** The area's drafts as read, lowest level first. */
export function draftsOf(area: Pick<ReadinessArea, 'capabilities'>): DraftEntry[] {
  return area.capabilities
    .filter((cap) => cap.draft)
    .map((cap) => ({ id: cap.id, level: cap.level, shortName: cap.shortName }))
    .sort((a, b) => a.level - b.level || a.id - b.id);
}

/** The area's drafts counted at each level, lowest first, as a row of the areas list carries them. */
export function draftCounts(area: Pick<ReadinessArea, 'capabilities'>): { level: number; count: number }[] {
  const counts = new Map<number, number>();
  for (const cap of area.capabilities) if (cap.draft) counts.set(cap.level, (counts.get(cap.level) ?? 0) + 1);

  return [...counts].map(([level, count]) => ({ level, count })).sort((a, b) => a.level - b.level);
}

/** The cards for `held`, in level order, each as the latest read of the area has it. A card whose capability has left
    the area is dropped. */
export function cardsOf(
  held: readonly DraftEntry[],
  area: Pick<ReadinessArea, 'capabilities'>,
  decisions: ReadonlyMap<number, Decision>,
): DraftCard[] {
  const byId = new Map(area.capabilities.map((cap) => [cap.id, cap]));

  return held
    .map((entry): DraftCard => {
      const capability = byId.get(entry.id) ?? null;
      return {
        id: entry.id,
        level: capability?.level ?? entry.level,
        shortName: capability?.shortName ?? entry.shortName,
        capability,
        decision: capability === null ? 'dropped' : (decisions.get(entry.id) ?? null),
      };
    })
    .sort((a, b) => a.level - b.level || a.id - b.id);
}

/** The cards grouped by level, lowest first. */
export function byLevel(cards: readonly DraftCard[]): { level: number; cards: DraftCard[] }[] {
  const groups: { level: number; cards: DraftCard[] }[] = [];
  for (const card of cards) {
    const group = groups.find((g) => g.level === card.level);
    if (group) group.cards.push(card);
    else groups.push({ level: card.level, cards: [card] });
  }

  return groups;
}

/** How many drafts still stand: those not dropped. Edited ones were taken over, so they no longer read as drafts to the
    server, but they are what the person kept. */
export const standing = (cards: readonly DraftCard[]): number => cards.filter((c) => c.decision !== 'dropped').length;

/** `2 kept at Level 5, 1 dropped at Level 6`, from what has been decided; an edited draft counts as kept. Null where
    nothing is decided. */
export function decidedSentence(cards: readonly DraftCard[], label: LevelLabel): string | null {
  const parts: string[] = [];
  for (const group of byLevel(cards)) {
    const kept = group.cards.filter((c) => c.decision === 'kept' || c.decision === 'edited').length;
    const dropped = group.cards.filter((c) => c.decision === 'dropped').length;
    if (kept > 0) parts.push(`${kept} kept at ${label} ${group.level}`);
    if (dropped > 0) parts.push(`${dropped} dropped at ${label} ${group.level}`);
  }

  return parts.length === 0 ? null : parts.join(', ');
}

/** The level raising the goal would set: the highest level of a draft that was kept or edited, where the area's goal is
    below it or there is none. Null where nothing was kept or the goal already covers it. */
export function raiseTo(cards: readonly DraftCard[], goal: { level: number } | null | undefined): number | null {
  const kept = cards.filter((c) => c.decision === 'kept' || c.decision === 'edited').map((c) => c.level);
  if (kept.length === 0) return null;

  const top = Math.max(...kept);
  return goal && goal.level >= top ? null : top;
}
