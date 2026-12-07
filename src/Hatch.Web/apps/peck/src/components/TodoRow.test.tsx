import { renderToStaticMarkup } from 'react-dom/server';
import { describe, expect, it } from 'vitest';
import type { ShownTodo } from '../keep';
import { avatarColorFor } from '../lib/avatarColor';
import { AgentRow, DoneRow, TodoRow, WaitingRow } from './TodoRow';
import { formatTime } from '../lib/formatTime';

const now = new Date('2026-12-05T12:00:00Z');

const todo = (overrides: Partial<ShownTodo> = {}): ShownTodo => ({
  key: 'AAA-1',
  title: 'Buy seed',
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
  ...overrides,
});

describe('<TodoRow>', () => {
  it('shows a # ticket chip where the todo needs a ticket', () => {
    const markup = renderToStaticMarkup(<TodoRow todo={todo({ needsTicket: true })} now={now} listKey="FERN" />);

    expect(markup).toContain('<span class="peck-row-needs-ticket"># ticket</span>');
  });

  it('shows the due date as a ^ mark, and nothing where there is none', () => {
    expect(renderToStaticMarkup(<TodoRow todo={todo({ dueAt: '2026-12-11' })} now={now} listKey="FERN" />)).toContain('<span class="peck-row-due">^ Fri</span>');
    expect(renderToStaticMarkup(<TodoRow todo={todo()} now={now} listKey="FERN" />)).not.toContain('peck-row-due');
  });

  it('shows no chip where it does not, or where the copy has no word of it', () => {
    expect(renderToStaticMarkup(<TodoRow todo={todo({ needsTicket: false })} now={now} listKey="FERN" />)).not.toContain('peck-row-needs-ticket');
    expect(renderToStaticMarkup(<TodoRow todo={todo()} now={now} listKey="FERN" />)).not.toContain('peck-row-needs-ticket');
  });

  it('says the ticket files when you land where it is filing, and no # ticket', () => {
    const markup = renderToStaticMarkup(<TodoRow todo={todo({ needsTicket: false, filing: { project: 'HA', type: 'story' } })} now={now} listKey="FERN" />);

    expect(markup).toContain('Ticket files when you land');
    expect(markup).not.toContain('peck-row-needs-ticket');
  });

  it('shows the ticket it already has, and the words beside it', () => {
    const linked = { key: 'HA-12', title: 'Fix', column: 'To Do', landed: false, waits: true };
    const markup = renderToStaticMarkup(<TodoRow todo={todo({ tickets: [linked], filing: { project: 'HA', type: 'story' } })} now={now} listKey="FERN" />);

    expect(markup).toContain('HA-12');
    expect(markup.indexOf('HA-12')).toBeLessThan(markup.indexOf('Ticket files when you land'));
  });

  it('shows no chip on a done row or a waiting one', () => {
    const marked = todo({ needsTicket: true, state: 'done', closedAt: '2026-12-05T11:30:00Z' });

    expect(renderToStaticMarkup(<DoneRow todo={marked} listKey="FERN" />)).not.toContain('peck-row-needs-ticket');
    expect(renderToStaticMarkup(<WaitingRow todo={marked} listKey="FERN" />)).not.toContain('peck-row-needs-ticket');
  });

  it('draws a todo left out of the client’s report as it draws any other', () => {
    const rows = [TodoRow, WaitingRow] as const;
    for (const Row of rows) {
      const draw = (leftOutOfReport: boolean) => renderToStaticMarkup(<Row todo={todo({ leftOutOfReport })} now={now} listKey="FERN" />);

      expect(draw(true)).toBe(draw(false));
    }
    const done = (leftOutOfReport: boolean) =>
      renderToStaticMarkup(<DoneRow todo={todo({ leftOutOfReport, state: 'done', closedAt: '2026-12-05T11:30:00Z' })} listKey="FERN" />);
    expect(done(true)).toBe(done(false));
  });

  it('shows the title and its age', () => {
    const markup = renderToStaticMarkup(<TodoRow todo={todo()} now={now} listKey="FERN" />);

    expect(markup).toContain('<p class="peck-row-title">Buy seed</p>');
    expect(markup).toContain('1h');
  });

  it('is a link to the todo’s own page', () => {
    const markup = renderToStaticMarkup(<TodoRow todo={todo()} now={now} listKey="FERN" />);

    expect(markup).toContain('href="/peck/lists/FERN/todos/AAA-1"');
  });

  it('shows no avatar where nobody asked', () => {
    expect(renderToStaticMarkup(<TodoRow todo={todo()} now={now} listKey="FERN" />)).not.toContain('peck-avatar');
  });

  it('shows an avatar with the name beside it, in the name’s own colour, where somebody asked', () => {
    const markup = renderToStaticMarkup(<TodoRow todo={todo({ askedBy: { name: 'Theo', personId: null } })} now={now} listKey="FERN" />);

    expect(markup).toContain('<span class="peck-avatar-name">Theo</span>');
    expect(markup).toContain(`background:${avatarColorFor('Theo')}`);
  });

  it('shows a source mark, named for its kind, only where the todo has one', () => {
    const none = renderToStaticMarkup(<TodoRow todo={todo()} now={now} listKey="FERN" />);
    expect(none).not.toContain('peck-row-source');

    const withSource = renderToStaticMarkup(
      <TodoRow todo={todo({ source: { kind: 'slack', quote: null, link: null, name: null } })} now={now} listKey="FERN" />,
    );
    expect(withSource).toContain('role="img" aria-label="From Slack"');
  });

  it('shows the comment count only above zero', () => {
    expect(renderToStaticMarkup(<TodoRow todo={todo()} now={now} listKey="FERN" />)).not.toContain('peck-row-comments');

    const one = renderToStaticMarkup(
      <TodoRow
        todo={todo({ comments: [{ id: 1, author: 'Mary', body: 'hi', kind: 'comment', createdAt: now.toISOString() }] })}
        now={now}
        listKey="FERN"
      />,
    );
    expect(one).toContain('peck-row-comments');
    expect(one).toContain('>1<');
  });

  it('says whose it is when it is not the owner’s', () => {
    const someone = todo({ assignee: { kind: 'person', id: 'p1', name: 'Theo' } });

    expect(renderToStaticMarkup(<TodoRow todo={someone} now={now} ownerName="Mary" listKey="FERN" />)).toContain(
      '<p class="peck-row-has-it">Theo has it</p>',
    );
    expect(renderToStaticMarkup(<TodoRow todo={someone} now={now} ownerName="Theo" listKey="FERN" />)).not.toContain('has it');
    expect(renderToStaticMarkup(<TodoRow todo={todo()} now={now} ownerName="Mary" listKey="FERN" />)).not.toContain('has it');
  });

  it('makes the egg a checkbox that says Done and the title, unchecked', () => {
    const markup = renderToStaticMarkup(<TodoRow todo={todo()} now={now} listKey="FERN" />);

    expect(markup).toContain('<button type="button" role="checkbox" aria-checked="false" aria-label="Done: Buy seed" class="peck-tick">');
  });
});

