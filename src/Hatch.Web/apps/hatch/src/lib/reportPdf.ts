/* Download PDF on the progress report: the address the file is at for what is on screen,
   and the press that fetches it. The two are apart from the toolbar so a copied address and a
   pressed link are the same file. */

import { HttpError, refusalSentence } from './errors';
import { handledRefusal } from '@hatch/ui/signIn';
import type { Reader } from './reportSettings';

/** Where the file is read from. */
export const REPORT_PDF_ROUTE = '/api/ambitions/report.pdf';

/** The name a file is saved under where the server gives none. */
export const FALLBACK_PDF_NAME = 'progress.pdf';

/**
 * The address of the file for the scope, the period and the words on screen: `projectId` once for
 * each project in the scope (none where the tab is not narrowed, as the report's own read), `from`
 * as the period names it, `to` only where the period ended, the reader's offset so the days are
 * theirs, and `written` as the switch has it.
 */
export function reportPdfHref({
  ids,
  from,
  to,
  offsetMinutes,
  reader,
}: {
  ids: number[] | undefined;
  from: string;
  to: string | null;
  offsetMinutes: number;
  reader: Reader;
}): string {
  const params = new URLSearchParams();
  for (const id of ids ?? []) params.append('projectId', String(id));
  params.set('from', from);
  if (to !== null) params.set('to', to);
  params.set('offsetMinutes', String(offsetMinutes));
  params.set('written', reader);

  return `${REPORT_PDF_ROUTE}?${params.toString()}`;
}

/** The file name a `Content-Disposition` header gives: `filename*=UTF-8''…` first, then
    `filename="…"`, else the fallback. */
export function dispositionName(header: string | null): string {
  if (!header) return FALLBACK_PDF_NAME;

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

  return name ? name : FALLBACK_PDF_NAME;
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

/** Whether a press is the plain one a script should answer: a left click with no modifier, so a
    new tab, a window or a save-as is left to the browser and the address stays the file. */
export function isPlainPress(event: {
  button: number;
  metaKey: boolean;
  ctrlKey: boolean;
  shiftKey: boolean;
  altKey: boolean;
}): boolean {
  return event.button === 0 && !event.metaKey && !event.ctrlKey && !event.shiftKey && !event.altKey;
}

/**
 * Fetches the file at `href` and hands it to the browser to save under the name the server gave.
 * A refusal throws an `HttpError` carrying the server's own sentence, so the page can say it in
 * words rather than hand the browser a file that is not a PDF.
 */
export async function downloadReportPdf(href: string): Promise<void> {
  const res = await fetch(href);
  if (await handledRefusal(res)) {
    // Navigating away to sign in; this press is abandoned with the document.
    return await new Promise<void>(() => {});
  }
  if (!res.ok) {
    const text = await res.text();
    throw new HttpError(
      pdfRefusal(text, `The report could not be downloaded: ${res.status} ${res.statusText}`.trim()),
      res.status,
    );
  }

  const blob = await res.blob();
  const url = URL.createObjectURL(blob);
  const link = document.createElement('a');
  link.href = url;
  link.download = dispositionName(res.headers.get('Content-Disposition'));
  link.style.display = 'none';
  document.body.appendChild(link);
  link.click();
  link.remove();
  /* The click has been handed to the browser; the address is let go once it has had the file. */
  setTimeout(() => URL.revokeObjectURL(url), 60_000);
}

/** Where a press of Download PDF stands: on its way, and the sentence a refusal gave. */
export interface PdfPress {
  preparing: boolean;
  refusal: string | null;
}

export const PDF_IDLE: PdfPress = { preparing: false, refusal: null };

/** What the page says where the press failed without the server saying why: it never answered. */
export const PDF_UNREACHED = 'The report could not be downloaded.';

/**
 * One press: Preparing while the file is fetched, then idle again, or idle with the server's
 * sentence where it refused. A press clears the last refusal as it starts.
 */
export async function pressReportPdf(
  href: string,
  set: (press: PdfPress) => void,
  download: (href: string) => Promise<void> = downloadReportPdf,
): Promise<void> {
  set({ preparing: true, refusal: null });
  try {
    await download(href);
    set(PDF_IDLE);
  } catch (error) {
    set({ preparing: false, refusal: error instanceof HttpError ? error.message : PDF_UNREACHED });
  }
}
