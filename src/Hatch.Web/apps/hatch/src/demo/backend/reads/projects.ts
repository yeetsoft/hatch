/* The project, its playbooks and the files a repository holds for them. */

import type { ChangelogFilesDto, DependencyFilesDto, PlaybookFilesDto, ProjectReportNote } from '../../../types';
import { get, json, notFound, type Route } from '../router';

export const routes: Route[] = [
  get('/api/projects', ({ state }) => json([state.project])),
  get('/api/projects/:id/report-note', ({ state, params }) => {
    if (params.id !== String(state.project.id)) return notFound(`There is no project ${params.id}.`);
    const note: ProjectReportNote = { note: null, writtenBy: null, writtenAt: null };
    return json(note);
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
  get('/api/changelog-files', () => {
    const files: ChangelogFilesDto = { path: '', elected: [], files: [], electedRemotes: null };
    return json(files);
  }),
];
