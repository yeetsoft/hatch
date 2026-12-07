import { IDBFactory } from 'fake-indexeddb';
import { renderToStaticMarkup } from 'react-dom/server';
import { describe, expect, it, vi } from 'vitest';
import type { ChangeInput } from '../keep/changes';
import { createKeep } from '../keep/keep';
import { createHatch, fakeSession } from '../keep/testKit';
import { questionsFrom } from '../lib/clashQuestions';
import type { Titles } from '../lib/describeChange';
import { ClashQuestions, type ClashActions } from './ClashSheet';

const AT = Date.UTC(2026, 11, 5, 9, 14);

/** The words in some markup, one space between each, with the buttons marked. */
const words = (markup: string) =>
  markup
    .replace(/<button[^>]*>/g, ' [')
    .replace(/<\/button>/g, '] ')
    .replace(/<[^>]+>/g, ' ')
    .replace(/&#x27;/g, "'")
    .replace(/\s+/g, ' ')
    .trim();

const clash = (field: string, sent: unknown, now: unknown, by: string | null = 'Theo') => ({
  outcome: 'clash',
  key: 'AAA-1',
  held: [{ field, sent, now, by, at: '2026-12-05T10:00:00Z' }],
});

/** A phone that has kept list AAA, whose undo clock the test turns by hand. */
async function setup() {
  const hatch = createHatch();
  hatch.hold('AAA', 'a1', ['First', 'Second']);

  let next = 0;
  let elapse: (() => void) | null = null;
  const keep = createKeep({
    fetch: hatch.fetch,
    indexedDB: new IDBFactory(),
    session: fakeSession(),
    now: () => new Date(AT),
    newId: () => `c${++next}`,
    wait: () => Promise.resolve(),
    timers: {
      setTimeout: (run) => {
        elapse = run;
        return 1;
      },
      clearTimeout: () => {
        elapse = null;
      },
    },
  });
  await keep.refresh();

  const titles = async (): Promise<Titles> =>
    new Map((await keep.shownLists()).flatMap((list) => [...list.full.open, ...list.full.closed].map((todo) => [todo.key, todo.title] as const)));

  const aside = async () => keep.readAside();
  const posted = () => hatch.changes.posts.flat() as { id: string; kind: string; [more: string]: unknown }[];
  const send = async (input: ChangeInput, answer?: { id: string; result: ReturnType<typeof clash> | { outcome: string; reason: string } }) => {
    if (answer) hatch.changes.answer(answer.id, answer.result);
    await keep.change(input);
  };
  /** The five seconds are up. */
  const timesUp = () => {
    const run = elapse;
    elapse = null;
    run?.();
  };

  const actions: ClashActions = { decide: () => {}, undo: () => {}, resend: () => {}, discard: () => {}, copy: () => {} };
  const draw = async (decided: Parameters<typeof ClashQuestions>[0]['decided'] = null) =>
    words(renderToStaticMarkup(<ClashQuestions questions={questionsFrom(await aside(), await titles(), 'UTC')} decided={decided} actions={actions} zone="UTC" />));

  return { hatch, keep, aside, posted, send, timesUp, draw, titles };
}

const rename = (to: string): ChangeInput => ({ kind: 'edit', todo: 'AAA-1', fields: { title: { to } } });

describe('a clash, asked', () => {
  it('shows both values on cards, under a heading naming the other person', async () => {
    const { send, aside, draw } = await setup();
    await send(rename('Mine'), { id: 'c1', result: clash('title', 'Mine', 'Theirs') });
    await vi.waitFor(async () => expect(await aside()).toHaveLength(1));

    const text = await draw();

    expect(text).toContain('You and Theo both renamed');
    expect(text).toContain('[ Yours · 09:14 , offline Mine ]');
    expect(text).toContain('[ Theo’s · 10:00 Theirs ]');
  });

  it('says someone where Hatch did not say who, and draws a due date as a date', async () => {
    const { send, aside, draw } = await setup();
    await send({ kind: 'edit', todo: 'AAA-1', fields: { dueAt: { to: '2026-12-24' } } }, { id: 'c1', result: clash('dueAt', '2026-12-24', '2027-01-02', null) });
    await vi.waitFor(async () => expect(await aside()).toHaveLength(1));

    const text = await draw();

    expect(text).toContain('You and someone both changed the due date');
    expect(text).toContain('24 Dec 2026');
    expect(text).toContain('2 Jan 2027');
  });

  it('reads a clash over the client’s report in words, not as true and false', async () => {
    const { send, aside, draw } = await setup();
    await send({ kind: 'edit', todo: 'AAA-1', fields: { leftOutOfReport: { to: true } } }, { id: 'c1', result: clash('leftOutOfReport', true, false) });
    await vi.waitFor(async () => expect(await aside()).toHaveLength(1));

    const text = await draw();

    expect(text).toContain("You and Theo both changed whether the client's report names it");
    expect(text).toContain('[ Yours · 09:14 , offline Left out ]');
    expect(text).toContain('[ Theo’s · 10:00 Included ]');
  });

  it('gives way to "Kept yours." and Undo while a choice is held, and shows no cards', async () => {
    const { send, aside, draw } = await setup();
    await send(rename('Mine'), { id: 'c1', result: clash('title', 'Mine', 'Theirs') });
    await vi.waitFor(async () => expect(await aside()).toHaveLength(1));

    const mine = await draw({ asideId: 'c1', field: 'title', keep: 'mine' });
    const theirs = await draw({ asideId: 'c1', field: 'title', keep: 'theirs' });

    expect(mine).toContain('Kept yours. [Undo]');
    expect(theirs).toContain('Kept theirs. [Undo]');
    expect(mine).not.toContain('Theirs');
  });

  it('asks one question at a time, and says how many are left', async () => {
    const { send, aside, draw } = await setup();
    await send(rename('Mine'), { id: 'c1', result: clash('title', 'Mine', 'Theirs') });
    await send({ kind: 'edit', todo: 'AAA-2', fields: { title: { to: 'Other' } } }, { id: 'c2', result: { ...clash('title', 'Other', 'Else'), key: 'AAA-2' } });
    await vi.waitFor(async () => expect(await aside()).toHaveLength(2));

    const text = await draw();

    expect(text).toContain('1 left');
    expect(text).toContain('Mine');
    expect(text).not.toContain('Else');
  });

  it('is one question for each held field of a clash', async () => {
    const { send, aside, titles } = await setup();
    const two = { ...clash('title', 'Mine', 'Theirs'), held: [clash('title', 'Mine', 'Theirs').held[0], clash('dueAt', '2026-12-24', '2027-01-02').held[0]] };
    await send({ kind: 'edit', todo: 'AAA-1', fields: { title: { to: 'Mine' }, dueAt: { to: '2026-12-24' } } }, { id: 'c1', result: two });
    await vi.waitFor(async () => expect(await aside()).toHaveLength(1));

    expect(questionsFrom(await aside(), await titles()).map((question) => question.kind === 'clash' && question.field)).toEqual(['title', 'dueAt']);
  });
});

describe('choosing a side', () => {
  it('queues nothing until the five seconds are up, then sends a pick naming only the change, the field and the side', async () => {
    const { keep, send, aside, posted, timesUp } = await setup();
    await send(rename('Mine'), { id: 'c1', result: clash('title', 'Mine', 'Theirs') });
    await vi.waitFor(async () => expect(await aside()).toHaveLength(1));

    keep.decide('c1', 'title', 'mine');
    expect(keep.decided()).toEqual({ asideId: 'c1', field: 'title', keep: 'mine' });
    expect(await keep.readChanges()).toEqual([]);
    expect(posted().some((change) => change.kind === 'pick')).toBe(false);

    timesUp();
    await vi.waitFor(() => expect(posted().some((change) => change.kind === 'pick')).toBe(true));

    const pick = posted().find((change) => change.kind === 'pick')!;
    expect(Object.keys(pick).sort()).toEqual(['change', 'field', 'happenedAt', 'id', 'keep', 'kind']);
    expect(pick).toMatchObject({ id: 'c2', change: 'c1', field: 'title', keep: 'mine' });
    expect(keep.decided()).toBeNull();

    // Hatch answers it written: the row and the pick are both gone.
    await vi.waitFor(async () => expect(await aside()).toEqual([]));
    expect(await keep.readChanges()).toEqual([]);
  });

  it('sends nothing where it is undone inside the five seconds', async () => {
    const { keep, send, aside, posted, timesUp } = await setup();
    await send(rename('Mine'), { id: 'c1', result: clash('title', 'Mine', 'Theirs') });
    await vi.waitFor(async () => expect(await aside()).toHaveLength(1));

    keep.decide('c1', 'title', 'theirs');
    keep.undoDecision();
    timesUp();
    await new Promise((resolve) => setTimeout(resolve, 20));

    expect(keep.decided()).toBeNull();
    expect(posted().some((change) => change.kind === 'pick')).toBe(false);
    expect(await aside()).toHaveLength(1);
  });

  it('sends nothing where the sheet is closed inside the five seconds, and asks again', async () => {
    const { keep, send, aside, posted, timesUp } = await setup();
    await send(rename('Mine'), { id: 'c1', result: clash('title', 'Mine', 'Theirs') });
    await vi.waitFor(async () => expect(await aside()).toHaveLength(1));

    keep.decide('c1', 'title', 'mine');
    keep.forgetDecision();
    timesUp();
    await new Promise((resolve) => setTimeout(resolve, 20));

    expect(posted().some((change) => change.kind === 'pick')).toBe(false);
    expect(await aside()).toHaveLength(1);
  });

  it('shows fresh values where the pick itself clashes, and asks again about the pick', async () => {
    const { keep, hatch, send, aside, draw, timesUp } = await setup();
    await send(rename('Mine'), { id: 'c1', result: clash('title', 'Mine', 'Theirs') });
    await vi.waitFor(async () => expect(await aside()).toHaveLength(1));
    hatch.changes.answer('c2', clash('title', 'Mine', 'Fresher', 'Mary'));

    keep.decide('c1', 'title', 'mine');
    timesUp();
    await vi.waitFor(async () => expect((await aside()).map((row) => row.id)).toEqual(['c2']));

    const row = (await aside())[0];
    expect(row.change).toMatchObject({ kind: 'pick', change: 'c1' });
    const text = await draw();
    expect(text).toContain('You and Mary both renamed');
    expect(text).toContain('Fresher');
    expect(text).not.toContain('Theirs');
  });

  it('folds an older clash on the same field into a newer one', async () => {
    const { send, aside } = await setup();
    await send(rename('Mine'), { id: 'c1', result: clash('title', 'Mine', 'Theirs') });
    await vi.waitFor(async () => expect(await aside()).toHaveLength(1));

    await send(rename('Mine again'), { id: 'c2', result: clash('title', 'Mine again', 'Theirs again') });

    await vi.waitFor(async () => expect((await aside()).map((row) => row.id)).toEqual(['c2']));
  });
});

describe('a refusal', () => {
  const refusal = { outcome: 'refused', reason: 'Only the owner may rename that' };

  it('shows the change, when, and the sentence, with Resend, Discard and Copy where it carries text', async () => {
    const { send, aside, draw } = await setup();
    await send(rename('A better name'), { id: 'c1', result: refusal });
    await vi.waitFor(async () => expect(await aside()).toHaveLength(1));

    const text = await draw();

    expect(text).toContain('Renamed 09:14 · A better name');
    expect(text).toContain('Only the owner may rename that');
    expect(text).toContain('[Resend] [Discard] [Copy]');
  });

  it('has no Copy where the change carries no text', async () => {
    const { send, aside, draw } = await setup();
    await send({ kind: 'state', todo: 'AAA-1', state: 'done' }, { id: 'c1', result: refusal });
    await vi.waitFor(async () => expect(await aside()).toHaveLength(1));

    const text = await draw();

    expect(text).toContain('[Resend] [Discard]');
    expect(text).not.toContain('Copy');
  });

  it('has Copy for a comment, and copies its body', async () => {
    const { send, aside, titles } = await setup();
    await send({ kind: 'comment', todo: 'AAA-1', body: 'Please look at this' }, { id: 'c1', result: refusal });
    await vi.waitFor(async () => expect(await aside()).toHaveLength(1));

    const [question] = questionsFrom(await aside(), await titles());

    expect(question).toMatchObject({ kind: 'refused', text: 'Please look at this' });
  });

  it('Resend queues the change again under its own id and sends it', async () => {
    const { keep, hatch, send, aside, posted } = await setup();
    await send(rename('A better name'), { id: 'c1', result: refusal });
    await vi.waitFor(async () => expect(await aside()).toHaveLength(1));
    hatch.changes.answer('c1', { outcome: 'written', key: 'AAA-1' });

    await keep.resendAside('c1');

    await vi.waitFor(() => expect(posted().filter((change) => change.id === 'c1')).toHaveLength(2));
    await vi.waitFor(async () => expect(await aside()).toEqual([]));
  });

  it('Discard lets it go, and sends nothing', async () => {
    const { keep, send, aside, posted } = await setup();
    await send(rename('A better name'), { id: 'c1', result: refusal });
    await vi.waitFor(async () => expect(await aside()).toHaveLength(1));

    await keep.discardAside('c1');

    expect(await aside()).toEqual([]);
    expect(await keep.readChanges()).toEqual([]);
    expect(posted()).toHaveLength(1);
  });

  it('is quiet where another window already answered it', async () => {
    const { keep } = await setup();

    await expect(keep.discardAside('nope')).resolves.toBeUndefined();
    await expect(keep.resendAside('nope')).resolves.toBeUndefined();
  });
});

describe('<ClashQuestions>', () => {
  const actions: ClashActions = { decide: () => {}, undo: () => {}, resend: () => {}, discard: () => {}, copy: () => {} };

  it('says so where nothing needs the person', () => {
    expect(words(renderToStaticMarkup(<ClashQuestions questions={[]} decided={null} actions={actions} />))).toBe('Nothing needs you now.');
  });
});
