import type { Project } from '../types';

/** The one sentence a reader gets about a project's feed. */
export function feedSentence(project: Pick<Project, 'feedFloor'>): string {
  const floor = project.feedFloor ?? null;
  if (floor === null) return 'Does not keep a feed of ideas.';
  return `Keeps at least ${floor} ${floor === 1 ? 'epic' : 'epics'} waiting.`;
}
