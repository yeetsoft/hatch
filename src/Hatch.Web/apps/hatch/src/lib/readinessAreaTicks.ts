/* The rules for ticking areas, shared by the Download PDF dialog and the readiness schedule's editor. Pure, so the
   components and their tests share them. */

import type { ReadinessProject } from '../types';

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
