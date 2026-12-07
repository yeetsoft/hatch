import { useEffect, useState, useSyncExternalStore } from 'react';
import { keep } from '../keep';
import type { Meeting } from '../keep/meeting';

/**
 * The meeting running on this phone, read fresh each time `keep` moves, here
 * or in another window. `ready` is true once the phone has been asked, so a
 * screen never draws a list for the moment before it knows a meeting runs. A
 * phone that cannot be read has no meeting to show: that is `ready` with none.
 */
export type MeetingState = { ready: false } | { ready: true; meeting: Meeting | undefined };

export function useMeeting(): MeetingState {
  const version = useSyncExternalStore(keep.subscribe, keep.version, keep.version);
  const [state, setState] = useState<MeetingState>({ ready: false });

  useEffect(() => {
    let live = true;
    void keep.meeting().then(
      (meeting) => {
        if (live) setState({ ready: true, meeting });
      },
      () => {
        if (live) setState({ ready: true, meeting: undefined });
      },
    );
    return () => {
      live = false;
    };
  }, [version]);

  return state;
}
