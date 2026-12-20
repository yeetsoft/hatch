// The subpath, never the `@hatch/ui` barrel: that one brings the board's
// component styles with it.
import { HatchMark } from '@hatch/ui/hatchMarkIcon';

/** The way back to the board, drawn right after the Peck mark in the masthead:
    a plain anchor that loads the board's home in the same window, never a
    router link and never lit as current. */
export function HatchEntry({ size = 28 }: { size?: number }) {
  return (
    <a href="/" className="peck-hatch-entry" aria-label="Hatch" title="Hatch">
      <HatchMark size={size} />
    </a>
  );
}
