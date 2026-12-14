import { renderToStaticMarkup } from 'react-dom/server';
import { describe, expect, it, vi } from 'vitest';
import type { TimeSession } from '../keep/timeMonth';

vi.mock('../lib/useRoute', () => ({ go: () => {}, goBack: () => {}, replace: () => {} }));

const { SessionFocus } = await import('./SessionFocus');

const session = (focus: TimeSession['focus']): TimeSession => ({
  id: 'ws-1',
  startedAt: 0,
  endedAt: 1,
  purpose: null,
  notes: [],
  tickets: [],
  lines: [],
  seconds: 1,
  hours: 0,
  focus,
});

describe('<SessionFocus>', () => {
  it('draws nothing where the session has no Focus time', () => {
    const markup = renderToStaticMarkup(<SessionFocus session={session(null)} />);

    expect(markup).toBe('');
  });

  it('says how much, as a length of time in Focus, and lists the todos most time first, each linking to its page', () => {
    const markup = renderToStaticMarkup(
      <SessionFocus
        session={session({
          seconds: 4200,
          todos: [
            { seconds: 3600, todo: { key: 'TODO-2', title: 'Mop the floor', listKey: 'TODO', listName: 'Todos' } },
            { seconds: 600, todo: { key: 'TODO-1', title: 'Sweep the hall', listKey: 'TODO', listName: 'Todos' } },
          ],
        })}
      />,
    );

    expect(markup).toContain('1 h 10 min in Focus');
    const mop = markup.indexOf('Mop the floor');
    const sweep = markup.indexOf('Sweep the hall');
    expect(mop).toBeGreaterThan(-1);
    expect(sweep).toBeGreaterThan(mop);
    expect(markup).toContain('href="/peck/lists/TODO/todos/TODO-2"');
    expect(markup).toContain('href="/peck/lists/TODO/todos/TODO-1"');
  });

  it('names the todos the caller can no longer see as one row, with no link, sorted in by its own seconds', () => {
    const markup = renderToStaticMarkup(
      <SessionFocus
        session={session({
          seconds: 900,
          todos: [
            { seconds: 600, todo: null },
            { seconds: 300, todo: { key: 'TODO-1', title: 'Sweep the hall', listKey: 'TODO', listName: 'Todos' } },
          ],
        })}
      />,
    );

    expect(markup).toContain('todos you can no longer see');
    const hidden = markup.indexOf('todos you can no longer see');
    const sweep = markup.indexOf('Sweep the hall');
    expect(hidden).toBeLessThan(sweep);
  });
});
