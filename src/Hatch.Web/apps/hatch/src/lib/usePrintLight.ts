import { useEffect } from 'react';
import { applyChoice, useTheme } from '@hatch/ui';

/**
 * Calls `onChange` with whether `win` is printing right now, each time it
 * changes. Driver emulation (Playwright's `emulateMedia`) only ever fires the
 * `matchMedia('print')` query's `change` event; a real print in a browser only
 * ever fires `beforeprint`/`afterprint`. Both are watched so either one works.
 * Returns the unsubscribe.
 */
export function watchPrint(win: Window, onChange: (printing: boolean) => void): () => void {
  const query = win.matchMedia('print');
  const onQueryChange = (event: MediaQueryListEvent) => onChange(event.matches);
  const onBeforePrint = () => onChange(true);
  const onAfterPrint = () => onChange(false);

  query.addEventListener('change', onQueryChange);
  win.addEventListener('beforeprint', onBeforePrint);
  win.addEventListener('afterprint', onAfterPrint);

  return () => {
    query.removeEventListener('change', onQueryChange);
    win.removeEventListener('beforeprint', onBeforePrint);
    win.removeEventListener('afterprint', onAfterPrint);
  };
}

/**
 * Paper is light, whatever theme this screen is on: printing sets
 * `data-theme` to `light` directly, and leaving print puts the operator's own
 * choice back. Compare `useLightPage`, `AmbitionsPrintPage.tsx`, which has no
 * "leaving" to handle since that page is printed and nothing else.
 */
export function usePrintLight(): void {
  const { choice } = useTheme();

  useEffect(() => {
    const unwatch = watchPrint(window, (printing) => {
      if (printing) document.documentElement.setAttribute('data-theme', 'light');
      else applyChoice(choice);
    });

    return () => {
      unwatch();
      applyChoice(choice);
    };
  }, [choice]);
}
