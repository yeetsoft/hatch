import { renderToStaticMarkup } from 'react-dom/server';
import { describe, expect, it, vi } from 'vitest';
import type { ShownTodo } from '../keep';
import { noticeFor, OneTodo } from './SortScreen';

const now = new Date('2026-12-05T12:00:00Z');

const todo = (overrides: Partial<ShownTodo> = {}): ShownTodo => ({
  key: 'A',
  title: 'Water the plants',
  state: 'open',
  inInbox: true,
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

const props = (overrides: Partial<Parameters<typeof OneTodo>[0]> = {}) => ({
  todo: todo(),
  now,
  position: 2,
  total: 5,
  canGive: true,
  onToday: vi.fn(),
  onLater: vi.fn(),
  onGive: vi.fn(),
  onDrop: vi.fn(),
  onSkip: vi.fn(),
  ...overrides,
});

describe('noticeFor', () => {
  it('names the key', () => {
    expect(noticeFor('AAA')).toBe('AAA isn’t a list on this phone, or you’re not on it.');
  });
});

describe('<OneTodo>', () => {
  it('shows the title, how far along the walk is, and how old the ask is', () => {
    const markup = renderToStaticMarkup(<OneTodo {...props()} />);

    expect(markup).toContain('Water the plants');
    expect(markup).toContain('2 of 5');
    expect(markup).toContain('1h');
  });

  it('says who a todo came from, and the day, for one that was given', () => {
    const markup = renderToStaticMarkup(<OneTodo {...props({ todo: todo({ given: { by: { kind: 'person', id: 'p2', name: 'Theo' }, at: '2026-12-04T10:00:00Z', commentId: null } }) })} />);

    expect(markup).toContain('<p class="peck-sort-given">From Theo, ');
    expect(markup).toContain('2026');
    expect(markup).not.toContain('peck-sort-note');
  });

  it('sets the note it came with as a quote, as plain text', () => {
    const markup = renderToStaticMarkup(
      <OneTodo
        {...props({
          todo: todo({
            given: { by: { kind: 'person', id: 'p2', name: 'Theo' }, at: '2026-12-04T10:00:00Z', commentId: 7 },
            comments: [{ id: 7, author: 'Theo', body: 'Seed is <b>in</b> the shed', kind: 'comment', createdAt: '2026-12-04T10:00:00Z' }],
          }),
        })}
      />,
    );

    expect(markup).toContain('<blockquote class="peck-sort-note">“Seed is &lt;b&gt;in&lt;/b&gt; the shed”</blockquote>');
  });

  it('says nothing of who gave a todo that nobody gave', () => {
    const markup = renderToStaticMarkup(<OneTodo {...props()} />);

    expect(markup).not.toContain('peck-sort-given');
    expect(markup).not.toContain('peck-sort-note');
  });

  it('shows who asked, where there is one', () => {
    const markup = renderToStaticMarkup(<OneTodo {...props({ todo: todo({ askedBy: { name: 'Theo', personId: null } }) })} />);

    expect(markup).toContain('Theo');
  });

  it('says nothing of who asked where there is none', () => {
    const markup = renderToStaticMarkup(<OneTodo {...props()} />);

    expect(markup).not.toContain('peck-row-asker');
  });

  it('shows where it came from, with the quote', () => {
    const markup = renderToStaticMarkup(
      <OneTodo {...props({ todo: todo({ source: { kind: 'meeting', quote: 'let’s get this sorted', link: null, name: null } }) })} />,
    );

    expect(markup).toContain('From a meeting');
    expect(markup).toContain('let’s get this sorted');
  });

  it('offers Today, Later, Give to someone and Drop', () => {
    const markup = renderToStaticMarkup(<OneTodo {...props()} />);

    expect(markup).toContain('>Today<');
    expect(markup).toContain('>Later<');
    expect(markup).toContain('Give to someone');
    expect(markup).toContain('>Drop<');
    expect(markup).toContain('>Skip<');
  });

  it('leaves out Give to someone where nobody else is in the list', () => {
    const markup = renderToStaticMarkup(<OneTodo {...props({ canGive: false })} />);

    expect(markup).not.toContain('Give to someone');
  });
});
