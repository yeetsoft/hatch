// The subpath, never the `@hatch/ui` barrel: that one brings the board's
// component styles with it.
import { PECK_MARK_EGG, PECK_MARK_VIEWBOX } from "@hatch/ui/peckMark";
import { PeckMark } from "@hatch/ui/peckMarkIcon";

/** The egg with nothing ticked on it yet: the row's own bullet, inside the checkbox. */
export function EmptyEgg({ size = 14.4 }: { size?: number }) {
  return (
    <svg
      className="peck-row-egg"
      viewBox={PECK_MARK_VIEWBOX}
      width={(size * 20) / 24}
      height={size}
      aria-hidden="true"
      focusable="false"
    >
      <path
        d={PECK_MARK_EGG}
        fill="none"
        stroke="currentColor"
        strokeWidth={1.6}
      />
    </svg>
  );
}

/**
 * A todo's egg as a checkbox: empty to tick it off, the filled egg of Peck's
 * own mark where it is done. The button is the tap area, never smaller than
 * 44px square; the egg sits in its middle. Done is said by the checkbox and by
 * the struck-through title beside it, never by colour alone.
 *
 * `large` is the todo's own page, where the egg is 32px tall. `disabled` is a
 * todo that is dropped: its one way back is Reopen, so the egg says so rather
 * than offer a tick, and `label` replaces what a screen reader says.
 */
export function Tick({
  title,
  done,
  onToggle,
  large = false,
  disabled = false,
  label,
}: {
  title: string;
  done: boolean;
  onToggle?: () => void;
  large?: boolean;
  disabled?: boolean;
  label?: string;
}) {
  const size = large ? 32 : 14.4;
  return (
    <button
      type="button"
      role="checkbox"
      aria-checked={done}
      aria-label={label ?? `Done: ${title}`}
      className={large ? "peck-tick peck-tick--large" : "peck-tick"}
      disabled={disabled}
      onClick={onToggle}
    >
      {done ? (
        <PeckMark className="peck-row-egg peck-row-egg--done" size={size} />
      ) : (
        <EmptyEgg size={large ? 32 : 14.4} />
      )}
    </button>
  );
}
