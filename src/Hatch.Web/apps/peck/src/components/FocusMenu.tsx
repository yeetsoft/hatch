import { useRef, useState, type ReactNode } from 'react';
import { LOOKS, LOOK_NAMES, type Look } from '../lib/focusLook';
import { useFocusBack } from '../lib/useFocusBack';
import { Sheet } from './Sheet';

/**
 * What the sheet holds: the three looks as radios, the one worn checked, and
 * whatever the caller has to add under them. Pure, so it can be read without
 * opening the sheet. Picking a look applies it at once and leaves the sheet
 * open, so the person sees the change behind it.
 */
export function FocusMenuChoices({ look, onPick, children }: { look: Look; onPick: (look: Look) => void; children?: ReactNode }) {
  return (
    <>
      <fieldset className="peck-focus-looks">
        <legend className="peck-label">Look</legend>
        {LOOKS.map((name) => (
          <label key={name} className="peck-focus-look">
            <input type="radio" name="peck-focus-look" value={name} checked={look === name} onChange={() => onPick(name)} />
            <span>{LOOK_NAMES[name]}</span>
          </label>
        ))}
      </fieldset>
      {children}
    </>
  );
}

/**
 * Focus's menu: three dots at the top right of its bar, labelled Focus menu,
 * that open a sheet to pick the look. `children` are drawn under the look, which
 * is where a later setting goes. Focus goes back to the button when the sheet
 * shuts, however it shuts.
 */
export function FocusMenu({ look, onPick, children }: { look: Look; onPick: (look: Look) => void; children?: ReactNode }) {
  const [open, setOpen] = useState(false);
  const button = useRef<HTMLButtonElement>(null);
  useFocusBack(open, button);

  return (
    <>
      <button ref={button} type="button" className="peck-focus-more" aria-label="Focus menu" aria-haspopup="dialog" aria-expanded={open} onClick={() => setOpen(true)}>
        <svg width="20" height="20" viewBox="0 0 20 20" aria-hidden="true" focusable="false">
          <circle cx="4" cy="10" r="1.75" fill="currentColor" />
          <circle cx="10" cy="10" r="1.75" fill="currentColor" />
          <circle cx="16" cy="10" r="1.75" fill="currentColor" />
        </svg>
      </button>
      {open && (
        <Sheet title="Focus" onClose={() => setOpen(false)}>
          <FocusMenuChoices look={look} onPick={onPick}>
            {children}
          </FocusMenuChoices>
        </Sheet>
      )}
    </>
  );
}
