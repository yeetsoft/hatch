import { describe, expect, it, vi } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import { MemoryRouter } from 'react-router-dom';
import { ProjectLadderView } from './ProjectLadderPage';
import { draftOf, rangeWords } from '../lib/ladderScreen';
import type { ProjectLadderState } from '../lib/useProjectLadder';
import type { LadderLevel, LadderProposal, Project, ProjectLadder } from '../types';

// The clicks and the requests are checked in the browser driver: the app has no jsdom or testing-library. This file
// proves what each state draws.

const project = (over: Partial<Project> = {}): Project => ({ id: 4, key: 'AER', name: 'Aerospace', kind: 'board', canAdminister: true, ...over }) as Project;

const none: ProjectLadder = { version: 0, stages: {}, levels: {}, yaml: '', updatedAt: null, updatedBy: null };
const full: ProjectLadder = {
  version: 3,
  stages: { beta: 'Public' },
  levels: {
    1: { name: 'Idea', meaning: 'A need is noticed.' },
    3: { name: 'Shipped', files: 'epic', design: true, preApproved: true, capabilities: [{ name: 'Login', statement: 'Sign in' }] },
  },
  yaml: 'levels:\n  1:\n    name: Idea\n',
  updatedAt: '2026-03-04T10:00:00Z',
  updatedBy: 'Ada',
};

const proposal = (over: Partial<LadderProposal> = {}): LadderProposal => ({
  id: 1,
  projectId: 4,
  reason: 'Level 3 never says what shipped means',
  issueKey: 'AER-9',
  issueTitle: null,
  author: 'Quill',
  state: 'pending',
  createdAt: '2026-03-05T10:00:00Z',
  basedOnVersion: 3,
  outOfDate: false,
  proposed: { stages: {}, levels: { 3: { name: 'Featured', brief: 'b' } } },
  proposedYaml: 'levels:\n  3:\n    name: Featured\n',
  before: { stages: {}, levels: { 3: { name: 'Shipped' } } },
  ...over,
});

function state(over: Partial<ProjectLadderState> = {}): ProjectLadderState {
  const ladder = over.ladder === undefined ? none : over.ladder;
  return {
    ladder,
    loadError: null,
    draftFor: (level) => draftOf(ladder?.levels[String(level)] as LadderLevel | undefined),
    touched: () => false,
    setDraft: vi.fn(),
    stageNames: { concept: '', prototype: '', beta: ladder?.stages.beta ?? '', live: '' },
    stageTouched: () => false,
    setStageName: vi.fn(),
    faults: { byLevel: {}, byStage: {}, other: [] },
    stale: false,
    saving: null,
    proposals: [],
    refusals: {},
    deciding: null,
    reload: vi.fn(),
    saveLevel: vi.fn(),
    saveStage: vi.fn(),
    clear: vi.fn(),
    approve: vi.fn(),
    reject: vi.fn(),
    ...over,
  };
}

const render = (s: ProjectLadderState, p: Project = project()) =>
  renderToStaticMarkup(
    <MemoryRouter>
      <ProjectLadderView project={p} state={s} />
    </MemoryRouter>,
  );

describe('rangeWords', () => {
  it('names the levels a stage covers', () => {
    expect(rangeWords(1, 3)).toBe('Levels 1 to 3');
    expect(rangeWords(4, 5)).toBe('Levels 4 and 5');
    expect(rangeWords(6, 6)).toBe('Level 6');
  });
});

