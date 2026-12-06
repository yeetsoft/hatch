import { renderToStaticMarkup } from 'react-dom/server';
import { describe, expect, it } from 'vitest';
import type { ShownTodo } from '../keep';
import { avatarColorFor } from '../lib/avatarColor';
import { DoneRow, TodoRow } from './TodoRow';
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
  linkedTicket: null,
  comments: [],
  events: [],
  ...overrides,
});

describe('<TodoRow>', () => {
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
      <TodoRow todo={todo({ source: { kind: 'slack', quote: null, link: null } })} now={now} listKey="FERN" />,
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
