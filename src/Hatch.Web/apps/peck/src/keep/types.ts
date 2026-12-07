/**
 * The shapes of what Hatch answers for a list, as `api-reference.md#a-whole-list`
 * and `GET /api/lists` describe them. Written by hand, since Peck takes nothing
 * from the board's code.
 */

/**
 * One person on a list. `agent` is the name of the key they have let in as their agent, and `agentId` its id,
 * which Hatch gives on the caller's own row alone. A copy kept before agents has neither: it reads as no agent.
 */
export type ListMember = { personId: string; name: string; role: string; agent?: string | null; agentId?: string | null };

/** One entry of `GET /api/lists`. */
export type ListSummary = {
  key: string;
  name: string;
  createdAt: string;
  members: ListMember[];
  myRole: string;
};

export type TodoComment = {
  id: number;
  author: string;
  body: string;
  kind: string;
  createdAt: string;
  /** When a person said this draft was sent, and who. Absent on a copy kept before Hatch sent them, and null on a draft nobody has marked. */
  sentAt?: string | null;
  sentBy?: string | null;
  [more: string]: unknown;
};

export type TodoEvent = {
  id: number;
  actor: string;
  kind: string;
  payload: unknown;
  at: string;
  arrivedAt?: string | null;
};

/**
 * A ticket a todo is tied to, as the whole-list read gives it. One the reader may
 * not see has a blank `key`, `title` and `column`; `landed` and `waits` still hold.
 * `waits` is whether the todo waits on it; `landed` is whether it has.
 *
 * `places` is how many columns the board draws (every one that is not deferred)
 * and `place` is the ticket's column among them, counting from 1: `places` for a
 * terminal column, `0` for a deferred one. A ticket the reader may not see has
 * `0` and `0`. A copy kept before Hatch sent them has neither, and reads as no
 * bar: see `lib/ticketProgress.ts`.
 */
export type TodoTicket = {
  key: string;
  title: string;
  column: string;
  landed: boolean;
  waits: boolean;
  /** Whether the todo is tied to it other than by waiting. A copy kept before Hatch sent this has none: read it as linked, so the row stays when the wait stops. */
  linked?: boolean;
  /** Named by a wait made with no signal: Hatch has not seen the key yet, so the title and column are blank until it takes the wait. */
  unchecked?: true;
  place?: number;
  places?: number;
};

/** One person's share of the time counted on a todo; `name` is null where the person is gone. */
export type TodoTimeShare = { personId: string; name: string | null; countedSeconds: number };

/** Who handed a todo over, when, and the comment that carried their note; null where it carried none. */
export type TodoGiven = { by: { kind: string; id: string; name: string }; at: string; commentId: number | null };

/** One todo, every field it has, as `GET /api/lists/{key}/full` answers it. */
export type TodoFull = {
  key: string;
  title: string;
  state: 'open' | 'done' | 'dropped';
  inInbox: boolean;
  askedBy: { name: string; personId: string | null } | null;
  source: { kind: string; quote: string | null; link: string | null; name: string | null } | null;
  dueAt: string | null;
  /** A copy kept before this was sent has none: read it as `needsTicket === true`. */
  needsTicket?: boolean;
  /** Whether the client's report leaves it out. A copy kept before this was sent has none: read it as `leftOutOfReport === true`. */
  leftOutOfReport?: boolean;
  /** The todo's notes, `""` where it has none. A copy kept before this was sent has none: read it as not known, never as empty. */
  description?: string;
  assignee: { kind: string; id: string; name: string } | null;
  createdAt: string;
  closedAt: string | null;
  /** A copy kept before this was sent has none: read it through `lib/ticketLinks.ts`. */
  tickets: TodoTicket[];
  /** The time counted on it, in all. A copy kept before this was sent has none: read it through `lib/timeShares.ts`. */
  countedSeconds?: number;
  /** The same time for each person, most seconds first. A copy kept before this was sent has none: read it through `lib/timeShares.ts`. */
  countedByPerson?: TodoTimeShare[];
  comments: TodoComment[];
  events: TodoEvent[];
  /** Who handed it over, where somebody did. A copy kept before this was sent has none: read it as null. */
  given?: TodoGiven | null;
};

