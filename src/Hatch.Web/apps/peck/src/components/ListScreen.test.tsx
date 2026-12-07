import { renderToStaticMarkup } from 'react-dom/server';
import { describe, expect, it } from 'vitest';
import type { ShownTodo } from '../keep';
import type { TodoTicket } from '../keep/types';
import type { ListShape } from '../lib/listShape';
import { LINE_ID } from '../lib/rankDrop';
import { FocusButton, FocusLine, ListBody, ListScreen, noticeFor } from './ListScreen';

const now = new Date('2026-12-05T12:00:00Z');

const todo = (key: string): ShownTodo => ({
  key,
  title: key,
  state: 'open',
  inInbox: false,
  askedBy: null,
  source: null,
  dueAt: null,
  assignee: null,
  createdAt: '2026-12-05T11:00:00Z',
  closedAt: null,
  tickets: [],
  comments: [],
  events: [],
});

const ticket = (overrides: Partial<TodoTicket> = {}): TodoTicket => ({
  key: 'HA-12',
  title: 'Fix the gate',
  column: 'In Progress',
  landed: false,
  waits: true,
  ...overrides,
});

const waitingTodo = (key: string): ShownTodo => ({ ...todo(key), askedBy: { name: 'Theo', personId: null }, tickets: [ticket()] });

const doneTodo = (key: string): ShownTodo => ({ ...todo(key), state: 'done', closedAt: '2026-12-05T10:00:00Z' });

const shape = (overrides: Partial<ListShape> = {}): ListShape => ({ before: [], next: [], waiting: [], agent: [], toGo: 0, done: [], doneToday: 0, ...overrides });

describe('<ListBody>', () => {
  it('says the list is clear, once, in place of the two sections, where nothing is placed and open', () => {
    const markup = renderToStaticMarkup(<ListBody shape={shape()} now={now} listKey="AAA" />);

    expect(markup).toBe('<p class="peck-list-clear">The list is clear.</p>');
  });

  it('still says the list is clear with something done today, since done is not placed and open, and folds what was done after it', () => {
    const markup = renderToStaticMarkup(<ListBody shape={shape({ done: [doneTodo('D')], doneToday: 1 })} now={now} listKey="AAA" />);

    expect(markup).toContain('The list is clear.');
    expect(markup).toContain('Done today');
    expect(markup.indexOf('The list is clear.')).toBeLessThan(markup.indexOf('Done today'));
  });

  it('closes the list with a fold named Done today, shut, showing its count, after Next', () => {
    const done = [doneTodo('D'), doneTodo('E')];
    const markup = renderToStaticMarkup(<ListBody shape={shape({ before: [todo('A')], toGo: 1, done, doneToday: 2 })} now={now} listKey="AAA" />);

    expect(markup).toContain('aria-expanded="false"');
    expect(markup).toContain('<span class="peck-fold-label">Done today</span><span class="peck-count">2</span>');
    expect(markup.indexOf('Nothing is next.')).toBeLessThan(markup.indexOf('Done today'));
  });

  it('links each row in the fold to its todo’s page, under the list’s own key', () => {
    const markup = renderToStaticMarkup(<ListBody shape={shape({ before: [todo('A')], toGo: 1, done: [doneTodo('D')], doneToday: 1 })} now={now} listKey="AAA" />);

    expect(markup).toContain('href="/peck/lists/AAA/todos/D"');
  });

  it('draws no fold with nothing done today', () => {
    expect(renderToStaticMarkup(<ListBody shape={shape({ before: [todo('A')], toGo: 1 })} now={now} listKey="AAA" />)).not.toContain('peck-fold');
    expect(renderToStaticMarkup(<ListBody shape={shape()} now={now} listKey="AAA" />)).not.toContain('peck-fold');
  });

  it('shows both sections, each labelled with its count, and the line between them', () => {
    const before = [todo('A'), todo('B')];
    const next = [todo('C')];
    const markup = renderToStaticMarkup(<ListBody shape={shape({ before, next, toGo: 2 })} now={now} listKey="AAA" />);

    expect(markup).toContain('<span>Before the line</span><span class="peck-count">2</span>');
    expect(markup).toContain('<span>Next</span><span class="peck-count">1</span>');
    expect(markup).toContain('Today’s line');
    expect(markup.indexOf('peck-list-section-head')).toBeLessThan(markup.indexOf('Today’s line'));
    expect(markup.indexOf('Today’s line')).toBeLessThan(markup.lastIndexOf('peck-list-section-head'));
  });

  it('says a section is empty in a few words, rather than draw nothing', () => {
    const markup = renderToStaticMarkup(<ListBody shape={shape({ next: [todo('C')] })} now={now} listKey="AAA" />);

    expect(markup).toContain('Nothing is before the line yet.');
    expect(markup).not.toContain('Nothing is next.');
  });

  it('says the other section is empty when the line sits at the bottom', () => {
    const markup = renderToStaticMarkup(<ListBody shape={shape({ before: [todo('A')], toGo: 1 })} now={now} listKey="AAA" />);

    expect(markup).toContain('Nothing is next.');
    expect(markup).not.toContain('Nothing is before the line yet.');
  });
});

