import { describe, expect, it, vi } from 'vitest';
import { createSplitSession } from './splitSession';
import type { SplitReads } from './splitSession';
import { HttpError } from './errors';
import type { Issue, Question, SplitPlan, SplitPlanParams, SplitResult, SplitTicket } from '../types';

const ticket = (key: string, over: Partial<SplitTicket> = {}): SplitTicket => ({
  key,
  type: 'story',
  title: `${key} title`,
  parentKey: 'E-1',
  status: 'In Progress',
  waitsOn: null,
  ...over,
});

const plan = (over: Partial<SplitPlan> = {}): SplitPlan => ({
  key: 'E-1',
  moves: [],
  cuts: [],
  stays: [],
  done: 0,
  elsewhere: [],
  waitOnEpic: [],
  stuck: [],
  hidden: 0,
  whole: false,
  title: 'Part 2',
  closes: null,
  refusal: null,
  stamp: 's1',
  ...over,
});

const result: SplitResult = { key: 'E-1', newKey: 'E-9', title: 'Part 2', moved: ['S-2'], second: [], questionId: null, whole: false };
const question = (id: number, issueKey: string, askedAt: string, body = `question ${id}`) =>
  ({ id, issueKey, body, askedAt, lookBack: false }) as Question;

/** A promise a test settles by hand, so answers can arrive in any order. */
function later<T>() {
  let resolve!: (value: T) => void;
  let reject!: (reason: unknown) => void;
  const promise = new Promise<T>((res, rej) => {
    resolve = res;
    reject = rej;
  });
  return { promise, resolve, reject };
}

const settle = () => new Promise((r) => setTimeout(r, 0));

/** The epic E-1 with S-2 stuck, a follower S-3 that waits on it and a free S-4. */
const board = (over: Partial<SplitReads> = {}) => {
  const asked: { key: string; params: SplitPlanParams }[] = [];
  const reads: SplitReads = {
    getSplitPlan: vi.fn(async (key: string, params: SplitPlanParams) => {
      asked.push({ key, params });
      const blocked = params.blocked.length > 0;
      const stuck = blocked || key === 'S-2' ? [] : [{ key: 'S-2', title: 'S-2 title', why: 'Waiting on a person.' }];
      const moving = key === 'S-2' || params.blocked.includes('S-2');
      return plan({
        moves: moving
          ? [ticket('S-2'), ticket('S-3', { waitsOn: 'S-2' })].filter((t) => !params.stays.includes(t.key))
          : [],
        stays: moving ? [ticket('S-4')] : [ticket('S-2'), ticket('S-3'), ticket('S-4')],
        stuck,
        refusal: params.stays.includes('S-3') ? 'S-3 waits on S-2, so it moves with it.' : null,
      });
    }),
    getIssueQuestions: vi.fn(async (key: string) =>
      key === 'S-2' ? [question(5, 'S-2', '2026-12-02'), question(4, 'S-2', '2026-12-01')] : [],
    ),
    postSplit: vi.fn(async () => result),
    putSplitRequest: vi.fn(async (key: string) => ({ key, title: `${key} title` }) as Issue),
    ...over,
  };
  const changes = vi.fn();
  const reload = vi.fn(async () => undefined);
  const onSplit = vi.fn();
  const onAsked = vi.fn();
  const session = createSplitSession({ reads, onChange: changes, reload, onSplit, onAsked });
  return { reads, session, asked, changes, reload, onSplit, onAsked };
};

