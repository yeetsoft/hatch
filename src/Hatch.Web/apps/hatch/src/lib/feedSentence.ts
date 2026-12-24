import type { Project, ProjectFeedStanding, ProjectScreeningStanding } from '../types';

/** The one sentence a reader gets about a project's feed. */
export function feedSentence(project: Pick<Project, 'feedFloor'>): string {
  const floor = project.feedFloor ?? null;
  if (floor === null) return 'Does not keep a feed of ideas.';
  return `Keeps at least ${floor} ${floor === 1 ? 'idea' : 'ideas'} waiting.`;
}

/** The one sentence a reader gets about how many shaping tickets a project files a day. Absent reads as 5. */
export function shapingSentence(project: Pick<Project, 'shapingDailyLimit'>): string {
  const limit = project.shapingDailyLimit ?? 5;
  return `Files up to ${limit} shaping ${limit === 1 ? 'ticket' : 'tickets'} a day.`;
}

/**
 * Where a project's feed stands, in the verdict's own words - or null where the
 * feed is off, the read has not arrived, or it holds nothing for the project.
 */
export function feedStandingSentence(feeds: ProjectFeedStanding[] | null | undefined, projectId: number): string | null {
  const standing = feeds?.find((f) => f.projectId === projectId);
  if (!standing || standing.floor === null) return null;
  return standing.sentence;
}

/**
 * Where a project's screening stands, in the verdict's own words - or null where
 * the read has not arrived, holds nothing for the project, or nothing is unread.
 */
export function screeningStandingSentence(screenings: ProjectScreeningStanding[] | null | undefined, projectId: number): string | null {
  const standing = screenings?.find((s) => s.projectId === projectId);
  if (!standing || standing.unread === 0) return null;
  return standing.sentence;
}
