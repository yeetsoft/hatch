import { useEffect, useState } from 'react';
import { sendConversationMessage, startConversation, stopConversation } from '../api/client';
import { message } from './errors';
import type { ConversationRunner } from '../types';

/** The draft, the error and the unsent message of the box that starts a conversation -
    the same key pages/AssistantPage.tsx's own `key` falls back to. */
export const NEW = 'new';

interface Pending {
  key: string;
  text: string;
  /** The last line there was when it was sent: its own line comes after. */
  after: number;
}

export interface AssistantComposerInput {
  /** `openId ?? NEW` - which box is open right now. */
  key: string;
  openId: string | undefined;
  runner: ConversationRunner | null;
  lastEvent: number;
  /** Starts the open conversation's read again, after a send or a stop. */
  restart: () => void;
  reload: () => Promise<void>;
  /** A conversation was just created from the box with no `openId`: `target`'s id. */
  onStarted: (id: string) => void;
  /** The issue key the person has in view. A first message typed with one in view
      hands it to the runner; the transcript keeps only what was typed. */
  subject?: string | null;
}

export interface AssistantComposer {
  draft: string;
  setDraft: (text: string) => void;
  /** A message sent and not yet in the transcript. */
  unsent: string | null;
  sending: boolean;
  /** The board's words for what the last send or stop refused. */
  error: string | null;
  /** Sends the draft, or `overrideText` in its place: a suggestion's own words,
      which are never what was typed and so leave the draft alone. */
  send: (overrideText?: string) => Promise<void>;
  stop: () => Promise<void>;
}

/**
 * What sends and stops a message: the draft in the box, the one just sent
 * and not yet arrived, and the error either left behind.
 *
 * `/assistant` and the docked panel (components/AssistantPanel.tsx) each hold
 * their own instance, so one's draft and one's pending send are never the
 * other's.
 */
export function useAssistantComposer({
  key,
  openId,
  runner,
  lastEvent,
  restart,
  reload,
  onStarted,
  subject,
}: AssistantComposerInput): AssistantComposer {
  const [drafts, setDrafts] = useState<Record<string, string>>({});
  const [errors, setErrors] = useState<Record<string, string | null>>({});
  const [pending, setPending] = useState<Pending | null>(null);
  const [sending, setSending] = useState(false);

  const setDraftAt = (at: string, text: string) => setDrafts((held) => ({ ...held, [at]: text }));
  const setErrorAt = (at: string, text: string | null) => setErrors((held) => ({ ...held, [at]: text }));

  const arrived = pending !== null && pending.key === openId && lastEvent > pending.after;
  const unsent = pending !== null && pending.key === key && !arrived ? pending.text : null;
  useEffect(() => {
    if (arrived) setPending(null);
  }, [arrived]);

  const send = async (overrideText?: string) => {
    const text = overrideText ?? drafts[key] ?? '';
    if (text.trim() === '' || sending || (openId === undefined && runner === null)) return;

    setSending(true);
    setErrorAt(key, null);
    if (overrideText === undefined) setDraftAt(key, '');
    const after = openId === undefined ? 0 : lastEvent;
    setPending({ key, text, after });

    let target = openId;
    try {
      if (target === undefined) target = (await startConversation(runner!.name)).id;
      /* Typed, and first: a suggestion's own words and a later message name nothing more. */
      if (openId === undefined && overrideText === undefined && subject) {
        await sendConversationMessage(target, text, subject);
      } else {
        await sendConversationMessage(target, text);
      }
      setPending({ key: target, text, after });
      if (openId === undefined) onStarted(target);
      else restart();
      void reload();
    } catch (err) {
      setPending(null);
      /* A conversation started for a message that was then refused is where the draft goes. */
      const home = target ?? NEW;
      /* Ahead of anything typed since, so neither is lost. */
      setDrafts((held) => ({ ...held, [home]: held[home] ? `${text}\n${held[home]}` : text }));
      setErrorAt(home, message(err));
      if (openId === undefined && target !== undefined) {
        onStarted(target);
        void reload();
      }
    } finally {
      setSending(false);
    }
  };

  const stop = async () => {
    if (openId === undefined) return;
    setErrorAt(key, null);
    try {
      await stopConversation(openId);
    } catch (err) {
      setErrorAt(key, message(err));
    }
    restart();
  };

  return {
    draft: drafts[key] ?? '',
    setDraft: (text) => setDraftAt(key, text),
    unsent,
    sending,
    error: errors[key] ?? null,
    send,
    stop,
  };
}
