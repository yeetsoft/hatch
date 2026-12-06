import { useRef, useState, type ReactNode } from 'react';
import { useFocusBack } from '../lib/useFocusBack';
import type { Choice } from '../lib/choice';
import { FieldSheet } from './FieldSheet';

export interface ChosenFieldProps {
  /** What the control says it is to a screen reader, up to the value: "Asked by". */
  name: string;
  /** What the field holds now, in words, for the button and the label. */
  value: string;
  /** What the button shows; the value itself where left out. */
  children?: ReactNode;
  sheetTitle: string;
  choices: readonly Choice[];
  /** A choice was tapped; the sheet shuts after it. */
  onChoose: (id: string) => void;
  /** What goes under the choices, given a way to shut the sheet. */
  under?: (close: () => void) => ReactNode;
}

/**
 * A field changed by choosing one of a few things: a button that says what it
 * holds, and a sheet of the choices. The focus comes back to the button when the
 * sheet shuts, whichever way it did.
 */
export function ChosenField({ name, value, children, sheetTitle, choices, onChoose, under }: ChosenFieldProps) {
  const [open, setOpen] = useState(false);
  const opener = useRef<HTMLButtonElement>(null);
  useFocusBack(open, opener);

  return (
    <>
      <button ref={opener} type="button" className="peck-field-button" aria-haspopup="dialog" aria-label={`${name}: ${value}. Change`} onClick={() => setOpen(true)}>
        {children ?? value}
      </button>
      {open && (
        <FieldSheet
          title={sheetTitle}
          choices={choices}
          onChoose={(id) => {
            onChoose(id);
            setOpen(false);
          }}
          onClose={() => setOpen(false)}
        >
          {under?.(() => setOpen(false))}
        </FieldSheet>
      )}
    </>
  );
}
