import { useCallback, useEffect, useState } from 'react';
import { getConversationRunners, getConversations } from '../api/client';
import type { Conversation, ConversationRunner } from '../types';
import { message } from './errors';
import { pollWhileVisible } from './refresh';
import { POLL_MS } from './useRunners';

export interface ConversationList {
  /** Both null until the first answer. */
  conversations: Conversation[] | null;
  runners: ConversationRunner[] | null;
  error: string | null;
  reload: () => Promise<void>;
}

/** The person's conversations and the runners they can talk to, re-read while the tab is on screen. */
export function useConversationList(): ConversationList {
  const [conversations, setConversations] = useState<Conversation[] | null>(null);
  const [runners, setRunners] = useState<ConversationRunner[] | null>(null);
  const [error, setError] = useState<string | null>(null);

  const load = useCallback(async () => {
    try {
      const [rows, choices] = await Promise.all([getConversations(), getConversationRunners()]);
      setConversations(rows);
      setRunners(choices);
      setError(null);
    } catch (err) {
      setError(message(err));
    }
  }, []);

  useEffect(() => pollWhileVisible({ load: () => void load(), everyMs: POLL_MS }), [load]);

  return { conversations, runners, error, reload: load };
}
