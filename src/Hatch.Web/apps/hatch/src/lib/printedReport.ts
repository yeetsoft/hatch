/* What the print view of the progress report draws from. A renderer with no
   signed-in person behind it hands this object to the page before the page's own
   script runs; opened in a browser, the page builds the same object from Report
   mode's reads. Nothing here touches React or the network.

   The renderer writes this shape from the server, so a field renamed here is
   renamed there too. */

import type { Covering, Reader } from './reportSettings';
import type { AmbitionReport, Status } from '../types';

/** One of the scope's projects, as the masthead and the notes name it. */
export interface PrintedProject {
  key: string;
  name: string;
  color: string | null;
  /** What the logo's `<img>` reads, or null for a project with none. An injected
      report carries a data URL, since the page may fetch nothing; the live read
      carries the logo's own address. */
  logo: string | null;
}

export interface PrintedReport {
  /** `GET /api/ambitions/report`'s answer, as it came. */
  report: AmbitionReport;
  /** `GET /api/statuses`'s answer: the columns say where each open epic stands. */
  statuses: Status[];
  /** The scope's projects in order: every project where no scope is chosen. */
  projects: PrintedProject[];
  isScoped: boolean;
  scopeKeys: string[];
  covering: Covering;
  /** The two instants the address named the period by, ISO 8601, where
      `covering` is `dates`; null or left off otherwise. */
  dates?: { from: string; to: string } | null;
  reader: Reader;
  /** The instant the report is written at, ISO 8601: Report mode's `now`. */
  written: string;
  /** The reader's offset from UTC in minutes, east positive. */
  offsetMinutes: number;
}

declare global {
  interface Window {
    __hatchReport?: PrintedReport;
  }
}

/** The report put on the window for this page, or null where there is none and
    the page reads its own. */
export function readInjected(): PrintedReport | null {
  if (typeof window === 'undefined') return null;

  const injected: unknown = window.__hatchReport;
  if (typeof injected !== 'object' || injected === null) return null;

  const { report } = injected as Partial<PrintedReport>;

  return typeof report === 'object' && report !== null ? (injected as PrintedReport) : null;
}