/** `GET /api/lists/{key}/full`: a whole list. */
export type ListFull = {
  key: string;
  name: string;
  members: ListMember[];
  todayAfterKey: string | null;
  open: TodoFull[];
  closed: TodoFull[];
  askedByNames: string[];
  mark: string;
  asOf: string;
};

/**
 * One name a list has heard from, as `GET /api/lists/{key}/heard` answers it:
 * most recent first, then members who never asked (`lastHeardAt: null`, `count: 0`).
 * `personId` is a login id, the same kind as `ListMember.personId`.
 */
export type HeardName = { name: string; personId: string | null; lastHeardAt: string | null; count: number };

/** A todo as a screen reads it: Hatch's, with what waits on this phone laid over it. */
export type ShownTodo = TodoFull & {
  /** Made on this phone and not yet sent: its `key` is the id of the change that made it. */
  madeHere?: true;
  /** Marked done by a change still waiting on this phone: the time it shows is this phone's own tick, and nobody else's. */
  closedHere?: true;
  /** A ticket files from it when the change is sent. */
  filing?: { project: string; type: string; title?: string; description?: string };
};

/**
 * A board project the person may file a ticket into, as the phone keeps it: its key and name, and nothing else.
 * `GET /api/projects` answers every project the caller can see, so "may file into" is taken to mean "visible".
 */
export type KeptProject = { key: string; name: string };

/** A list as a screen reads it. */
export type ShownList = Omit<KeptList, 'full'> & {
  full: Omit<ListFull, 'open' | 'closed'> & { open: ShownTodo[]; closed: ShownTodo[] };
};

/** Why a refresh did not happen, for the strip that tells the person. */
export type Failure =
  /** Nothing of Hatch's answered: offline, or a sign-in page in the way. */
  | 'no-signal'
  /** Hatch answered, and does not know who is asking. */
  | 'signed-out'
  /** Hatch answered, and what it said was an error or could not be read. */
  | 'hatch-failing'
  /** The phone could not read or write its own database. */
  | 'storage';

/** What one list is on the phone. */
export type KeptList = {
  key: string;
  /** The person's role in the list, from `GET /api/lists`. */
  myRole: string;
  /** The mark of `full`, sent back with the next read. */
  mark: string;
  /** When Hatch last answered for this list, on the phone's clock (ms since the epoch). */
  answeredAt: number;
  list: ListSummary;
  full: ListFull;
  /**
   * The real key a todo made on this phone was answered under, by the id of
   * the `make` that made it, for as long as something still waiting - or a
   * todo's own address - names it by that id (HA-3028). Pruned to ids whose
   * key is still open or closed on each refresh.
   */
  madeKeys?: Record<string, string>;
  /** The names the list has heard from, for the capture bar to offer (HA-3134). A copy kept before this was asked for has none: read it as empty. */
  heard?: HeardName[];
};

/** Whose database this is, as `GET /api/me` answered it. */
export type Owner = { kind: string; name: string };

/** The browser's answer to `navigator.storage.persist()`, and when. */
export type PersistAnswer = { granted: boolean; at: number };

export type Status = {
  /** When a refresh last finished, on the phone's clock; null before the first. */
  lastTried: number | null;
  /** Why the last refresh changed nothing; null when it worked. */
  failure: Failure | null;
};

/**
 * A phone that holds one person's lists and has met another. Peck shows none of
 * it and sends none of it until the person chooses what to do (HA-3061).
 */
export type Stranger = {
  /** Whose lists the phone holds. */
  owner: Owner;
  /** Who Hatch says is signed in now. */
  now: Owner;
  /** Changes of the owner's that were never sent: the queue and what was set aside. */
  unsent: number;
};