describe('ProjectLadderView', () => {
  it('draws an owner nine cards, level 1 first, each with its name, meaning, what it files and its capabilities', () => {
    const html = render(state({ ladder: full }));
    expect(html.match(/class="hatch-ladder-level"/g)).toHaveLength(9);
    expect(html.indexOf('data-level="1"')).toBeLessThan(html.indexOf('data-level="2"'));
    expect(html).toContain('Idea');
    expect(html).toContain('A need is noticed.');
    expect(html).toContain('Files an epic, with design, pre-approved.');
    expect(html).toContain('1 standard capability.');
    // A level the ladder is silent about shows the house name, muted.
    expect(html).toContain('<span class="text-muted">Works in the lab</span>');
    expect(html).toContain('Version 3, last changed by Ada');
    expect(html).toContain('href="/docs/readiness#editing-a-ladder"');
    expect(html).toContain('Clear the ladder');
    expect(html).not.toContain('Only an owner may change the ladder.');
  });

  it('offers the four stage names by range and none of the numbers to edit', () => {
    const html = render(state({ ladder: full }));
    expect(html).toContain('Levels 1 to 3, concept');
    expect(html).toContain('Levels 4 and 5, prototype');
    expect(html).toContain('Level 6, beta');
    expect(html).toContain('Levels 7 to 9, live');
    expect(html).toContain('placeholder="Concept"');
    expect(html).toContain('value="Public"');
    expect(html.match(/Save the \w+ stage name/g)).toHaveLength(4);
    expect(html).not.toContain('type="number"');
  });

  it('says there is no ladder, offers no clear, and says a first save writes the first ladder', () => {
    const html = render(state({ ladder: none }));
    expect(html).toContain('This project has no ladder. It reads the house scale.');
    expect(html).toContain("writes this project&#x27;s first ladder");
    expect(html).not.toContain('Clear the ladder');
    expect(html).toContain('Nothing is waiting.');
  });

  it('shows a non-owner the ladder with no button and no input', () => {
    const html = render(state({ ladder: full, proposals: [proposal()] }), project({ canAdminister: false }));
    expect(html).toContain('Only an owner may change the ladder.');
    expect(html).not.toContain('<button type="button" class="hatch-btn');
    expect(html).not.toContain('Clear the ladder');
    expect(html).not.toContain('<input');
    expect(html).not.toContain('Approve');
    expect(html).not.toContain('Reject');
    expect(html).toContain('Quill');
  });

  it('opens a card holding a refusal and draws it under that card, and the rest at the top', () => {
    const html = render(
      state({
        ladder: full,
        faults: { byLevel: { 3: ["level 3's name is more than 40 characters"] }, byStage: { beta: ['the stage beta is more than 40 characters'] }, other: ['"10" is not a level - levels are numbered 1 to 9'] },
      }),
    );
    const card = html.slice(html.indexOf('data-level="3"'), html.indexOf('data-level="4"'));
    expect(card).toContain('aria-expanded="true"');
    expect(card).toContain("level 3&#x27;s name is more than 40 characters");
    expect(card).toContain('role="alert"');
    expect(html.slice(html.indexOf('data-level="4"'))).not.toContain('level 3&#x27;s name');
    expect(html).toContain('the stage beta is more than 40 characters');
    expect(html.indexOf('is not a level')).toBeLessThan(html.indexOf('data-level="1"'));
  });

  it('lists a proposal with its reason, ticket and changes, and Approve and Reject to an owner', () => {
    const html = render(state({ ladder: full, proposals: [proposal()] }));
    expect(html).toContain('Level 3 never says what shipped means');
    expect(html).toContain('href="/issues/AER-9"');
    expect(html).toContain('Level 3: name Shipped to Featured, brief changed');
    expect(html).toContain('<details>');
    expect(html).toContain('Approve');
    expect(html).toContain('Reject');
  });

  it('gives an out-of-date proposal only Reject, and says why', () => {
    const html = render(state({ ladder: full, proposals: [proposal({ outOfDate: true })] }));
    expect(html).toContain('The ladder has changed since this was proposed');
    expect(html).toContain('Reject');
    expect(html).not.toContain('>Approve<');
  });

  it('draws a 409 with Reload, and a load error alone', () => {
    expect(render(state({ ladder: full, stale: true }))).toContain('Reload');
    const html = render(state({ ladder: null, loadError: 'offline' }));
    expect(html).toContain('offline');
    expect(html).not.toContain('data-level');
  });
});
