import { useEffect, useRef } from 'react';
import { markConversationSeen } from '../api/client';
import type { Conversation } from '../types';
import { announceAssistantSeen } from './assistantSeen';

/**
 * Tells the board a conversation's reply has been seen, once for each turn
 * that has ended (`ended`), however many lines the next one writes, and only
 * while the tab is visible. `active` is false where the conversation is held
 * but not on screen.
 */
export function useMarkConversationSeen(conversation: Conversation | null, ended: number, active = true): void {
  const marked = useRef('');
  useEffect(() => {
    if (!active || !conversation?.unseen || document.visibilityState !== 'visible') return;
    const mark = `${conversation.id}:${ended}`;
    if (marked.current === mark) return;
    marked.current = mark;
    markConversationSeen(conversation.id)
      .then(announceAssistantSeen)
      .catch(() => {
        marked.current = '';
      });
  }, [conversation, ended, active]);
}
