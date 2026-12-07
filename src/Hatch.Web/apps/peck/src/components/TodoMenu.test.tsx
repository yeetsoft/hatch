import { renderToStaticMarkup } from 'react-dom/server';
import { describe, expect, it } from 'vitest';
import type { ShownTodo } from '../keep';
import { FILING_WORDS, todoActions } from '../lib/useTodoActions';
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
  tickets: [],
  comments: [],
  events: [],
  ...overrides,
});

const choices = (overrides: Partial<ShownTodo> = {}, copied = false) =>
  renderToStaticMarkup(
    <TodoMenuChoices actions={todoActions({ todo: todo(overrides), copied, drop: () => {}, reopen: () => {}, waitOnIt: () => {}, split: () => {}, copy: () => {} })} onChosen={() => {}} />,
  );

describe('<TodoMenu>', () => {
  it('is a button labelled More that opens a dialog, shut at first, with no sheet drawn', () => {
    const markup = renderToStaticMarkup(<TodoMenu actions={todoActions({ todo: todo(), copied: false, drop: () => {}, reopen: () => {}, waitOnIt: () => {}, split: () => {}, copy: () => {} })} />);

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

  it('offers Reopen for a done todo and for a dropped one, and not Drop, Wait on it or Split', () => {
    for (const state of ['done', 'dropped'] as const) {
      const markup = choices({ state });

      expect(markup).toContain('>Reopen</button>');
      expect(markup).not.toContain('Drop');
      expect(markup).not.toContain('Wait on it');
      expect(markup).not.toContain('Split');
    }
  });

  it('offers Wait on it and Split, on, for an open todo, between Drop and Copy link, in that order', () => {
    const markup = choices();

    expect(markup).toMatch(/<button type="button" class="peck-sheet-choice">Wait on it<\/button>/);
    expect(markup).toMatch(/<button type="button" class="peck-sheet-choice">Split<\/button>/);
    expect(markup.indexOf('>Drop<')).toBeLessThan(markup.indexOf('>Wait on it<'));
    expect(markup.indexOf('>Wait on it<')).toBeLessThan(markup.indexOf('>Split<'));
    expect(markup.indexOf('>Split<')).toBeLessThan(markup.indexOf('>Copy link<'));
  });

  it('offers Split for a todo made here, which has no key yet, since its make’s id names it', () => {
    expect(choices({ madeHere: true, key: 'local-1' })).toMatch(/<button type="button" class="peck-sheet-choice">Split<\/button>/);
  });

  it('offers Copy link, on, for a todo that has a key', () => {
    expect(choices()).toMatch(/<button type="button" class="peck-sheet-choice">Copy link<\/button>/);
    expect(choices()).not.toContain(NO_LINK_WORDS);
  });

  it('turns Copy link off for a todo made here, and says why in words a screen reader is given', () => {
    const markup = choices({ madeHere: true, key: 'local-1' });

    expect(markup).toMatch(/<button[^>]*disabled=""[^>]*aria-describedby="peck-todo-menu-why-copy-link"[^>]*>Copy link<\/button>/);
    expect(markup).toContain(`<p id="peck-todo-menu-why-copy-link" class="peck-todo-menu-why">${NO_LINK_WORDS}</p>`);
  });

  it('says Copied once it has, in the button and in a status for a screen reader', () => {
    const markup = choices({}, true);

    expect(markup).toContain('>Copied</button>');
    expect(markup).toContain('role="status">Link copied</p>');
  });
});

describe('todoActions', () => {
  const ids = (overrides: Partial<ShownTodo> = {}) => todoActions({ todo: todo(overrides), copied: false, drop: () => {}, reopen: () => {}, waitOnIt: () => {}, split: () => {}, copy: () => {} }).map((action) => action.id);

  it('lists Drop, Hatch it, Wait on it, Split, then Copy link, for an open todo', () => {
    expect(ids()).toEqual(['drop', 'hatch-it', 'wait-on-it', 'split', 'copy-link']);
  });

  it('lists Reopen in Drop’s place, and no Wait on it or Split, for a done or a dropped todo', () => {
    expect(ids({ state: 'done' })).toEqual(['reopen', 'copy-link']);
    expect(ids({ state: 'dropped' })).toEqual(['reopen', 'copy-link']);
  });

  it('runs what it was given, and keeps the sheet open only for Copy link', () => {
    const calls: string[] = [];
    const actions = todoActions({
      todo: todo(),
      copied: false,
      drop: () => calls.push('drop'),
      reopen: () => calls.push('reopen'),
      waitOnIt: () => calls.push('wait'),
      split: () => calls.push('split'),
      copy: () => calls.push('copy'),
    });
    actions.forEach((action) => action.run());

    expect(calls).toEqual(['drop', 'wait', 'split', 'copy']);
    expect(actions.map((action) => action.keepsOpen === true)).toEqual([false, false, false, false, true]);
  });

  const handOffActions = (overrides: Partial<ShownTodo> = {}, handOff: (opener?: HTMLElement | null) => void = () => {}) =>
    todoActions({ todo: todo(overrides), copied: false, drop: () => {}, reopen: () => {}, waitOnIt: () => {}, split: () => {}, copy: () => {}, canHandOff: true, handOff });

  it('lists Hand off last for an open todo in a list with somebody else in it', () => {
    const actions = handOffActions();

    expect(actions.map((action) => action.id)).toEqual(['drop', 'hatch-it', 'wait-on-it', 'split', 'copy-link', 'hand-off']);
    expect(actions[5].label).toBe('Hand off');
    expect(actions[5].disabledWhy).toBeUndefined();
  });

  it('leaves Hand off out, not off, with nobody else on the list', () => {
    expect(ids()).not.toContain('hand-off');
  });

  it('leaves Hand off out for a done todo and a dropped one, even with others on the list', () => {
    for (const state of ['done', 'dropped'] as const) {
      expect(handOffActions({ state }).map((action) => action.id)).toEqual(['reopen', 'copy-link']);
    }
  });

  it('gives Hand off the control pressed, so its sheet can give the focus back to it', () => {
    const opened: unknown[] = [];
    const button = {} as HTMLElement;
    handOffActions({}, (opener) => opened.push(opener))[5].run(button);

    expect(opened).toEqual([button]);
  });

  it('draws Hand off as a choice in the menu sheet', () => {
    expect(renderToStaticMarkup(<TodoMenuChoices actions={handOffActions()} onChosen={() => {}} />)).toContain('>Hand off</button>');
  });

  describe('Hatch it', () => {
    const hatchActions = (overrides: Partial<ShownTodo> = {}, hatchIt: (opener?: HTMLElement | null) => void = () => {}) =>
      todoActions({ todo: todo(overrides), copied: false, drop: () => {}, reopen: () => {}, waitOnIt: () => {}, split: () => {}, copy: () => {}, hatchIt });

    it('comes first where the todo needs a ticket, and right after Drop where it does not', () => {
      expect(hatchActions({ needsTicket: true }).map((action) => action.id)).toEqual(['hatch-it', 'drop', 'wait-on-it', 'split', 'copy-link']);
      expect(hatchActions({ needsTicket: false }).map((action) => action.id)).toEqual(['drop', 'hatch-it', 'wait-on-it', 'split', 'copy-link']);
    });

    it('is left out, not off, for a done todo and a dropped one, whether or not it needs a ticket', () => {
      for (const state of ['done', 'dropped'] as const) {
        for (const needsTicket of [true, false]) {
          expect(hatchActions({ state, needsTicket }).map((action) => action.id)).toEqual(['reopen', 'copy-link']);
        }
      }
    });

    it('is on for an open todo, and off with its reason while a ticket from it waits to file', () => {
      const find = (overrides: Partial<ShownTodo>) => hatchActions(overrides).find((action) => action.id === 'hatch-it')!;

      expect(find({}).label).toBe('Hatch it');
      expect(find({}).disabledWhy).toBeUndefined();
      expect(find({ filing: { project: 'GARDEN', type: 'epic' } }).disabledWhy).toBe(FILING_WORDS);
    });

    it('gives its sheet the control pressed, so the focus can go back to it', () => {
      const opened: unknown[] = [];
      const button = {} as HTMLElement;
      hatchActions({}, (opener) => opened.push(opener)).find((action) => action.id === 'hatch-it')!.run(button);

      expect(opened).toEqual([button]);
    });

    it('is drawn in the menu sheet, with its reason beside it while it is off', () => {
      const markup = renderToStaticMarkup(<TodoMenuChoices actions={hatchActions({ filing: { project: 'GARDEN', type: 'epic' } })} onChosen={() => {}} />);

      expect(markup).toMatch(/<button[^>]*disabled=""[^>]*>Hatch it<\/button>/);
      expect(markup).toContain(FILING_WORDS);
    });
  });

  it('gives Copy link its reason for a todo made here, and none for one with a key', () => {
    const copy = (overrides: Partial<ShownTodo>) =>
      todoActions({ todo: todo(overrides), copied: false, drop: () => {}, reopen: () => {}, waitOnIt: () => {}, split: () => {}, copy: () => {} }).find((action) => action.id === 'copy-link')!;

    expect(copy({ madeHere: true, key: 'local-1' }).disabledWhy).toBe(NO_LINK_WORDS);
    expect(copy({}).disabledWhy).toBeUndefined();
  });
});
