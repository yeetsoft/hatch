import { renderToStaticMarkup } from 'react-dom/server';
import { describe, expect, it } from 'vitest';
import type { Note } from '../keep/meeting';
import { noteReading } from '../lib/noteReading';
import type { ShownTodo } from '../keep';
import { AddPersonSheet, AskerChips, EndSheet, minutesWords, NoteLine, NOT_KEPT } from './MeetingScreen';

const at = new Date(2026, 11, 6, 9, 5).getTime();

describe('minutesWords', () => {
  it('says how long the meeting has run', () => {
    expect(minutesWords(0)).toBe('Meeting mode · 0 min in');
    expect(minutesWords(42)).toBe('Meeting mode · 42 min in');
  });
});

describe('<AskerChips>', () => {
  const draw = (asking: string | null, people = [{ name: 'Dana' }, { name: 'Theo' }]) =>
    renderToStaticMarkup(<AskerChips people={people} asking={asking} onAdd={() => {}} onChoose={() => {}} />);

  it('starts with the chip that adds a person, then one chip a person, in the order added', () => {
    const markup = draw(null);

    expect(markup.indexOf('Add person')).toBeLessThan(markup.indexOf('Dana'));
    expect(markup.indexOf('Dana')).toBeLessThan(markup.indexOf('Theo'));
    expect(markup.match(/<button/g)).toHaveLength(3);
  });

  it('presses the one chosen and no other', () => {
    const markup = draw('Theo');

    expect(markup.match(/aria-pressed="true"/g)).toHaveLength(1);
    expect(markup).toMatch(/aria-pressed="true"[^>]*>[\s\S]*?Theo/);
    expect(markup.match(/aria-pressed="false"/g)).toHaveLength(1);
  });

  it('presses none where nobody is chosen', () => {
    expect(draw(null)).not.toContain('aria-pressed="true"');
  });

  it('draws only the adding chip with nobody added', () => {
    expect(draw(null, [])).not.toContain('aria-pressed');
  });
});

describe('<NoteLine>', () => {
  const note: Note = { id: 'a', at, title: 'Order seed' };
  const todo = { key: 'a', title: 'Order the seed', askedBy: { name: 'Dana', personId: null }, assignee: null, dueAt: null } as unknown as ShownTodo;

  it('shows the time, the title, and the chips the todo has', () => {
    const markup = renderToStaticMarkup(<NoteLine note={note} title="Order the seed" reading={noteReading(todo, true)} now={new Date(2026, 11, 6)} />);

    expect(markup).toContain('09:05');
    expect(markup).toContain('peck-meeting-time');
    expect(markup).toContain('Order the seed');
    expect(markup).toContain('Dana');
    expect(markup).toContain('today');
  });

  it('shows the stored title and no chips where the todo is not found', () => {
    const markup = renderToStaticMarkup(<NoteLine note={note} title={note.title} now={new Date(2026, 11, 6)} />);

    expect(markup).toContain('Order seed');
    expect(markup).not.toContain('peck-capture-chips');
  });
});

describe('<NoteLine> for a line counted as asked again', () => {
  it('shows the time, the title and the mark "asked again", with no chips', () => {
    const note: Note = { id: 'c', at, title: 'Price the Android work', again: { todo: 'AAA-1' } };
    const markup = renderToStaticMarkup(<NoteLine note={note} title={note.title} now={new Date(2026, 11, 6)} />);

    expect(markup).toContain('09:05');
    expect(markup).toContain('Price the Android work');
    expect(markup).toContain('peck-meeting-note-again');
    expect(markup).toContain('asked again');
    expect(markup).not.toContain('peck-capture-chips');
  });

  it('draws no mark for a line that made a todo', () => {
    const note: Note = { id: 'a', at, title: 'Order seed' };

    expect(renderToStaticMarkup(<NoteLine note={note} title={note.title} now={new Date(2026, 11, 6)} />)).not.toContain('asked again');
  });
});

describe('<AddPersonSheet>', () => {
  const draw = (offered: { name: string }[]) => renderToStaticMarkup(<AddPersonSheet offered={offered} onAdd={() => {}} onClose={() => {}} />);

  it('offers the names given, in order, and a field for a new one', () => {
    const markup = draw([{ name: 'Dana' }, { name: 'Theo' }]);

    expect(markup.indexOf('Dana')).toBeLessThan(markup.indexOf('Theo'));
    expect(markup).toContain('A new name');
  });

  it('offers only the field where there are no names', () => {
    const markup = draw([]);

    expect(markup).not.toContain('Names this list has heard');
    expect(markup).toContain('A new name');
  });
});

describe('<EndSheet>', () => {
  it('asks, says the todos stay, and offers to keep going', () => {
    const markup = renderToStaticMarkup(<EndSheet name="Fernhill weekly" failed={false} onEnd={() => {}} onClose={() => {}} />);

    expect(markup).toContain('End this meeting?');
    expect(markup).toContain('Fernhill weekly ends. Its todos stay in the inbox.');
    expect(markup).toContain('End meeting');
    expect(markup).toContain('Keep going');
    expect(markup).not.toContain('role="alert"');
  });

  it('says so where the meeting could not be ended', () => {
    expect(renderToStaticMarkup(<EndSheet name="W" failed onEnd={() => {}} onClose={() => {}} />)).toContain(NOT_KEPT);
  });
});
