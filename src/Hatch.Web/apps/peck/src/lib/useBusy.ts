import { useEffect } from 'react';
import { holdBusy } from './busy';

/** Busy for `reason` while `active`: let go when it stops being so, and on unmount. */
export function useBusy(active: boolean, reason: string): void {
  useEffect(() => {
    if (!active) return;
    return holdBusy(reason);
  }, [active, reason]);
}

/**
 * A field with typed text not yet saved is busy: its `draft` is not what was
 * `saved`. Saving it, or clearing it back to what was saved, lets go.
 */
export function useBusyDraft(draft: string, saved: string): void {
  useBusy(draft !== saved, 'draft');
}
