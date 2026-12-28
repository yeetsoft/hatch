import { useId, useRef, useState } from 'react';
import type { KeyboardEvent as ReactKeyboardEvent, MouseEvent as ReactMouseEvent } from 'react';
import { statusVars } from '../lib/color';
import { landingFocus } from '../lib/columns';
import { StatusSteps } from './StatusSteps';
import type { StatusPillSize } from './StatusPill';
import type { Status } from '../types';

/**
 * The status pill, and the band it opens onto: the way to move an issue from
 * the board's peek or from the issue page without closing the dialog and
 * dragging it, or scrolling to a form.
 *
 * The pill wears the same classes `StatusPill` draws, plus a caret and the
 * chrome that makes it a button - so at rest it is pixel for pixel the pill
 * that would otherwise be there. Pressed, a band unfolds under it holding
 * `StatusSteps`, so the two screens can never disagree about what is offered.
 * The peek draws it at `sm`, the issue page's status bar at `lg`.
 *
 * `open` is its only state. The caller mounts this with `key={issue.key}`, so
 * opening a different issue always starts folded rather than carrying the last
 * one's band open or its last refusal into view.
 *
 * A press folds the band, returns focus to the pill, and only then calls
 * `onMove` - so the repaint the caller triggers never fights a band still
 * reading its own now-stale `statusId`. Escape is handled on both the pill and
 * the band, stopping propagation before it reaches Modal's document listener -
 * the same pattern `Menu.tsx` uses to keep one Escape from doing two things at
 * once.
 */
export function StatusPicker({
  issueKey,
  status,
  statuses,
  busy = false,
  disabled = false,
  label: ariaLabel,
  size = 'sm',
  onMove,
  onRemand,
  blocked,
}: {
  issueKey: string;
  /** The column the card is sitting in. Null where the pill moves several
      cards at once and none of them is "here": it reads **Move ticked**. */
  status: Status | null;
  /** Every column, deferred ones included - `board.statuses`. */
  statuses: Status[];
  /** A move for this card is already out: the pill cannot be pressed again
      until the server has answered it. A page that reloads on completion has
      no such flag to pass. */
  busy?: boolean;
  /** The pill cannot be pressed, for a reason that is not a move out: nothing
      is ticked to move. */
  disabled?: boolean;
  /** The pill's accessible name, where the default - which names the column
      and the issue - does not fit. */
  label?: string;
  size?: StatusPillSize;
  onMove: (statusId: number) => void;
  /** Remand the issue to a dream in this deferred column. Forwarded to
      StatusSteps, which draws the press beside each deferred column. */
  onRemand?: (statusId: number) => void;
  /** Why a move into this column is refused, or null where it is allowed.
      Forwarded to StatusSteps untouched. */
  blocked?: (status: Status) => string | null;
}) {
  const [open, setOpen] = useState(false);
  const [landing, setLanding] = useState<number | null | undefined>(undefined);
  const bandId = useId();
  const buttonRef = useRef<HTMLButtonElement>(null);

  const fold = () => {
    setOpen(false);
    buttonRef.current?.focus();
  };

  const onEscape = (event: ReactKeyboardEvent) => {
    if (event.key !== 'Escape' || !open) return;
    // Stops the native event at the root before Modal's document listener
    // sees it, so Escape closes only this band and not the peek behind it.
    event.stopPropagation();
    fold();
  };

  const onTriggerClick = (event: ReactMouseEvent<HTMLButtonElement>) => {
    if (open) {
      fold();
      return;
    }
    // detail is 0 for a keyboard-initiated click (Enter, Space), which is the
    // one case that should land focus inside the band. A pointer click
    // gets focus on the pill from the line below.
    setLanding(event.detail === 0 ? landingFocus(statuses, status?.id ?? -1) : undefined);
    // Safari does not focus a button a pointer presses, so Escape would reach
    // neither the pill nor the band. Put focus on the pill ourselves.
    event.currentTarget.focus();
    setOpen(true);
  };

  const handleMove = (statusId: number) => {
    fold();
    onMove(statusId);
  };

  const handleRemand = (statusId: number) => {
    fold();
    onRemand?.(statusId);
  };

  const label = ariaLabel ?? (status ? `Status: ${status.name}. Move ${issueKey}` : `Move ${issueKey}`);

  return (
    <>
      <button
        ref={buttonRef}
        type="button"
        className={`hatch-status-pill hatch-status-pill-${size} hatch-status-pill-press`}
        style={status ? statusVars(status.color) : undefined}
        aria-expanded={open}
        aria-controls={bandId}
        aria-busy={busy}
        aria-label={label}
        title={label}
        disabled={busy || disabled}
        onClick={onTriggerClick}
        onKeyDown={onEscape}
      >
        {status ? status.name : 'Move ticked'}
        <svg className="hatch-status-pill-caret" viewBox="0 0 12 12" width="12" height="12" aria-hidden="true">
          <path d="M2.5 4.5 6 8l3.5-3.5" fill="none" stroke="currentColor" strokeWidth="1.5" strokeLinecap="round" strokeLinejoin="round" />
        </svg>
      </button>

      {open && (
        <div id={bandId} className="hatch-status-band" style={status ? statusVars(status.color) : undefined} onKeyDown={onEscape}>
          <span className="hatch-status-bar-label">Move to</span>
          <StatusSteps
            statuses={statuses}
            statusId={status?.id ?? -1}
            onMove={handleMove}
            onRemand={onRemand && handleRemand}
            issueKey={issueKey}
            focus={landing}
            blocked={blocked}
          />
        </div>
      )}
    </>
  );
}