describe('<DoneRow>', () => {
  const closedAt = '2026-12-05T10:20:00Z';
  const ticked = (overrides: Partial<ShownTodo> = {}) => todo({ state: 'done', closedAt, ...overrides });

  it('shows a checked checkbox that says Done and the title, drawn with the mark’s own filled egg', () => {
    const markup = renderToStaticMarkup(<DoneRow todo={ticked()} listKey="FERN" />);

    expect(markup).toContain('role="checkbox" aria-checked="true" aria-label="Done: Buy seed"');
    // PeckMark is the only drawing with the tick cut out of the egg.
    expect(markup).toContain('<mask');
    expect(markup).toContain('peck-row-egg--done');
  });

  it('strikes the title through, and shows who asked and the time it was done on the phone’s own clock', () => {
    const markup = renderToStaticMarkup(<DoneRow todo={ticked({ askedBy: { name: 'Theo', personId: null } })} listKey="FERN" />);

    expect(markup).toContain('<p class="peck-row-title peck-row-title--done">Buy seed</p>');
    expect(markup).toContain('<span class="peck-avatar-name">Theo</span>');
    expect(markup).toContain(formatTime(Date.parse(closedAt)));
  });

  it('says who ticked it where it was not the owner, and nothing where it was', () => {
    const event = (actor: string) => ({ id: 1, actor, kind: 'status_changed', payload: null, at: closedAt });

    expect(renderToStaticMarkup(<DoneRow todo={ticked({ events: [event('Dana')] })} ownerName="Mary" listKey="FERN" />)).toContain('Dana ticked it');
    expect(renderToStaticMarkup(<DoneRow todo={ticked({ events: [event('Mary')] })} ownerName="Mary" listKey="FERN" />)).not.toContain('ticked it');
    expect(renderToStaticMarkup(<DoneRow todo={ticked({ events: [event('Dana')], closedHere: true })} ownerName="Mary" listKey="FERN" />)).not.toContain('ticked it');
  });
});

