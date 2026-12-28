import { isValidElement, type ReactElement } from 'react';
import { renderToStaticMarkup } from 'react-dom/server';
import { describe, expect, it, vi } from 'vitest';
import type { ShownTodo } from '../keep';
import type { ClashField } from '../keep/changes';
import { FILING_WORDS, todoActions } from '../lib/useTodoActions';
import { ClientReportField } from './ClientReportField';
import { NeedsTicketField } from './NeedsTicketField';

// `renderMarkdown` wraps DOMPurify, which needs a real `window`: stood in for
// here, as `apps/hatch`'s own comment tests stand in for `lib/markdown.ts`.
// A script tag is stripped, the one piece of its real job worth asserting on
// without one.
vi.mock('../lib/renderMarkdown', () => ({
  renderMarkdown: (source: string) => source.replace(/<script[^>]*>.*?<\/script>/gi, ''),
}));

const { TodoBody, todoNoticeFor } = await import('./TodoPage');

const now = new Date('2026-12-05T12:00:00Z');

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

const bodyProps = (overrides: Partial<ShownTodo> = {}, extra: Partial<Parameters<typeof TodoBody>[0]> = {}): Parameters<typeof TodoBody>[0] => ({
  todo: todo(overrides),
  list: 'TODO',
  listName: 'Chores',
  members: [
    { personId: 'p1', name: 'Mary', role: 'owner' },
    { personId: 'p2', name: 'Theo', role: 'member' },
  ],
  askers: ['Theo', 'Ana'],
  names: ['TODO-3'],
  needsYou: new Set(),
  now,
  actions: [],
  comment: '',
  onCommentChange: () => {},
  onSend: () => {},
  onAsk: () => {},
  onEdit: () => {},
  onAssign: () => {},
  onTick: () => {},
  onReopen: () => {},
  onBack: () => {},
  ...extra,
});

const body = (overrides: Partial<ShownTodo> = {}, extra: Partial<Parameters<typeof TodoBody>[0]> = {}) =>
  renderToStaticMarkup(<TodoBody {...bodyProps(overrides, extra)} />);

describe('<TodoBody> a todo that was given', () => {
  const given = { by: { kind: 'person', id: 'p2', name: 'Theo' }, at: '2026-12-04T10:00:00Z', commentId: null };

  it('says who gave it and when, beneath the name in Who does it', () => {
    const markup = body({ assignee: { kind: 'person', id: 'p1', name: 'Mary' }, given }, { ownerName: 'Mary' });

    expect(markup).toContain('<p class="peck-todo-given">From Theo, ');
    expect(markup.indexOf('Who does it')).toBeLessThan(markup.indexOf('peck-todo-given'));
    expect(markup.indexOf('peck-todo-given')).toBeLessThan(markup.indexOf('>Talk<'));
  });

  it('says nothing of it for a todo nobody gave', () => {
    expect(body()).not.toContain('peck-todo-given');
  });

  it('shows Needs you on Who does it where somebody else changed it too', () => {
    const markup = body({}, { needsYou: new Set<ClashField>(['assignee']) });

    expect(markup.indexOf('Needs you')).toBeGreaterThan(markup.indexOf('Who does it'));
  });
});