describe('<ListBody> waiting on Hatch', () => {
  it('draws a fold named Waiting on Hatch, shut, with its count, after Next and above Done today', () => {
    const markup = renderToStaticMarkup(
      <ListBody shape={shape({ before: [todo('A')], toGo: 1, waiting: [waitingTodo('W'), waitingTodo('V')], done: [doneTodo('D')], doneToday: 1 })} now={now} listKey="AAA" />,
    );

    expect(markup).toContain('<span class="peck-fold-label">Waiting on Hatch</span><span class="peck-count">2</span>');
    expect(markup).toContain('aria-expanded="false"');
    expect(markup.indexOf('Nothing is next.')).toBeLessThan(markup.indexOf('Waiting on Hatch'));
    expect(markup.indexOf('Waiting on Hatch')).toBeLessThan(markup.indexOf('Done today'));
  });

  it('shows each row with its title, who asked, and the chip, with no egg to tick', () => {
    const markup = renderToStaticMarkup(<ListBody shape={shape({ before: [todo('A')], toGo: 1, waiting: [waitingTodo('W')] })} now={now} listKey="AAA" />);
    const row = markup.slice(markup.indexOf('data-waiting="W"'));

    expect(row).toContain('href="/peck/lists/AAA/todos/W"');
    expect(row).toContain('Theo');
    expect(row).toContain('HA-12');
    expect(row).toContain('In Progress');
    expect(row).not.toContain('role="checkbox"');
  });

  it('is not drawn with nothing waiting', () => {
    expect(renderToStaticMarkup(<ListBody shape={shape({ before: [todo('A')], toGo: 1 })} now={now} listKey="AAA" />)).not.toContain('Waiting on Hatch');
  });

  it('is drawn under the clear list, where every placed todo waits', () => {
    const markup = renderToStaticMarkup(<ListBody shape={shape({ waiting: [waitingTodo('W')] })} now={now} listKey="AAA" />);

    expect(markup).toContain('The list is clear.');
    expect(markup).toContain('Waiting on Hatch');
    expect(markup.indexOf('The list is clear.')).toBeLessThan(markup.indexOf('Waiting on Hatch'));
  });

  it('puts the chip on a ranked row and says when it was heard, with no signal', () => {
    const rowTodo = { ...todo('A'), tickets: [ticket(), ticket({ key: 'HA-13' })] };
    const asOf = new Date('2026-12-05T09:14:00Z').getTime();
    const signal = renderToStaticMarkup(<ListBody shape={shape({ before: [rowTodo], toGo: 1 })} now={now} listKey="AAA" asOf={asOf} noSignal={false} />);
    const none = renderToStaticMarkup(<ListBody shape={shape({ before: [rowTodo], toGo: 1 })} now={now} listKey="AAA" asOf={asOf} noSignal />);

    expect(signal).toContain('HA-12');
    expect(signal).toContain('+1');
    expect(signal).not.toContain('as of');
    expect(none).toContain('as of');
  });
});

