import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

/* There is no DOM here to render into, so React's hooks are stood in for, by the order they are called in:
   state and refs keep their values in slots, and an effect is run, and cleaned up, when its dependencies change.
   `CaptureBar` is then called as a function, and what it returns is a `CaptureView` element whose props are
   the bar as drawn: a test types, presses Enter and taps the card's buttons by calling them. `act` batches the
   setters called inside it into one render, as React does; outside it a setter renders at once. It lives in
   its own file because the stand-in would break the markup tests of `CaptureBar.test.tsx`. */
type Slot = { value?: unknown; deps?: unknown[]; cleanup?: void | (() => void) };
let slots: Slot[] = [];
let cursor = 0;
let dirty = false;
let inAct = false;
let pending: (() => void)[] = [];

vi.mock('react', async () => {
  const actual = await vi.importActual<typeof import('react')>('react');
  const slot = () => {
    const at = cursor++;
    slots[at] ??= {};
    return slots[at];
  };
  const effect = (run: () => void | (() => void), deps?: unknown[]) => {
    const one = slot();
    const same = one.deps && deps && one.deps.length === deps.length && deps.every((dep, index) => Object.is(dep, one.deps![index]));
    if (same) return;
    pending.push(() => {
      if (typeof one.cleanup === 'function') one.cleanup();
      one.cleanup = run();
      one.deps = deps;
    });
  };
  return {
    ...actual,
    useState: (init: unknown) => {
      const one = slot();
      if (!('value' in one)) one.value = init;
      return [
        one.value,
        (next: unknown) => {
          const to = typeof next === 'function' ? (next as (current: unknown) => unknown)(one.value) : next;
          // As React does, a setter that changes nothing draws nothing.
          if (Object.is(to, one.value)) return;
          one.value = to;
          dirty = true;
          if (!inAct) flush();
        },
      ];
    },
    useRef: (init: unknown) => {
      const one = slot();
      if (!('value' in one)) one.value = { current: init };
      return one.value;
    },
    useEffect: effect,
    useLayoutEffect: effect,
    useId: () => 'id',
  };
});

const todo = (key: string, title: string, overrides: Record<string, unknown> = {}) => ({ key, title, state: 'open', askedBy: { name: 'Dana', personId: null }, comments: [], ...overrides });
let open: ReturnType<typeof todo>[] = [];
const shownList = () => ({ kind: 'found', list: { heard: [], full: { open, closed: [], members: [] } } });

const change = vi.fn(async (_input: unknown) => ({ id: 'queued' }));
const countInMeeting = vi.fn(async (_input: unknown) => ({ id: 'counted' }));
const makeInMeeting = vi.fn(async (_fields: unknown) => ({ id: 'made' }));

vi.mock('../keep', () => ({
  keep: {
    change: (input: unknown) => change(input),
    countInMeeting: (input: unknown) => countInMeeting(input),
    makeInMeeting: (fields: unknown) => makeInMeeting(fields),
    shownList: async () => undefined,
  },
}));
vi.mock('../lib/useShownList', () => ({ useShownList: () => shownList() }));
vi.mock('../lib/useKeyboardInset', () => ({ useKeyboardInset: () => {} }));
vi.mock('../lib/useNow', () => ({ useNow: () => new Date(2026, 11, 6, 9, 0) }));

const { CaptureBar, REPEAT_PAUSE_MS, COUNTED_MS } = await import('./CaptureBar');

type Props = {
  text: string;
  repeat?: { title: string; askedBy: string | null; times: number };
  status?: string | null;
  onType: (text: string, caret: number) => void;
  onSubmit: () => void;
  onCount: () => void;
  onAddNew: () => void;
  onEscape: () => void;
};

let meeting: Parameters<typeof CaptureBar>[0]['meeting'];
let view: Props;

/** Draws the bar from its slots, then runs the effects that drawing asked for. */
function draw() {
  cursor = 0;
  pending = [];
  const element = CaptureBar({ listKey: 'AAA', meeting }) as unknown as { props: Props };
  view = element.props;
  const effects = pending;
  pending = [];
  // Effects set state as an event does: drawn again once they have all run.
  const was = inAct;
  inAct = true;
  for (const run of effects) run();
  inAct = was;
}

