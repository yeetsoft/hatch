import { useEffect } from 'react';
import { applyChoice, useTheme } from '@hatch/ui';

/** Paper is light, whatever theme this browser has chosen. Nothing is stored, and
    the choice goes back on the document when the page is left. */
export function useLightPage() {
  const { choice, resolved, palette } = useTheme();

  /* A passive effect, so it runs after the provider's own layout effect has
     written the choice, and again each time that one does. */
  useEffect(() => {
    document.documentElement.setAttribute('data-theme', 'light');

    return () => applyChoice(choice);
  }, [choice, resolved, palette]);
}
