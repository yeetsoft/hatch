import { useEffect, useRef, useState } from 'react';
import { getFlowNextPost } from '../api/client';
import type { FlowNextState, FlowFields } from './flowSchedule';
import { validTime } from './reportSchedule';

/** How long a field settles before the server is asked, so typing a time asks once. */
const SETTLE_MS = 300;

/**
 * The server's "Next post" for a flow schedule that is not saved, read afresh whenever a field changes
 * and from nowhere else. Only the newest read is kept: a slow answer to an older one must not overwrite
 * what a later read already found.
 */
export function useFlowNextPost(roomId: number, fields: FlowFields, zone: string): FlowNextState {
  const [state, setState] = useState<FlowNextState>({ kind: 'loading' });
  const latest = useRef(0);
  const { everyHours, from } = fields;

  useEffect(() => {
    const mine = ++latest.current;
    if (!validTime(from)) {
      setState({ kind: 'invalid' });
      return;
    }

    setState({ kind: 'loading' });
    const timer = window.setTimeout(() => {
      getFlowNextPost(roomId, { everyHours, startsAt: from, timeZone: zone })
        .then((next) => {
          if (mine === latest.current) setState({ kind: 'ready', next });
        })
        .catch(() => {
          if (mine === latest.current) setState({ kind: 'failed' });
        });
    }, SETTLE_MS);

    return () => window.clearTimeout(timer);
  }, [roomId, everyHours, from, zone]);

  return state;
}