describe('opening on the epic', () => {
  it('reads it bare, ticks what is stuck and reads again, and draws nothing until then', async () => {
    const { session, asked } = board();

    session.ask({ key: 'E-1' });
    expect(session.view().opening).toBe(true);
    expect(session.view().plan).toBeNull();
    await settle();

    expect(asked).toEqual([
      { key: 'E-1', params: { blocked: [], stays: [] } },
      { key: 'E-1', params: { blocked: ['S-2'], stays: [] } },
    ]);
    const view = session.view();
    expect(view.opening).toBe(false);
    expect(view.plan?.moves.map((t) => t.key)).toEqual(['S-2', 'S-3']);
    expect(view.why.get('S-2')).toBe('Waiting on a person.');
  });

  it('reads no second time where nothing is stuck', async () => {
    const { session, reads } = board({ getSplitPlan: vi.fn(async () => plan({ stays: [ticket('S-4')] })) });

    session.ask({ key: 'E-1' });
    await settle();

    expect(reads.getSplitPlan).toHaveBeenCalledTimes(1);
    expect(session.view().off).toBe('tick');
  });

  it('fills the question from the oldest open one on the first moving ticket that has any, asking each in order until one does', async () => {
    const { session, reads } = board();

    session.ask({ key: 'E-1' });
    await settle();

    expect(reads.getIssueQuestions).toHaveBeenCalledWith('S-2');
    expect(session.view().words).toBe('question 4');
    expect(session.view().off).toBeNull();
  });

  it('asks each moving ticket in order, and stops at the first that has a question', async () => {
    const { session, reads } = board({
      getIssueQuestions: vi.fn(async (key: string) => (key === 'S-3' ? [question(8, 'S-3', '2026-12-03', 'Second ticket asks')] : [])),
    });

    session.ask({ key: 'E-1' });
    await settle();

    expect(vi.mocked(reads.getIssueQuestions).mock.calls.map((c) => c[0])).toEqual(['S-2', 'S-3']);
    expect(session.view().words).toBe('Second ticket asks');
  });

  it('takes the caller’s question over looking for one', async () => {
    const { session, reads } = board();

    session.ask({ key: 'E-1', question: { id: 9, issueKey: 'S-2', body: 'Not now, because?' } });
    await settle();

    expect(reads.getIssueQuestions).not.toHaveBeenCalled();
    expect(session.view().words).toBe('Not now, because?');
  });

  it('stops where a refusal names no epic', async () => {
    const { session, reads } = board({ getSplitPlan: vi.fn(async () => plan({ key: null, refusal: 'There is no such ticket.' })) });

    session.ask({ key: 'E-1' });
    await settle();

    expect(reads.getSplitPlan).toHaveBeenCalledTimes(1);
    expect(session.view().plan?.refusal).toBe('There is no such ticket.');
    expect(session.view().off).toBe('refused');
  });
});

describe('opening on a blocked ticket', () => {
  it('ticks only it, reads the epic bare for the stuck list, and goes on to the epic’s key', async () => {
    const { session } = board({
      getSplitPlan: vi.fn(async (key: string, params: SplitPlanParams) => {
        // The server counts a key below the epic as blocked, and names the epic.
        const blocked = key === 'S-2' || params.blocked.length > 0;
        return plan({
          key: 'E-1',
          moves: blocked ? [ticket('S-2')] : [],
          stays: blocked ? [ticket('S-4')] : [ticket('S-2'), ticket('S-4')],
          stuck: blocked ? [] : [{ key: 'S-2', title: 'S-2 title', why: 'Waiting on a person.' }],
        });
      }),
    });

    session.ask({ key: 'S-2' });
    await settle();
    expect(session.view().ticks.blocked).toEqual(new Set(['S-2']));
    expect(session.view().why.get('S-2')).toBe('Waiting on a person.');
    expect(session.view().off).toBeNull();
  });

  it('reads later with the epic’s key', async () => {
    const calls: string[] = [];
    const { session } = board({
      getSplitPlan: vi.fn(async (key: string) => {
        calls.push(key);
        return plan({ key: 'E-1', moves: [ticket('S-2')], stays: [ticket('S-4')] });
      }),
    });

    session.ask({ key: 'S-2' });
    await settle();
    session.toggle('S-2');
    await settle();

    expect(calls).toEqual(['S-2', 'E-1', 'E-1']);
  });
});

