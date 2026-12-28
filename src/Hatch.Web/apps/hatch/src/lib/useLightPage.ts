import { useEffect, useLayoutEffect } from 'react';
import { applyChoice, useTheme } from '@hatch/ui';
import { holdLookOff } from '@hatch/ui/holiday';

/** Paper is light, whatever theme this browser has chosen, and wears no holiday look.
    Nothing is stored, and both go back on the document when the page is left. */
export function useLightPage() {
  const { choice, resolved, palette } = useTheme();

  useLayoutEffect(() => holdLookOff(), []);

  /* A passive effect, so it runs after the provider's own layout effect has
     written the choice, and again each time that one does. */
  useEffect(() => {
    document.documentElement.setAttribute('data-theme', 'light');

    return () => applyChoice(choice);
  }, [choice, resolved, palette]);
}
