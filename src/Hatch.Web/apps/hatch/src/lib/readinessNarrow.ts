/* Leaving areas out of a read. One pure function, so the page narrows in the
   browser by the very rule the server narrows by. */

import type { ReadinessRead } from '../types';

/** The read without the areas in `leaveOut` and every area under one of them. A project's areas are flat, each
    top-level area followed by those under it and linked by `parentId`. Ids that match nothing leave nothing out.
    The read it is given is not changed. */
export function narrowRead(read: ReadinessRead, leaveOut: readonly number[]): ReadinessRead {
  if (leaveOut.length === 0) return read;

  const out = new Set(leaveOut);

  return {
    ...read,
    projects: read.projects.map((project) => ({
      ...project,
      areas: project.areas.filter((area) => !out.has(area.id) && (area.parentId === null || !out.has(area.parentId))),
    })),
  };
}
