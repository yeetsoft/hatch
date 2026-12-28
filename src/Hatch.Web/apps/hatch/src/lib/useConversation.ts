import { useCallback, useEffect, useRef, useState } from 'react';
import { getConversation, getConversationEvents, getConversationReceipts, getConversations } from '../api/client';
import type { Conversation, ConversationReceipt } from '../types';
import { followConversation, type Followed, type LiveClient } from './conversationLive';

const client: LiveClient = { getConversation, getConversationEvents, getConversationReceipts, getConversations };

const sleep = (ms: number, signal: AbortSignal) =>
  new Promise<void>((resolve) => {
    const done = () => {
      clearTimeout(timer);
      signal.removeEventListener('abort', done);
      resolve();
    };
    const timer = setTimeout(done, ms);
    signal.addEventListener('abort', done);
  });

export interface ConversationRead {
  /** Null until the first answer for this id, and where there is no such conversation. */
  conversation: Conversation | null;
  /** What the turns did to the board, from the board's own record. */
  receipts: ConversationReceipt[];
  missing: boolean;
  error: string | null;
  /** Start the read again, after a send or a rename. */
  restart: () => void;
}

/**
 * One conversation, followed while its tab is on screen.
 *
 * A hidden tab aborts the read and asks nothing; showing it again reads once
 * and follows from there. What was on screen for this id stays on screen
 * across a restart.
 */
export function useConversation(id: string | undefined): ConversationRead {
  const [read, setRead] = useState<Followed | null>(null);
  const [turn, setTurn] = useState(0);
  const held = useRef<Followed | null>(null);

  useEffect(() => {
    if (id === undefined) return;

    let abort: AbortController | null = null;
    const sync = () => {
      abort?.abort();
      abort = null;
      if (document.visibilityState !== 'visible') return;

      abort = new AbortController();
      void followConversation({
        id,
        client,
        sleep,
        signal: abort.signal,
        initial: held.current?.id === id ? held.current.conversation : null,
        initialReceipts: held.current?.id === id ? held.current.receipts : [],
        publish: (next) => {
          held.current = next;
          setRead(next);
        },
      });
    };

    document.addEventListener('visibilitychange', sync);
    sync();

    return () => {
      document.removeEventListener('visibilitychange', sync);
      abort?.abort();
    };
  }, [id, turn]);

  const restart = useCallback(() => setTurn((n) => n + 1), []);
  const current = read !== null && read.id === id ? read : null;

  return {
    conversation: current?.conversation ?? null,
    receipts: current?.receipts ?? [],
    missing: current?.missing ?? false,
    error: current?.error ?? null,
    restart,
  };
}
