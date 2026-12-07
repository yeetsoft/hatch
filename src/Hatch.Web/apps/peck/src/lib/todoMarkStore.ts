/**
 * One todo's mark, read from `keep` and told to whoever subscribes, as
 * `standing` is for the strip.
 */
import { todoOf, whatOf, type Aside, type Waiting } from '../keep/changes';
import type { SendState } from '../keep/send';
import { createLinger, type LingerTimers } from './linger';
import { asideTodos, markFormOf, SENT_LINGERS_MS, wasSent, type MarkForm } from './todoMark';

/** What the mark says: its form, and what was done last and when, where that is known. */
export type TodoMarkView = { form: MarkForm; latest: Waiting['latest'] };

/** What a mark reads of `keep`. */
export type TodoMarkKeep = {
  waitingOn(todo: string): Promise<Waiting>;
  readAside(): Promise<Aside[]>;
  sendState(): SendState;
  subscribe(listener: () => void): () => void;
};

export type TodoMarkStore = {
  /** Null where there is no mark. */
  get(): TodoMarkView | null;
  subscribe(listener: () => void): () => void;
  /** Tells it the names the todo goes by now, once the one made here has its key. */
  rename(keys: readonly string[]): void;
};

/** The names a todo goes by: its key, and the id of the make where it was made here. */
export function namesOf(key: string, madeId?: string): string[] {
  return madeId === undefined || madeId === key ? [key] : [key, madeId];
}

/** What waits under every name, with the latest of them. */
function together(waits: readonly Waiting[]): Waiting {
  const latest = waits.map((wait) => wait.latest).filter((one) => one !== null);
  return {
    count: waits.reduce((count, wait) => count + wait.count, 0),
    latest: latest.sort((a, b) => a.at - b.at).at(-1) ?? null,
  };
}

/** What the last change held for the person did to the todo; null where none is held. */
function heldBack(aside: readonly Aside[], keys: readonly string[]): Waiting['latest'] {
  const own = aside.map((one) => one.change).filter((change) => keys.includes(todoOf(change) ?? ''));
  const last = own.sort((a, b) => a.madeAt - b.madeAt).at(-1);
  return last && last.kind !== 'today' && last.kind !== 'pick' && last.kind !== 'clock' ? { what: whatOf(last), at: last.madeAt } : null;
}

export function createTodoMark({ keep, timers, keys }: { keep: TodoMarkKeep; timers: LingerTimers; keys: readonly string[] }): TodoMarkStore {
  let names = keys;
  let snapshot: TodoMarkView | null = null;
  const listeners = new Set<() => void>();

  let unsubscribe: (() => void) | null = null;
  let reading = 0;
  let read: { waiting: Waiting; aside: Aside[]; send: SendState } | null = null;
  /** Kept for a mark that says sent, since nothing waits by then to say what was. */
  let had: Waiting['latest'] = null;
  const linger = createLinger(SENT_LINGERS_MS, timers, () => show());

  function replace(next: TodoMarkView | null) {
    if (JSON.stringify(next) === JSON.stringify(snapshot)) return;
    snapshot = next;
    for (const listener of [...listeners]) listener();
  }

  function show() {
    if (!read) return;
    const { waiting, aside, send } = read;
    const found = markFormOf({ waiting, sendState: send, asideKeys: asideTodos(aside), keys: names });
    // Sent is said only while it lingers, however long the sender goes on saying it.
    const form = found !== null && found !== 'sent' ? found : linger.on() ? 'sent' : null;
    had = waiting.latest ?? heldBack(aside, names) ?? had;
    replace(form === null ? null : { form, latest: had });
  }

  /** Asked the moment anything moves, so that no send comes and goes between two reads. */
  const watch = () => linger.see(wasSent(keep.sendState(), names));

  async function look() {
    watch();
    const mine = ++reading;
    const asked = names;
    let waits: Waiting[];
    let aside: Aside[];
    try {
      [waits, aside] = await Promise.all([Promise.all(asked.map((name) => keep.waitingOn(name))), keep.readAside()]);
    } catch {
      // The phone's own storage failing is HA-3061's to tell; the mark says nothing of it.
      if (mine !== reading) return;
      read = null;
      replace(null);
      return;
    }
    // A later look has started: it will answer, and this one is stale.
    if (mine !== reading) return;

    read = { waiting: together(waits), aside, send: keep.sendState() };
    show();
  }

  const again = () => void look();

  return {
    get: () => snapshot,
    subscribe(listener) {
      listeners.add(listener);
      if (listeners.size === 1) {
        unsubscribe = keep.subscribe(again);
        again();
      }
      return () => {
        listeners.delete(listener);
        if (listeners.size > 0) return;
        unsubscribe?.();
        unsubscribe = null;
        linger.stop();
        // Anything still being read is dropped.
        reading++;
      };
    },
    rename(next) {
      if (next.join('\n') === names.join('\n')) return;
      names = next;
      if (listeners.size > 0) again();
    },
  };
}
