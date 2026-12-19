import { createContext, useContext } from 'react';

/**
 * The docked Assistant panel: whether it is open, which conversation it
 * shows, and what is typed into its box.
 *
 * The context and its hook rather than the component that provides them, in
 * a file of their own: a module that exports both a component and a hook
 * cannot be hot-reloaded, and the panel's state lives in that provider -
 * editing the panel would empty it every time. The same split
 * lib/useIssueConfirmations.ts takes, for the same reason. The provider and
 * the panel itself are in components/AssistantPanel.tsx.
 */
export interface AssistantPanel {
  open: boolean;
  /** Which conversation the panel shows, or null for one not yet started. */
  conversationId: string | null;
  setConversationId: (id: string | null) => void;
  /** The issue the panel was opened for, which its empty box offers to ask
      about; null for none. Dropped by any change of conversation. */
  subjectKey: string | null;
  /** Opens the panel on a new conversation with this subject. */
  openFor: (subjectKey: string | null) => void;
  /** What is typed into the current conversation's box and not yet sent. */
  draft: string;
  setDraft: (text: string) => void;
  /** Counts the openings that ask for the cursor in the box (the bar's entry
      and `openFor`). The panel serves each count once, so a reload or a change
      of page - which draw the box again - take no focus. Not stored. */
  focusAsk: number;
  toggle: () => void;
  close: () => void;
  /** Holds the bar's Assistant button, so closing by Escape can give it
      focus back. */
  registerEntry: (el: HTMLElement | null) => void;
}

export const AssistantPanelContext = createContext<AssistantPanel | null>(null);

/** What the bar's entry and the panel itself need. The provider is the only thing that writes it. */
export function useAssistantPanel(): AssistantPanel {
  const held = useContext(AssistantPanelContext);
  if (!held) throw new Error('useAssistantPanel outside AssistantPanelProvider');
  return held;
}
