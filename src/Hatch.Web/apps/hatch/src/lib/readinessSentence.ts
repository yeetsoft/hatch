/* The sentence under a Readiness row: what stops the next level, in the words
   of the design's table. Parts rather than a string, so the capability's name
   can be drawn heavier than the words around it. */

import { TOP_LEVEL } from './trl';
import { lookOf } from './readiness';
import { boardSentence } from './readinessGoal';
import type { LevelLabel } from './readinessLadder';
import type { ReadinessArea, ReadinessBlocker, ReadinessCapability } from '../types';

/** A piece of the sentence; a `name` is a capability's, drawn at weight 600. */
export interface SentencePart {
  text: string;
  name?: boolean;
}

/** The most capabilities the sentence names; any more are counted. */
const NAMED = 2;

const day = (at: string): string =>
  new Date(at).toLocaleDateString('en-GB', { day: 'numeric', month: 'short', timeZone: 'UTC' });

/** What an epic serving a capability is doing, by the capability's stage, as a phrase after the epic's key. */
export const IN_FLIGHT: Record<string, string> = {
  planned: 'is planned',
  building: 'is being built',
  in_review: 'is in review',
};

const BY_VERDICT: Record<ReadinessBlocker['state'], string> = {
  cannot_tell: 'could not be told',
  does_not_hold: 'does not hold yet',
  not_checked: 'has not been checked',
};

/** What one blocker's capability is doing, as a phrase that follows its name. */
export function phraseOf(blocker: ReadinessBlocker, cap: ReadinessCapability | undefined): string {
  const look = cap ? lookOf(cap) : 'not-started';

  if (cap && look === 'stopped' && cap.stoppedHoldingAt) return `stopped holding on ${day(cap.stoppedHoldingAt)}`;
  if (look === 'waiting') return 'waits on a person';
  if (cap && look === 'in-progress') return IN_FLIGHT[cap.stage] ?? 'is being built';
  if (blocker.state === 'not_checked' && blocker.draft) return 'is a draft';
  return BY_VERDICT[blocker.state];
}

/** The sentence under an area's row, or null for a heading, which has none. */
export function sentenceOf(area: Pick<ReadinessArea, 'level' | 'stops' | 'capabilities' | 'goal'>, label: LevelLabel = 'TRL'): SentencePart[] | null {
  if (area.level === null) return null;

  if (area.stops === null) {
    if (area.capabilities.length === 0) return [{ text: 'Nothing is written yet.' }];
    if (area.level >= TOP_LEVEL) return [{ text: 'Nothing is left to prove.' }];
    return [{ text: `Nothing is written above ${label} ${area.level}.` }];
  }

  const { level, blockers } = area.stops;
  const byId = new Map(area.capabilities.map((c) => [c.id, c]));
  const phrase = (blocker: ReadinessBlocker) => phraseOf(blocker, byId.get(blocker.capabilityId));
  const parts: SentencePart[] = [{ text: `To ${label} ${level}: ` }];

  /* Two are named. Where three or more stop the level, the first is named and the rest counted. */
  const named = blockers.length > NAMED ? blockers.slice(0, 1) : blockers;

  named.forEach((blocker, i) => {
    if (i > 0) parts.push({ text: '; ' });
    parts.push({ text: blocker.shortName, name: true });
    parts.push({ text: ` ${phrase(blocker)}` });
  });

  if (blockers.length > NAMED) parts.push({ text: `, and ${blockers.length - 1} more` });

  parts.push({ text: '.' });
  if (area.goal?.board) parts.push({ text: ` ${boardSentence(area.goal.board)}.` });
  return parts;
}

/** The sentence as one string. */
export const sentenceText = (area: Parameters<typeof sentenceOf>[0], label: LevelLabel = 'TRL'): string | null =>
  sentenceOf(area, label)?.map((p) => p.text).join('') ?? null;
