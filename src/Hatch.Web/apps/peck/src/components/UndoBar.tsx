/**
 * What follows a tick for a few seconds: the todo that was done, and the one
 * button that puts it back. The status region is always on the page, empty
 * between offers, so a screen reader that is not sent to it still says what
 * appears in it. `title` is the todo just ticked; null when nothing is offered.
 */
export function UndoBar({ title, onUndo }: { title: string | null; onUndo: () => void }) {
  return (
    <div className="peck-undo-region" role="status">
      {title !== null && (
        <div className="peck-undo">
          <span className="peck-undo-text">{`Done: ${title}`}</span>
          <button type="button" className="peck-undo-button" onClick={onUndo}>
            Undo
          </button>
        </div>
      )}
    </div>
  );
}
