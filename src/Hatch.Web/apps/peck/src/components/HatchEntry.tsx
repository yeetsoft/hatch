// The subpath, never the `@hatch/ui` barrel: that one brings the board's
// component styles with it.
import { HatchMark } from '@hatch/ui/hatchMarkIcon';
import { useStanding } from '../lib/useStanding';

/** The way back to the board, drawn right after the Peck mark in the masthead:
    a plain anchor that loads the board's home in the same window, never a
    router link and never lit as current. The board does not work with no
    signal, so while the strip says there is none the mark waits: no address,
    so a press does nothing and a screen reader does not offer to follow it. It
    is the same element and the same box, so nothing moves when signal comes
    and goes. */
export function HatchEntry() {
  const waiting = useStanding().kind === 'no-signal';
  if (waiting) {
    return (
      <a role="img" className="peck-hatch-entry" aria-label="Hatch needs a connection" title="Hatch needs a connection">
        <HatchMark size={28} />
      </a>
    );
  }
  return (
    <a href="/" className="peck-hatch-entry" aria-label="Hatch" title="Hatch">
      <HatchMark size={28} />
    </a>
  );
}
