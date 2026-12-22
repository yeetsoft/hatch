/* Download PDF on the Readiness page: the address the file is at for the choices made in the dialog, and the
   rules for ticking areas. Pure, so the dialog and its tests share them. */

import type { Reader } from './reportSettings';

/** Where the file is read from. */
export const READINESS_PDF_ROUTE = '/api/readiness.pdf';

/**
 * The address of the file: the project, the read's own `since` instant, the reader's offset so the days are theirs,
 * who it is written for, and one `leaveOut` for each area unticked.
 */
export function readinessPdfHref({
  projectId,
  since,
  offsetMinutes,
  written,
  leaveOut,
}: {
  projectId: number;
  since: string;
  offsetMinutes: number;
  written: Reader;
  leaveOut: readonly number[];
}): string {
  const params = new URLSearchParams();
  params.set('projectId', String(projectId));
  params.set('since', since);
  params.set('offsetMinutes', String(offsetMinutes));
  params.set('written', written);
  for (const id of leaveOut) params.append('leaveOut', String(id));

  return `${READINESS_PDF_ROUTE}?${params.toString()}`;
}