describe('every tick', () => {
  it('redraws at once and reads with the unticked as staying', async () => {
    const { session, asked } = board();
    session.ask({ key: 'E-1' });
    await settle();

    session.toggle('S-3');

    expect(session.view().ticks.off).toEqual(new Set(['S-3']));
    expect(session.view().reading).toBe(true);
    expect(session.view().off).toBe('reading'); // no plan yet for the ticks shown
    await settle();
    expect(asked.at(-1)).toEqual({ key: 'E-1', params: { blocked: ['S-2'], stays: ['S-3'] } });
    expect(session.view().plan?.refusal).toBe('S-3 waits on S-2, so it moves with it.');
    expect(session.view().off).toBe('refused');
  });

  it('keeps the last plan drawn while the next is read', async () => {
    const slow = later<SplitPlan>();
    let first = true;
    const { session } = board({
      getSplitPlan: vi.fn(async () => {
        if (first) {
          first = false;
          return plan({ moves: [ticket('S-2')], stays: [ticket('S-4')] });
        }
        return slow.promise;
      }),
    });
    session.ask({ key: 'E-1' });
    await settle();
    const drawn = session.view().plan;

    session.toggle('S-4');

    expect(session.view().plan).toBe(drawn);
    expect(session.view().reading).toBe(true);
  });

  it('never lets an older answer replace a newer one', async () => {
    const answers = [later<SplitPlan>(), later<SplitPlan>()];
    let n = -1;
    const { session } = board({
      getSplitPlan: vi.fn(async (_key: string, params: SplitPlanParams) => {
        if (params.stays.length === 0 && params.blocked.length === 0) return plan({ stays: [ticket('S-4')] });
        n += 1;
        return answers[n].promise;
      }),
    });
    session.ask({ key: 'E-1' });
    await settle();

    session.toggle('S-4'); // read one
    session.toggle('S-5'); // read two
    answers[1].resolve(plan({ stamp: 'newer' }));
    await settle();
    answers[0].resolve(plan({ stamp: 'older' }));
    await settle();

    expect(session.view().plan?.stamp).toBe('newer');
  });

  it('never lets an older error replace a newer answer', async () => {
    const answers = [later<SplitPlan>(), later<SplitPlan>()];
    let n = -1;
    const { session } = board({
      getSplitPlan: vi.fn(async (_key: string, params: SplitPlanParams) => {
        if (params.stays.length === 0 && params.blocked.length === 0) return plan({ stays: [ticket('S-4')] });
        n += 1;
        return answers[n].promise;
      }),
    });
    session.ask({ key: 'E-1' });
    await settle();

    session.toggle('S-4');
    session.toggle('S-5');
    answers[1].resolve(plan({ stamp: 'newer' }));
    await settle();
    answers[0].reject(new Error('the network went'));
    await settle();

    expect(session.view().plan?.stamp).toBe('newer');
    expect(session.view().error).toBeNull();
  });

  it('on a 400, shows it, reads bare, drops the names that are gone, and reads once more', async () => {
    const calls: SplitPlanParams[] = [];
    const { session } = board({
      getSplitPlan: vi.fn(async (_key: string, params: SplitPlanParams) => {
        calls.push(params);
        if (calls.length === 1) return plan({ stays: [ticket('S-2'), ticket('S-4')] });
        if (calls.length === 2) return plan({ stuck: [], stays: [ticket('S-2'), ticket('S-4')] });
        if (calls.length === 3) throw new HttpError('S-4 is closed.', 400);
        if (calls.length === 4) return plan({ stays: [ticket('S-2')] }); // the bare read: S-4 is gone
        return plan({ stays: [ticket('S-2')], moves: [], stamp: 'after' });
      }),
    });
    session.ask({ key: 'E-1' });
    await settle();
    session.toggle('S-2');
    await settle();
    // S-2 is ticked (blocked) from the first read; now ask for S-4 too, which then closes.
    session.toggle('S-4');
    await settle();

    expect(session.view().notice).toBe('S-4 is closed.');
    expect(calls.at(-2)).toEqual({ blocked: [], stays: [] });
    expect(calls.at(-1)?.blocked).not.toContain('S-4');
    expect(session.view().plan?.stamp).toBe('after');
    expect(session.view().ticks.blocked.has('S-4')).toBe(false);
  });

  it('shows any other failure of a read, and keeps the plan', async () => {
    let n = 0;
    const { session } = board({
      getSplitPlan: vi.fn(async () => {
        n += 1;
        if (n === 1) return plan({ stays: [ticket('S-4')] });
        throw new HttpError('the server is down', 500);
      }),
    });
    session.ask({ key: 'E-1' });
    await settle();

    session.toggle('S-4');
    await settle();

    expect(session.view().error).toBe('the server is down');
    expect(session.view().plan).not.toBeNull();
  });
});

