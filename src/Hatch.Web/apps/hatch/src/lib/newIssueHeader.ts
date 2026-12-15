import type { IssueType, Project } from '../types';

/** The hint on the footer's key preview: the number is a guess until the server hands it out. */
export const PROBABLE_KEY_HINT = 'The probable next key. Another filing may take the number first.';

type Named = Pick<Project, 'key' | 'name'>;

/** The dialog's title: the type and the project in words, "New epic in AER Aerie". With no project to file
    into it is the plain "New issue". */
export function newIssueTitle(type: IssueType, project: Named | null | undefined): string {
  if (!project) return 'New issue';
  return `New ${type} in ${project.key} ${project.name}`;
}

/** The key the next filing will probably take - the project's key and the number after the last one handed out. */
export function probableKey(project: Pick<Project, 'key' | 'lastIssueNumber'> | null | undefined): string | null {
  if (!project) return null;
  return `${project.key}-${project.lastIssueNumber + 1}`;
}