describe('<TodoBody>', () => {
  it('draws the bar with the list’s name and the todo’s key, and the title', () => {
    const markup = body();

    expect(markup).toContain('<p class="peck-list-masthead-name">Chores</p>');
    expect(markup).toContain('<p class="peck-count peck-todo-key">TODO-3</p>');
    expect(markup).toContain('Buy seed');
  });

  it('shows no key for a todo made here, not yet sent', () => {
    const markup = body({ key: 'local-1', madeHere: true });

    expect(markup).not.toContain('peck-todo-key');
  });

  it('says there is no date, where there is none', () => {
    expect(body()).toContain('No date');
  });

  it('says a passed due date in words, not just by a class', () => {
    const markup = body({ dueAt: '2026-12-01' });

    expect(markup).toContain('Overdue');
  });

  it('is not overdue once it is closed, however old the date', () => {
    const markup = body({ dueAt: '2020-01-01', state: 'done', closedAt: '2026-12-05T10:00:00Z' });

    expect(markup).not.toContain('Overdue');
  });

  it('is not overdue for a date still ahead', () => {
    expect(body({ dueAt: '2026-12-31' })).not.toContain('Overdue');
  });

  it('says "You" for the owner, a name for anyone else, and "Nobody yet" for nobody', () => {
    expect(body({ assignee: { kind: 'person', id: 'p1', name: 'Mary' } }, { ownerName: 'Mary' })).toContain('Who does it: You. Change');
    expect(body({ assignee: { kind: 'person', id: 'p1', name: 'Theo' } }, { ownerName: 'Mary' })).toContain('Who does it: Theo. Change');
    expect(body()).toContain('Who does it: Nobody yet. Change');
  });

  it('says who asked, where from, and the day, with the quote set beneath', () => {
    const markup = body({
      askedBy: { name: 'Theo', personId: null },
      source: { kind: 'slack', quote: 'could you look at this?', link: null, name: null },
    });

    expect(markup).toContain('Theo');
    expect(markup).toMatch(/aria-checked="true"[^>]*>From Slack</);
    expect(markup).toContain('Added 1 Dec 2026');
    expect(markup).toContain('could you look at this?</textarea>');
  });

  it('shows the sentence for a named meeting or channel', () => {
    const meeting = body({ source: { kind: 'meeting', quote: null, link: null, name: 'Fernhill weekly' } });
    expect(meeting).toContain('From Fernhill weekly');

    const slack = body({ source: { kind: 'slack', quote: null, link: null, name: '#support' } });
    expect(slack).toContain('From #support on Slack');
  });

  it('links a web source so it opens in the browser, and never a link that is not http or https', () => {
    const web = body({ source: { kind: 'email', quote: null, link: 'https://example.test/mail/1', name: null } });
    expect(web).toContain('<a href="https://example.test/mail/1" target="_blank" rel="noopener noreferrer">');

    const other = body({ source: { kind: 'other', quote: null, link: 'javascript:alert(1)', name: null } });
    expect(other).not.toContain('href="javascript:');
  });

  it('says nobody said, with neither who asked nor where from', () => {
    expect(body()).toContain('Nobody said');
  });

  it('says which it is, and when, for a done or a dropped todo; nothing for an open one', () => {
    expect(body()).not.toContain('peck-todo-closed');

    const done = body({ state: 'done', closedAt: '2026-12-05T10:00:00Z' });
    expect(done).toContain('Done 5 Dec 2026');

    const dropped = body({
      state: 'dropped',
      closedAt: null,
      events: [{ id: 1, actor: 'Mary', kind: 'status_changed', payload: { state: 'dropped' }, at: '2026-12-04T09:00:00Z' }],
    });
    expect(dropped).toContain('Dropped 4 Dec 2026');
  });

  it('lists comments oldest first, each rendered through the sanitizer, never raw', () => {
    const markup = body({
      comments: [
        { id: 1, author: 'Mary', body: 'first', kind: '', createdAt: '2026-12-01T09:00:00Z' },
        { id: 2, author: 'Theo', body: 'hi<script>alert(1)</script>there', kind: '', createdAt: '2026-12-02T09:00:00Z' },
      ],
    });

    expect(markup.indexOf('first')).toBeLessThan(markup.indexOf('hithere'));
    expect(markup).not.toContain('<script');
  });

  it('says how many times it was asked once it was asked again, and nothing before', () => {
    const again = { id: 3, author: 'Mary', body: 'Asked again by Dana.', kind: 'repeat', createdAt: '2026-12-03T09:00:00Z' };

    expect(body()).not.toContain('Asked 1 times');
    expect(body({ comments: [{ id: 1, author: 'Mary', body: 'hi', kind: '', createdAt: '2026-12-02T09:00:00Z' }] })).not.toMatch(/Asked d+ times/);
    const markup = body({ comments: [again, { ...again, id: 4 }] });
    expect(markup).toContain('Asked 3 times');
    expect(markup.indexOf('Added 1 Dec 2026')).toBeLessThan(markup.indexOf('Asked 3 times'));
  });

  it('marks a repeat-ask comment "Asked again" over its body, and a plain one not', () => {
    const markup = body({
      comments: [
        { id: 1, author: 'Mary', body: 'plain words', kind: '', createdAt: '2026-12-02T09:00:00Z' },
        { id: 2, author: 'Mary', body: 'Asked again by Dana.', kind: 'repeat', createdAt: '2026-12-03T09:00:00Z' },
      ],
    });

    expect(markup.match(/peck-todo-comment-again/g)).toHaveLength(1);
    expect(markup.indexOf('peck-todo-comment-again')).toBeLessThan(markup.indexOf('Asked again by Dana.'));
    expect(markup.indexOf('peck-todo-comment-again')).toBeGreaterThan(markup.indexOf('plain words'));
  });

  it('says nothing was said yet, with no comments', () => {
    expect(body()).toContain('Nothing said yet.');
  });

  it('shows the trail newest first, shut inside a details', () => {
    const markup = body({
      events: [
        { id: 1, actor: 'Mary', kind: 'created', payload: null, at: '2026-12-01T09:00:00Z' },
        { id: 2, actor: 'Mary', kind: 'retitled', payload: { from: 'a', to: 'Buy seed' }, at: '2026-12-02T09:00:00Z' },
      ],
    });

    expect(markup).toContain('<details class="peck-todo-trail">');
    expect(markup.indexOf('renamed')).toBeLessThan(markup.indexOf('added it'));
  });

  it('disables Send with nothing typed, and not once there is', () => {
    expect(body({}, { comment: '' })).toContain('<button type="submit" class="peck-comment-send" disabled="">Send</button>');
    expect(body({}, { comment: '  ' })).toContain('disabled=""');
    expect(body({}, { comment: 'on it' })).not.toContain('disabled');
  });
});

