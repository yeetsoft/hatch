import { useEffect, useRef, useState } from "react";
import { keep, type ChangeInput, type ShownList } from "../keep";
import { UNDO_MS } from "../keep/pickTimer";
import { dropChanges, reopenChanges, tickChanges, type Tick } from "./tick";

/**
 * Makes `changes` for `key`, one after another: each is laid over the copy
 * before the next is checked against it. `making` holds the todos with a close
 * or a take-back under way, so `key` is in it until the last is kept; `then`
 * runs only if every one was. A phone that refuses, or cannot save, leaves the
 * todo as it was and `then` unrun.
 */
export async function makeInOrder(making: Set<string>, key: string, changes: ChangeInput[], send: (change: ChangeInput) => Promise<unknown>, then?: () => void) {
  making.add(key);
  try {
    for (const change of changes) await send(change);
    then?.();
  } catch {
    // Nothing changed: the todo stays as it was.
  } finally {
    making.delete(key);
  }
}

/** The offer of Undo that follows a tick or a drop: which todo, what it was called, what was done, and the changes that put it back. */
export type Offer = {
  id: number;
  key: string;
  title: string;
  what: "Done" | "Dropped";
  undo: ChangeInput[];
};

export type Closing = {
  /** Marks the open todo done, and offers Undo. `then` runs once the done is kept, and not if it is refused. */
  tick: (key: string, then?: () => void) => void;
  /** Drops the open todo, and offers Undo. */
  drop: (key: string) => void;
  /** Opens a done or dropped todo again, at the top of Before the line. Offers nothing. */
  reopen: (key: string) => void;
  /** Takes the offered tick or drop back. */
  undo: () => void;
  /** What is on offer now, for a few seconds after a tick or a drop; null between. */
  offer: Offer | null;
};

/**
 * Closing a todo and opening it again, for a list's screen and for a todo's own
 * page: the changes `lib/tick.ts` works out, made one after another, the offer
 * of Undo and the few seconds it lasts. `full` is the list as shown, with every
 * waiting change laid over it. A todo with a tick or a take-back being made is
 * left alone until that is done, so a second tap meanwhile does not make it
 * twice. A change the phone refuses leaves the todo as it was.
 */
export function useClosing(
  full: ShownList["full"] | null | undefined,
): Closing {
  const [offer, setOffer] = useState<Offer | null>(null);
  // Todos with a close or a take-back being made, so a second tap meanwhile does not make it twice.
  const making = useRef(new Set<string>());
  const offers = useRef(0);

  // The offer lasts a few seconds, and the next one starts them again.
  useEffect(() => {
    if (offer === null) return;
    const timer = setTimeout(
      () => setOffer((held) => (held?.id === offer.id ? null : held)),
      UNDO_MS,
    );
    return () => clearTimeout(timer);
  }, [offer]);

  const make = (key: string, changes: ChangeInput[], then?: () => void) => makeInOrder(making.current, key, changes, (change) => keep.change(change), then);

  function close(
    key: string,
    what: Offer["what"],
    work: (list: ShownList["full"], key: string) => Tick | null,
    then?: () => void,
  ) {
    if (!full || making.current.has(key)) return;
    const todo = full.open.find((one) => one.key === key);
    const closed = todo && work(full, key);
    // Already closed in the copy: nothing to close.
    if (!todo || !closed) return;
    void make(key, [closed.done], () => {
      setOffer({
        id: ++offers.current,
        key,
        title: todo.title,
        what,
        undo: closed.undo,
      });
      then?.();
    });
  }

  return {
    offer,
    tick: (key, then) => close(key, "Done", tickChanges, then),
    drop: (key) => close(key, "Dropped", dropChanges),
    undo() {
      if (offer === null || making.current.has(offer.key)) return;
      const { key, undo: changes } = offer;
      setOffer(null);
      void make(key, changes);
    },
    reopen(key) {
      if (!full || making.current.has(key)) return;
      const changes = reopenChanges(full, key);
      if (changes) void make(key, changes);
    },
  };
}
