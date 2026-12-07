import type { ReactNode } from 'react';
import type { ListReport } from '../keep/report';
import { leftOutWords } from '../lib/clientReport';
import { timeWords } from '../lib/timeWords';

/**
 * "Send it": this is what the person sends. `children` is where the buttons that send it stand (copy, print), so they
 * sit with the tick that decides what they send.
 */
export function SendPanel({
  leftOut,
  offered,
  seconds,
  hoursOn,
  onHours,
  children,
}: {
  leftOut: ListReport['leftOut'];
  /** Whether the client's read holds any time, so the tick is offered. */
  offered: boolean;
  /** The time the client's read holds, shown beside the tick. */
  seconds: number;
  hoursOn: boolean;
  onHours: (on: boolean) => void;
  children?: ReactNode;
}) {
  return (
    <aside className="peck-client-panel" aria-labelledby="peck-client-send">
      <h2 className="peck-report-heading" id="peck-client-send">
        Send it
      </h2>
      <p className="peck-client-panel-note">This is what you send. Clients never see Peck.</p>
      <p className="peck-client-panel-note">{leftOutWords(leftOut, hoursOn && offered)}</p>
      {offered && (
        <label className="peck-client-hours">
          <input type="checkbox" checked={hoursOn} onChange={(event) => onHours(event.target.checked)} />
          <span>Include hours</span>{' '}
          <span className="peck-client-hours-value">{timeWords(seconds)}</span>
        </label>
      )}
      {children}
    </aside>
  );
}
