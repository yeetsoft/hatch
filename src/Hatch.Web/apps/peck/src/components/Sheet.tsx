import { useEffect, useId, useRef, type ReactNode } from 'react';
import { useBusy } from '../lib/useBusy';
import { focusablesIn, wrapTab } from '../lib/wrapTab';

export interface SheetProps {
  title: string;
  /** Asked for by the close button, Escape and a tap outside; the caller stops rendering the sheet. */
  onClose: () => void;
  children: ReactNode;
}

/**
 * A sheet that rises over the screen to say more. A native `<dialog>`, so the
 * page behind is inert, focus stays inside (Tab wraps at both ends) and Escape closes it. An open sheet
 * counts as in use, so a new version of Peck waits (HA-3054).
 */
export function Sheet({ title, onClose, children }: SheetProps) {
  const dialogRef = useRef<HTMLDialogElement>(null);
  const closing = useRef(onClose);
  const titleId = useId();

  useBusy(true, 'sheet');

  useEffect(() => {
    closing.current = onClose;
  });

  useEffect(() => {
    const dialog = dialogRef.current;
    if (!dialog) return;
    const closed = () => closing.current();
    dialog.addEventListener('close', closed);
    if (!dialog.open) dialog.showModal();
    return () => {
      // Taken down by the caller: that is not the person closing it.
      dialog.removeEventListener('close', closed);
      if (dialog.open) dialog.close();
    };
  }, []);

  return (
    <dialog
      ref={dialogRef}
      className="peck-sheet"
      aria-labelledby={titleId}
      // The page behind is inert, but the last control still hands the focus to the browser: wrap it.
      onKeyDown={(event) => {
        if (event.key !== 'Tab' || event.defaultPrevented) return;
        const dialog = event.currentTarget;
        const to = wrapTab(focusablesIn(dialog), document.activeElement, event.shiftKey);
        if (to) {
          event.preventDefault();
          (to as HTMLElement).focus();
        }
      }}
      // The padding is on what is inside, so a tap on the dialog itself is a tap on the backdrop.
      onClick={(event) => {
        if (event.target === event.currentTarget) onClose();
      }}
    >
      <div className="peck-sheet-body">
        <div className="peck-sheet-head">
          <h2 id={titleId}>{title}</h2>
          <button type="button" className="peck-sheet-close" onClick={onClose}>
            Close
          </button>
        </div>
        {children}
      </div>
    </dialog>
  );
}
