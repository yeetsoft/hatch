import { describe, expect, it } from 'vitest';
import type { Aside, QueuedChange, WireChange } from './changes';
import { isWaiting } from '../lib/ticketLinks';
import { lay } from './overlay';
import { full, todo } from './testKit';
import type { ListFull, ShownList } from './types';

/** What each change does to the copy: the rules Hatch's routes keep, followed on the phone. */

const AT = Date.UTC(2026, 11, 5, 9, 14);

const queue = (...changes: WireChange[]): QueuedChange[] =>
  changes.map((change, index) => ({ list: 'AAA', ...change, seq: index + 1, id: `id-${index + 1}`, madeAt: AT + index }));

/** One in the inbox, three placed, and the today line under the second of those. */
function aList(): ListFull {
  return {
    ...full('AAA', 'a1'),
    open: [{ ...todo('AAA-4', 'Inbox'), inInbox: true }, todo('AAA-1', 'One'), todo('AAA-2', 'Two'), todo('AAA-3', 'Three')],
    todayAfterKey: 'AAA-2',
  };
}

const laid = (...changes: WireChange[]) => lay(aList(), queue(...changes), [], { kind: 'person', name: 'Mary' });

const order = (shown: ShownList['full']) => shown.open.map((one) => one.title);

const place = (key: string, above: string[], below: string[]): WireChange => ({ kind: 'place', todo: key, above, below });

describe('a place in the rank', () => {
  it('goes after the nearest above that is still open and placed', () => {
    expect(order(laid(place('AAA-1', ['gone', 'AAA-4', 'AAA-3', 'AAA-2'], ['AAA-2'])))).toEqual(['Inbox', 'Two', 'Three', 'One']);
  });

  it('else before the nearest below', () => {
    expect(order(laid(place('AAA-3', ['gone'], ['AAA-4', 'AAA-1'])))).toEqual(['Inbox', 'Three', 'One', 'Two']);
  });

  it('else at the top', () => {
    expect(order(laid(place('AAA-2', ['gone'], [])))).toEqual(['Two', 'Inbox', 'One', 'Three']);
  });

  it('takes a todo out of the inbox', () => {
    const shown = laid(place('AAA-4', ['AAA-1'], []));

    expect(order(shown)).toEqual(['One', 'Inbox', 'Two', 'Three']);
    expect(shown.open[1].inInbox).toBe(false);
  });

  it('leaves the today line where it was when its own todo is moved', () => {
    expect(laid(place('AAA-2', ['AAA-3'], [])).todayAfterKey).toBe('AAA-1');
  });
});

describe('filing a ticket', () => {
  const file = (key: string): WireChange => ({ kind: 'file', todo: key, project: 'HA', type: 'story', title: 'Mend the gate', description: 'Hinge first.' });
  const find = (shown: ShownList['full'], key: string) => shown.open.find((one) => one.key === key)!;

  it.each([
    ['a placed todo', 'AAA-1'],
    ['a todo in the inbox', 'AAA-4'],
  ])('puts the filing on %s, and says it no longer needs a ticket', (_, key) => {
    const row = find(laid(file(key)), key);

    expect(row.filing).toEqual({ project: 'HA', type: 'story', title: 'Mend the gate', description: 'Hinge first.' });
    expect(row.needsTicket).toBe(false);
    expect(isWaiting(row)).toBe(true);
  });

  it('leaves a todo with no change waiting as it was', () => {
    const row = find(laid(), 'AAA-1');

    expect(row).not.toHaveProperty('filing');
    expect(row).not.toHaveProperty('needsTicket');
    expect(isWaiting(row)).toBe(false);
  });

  it('leaves a filing Hatch refused out, so the todo is as it stood and needs a ticket again', () => {
    const [refusedFile] = queue(file('AAA-1'));
    const base = aList();
    const needing = { ...base, open: base.open.map((one) => (one.key === 'AAA-1' ? { ...one, needsTicket: true } : one)) };

    const shown = lay(needing, [], [{ id: refusedFile.id, seq: 1, change: refusedFile, why: { kind: 'refused', reason: 'No such project.' }, at: AT }], undefined);

    const row = find(shown, 'AAA-1');
    expect(row).not.toHaveProperty('filing');
    expect(row.needsTicket).toBe(true);
    expect(isWaiting(row)).toBe(false);
  });

  it('carries no description where none was sent', () => {
    const row = find(laid({ kind: 'file', todo: 'AAA-1', project: 'HA', type: 'story', title: 'Mend the gate' }), 'AAA-1');

    expect(row.filing).toEqual({ project: 'HA', type: 'story', title: 'Mend the gate' });
  });
});

