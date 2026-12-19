/**
 * What the Assistant page draws about taking a runner's machine over: an
 * offer, a line while it waits, a band while it is held, or nothing.
 */

import type { Conversation } from '../types';
import { latestOffer, type Turn } from './conversationLines';

export type TakeoverKind = 'none' | 'offer' | 'waiting' | 'held' | 'returning';

export interface TakeoverView {
  kind: TakeoverKind;
  /** The ticket the loop holds, or null. */
  key: string | null;
  /** Whole minutes: since the loop claimed `key`, and since it was taken for `held`. */
  minutes: number;
  /** How it was asked for; null before it is. */
  when: 'after' | 'now' | null;
}

/** What the person has pressed here and the board does not know. */
export interface TakeoverPresses {
  /** They pressed Take over and have not yet chosen. */
  offering: boolean;
  /** The line id of the offer they said Not now to, or answered. */
  dismissedOffer: number | null;
}

const NONE: TakeoverView = { kind: 'none', key: null, minutes: 0, when: null };

const minutesSince = (at: string | null | undefined, now: Date): number =>
  at ? Math.max(0, Math.floor((now.getTime() - Date.parse(at)) / 60_000)) : 0;

export function takeoverView(
  conversation: Conversation | null,
  turns: readonly Turn[],
  { offering, dismissedOffer }: TakeoverPresses,
  now: Date,
): TakeoverView {
  if (conversation === null) return NONE;

  const { takeover, hostClaimKey: key } = conversation;
  if (takeover) {
    const { when } = takeover;
    if (takeover.state === 'asked') {
      return { kind: 'waiting', key, minutes: minutesSince(conversation.hostClaimedAt, now), when };
    }
    return { kind: takeover.state, key, minutes: minutesSince(takeover.heldAt, now), when };
  }

  /* The agent's offer stands while its turn is the last one. */
  const offer = latestOffer(conversation.events ?? []);
  const offered = offer !== null && offer.id !== dismissedOffer && offer.turnId === turns.at(-1)?.turnId;
  if (!offering && !offered) return NONE;
  return { kind: 'offer', key, minutes: minutesSince(conversation.hostClaimedAt, now), when: null };
}

export const minutesPhrase = (minutes: number): string => `${minutes} ${minutes === 1 ? 'minute' : 'minutes'}`;
