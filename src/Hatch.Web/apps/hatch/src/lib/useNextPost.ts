import { useEffect, useRef, useState } from 'react';
import { getReportNextPost } from '../api/client';
import { validTime, type NextPostState, type RowFields } from './reportSchedule';

/** How long a field settles before the server is asked, so typing a time asks once. */
const SETTLE_MS = 300;

/**
 * The server's "Next post" for a schedule that is not saved, read afresh whenever a field changes and
 * from nowhere else. Only the newest read is kept: a slow answer to an older one must not overwrite
 * what a later read already found.
 */
export function useNextPost(roomId: number, fields: RowFields, zone: string): NextPostState {
  const [state, setState] = useState<NextPostState>({ kind: 'loading' });
  const latest = useRef(0);
  const { every, weekday, at } = fields;

  useEffect(() => {
    const mine = ++latest.current;
    if (!validTime(at)) {
      setState({ kind: 'invalid' });
      return;
    }

    setState({ kind: 'loading' });
    const timer = window.setTimeout(() => {
      getReportNextPost(roomId, { every, weekday, at, timeZone: zone })
        .then((next) => {
          if (mine === latest.current) setState({ kind: 'ready', next });
        })
        .catch(() => {
          if (mine === latest.current) setState({ kind: 'failed' });
        });
    }, SETTLE_MS);

    return () => window.clearTimeout(timer);
  }, [roomId, every, weekday, at, zone]);

  return state;
}