describe('the title and who waits', () => {
  it('follows the plan until it is typed, and is sent only then', async () => {
    const { session, reads } = board();
    session.ask({ key: 'E-1' });
    await settle();
    expect(session.view().title).toBeNull();

    session.confirm();
    await settle();
    expect(vi.mocked(reads.postSplit).mock.calls[0][1].title).toBeUndefined();
  });

  it('sends the title once typed, and holds off for one typed blank', async () => {
    const { session, reads } = board();
    session.ask({ key: 'E-1' });
    await settle();

    session.setTitle('   ');
    expect(session.view().off).toBe('title');
    session.setTitle('Saved cards');
    session.confirm();
    await settle();

    expect(vi.mocked(reads.postSplit).mock.calls[0][1].title).toBe('Saved cards');
  });

  it('sends no day until one is chosen, and the day once it is', async () => {
    const { session, reads } = board();
    session.ask({ key: 'E-1' });
    await settle();
    expect(session.view().day).toBe('');

    session.setDay('2099-01-03');
    expect(session.view().day).toBe('2099-01-03');
    session.confirm();
    await settle();

    expect(vi.mocked(reads.postSplit).mock.calls[0][1].lookAgainOn).toBe('2099-01-03');
  });

  it('leaves the day out of the request where none was chosen, or it was taken back', async () => {
    const { session, reads } = board();
    session.ask({ key: 'E-1' });
    await settle();
    session.setDay('2099-01-03');
    session.setDay('');
    session.confirm();
    await settle();

    expect(vi.mocked(reads.postSplit).mock.calls[0][1]).not.toHaveProperty('lookAgainOn');
  });

  it('holds the press off for a day before today, and reads again nothing for it', async () => {
    const { session, reads } = board();
    session.ask({ key: 'E-1' });
    await settle();
    const reading = vi.mocked(reads.getSplitPlan).mock.calls.length;

    session.setDay('2020-01-01');
    expect(session.view().off).toBe('day');
    session.confirm();
    await settle();

    expect(reads.postSplit).not.toHaveBeenCalled();
    expect(reads.getSplitPlan).toHaveBeenCalledTimes(reading);
  });

  it('holds the press off for a whole epic with a day and no question', async () => {
    const { session } = board({ getSplitPlan: vi.fn(async () => plan({ whole: true, title: null, stays: [], moves: [] })) });
    session.ask({ key: 'E-1' });
    await settle();
    session.setWords('');

    session.setDay('2099-01-03');
    expect(session.view().off).toBe('dayNeedsQuestion');
    session.setWords('Which rules?');
    expect(session.view().off).toBeNull();
  });

  it('is empty again once the dialog is closed or asked again', async () => {
    const { session } = board();
    session.ask({ key: 'E-1' });
    await settle();
    session.setDay('2099-01-03');

    session.close();
    expect(session.view().day).toBe('');
    session.ask({ key: 'E-1' });
    await settle();
    expect(session.view().day).toBe('');
  });

  it('keeps the day across a toggle read', async () => {
    const { session } = board();
    session.ask({ key: 'E-1' });
    await settle();
    session.setDay('2099-01-03');

    session.toggle('S-3');
    await settle();

    expect(session.view().day).toBe('2099-01-03');
  });

  it('keeps what is unticked among those waiting on the epic across reads, and drops what is no longer listed', async () => {
    const waiting = (...keys: string[]) => keys.map((key) => ({ key, title: key, waitsOn: 'E-1' }));
    let n = 0;
    const { session } = board({
      getSplitPlan: vi.fn(async () => {
        n += 1;
        return plan({ moves: [ticket('S-2')], stays: [ticket('S-4')], waitOnEpic: n < 2 ? waiting('X-1', 'X-2') : waiting('X-2') });
      }),
    });
    session.ask({ key: 'E-1' });
    await settle();
    session.toggleNotWaiting('X-1');
    session.toggleNotWaiting('X-2');
    expect(session.view().notWaiting).toEqual(new Set(['X-1', 'X-2']));

    session.toggle('S-4');
    await settle();

    expect(session.view().notWaiting).toEqual(new Set(['X-2']));
  });
});

