/* What the print view of Readiness draws from. A renderer with no signed-in
   person behind it hands this object to the page before the page's own script
   runs; opened in a browser, the page builds the same object from the readiness
   read. Nothing here touches React or the network.

   The renderer writes this shape from the server, so a field renamed here is
   renamed there too. */

import type { PrintedProject } from './printedReport';
import type { ReadinessRead } from '../types';

/** Who the file is written for: the client's holds no key, person or sha. */
export type ReadinessWritten = 'client' | 'team';

export interface PrintedReadiness {
  /** `GET /api/readiness`'s answer for one project, with the areas left out already gone. */
  read: ReadinessRead;
  /** The project the file is of: key, name, colour and logo. */
  project: PrintedProject;
  written: ReadinessWritten;
  /** The reader's offset from UTC in minutes, east positive. */
  offsetMinutes: number;
}

declare global {
  interface Window {
    __hatchReadiness?: PrintedReadiness;
  }
}

/** The readiness put on the window for this page, or null where there is none and the page reads its own. */
export function readInjected(): PrintedReadiness | null {
  if (typeof window === 'undefined') return null;

  const injected: unknown = window.__hatchReadiness;
  if (typeof injected !== 'object' || injected === null) return null;

  const { read } = injected as Partial<PrintedReadiness>;

  return typeof read === 'object' && read !== null && Array.isArray(read.projects) ? (injected as PrintedReadiness) : null;
}
