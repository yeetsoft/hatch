import { renderToStaticMarkup } from 'react-dom/server';
import { describe, expect, it } from 'vitest';
import type { ShownTodo } from '../keep';
import type { ListShape } from '../lib/listShape';
import { FocusButton, ListBody, ListScreen, noticeFor } from './ListScreen';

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
  linkedTicket: null,
  comments: [],
  events: [],
});

const shape = (overrides: Partial<ListShape> = {}): ListShape => ({ before: [], next: [], toGo: 0, doneToday: 0, ...overrides });

describe('<ListBody>', () => {
  it('says the list is clear, once, in place of the two sections, where nothing is placed and open', () => {
    const markup = renderToStaticMarkup(<ListBody shape={shape()} now={now} listKey="FERN" />);

    expect(markup).toBe('<p class="peck-list-clear">The list is clear.</p>');
  });

  it('still says the list is clear with something done today, since done is not placed and open', () => {
    expect(renderToStaticMarkup(<ListBody shape={shape({ doneToday: 3 })} now={now} listKey="FERN" />)).toContain('The list is clear.');
  });

  it('shows both sections, each labelled with its count, and the line between them', () => {
    const before = [todo('A'), todo('B')];
    const next = [todo('C')];
    const markup = renderToStaticMarkup(<ListBody shape={shape({ before, next, toGo: 2 })} now={now} listKey="FERN" />);

    expect(markup).toContain('<span>Before the line</span><span class="peck-count">2</span>');
    expect(markup).toContain('<span>Next</span><span class="peck-count">1</span>');
    expect(markup).toContain('Today’s line');
    expect(markup.indexOf('peck-list-section-head')).toBeLessThan(markup.indexOf('Today’s line'));
    expect(markup.indexOf('Today’s line')).toBeLessThan(markup.lastIndexOf('peck-list-section-head'));
  });

  it('says a section is empty in a few words, rather than draw nothing', () => {
    const markup = renderToStaticMarkup(<ListBody shape={shape({ next: [todo('C')] })} now={now} listKey="FERN" />);

    expect(markup).toContain('Nothing is before the line yet.');
    expect(markup).not.toContain('Nothing is next.');
  });

  it('says the other section is empty when the line sits at the bottom', () => {
    const markup = renderToStaticMarkup(<ListBody shape={shape({ before: [todo('A')], toGo: 1 })} now={now} listKey="FERN" />);

    expect(markup).toContain('Nothing is next.');
    expect(markup).not.toContain('Nothing is before the line yet.');
  });
});


describe('<FocusButton>', () => {
  it('links to the top todo above the line', () => {
    const markup = renderToStaticMarkup(<FocusButton shape={shape({ before: [todo('A'), todo('B')], toGo: 2 })} listKey="FERN" />);

    expect(markup).toContain('href="/peck/lists/FERN/todos/A"');
    expect(markup).not.toContain('disabled');
  });

  it('is disabled and says why, with nothing above the line', () => {
    const markup = renderToStaticMarkup(<FocusButton shape={shape()} listKey="FERN" />);

    expect(markup).toContain('<button type="button" class="peck-focus-button" disabled="">Focus');
    expect(markup).toContain('nothing is above the line');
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
