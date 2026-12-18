import { describe, expect, it, vi } from 'vitest';
import { bugRequest, canApproveBug, defaultBugFields, fileBug, loadBugChoices } from './trunkBuildBug';
import type { BugFields } from './trunkBuildBug';
import type { AssigneeDirectory, Issue, Project, Status } from '../types';

const status = (id: number, sortOrder: number, opts: Partial<Status> = {}): Status => ({
  id,
  name: `status-${id}`,
  sortOrder,
  isTerminal: false,
  isDeferred: false,
  isWip: false,
  expressSkips: false,
  parentPulls: false,
  agentFiles: false,
  isImplementation: false,
  isProtected: false,
  mergesPullRequest: false,
  runnerTags: [],
  color: '#6b7280',
  ...opts,
});

const TODO = status(1, 0);
const DOING = status(2, 1, { isImplementation: true });
const REVIEW = status(3, 2);
const DONE = status(4, 3, { isTerminal: true });
const BOARD = [TODO, DOING, REVIEW, DONE];

const ISSUE: Issue = {
  key: 'AER-1',
  projectId: 1,
  projectKey: 'AER',
  type: 'bug',
  title: 'A bug',
  description: '',
  specification: '',
  statusId: 1,
  rank: 0,
  parentKey: null,
  childKeys: [],
  dependsOnKeys: [],
  dependentKeys: [],
  readyAt: null,
  dueAt: null,
  pullRequestUrl: null,
  onePr: false,
  onePrOwn: null,
  onePrFrom: null,
  onePrEnforced: false,
  releaseNote: null,
  modelOverride: null,
  effortOverride: null,
  planningModel: null,
  planningEffort: null,
  planningPickBy: null,
  codingModel: null,
  codingEffort: null,
  codingPickBy: null,
  assignee: null,
  createdBy: 'Britta Perry',
  createdAt: '2026-09-09T12:00:00Z',
  updatedAt: '2026-09-09T12:00:00Z',
  claim: null,
  expedited: false,
  priority: 'normal',
  priorityOwn: 'normal',
  priorityFrom: null,
  preApproval: 'none',
  preApprovalOwn: 'none',
  preApprovalFrom: null,
  localModel: 'none',
  localModelOwn: 'none',
  localModelFrom: null,
  humanWork: 'agent',
  humanWorkOwn: 'inherit',
  humanWorkFrom: null,
  runnerTags: [],
  runnerTagsOwn: [],
  runnerTagsFrom: [],
  dangerousOwn: null,
  dangerous: null,
  dangerousFrom: null,
  omittedRunnersOwn: [],
  omittedRunners: [],
  express: false,
  stalledAt: null,
  stalledWhy: null,
  held: false,
  stallResumeSeconds: 0,
  mergeChecks: [],
  buildChecks: [],
  wipLimit: null,
  descriptionWrittenBy: null,
  specificationWrittenBy: null,
  descriptionWrittenByKind: null,
  specificationWrittenByKind: null,
};

describe('defaultBugFields', () => {
  it('opens express, expedited, and sent back to the column that feeds implementation', () => {
    expect(defaultBugFields(BOARD)).toEqual({ preApproval: 'express', priority: 'expedited', statusId: TODO.id });
  });

  it('has no column yet before the fetch resolves', () => {
    expect(defaultBugFields(null)).toEqual({ preApproval: 'express', priority: 'expedited', statusId: null });
  });
});

describe('bugRequest', () => {
  it('sends exactly what a changed field shows', () => {
    const base: BugFields = { preApproval: 'express', priority: 'expedited', statusId: TODO.id };

    expect(bugRequest({ ...base, preApproval: 'none' })).toEqual({ preApproval: 'none', priority: 'expedited', statusId: TODO.id });
    expect(bugRequest({ ...base, preApproval: 'preapproved' })).toEqual({
      preApproval: 'preapproved',
      priority: 'expedited',
      statusId: TODO.id,
    });
    expect(bugRequest({ ...base, priority: 'normal' })).toEqual({ preApproval: 'express', priority: 'normal', statusId: TODO.id });
    expect(bugRequest({ ...base, statusId: 7 })).toEqual({ preApproval: 'express', priority: 'expedited', statusId: 7 });
  });

  it('no longer sends the older express boolean', () => {
    const base: BugFields = { preApproval: 'express', priority: 'expedited', statusId: TODO.id };

    expect(bugRequest(base)).not.toHaveProperty('express');
  });
});

describe('fileBug', () => {
  const fields: BugFields = { preApproval: 'express', priority: 'expedited', statusId: TODO.id };

  it('resolves ok with the filed issue on success', async () => {
    const post = vi.fn(async () => ISSUE);

    const result = await fileBug(9, fields, post);

    expect(post).toHaveBeenCalledWith(9, bugRequest(fields));
    expect(result).toEqual({ ok: true, issue: ISSUE });
  });

  it('resolves, rather than rejects, with the server refusal', async () => {
    const post = vi.fn(async () => {
      throw new Error('no project bound to this repository');
    });

    const result = await fileBug(9, fields, post);

    expect(result).toEqual({ ok: false, error: 'no project bound to this repository' });
  });
});

describe('canApproveBug', () => {
  const project = (key: string, canApprove: boolean) => ({ key, canApprove }) as Project;
  const projects = [project('HA', true), project('PYC', false)];

  it('is true only for a bound project the person may approve in', () => {
    expect(canApproveBug(projects, 'HA')).toBe(true);
    expect(canApproveBug(projects, 'PYC')).toBe(false);
  });

  it('is false while the projects are unread, or when the trunk binds none', () => {
    expect(canApproveBug(null, 'HA')).toBe(false);
    expect(canApproveBug(projects, null)).toBe(false);
    expect(canApproveBug(projects, 'ELSEWHERE')).toBe(false);
  });
});

describe('loadBugChoices', () => {
  const DIRECTORY: AssigneeDirectory = { me: null, assignees: [] };
  const PROJECTS = [{ key: 'HA', canApprove: true }] as Project[];

  it('resolves ok with the columns, the directory and the projects', async () => {
    const result = await loadBugChoices(async () => BOARD, async () => DIRECTORY, async () => PROJECTS);

    expect(result).toEqual({ ok: true, statuses: BOARD, directory: DIRECTORY, projects: PROJECTS });
  });

  it('still resolves ok, with no directory, when only the directory read fails', async () => {
    const result = await loadBugChoices(
      async () => BOARD,
      async () => {
        throw new Error('GET /api/assignees failed: 500 Internal Server Error');
      },
      async () => PROJECTS,
    );

    expect(result).toEqual({ ok: true, statuses: BOARD, directory: null, projects: PROJECTS });
  });

  it('still resolves ok, with no projects, when only the projects read fails', async () => {
    const result = await loadBugChoices(
      async () => BOARD,
      async () => DIRECTORY,
      async () => {
        throw new Error('GET /api/hatch/projects failed: 500 Internal Server Error');
      },
    );

    expect(result).toEqual({ ok: true, statuses: BOARD, directory: DIRECTORY, projects: null });
  });

  it('resolves, rather than rejects, with the sentence when the columns cannot be read', async () => {
    const result = await loadBugChoices(
      async () => {
        throw new Error('GET /api/statuses failed: 503 Service Unavailable');
      },
      async () => DIRECTORY,
      async () => PROJECTS,
    );

    expect(result).toEqual({ ok: false, error: 'GET /api/statuses failed: 503 Service Unavailable' });
  });
});
