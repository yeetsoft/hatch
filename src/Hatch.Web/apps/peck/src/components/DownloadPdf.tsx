import { useRef, useState } from 'react';
import { keep } from '../keep';
import { PDF_IDLE, pressReportPdf, type PdfPress } from '../lib/reportPdf';
import { queryOf, type Period } from '../lib/reportPeriod';

/**
 * "Download PDF", in the Send it panel: fetches the client's version for the period on screen, with
 * hours only where "Include hours" is ticked and offered. Saves the file under the name the server
 * gave it, and shows a refusal's sentence in words. Disabled, and says "Preparing…", while the file
 * is on its way, so a second press does nothing.
 */
export function DownloadPdf({
  listKey,
  period,
  hoursOn,
  offered,
}: {
  listKey: string;
  period: Period;
  hoursOn: boolean;
  offered: boolean;
}) {
  const [press, setPress] = useState<PdfPress>(PDF_IDLE);
  const busy = useRef(false);

  async function onClick() {
    if (busy.current) return;
    busy.current = true;
    await pressReportPdf(() => keep.downloadReportPdf(listKey, queryOf(period), period.kind, hoursOn && offered), setPress);
    busy.current = false;
  }

  return (
    <>
      <button type="button" className="peck-button peck-client-pdf" disabled={press.preparing} onClick={() => void onClick()}>
        {press.preparing ? 'Preparing…' : 'Download PDF'}
      </button>
      {press.refusal && (
        <p role="alert" className="peck-client-pdf-refusal">
          {press.refusal}
        </p>
      )}
    </>
  );
}
