import type { ReactNode } from 'react';
import './SegmentedControl.css';

export interface SegmentedOption<T extends string> {
  value: T;
  label: ReactNode;
}

export interface SegmentedControlProps<T extends string> {
  /** The group's name, read by a screen reader before the parts. */
  label: string;
  options: readonly SegmentedOption<T>[];
  /** The part in force, drawn and announced as pressed. */
  value: T;
  /** Called on a press of any part, the one in force included: what a press
      that changes nothing should do is the caller's to say. */
  onSelect: (value: T) => void;
  className?: string;
}

/**
 * A row of two or more parts where one is in force: a mode, or a wording.
 *
 * Buttons with `aria-pressed` in a named group, and not radio inputs as the
 * theme switch is: a press here acts at once - it can change the address - so
 * moving along the row with the arrow keys must not choose each part passed.
 */
export function SegmentedControl<T extends string>({
  label,
  options,
  value,
  onSelect,
  className,
}: SegmentedControlProps<T>) {
  const classes = ['hatch-segmented'];
  if (className) classes.push(className);

  return (
    <div className={classes.join(' ')} role="group" aria-label={label}>
      {options.map((option) => (
        <button
          key={option.value}
          type="button"
          className="hatch-segmented__part"
          aria-pressed={option.value === value}
          onClick={() => onSelect(option.value)}
        >
          {option.label}
        </button>
      ))}
    </div>
  );
}