describe('the question', () => {
  it('sends the one it filled in, by id, while its words are as they were', async () => {
    const { session, reads } = board();
    session.ask({ key: 'E-1' });
    await settle();

    session.confirm();
    await settle();

    const sent = vi.mocked(reads.postSplit).mock.calls[0];
    expect(sent[0]).toBe('E-1');
    expect(sent[1].questionId).toBe(4);
    expect(sent[1].question).toBeUndefined();
  });

  it('sends changed words as a new question', async () => {
    const { session, reads } = board();
    session.ask({ key: 'E-1' });
    await settle();

    session.setWords('Has legal approved it?');
    session.confirm();
    await settle();

    const sent = vi.mocked(reads.postSplit).mock.calls[0][1];
    expect(sent.question).toBe('Has legal approved it?');
    expect(sent.questionId).toBeUndefined();
  });

  it('keeps typed words across new moves', async () => {
    const { session } = board();
    session.ask({ key: 'E-1' });
    await settle();
    session.setWords('Typed by hand');

    session.toggle('S-4');
    await settle();

    expect(session.view().words).toBe('Typed by hand');
  });

  it('holds the press off while the question is blank', async () => {
    const { session } = board({ getIssueQuestions: vi.fn(async () => []) });
    session.ask({ key: 'E-1' });
    await settle();

    expect(session.view().words).toBe('');
    expect(session.view().off).toBe('question');
  });
});

