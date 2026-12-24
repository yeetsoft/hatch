import { describe, expect, it } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import { MemoryRouter } from 'react-router-dom';
import { ProjectLadderSection } from './ProjectLadderSection';
import type { LadderEditor } from '../lib/useLadderEditor';
import type { LadderProposal, ProjectLadder } from '../types';

// The clicks and the requests are checked in the browser driver: the app has no
// jsdom or testing-library. This file proves what each state draws.

const none: ProjectLadder = { version: 0, stages: {}, levels: {}, yaml: '', updatedAt: null, updatedBy: null };
const written: ProjectLadder = {
  version: 3,
  stages: {},
  levels: {},
  yaml: 'levels:\n  1:\n    name: Idea\n',
  updatedAt: '2026-03-04T10:00:00Z',
  updatedBy: 'Ada',
};

const proposal = (over: Partial<LadderProposal> = {}): LadderProposal => ({
  id: 1,
  projectId: 1,
  reason: 'Level 2 never says what a prototype proves',
  issueKey: null,
  issueTitle: null,
  author: 'Quill',
  state: 'pending',
  createdAt: '2026-03-05T10:00:00Z',
  basedOnVersion: 3,
  outOfDate: false,
  proposedYaml: 'levels:\n  2:\n    name: Proof\n',
  ...over,
});

function editor(over: Partial<LadderEditor> = {}): LadderEditor {
  const ladder = over.ladder === undefined ? none : over.ladder;
  return {
    ladder,
    loadError: null,
    text: ladder?.yaml ?? '',
    setText: () => undefined,
    faults: [],
    stale: false,
    proposals: [],
    refusals: {},
    deciding: null,
    clearing: false,
    reload: () => undefined,
    clear: () => undefined,
    approve: () => undefined,
    reject: () => undefined,
    ...over,
  };
}

function render(e: LadderEditor, canEdit: boolean) {
  return renderToStaticMarkup(
    <MemoryRouter>
      <ProjectLadderSection editor={e} canEdit={canEdit} />
    </MemoryRouter>,
  );
}

describe('ProjectLadderSection', () => {
  it('draws an owner a writable box, the docs link and the house scale where there is no ladder', () => {
    const html = render(editor(), true);
    expect(html).toContain('>Ladder</h2>');
    expect(html).toContain('href="/docs/readiness#a-projects-ladder"');
    expect(html).toMatch(/<textarea[^>]*class="hatch-ladder-box"/);
    expect(html).toContain('rows="40"');
    expect(html).not.toContain('readOnly');
    expect(html).toContain('This project has no ladder. It reads the house scale.');
    expect(html).not.toContain('Only an owner may change the ladder.');
    expect(html).not.toContain('Clear the ladder');
  });

  it('puts the ladder as YAML in the box and says its version and who changed it', () => {
    const html = render(editor({ ladder: written }), true);
    expect(html).toContain('levels:\n  1:\n    name: Idea\n');
    expect(html).toMatch(/Version 3, last changed by Ada on /);
  });

  it('shows each refusal on its own line, and the box keeps what was typed', () => {
    const html = render(
      editor({ ladder: written, text: 'levels: [typed', faults: ['level 3 names no files', 'level 9 repeats level 8'] }),
      true,
    );
    expect(html.match(/<li>/g)).toHaveLength(2);
    expect(html).toContain('<li>level 3 names no files</li>');
    expect(html).toContain('<li>level 9 repeats level 8</li>');
    expect(html).toContain('levels: [typed');
  });

  it('says the ladder changed and offers to reload on a 409', () => {
    const html = render(editor({ ladder: written, stale: true }), true);
    expect(html).toContain('The ladder changed since it was read.');
    expect(html).toContain('>Reload</button>');
  });

  it('asks before clearing: an emptied box over a ladder says the house scale will read', () => {
    const html = render(editor({ ladder: written, text: '' }), true);
    expect(html).toContain('The project will read the house scale.');
    expect(html).toContain('>Clear the ladder</button>');
  });

  it('does not ask where there was nothing to clear', () => {
    expect(render(editor({ ladder: none, text: '' }), true)).not.toContain('Clear the ladder');
  });

  it('lists nothing waiting where there is nothing', () => {
    const html = render(editor({ ladder: written, proposals: [] }), true);
    expect(html).toContain('Nothing is waiting.');
  });

  it('draws each proposal with its author, reason, closed YAML and Approve and Reject', () => {
    const html = render(
      editor({ ladder: written, proposals: [proposal({ issueKey: 'HA-12' })] }),
      true,
    );
    expect(html).toContain('<strong>Quill</strong>');
    expect(html).toContain('Level 2 never says what a prototype proves');
    expect(html).toContain('href="/issues/HA-12"');
    expect(html).toMatch(/<details>/);
    expect(html).not.toContain('<details open');
    expect(html).toContain('levels:\n  2:\n    name: Proof\n');
    expect(html).toContain('>Approve</button>');
    expect(html).toContain('>Reject</button>');
    expect(html).not.toContain('Nothing is waiting.');
  });

  it('gives an out-of-date proposal its sentence and Reject alone', () => {
    const html = render(
      editor({ ladder: written, proposals: [proposal({ id: 1 }), proposal({ id: 2, outOfDate: true })] }),
      true,
    );
    expect(html.match(/>Approve<\/button>/g)).toHaveLength(1);
    expect(html.match(/>Reject<\/button>/g)).toHaveLength(2);
    expect(html.match(/The ladder has changed since this was proposed\./g)).toHaveLength(1);
  });

  it('shows a refusal on its own proposal', () => {
    const html = render(
      editor({ ladder: written, proposals: [proposal({ id: 1 }), proposal({ id: 2 })], refusals: { 2: ['level 4 names no files'] } }),
      true,
    );
    expect(html.match(/level 4 names no files/g)).toHaveLength(1);
    expect(html.indexOf('level 4 names no files')).toBeGreaterThan(html.lastIndexOf('<strong>Quill</strong>') - 1);
  });

  it('gives a person who is not an owner the YAML read-only, the proposals with no buttons, and one line', () => {
    const html = render(editor({ ladder: written, proposals: [proposal(), proposal({ id: 2, outOfDate: true })] }), false);
    expect(html).toMatch(/<textarea[^>]*readOnly/);
    expect(html).toContain('Only an owner may change the ladder.');
    expect(html).toContain('Level 2 never says what a prototype proves');
    expect(html).not.toContain('Approve');
    expect(html).not.toContain('Reject');
    expect(html).not.toContain('Clear the ladder');
  });

  it('says so when the ladder could not be read', () => {
    const html = render(editor({ ladder: null, loadError: 'GET /api/projects/1/ladder failed: 500' }), true);
    expect(html).toContain('GET /api/projects/1/ladder failed: 500');
    expect(html).not.toContain('<textarea');
  });
});