describe('closing and reopening', () => {
  const state = (key: string, to: 'open' | 'done' | 'dropped', more: { afterKey?: string; beforeKey?: string } = {}): WireChange => ({
    kind: 'state',
    todo: key,
    state: to,
    ...more,
  });

  it('puts the newest closed first', () => {
    const shown = laid(state('AAA-1', 'done'), state('AAA-3', 'dropped'));

    expect(shown.closed.map((one) => one.title)).toEqual(['Three', 'One', 'Done long ago']);
  });

  it('marks a todo closed on this phone as closed here, at the time of the change, and clears it when the todo reopens', () => {
    const closed = laid(state('AAA-1', 'done'));

    expect(closed.closed[0]).toMatchObject({ key: 'AAA-1', closedHere: true, closedAt: new Date(AT).toISOString() });
    // One that was closed long ago is nobody's tick on this phone.
    expect(closed.closed[1]).not.toHaveProperty('closedHere');

    const reopened = laid(state('AAA-1', 'done'), state('AAA-1', 'open', { beforeKey: 'AAA-2' }));
    expect(reopened.open.find((one) => one.key === 'AAA-1')).not.toHaveProperty('closedHere');
  });

  it('steps the today line up past a todo that closes, and off the top where nothing is above', () => {
    expect(laid(state('AAA-2', 'done')).todayAfterKey).toBe('AAA-1');
    expect(laid(state('AAA-2', 'done'), state('AAA-1', 'done')).todayAfterKey).toBeNull();
  });

  it('reopens after the todo named above, placed', () => {
    const shown = laid(state('AAA-99', 'open', { afterKey: 'AAA-1', beforeKey: 'AAA-2' }));

    expect(order(shown)).toEqual(['Inbox', 'One', 'Done long ago', 'Two', 'Three']);
    expect(shown.open[2]).toMatchObject({ state: 'open', inInbox: false, closedAt: null });
    expect(shown.closed).toEqual([]);
  });

  it('else before the one named below', () => {
    expect(order(laid(state('AAA-99', 'open', { afterKey: 'gone', beforeKey: 'AAA-3' })))).toEqual(['Inbox', 'One', 'Two', 'Done long ago', 'Three']);
  });

  it('else into the inbox, at the top', () => {
    const shown = laid(state('AAA-99', 'open'));

    expect(order(shown)[0]).toBe('Done long ago');
    expect(shown.open[0].inInbox).toBe(true);
  });

  it('does nothing for the state the todo is in', () => {
    expect(laid(state('AAA-1', 'open'))).toEqual(aList());
  });
});

describe('an edit', () => {
  it('clears a due date, who asked and where from', () => {
    const shown = laid(
      { kind: 'edit', todo: 'AAA-1', fields: { dueAt: { to: '2026-12-24' } } },
      { kind: 'edit', todo: 'AAA-1', fields: { dueAt: { to: '' }, askedBy: { to: {} }, source: { to: {} } } },
    );

    expect(shown.open[1]).toMatchObject({ dueAt: null, askedBy: null, source: null });
  });

  it('lays the needs-a-ticket flag over the todo, on and off', () => {
    const on = laid({ kind: 'edit', todo: 'AAA-1', fields: { needsTicket: { to: true } } });
    expect(on.open[1]).toMatchObject({ needsTicket: true });

    const off = laid(
      { kind: 'edit', todo: 'AAA-1', fields: { needsTicket: { to: true } } },
      { kind: 'edit', todo: 'AAA-1', fields: { needsTicket: { to: false } } },
    );
    expect(off.open[1]).toMatchObject({ needsTicket: false });
  });

  it('lays the flag that leaves it out of the client’s report over the todo at once, on and off', () => {
    const on = laid({ kind: 'edit', todo: 'AAA-1', fields: { leftOutOfReport: { was: false, to: true } } });
    expect(on.open[1]).toMatchObject({ leftOutOfReport: true });

    const off = laid(
      { kind: 'edit', todo: 'AAA-1', fields: { leftOutOfReport: { was: false, to: true } } },
      { kind: 'edit', todo: 'AAA-1', fields: { leftOutOfReport: { was: true, to: false } } },
    );
    expect(off.open[1]).toMatchObject({ leftOutOfReport: false });
  });

  it('lays a todo made here as one the client’s report names', () => {
    expect(laid({ kind: 'make', list: 'AAA', fields: { title: 'New' } }).open.at(-1)).toMatchObject({ leftOutOfReport: false });
  });

  it('lays a todo made here with the flag it was made with, false where it had none', () => {
    const marked = laid({ kind: 'make', list: 'AAA', fields: { title: 'New', needsTicket: true } });
    const plain = laid({ kind: 'make', list: 'AAA', fields: { title: 'New' } });

    expect(marked.open.at(-1)).toMatchObject({ title: 'New', needsTicket: true });
    expect(plain.open.at(-1)).toMatchObject({ title: 'New', needsTicket: false });
  });

  it('keeps the title where the new one is blank', () => {
    expect(order(laid({ kind: 'edit', todo: 'AAA-1', fields: { title: { to: '  ' } } }))[1]).toBe('One');
  });

  it('sets where from with a name', () => {
    const shown = laid({ kind: 'edit', todo: 'AAA-1', fields: { source: { to: { kind: 'meeting', name: 'Fernhill weekly' } } } });

    expect(shown.open[1]).toMatchObject({ source: { kind: 'meeting', quote: null, link: null, name: 'Fernhill weekly' } });
  });
});