const ticket = (overrides: Partial<ShownTodo['tickets'][number]> = {}) => ({
  key: 'HA-12',
  title: 'Fix the gate',
  column: 'In Progress',
  landed: false,
  waits: true,
  ...overrides,
});

describe('<TodoRow> ticket chip', () => {
  it('draws no chip for a todo with no ticket, nor for a copy kept with no tickets at all', () => {
    expect(renderToStaticMarkup(<TodoRow todo={todo()} now={now} listKey="FERN" />)).not.toContain('peck-chip');
    const old = { ...todo(), tickets: undefined } as unknown as ShownTodo;
    expect(renderToStaticMarkup(<TodoRow todo={old} now={now} listKey="FERN" />)).not.toContain('peck-chip');
  });

  it('draws the first ticket last in the row’s marks, with its key and column', () => {
    const markup = renderToStaticMarkup(
      <TodoRow todo={todo({ tickets: [ticket()], comments: [{ id: 1, author: 'Mary', body: 'hi', kind: 'comment', createdAt: now.toISOString() }] })} now={now} listKey="FERN" />,
    );

    expect(markup).toContain('<span class="peck-count">HA-12</span> · In Progress');
    expect(markup.indexOf('peck-row-comments')).toBeLessThan(markup.indexOf('peck-chip'));
  });

  it('draws no bar on a row, whatever the ticket carries: the chip is all it keeps', () => {
    const markup = renderToStaticMarkup(<TodoRow todo={todo({ tickets: [ticket({ place: 6, places: 8 })] })} now={now} listKey="FERN" />);

    expect(markup).toContain('peck-chip');
    expect(markup).not.toContain('peck-ticket-bar');
  });

  it('adds +N for the tickets after the first', () => {
    const markup = renderToStaticMarkup(<TodoRow todo={todo({ tickets: [ticket(), ticket({ key: 'HA-13' }), ticket({ key: 'HA-14' })] })} now={now} listKey="FERN" />);

    expect(markup).toContain('+2');
    expect(markup).not.toContain('HA-13');
  });

  it('says when it was heard with no signal only', () => {
    const asOf = Date.parse('2026-12-05T09:14:00Z');
    const quiet = renderToStaticMarkup(<TodoRow todo={todo({ tickets: [ticket()] })} now={now} listKey="FERN" asOf={asOf} noSignal />);
    const loud = renderToStaticMarkup(<TodoRow todo={todo({ tickets: [ticket()] })} now={now} listKey="FERN" asOf={asOf} noSignal={false} />);

    expect(quiet).toContain('as of');
    expect(loud).not.toContain('as of');
  });
});

