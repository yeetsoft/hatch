/* What the print view of a list's client report draws from. The renderer with no signed-in person
   behind it hands this object to the window before the page's own script runs. Nothing here touches
   React or the network.

   The renderer writes this shape from the server, so a field renamed here is renamed there too
   (Services/Printing/PrintedClientReport.cs). */

import type { ListReport } from '../keep/report';

/** The period a report covers, as `lib/reportPeriod.ts#Period` names it. */
export interface PrintedPeriod {
  kind: 'week' | 'month' | 'range';
  first: string;
  last: string;
}

export interface PrintedClientReport {
  /** The list's name, as the masthead draws it. */
  listName: string;
  /** `GET /lists/{key}/report?written=client`'s answer, with none of what the print never draws. */
  report: ListReport;
  period: PrintedPeriod;
  /** The instant the report is read at, ISO 8601: the page's own `now`. */
  readAt: string;
  /** The reader's own name, so "Also done" groups the same as the page does; null for a key. */
  ownerName: string | null;
  /** Whether the person chose to include the hours. */
  hours: boolean;
}

declare global {
  interface Window {
    __peckReport?: PrintedClientReport;
  }
}

/** The report put on the window for this page, or null where there is none. */
export function readInjected(): PrintedClientReport | null {
  if (typeof window === 'undefined') return null;

  const injected: unknown = window.__peckReport;
  if (typeof injected !== 'object' || injected === null) return null;

  const { report } = injected as Partial<PrintedClientReport>;

  return typeof report === 'object' && report !== null ? (injected as PrintedClientReport) : null;
}
