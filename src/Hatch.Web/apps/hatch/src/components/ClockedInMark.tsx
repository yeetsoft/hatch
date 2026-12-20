import { useEffect, useState } from 'react';
import { Menu } from '@hatch/ui';
import { NOTE_PATH, clockedInWords } from '../lib/clockedIn';
import { useClockedIn } from '../lib/useClockedIn';

/** The clock is redrawn this often. Drawing it asks Hatch for nothing. */
const TICK_MS = 30_000;

const TITLE = 'Write a note on your work session';

/** The words the mark carries, `Clocked in 2h 5m`, moving from the start the answer gave. Null where nothing is
    drawn. */
function useClockedInWords(): string | null {
  const startedAt = useClockedIn();
  const [now, setNow] = useState(() => Date.now());

  useEffect(() => {
    if (startedAt === null) return;
    const redraw = () => setNow(Date.now());
    const timer = setInterval(redraw, TICK_MS);
    // A hidden window's timer is slowed or stopped, so the clock catches up the moment it is seen again.
    document.addEventListener('visibilitychange', redraw);
    return () => {
      clearInterval(timer);
      document.removeEventListener('visibilitychange', redraw);
    };
  }, [startedAt]);

  return startedAt === null ? null : `Clocked in ${clockedInWords(startedAt, now)}`;
}

/**
 * The mark in the board's top bar, beside the Peck mark (PeckEntry): that you are clocked in, and for how long. A plain
 * anchor to Peck's note form, as the Peck link is one to Peck - a new page in the same window, never a router
 * link. Its name is its visible text, and it is no live region, so it does not speak each minute.
 */
export function ClockedInMark() {
  const words = useClockedInWords();
  if (words === null) return null;

  return (
    <a href={NOTE_PATH} className="hatch-menu__trigger hatch-menu__trigger--accent hatch-clocked-in" title={TITLE}>
      {words}
    </a>
  );
}

/** The same mark as a row of the phone's menu, drawn after the Peck row. */
export function ClockedInRow() {
  const words = useClockedInWords();
  if (words === null) return null;

  return (
    <Menu.Item href={NOTE_PATH} title={TITLE}>
      {words}
    </Menu.Item>
  );
}