describe('the press', () => {
  it('posts once to the epic, then reads the page again, raises the confirmation and closes', async () => {
    const { session, reads, reload, onSplit } = board();
    session.ask({ key: 'S-2' });
    await settle();

    session.confirm();
    expect(session.view().busy).toBe(true);
    await settle();

    expect(reads.postSplit).toHaveBeenCalledTimes(1);
    expect(reload).toHaveBeenCalledTimes(1);
    expect(onSplit).toHaveBeenCalledWith(result);
    expect(session.view().open).toBe(false);
  });

  it('sends the stamp of the plan it saw, and that the epic is parked whole where it is', async () => {
    const { session, reads } = board({ getSplitPlan: vi.fn(async () => plan({ whole: true, title: null, stamp: 'w1' })) });
    session.ask({ key: 'E-1' });
    await settle();

    expect(session.view().off).toBeNull();
    session.confirm();
    await settle();

    const sent = vi.mocked(reads.postSplit).mock.calls[0][1];
    expect(sent.stamp).toBe('w1');
    expect(sent.whole).toBe(true);
    expect(sent.question).toBeUndefined();
  });

  it('does not press while it is off', async () => {
    const { session, reads } = board({ getSplitPlan: vi.fn(async () => plan({ refusal: 'No.', stays: [ticket('S-4')] })) });
    session.ask({ key: 'E-1' });
    await settle();

    session.confirm();
    await settle();

    expect(reads.postSplit).not.toHaveBeenCalled();
  });

  it('sends nothing on close, whatever was ticked or typed', async () => {
    const { session, reads, onSplit } = board();
    session.ask({ key: 'E-1' });
    await settle();
    session.toggle('S-3');
    session.setWords('half typed');

    session.close();
    await settle();

    expect(reads.postSplit).not.toHaveBeenCalled();
    expect(onSplit).not.toHaveBeenCalled();
    expect(session.view().open).toBe(false);
  });

  it('drops an answer that lands after it was closed', async () => {
    const slow = later<SplitPlan>();
    const { session } = board({ getSplitPlan: vi.fn(() => slow.promise) });
    session.ask({ key: 'E-1' });
    session.close();

    slow.resolve(plan({ stays: [ticket('S-4')] }));
    await settle();

    expect(session.view().open).toBe(false);
    expect(session.view().plan).toBeNull();
  });

  it('on a 409 shows its sentence, reads again in place, and keeps everything typed', async () => {
    let posted = 0;
    let stamp = 0;
    const { session, reads } = board({
      getSplitPlan: vi.fn(async () => plan({ moves: [ticket('S-2')], stays: [ticket('S-4')], stamp: `s${++stamp}` })),
      postSplit: vi.fn(async () => {
        posted += 1;
        if (posted === 1) throw new HttpError('E-1 changed since the plan was read. Read it again.', 409);
        return result;
      }),
    });
    session.ask({ key: 'E-1' });
    await settle();
    session.setWords('My own words');
    session.setTitle('My own title');
    session.setDay('2099-01-03');
    const before = session.view().plan?.stamp;

    session.confirm();
    await settle();

    const view = session.view();
    expect(view.open).toBe(true);
    expect(view.busy).toBe(false);
    expect(view.notice).toBe('E-1 changed since the plan was read. Read it again.');
    expect(view.plan?.stamp).not.toBe(before);
    expect(view.words).toBe('My own words');
    expect(view.title).toBe('My own title');
    expect(view.day).toBe('2099-01-03');
    expect(view.off).toBeNull();

    session.confirm();
    await settle();
    expect(vi.mocked(reads.postSplit).mock.calls[1][1].stamp).toBe(view.plan?.stamp);
    expect(vi.mocked(reads.postSplit).mock.calls[1][1].lookAgainOn).toBe('2099-01-03');
    expect(session.view().open).toBe(false);
  });

  it('on any other error shows its sentence and leaves the dialog as it is', async () => {
    const { session } = board({ postSplit: vi.fn(async () => { throw new HttpError('a question is required', 400); }) });
    session.ask({ key: 'E-1' });
    await settle();

    session.confirm();
    await settle();

    expect(session.view().open).toBe(true);
    expect(session.view().error).toBe('a question is required');
    expect(session.view().busy).toBe(false);
  });
});

/** An epic with nothing stuck until S-2 is ticked by hand. */
const nothingStuckUntilTicked = (over: Partial<SplitReads> = {}) =>
  board({
    getSplitPlan: vi.fn(async (_key: string, params: SplitPlanParams) => {
      const moving = params.blocked.includes('S-2');
      return plan({ moves: moving ? [ticket('S-2')] : [], stays: moving ? [] : [ticket('S-2')] });
    }),
    ...over,
  });