describe('an assign', () => {
  it('gives the todo to a member, with the name the list knows them by', () => {
    const shown = laid({ kind: 'assign', todo: 'AAA-1', assignee: { kind: 'person', id: 'p1' } });

    expect(shown.open[1].assignee).toEqual({ kind: 'person', id: 'p1', name: 'Mary' });
  });

  it('gives it to somebody the list does not know with no name', () => {
    expect(laid({ kind: 'assign', todo: 'AAA-1', assignee: { kind: 'person', id: 'gone' } }).open[1].assignee).toEqual({
      kind: 'person',
      id: 'gone',
      name: '',
    });
  });

  it('takes it off anybody with null, the last one made standing', () => {
    const shown = laid(
      { kind: 'assign', todo: 'AAA-1', assignee: { kind: 'person', id: 'p1' } },
      { kind: 'assign', todo: 'AAA-1', assignee: null },
    );

    expect(shown.open[1].assignee).toBeNull();
  });

  it('takes a todo back from an agent where it stood: still in the inbox if it was, still placed if it was', () => {
    const held = { kind: 'key', id: 'k1', name: 'mary-agent' };
    const base = aList();
    const withAgent: ListFull = { ...base, open: base.open.map((one) => (one.key === 'AAA-4' || one.key === 'AAA-1' ? { ...one, assignee: held } : one)) };
    const shown = lay(withAgent, queue({ kind: 'assign', todo: 'AAA-4', assignee: { kind: 'person', id: 'p1' } }, { kind: 'assign', todo: 'AAA-1', assignee: { kind: 'person', id: 'p1' } }), [], {
      kind: 'person',
      name: 'Mary',
    });

    expect(shown.open.map((one) => [one.key, one.inInbox, one.assignee?.name])).toEqual([
      ['AAA-4', true, 'Mary'],
      ['AAA-1', false, 'Mary'],
      ['AAA-2', false, undefined],
      ['AAA-3', false, undefined],
    ]);
  });

  it('does nothing to a todo that is not there', () => {
    expect(laid({ kind: 'assign', todo: 'AAA-100', assignee: null })).toEqual(aList());
  });
});

describe('the today line', () => {
  it.each(['AAA-4', 'AAA-99'])('stays where it was rather than go under %s, which is not open and placed', (after) => {
    expect(laid({ kind: 'today', list: 'AAA', after }).todayAfterKey).toBe('AAA-2');
  });
});

describe('laying changes over a list', () => {
  it('leaves what it was given as it was', () => {
    const given = aList();

    lay(
      given,
      queue(
        { kind: 'make', list: 'AAA', fields: { title: 'New' } },
        { kind: 'edit', todo: 'AAA-1', fields: { title: { to: 'Renamed' } } },
        { kind: 'comment', todo: 'AAA-2', body: 'hello' },
        { kind: 'state', todo: 'AAA-3', state: 'done' },
        place('AAA-4', ['AAA-2'], []),
      ),
      [],
      undefined,
    );

    expect(given).toEqual(aList());
  });

  it('skips a change that names a todo the copy does not hold', () => {
    expect(
      laid(
        { kind: 'edit', todo: 'gone', fields: { title: { to: 'x' } } },
        { kind: 'state', todo: 'gone', state: 'done' },
        { kind: 'comment', todo: 'gone', body: 'x' },
        { kind: 'today', list: 'AAA', after: 'gone' },
        { kind: 'file', todo: 'gone', project: 'HA', type: 'story' },
        place('gone', [], []),
      ),
    ).toEqual(aList());
  });

  it('takes only the changes of its own list', () => {
    const changes = queue({ kind: 'make', list: 'AAA', fields: { title: 'New' } }).map((change) => ({ ...change, list: 'BBB' }));

    expect(lay(aList(), changes, [], undefined)).toEqual(aList());
  });

  it('lays a set-aside change over too, merged with the queue by seq', () => {
    const [waiting] = queue({ kind: 'comment', todo: 'AAA-1', body: 'later' });
    const [heldBack] = queue({ kind: 'edit', todo: 'AAA-1', fields: { title: { to: 'Held' } } });

    const shown = lay(
      aList(),
      [{ ...waiting, seq: 2 }],
      [{ id: heldBack.id, seq: 1, change: { ...heldBack, seq: 1 }, why: { kind: 'refused', reason: 'no' }, at: AT }],
      { kind: 'person', name: 'Mary' },
    );

    const one = shown.open.find((t) => t.key === 'AAA-1')!;
    expect(one.title).toBe('Held');
    expect(one.comments.at(-1)?.body).toBe('later');
  });
});

