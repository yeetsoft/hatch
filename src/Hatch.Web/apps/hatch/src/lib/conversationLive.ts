/**
 * Following one conversation while it is being answered.
 *
 * A plain loop, with the client, the sleep and the stop signal handed in, so it
 * runs in a test with no browser. `useConversation` is the wiring.
 */

import type { Conversation, ConversationEvent, ConversationReceipt } from '../types';
import { HttpError, message } from './errors';

/** How long one events request is held open, in seconds. */
export const WAIT_SECONDS = 2;

/** How long to sit after a failed read before trying again. */
export const RETRY_MS = 3000;

export interface LiveClient {
  getConversation(id: string, signal?: AbortSignal): Promise<Conversation>;
  getConversationEvents(id: string, after: number, wait: number, signal?: AbortSignal): Promise<ConversationEvent[]>;
  getConversations(): Promise<Conversation[]>;
  getConversationReceipts(id: string, signal?: AbortSignal): Promise<ConversationReceipt[]>;
}

export interface Followed {
  id: string;
  /** The last answer read, or null before one. */
  conversation: Conversation | null;
  /** What the turns did to the board, as the last good read has it; empty before one. */
  receipts: ConversationReceipt[];
  /** The board has no such conversation of the caller's. */
  missing: boolean;
  /** What the last read failed with, or null. */
  error: string | null;
}

/** The held lines with the new ones added, by id, oldest first. */
export function mergeEvents(held: readonly ConversationEvent[], more: readonly ConversationEvent[]): ConversationEvent[] {
  const byId = new Map(held.map((event) => [event.id, event]));
  for (const event of more) byId.set(event.id, event);
  return [...byId.values()].sort((a, b) => a.id - b.id);
}

export async function followConversation({
  id,
  client,
  sleep,
  signal,
  publish,
  initial = null,
  initialReceipts = [],
}: {
  id: string;
  client: LiveClient;
  sleep: (ms: number, signal: AbortSignal) => Promise<void>;
  signal: AbortSignal;
  publish: (next: Followed) => void;
  /** What is already on screen, so a restart does not blank it. */
  initial?: Conversation | null;
  initialReceipts?: ConversationReceipt[];
}): Promise<void> {
  let conversation = initial;
  let receipts = initialReceipts;
  /* The whole conversation is read first, and again once a turn ends, for the
     totals and any last lines. */
  let whole = true;

  const say = (error: string | null = null, missing = false) => {
    if (!signal.aborted) publish({ id, conversation, receipts, missing, error });
  };

  /* Replaces what is held, never appends: the board's list is the whole record.
     Its own try, so a failed read keeps the old receipts and never holds up the
     transcript, which has already been published. */
  const refreshReceipts = async () => {
    try {
      const read = await client.getConversationReceipts(id, signal);
      if (signal.aborted) return;
      /* Said again only where the list changed: most reads bring the same one. */
      const changed = JSON.stringify(read) !== JSON.stringify(receipts);
      receipts = read;
      if (changed) say();
    } catch {
      /* Keep what is on screen. The next read tries again. */
    }
  };

  while (!signal.aborted) {
    try {
      if (whole || conversation === null) {
        const read = await client.getConversation(id, signal);
        if (signal.aborted) return;
        conversation = { ...read, events: read.events ?? [] };
        whole = false;
        say();
        await refreshReceipts();
        if (signal.aborted) return;
        if (conversation.state === 'idle') return;
        continue;
      }

      const after = conversation.events?.at(-1)?.id ?? 0;
      const more = await client.getConversationEvents(id, after, WAIT_SECONDS, signal);
      if (signal.aborted) return;

      if (more.length > 0) {
        conversation = { ...conversation, events: mergeEvents(conversation.events ?? [], more) };
        say();
        await refreshReceipts();
        continue;
      }

      /* Nothing new. A finished turn writes no line, so the state is asked. */
      const row = (await client.getConversations()).find((c) => c.id === id);
      if (signal.aborted) return;
      if (row === undefined || row.state === 'idle') {
        whole = true;
        continue;
      }
      conversation = { ...row, events: conversation.events };
      say();
    } catch (err) {
      if (signal.aborted) return;
      if (err instanceof HttpError && err.status === 404) {
        conversation = null;
        say(null, true);
        return;
      }
      say(message(err));
      await sleep(RETRY_MS, signal);
    }
  }
}