describe('a later tick', () => {
  it('fills the question from a ticket that only starts moving on a later tick, not only the one open found', async () => {
    const { session, reads } = nothingStuckUntilTicked();
    session.ask({ key: 'E-1' });
    await settle();
    expect(session.view().off).toBe('tick');

    session.toggle('S-2');
    await settle();

    expect(reads.getIssueQuestions).toHaveBeenCalledWith('S-2');
    expect(session.view().words).toBe('question 4');

    session.confirm();
    await settle();
    expect(vi.mocked(reads.postSplit).mock.calls[0][1].questionId).toBe(4);
  });

  it('keeps typed words and a caller’s question across that toggle', async () => {
    const { session, reads } = nothingStuckUntilTicked();
    session.ask({ key: 'E-1', question: { id: 9, issueKey: 'S-9', body: 'Caller asked' } });
    await settle();
    expect(session.view().words).toBe('Caller asked');

    session.toggle('S-2');
    await settle();

    expect(reads.getIssueQuestions).not.toHaveBeenCalled();
    expect(session.view().words).toBe('Caller asked');
  });

  it('keeps words typed while the question read for a tick is still out', async () => {
    const held = later<Question[]>();
    const { session } = nothingStuckUntilTicked({ getIssueQuestions: vi.fn(() => held.promise) });
    session.ask({ key: 'E-1' });
    await settle();

    session.toggle('S-2');
    await settle(); // the read landed; the question look is out, held

    session.setWords('Typed while reading');
    held.resolve([question(4, 'S-2', '2026-12-01')]);
    await settle();

    expect(session.view().words).toBe('Typed while reading');
  });
});

describe('leaving during the press', () => {
  it('still reloads and raises the confirmation when close is pressed while the post is out, and leaves the dialog closed', async () => {
    const slow = later<SplitResult>();
    const { session, reload, onSplit } = board({ postSplit: vi.fn(() => slow.promise) });
    session.ask({ key: 'S-2' });
    await settle();

    session.confirm();
    expect(session.view().busy).toBe(true);
    session.close();
    expect(session.view().open).toBe(false);

    slow.resolve(result);
    await settle();

    expect(reload).toHaveBeenCalledTimes(1);
    expect(onSplit).toHaveBeenCalledWith(result);
    expect(session.view().open).toBe(false);
  });

  it('leaves a dialog opened again meanwhile untouched, once the held post answers', async () => {
    const slow = later<SplitResult>();
    const { session, reload, onSplit } = board({ postSplit: vi.fn(() => slow.promise) });
    session.ask({ key: 'S-2' });
    await settle();

    session.confirm();
    expect(session.view().busy).toBe(true);

    session.ask({ key: 'E-1' });
    await settle();
    expect(session.view().open).toBe(true);
    const epicAfterReopen = session.view().epic;

    slow.resolve(result);
    await settle();

    expect(reload).toHaveBeenCalledTimes(1);
    expect(onSplit).toHaveBeenCalledWith(result);
    expect(session.view().open).toBe(true);
    expect(session.view().epic).toBe(epicAfterReopen);
  });
});

describe('naming the epic', () => {
  it('names the epic before the second read for the stuck list answers, opened on the epic', async () => {
    const held = later<SplitPlan>();
    let calls = 0;
    const { session } = board({
      getSplitPlan: vi.fn(async () => {
        calls += 1;
        if (calls === 1) return plan({ key: 'E-1', stuck: [{ key: 'S-2', title: 'S-2 title', why: 'Waiting on a person.' }] });
        return held.promise;
      }),
    });

    session.ask({ key: 'E-1' });
    await settle();
    expect(session.view().epic).toBe('E-1');
    expect(session.view().plan).toBeNull();
    expect(session.view().opening).toBe(true);

    held.resolve(plan({ moves: [ticket('S-2')] }));
    await settle();
    expect(session.view().opening).toBe(false);
  });

  it('names the epic before the second read for the stuck list answers, opened below it', async () => {
    const held = later<SplitPlan>();
    let calls = 0;
    const { session } = board({
      getSplitPlan: vi.fn(async () => {
        calls += 1;
        if (calls === 1) return plan({ key: 'E-1' });
        return held.promise;
      }),
    });

    session.ask({ key: 'S-2' });
    await settle();
    expect(session.view().epic).toBe('E-1');
    expect(session.view().opening).toBe(true);

    held.resolve(plan({ stuck: [] }));
    await settle();
    expect(session.view().opening).toBe(false);
  });
});