describe('a repeat ask', () => {
  it('lays a comment of kind repeat, so the count shows with no signal', () => {
    const shown = laid({ kind: 'comment', todo: 'AAA-1', body: 'Asked again by Dana.', repeat: { askedBy: { name: 'Dana' } } });

    expect(shown.open.find((one) => one.key === 'AAA-1')!.comments.at(-1)).toMatchObject({ body: 'Asked again by Dana.', kind: 'repeat', author: 'Mary' });
  });

  it('lays a comment with no repeat as a plain one', () => {
    const shown = laid({ kind: 'comment', todo: 'AAA-1', body: 'hello' });

    expect(shown.open.find((one) => one.key === 'AAA-1')!.comments.at(-1)?.kind).toBe('');
  });
});

describe('a wait', () => {
  const ticket = { key: 'HA-1', title: 'A ticket', column: 'To Do', landed: false, waits: false, place: 2, places: 8 };
  const row = (shown: ShownList['full'], key: string) => shown.open.find((one) => one.key === key)!;
  const wait = (todo: string, ticketKey: string, shown?: { title: string; column: string }): WireChange => ({ kind: 'wait', todo, ticket: ticketKey, shown });
  const unwait = (todo: string, ticketKey: string): WireChange => ({ kind: 'unwait', todo, ticket: ticketKey });

  it('appends a ticket the todo does not name, with what the screen knew of it', () => {
    const tickets = row(laid(wait('AAA-1', 'HA-9', { title: 'Mend the gate', column: 'To Do' })), 'AAA-1').tickets;

    expect(tickets.at(-1)).toEqual({ key: 'HA-9', title: 'Mend the gate', column: 'To Do', landed: false, waits: true, linked: false });
    expect(tickets[0]).toEqual(ticket);
  });

  it('appends a blank title and column where the screen knew none, marked unchecked', () => {
    expect(row(laid(wait('AAA-1', 'HA-9')), 'AAA-1').tickets.at(-1)).toEqual({ key: 'HA-9', title: '', column: '', landed: false, waits: true, linked: false, unchecked: true });
  });

  it('does not mark a ticket the screen showed, nor one the todo already names', () => {
    expect(row(laid(wait('AAA-1', 'HA-9', { title: 'Mend the gate', column: 'To Do' })), 'AAA-1').tickets.at(-1)).not.toHaveProperty('unchecked');
    expect(row(laid(wait('AAA-1', 'HA-1')), 'AAA-1').tickets[0]).not.toHaveProperty('unchecked');
  });

  it('flips the row of a ticket it knows, whatever the case of the key', () => {
    const tickets = row(laid(wait('AAA-1', 'ha-1')), 'AAA-1').tickets;

    expect(tickets).toEqual([{ ...ticket, waits: true }]);
  });

  it('does nothing to a done or dropped todo', () => {
    const closed = { ...aList(), closed: [todo('AAA-90', 'Gone', 'done')] };
    const shown = lay(closed, queue(wait('AAA-90', 'HA-9'), wait('AAA-4', 'HA-9'), { kind: 'state', todo: 'AAA-1', state: 'done' }, wait('AAA-1', 'HA-9')), [], undefined);

    expect(shown.closed.find((one) => one.key === 'AAA-90')!.tickets).toEqual(todo('AAA-90', 'Gone', 'done').tickets);
    expect(row(shown, 'AAA-4').tickets.at(-1)).toMatchObject({ key: 'HA-9', waits: true });
    expect(shown.closed.find((one) => one.key === 'AAA-1')!.tickets).toEqual(todo('AAA-1', 'One').tickets);
  });

  it('is undone by an unwait, which keeps a row the todo is linked to otherwise', () => {
    const linked = { ...aList(), open: aList().open.map((one) => (one.key === 'AAA-1' ? { ...one, tickets: [{ ...ticket, waits: true, linked: true }] } : one)) };
    const shown = lay(linked, queue(unwait('AAA-1', 'HA-1')), [], undefined);

    expect(row(shown, 'AAA-1').tickets).toEqual([{ ...ticket, waits: false, linked: true }]);
  });

  it('keeps a row with no word on whether it is linked', () => {
    expect(row(laid(wait('AAA-1', 'HA-1'), unwait('AAA-1', 'HA-1')), 'AAA-1').tickets).toEqual([ticket]);
  });

  it('drops a row the todo was tied to only by the wait', () => {
    const only = { ...aList(), open: aList().open.map((one) => (one.key === 'AAA-1' ? { ...one, tickets: [{ ...ticket, waits: true, linked: false }] } : one)) };

    expect(row(lay(only, queue(unwait('AAA-1', 'HA-1')), [], undefined), 'AAA-1').tickets).toEqual([]);
    expect(row(laid(wait('AAA-1', 'HA-9'), unwait('AAA-1', 'HA-9')), 'AAA-1').tickets).toEqual(todo('AAA-1', 'One').tickets);
  });

  it('does not lay a refused wait or stop, so the copy stands as Hatch left it', () => {
    const [waitChange, stopChange, editChange] = queue(wait('AAA-1', 'HA-9'), unwait('AAA-2', 'HA-1'), { kind: 'edit', todo: 'AAA-3', fields: { title: { to: 'Held' } } });
    const refused = (change: QueuedChange): Aside => ({ id: change.id, seq: change.seq, change, why: { kind: 'refused', reason: 'no' }, at: AT });

    const shown = lay(aList(), [], [refused(waitChange), refused(stopChange), refused(editChange)], undefined);

    expect(row(shown, 'AAA-1').tickets).toEqual(todo('AAA-1', 'One').tickets);
    expect(row(shown, 'AAA-2').tickets).toEqual(todo('AAA-2', 'Two').tickets);
    // Every other refused change still lays.
    expect(row(shown, 'AAA-3').title).toBe('Held');
  });
});

