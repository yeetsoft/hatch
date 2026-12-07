import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import type { Aside, QueuedChange, Waiting, What } from '../keep/changes';
import { waitingFor } from '../keep/changes';
import type { SendState } from '../keep/send';
import { createLinger } from './linger';
import { asideTodos, markFormOf, markWords, SENT_LINGERS_MS } from './todoMark';
import { createTodoMark, namesOf, type TodoMarkKeep } from './todoMarkStore';

const idle: SendState = { state: 'idle', waitingAtStart: 0, gone: 0, todos: {}, filed: [] };
const sender = (todos: SendState['todos'], state: SendState['state'] = 'sending'): SendState => ({ ...idle, state, todos });

const nothing: Waiting = { count: 0, latest: null };
const one: Waiting = { count: 1, latest: { what: 'done', at: 100 } };

const done = (todo: string, seq = 1, at = 100): QueuedChange => ({ seq, id: `id-${seq}`, madeAt: at, list: 'AAA', kind: 'state', todo, state: 'done' });
const comment = (todo: string, seq: number, at: number): QueuedChange => ({ seq, id: `id-${seq}`, madeAt: at, list: 'AAA', kind: 'comment', todo, body: 'x' });
const make = (id: string, at: number): QueuedChange => ({ seq: 1, id, madeAt: at, list: 'AAA', kind: 'make', fields: { title: 'Buy milk' } });

const held = (change: QueuedChange): Aside => ({ id: change.id, seq: change.seq, change, why: { kind: 'refused', reason: 'no' }, at: 0 });

const form = ({ waiting = nothing, send = idle, aside = [] as string[], keys = ['AAA-1'] }) =>
  markFormOf({ waiting, sendState: send, asideKeys: new Set(aside), keys });

describe('markFormOf', () => {
  it('is nothing where nothing is so', () => {
    expect(form({})).toBeNull();
  });

  it('says on this phone while a change waits', () => {
    expect(form({ waiting: one })).toBe('on-this-phone');
  });

  it('says sending while the sender has it out', () => {
    expect(form({ send: sender({ 'AAA-1': 'sending' }) })).toBe('sending');
  });

  it('says sent where the sender says so', () => {
    expect(form({ send: sender({ 'AAA-1': 'sent' }, 'idle') })).toBe('sent');
  });

  it('says needs you for a change held, or one the sender set aside', () => {
    expect(form({ aside: ['AAA-1'] })).toBe('needs-you');
    expect(form({ send: sender({ 'AAA-1': 'set-aside' }) })).toBe('needs-you');
  });

  it('puts needs you before sending, sending before on this phone, and on this phone before sent', () => {
    expect(form({ aside: ['AAA-1'], send: sender({ 'AAA-1': 'sending' }), waiting: one })).toBe('needs-you');
    expect(form({ send: sender({ 'AAA-1': 'sending' }), waiting: one })).toBe('sending');
    expect(form({ send: sender({ 'AAA-1': 'sent' }), waiting: one })).toBe('on-this-phone');
  });

  it.each(['waiting', 'signed-out'] as const)('says on this phone, not sending, while the sender is %s', (state) => {
    expect(form({ send: sender({ 'AAA-1': 'sending' }, state), waiting: one })).toBe('on-this-phone');
  });

  it('finds a todo made here under its change id or its key', () => {
    const keys = ['AAA-1', 'made-1'];

    for (const name of keys) {
      expect(form({ keys, aside: [name] })).toBe('needs-you');
      expect(form({ keys, send: sender({ [name]: 'sending' }) })).toBe('sending');
      expect(form({ keys, send: sender({ [name]: 'sent' }) })).toBe('sent');
    }
  });

  it('takes no notice of another todo', () => {
    expect(form({ aside: ['AAA-2'], send: sender({ 'AAA-2': 'sending' }) })).toBeNull();
  });
});

describe('asideTodos', () => {
  it('names the todo each held change is about, a made one by its id, and no neighbour', () => {
    const place: QueuedChange = { seq: 2, id: 'id-2', madeAt: 0, list: 'AAA', kind: 'place', todo: 'AAA-2', above: ['AAA-3'], below: [] };
    const today: QueuedChange = { seq: 3, id: 'id-3', madeAt: 0, list: 'AAA', kind: 'today', after: 'AAA-4' };

    expect([...asideTodos([held(make('made-1', 0)), held(place), held(today)])]).toEqual(['made-1', 'AAA-2']);
  });
});

