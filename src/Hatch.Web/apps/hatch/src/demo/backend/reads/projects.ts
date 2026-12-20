/* The project, its playbooks and the files a repository holds for them. */

import type { ChangelogFilesDto, DependencyFilesDto, KnownFailure, PlaybookFilesDto, ProjectReportNote } from '../../../types';
import { get, json, notFound, type Route } from '../router';

export const routes: Route[] = [
  get('/api/projects', ({ state }) => json([state.project])),
  get('/api/projects/:id/report-note', ({ state, params }) => {
    if (params.id !== String(state.project.id)) return notFound(`There is no project ${params.id}.`);
    const note: ProjectReportNote = { note: null, writtenBy: null, writtenAt: null };
    return json(note);
  }),
  get('/api/projects/:id/capabilities', ({ state, params, query }) => {
    if (params.id !== String(state.project.id)) return notFound(`There is no project ${params.id}.`);
    // Every demo capability is driven by an ambition, so none is loose.
    return json(query.get('loose') === 'true' ? [] : Object.values(state.capabilities).flat());
  }),
  get('/api/projects/:id/known-failures', ({ state, params, query }) => {
    if (params.id !== String(state.project.id)) return notFound(`There is no project ${params.id}.`);
    const filter = query.get('retired') ?? 'false';
    const rows: KnownFailure[] = state.knownFailures
      .filter((f) => filter === 'all' || (filter === 'true') === (f.retiredAt !== null))
      .sort((a, b) => Date.parse(b.confirmedAt) - Date.parse(a.confirmedAt));
    return json(rows);
  }),
  get('/api/playbooks', ({ state }) => json(state.playbooks)),
  get('/api/playbook-proposals', () => json([])),
  get('/api/local-models', () => json([])),
  get('/api/playbook-files', () => {
    const files: PlaybookFilesDto = { path: '', files: [] };
    return json(files);
  }),
  get('/api/dependency-files', () => {
    const files: DependencyFilesDto = { path: '', files: [] };
    return json(files);
  }),
  get('/api/projects/feeds', () => json([])),
  get('/api/projects/screenings', () => json([])),
  get('/api/changelog-files', () => {
    const files: ChangelogFilesDto = { path: '', elected: [], files: [], electedRemotes: null };
    return json(files);
  }),
];
