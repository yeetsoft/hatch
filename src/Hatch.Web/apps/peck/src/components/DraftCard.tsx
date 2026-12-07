import { useEffect, useMemo, useRef, useState } from 'react';
import type { ShownTodo } from '../keep';
import type { ListMember, TodoComment } from '../keep/types';
import { copyDraft, draftLabel, draftOwner } from '../lib/drafts';
import { renderMarkdown } from '../lib/renderMarkdown';
import { COPIED_MS } from '../lib/useTodoActions';
import { AgentMark } from './AgentMark';

/** What the card says where the browser would not take the draft. */
export const BY_HAND_WORDS = 'Couldn’t copy. The text is selected, so copy it by hand.';

/**
 * An agent's draft, drawn the same on a todo's page and in Focus: whose agent
 * wrote it and whether it is sent, the draft itself, and two buttons, Copy and
 * "I sent it". The person sends it; nothing here does, and "I sent it" only says
 * they did. It goes once the draft is marked, and Copy stays. All of it is on the
 * phone, so it works with no signal.
 */
export function DraftCard({
  todo,
  comment,
  members,
  ownerName,
  onSent,
}: {
  todo: ShownTodo;
  comment: TodoComment;
  members?: readonly ListMember[];
  ownerName?: string;
  /** Says the draft was sent. Without it the card has no such button. */
  onSent?: (comment: TodoComment) => void;
}) {
  const [outcome, setOutcome] = useState<'copied' | 'by-hand' | null>(null);
  const textRef = useRef<HTMLDivElement>(null);
  const copyRef = useRef<HTMLButtonElement>(null);
  // The same object while the draft is the same: a fresh one may have React write the markup again, which drops a selection.
  // `renderMarkdown` sanitizes: see `lib/renderMarkdown.ts`.
  const html = useMemo(() => ({ __html: renderMarkdown(comment.body) }), [comment.body]);

  // **Copied** lasts a moment.
  useEffect(() => {
    if (outcome !== 'copied') return;
    const timer = setTimeout(() => setOutcome(null), COPIED_MS);
    return () => clearTimeout(timer);
  }, [outcome]);

  async function copy() {
    setOutcome(
      await copyDraft(comment.body, navigator.clipboard, () => {
        if (textRef.current) getSelection()?.selectAllChildren(textRef.current);
      }),
    );
  }

  return (
    <div className="peck-draft">
      <p className="peck-draft-label">
        <AgentMark className="peck-draft-mark" />
        <span>{draftLabel(draftOwner(todo, comment, members), ownerName, comment.sentAt, comment.sentBy)}</span>
      </p>
      <div ref={textRef} className="peck-markdown peck-draft-text" dangerouslySetInnerHTML={html} />
      <div className="peck-draft-actions">
        <button ref={copyRef} type="button" className="peck-draft-copy" onClick={() => void copy()}>
          {outcome === 'copied' ? (
            'Copied'
          ) : (
            <>
              Copy<span className="peck-sr-only"> draft</span>
            </>
          )}
        </button>
        {onSent && !comment.sentAt && (
          <button type="button" className="peck-draft-sent" onClick={() => {
              onSent(comment);
              // The button goes once the draft is marked: the keyboard stays on the card, at Copy.
              copyRef.current?.focus();
            }}>
            I sent it<span className="peck-sr-only"> (this draft)</span>
          </button>
        )}
      </div>
      {/* Always there, so that what it comes to say is read out. */}
      <p role="status" className={outcome === 'by-hand' ? 'peck-draft-by-hand' : 'peck-sr-only'}>
        {outcome === 'copied' ? 'Copied' : outcome === 'by-hand' ? BY_HAND_WORDS : ''}
      </p>
    </div>
  );
}
