import { useEffect, useState } from 'react';
import { canAddDialog } from './newIssueSlots';

const rootRem = () => parseFloat(getComputedStyle(document.documentElement).fontSize) || 16;

/** Whether `canAddDialog` holds for `open` dialogs on this screen now, re-answered as the window resizes. */
export function useCanAddDialog(open: number): boolean {
  const [fits, setFits] = useState(() => typeof window !== 'undefined' && canAddDialog(open, window.innerWidth, rootRem()));

  useEffect(() => {
    const measure = () => setFits(canAddDialog(open, window.innerWidth, rootRem()));
    measure();
    window.addEventListener('resize', measure);
    return () => window.removeEventListener('resize', measure);
  }, [open]);

  return fits;
}
