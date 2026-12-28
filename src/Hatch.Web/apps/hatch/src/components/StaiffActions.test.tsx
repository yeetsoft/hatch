import { renderToStaticMarkup } from 'react-dom/server';
import { MemoryRouter } from 'react-router-dom';
import { describe, expect, it } from 'vitest';
import { StaiffActionsView } from './StaiffActions';
import type { PartAction, PartProposal } from '../types';

const NOW = new Date('2026-12-24T12:00:00Z');
const BAD = '<img src=x onerror=alert(1)>';
const ago = (minutes: number): string => new Date(NOW.getTime() - minutes * 60_000).toISOString();

const action = (over: Partial<PartAction> = {}): PartAction => ({
  kind: 'set-human-work',
  words: 'Set as human work',
  undoable: true,
  level: 'propose',
  setBy: 'Ada',
  setAt: ago(180),
  last30Days: { pressed: 3, refused: 1, ranOut: 2, doneAlone: 5, undone: 4 },
  ...over,
});

const proposal = (over: Partial<PartProposal> = {}): PartProposal => ({
  id: 7,
  kind: 'set-human-work',
  words: 'Set as human work',
  ticket: 'HA-9',
  title: `Title ${BAD}`,
  sentence: 'Set HA-9 as human work',
  reason: `Reason ${BAD}`,
  forPerson: null,
  state: 'open',
  createdAt: ago(60),
  expiresAt: new Date(NOW.getTime() + 2 * 86_400_000).toISOString(),
  endedAt: null,
  endedBy: null,
  endedWhy: null,
  ...over,
});

const draw = (props: Partial<Parameters<typeof StaiffActionsView>[0]> = {}): string =>
  renderToStaticMarkup(
    <MemoryRouter>
      <StaiffActionsView
        actions={[action()]}
        open={[]}
        doneAlone={[]}
        editable={false}
        now={NOW}
        reload={() => {}}
        {...props}
      />
    </MemoryRouter>,
  );

describe('what it may do', () => {
  it('shows each kind with its words, level, who set it and when, and its 30 days as the server counted them', () => {
    const out = draw();
    expect(out).toContain('Set as human work');
    expect(out).toContain('set-human-work');
    expect(out).toContain('Level: propose');
    expect(out).toContain('Set by Ada 3 hours ago');
    expect(out).toContain('Pressed 3, refused 1, ran out 2, done alone 5, undone 4');
  });

  it('gives an admin a select that saves on change, with each of the four levels', () => {
    const out = draw({ editable: true });
    expect(out).toContain('<select');
    for (const level of ['say', 'propose', 'do-and-report', 'do']) expect(out).toContain(`value="${level}"`);
    expect(out).not.toContain('Level: propose');
  });

  it('gives anybody else the level as text with no control', () => {
    const out = draw({ editable: false, open: [proposal()], doneAlone: [] });
    expect(out).not.toContain('<select');
    expect(out).toContain('Level: propose');
  });

  it('offers a kind with no undo nothing above propose, and says why', () => {
    const noUndo = action({ undoable: false, words: 'Close it' });
    const admin = draw({ actions: [noUndo], editable: true });
    expect(admin).toContain('value="say"');
    expect(admin).toContain('value="propose"');
    expect(admin).not.toContain('value="do-and-report"');
    expect(admin).not.toContain('value="do"');
    expect(admin).toContain('Close it has no undo, so it stays at propose or below.');
    expect(draw({ actions: [noUndo], editable: false })).toContain('Close it has no undo, so it stays at propose or below.');
  });

  it('says a level was never set where none was', () => {
    expect(draw({ actions: [action({ setBy: null, setAt: null })] })).toContain('Not set, so it reads propose');
  });

  it('lists every open proposal under Waiting for a press, with its sentence, reason, run-out, its words and No', () => {
    const out = draw({ open: [proposal(), proposal({ id: 8, ticket: 'HA-10', sentence: 'Set HA-10 as human work' })] });
    expect(out).toContain('Waiting for a press');
    expect(out).toContain('Set HA-9 as human work');
    expect(out).toContain('Set HA-10 as human work');
    expect(out).toContain('Why: Reason');
    expect(out).toContain('Runs out in 2 days');
    expect(out).toContain('>Set as human work</button>');
    expect(out.match(/>No<\/button>/g)).toHaveLength(2);
    expect(out).toContain('href="/issues/HA-9"');
  });

  it('draws a proposal about no ticket by its sentence alone, with no link to a ticket and its own button', () => {
    const out = draw({
      open: [
        proposal({
          id: 9,
          kind: 'set-project-priority',
          words: "Set the project's level",
          ticket: null,
          title: '',
          sentence: 'Pause project HA, "Hatch"',
        }),
      ],
    });
    expect(out).toContain('Pause project HA, &quot;Hatch&quot;');
    expect(out).toContain('>Set the project&#x27;s level</button>');
    expect(out).not.toContain('href="/issues/');
    expect(out).not.toContain('/issues/null');
    expect(out).toContain('Why: Reason');
  });

  it('says nothing waits where nothing does', () => {
    const out = draw();
    expect(out).toContain('No proposal waits for a press.');
    expect(out).not.toContain('>No</button>');
  });

  it('gives what the part did alone in the last 30 days an Undo', () => {
    const out = draw({ doneAlone: [proposal({ id: 3, state: 'done-alone', endedAt: ago(90), endedBy: 'Chief of Staiff, for Ada' })] });
    expect(out).toContain('Done alone in the last 30 days');
    expect(out).toContain('>Undo</button>');
    expect(out).toContain('Done 1 hour ago by Chief of Staiff, for Ada');
    expect(out).not.toContain('>No</button>');
  });

  it('draws every text a proposal carries as text, in the title and the reason', () => {
    const out = draw({ open: [proposal()], doneAlone: [proposal({ id: 3, state: 'done-alone', endedAt: ago(5) })], editable: true });
    expect(out).not.toContain('<img');
    expect(out).toContain('Title &lt;img src=x onerror=alert(1)&gt;');
    expect(out).toContain('Why: Reason &lt;img src=x onerror=alert(1)&gt;');
  });

  it('has the one heading the page gains in the section’s own component, and labels the rest apart', () => {
    const out = draw();
    expect(out).not.toContain('<h2');
    expect(out.match(/hatch-staiff-label/g)?.length).toBe(3);
  });
});