const agentTodo = (key: string): ShownTodo => ({
  ...todo(key),
  title: `Do ${key}`,
  askedBy: { name: 'Theo', personId: null },
  assignee: { kind: 'key', id: 'k1', name: 'mary-agent' },
  given: { by: { kind: 'person', id: 'p1', name: 'Mary Peck' }, at: '2026-12-05T09:00:00Z', commentId: null },
});

describe('<ListBody> with your agent', () => {
  it('draws a fold named With your agent, shut, with its count, after Next and above Waiting on Hatch', () => {
    const markup = renderToStaticMarkup(
      <ListBody shape={shape({ before: [todo('A')], toGo: 1, agent: [agentTodo('G'), agentTodo('H')], waiting: [waitingTodo('W')] })} now={now} listKey="AAA" />,
    );

    expect(markup).toContain('<span class="peck-fold-label">With your agent</span><span class="peck-count">2</span>');
    expect(markup).toContain('aria-expanded="false"');
    expect(markup.indexOf('Nothing is next.')).toBeLessThan(markup.indexOf('With your agent'));
    expect(markup.indexOf('With your agent')).toBeLessThan(markup.indexOf('Waiting on Hatch'));
  });

  it('says once, above its rows, that the agent drafts when the person runs it', () => {
    const markup = renderToStaticMarkup(<ListBody shape={shape({ before: [todo('A')], toGo: 1, agent: [agentTodo('G'), agentTodo('H')] })} now={now} listKey="AAA" />);

    expect(markup.split('Your agent drafts when you run it.')).toHaveLength(2);
    expect(markup).toContain('<p class="peck-fold-note">Your agent drafts when you run it.</p>');
    expect(markup.indexOf('peck-fold-note')).toBeLessThan(markup.indexOf('data-agent="G"'));
  });

  it('shows each row with its title, who asked, how long the agent has had it, and Take it back', () => {
    const markup = renderToStaticMarkup(<ListBody shape={shape({ before: [todo('A')], toGo: 1, agent: [agentTodo('G')] })} now={now} listKey="AAA" />);
    const row = markup.slice(markup.indexOf('data-agent="G"'));

    expect(row).toContain('href="/peck/lists/AAA/todos/G"');
    expect(row).toContain('Do G');
    expect(row).toContain('Theo');
    expect(row).toContain('<span class="peck-row-age peck-count">3h</span>');
    expect(row).toContain('aria-label="Take back Do G from your agent"');
    expect(row).toContain('>Take it back</button>');
    expect(row).not.toContain('peck-tick');
  });

  it('is not drawn with nothing out, and is drawn under the clear list, where every placed todo is with the agent', () => {
    expect(renderToStaticMarkup(<ListBody shape={shape({ before: [todo('A')], toGo: 1 })} now={now} listKey="AAA" />)).not.toContain('With your agent');

    const clear = renderToStaticMarkup(<ListBody shape={shape({ agent: [agentTodo('G')] })} now={now} listKey="AAA" />);
    expect(clear).toContain('The list is clear.');
    expect(clear.indexOf('The list is clear.')).toBeLessThan(clear.indexOf('With your agent'));
    expect(clear).toContain('Your agent drafts when you run it.');
  });
});