describe('time', () => {
  const time = (ranSeconds: number, more: { countedSeconds?: number; todo?: string } = {}): WireChange => ({
    kind: 'time',
    todo: more.todo ?? 'AAA-1',
    startedAt: '2026-12-05T09:00:00.000Z',
    ranSeconds,
    ...(more.countedSeconds === undefined ? {} : { countedSeconds: more.countedSeconds }),
  });

  /** One todo with 150 seconds counted: Zed 100, Mary 50. */
  function timed(): ListFull {
    const base = aList();
    const counted = { ...base.open[1], countedSeconds: 150, countedByPerson: [{ personId: 'p9', name: 'Zed', countedSeconds: 100 }, { personId: 'p1', name: 'Mary', countedSeconds: 50 }] };
    return { ...base, members: [...base.members, { personId: 'p9', name: 'Zed', role: 'member' }], open: base.open.map((one) => (one.key === 'AAA-1' ? counted : one)) };
  }

  const shares = (shown: ShownList['full']) => shown.open.find((one) => one.key === 'AAA-1')!;
  const mary = { kind: 'person', name: 'Mary' };

  it('adds to the total and to the owner’s row, and sorts most seconds first', () => {
    const one = shares(lay(timed(), queue(time(60)), [], mary));

    expect(one.countedSeconds).toBe(210);
    expect(one.countedByPerson).toEqual([
      { personId: 'p1', name: 'Mary', countedSeconds: 110 },
      { personId: 'p9', name: 'Zed', countedSeconds: 100 },
    ]);
  });

  it('keeps most-first where the owner stays behind', () => {
    const one = shares(lay(timed(), queue(time(20)), [], mary));

    expect(one.countedByPerson!.map((share) => [share.name, share.countedSeconds])).toEqual([['Zed', 100], ['Mary', 70]]);
  });

  it('adds up every stretch waiting', () => {
    expect(shares(lay(timed(), queue(time(30), time(40)), [], mary)).countedSeconds).toBe(220);
  });

  it('counts what it says it counted, where it says', () => {
    expect(shares(lay(timed(), queue(time(60, { countedSeconds: 75 })), [], mary)).countedSeconds).toBe(225);
  });

  it('starts the owner’s row from the list member of that name where there is none', () => {
    const one = shares(lay(aList(), queue(time(60)), [], mary));

    expect(one.countedSeconds).toBe(60);
    expect(one.countedByPerson).toEqual([{ personId: 'p1', name: 'Mary', countedSeconds: 60 }]);
  });

  it('moves the total and no row where the owner is unknown or is no member', () => {
    for (const owner of [undefined, { kind: 'person', name: 'Nobody' }]) {
      const one = shares(lay(timed(), queue(time(60)), [], owner));

      expect(one.countedSeconds).toBe(210);
      expect(one.countedByPerson!.map((share) => share.countedSeconds)).toEqual([100, 50]);
    }
  });

  it('reads a copy kept before time was counted as none', () => {
    const base = aList();
    const bare = { ...base, open: base.open.map(({ countedSeconds: _a, countedByPerson: _b, ...rest }) => rest) as typeof base.open };

    expect(shares(lay(bare, queue(time(60)), [], mary)).countedSeconds).toBe(60);
  });

  it('does nothing for a todo that is not there, and leaves what it was given as it was', () => {
    const full = timed();
    lay(full, queue(time(60), time(5, { todo: 'AAA-404' })), [], mary);

    expect(full.open.find((one) => one.key === 'AAA-1')!.countedSeconds).toBe(150);
  });

  it('leaves out time that was set aside, since refused time was not kept', () => {
    const [change] = queue(time(60));
    const aside: Aside = { id: 'a1', seq: change.seq, change, why: { kind: 'refused', reason: 'gone' }, at: AT };

    expect(shares(lay(timed(), [], [aside], mary)).countedSeconds).toBe(150);
  });
});

const MARY = { kind: 'person', name: 'Mary' };

/** The list with Theo in it as well, and the changes laid over it as Mary. */
const laidWithTheo = (changes: WireChange[], owner: typeof MARY | null = MARY, aside: Aside[] = []) =>
  lay({ ...aList(), members: [...aList().members, { personId: 'p2', name: 'Theo', role: 'member' }] }, queue(...changes), aside, owner ?? undefined);

