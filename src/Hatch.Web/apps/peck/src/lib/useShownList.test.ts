import { afterEach, describe, expect, it, vi } from 'vitest';
import type { ShownList, Status } from '../keep';

/* There is no DOM here to render into, so React is stood in for. `useState`
   keeps its values in slots, by the order the hooks are called in; the effect
   is kept, and run and cleaned up by hand, as useBusy.test.ts does;
   `useSyncExternalStore` reads the snapshot. A `setState` made while rendering
   is answered as React answers it, by rendering again: see `render`. */
let slots: unknown[] = [];
let cursor = 0;
let setDuringRender = false;
let rendering = false;
let effect: (() => void | (() => void)) | undefined;
let cleanup: (() => void) | undefined;

vi.mock('react', () => ({
  useSyncExternalStore: (_subscribe: unknown, get: () => unknown) => get(),
  useState: (init: unknown) => {
    const at = cursor++;
    if (at >= slots.length) slots[at] = init;
    return [
      slots[at],
      (next: unknown) => {
        slots[at] = next;
        if (rendering) setDuringRender = true;
      },
    ];
  },
  useEffect: (run: () => void | (() => void)) => {
    effect = run;
  },
}));

const shownList = vi.fn();
let kept = 1;
const status = vi.fn<() => Status>(() => ({ lastTried: null, failure: null }));

vi.mock('../keep', () => ({
  keep: {
    subscribe: () => () => {},
    version: () => kept,
    shownList,
    status,
  },
}));

const { useShownList } = await import('./useShownList');
type State = ReturnType<typeof useShownList>;
/* Called by the helper below, which is no component: under a name without `use`, so the hook rules leave it be. */
const readList = useShownList;

const flush = () => Promise.resolve().then(() => Promise.resolve());

/** One render of the hook, and the ones it asks for, as React does: what it answers once nothing more is set. */
function render(key: string, held = false): State {
  let answer: State;
  do {
    cursor = 0;
    setDuringRender = false;
    rendering = true;
    answer = readList(key, held);
    rendering = false;
  } while (setDuringRender);
  return answer;
}

/** Renders, then runs the effect the render left, as a mounted component does, and lets its read land. */
async function renderAndRead(key: string, held = false): Promise<State> {
  render(key, held);
  cleanup?.();
  cleanup = effect!() ?? undefined;
  await flush();
  return render(key, held);
}

const listOf = (mark: string) => ({ key: 'AAA', mark }) as unknown as ShownList;
const found = (mark: string) => ({ kind: 'found', list: listOf(mark) });

afterEach(() => {
  cleanup?.();
  cleanup = undefined;
  effect = undefined;
  slots = [];
  kept = 1;
  shownList.mockReset();
  status.mockReset();
});

describe('useShownList', () => {
  it('answers found once the list is read', async () => {
    shownList.mockResolvedValue(listOf('one'));

    expect(await renderAndRead('AAA')).toEqual(found('one'));
  });

  it('answers none once Hatch has been tried and the list is not there', async () => {
    shownList.mockResolvedValue(undefined);
    status.mockReturnValue({ lastTried: 1000, failure: null });

    expect(await renderAndRead('AAA')).toEqual({ kind: 'none' });
  });

  it('stays loading, never none, before Hatch has been tried once', async () => {
    shownList.mockResolvedValue(undefined);
    status.mockReturnValue({ lastTried: null, failure: null });

    expect(await renderAndRead('AAA')).toEqual({ kind: 'loading' });
  });

  it('drops an answer that comes back after the effect was cleaned up', async () => {
    let resolve!: (value: ShownList | undefined) => void;
    shownList.mockReturnValue(new Promise((r) => (resolve = r)));

    render('AAA');
    effect!()?.();
    resolve(listOf('late'));
    await flush();

    expect(render('AAA')).toEqual({ kind: 'loading' });
  });
});

describe('useShownList held', () => {
  it('shows nothing of a change made while it is held, and shows it on release', async () => {
    shownList.mockResolvedValue(listOf('one'));
    await renderAndRead('AAA');

    // A row is lifted: the list as it stands is held.
    expect(render('AAA', true)).toEqual(found('one'));

    // Somebody else's new order is kept and read, behind the hold.
    kept = 2;
    shownList.mockResolvedValue(listOf('two'));
    expect(await renderAndRead('AAA', true)).toEqual(found('one'));

    // The drop is let go: the newest read shows in that render.
    expect(render('AAA', false)).toEqual(found('two'));
  });

  it('keeps showing the held list after release until the read at the newest version is in', async () => {
    shownList.mockResolvedValue(listOf('one'));
    await renderAndRead('AAA');
    render('AAA', true);

    // The drop is kept: `keep` moves, and its read is still on its way.
    kept = 2;
    let arrive!: (value: ShownList) => void;
    shownList.mockReturnValue(new Promise<ShownList>((r) => (arrive = r)));
    render('AAA', true);
    cleanup?.();
    cleanup = effect!() ?? undefined;

    expect(render('AAA', false)).toEqual(found('one'));

    arrive(listOf('two'));
    await flush();
    expect(render('AAA', false)).toEqual(found('two'));
  });

  it('shows each read at once when nothing is held', async () => {
    shownList.mockResolvedValue(listOf('one'));
    await renderAndRead('AAA');

    kept = 2;
    shownList.mockResolvedValue(listOf('two'));
    expect(await renderAndRead('AAA')).toEqual(found('two'));
  });
});