describe('<TodoBody> the bar’s agent button', () => {
  const agent = { id: 'k1', name: 'Barn Helper' };

  it('reads Comment alone with no agent, and has one button', () => {
    const markup = body();

    expect(markup).toContain('placeholder="Comment"');
    expect(markup).toContain('aria-label="Comment"');
    expect(markup).not.toContain('peck-comment-ask"');
  });

  it('reads Comment, or ask your agent, and adds a second 44px button named for a screen reader, where there is an agent', () => {
    const markup = body({}, { agent });

    expect(markup).toContain('placeholder="Comment, or ask your agent"');
    expect(markup).toContain('aria-label="Comment, or ask your agent"');
    expect(markup).toMatch(/<button[^>]*class="peck-comment-ask"[^>]*aria-label="Ask your agent"[^>]*title="Ask your agent"/);
    expect(markup).toContain('peck-agent-mark');
  });

  it('says No signal beside the button where there is none, and nothing where there is', () => {
    expect(body({}, { agent, noSignal: true })).toContain('No signal. Your agent is told when this phone has signal.');
    expect(body({}, { agent, noSignal: false })).not.toContain('No signal');
    expect(body({}, { agent: null, noSignal: true })).not.toContain('No signal');
  });
});

describe('<TodoBody> Hatch another', () => {
  const ticket = { key: 'HA-12', title: 'Fix the gate', column: 'In Progress', landed: false, waits: false };
  const another = (overrides: Partial<ShownTodo> = {}) => {
    const shown = todo({ tickets: [ticket], ...overrides });
    const actions = todoActions({ todo: shown, copied: false, drop: () => {}, reopen: () => {}, waitOnIt: () => {}, split: () => {}, copy: () => {}, hatchIt: () => {} });
    return renderToStaticMarkup(<TodoBody {...bodyProps({ tickets: [ticket], ...overrides }, { actions })} />);
  };

  it('is offered under the cards for an open todo that already has a ticket', () => {
    const markup = another();

    expect(markup).toMatch(/<button type="button" class="peck-hatchit-another">Hatch another<\/button>/);
    expect(markup.indexOf('peck-ticket-cards')).toBeLessThan(markup.indexOf('Hatch another'));
    expect(markup.indexOf('Hatch another')).toBeLessThan(markup.indexOf('>Talk<'));
  });

  it('is off, with the same reason the menu gives, while a ticket from the todo waits to file', () => {
    const markup = another({ filing: { project: 'GARDEN', type: 'epic' } });

    expect(markup).toMatch(/<button[^>]*class="peck-hatchit-another"[^>]*disabled=""[^>]*>Hatch another<\/button>/);
    expect(markup).toContain(FILING_WORDS);
  });

  it('is not offered for a done todo or a dropped one', () => {
    for (const state of ['done', 'dropped'] as const) expect(another({ state })).not.toContain('Hatch another');
  });

  it('is not offered where the page was given no way to hatch', () => {
    expect(body({ tickets: [ticket] })).not.toContain('Hatch another');
  });
});

