import type { ReactNode } from 'react';
import type { Choice } from '../lib/choice';
import { Sheet } from './Sheet';

/** The choices, each its own button at least a thumb tall; the one that holds now is marked for a screen reader as well as by sight. Pure. */
export function ChoiceList({ choices, onChoose }: { choices: readonly Choice[]; onChoose: (id: string) => void }) {
  return (
    <ul className="peck-choices">
      {choices.map((choice) => (
        <li key={choice.id}>
          <button
            type="button"
            className="peck-choice"
            aria-current={choice.current ? 'true' : undefined}
            onClick={() => onChoose(choice.id)}
          >
            <span className="peck-choice-label">{choice.label}</span>
            {choice.current && <span className="peck-choice-now"> · now</span>}
          </button>
        </li>
      ))}
    </ul>
  );
}

export interface FieldSheetProps {
  title: string;
  choices: readonly Choice[];
  /** Asked for by a tap on a choice; the caller saves it and stops rendering the sheet. */
  onChoose: (id: string) => void;
  onClose: () => void;
  /** What goes under the choices: a box to type another one. */
  children?: ReactNode;
}

/** A sheet that lists what a field can be, for the field to be changed with one tap. */
export function FieldSheet({ title, choices, onChoose, onClose, children }: FieldSheetProps) {
  return (
    <Sheet title={title} onClose={onClose}>
      <ChoiceList choices={choices} onChoose={onChoose} />
      {children}
    </Sheet>
  );
}
