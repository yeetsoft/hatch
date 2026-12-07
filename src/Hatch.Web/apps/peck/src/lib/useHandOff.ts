import { useEffect, useRef, useState, useSyncExternalStore } from 'react';
import { keep, type ShownList, type ShownTodo } from '../keep';
import type { ListMember } from '../keep/types';
import type { HandOffTo } from '../components/HandOffSheet';
import { myAgent } from './myAgent';
import { useFocusBack } from './useFocusBack';

/** The offer of Undo that follows a hand-off, in the shape `UndoBar` takes. */
export type HandOffOffer = { what: string; title: string; /** The todo handed off, for a screen that has moved on from it. */ key: string };

/**
 * The people a todo can go to: everybody on the list but the person, by name as
 * Sort reads it. Never a key (the person's agent is `myAgent`'s), and none where
 * nobody else is on the list.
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
  const agent = myAgent(full?.members, ownerName);
  // A todo the agent already has has nowhere to go: handing it on is not offered.
  const agentHasIt = agentHasTodo(todo, agent);

  let offer: HandOffOffer | null = null;
  if (held && full) {
    const handed = full.open.find((one) => one.key === held.todo);
    const what = handedTo(held.to, full.members, agent);
    if (handed && what) offer = { what, title: handed.title, key: handed.key };
  }

  return {
    members,
    /** The person's agent in this list, or null. The sheet lists it first; Focus and the comment bar read it too. */
    agent,
    /** Somebody besides the person is on the list, or the person has an agent, and the agent does not already have the todo. */
    canHandOff: (members.length > 0 || agent !== null) && !agentHasIt,
    /** The person has an agent, the todo is open, and the agent does not already have it: the one thing that offers asking it. */
    canAsk: canAskAgent(todo, agent),
    /** Opens the sheet; `from` is the control pressed. */
    start(from?: HTMLElement | null) {
      opener.current = from ?? null;
      setOpen(true);
    },
    /** What `HandOffSheet` takes while it is open; null while it is shut. */
    sheet: open && todo
      ? {
          members,
          agent,
          onClose: () => setOpen(false),
          onHandOff: (to: HandOffTo, note?: string) => handOff(todo, to, note),
        }
      : null,
    /** Hands the todo to the person's own agent, with the note if there is one, trimmed. Does nothing where there is no agent or no todo. */
    ask(note?: string) {
      if (!agent || !todo) return;
      handOff(todo, { kind: 'key', id: agent.id }, askNote(note));
    },
    offer,
    /** Takes the held hand-off back, sending nothing. Answers the key of the todo it was, or null where nothing was held to take back. */
    undo: (): string | null => {
      const key = keep.handoff.current()?.todo ?? null;
      return keep.handoff.undo() ? key : null;
    },
  };
}

/** The todo is the person's agent's already. */
export function agentHasTodo(todo: Pick<ShownTodo, 'assignee'> | undefined, agent: { id: string } | null): boolean {
  return agent !== null && todo?.assignee?.kind === 'key' && todo.assignee.id === agent.id;
}

/** Asking the agent is offered: there is one, the todo is open, and it is not the agent's already. */
export function canAskAgent(todo: Pick<ShownTodo, 'state' | 'assignee'> | undefined, agent: { id: string } | null): boolean {
  return agent !== null && todo?.state === 'open' && !agentHasTodo(todo, agent);
}

/** The note `ask` sends: trimmed, and left out where it is blank or there is none. */
export function askNote(note: string | undefined): string | undefined {
  const trimmed = note?.trim();
  return trimmed === '' ? undefined : trimmed;
}

/** The words Undo carries: the person's name, or "your agent" where it went to the person's own agent. Null where the recipient is not on the list. */
export function handedTo(to: HandOffTo, members: readonly ListMember[], agent: { id: string } | null): string | null {
  if (to.kind === 'key') return agent?.id === to.id ? 'Handed to your agent' : null;
  const person = members.find((member) => member.personId === to.id);
  return person ? `Handed to ${person.name}` : null;
}

/** Holds a hand-off of `todo` to `to` for the few seconds Undo lasts. A todo the phone does not hold is refused, and nothing is held. */
function handOff(todo: ShownTodo, to: HandOffTo, note?: string) {
  const input = { kind: 'handoff' as const, todo: todo.key, to, ...(note === undefined ? {} : { note }) };
  void keep.handoff.hold(input).catch(() => undefined);
}
