// The subpath, never the `@hatch/ui` barrel: that one brings the board's
// component styles with it.
import { HatchMark } from '@hatch/ui/hatchMarkIcon';
import { useStanding } from '../lib/useStanding';
import { useStandalone } from '../lib/useStandalone';

/** The anchor itself. In a browser tab it loads the board's home in the same
    window. In an installed Peck it opens the board in the browser, in a new
    window, and its name says so: Peck's window is scoped to `/peck/`, and a
    same-window link out of that scope would lose the window Peck was in. Never
    a router link and never lit as current. */
export function HatchLink({ standalone, size = 28 }: { standalone: boolean; size?: number }) {
  if (standalone) {
    return (
      <a
        href="/"
        className="peck-hatch-entry"
        target="_blank"
        rel="noopener noreferrer"
        aria-label="Hatch, opens in the browser"
        title="Hatch, opens in the browser"
      >
        <HatchMark size={size} />
      </a>
    );
  }
  return (
    <a href="/" className="peck-hatch-entry" aria-label="Hatch" title="Hatch">
      <HatchMark size={size} />
    </a>
  );
}

/** The way back to the board, drawn right after the Peck mark in the masthead.
    The size matches the Peck mark beside it: 28 by default, 20 on the smaller
    mastheads. The board does not work with no signal, so while the strip says
    there is none the mark waits: no address, so a press does nothing and a
    screen reader does not offer to follow it. It is the same element and the
    same box, so nothing moves when signal comes and goes. */
export function HatchEntry({ size = 28 }: { size?: number }) {
  const standalone = useStandalone();
  const waiting = useStanding().kind === 'no-signal';
  if (waiting) {
    return (
      <a role="img" className="peck-hatch-entry" aria-label="Hatch needs a connection" title="Hatch needs a connection">
        <HatchMark size={size} />
      </a>
    );
  }
  return <HatchLink standalone={standalone} size={size} />;
}
