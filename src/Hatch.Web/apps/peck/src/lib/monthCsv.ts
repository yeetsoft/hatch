/* Download CSV on the Time page: the press itself, copied from `pressReportPdf` with the file's own words. */

import type { FileResult } from '../keep/api';
import { pdfRefusal, saveFile } from './reportPdf';

/** The name a file is saved under where the server gives none. */
export const FALLBACK_CSV_NAME = 'work-sessions.csv';

/** Where a press of Download CSV stands: on its way, and the sentence a refusal gave. */
export type CsvPress = { preparing: boolean; refusal: string | null };

export const CSV_IDLE: CsvPress = { preparing: false, refusal: null };

/** What the page says where the press failed without the server saying why. */
export const CSV_UNREACHED = 'The file could not be downloaded.';

/** What the page says where there is no signal. */
export const CSV_NEEDS_SIGNAL = 'Download CSV needs signal.';

/** The sentence a `FileResult` that is not `ok` says, in words a person reads. */
export function csvRefusal(result: Exclude<FileResult, { kind: 'ok' }>): string {
  if (result.kind === 'no-signal') return CSV_NEEDS_SIGNAL;
  if (result.kind === 'refused') return pdfRefusal(result.sentence, CSV_UNREACHED);
  return CSV_UNREACHED;
}

/**
 * One press: Preparing while the file is fetched, then idle again, or idle with the refusal's
 * sentence where it was refused. A press clears the last refusal as it starts. `save` is given
 * only so a test can watch what would be saved, with no document of its own.
 */
export async function pressMonthCsv(
  download: () => Promise<FileResult>,
  set: (press: CsvPress) => void,
  save: (blob: Blob, fileName: string | null) => void = (blob, fileName) => saveFile(blob, fileName, FALLBACK_CSV_NAME),
): Promise<void> {
  set({ preparing: true, refusal: null });

  const result = await download().catch((): FileResult => ({ kind: 'failed' }));
  if (result.kind === 'ok') {
    save(result.blob, result.fileName);
    set(CSV_IDLE);
    return;
  }

  set({ preparing: false, refusal: csvRefusal(result) });
}
