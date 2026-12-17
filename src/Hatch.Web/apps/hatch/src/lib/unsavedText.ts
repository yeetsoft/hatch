/* Which boxes on the page hold text the person has typed and not saved. The
   page reloads itself once after a deploy (deployReload.ts) and must not take
   that text with it, so each box says here that it is holding some. */

import { useEffect, useId } from 'react';

const holders = new Set<string>();

/** True while any box on the page holds text that is not saved. */
export const holdsUnsavedText = (): boolean => holders.size > 0;

/** `held` is true dirtiness - the box differs from what is saved - never the
    box merely being open, so a clean edit box does not block the reload. */
export function useHoldsUnsavedText(held: boolean): void {
  const id = useId();
  useEffect(() => {
    if (!held) return undefined;
    holders.add(id);
    return () => {
      holders.delete(id);
    };
  }, [held, id]);
}
