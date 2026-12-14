/* Download PDF on the list's report: the file's name and a refusal's sentence, copied from the
   hatch app's `lib/reportPdf.ts` since Peck cannot import it, and the press itself. */

import type { FileResult } from '../keep/api';

/** The name a file is saved under where the server gives none. */
export const FALLBACK_PDF_NAME = 'report.pdf';

/** The file name a `Content-Disposition` header gives: `filename*=UTF-8''…` first, then
    `filename="…"`, else the fallback. */
export function dispositionName(header: string | null, fallback: string = FALLBACK_PDF_NAME): string {
  if (!header) return fallback;

  const star = /filename\*\s*=\s*(?:UTF-8|utf-8)''([^;]+)/i.exec(header);
  if (star) {
    try {
      return decodeURIComponent(star[1].trim());
    } catch {
      /* A name that does not decode falls through to the plain one. */
    }
  }

  const plain = /filename\s*=\s*"((?:[^"\\]|\\.)*)"/i.exec(header) ?? /filename\s*=\s*([^;]+)/i.exec(header);
  const name = plain?.[1].replace(/\\(.)/g, '$1').trim();

  return name ? name : fallback;
}

/** `refusalSentence` of the hatch app's `lib/errors.ts`, which Peck cannot import. */
function refusalSentence(text: string, fallback: string): string {
  const body = text.trim();
  if (body === '' || body.length > 300) return fallback;

  try {
    const parsed: unknown = JSON.parse(body);
    if (typeof parsed === 'string') return parsed !== '' && !parsed.startsWith('<') ? parsed : fallback;
    if (typeof parsed === 'object' && parsed !== null && 'error' in parsed && typeof (parsed as { error: unknown }).error === 'string')
      return (parsed as { error: string }).error;
    return fallback;
  } catch {
    return fallback;
  }
}

/**
 * The sentence a refusal of the file says: a plain-text body of 300 characters or fewer that does
 * not start `<` (the printer's own 503), a JSON string or an `{ error }` as `refusalSentence`
 * unwraps it, else `fallback`. A page of HTML is never a sentence.
 */
export function pdfRefusal(text: string, fallback: string): string {
  const body = text.trim();
  if (body === '' || body.length > 300 || body.startsWith('<')) return fallback;

  try {
    JSON.parse(body);
  } catch {
    return body;
  }

  return refusalSentence(body, fallback);
}

/** Where a press of Download PDF stands: on its way, and the sentence a refusal gave. */
export type PdfPress = { preparing: boolean; refusal: string | null };

export const PDF_IDLE: PdfPress = { preparing: false, refusal: null };

/** What the page says where the press failed without the server saying why: it never answered. */
export const PDF_UNREACHED = 'The report could not be downloaded.';

/** The sentence a `FileResult` that is not `ok` says, in words a person reads. */
export function fileRefusal(result: Exclude<FileResult, { kind: 'ok' }>): string {
  if (result.kind === 'no-signal') return 'Download PDF needs signal.';
  if (result.kind === 'refused') return pdfRefusal(result.sentence, PDF_UNREACHED);
  return PDF_UNREACHED;
}

/** Saves the file the browser's own way: an invisible link, clicked once and then let go. */
export function saveFile(blob: Blob, fileName: string | null, fallback: string = FALLBACK_PDF_NAME): void {
  const url = URL.createObjectURL(blob);
  const link = document.createElement('a');
  link.href = url;
  link.download = dispositionName(fileName, fallback);
  link.style.display = 'none';
  document.body.appendChild(link);
  link.click();
  link.remove();
  /* The click has been handed to the browser; the address is let go once it has had the file. */
  setTimeout(() => URL.revokeObjectURL(url), 60_000);
}

/**
 * One press: Preparing while the file is fetched, then idle again, or idle with the refusal's
 * sentence where it was refused. A press clears the last refusal as it starts. `save` is given
 * only so a test can watch what would be saved, with no document of its own.
 */
export async function pressReportPdf(
  download: () => Promise<FileResult>,
  set: (press: PdfPress) => void,
  save: (blob: Blob, fileName: string | null) => void = saveFile,
): Promise<void> {
  set({ preparing: true, refusal: null });

  const result = await download();
  if (result.kind === 'ok') {
    save(result.blob, result.fileName);
    set(PDF_IDLE);
    return;
  }

  set({ preparing: false, refusal: fileRefusal(result) });
}
