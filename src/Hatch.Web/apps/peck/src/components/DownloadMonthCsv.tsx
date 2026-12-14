import { useRef, useState } from 'react';
import { keep } from '../keep';
import type { TimeSession } from '../keep/timeMonth';
import { CSV_IDLE, CSV_NEEDS_SIGNAL, pressMonthCsv, type CsvPress } from '../lib/monthCsv';
import { useSignal } from '../lib/useSignal';

/**
 * "Download CSV", on the Time page: the month on screen as a file, one row per ended session. `month`
 * and `offsetMinutes` are the very ones the list was read with, so the count here and the file agree.
 * Saves the file under the name the server gave it, and shows a refusal's sentence in words. Disabled,
 * and says "Preparing…", while the file is on its way, so a second press does nothing. A month with no
 * session draws nothing: its card already offers other buttons.
 */
export function DownloadMonthCsv({ month, offsetMinutes, sessions }: { month: string; offsetMinutes: number; sessions: readonly TimeSession[] }) {
  const online = useSignal();
  const [press, setPress] = useState<CsvPress>(CSV_IDLE);
  const busy = useRef(false);

  if (sessions.length === 0) return null;

  const ended = sessions.filter((session) => session.endedAt !== null).length;
  const running = ended < sessions.length;

  async function onClick() {
    if (busy.current) return;
    busy.current = true;
    try {
      await pressMonthCsv(() => keep.downloadMonthCsv(month, offsetMinutes), setPress);
    } finally {
      busy.current = false;
    }
  }

  return (
    <div className="peck-month-csv">
      <button type="button" className="peck-button peck-button--quiet peck-month-csv-button" disabled={!online || press.preparing || ended === 0} onClick={() => void onClick()}>
        {press.preparing ? 'Preparing…' : 'Download CSV'}
      </button>
      <p className="peck-month-csv-sentence">
        {ended} {ended === 1 ? 'session' : 'sessions'} in the file.
        {running && <> Your running session is left out until you clock out.</>}
      </p>
      {!online && (
        <p className="peck-month-csv-sentence" role="alert">
          {CSV_NEEDS_SIGNAL}
        </p>
      )}
      {online && press.refusal !== null && (
        <p className="peck-month-csv-sentence" role="alert">
          {press.refusal}
        </p>
      )}
    </div>
  );
}