describe('<ListBody> in rank order', () => {
  const rows = (markup: string) => [...markup.matchAll(/data-todo="([^"]+)"/g)].map((one) => one[1]);

  it('draws the line among the rows as an item of the same order, in the order the shape gives', () => {
    const markup = renderToStaticMarkup(<ListBody shape={shape({ before: [todo('A'), todo('B')], next: [todo('C')], toGo: 2 })} now={now} listKey="AAA" />);

    expect(rows(markup)).toEqual(['A', 'B', LINE_ID, 'C']);
    expect(markup.indexOf('data-todo="B"')).toBeLessThan(markup.indexOf('Today’s line'));
  });

  it('draws a given order instead, a row across the line standing in the other section', () => {
    const markup = renderToStaticMarkup(
      <ListBody shape={shape({ before: [todo('A'), todo('B')], next: [todo('C')], toGo: 2 })} now={now} listKey="AAA" order={['B', LINE_ID, 'A', 'C']} />,
    );

    expect(rows(markup)).toEqual(['B', LINE_ID, 'A', 'C']);
    expect(markup.indexOf('data-todo="B"')).toBeLessThan(markup.indexOf('Today’s line'));
    expect(markup.indexOf('Today’s line')).toBeLessThan(markup.indexOf('data-todo="A"'));
    expect(markup).toContain('<span>Before the line</span><span class="peck-count">1</span>');
    expect(markup).toContain('<span>Next</span><span class="peck-count">2</span>');
  });

  it('lets a row be reached and lifted from the keyboard, as a list item still', () => {
    const markup = renderToStaticMarkup(<ListBody shape={shape({ before: [todo('A')], toGo: 1 })} now={now} listKey="AAA" />);
    const row = markup.slice(markup.indexOf('<li'), markup.indexOf('</li>'));

    expect(row).toContain('tabindex="0"');
    expect(row).toContain('aria-roledescription="sortable"');
    expect(row).not.toContain('role="button"');
  });
});

describe('<FocusButton>', () => {
  it('links to Focus on the list, with a todo above the line that is the person’s', () => {
    const markup = renderToStaticMarkup(<FocusButton shape={shape({ before: [todo('A'), todo('B')], toGo: 2 })} listKey="FERN" />);

    expect(markup).toContain('href="/peck/lists/FERN/focus"');
    expect(markup).not.toContain('disabled');
  });

  it('skips a todo somebody else has, and is disabled where that leaves none', () => {
    const theirs = { ...todo('A'), assignee: { kind: 'person', id: 'p2', name: 'Theo' } };
    const only = renderToStaticMarkup(<FocusButton shape={shape({ before: [theirs], toGo: 1 })} listKey="FERN" ownerName="Mary" />);
    const then = renderToStaticMarkup(<FocusButton shape={shape({ before: [theirs, todo('B')], toGo: 2 })} listKey="FERN" ownerName="Mary" />);

    expect(only).toContain('<button type="button" class="peck-focus-button" disabled="">Focus');
    expect(then).toContain('href="/peck/lists/FERN/focus"');
  });

  it('is disabled and says why, with nothing above the line', () => {
    const markup = renderToStaticMarkup(<FocusButton shape={shape()} listKey="FERN" />);

    expect(markup).toContain('<button type="button" class="peck-focus-button" disabled="">Focus');
    expect(markup).toContain('nothing above the line is yours to do');
  });
});

describe('<FocusLine>', () => {
  it('says in one line how many were done in focus and how many are left above the line, as a status', () => {
    const markup = renderToStaticMarkup(<FocusLine done={3} left={2} />);

    expect(markup).toContain('role="status"');
    expect(markup).toContain('3 done in focus · 2 left above the line');
  });

  it('is not drawn by a list nothing was left for', () => {
    expect(renderToStaticMarkup(<ListScreen listKey="FERN" />)).not.toContain('done in focus');
  });
});

describe('noticeFor', () => {
  it('names the key in a plain sentence', () => {
    expect(noticeFor('FERN')).toContain('FERN');
  });
});

describe('<ListScreen>', () => {
  // Rendered on the server, where no effect runs and nothing has been read yet.
  const markup = renderToStaticMarkup(<ListScreen listKey="FERN" />);

  it('draws the egg, the headline Today, and the strip, before anything has been read', () => {
    expect(markup).toContain('<h1>Today</h1>');
    expect(markup).toContain('peck-mark');
    expect(markup).toContain('peck-sr-only');
  });

  it('shows neither the notice nor a list while loading', () => {
    expect(markup).not.toContain('peck-list-notice');
    expect(markup).not.toContain('peck-list-clear');
    expect(markup).not.toContain('peck-list-section');
  });
});