const toTheo = (more: Partial<Extract<WireChange, { kind: 'handoff' }>> = {}): WireChange => ({
  kind: 'handoff',
  todo: 'AAA-1',
  to: { kind: 'person', id: 'p2' },
  ...more,
});

describe('a hand-off', () => {
  it('gives the todo to a person with the name the list knows them by, into their inbox, saying who gave it', () => {
    const shown = laidWithTheo([toTheo({ note: ' Over to you ' })]);

    expect(shown.open.find((one) => one.key === 'AAA-1')).toMatchObject({
      assignee: { kind: 'person', id: 'p2', name: 'Theo' },
      inInbox: true,
      given: { by: { kind: 'person', id: 'p1', name: 'Mary' }, at: new Date(AT).toISOString(), commentId: -1 },
    });
  });

  it('lays the note as a comment under the id of the change, as a comment does', () => {
    const one = laidWithTheo([toTheo({ note: ' Over to you ' })]).open.find((todo) => todo.key === 'AAA-1')!;

    expect(one.comments.at(-1)).toEqual({ id: -1, author: 'Mary', body: 'Over to you', kind: '', createdAt: new Date(AT).toISOString() });
  });

  it('carries no comment and no comment id without a note, or with a blank one', () => {
    for (const note of [undefined, '', '   ']) {
      const one = laidWithTheo([toTheo(note === undefined ? {} : { note })]).open.find((todo) => todo.key === 'AAA-1')!;

      expect(one.comments).toEqual(todo('AAA-1', 'One').comments);
      expect(one.given).toMatchObject({ commentId: null });
    }
  });

  it('adds only the note where the todo is already theirs', () => {
    const owned = { ...aList(), members: [...aList().members, { personId: 'p2', name: 'Theo', role: 'member' }] };
    owned.open[1] = { ...owned.open[1], assignee: { kind: 'person', id: 'p2', name: 'Theo' }, inInbox: false };

    const one = lay(owned, queue(toTheo({ note: 'And again' }) as WireChange), [], MARY).open[1];

    expect(one.inInbox).toBe(false);
    expect(one.given).toBeUndefined();
    expect(one.comments.at(-1)).toMatchObject({ id: -1, body: 'And again' });
  });

  it('does nothing to a todo that is not open', () => {
    const shown = laidWithTheo([toTheo({ todo: 'AAA-99', note: 'too late' })]);

    expect(shown.closed[0]).toEqual(todo('AAA-99', 'Done long ago', 'done'));
    expect(shown.open.map((one) => one.assignee)).toEqual([null, null, null, null]);
  });

  it('says nobody gave it where the phone does not know whose it is', () => {
    expect(laidWithTheo([toTheo()], null).open.find((one) => one.key === 'AAA-1')).toMatchObject({ assignee: { id: 'p2' }, given: null });
  });

  describe('to the owner’s own agent', () => {
    const withAgent = () => ({
      ...aList(),
      members: [{ personId: 'p1', name: 'Mary', role: 'owner', agent: 'Barn Helper', agentId: 'k1' }, { personId: 'p2', name: 'Theo', role: 'member' }],
    });
    const toAgent = (more: Partial<Extract<WireChange, { kind: 'handoff' }>> = {}): WireChange => toTheo({ to: { kind: 'key', id: 'k1' }, ...more });
    const one = (shown: ShownList['full'], key: string) => shown.open.find((todo) => todo.key === key)!;

    it('gives the todo to the key under the agent’s name, and says who gave it', () => {
      const shown = lay(withAgent(), queue(toAgent({ note: 'For the barn' })), [], MARY);

      expect(one(shown, 'AAA-1')).toMatchObject({
        assignee: { kind: 'key', id: 'k1', name: 'Barn Helper' },
        given: { by: { kind: 'person', id: 'p1', name: 'Mary' }, commentId: -1 },
      });
      expect(one(shown, 'AAA-1').comments.at(-1)).toMatchObject({ body: 'For the barn' });
    });

    it('leaves the todo out of the inbox, and in place, as it stood', () => {
      const shown = lay(withAgent(), queue(toAgent(), toAgent({ todo: 'AAA-4' })), [], MARY);

      expect(order(shown)).toEqual(['Inbox', 'One', 'Two', 'Three']);
      expect(one(shown, 'AAA-1').inInbox).toBe(false);
      expect(one(shown, 'AAA-4').inInbox).toBe(true);
    });

    it('still gives a person’s id to a person: Theo is not the agent', () => {
      expect(one(lay(withAgent(), queue(toTheo()), [], MARY), 'AAA-1')).toMatchObject({ assignee: { kind: 'person', id: 'p2', name: 'Theo' }, inInbox: true });
    });
  });

  describe('that Hatch held back', () => {
    const row = (why: Aside['why']): Aside => ({
      id: 'id-1',
      seq: 1,
      change: { ...(toTheo() as Extract<QueuedChange, { kind: 'handoff' }>), seq: 1, id: 'id-1', madeAt: AT, list: 'AAA' },
      why,
      at: AT,
    });

    it('shows nothing of a clash until the person picks a side', () => {
      const shown = laidWithTheo([], MARY, [row({ kind: 'clash', held: [{ field: 'assignee', sent: {}, now: null, by: 'Ada', at: null }] })]);

      expect(shown.open.find((one) => one.key === 'AAA-1')!.assignee).toBeNull();
    });

    it('keeps a refused one laid, like every other kind', () => {
      const shown = laidWithTheo([], MARY, [row({ kind: 'refused', reason: 'Not yours to give' })]);

      expect(shown.open.find((one) => one.key === 'AAA-1')!.assignee).toEqual({ kind: 'person', id: 'p2', name: 'Theo' });
    });
  });
});

