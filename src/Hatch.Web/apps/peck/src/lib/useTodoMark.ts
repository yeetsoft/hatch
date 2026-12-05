import { useEffect, useState, useSyncExternalStore } from 'react';
import { keep } from '../keep';
import { createTodoMark, namesOf, type TodoMarkView } from './todoMarkStore';

const timers = {
  setTimeout: (run: () => void, ms: number) => globalThis.setTimeout(run, ms),
  clearTimeout: (handle: unknown) => globalThis.clearTimeout(handle as number),
};

const server = () => null;

/** A store, and the todo it is for: by the id of its make where it was made here, since that stays as its key changes. */
const storeFor = (key: string, madeId?: string) => ({
  todo: madeId ?? key,
  store: createTodoMark({ keep, timers, keys: namesOf(key, madeId) }),
});

/**
 * The mark for the todo with this key, or null for none; moves as it changes.
 * `madeId` is the id of the change that made it, for a todo made on this phone:
 * a caller that goes on passing it once the todo has its key, from the same
 * mounted component, keeps the mark across the swap.
 */
export function useTodoMark(key: string, madeId?: string): TodoMarkView | null {
  const [held, setHeld] = useState(() => storeFor(key, madeId));
  // Another todo in the same place starts again; another name for the same one does not.
  if (held.todo !== (madeId ?? key)) setHeld(storeFor(key, madeId));
  const { store } = held;

  useEffect(() => store.rename(namesOf(key, madeId)), [store, key, madeId]);

  return useSyncExternalStore(store.subscribe, store.get, server);
}
