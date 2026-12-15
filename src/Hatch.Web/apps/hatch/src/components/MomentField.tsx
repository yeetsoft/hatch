import { Field } from '@hatch/ui';
import { fromInputs, momentTitle, parseMoment, toInputs } from '../lib/schedule';

/**
 * Edits one of an issue's two dates: a native date picker, and beside it an
 * optional time.
 *
 * Two inputs rather than one `datetime-local` because that control cannot
 * express "a date, no time" - it wants both halves or neither, and "due on the
 * 12th" with no hour attached is the ordinary case here. Clearing the date
 * clears the field; clearing only the time leaves the date behind.
 *
 * Under the inputs the chosen day is read back in words - the native controls
 * draw it in whatever cramped form the browser likes, and a person setting a
 * date wants to see "Tuesday, 15 December 2026" before they trust it.
 */
export function MomentField({
  label,
  hint,
  value,
  onChange,
}: {
  label: string;
  hint?: string;
  value: string | null;
  /** The wire form, or `''` for the clear - see fromInputs. */
  onChange: (next: string) => void;
}) {
  const inputs = toInputs(value);
  const moment = parseMoment(value);

  return (
    // A div, not the default label: the field holds two controls, each with a
    // caption of its own, and one <label> around both is not a label for either.
    <Field label={label} hint={hint} as="div">
      <div className="hatch-moment-inputs" role="group" aria-label={label}>
        <label className="hatch-moment-part hatch-moment-part--date">
          <span className="hatch-moment-sub">Date</span>
          <input
            type="date"
            value={inputs.date}
            onChange={(e) => onChange(fromInputs({ ...inputs, date: e.target.value }))}
          />
        </label>
        <label className="hatch-moment-part hatch-moment-part--time">
          <span className="hatch-moment-sub">Time (optional)</span>
          <input
            type="time"
            value={inputs.time}
            // Offering a time on a field with no date would write a value that
            // fromInputs discards, which reads as the control ignoring a keystroke.
            disabled={!inputs.date}
            onChange={(e) => onChange(fromInputs({ ...inputs, time: e.target.value }))}
          />
        </label>
      </div>
      {moment && (
        <p className="hatch-moment-readback" aria-live="polite">
          {momentTitle(moment)}
        </p>
      )}
    </Field>
  );
}