function flush() {
  for (let guard = 0; dirty && guard < 20; guard += 1) {
    dirty = false;
    draw();
  }
}

/** Runs `step`, then draws once for everything it set. */
function act(step: () => void) {
  inAct = true;
  try {
    step();
  } finally {
    inAct = false;
  }
  flush();
}

const type = (text: string) => act(() => view.onType(text, text.length));
const wait = (ms: number) => act(() => void vi.advanceTimersByTime(ms));
const settle = async () => {
  await vi.advanceTimersByTimeAsync(0);
  flush();
};
const sentMakes = () => makeInMeeting.mock.calls.length + change.mock.calls.filter(([input]) => (input as { kind: string }).kind === 'make').length;

beforeEach(() => {
  vi.useFakeTimers();
  slots = [];
  dirty = false;
  inAct = false;
  meeting = undefined;
  open = [todo('AAA-1', 'Price Android work'), todo('AAA-2', 'Call Sam')];
  change.mockReset();
  countInMeeting.mockReset();
  makeInMeeting.mockReset();
  change.mockImplementation(async () => ({ id: 'queued' }));
  countInMeeting.mockImplementation(async () => ({ id: 'counted' }));
  makeInMeeting.mockImplementation(async () => ({ id: 'made' }));
  draw();
});

afterEach(() => {
  vi.useRealTimers();
});

describe('catching a repeat ask in the capture bar', () => {
  it('shows the card after the pause, and not before', () => {
    type('Price the Android work');
    expect(view.repeat).toBeUndefined();

    wait(REPEAT_PAUSE_MS - 1);
    expect(view.repeat).toBeUndefined();

    wait(1);
    expect(view.repeat).toEqual({ title: 'Price Android work', askedBy: 'Dana', times: 1 });
  });

  it('shows no card for a line that matches nothing', () => {
    type('Order the seed');
    wait(REPEAT_PAUSE_MS);

    expect(view.repeat).toBeUndefined();
  });

  it('hides the card at once when typing resumes, and brings it back after the pause', () => {
    type('Price the Android work');
    wait(REPEAT_PAUSE_MS);
    expect(view.repeat).toBeDefined();

    type('Price the Android work now');
    expect(view.repeat).toBeUndefined();
    wait(REPEAT_PAUSE_MS);
    expect(view.repeat).toBeDefined();
  });

  it('shows the card on Enter before the pause, and files and counts nothing', async () => {
    type('Price the Android work');
    act(() => view.onSubmit());
    await settle();

    expect(view.repeat).toBeDefined();
    expect(view.text).toBe('Price the Android work');
    expect(change).not.toHaveBeenCalled();
    expect(makeInMeeting).not.toHaveBeenCalled();
  });

  it('makes the todo on Enter where nothing matches', async () => {
    type('Order the seed');
    act(() => view.onSubmit());
    await settle();

    expect(change).toHaveBeenCalledWith(expect.objectContaining({ kind: 'make', list: 'AAA', fields: expect.objectContaining({ title: 'Order the seed' }) }));
  });

  it('counts the match on Enter with the card showing: one comment carrying the repeat, and the line cleared', async () => {
    type('Price the Android work');
    wait(REPEAT_PAUSE_MS);
    act(() => view.onSubmit());
    await settle();

    expect(change).toHaveBeenCalledTimes(1);
    expect(change).toHaveBeenCalledWith({ kind: 'comment', todo: 'AAA-1', body: 'Asked again.', repeat: {} });
    expect(sentMakes()).toBe(0);
    expect(view.text).toBe('');
    expect(view.repeat).toBeUndefined();
  });

  it('counts with the Count it button, and says what was counted for four seconds', async () => {
    open = [todo('AAA-1', 'Price Android work', { comments: [{ id: 1, author: 'Mary', body: 'Asked again.', kind: 'repeat', createdAt: '2026-12-02T09:00:00Z' }] })];
    draw();
    type('Price the Android work');
    wait(REPEAT_PAUSE_MS);
    expect(view.repeat?.times).toBe(2);

    act(() => view.onCount());
    await settle();

    expect(view.status).toBe('Counted on “Price Android work” · asked 3 times');
    wait(COUNTED_MS - 1);
    expect(view.status).not.toBeNull();
    wait(1);
    expect(view.status).toBeNull();
  });

  it('puts the line back where nothing was kept', async () => {
    change.mockRejectedValueOnce(new Error('no'));
    type('Price the Android work');
    wait(REPEAT_PAUSE_MS);
    act(() => view.onCount());
    expect(view.text).toBe('');
    await settle();

    expect(view.text).toBe('Price the Android work');
    expect(view.status ?? null).toBeNull();
  });

  it('adds as new on the button: makes the todo, and the same words have no card on a retry', async () => {
    type('Price the Android work');
    wait(REPEAT_PAUSE_MS);
    act(() => view.onAddNew());
    await settle();

    expect(change).toHaveBeenCalledTimes(1);
    expect(change).toHaveBeenCalledWith(expect.objectContaining({ kind: 'make', fields: expect.objectContaining({ title: 'Price the Android work' }) }));

    // The same words, typed again, show no card, and Enter makes the todo.
    type('price ANDROID work');
    wait(REPEAT_PAUSE_MS);
    expect(view.repeat).toBeUndefined();
    act(() => view.onSubmit());
    await settle();
    expect(sentMakes()).toBe(2);
  });

  it('closes the card on Escape and keeps the line; Enter then makes the todo', async () => {
    type('Price the Android work');
    wait(REPEAT_PAUSE_MS);
    act(() => view.onEscape());

    expect(view.repeat).toBeUndefined();
    expect(view.text).toBe('Price the Android work');
    expect(change).not.toHaveBeenCalled();

    act(() => view.onSubmit());
    await settle();
    expect(sentMakes()).toBe(1);
  });

  it('forgets a decline when the words change, a cleared line included', () => {
    type('Price the Android work');
    wait(REPEAT_PAUSE_MS);
    act(() => view.onEscape());

    // Marks and capitals are not new words: still declined.
    type('PRICE the Android work!');
    wait(REPEAT_PAUSE_MS);
    expect(view.repeat).toBeUndefined();

    type('');
    type('Price the Android work');
    wait(REPEAT_PAUSE_MS);
    expect(view.repeat).toBeDefined();
  });

  it('considers only open todos', () => {
    open = [todo('AAA-1', 'Price Android work', { state: 'done' })];
    draw();
    type('Price the Android work');
    wait(REPEAT_PAUSE_MS);

    expect(view.repeat).toBeUndefined();
  });
});

