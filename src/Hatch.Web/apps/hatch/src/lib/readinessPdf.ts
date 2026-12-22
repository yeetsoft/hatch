/* Download PDF on the Readiness page: the address the file is at for the choices made in the dialog, and the
   rules for ticking areas. Pure, so the dialog and its tests share them. */

import type { ReadinessProject } from '../types';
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

/** Every area of the project, ticked: how each opening of the dialog, and each change of project, starts. */
export const allTicked = (project: ReadinessProject): Set<number> => new Set(project.areas.map((area) => area.id));

/** `ticked` without the area and every area under it. The set it is given is not changed. */
export function untick(project: ReadinessProject, ticked: ReadonlySet<number>, id: number): Set<number> {
  const next = new Set(ticked);
  next.delete(id);
  for (const area of project.areas) if (area.parentId === id) next.delete(area.id);

  return next;
}

/** `ticked` with the area, and the area it is under: one cannot be held without the one above it. The set it is given
    is not changed. */
export function tick(project: ReadinessProject, ticked: ReadonlySet<number>, id: number): Set<number> {
  const next = new Set(ticked);
  next.add(id);
  const parentId = project.areas.find((area) => area.id === id)?.parentId ?? null;
  if (parentId !== null) next.add(parentId);

  return next;
}

/** The ids of the areas not ticked, in the page's order: one `leaveOut` each. */
export const leaveOutOf = (project: ReadinessProject, ticked: ReadonlySet<number>): number[] =>
  project.areas.filter((area) => !ticked.has(area.id)).map((area) => area.id);

/** Whether there is a file to make: Download is off while no area is ticked. */
export const canDownload = (ticked: ReadonlySet<number>): boolean => ticked.size > 0;
