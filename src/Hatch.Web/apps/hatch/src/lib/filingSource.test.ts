/// <reference types="node" />
import { readdirSync, readFileSync } from 'node:fs';
import { describe, expect, it } from 'vitest';
import type { IssueCard, Project, Status } from '../types';
import { DEFAULT_FILTER } from './filter';
import { filingSource } from './filingSource';

const card = (key: string) => ({ key }) as IssueCard;
const status = (id: number) => ({ id }) as Status;
const project = (key: string) => ({ key }) as Project;

const read = { candidates: [card('HA-9')], statuses: [status(9)] };
const scope = { projects: [project('HA'), project('MR')], keys: ['MR', 'HA'] };

describe('filingSource', () => {
  it("is the board's cards, columns, projects and filter project when a page hosts", () => {
    const host = {
      cards: [card('HA-1'), card('HA-2')],
      statuses: [status(1), status(2)],
      filters: { filter: { ...DEFAULT_FILTER, project: 'HA' }, projects: [project('HA')] },
    };

    expect(filingSource(host, read, scope)).toEqual({
      projects: host.filters.projects,
      candidates: host.cards,
      statuses: host.statuses,
      defaultProjectKey: 'HA',
    });
  });

  it("is the tab's scope and the provider's own read with no host", () => {
    expect(filingSource(null, read, scope)).toEqual({
      projects: scope.projects,
      candidates: read.candidates,
      statuses: read.statuses,
      defaultProjectKey: 'MR',
    });
  });

  it('has no default project for a tab with no scope and no host', () => {
    expect(filingSource(null, read, { projects: [], keys: [] }).defaultProjectKey).toBe('');
  });

  it('has no default project for a board whose filter names none', () => {
    const host = {
      cards: [],
      statuses: [],
      filters: { filter: { ...DEFAULT_FILTER, project: '' }, projects: [project('HA')] },
    };

    expect(filingSource(host, read, scope).defaultProjectKey).toBe('');
  });
});

/* The dialog keeps what was typed in its own state, and that state lives as long as
   the dialog is mounted. Mounted once, above the pages, it survives a change of
   page; mounted again in a page, the draft goes with the page. */
describe('where the New issue dialog is mounted', () => {
  const root = new URL('../', import.meta.url);
  const sourcesOf = (dir: URL): string[] =>
    readdirSync(dir, { withFileTypes: true }).flatMap((entry) => {
      const next = new URL(entry.name + (entry.isDirectory() ? '/' : ''), dir);
      if (entry.isDirectory()) return sourcesOf(next);
      return /\.tsx?$/.test(entry.name) && !/\.test\.tsx?$/.test(entry.name) ? [next.pathname] : [];
    });

  it('is the console provider alone', () => {
    const mounts = sourcesOf(root)
      .map((path) => ({
        path: path.slice(root.pathname.length),
        text: readFileSync(new URL('file://' + path), 'utf8').replace(/\/\*[\s\S]*?\*\/|^\s*\/\/.*$/gm, ''),
      }))
      .filter((file) => /<NewIssueDialog\b/.test(file.text))
      .map((file) => file.path);

    expect(mounts).toEqual(['components/ConsoleProvider.tsx']);
  });
});

describe('a board holding parked tickets back', () => {
  const host = {
    cards: [card('HA-1')],
    statuses: [status(1)],
    filters: { filter: { project: '' }, projects: [project('HA')] },
  };

  it('offers the read ones as parents too, each once', () => {
    const fed = filingSource({ ...host, missingParked: true }, { ...read, candidates: [card('HA-1'), card('HA-2')] }, scope);
    expect(fed.candidates.map((c) => c.key)).toEqual(['HA-1', 'HA-2']);
    expect(fed.candidates[0]).toBe(host.cards[0]);
  });

  it('offers the board alone where it holds them all', () => {
    expect(filingSource(host, read, scope).candidates).toBe(host.cards);
  });
});