describe('markWords', () => {
  it.each([
    ['done', 'Done'],
    ['added', 'Added'],
    ['renamed', 'Renamed'],
    ['edited', 'Edited'],
    ['dropped', 'Dropped'],
    ['reopened', 'Reopened'],
    ['moved', 'Moved'],
    ['commented', 'Commented'],
    ['filed', 'Filed'],
    ['assigned', 'Assigned'],
    ['timed', 'Timed'],
  ] as [What, string][])('says %s as "%s"', (what, words) => {
    expect(markWords(what)).toBe(words);
  });
});

const timers = {
  setTimeout: (run: () => void, ms: number) => globalThis.setTimeout(run, ms),
  clearTimeout: (handle: unknown) => globalThis.clearTimeout(handle as number),
};

beforeEach(() => {
  vi.useFakeTimers();
});

afterEach(() => {
  vi.useRealTimers();
});

describe('createLinger', () => {
  const setup = () => {
    const ended = vi.fn();
    return { ended, linger: createLinger(SENT_LINGERS_MS, timers, ended) };
  };

  it('lingers four seconds from when it becomes so, however long it stays so', () => {
    const { linger, ended } = setup();
    linger.see(false);
    linger.see(true);

    vi.advanceTimersByTime(3999);
    linger.see(true);
    expect(linger.on()).toBe(true);
    expect(ended).not.toHaveBeenCalled();

    vi.advanceTimersByTime(1);
    expect(linger.on()).toBe(false);
    expect(ended).toHaveBeenCalledTimes(1);
  });

  it('does not linger for what was already so when first seen', () => {
    const { linger } = setup();

    linger.see(true);
    linger.see(true);

    expect(linger.on()).toBe(false);
  });

  it('lingers on to the end where it stops being so, and starts over where it becomes so again', () => {
    const { linger } = setup();
    linger.see(false);
    linger.see(true);
    vi.advanceTimersByTime(3000);
    linger.see(false);
    expect(linger.on()).toBe(true);

    linger.see(true);
    vi.advanceTimersByTime(3999);
    expect(linger.on()).toBe(true);
    vi.advanceTimersByTime(1);
    expect(linger.on()).toBe(false);
  });

  it('ends nothing once stopped', () => {
    const { linger, ended } = setup();
    linger.see(false);
    linger.see(true);

    linger.stop();
    vi.advanceTimersByTime(SENT_LINGERS_MS);

    expect(linger.on()).toBe(false);
    expect(ended).not.toHaveBeenCalled();
  });
});

