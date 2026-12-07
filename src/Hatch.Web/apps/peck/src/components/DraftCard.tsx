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
 * wrote it and that it is not sent, the draft itself, and one button, Copy. The
 * person sends it; nothing here does. All of it is on the phone, so it works
 * with no signal.
 */
export function DraftCard({
  todo,
  comment,
  members,
  ownerName,
}: {
  todo: ShownTodo;
  comment: TodoComment;
  members?: readonly ListMember[];
  ownerName?: string;
}) {
  const [outcome, setOutcome] = useState<'copied' | 'by-hand' | null>(null);
  const textRef = useRef<HTMLDivElement>(null);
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
        <span>{draftLabel(draftOwner(todo, comment, members), ownerName)}</span>
      </p>
      <div ref={textRef} className="peck-markdown peck-draft-text" dangerouslySetInnerHTML={html} />
      <button type="button" className="peck-draft-copy" onClick={() => void copy()}>
        {outcome === 'copied' ? (
          'Copied'
        ) : (
          <>
            Copy<span className="peck-sr-only"> draft</span>
          </>
        )}
      </button>
      {/* Always there, so that what it comes to say is read out. */}
      <p role="status" className={outcome === 'by-hand' ? 'peck-draft-by-hand' : 'peck-sr-only'}>
        {outcome === 'copied' ? 'Copied' : outcome === 'by-hand' ? BY_HAND_WORDS : ''}
      </p>
    </div>
  );
}