describe('<WaitingRow>', () => {
  const waiting = todo({ askedBy: { name: 'Theo', personId: null }, tickets: [ticket()] });

  it('links to the todo’s page, with the title, who asked and the chip, and no egg', () => {
    const markup = renderToStaticMarkup(<WaitingRow todo={waiting} listKey="FERN" />);

    expect(markup).toContain('href="/peck/lists/FERN/todos/AAA-1"');
    expect(markup).toContain('<p class="peck-row-title">Buy seed</p>');
    expect(markup).toContain('<span class="peck-avatar-name">Theo</span>');
    expect(markup).toContain('HA-12');
    expect(markup).not.toContain('role="checkbox"');
    expect(markup).not.toContain('peck-row-egg');
  });

  it('says the ticket files when you land for a todo that is filing, with no key', () => {
    const markup = renderToStaticMarkup(<WaitingRow todo={todo({ filing: { project: 'HA', type: 'story' } })} listKey="FERN" />);

    expect(markup).toContain('Ticket files when you land');
  });

  it('shows the ticket it already has, and the words beside it', () => {
    const markup = renderToStaticMarkup(<WaitingRow todo={{ ...waiting, filing: { project: 'HA', type: 'story' } }} listKey="FERN" />);

    expect(markup.indexOf('HA-12')).toBeLessThan(markup.indexOf('Ticket files when you land'));
  });
});

describe('<AgentRow>', () => {
  const held = todo({
    title: 'Draft the notice',
    askedBy: { name: 'Theo', personId: null },
    assignee: { kind: 'key', id: 'k1', name: 'mary-agent' },
    given: { by: { kind: 'person', id: 'p1', name: 'Mary Peck' }, at: '2026-12-02T12:00:00Z', commentId: null },
  });

  it('shows the title, who asked and how long the agent has had it, in a link to the todo', () => {
    const markup = renderToStaticMarkup(<AgentRow todo={held} now={now} listKey="FERN" />);

    expect(markup).toContain('href="/peck/lists/FERN/todos/AAA-1"');
    expect(markup).toContain('Draft the notice');
    expect(markup).toContain('Theo');
    expect(markup).toContain('<span class="peck-row-age peck-count">3d</span>');
  });

  it('has Take it back outside the link, named for a screen reader, and no egg', () => {
    const markup = renderToStaticMarkup(<AgentRow todo={held} now={now} listKey="FERN" />);

    expect(markup).toContain('<button type="button" class="peck-row-take-back" aria-label="Take back Draft the notice from your agent">Take it back</button>');
    expect(markup.indexOf('</a>')).toBeLessThan(markup.indexOf('peck-row-take-back'));
    expect(markup).not.toContain('peck-tick');
  });
});

describe('<TodoRow> held by an agent', () => {
  const members = [
    { personId: 'p1', name: 'Mary Peck', role: 'owner', agent: 'mary-agent' },
    { personId: 'p2', name: 'Sam', role: 'member' },
  ];
  const held = todo({ assignee: { kind: 'key', id: 'k1', name: 'mary-agent' } });

  it('says whose agent has it to another member, instead of the key’s name', () => {
    const markup = renderToStaticMarkup(<TodoRow todo={held} now={now} ownerName="Sam" members={members} listKey="FERN" />);

    expect(markup).toContain('<p class="peck-row-has-it">Mary Peck’s agent has it</p>');
    expect(markup).not.toContain('mary-agent has it');
  });

  it('keeps the plain line for a person who has it, and where the key is nobody’s agent', () => {
    const person = todo({ assignee: { kind: 'person', id: 'p2', name: 'Sam' } });
    expect(renderToStaticMarkup(<TodoRow todo={person} now={now} ownerName="Mary Peck" members={members} listKey="FERN" />)).toContain('Sam has it');

    const stray = todo({ assignee: { kind: 'key', id: 'k9', name: 'stray' } });
    expect(renderToStaticMarkup(<TodoRow todo={stray} now={now} ownerName="Sam" members={members} listKey="FERN" />)).toContain('stray has it');
  });
});