describe('a repeat ask in a meeting', () => {
  beforeEach(() => {
    meeting = { name: 'Fernhill weekly', asker: { name: 'Theo', personId: 'p2' }, people: [{ name: 'Theo', personId: 'p2' }] };
    draw();
  });

  it('counts through the meeting, with its name and the person chosen as asking', async () => {
    type('Price the Android work');
    wait(REPEAT_PAUSE_MS);
    act(() => view.onCount());
    await settle();

    expect(countInMeeting).toHaveBeenCalledWith({ todo: 'AAA-1', title: 'Price the Android work', repeat: { askedBy: { name: 'Theo', personId: 'p2' }, meeting: 'Fernhill weekly' } });
    expect(change).not.toHaveBeenCalled();
  });

  it('takes the @name in the line over the chip', async () => {
    type('Price the Android work @Dana');
    wait(REPEAT_PAUSE_MS);
    act(() => view.onCount());
    await settle();

    expect(countInMeeting).toHaveBeenCalledWith({ todo: 'AAA-1', title: 'Price the Android work', repeat: { askedBy: { name: 'Dana' }, meeting: 'Fernhill weekly' } });
  });

  it('makes the todo in the meeting on Add as new', async () => {
    type('Price the Android work');
    wait(REPEAT_PAUSE_MS);
    act(() => view.onAddNew());
    await settle();

    expect(makeInMeeting).toHaveBeenCalledTimes(1);
    expect(countInMeeting).not.toHaveBeenCalled();
  });
});