describe('who gave a todo', () => {
  const assign = (assignee: { kind: 'person'; id: string } | null): WireChange => ({ kind: 'assign', todo: 'AAA-1', assignee });
  const given = (changes: WireChange[], owner: typeof MARY | null = MARY) => laidWithTheo(changes, owner).open.find((one) => one.key === 'AAA-1')!.given;

  it('is set by an assign to somebody who is not the owner', () => {
    expect(given([assign({ kind: 'person', id: 'p2' })])).toEqual({
      by: { kind: 'person', id: 'p1', name: 'Mary' },
      at: new Date(AT).toISOString(),
      commentId: null,
    });
  });

  it('is cleared with null where the owner takes it, or it is set to nobody', () => {
    expect(given([assign({ kind: 'person', id: 'p2' }), assign({ kind: 'person', id: 'p1' })])).toBeNull();
    expect(given([assign({ kind: 'person', id: 'p2' }), assign(null)])).toBeNull();
  });

  it('is null where the phone does not know the owner', () => {
    expect(given([assign({ kind: 'person', id: 'p2' })], null)).toBeNull();
  });

  it('is set on a todo made here with somebody else to have it, and not for the owner or nobody', () => {
    const made = (assignee?: { kind: 'person'; id: string }): WireChange => ({ kind: 'make', list: 'AAA', fields: { title: 'New', ...(assignee && { assignee }) } });
    const last = (change: WireChange) => laidWithTheo([change]).open.at(-1)!;

    expect(last(made({ kind: 'person', id: 'p2' })).given).toEqual({ by: { kind: 'person', id: 'p1', name: 'Mary' }, at: new Date(AT).toISOString(), commentId: null });
    expect(last(made({ kind: 'person', id: 'p1' })).given).toBeNull();
    expect(last(made()).given).toBeNull();
  });
});

describe('a split', () => {
  const splitOf = (first: string, title = 'Second half', overrides: Partial<Extract<WireChange, { kind: 'make' }>['fields']> = {}): WireChange => ({
    kind: 'make',
    list: 'AAA',
    fields: { title, splitFromKey: first, ...overrides },
  });

  /** The same list with the todo of that key given a due date, a holder, an asker, a source and a ticket mark, for the second to copy. */
  const carrying = (key: string): ListFull => {
    const base = aList();
    return {
      ...base,
      open: base.open.map((one) =>
        one.key === key
          ? {
              ...one,
              inInbox: key === 'AAA-4',
              dueAt: '2026-12-24',
              assignee: { kind: 'person', id: 'p1', name: 'Mary' },
              askedBy: { name: 'Dana', personId: null },
              source: { kind: 'email', quote: 'Please', link: null, name: null },
              needsTicket: true,
              comments: [{ id: 5, author: 'Mary', body: 'kept with the first', kind: 'comment', createdAt: '2026-12-01T09:30:00+00:00' }],
            }
          : one,
      ),
    };
  };
  const layOver = (key: string, ...changes: WireChange[]) => lay(carrying(key), queue(...changes), [], { kind: 'person', name: 'Mary' });

  it('stands right below the first, on the same side of the line', () => {
    const shown = layOver('AAA-1', splitOf('AAA-1'));

    expect(order(shown)).toEqual(['Inbox', 'One', 'Second half', 'Two', 'Three']);
    expect(shown.open[2]).toMatchObject({ key: 'id-1', inInbox: false, madeHere: true });
  });

  it('takes the first’s asker, source, due date and holder, and carries nothing else of it', () => {
    const second = layOver('AAA-1', splitOf('AAA-1')).open[2];

    expect(second).toMatchObject({
      title: 'Second half',
      dueAt: '2026-12-24',
      assignee: { kind: 'person', id: 'p1', name: 'Mary' },
      askedBy: { name: 'Dana', personId: null },
      source: { kind: 'email', quote: 'Please', link: null, name: null },
      needsTicket: false,
      given: null,
      comments: [],
      tickets: [],
      events: [],
    });
  });

  it('is left out of the report where the first is, and not where it is not', () => {
    const base = carrying('AAA-1');
    const marked: ListFull = { ...base, open: base.open.map((one) => (one.key === 'AAA-1' ? { ...one, leftOutOfReport: true } : one)) };
    const owner = { kind: 'person' as const, name: 'Mary' };

    expect(lay(marked, queue(splitOf('AAA-1')), [], owner).open[2]).toMatchObject({ title: 'Second half', leftOutOfReport: true });
    expect(layOver('AAA-1', splitOf('AAA-1')).open[2]).toMatchObject({ title: 'Second half', leftOutOfReport: false });
  });

  it('is in the inbox where the first is', () => {
    const shown = layOver('AAA-4', splitOf('AAA-4'));

    expect(order(shown)).toEqual(['Inbox', 'Second half', 'One', 'Two', 'Three']);
    expect(shown.open[1].inInbox).toBe(true);
  });

  it('carries a today line that sat under the first to the second, and no other', () => {
    expect(layOver('AAA-2', splitOf('AAA-2')).todayAfterKey).toBe('id-1');
    expect(layOver('AAA-1', splitOf('AAA-1')).todayAfterKey).toBe('AAA-2');
  });

  it('is split from a todo made here, by the id of its make', () => {
    const shown = lay(
      aList(),
      queue({ kind: 'make', list: 'AAA', fields: { title: 'Fresh' } }, { kind: 'make', list: 'AAA', fields: { title: 'Fresh, part two', splitFromKey: 'id-1' } }),
      [],
      undefined,
    );

    expect(order(shown)).toEqual(['Inbox', 'One', 'Two', 'Three', 'Fresh', 'Fresh, part two']);
    expect(shown.open.at(-1)).toMatchObject({ key: 'id-2', inInbox: true });
  });

  it('is a plain make, at the bottom, where the first is not open here', () => {
    const shown = layOver('AAA-1', splitOf('AAA-99'));

    expect(order(shown)).toEqual(['Inbox', 'One', 'Two', 'Three', 'Second half']);
    expect(shown.open.at(-1)).toMatchObject({ askedBy: null, dueAt: null, assignee: null });
  });
});