describe('a todo’s mark', () => {
  /** A keep whose answers a test sets, and which a test tells when something moved. */
  function aKeep() {
    const world = { changes: [] as QueuedChange[], aside: [] as Aside[], send: idle, storageFails: false };
    const listeners = new Set<() => void>();
    const keep: TodoMarkKeep = {
      waitingOn: async (todo) => {
        if (world.storageFails) throw new Error('storage');
        return waitingFor(todo, world.changes);
      },
      readAside: async () => world.aside,
      sendState: () => world.send,
      subscribe(listener) {
        listeners.add(listener);
        return () => void listeners.delete(listener);
      },
    };
    return { world, keep, listeners };
  }

  function setup(keys = ['AAA-1'], before: Partial<ReturnType<typeof aKeep>['world']> = {}) {
    const { world, keep, listeners } = aKeep();
    Object.assign(world, before);
    const mark = createTodoMark({ keep, timers, keys });
    const heard = vi.fn();
    const stop = mark.subscribe(heard);
    const flush = (ms = 0) => vi.advanceTimersByTimeAsync(ms);
    /** Changes what keep holds, tells the mark, and lets it read. */
    const moved = async (next: Partial<typeof world> = {}) => {
      Object.assign(world, next);
      [...listeners].forEach((listener) => listener());
      await flush();
    };
    return { world, listeners, mark, heard, stop, flush, moved };
  }

  const sentAs = (name: string): Partial<{ changes: QueuedChange[]; send: SendState }> => ({ changes: [], send: sender({ [name]: 'sent' }, 'idle') });

  it('goes from on this phone to sending to sent, keeping what was done and when, then goes', async () => {
    const { mark, moved, flush } = setup();
    await flush();
    expect(mark.get()).toBeNull();

    await moved({ changes: [done('AAA-1')] });
    expect(mark.get()).toEqual({ form: 'on-this-phone', latest: { what: 'done', at: 100 } });

    await moved({ send: sender({ 'AAA-1': 'sending' }) });
    expect(mark.get()).toEqual({ form: 'sending', latest: { what: 'done', at: 100 } });

    await moved(sentAs('AAA-1'));
    expect(mark.get()).toEqual({ form: 'sent', latest: { what: 'done', at: 100 } });

    await flush(3999);
    expect(mark.get()).toEqual({ form: 'sent', latest: { what: 'done', at: 100 } });

    await flush(1);
    expect(mark.get()).toBeNull();

    // The sender goes on saying sent until its next run; the mark does not come back.
    await moved();
    expect(mark.get()).toBeNull();
  });

  it('says what the latest change waiting did', async () => {
    const { mark, flush } = setup(['AAA-1'], { changes: [done('AAA-1', 1, 100), comment('AAA-1', 2, 200)] });
    await flush();

    expect(mark.get()?.latest).toEqual({ what: 'commented', at: 200 });
  });

  it('shows nothing when mounted after the change has gone', async () => {
    const { mark, flush, moved, heard } = setup(['AAA-1'], sentAs('AAA-1'));
    await flush();
    await moved();

    expect(mark.get()).toBeNull();
    expect(heard).not.toHaveBeenCalled();
  });

  it('shows a send that came and went before the phone could be read', async () => {
    const { mark, world, listeners, flush } = setup();
    await flush();

    const tell = () => [...listeners].forEach((listener) => listener());
    Object.assign(world, sentAs('AAA-1'));
    tell();
    world.send = idle;
    tell();
    await flush();

    expect(mark.get()?.form).toBe('sent');
  });

  it('says needs you for a change held back before it mounted, with what it did and when', async () => {
    const { mark, flush } = setup(['AAA-1'], { aside: [held(done('AAA-1', 1, 300))] });
    await flush();

    expect(mark.get()).toEqual({ form: 'needs-you', latest: { what: 'done', at: 300 } });
  });

  it('says what waits, over what was held back', async () => {
    const { mark, flush } = setup(['AAA-1'], { aside: [held(done('AAA-1', 1, 300))], changes: [comment('AAA-1', 2, 400)] });
    await flush();

    expect(mark.get()).toEqual({ form: 'needs-you', latest: { what: 'commented', at: 400 } });
  });

  it('follows a todo made here across the swap from its change id to its key', async () => {
    const { mark, moved, flush } = setup(namesOf('made-1', 'made-1'), { changes: [make('made-1', 500)] });
    await flush();
    expect(mark.get()).toEqual({ form: 'on-this-phone', latest: { what: 'added', at: 500 } });

    await moved(sentAs('AAA-9'));
    expect(mark.get()).toBeNull();

    mark.rename(namesOf('AAA-9', 'made-1'));
    await flush();
    expect(mark.get()).toEqual({ form: 'sent', latest: { what: 'added', at: 500 } });

    await flush(SENT_LINGERS_MS);
    expect(mark.get()).toBeNull();
  });

  it('finds what waits under either name', async () => {
    const { mark, flush } = setup(namesOf('AAA-9', 'made-1'), { changes: [make('made-1', 500), done('AAA-9', 2, 600)] });
    await flush();

    expect(mark.get()).toEqual({ form: 'on-this-phone', latest: { what: 'done', at: 600 } });
  });

  it('says nothing where the phone’s storage fails', async () => {
    const { mark, moved, flush } = setup(['AAA-1'], { changes: [done('AAA-1')] });
    await flush();

    await moved({ storageFails: true });
    expect(mark.get()).toBeNull();

    // Nor does a timer running out bring back what was read before.
    await moved({ storageFails: false, changes: [], send: sender({ 'AAA-1': 'sent' }, 'idle') });
    await moved({ storageFails: true });
    await flush(SENT_LINGERS_MS);
    expect(mark.get()).toBeNull();
  });

  it('lets go of keep and its timer when the last listener does', async () => {
    const { listeners, moved, stop, flush } = setup();
    await flush();
    await moved(sentAs('AAA-1'));

    stop();

    expect(listeners.size).toBe(0);
    expect(vi.getTimerCount()).toBe(0);
  });
});

describe('namesOf', () => {
  it('is the key, and the id of the make where that is another name', () => {
    expect(namesOf('AAA-1')).toEqual(['AAA-1']);
    expect(namesOf('made-1', 'made-1')).toEqual(['made-1']);
    expect(namesOf('AAA-1', 'made-1')).toEqual(['AAA-1', 'made-1']);
  });
});
