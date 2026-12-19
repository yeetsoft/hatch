import { useState } from 'react';
import { giveBackConversation, takeOverConversation } from '../api/client';
import { announceAssistantSeen } from './assistantSeen';
import { message } from './errors';
import type { TakeoverPresses } from './assistantTakeover';

export interface Takeover extends TakeoverPresses {
  /** Opens the offer, from the rail or the hint under the box. */
  open: () => void;
  /** Not now: closes the offer, the agent's own included. */
  dismiss: () => void;
  busy: boolean;
  /** The board's words for what the last press was refused. */
  error: string | null;
  take: (when: 'after' | 'now') => Promise<void>;
  /** Give back, and Cancel while it is still waiting. */
  give: () => Promise<void>;
}

interface Held extends TakeoverPresses {
  busy: boolean;
  error: string | null;
}

const UNPRESSED: Held = { offering: false, dismissedOffer: null, busy: false, error: null };

/** The presses that take a conversation's runner over and give it back, kept for each conversation. */
export function useTakeover({
  openId,
  offerId,
  restart,
}: {
  openId: string | undefined;
  /** The line id of the offer on screen or behind it, or null. */
  offerId: number | null;
  restart: () => void;
}): Takeover {
  const [held, setHeld] = useState<Record<string, Held>>({});
  const own = (openId !== undefined && held[openId]) || UNPRESSED;

  const set = (at: string, over: Partial<Held>) => setHeld((all) => ({ ...all, [at]: { ...(all[at] ?? UNPRESSED), ...over } }));

  const press = async (call: (id: string) => Promise<void>, answered: Partial<Held>) => {
    if (openId === undefined || own.busy) return;
    set(openId, { busy: true, error: null });
    try {
      await call(openId);
      set(openId, { busy: false, ...answered });
      announceAssistantSeen();
    } catch (err) {
      set(openId, { busy: false, error: message(err) });
    }
    restart();
  };

  return {
    offering: own.offering,
    dismissedOffer: own.dismissedOffer,
    busy: own.busy,
    error: own.error,
    open: () => openId !== undefined && set(openId, { offering: true, error: null }),
    dismiss: () => openId !== undefined && set(openId, { offering: false, dismissedOffer: offerId, error: null }),
    /* An offer once taken up is answered: a Cancel does not bring it back. */
    take: (when) => press((id) => takeOverConversation(id, when), { offering: false, dismissedOffer: offerId }),
    give: () => press(giveBackConversation, { offering: false }),
  };
}