describe('<TodoBody> In Hatch', () => {
  const ticket = { key: 'HA-12', title: 'Fix the gate', column: 'In Progress', landed: false, waits: true };

  it('draws no section for a todo with no ticket', () => {
    expect(body()).not.toContain('In Hatch');
  });

  it('draws a card for each ticket, between Who does it and Talk', () => {
    const markup = body({ tickets: [ticket, { ...ticket, key: 'HA-13', title: 'Mend the fence', column: 'To Do' }] });

    expect(markup).toContain('In Hatch');
    expect(markup.match(/peck-ticket-card"/g)).toHaveLength(2);
    expect(markup.indexOf('Who does it')).toBeLessThan(markup.indexOf('In Hatch'));
    expect(markup.indexOf('In Hatch')).toBeLessThan(markup.indexOf('>Talk<'));
    expect(markup).toContain('Mend the fence');
  });

  it('links each key to the ticket on the board, in a new tab', () => {
    const markup = body({ tickets: [ticket] });

    expect(markup).toContain('href="/issues/HA-12"');
    expect(markup).toContain('target="_blank"');
  });

  it('gives a ticket the reader may not see no link and no title', () => {
    const markup = body({ tickets: [{ key: '', title: '', column: '', landed: true, waits: true }] });

    expect(markup).toContain('outside your scope');
    expect(markup).toContain('landed');
    expect(markup).not.toContain('href="/issues/');
  });

  it('says when it was heard with no signal only', () => {
    const asOf = Date.parse('2026-12-05T09:14:00Z');

    expect(body({ tickets: [ticket] }, { asOf, noSignal: true })).toContain('as of');
    expect(body({ tickets: [ticket] }, { asOf, noSignal: false })).not.toContain('as of');
  });

  describe('the buttons', () => {
    const stop = (markup: string) => markup.includes('Stop waiting<span class="peck-sr-only"> on HA-12</span>');
    const waitOn = (markup: string) => markup.includes('>Wait on it<');

    it('offers Stop waiting, named for the ticket, on a ticket the todo waits on', () => {
      const markup = body({ tickets: [ticket] });

      expect(stop(markup)).toBe(true);
      expect(waitOn(markup)).toBe(false);
    });

    it('says the todo stays off the list under a ticket it waits on that has not landed', () => {
      expect(body({ tickets: [ticket] })).toContain('The todo stays off the list until the ticket lands, then comes back to the inbox.');
      expect(body({ tickets: [{ ...ticket, waits: false }] })).not.toContain('stays off the list');
      expect(body({ tickets: [{ ...ticket, landed: true }] })).not.toContain('stays off the list');
    });

    it('offers Wait on it on a linked, unlanded ticket the todo does not wait on', () => {
      const markup = body({ tickets: [{ ...ticket, waits: false, linked: true }] });

      expect(waitOn(markup)).toBe(true);
      expect(stop(markup)).toBe(false);
    });

    it('offers nothing on a ticket that has landed with no wait on it', () => {
      const markup = body({ tickets: [{ ...ticket, waits: false, landed: true }] });

      expect(waitOn(markup)).toBe(false);
      expect(stop(markup)).toBe(false);
    });

    it('offers nothing to a done or dropped todo', () => {
      for (const state of ['done', 'dropped'] as const) {
        const markup = body({ state, tickets: [ticket, { ...ticket, key: 'HA-13', waits: false }] });

        expect(markup).not.toContain('peck-ticket-card-action');
        expect(markup).not.toContain('stays off the list');
      }
    });

    it('offers nothing on a ticket the reader may not see', () => {
      expect(body({ tickets: [{ key: '', title: '', column: '', landed: false, waits: true }] })).not.toContain('peck-ticket-card-action');
    });

    it('asks the todo’s own handlers, with the ticket pressed', () => {
      const onWait = vi.fn();
      const onStopWaiting = vi.fn();
      const tree = TodoBody(bodyProps({ tickets: [ticket, { ...ticket, key: 'HA-13', waits: false }] }, { onWait, onStopWaiting }));
      const buttons: ReactElement[] = [];
      const walk = (node: unknown): void => {
        if (Array.isArray(node)) return node.forEach(walk);
        if (!isValidElement(node)) return;
        const props = node.props as { className?: string; children?: unknown; onWait?: () => void; onStopWaiting?: () => void };
        if (props.onWait && props.onStopWaiting) {
          props.onStopWaiting();
          props.onWait();
          buttons.push(node);
        }
        walk(props.children);
      };
      walk(tree);

      expect(buttons).toHaveLength(2);
      expect(onStopWaiting).toHaveBeenCalledWith('HA-12');
      expect(onWait).toHaveBeenCalledWith(expect.objectContaining({ key: 'HA-13' }));
    });
  });

  describe('the bar', () => {
    const placed = { ...ticket, column: 'In Review', place: 6, places: 8 };
    const segments = (markup: string) => markup.match(/<span class="peck-ticket-bar-segment[^"]*"><\/span>/g) ?? [];

    it('draws one segment for each column, filled up to the ticket’s, with the place in words', () => {
      const markup = body({ tickets: [placed] });
      const all = segments(markup);

      expect(all).toHaveLength(8);
      expect(all.filter((s) => s.includes('--filled'))).toHaveLength(6);
      expect(all.slice(0, 6).every((s) => s.includes('--filled'))).toBe(true);
      expect(markup).toContain('role="img" aria-label="In Review, 6 of 8"');
      expect(markup.indexOf('Fix the gate')).toBeLessThan(markup.indexOf('peck-ticket-bar'));
    });

    it('fills every segment for a ticket in a terminal column', () => {
      const markup = body({ tickets: [{ ...placed, column: 'Done', landed: true, place: 8 }] });

      expect(segments(markup).filter((s) => s.includes('--filled'))).toHaveLength(8);
      expect(markup).toContain('aria-label="Done, 8 of 8"');
    });

    it('fills none and says shelved for a ticket in a deferred column', () => {
      const markup = body({ tickets: [{ ...placed, column: 'Parked', landed: true, place: 0 }] });

      expect(segments(markup)).toHaveLength(8);
      expect(markup).not.toContain('--filled');
      expect(markup).toContain('aria-label="Parked, shelved"');
      expect(markup).toContain('Shelved');
    });

    it('draws no bar for a ticket the reader may not see, nor for a copy kept without the count', () => {
      expect(body({ tickets: [{ key: '', title: '', column: '', landed: true, waits: true, place: 0, places: 0 }] })).not.toContain('peck-ticket-bar');
      expect(body({ tickets: [ticket] })).not.toContain('peck-ticket-bar');
    });

    it('still says as of with no signal, beside the bar', () => {
      const markup = body({ tickets: [placed] }, { asOf: Date.parse('2026-12-05T09:14:00Z'), noSignal: true });

      expect(markup).toContain('peck-ticket-bar');
      expect(markup).toContain('as of');
    });
  });
});

describe('<TodoBody> closing', () => {
  const egg = (markup: string) => markup.match(/<button[^>]*role="checkbox"[^>]*>/)?.[0] ?? '';

  it('draws the egg as the row’s checkbox, large, empty for an open todo', () => {
    expect(egg(body())).toContain('aria-checked="false"');
    expect(egg(body())).toContain('aria-label="Done: Buy seed"');
    expect(egg(body())).toContain('peck-tick--large');
    expect(egg(body())).not.toContain('disabled');
  });

  it('draws it ticked for a done todo, still on, to untick', () => {
    const done = body({ state: 'done', closedAt: '2026-12-05T10:00:00Z' });

    expect(egg(done)).toContain('aria-checked="true"');
    expect(egg(done)).not.toContain('disabled');
  });

  it('turns the egg off for a dropped todo and says what to use instead', () => {
    const dropped = egg(body({ state: 'dropped' }));

    expect(dropped).toContain('disabled=""');
    expect(dropped).toContain('aria-label="Dropped: use Reopen in the menu"');
    expect(dropped).toContain('aria-checked="false"');
  });

  it('gives the top bar a More button that opens a dialog', () => {
    expect(body()).toMatch(/<button[^>]*class="peck-todo-more"[^>]*aria-label="More"[^>]*aria-haspopup="dialog"[^>]*aria-expanded="false"/);
  });

  it('says it is dropped at once, for a todo dropped here, from the time it was dropped', () => {
    const markup = body({ state: 'dropped', closedAt: '2026-12-05T10:00:00Z', closedHere: true });

    expect(markup).toContain('Dropped 5 Dec 2026');
  });

  it('says Needs you beside the egg for a clash over its state, after the egg and before the title', () => {
    const markup = body({}, { needsYou: new Set<ClashField>(['state']) });

    expect(markup).toContain('Needs you: its state. Open');
    expect(markup.indexOf('Needs you: its state')).toBeLessThan(markup.indexOf('peck-todo-title'));
    expect(markup.indexOf('role="checkbox"')).toBeLessThan(markup.indexOf('Needs you: its state'));
  });
});

describe('<TodoBody> editing', () => {
  it('says Needs you on the field with a clash, and on no other', () => {
    const markup = body({}, { needsYou: new Set<ClashField>(['source']) });

    expect(markup.match(/Needs you: /g)).toHaveLength(1);
    expect(markup).toContain('Needs you: where it came from. Open');
  });

  it('says it for each field that has one, the title too', () => {
    const markup = body({}, { needsYou: new Set<ClashField>(['title', 'dueAt', 'askedBy']) });

    expect(markup).toContain('Needs you: the title. Open');
    expect(markup).toContain('Needs you: the due date. Open');
    expect(markup).toContain('Needs you: who asked. Open');
  });

  it('says nothing with no clash waiting', () => {
    expect(body()).not.toContain('Needs you');
  });

  it('has no Save button and no edit mode: only the comment bar submits', () => {
    const markup = body();

    expect(markup).not.toMatch(/>Save</);
    expect(markup.match(/type="submit"/g)).toHaveLength(1);
  });

  it('gives every control a label a screen reader says, and none an empty name', () => {
    const markup = body({ dueAt: '2026-12-31', askedBy: { name: 'Theo', personId: null } });

    for (const label of ['Title: Buy seed. Edit', 'Asked by: Theo. Change', 'Where it came from', 'Who does it: Nobody yet. Change']) {
      expect(markup).toContain(label);
    }
    expect(markup).toContain('aria-label="Due: ');
  });
});

describe('Needs a ticket on a todo’s page', () => {
  it('is a row of its own, reading No until it is set and Yes after', () => {
    expect(body()).toContain('Needs a ticket');
    expect(body()).toContain('aria-label="Needs a ticket: no. Change"');
    expect(body({ needsTicket: true })).toContain('aria-label="Needs a ticket: yes. Change"');
  });

  it('edits in place: a tap asks for the flipped value as an edit, once', () => {
    const onEdit = vi.fn();
    const find = (node: unknown): ReactElement<{ needsTicket: boolean; onSave: (to: boolean) => void }> | null => {
      if (!isValidElement(node)) return null;
      if (node.type === NeedsTicketField) return node as never;
      const children = (node.props as { children?: unknown }).children;
      for (const child of Array.isArray(children) ? children : [children]) {
        const found = find(child);
        if (found) return found;
      }
      return null;
    };
    const tree = TodoBody({ ...bodyProps(), onEdit });

    const field = find(tree);

    expect(field?.props.needsTicket).toBe(false);
    field?.props.onSave(!field.props.needsTicket);
    expect(onEdit).toHaveBeenCalledTimes(1);
    expect(onEdit).toHaveBeenCalledWith({ needsTicket: { to: true } });
  });
});

describe('The client’s report on a todo’s page', () => {
  const find = (node: unknown): ReactElement<{ leftOut: boolean; onSave: (to: boolean) => void }> | null => {
    if (!isValidElement(node)) return null;
    if (node.type === ClientReportField) return node as never;
    const children = (node.props as { children?: unknown }).children;
    for (const child of Array.isArray(children) ? children : [children]) {
      const found = find(child);
      if (found) return found;
    }
    return null;
  };

  it('is a row of its own after Needs a ticket, reading Included until it is left out', () => {
    const markup = body();

    expect(markup).toContain('<p class="peck-label">Client&#x27;s report</p>');
    expect(markup.indexOf('Needs a ticket')).toBeLessThan(markup.indexOf('Client&#x27;s report'));
    expect(markup.indexOf('Client&#x27;s report')).toBeLessThan(markup.indexOf('Who does it'));
    expect(markup).toContain('>Included<');
    expect(body({ leftOutOfReport: false })).toContain('>Included<');
    expect(body({ leftOutOfReport: true })).toContain('>Left out<');
  });

  it('edits in place: a tap asks for the opposite of what is shown as an edit, once', () => {
    for (const shown of [undefined, false, true]) {
      const onEdit = vi.fn();
      const field = find(TodoBody({ ...bodyProps({ leftOutOfReport: shown }), onEdit }));

      expect(field?.props.leftOut).toBe(shown === true);
      field?.props.onSave(!field.props.leftOut);
      expect(onEdit).toHaveBeenCalledTimes(1);
      expect(onEdit).toHaveBeenCalledWith({ leftOutOfReport: { to: shown !== true } });
    }
  });

  it('says Needs you where somebody else changed it too', () => {
    const markup = body({}, { needsYou: new Set<ClashField>(['leftOutOfReport']) });

    expect(markup).toContain('Needs you: its place in the client&#x27;s report. Open');
  });
});

describe('todoNoticeFor', () => {
  it('names the ref in a plain sentence', () => {
    expect(todoNoticeFor('TODO-404')).toContain('TODO-404');
  });
});

describe('<TodoBody> Focus', () => {
  it('links an open todo to Focus on it', () => {
    expect(body()).toMatch(/<a class="peck-focus-button" href="\/peck\/lists\/TODO\/focus\/TODO-3">Focus<\/a>/);
  });

  it('turns Focus off for a done or a dropped todo, and says why', () => {
    for (const state of ['done', 'dropped'] as const) {
      const markup = body({ state });

      expect(markup).toContain('<button type="button" class="peck-focus-button" disabled="">Focus');
      expect(markup).toContain('only an open todo can be focused on');
      expect(markup).not.toContain('/focus/');
    }
  });
});

describe('<TodoBody> Time', () => {
  const mary = { personId: 'p1', name: 'Mary', countedSeconds: 2460 };
  const theo = { personId: 'p2', name: 'Theo', countedSeconds: 300 };

  it('shows no row for a todo with no time, or for a copy kept before time was sent', () => {
    expect(body()).not.toContain('>Time<');
    expect(body({ countedSeconds: 0, countedByPerson: [] })).not.toContain('>Time<');
    expect(body({ countedSeconds: undefined, countedByPerson: undefined })).not.toContain('peck-todo-time');
  });

  it('shows the total alone, with no list, where one person has the time', () => {
    const markup = body({ countedSeconds: 2460, countedByPerson: [mary] });

    expect(markup).toContain('>Time<');
    expect(markup).toContain('<p class="peck-count peck-todo-time">41 min</p>');
    expect(markup).not.toContain('peck-todo-time-shares');
  });

  it('shows the total and each share, shut at first, where two people have time', () => {
    const markup = body({ countedSeconds: 2760, countedByPerson: [mary, theo] }, { ownerName: 'Mary' });

    expect(markup).toContain('<details class="peck-todo-time-shares"><summary class="peck-count">46 min</summary>');
    expect(markup).not.toContain('<details open');
    expect(markup).toContain('<span>You</span><span class="peck-count">41 min</span>');
    expect(markup).toContain('<span>Theo</span><span class="peck-count">5 min</span>');
    expect(markup.indexOf('>You<')).toBeLessThan(markup.indexOf('>Theo<'));
  });

  it('calls a person who is gone by a plain phrase', () => {
    const markup = body({ countedSeconds: 2760, countedByPerson: [mary, { ...theo, name: null }] });

    expect(markup).toContain('Someone who has left');
  });

  it('sits between Who does it and In Hatch, with no Needs you of its own', () => {
    const markup = body({ countedSeconds: 60, countedByPerson: [], tickets: [{ key: 'HA-1', title: 'T', column: 'To Do', landed: false, waits: false }] }, { needsYou: new Set<ClashField>(['dueAt']) });

    expect(markup.indexOf('Who does it')).toBeLessThan(markup.indexOf('>Time<'));
    expect(markup.indexOf('>Time<')).toBeLessThan(markup.indexOf('In Hatch'));
    expect(markup.match(/Needs you/g)).toHaveLength(1);
  });
});

describe('<TodoBody> an agent’s draft', () => {
  const at = '2026-12-05T09:00:00Z';
  const drafted = {
    comments: [{ id: 4, author: 'mary-agent', body: 'Hi Dana, it ships today.', kind: 'draft', createdAt: at }],
    events: [{ id: 1, actor: 'mary-agent', kind: 'assignee_changed', payload: { to: { kind: 'person', id: 'p1', name: 'Mary' } }, at }],
    given: { by: { kind: 'key', id: 'k1', name: 'mary-agent' }, at, commentId: 4 },
  };

  it('is a card in Talk, with no author line of its own', () => {
    const markup = body(drafted, { ownerName: 'Mary' });
    const talk = markup.slice(markup.indexOf('>Talk<'), markup.indexOf('What happened'));

    expect(talk).toContain('<li class="peck-todo-comment peck-todo-comment--draft"><div class="peck-draft">');
    expect(talk).toContain('Draft from your agent · not sent');
    expect(talk).toContain('Hi Dana, it ships today.');
    expect(talk).not.toContain('peck-todo-comment-meta');
  });

  it('names whose agent to another member, on the card and in Who does it', () => {
    const markup = body(drafted, { ownerName: 'Theo' });

    expect(markup).toContain('Draft from Mary’s agent · not sent');
    expect(markup).toContain('<p class="peck-todo-given">Draft from Mary’s agent, ');
  });
});

describe('<TodoBody> the way back to the board', () => {
  it('carries the Hatch mark at 20 between Back and the list name', () => {
    const markup = body();
    const back = markup.indexOf('peck-todo-back');
    const hatch = markup.indexOf('href="/" class="peck-hatch-entry" aria-label="Hatch" title="Hatch"');

    expect(back).toBeGreaterThanOrEqual(0);
    expect(hatch).toBeGreaterThan(back);
    expect(markup.indexOf('peck-todo-masthead-text')).toBeGreaterThan(hatch);
    expect(markup).toMatch(/class="peck-hatch-entry"[^>]*><svg[^>]*width="20" height="20"/);
  });
});
