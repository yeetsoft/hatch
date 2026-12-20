import { renderToStaticMarkup } from 'react-dom/server';
import { describe, expect, it } from 'vitest';
import type { ShownTodo } from '../keep';
import type { Note } from '../keep/meeting';
import type { RepeatRow, ReviewRow } from '../lib/meetingReview';
import { AskedAgain, GiveSheet, giveWords, MeetingReview, ReviewChoices, ReviewRowView } from './MeetingReview';

const at = new Date(2026, 11, 6, 9, 5).getTime();
const now = new Date(2026, 11, 6, 10, 0);
const noop = () => {};

const todo = { key: 'm1', title: 'Order the seed', askedBy: { name: 'Dana', personId: null }, assignee: null, dueAt: null } as unknown as ShownTodo;
const note: Note = { id: 'm1', at, title: 'Order seed' };
const row = (overrides: Partial<ReviewRow> = {}): ReviewRow => ({ note, todo, title: 'Order the seed', open: true, ...overrides });

const choices = (choice: Parameters<typeof ReviewChoices>[0]['choice']) =>
  renderToStaticMarkup(<ReviewChoices title="Order the seed" choice={choice} onKeep={noop} onDrop={noop} onGive={noop} />);

describe('<ReviewChoices>', () => {
  it('is a labelled group of three buttons, Keep then Drop then Give', () => {
    const markup = choices({ kind: 'keep' });

    expect(markup).toContain('role="group"');
    expect(markup).toContain('aria-label="What to do with Order the seed"');
    expect(markup.match(/<button/g)).toHaveLength(3);
    expect(markup.indexOf('Keep')).toBeLessThan(markup.indexOf('Drop'));
    expect(markup.indexOf('Drop')).toBeLessThan(markup.indexOf('Give'));
  });

  it('presses Keep, and only Keep, until another is chosen', () => {
    const markup = choices({ kind: 'keep' });

    expect(markup.match(/aria-pressed="true"/g)).toHaveLength(1);
    expect(markup).toMatch(/aria-pressed="true"[^>]*>Keep</);
  });

  it('presses Drop alone when Drop is chosen', () => {
    expect(choices({ kind: 'drop' })).toMatch(/aria-pressed="true"[^>]*>Drop</);
    expect(choices({ kind: 'drop' }).match(/aria-pressed="true"/g)).toHaveLength(1);
  });

  it('presses Give and shows who it goes to', () => {
    const markup = choices({ kind: 'give', personId: 'p2', name: 'Theo' });

    expect(markup).toMatch(/aria-pressed="true"[^>]*>Give · Theo</);
    expect(markup.match(/aria-pressed="true"/g)).toHaveLength(1);
  });
});

describe('giveWords', () => {
  it('says Give alone until somebody is picked', () => {
    expect(giveWords({ kind: 'keep' })).toBe('Give');
    expect(giveWords({ kind: 'give', personId: 'p2', name: 'Theo' })).toBe('Give · Theo');
  });
});

describe('<ReviewRowView>', () => {
  const draw = (overrides: Partial<ReviewRow> = {}) =>
    renderToStaticMarkup(<ReviewRowView row={row(overrides)} choice={{ kind: 'keep' }} today now={now} onKeep={noop} onDrop={noop} onGive={noop} />);

  it('shows the time, the title, the chips and the three choices', () => {
    const markup = draw();

    expect(markup).toContain('09:05');
    expect(markup).toContain('Order the seed');
    expect(markup).toContain('Dana');
    expect(markup).toContain('today');
    expect(markup.match(/<button/g)).toHaveLength(3);
  });

  it('shows the title and no choices for a todo that cannot be changed', () => {
    const markup = draw({ open: false, todo: undefined, title: 'Order seed' });

    expect(markup).toContain('Order seed');
    expect(markup).not.toContain('<button');
    expect(markup).not.toContain('peck-capture-chips');
  });
});

describe('<AskedAgain>', () => {
  const again: RepeatRow = { note: { id: 'c1', at, title: 'Price it again', again: { todo: 'AAA-1' } }, title: 'Price it again', against: 'Price the Android work' };

  it('lists each line with the todo it was counted against, and no controls', () => {
    const markup = renderToStaticMarkup(<AskedAgain rows={[again]} />);

    expect(markup).toContain('Asked again');
    expect(markup).toContain('Price it again');
    expect(markup).toContain('Counted against Price the Android work');
    expect(markup).not.toContain('<button');
  });

  it('draws nothing where nothing was counted again', () => {
    expect(renderToStaticMarkup(<AskedAgain rows={[]} />)).toBe('');
  });
});

describe('<GiveSheet>', () => {
  const members = [
    { personId: 'p1', name: 'Mary', role: 'owner' },
    { personId: 'p2', name: 'Theo', role: 'member' },
  ];

  it('is titled Give to and offers each member, avatar and name, in order', () => {
    const markup = renderToStaticMarkup(<GiveSheet members={members} onPick={noop} onClose={noop} />);

    expect(markup).toContain('Give to');
    expect(markup.indexOf('Mary')).toBeLessThan(markup.indexOf('Theo'));
    expect(markup).toContain('peck-avatar');
  });

  it('says so where the list has nobody', () => {
    expect(renderToStaticMarkup(<GiveSheet members={[]} onPick={noop} onClose={noop} />)).toContain('Nobody else is on this list yet.');
  });
});

describe('<MeetingReview> the way out', () => {
  it('draws no Hatch mark: the review ends a meeting, and Back is the way out', () => {
    expect(renderToStaticMarkup(<MeetingReview listKey="FERN" />)).not.toContain('peck-hatch-entry');
  });
});