describe('a draft said to be sent', () => {
  const draft = { id: 4, author: 'mary-agent', body: 'Hi Dana', kind: 'draft', createdAt: '2026-12-05T09:00:00Z' };
  const note = { id: 5, author: 'Mary', body: 'a note', kind: '', createdAt: '2026-12-05T09:05:00Z' };
  const withDraft = (): ListFull => {
    const list = aList();
    return { ...list, open: list.open.map((one) => (one.key === 'AAA-1' ? { ...one, comments: [draft, note] } : one)) };
  };
  const sent = (todoKey: string, comment: number): WireChange => ({ kind: 'sent', todo: todoKey, comment });
  const comments = (shown: ShownList['full'], key = 'AAA-1') => shown.open.find((one) => one.key === key)!.comments;

  it('takes the time it was made and the owner’s name, and leaves the todo open and where it was', () => {
    const shown = lay(withDraft(), queue(sent('AAA-1', 4)), [], { kind: 'person', name: 'Mary' });

    expect(comments(shown)[0]).toMatchObject({ id: 4, sentAt: new Date(AT).toISOString(), sentBy: 'Mary' });
    expect(shown.open.find((one) => one.key === 'AAA-1')).toMatchObject({ state: 'open' });
    expect(order(shown)).toEqual(['Inbox', 'One', 'Two', 'Three']);
  });

  it('marks nothing but a draft: a note, or a comment the todo does not have, is left alone', () => {
    const shown = lay(withDraft(), queue(sent('AAA-1', 5), sent('AAA-1', 99)), [], { kind: 'person', name: 'Mary' });

    expect(comments(shown)).toEqual([draft, note]);
  });

  it('keeps the first time and name where it is said twice', () => {
    const shown = lay(withDraft(), queue(sent('AAA-1', 4), sent('AAA-1', 4)), [], { kind: 'person', name: 'Mary' });

    expect(comments(shown)[0]).toMatchObject({ sentAt: new Date(AT).toISOString(), sentBy: 'Mary' });
  });

  it('leaves a draft Hatch already says was sent as Hatch says it', () => {
    const already = { ...draft, sentAt: '2026-12-06T09:00:00Z', sentBy: 'Theo' };
    const list = withDraft();
    const marked = { ...list, open: list.open.map((one) => (one.key === 'AAA-1' ? { ...one, comments: [already] } : one)) };

    expect(comments(lay(marked, queue(sent('AAA-1', 4)), [], { kind: 'person', name: 'Mary' }))[0]).toEqual(already);
  });

  it('does not lay a refused one, so the copy stands as Hatch left it', () => {
    const [change] = queue(sent('AAA-1', 4));
    const refused: Aside = { id: change.id, seq: change.seq, change, why: { kind: 'refused', reason: 'no' }, at: AT };

    expect(comments(lay(withDraft(), [], [refused], undefined))[0]).toEqual(draft);
  });
});
