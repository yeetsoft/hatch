import type { CardFilter } from './filter';
import type { IssueCard, Project, Status } from '../types';

/** The pieces of a host that say what the New issue dialog may offer. */
interface Hosted {
  cards: IssueCard[];
  statuses: Status[];
  filters: { filter: Pick<CardFilter, 'project'>; projects: Project[] };
}

/** What the tab's scope gives the dialog where no page hosts it. */
interface Scoped {
  projects: Project[];
  keys: string[];
}

/** What the dialog's own read of the board fills, off the board. */
interface Read {
  candidates: IssueCard[];
  statuses: Status[];
}

export interface FilingSource {
  projects: Project[];
  candidates: IssueCard[];
  statuses: Status[];
  defaultProjectKey: string;
}

/**
 * What the one New issue dialog is fed.
 *
 * The host's win: the board holds every issue and every column already, offers
 * the projects its filter picks from, and its filter's project is the one a
 * person is looking at. Otherwise the tab's scope - its projects, its first
 * project - and the provider's own read of the board for parents and columns.
 */
export function filingSource(host: Hosted | null, read: Read, scope: Scoped): FilingSource {
  if (host) {
    return {
      projects: host.filters.projects,
      candidates: host.cards,
      statuses: host.statuses,
      defaultProjectKey: host.filters.filter.project,
    };
  }
  return {
    projects: scope.projects,
    candidates: read.candidates,
    statuses: read.statuses,
    defaultProjectKey: scope.keys[0] ?? '',
  };
}
