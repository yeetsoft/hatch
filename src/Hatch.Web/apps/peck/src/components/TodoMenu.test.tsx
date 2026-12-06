import { renderToStaticMarkup } from 'react-dom/server';
import { describe, expect, it } from 'vitest';
import type { ShownTodo } from '../keep';
import { NO_LINK_WORDS, TodoMenu, TodoMenuChoices } from './TodoMenu';

const todo = (overrides: Partial<ShownTodo> = {}): ShownTodo => ({
  key: 'TODO-3',
  title: 'Buy seed',
  state: 'open',
  inInbox: false,
  askedBy: null,
  source: null,
  dueAt: null,
  assignee: null,
  createdAt: '2026-12-01T09:00:00Z',
  closedAt: null,
  linkedTicket: null,
  comments: [],
  events: [],
  ...overrides,
});

const choices = (overrides: Partial<ShownTodo> = {}, copied = false) =>
  renderToStaticMarkup(<TodoMenuChoices todo={todo(overrides)} copied={copied} onDrop={() => {}} onReopen={() => {}} onCopy={() => {}} />);

describe('<TodoMenu>', () => {
  it('is a button labelled More that opens a dialog, shut at first, with no sheet drawn', () => {
    const markup = renderToStaticMarkup(<TodoMenu todo={todo()} list="TODO" onDrop={() => {}} onReopen={() => {}} />);

    expect(markup).toMatch(/<button[^>]*aria-label="More"[^>]*aria-haspopup="dialog"[^>]*aria-expanded="false"/);
    expect(markup).not.toContain('<dialog');
  });
});

describe('<TodoMenuChoices>', () => {
  it('offers Drop for an open todo, and not Reopen', () => {
    const markup = choices();

    expect(markup).toContain('>Drop</button>');
    expect(markup).not.toContain('Reopen');
  });

  it('offers Reopen for a done todo and for a dropped one, and not Drop', () => {
    for (const state of ['done', 'dropped'] as const) {
      const markup = choices({ state });

      expect(markup).toContain('>Reopen</button>');
      expect(markup).not.toContain('Drop');
    }
  });

  it('offers Copy link, on, for a todo that has a key', () => {
    expect(choices()).toMatch(/<button type="button" class="peck-sheet-choice">Copy link<\/button>/);
    expect(choices()).not.toContain(NO_LINK_WORDS);
  });

  it('turns Copy link off for a todo made here, and says why in words a screen reader is given', () => {
    const markup = choices({ madeHere: true, key: 'local-1' });

    expect(markup).toMatch(/<button[^>]*disabled=""[^>]*aria-describedby="peck-todo-menu-why"[^>]*>Copy link<\/button>/);
    expect(markup).toContain(`<p id="peck-todo-menu-why" class="peck-todo-menu-why">${NO_LINK_WORDS}</p>`);
  });

  it('says Copied once it has, in the button and in a status for a screen reader', () => {
    const markup = choices({}, true);

    expect(markup).toContain('>Copied</button>');
    expect(markup).toContain('role="status">Link copied</p>');
  });
});
