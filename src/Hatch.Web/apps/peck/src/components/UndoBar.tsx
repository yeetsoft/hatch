/**
 * What follows a tick or a drop for a few seconds: the todo that was closed, and the one
 * button that puts it back. The status region is always on the page, empty
 * between offers, so a screen reader that is not sent to it still says what
 * appears in it. `title` is the todo just closed; null when nothing is offered.
 * `onPage` is a todo's own page, where the comment bar is fixed to the foot and
 * the offer sits above it instead; `withCaptureBar` is a list, where the capture
 * bar is fixed to the foot and the offer sits above that. `withFoot` is Focus,
 * whose Done and Not now are fixed to the foot, so the offer sits above those.
 */
export function UndoBar({
  title,
  what = "Done",
  onPage = false,
  withCaptureBar = false,
  withFoot = false,
  onUndo,
}: {
  title: string | null;
  what?: "Done" | "Dropped";
  onPage?: boolean;
  withCaptureBar?: boolean;
  withFoot?: boolean;
  onUndo: () => void;
}) {
  return (
    <div
      className={
        onPage
          ? "peck-undo-region peck-undo-region--page"
          : withCaptureBar
            ? "peck-undo-region peck-undo-region--capture"
            : withFoot
              ? "peck-undo-region peck-undo-region--foot"
              : "peck-undo-region"
      }
      role="status"
    >
      {title !== null && (
        <div className="peck-undo">
          <span className="peck-undo-text">{`${what}: ${title}`}</span>
          <button type="button" className="peck-undo-button" onClick={onUndo}>
            Undo
          </button>
        </div>
      )}
    </div>
  );
}
