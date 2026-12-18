/* The words and looks of the Technology Readiness Level (TRL) chart, apart from
   the components that draw it. Nothing here touches React or the DOM, and
   nothing here asks the server. */

import { CLASS_OF } from './ambitionCards';
import { holdsVerb } from './ambitionLanes';
import type { CapabilityState } from '../types';

/** The levels of the scale, and so the cells of a bar. */
export const TOP_LEVEL = 9;

/** The scale's four stages, lowest first: the levels each covers, and those in words. */
export const STAGES = [
  { id: 'concept', word: 'Concept', from: 1, to: 3, range: 'TRL 1 to 3' },
  { id: 'prototype', word: 'Prototype', from: 4, to: 5, range: 'TRL 4 and 5' },
  { id: 'beta', word: 'Beta', from: 6, to: 6, range: 'TRL 6' },
  { id: 'live', word: 'Live', from: 7, to: TOP_LEVEL, range: 'TRL 7 to 9' },
] as const;

export type Stage = (typeof STAGES)[number];

/** The stage a level stands in, or null at 0, where nothing holds yet. */
export function stageOf(level: number): Stage | null {
  return STAGES.find((stage) => level >= stage.from && level <= stage.to) ?? null;
}

/** How a capability's dot is drawn: its state, or `stopped` for one that held and no longer does. The server's four
    states do not have the fifth: it is read from `stoppedHoldingAt`. */
export type DotLook = CapabilityState | 'stopped';

/** The five looks, in the order a label counts them. */
export const LOOKS: readonly DotLook[] = ['delivered', 'stopped', 'in-progress', 'waiting', 'not-started'];

/** Each look's class: the Ambitions page's for the four it has. */
export const LOOK_CLASS: Record<DotLook, (typeof CLASS_OF)[CapabilityState] | 'stopped'> = {
  ...CLASS_OF,
  stopped: 'stopped',
};

export const LOOK_WORDS: Record<DotLook, string> = {
  delivered: 'Holds',
  stopped: 'Stopped holding',
  waiting: 'Waiting on a person',
  'in-progress': 'In flight',
  'not-started': 'Not started',
};

/** An area's capabilities counted by the look of their dot; a look left out counts none. */
export type LookCounts = Partial<Record<DotLook, number>>;

const lookWords = (look: DotLook, n: number): string =>
  look === 'delivered' ? holdsVerb(n, 'team') : LOOK_WORDS[look].toLowerCase();

/** A bar as a screen reader hears it: "TRL 5 of 9, Prototype; 7 capabilities: 4 hold, 1 in flight, 2 not started." */
export function barLabel({ level, counts }: { level: number; counts: LookCounts }): string {
  const stage = stageOf(level);
  const stands = stage === null ? 'No level yet' : `TRL ${level} of ${TOP_LEVEL}, ${stage.word}`;

  const counted = LOOKS.map((look) => ({ look, n: counts[look] ?? 0 })).filter(({ n }) => n > 0);
  const total = counted.reduce((sum, { n }) => sum + n, 0);

  if (total === 0) return `${stands}; no capabilities.`;

  const parts = counted.map(({ look, n }) => `${n} ${lookWords(look, n)}`).join(', ');

  return `${stands}; ${total} ${total === 1 ? 'capability' : 'capabilities'}: ${parts}.`;
}