describe('a ticket with nothing under it', () => {
  /** S-7 under no ticket: nothing moves, and the plan says it has no child by listing its criteria. */
  const alone = (over: Partial<SplitReads> = {}) =>
    board({
      getSplitPlan: vi.fn(async () => plan({ key: 'S-7', whole: true, title: null, criteria: [] })),
      getIssueQuestions: vi.fn(async (key: string) => [question(8, key, '2026-12-01', 'Which terms?')]),
      ...over,
    });

  it('under no ticket, asks which press, and fills its own oldest open question', async () => {
    const { session } = alone();
    session.ask({ key: 'S-7' });
    await settle();

    const view = session.view();
    expect(view.leaf).toBe(true);
    expect(view.choice).toBe(true);
    expect(view.words).toBe('Which terms?');
  });

  it('under another, is a leaf with no choice', async () => {
    const { session } = board({ getSplitPlan: vi.fn(async () => plan({ criteria: [], moves: [ticket('S-2')] })) });
    session.ask({ key: 'S-2' });
    await settle();

    expect(session.view().leaf).toBe(true);
    expect(session.view().choice).toBe(false);
  });

  it('is no leaf where the plan lists no criteria', async () => {
    const { session, reads } = board();
    session.ask({ key: 'E-1' });
    await settle();

    expect(session.view().leaf).toBe(false);
    session.askSession();
    await settle();
    expect(reads.putSplitRequest).not.toHaveBeenCalled();
  });

  it('names the question left as it was, reads the page again, tells who asked and closes', async () => {
    const { session, reads, reload, onAsked } = alone();
    session.ask({ key: 'S-7' });
    await settle();

    session.askSession();
    await settle();

    expect(reads.putSplitRequest).toHaveBeenCalledWith('S-7', { questionId: 8 });
    expect(reload).toHaveBeenCalled();
    expect(onAsked).toHaveBeenCalledWith(expect.objectContaining({ key: 'S-7' }));
    expect(session.view().open).toBe(false);
    expect(reads.postSplit).not.toHaveBeenCalled();
  });

  it('sends changed words as words', async () => {
    const { session, reads } = alone();
    session.ask({ key: 'S-7' });
    await settle();

    session.setWords('  Which provider? ');
    session.askSession();
    await settle();

    expect(reads.putSplitRequest).toHaveBeenCalledWith('S-7', { words: 'Which provider?' });
  });

  it('sends nothing while the field is empty, or on a ticket already marked', async () => {
    const empty = alone();
    empty.session.ask({ key: 'S-7' });
    await settle();
    empty.session.setWords('   ');
    empty.session.askSession();
    await settle();
    expect(empty.reads.putSplitRequest).not.toHaveBeenCalled();

    const marked = alone();
    marked.session.ask({ key: 'S-7', marked: true });
    await settle();
    marked.session.askSession();
    await settle();
    expect(marked.reads.putSplitRequest).not.toHaveBeenCalled();
    expect(marked.session.view().marked).toBe(true);
  });

  it('shows a refusal and stays open', async () => {
    const { session, reload } = alone({
      putSplitRequest: vi.fn(async () => {
        throw new HttpError('S-7 is parked, so it cannot be split.', 409);
      }),
    });
    session.ask({ key: 'S-7' });
    await settle();

    session.askSession();
    await settle();

    expect(session.view().error).toBe('S-7 is parked, so it cannot be split.');
    expect(session.view().open).toBe(true);
    expect(session.view().busy).toBe(false);
    expect(reload).not.toHaveBeenCalled();
  });
});
