import { useEffect, useRef, useState, useSyncExternalStore } from 'react';
import { keep, type ShownList, type ShownTodo } from '../keep';
import type { ListMember } from '../keep/types';
import { useFocusBack } from './useFocusBack';

/** The offer of Undo that follows a hand-off, in the shape `UndoBar` takes. */
export type HandOffOffer = { what: string; title: string; /** The todo handed off, for a screen that has moved on from it. */ key: string };

/**
 * The people a todo can go to: everybody on the list but the person, by name as
 * Sort reads it. Never a key, never nobody.
 */
export function otherMembers(full: Pick<ShownList['full'], 'members'> | null | undefined, ownerName: string | undefined): ListMember[] {
  return full ? full.members.filter((member) => member.name !== ownerName) : [];
}

/**
 * Handing a todo to somebody from its page or from Focus: the sheet's state, the
 * hand-off held on the phone for a few seconds to undo (`keep.handoff`), and the
 * offer of Undo that shows while it waits. `todo` is the one on screen. `full` is the list as shown, which
 * already has the held hand-off laid over it, so the todo reads as theirs at once.
 * Leaving the screen sends a hand-off still held, as Sort sends on leaving.
 */
export function useHandOff({ full, todo, ownerName }: { full: ShownList['full'] | null | undefined; todo: ShownTodo | undefined; ownerName: string | undefined }) {
  const [open, setOpen] = useState(false);
  // The control that opened the sheet, which gets the focus back when it shuts.
  const opener = useRef<HTMLElement | null>(null);
  useFocusBack(open, opener);
  const held = useSyncExternalStore(keep.handoff.subscribe, keep.handoff.current);

  // Leaving sends what is held: a person who has gone has no use for Undo.
  useEffect(() => () => void keep.handoff.flush(), []);

  const members = otherMembers(full, ownerName);

  let offer: HandOffOffer | null = null;
  if (held && full) {
    const handed = full.open.find((one) => one.key === held.todo);
    const to = full.members.find((member) => member.personId === held.to.id);
    if (handed && to) offer = { what: `Handed to ${to.name}`, title: handed.title, key: handed.key };
  }

  return {
    members,
    /** Somebody besides the person is on the list. */
    canHandOff: members.length > 0,
    /** Opens the sheet; `from` is the control pressed. */
    start(from?: HTMLElement | null) {
      opener.current = from ?? null;
      setOpen(true);
    },
    /** What `HandOffSheet` takes while it is open; null while it is shut. */
    sheet: open && todo
      ? {
          members,
          onClose: () => setOpen(false),
          onHandOff: (personId: string, note?: string) => handOff(todo, personId, note),
        }
      : null,
    offer,
    /** Takes the held hand-off back, sending nothing. Answers the key of the todo it was, or null where nothing was held to take back. */
    undo: (): string | null => {
      const key = keep.handoff.current()?.todo ?? null;
      return keep.handoff.undo() ? key : null;
    },
  };
}

/** Holds a hand-off of `todo` to `personId` for the few seconds Undo lasts. A todo the phone does not hold is refused, and nothing is held. */
function handOff(todo: ShownTodo, personId: string, note?: string) {
  const input = { kind: 'handoff' as const, todo: todo.key, to: { kind: 'person' as const, id: personId }, ...(note === undefined ? {} : { note }) };
  void keep.handoff.hold(input).catch(() => undefined);
}
