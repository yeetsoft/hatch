import { useCallback, useEffect, useSyncExternalStore } from 'react';
import { keep, type ShownTodo } from '../keep';
import type { TodoComment } from '../keep/types';

/** The offer of Undo that follows saying a draft was sent, in the shape `UndoBar` takes. */
export type DraftSentOffer = { what: string; title: string };

/**
 * Saying a draft on the todo on screen was sent: the mark held on the phone for a
 * few seconds to undo (`keep.sent`), and the offer of Undo that shows while it
 * waits. The card reads as sent from the moment it is held, since the held mark
 * is already laid over the list. Nothing is sent, and the todo stays open.
 * Leaving the screen queues a mark still held, as a hand-off is.
 */
export function useDraftSent(todo: ShownTodo | undefined) {
  const held = useSyncExternalStore(keep.sent.subscribe, keep.sent.current);

  useEffect(() => () => void keep.sent.flush(), []);

  const key = todo?.key;
  // The same function while the todo is the same, so a card that is memoised is not drawn again for nothing.
  const mark = useCallback(
    (comment: Pick<TodoComment, 'id'>) => {
      if (key === undefined) return;
      void keep.sent.hold({ kind: 'sent', todo: key, comment: comment.id }).catch(() => undefined);
    },
    [key],
  );

  const offer: DraftSentOffer | null = held && todo && held.todo === todo.key ? { what: 'Sent', title: todo.title } : null;

  return {
    offer,
    /** Says `comment`, a draft on the todo, was sent. Does nothing where there is no todo. */
    mark,
    /** Takes the held mark back, sending nothing. */
    undo: (): void => void keep.sent.undo(),
  };
}
