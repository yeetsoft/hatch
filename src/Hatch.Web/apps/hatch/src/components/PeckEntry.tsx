import { PeckMark } from '@hatch/ui/peckMarkIcon';
import { PECK_ROW } from '../lib/nav';
import { usePeck } from '../lib/usePeck';
import { ClockedInMark } from './ClockedInMark';

/** The Peck mark's height. Measured in the driver, the Hatch egg's ink is 25.5px
    tall in its 28px box; Peck's is 20.8 of 24 units, so 29px gives 25.1px, and
    the two eggs share a top and a bottom to within half a pixel. */
const MARK_SIZE = 29;

/**
 * What the board's bar says about Peck, drawn right after the logo: the Peck
 * mark - an egg in Peck's orange, ticked in Peck's ink - and, while a session is clocked in, the
 * clocked-in mark beside it. Nothing at all while Peck is off.
 *
 * Peck is another app, so the mark is a plain anchor that loads a new page, in
 * the same window: never a NavLink (the board's router would claim it), never
 * lit as current, and no target or rel. It is named and titled by Peck's name,
 * since the egg has no word.
 */
export function PeckEntry() {
  const peck = usePeck();
  if (!peck) return null;
  return (
    <>
      <a
        href={PECK_ROW.to}
        className="hatch-menu__trigger hatch-menu__trigger--accent hatch-peck-mark"
        aria-label={PECK_ROW.label}
        title={PECK_ROW.label}
      >
        <PeckMark size={MARK_SIZE} paint="bar" />
      </a>
      <ClockedInMark />
    </>
  );
}
