import { useEffect, useId, useRef, type ReactNode } from 'react';
import { useBusy } from '../lib/useBusy';
import { focusablesIn, wrapTab } from '../lib/wrapTab';

export interface SheetProps {
  title: string;
  /** Asked for by the close button, Escape and a tap outside; the caller stops rendering the sheet. Never asked for where `required` is set. */
  onClose: () => void;
  children: ReactNode;
  /** No Close button, and Escape or a tap outside does nothing: only the caller taking it down, by an answer, ends it. */
  required?: boolean;
}

/**
 * A sheet that rises over the screen to say more. A native `<dialog>`, so the
 * page behind is inert, focus stays inside (Tab wraps at both ends) and Escape closes it. An open sheet
 * counts as in use, so a new version of Peck waits (HA-3054). `required` makes it modal in full: there is
 * no way out but an answer.
 */
export function Sheet({ title, onClose, children, required = false }: SheetProps) {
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
    // The native cancel event is what Escape fires before closing; stopping it here leaves the dialog open.
    const cancelled = (event: Event) => {
      if (required) event.preventDefault();
    };
    dialog.addEventListener('close', closed);
    dialog.addEventListener('cancel', cancelled);
    if (!dialog.open) dialog.showModal();
    return () => {
      // Taken down by the caller: that is not the person closing it.
      dialog.removeEventListener('close', closed);
      dialog.removeEventListener('cancel', cancelled);
      if (dialog.open) dialog.close();
    };
  }, [required]);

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
        if (!required && event.target === event.currentTarget) onClose();
      }}
    >
      <div className="peck-sheet-body">
        <div className="peck-sheet-head">
          <h2 id={titleId}>{title}</h2>
          {!required && (
            <button type="button" className="peck-sheet-close" onClick={onClose}>
              Close
            </button>
          )}
        </div>
        {children}
      </div>
    </dialog>
  );
}
