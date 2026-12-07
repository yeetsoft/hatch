/**
 * What a screen reads: Hatch's last answer for a list with every waiting change
 * laid over it, in the order made. Each change does to the copy what the route
 * will do when it arrives. Nothing here writes, and what it is given is left as
 * it was.
 */

import { REPEAT_KIND } from '../lib/repeatAsk';
import type { AskedByValue, Aside, QueuedChange, SourceValue } from './changes';
import type { ListFull, Owner, ShownList, ShownTodo, TodoFull, TodoGiven, TodoTicket, TodoTimeShare } from './types';

/**
 * `changes` and `aside`, merged by `seq`, so a held-back or refused change still lays over the copy in the order made.
 * A refused wait, stop or sent is the exception: Hatch said no, so the copy stands as it left it.
 * A hand-off Hatch held back for a clash is left out: nothing of it shows until the person picks a side.
 * Refused time is left out too: it was not kept, so it is not counted. A refused filing is left out the same way:
 * no ticket was filed, so the todo is back where it stood and needs a ticket again.
 */
export function lay(full: ListFull, changes: QueuedChange[], aside: Aside[], owner: Owner | undefined): ShownList['full'] {
  const shown: ShownList['full'] = { ...full, open: [...full.open], closed: [...full.closed] };
  const asideShown = aside.filter(
    (row) =>
      row.change.kind !== 'time' &&
      row.change.kind !== 'file' &&
      !(row.change.kind === 'handoff' && row.why.kind === 'clash') &&
      !(row.why.kind === 'refused' && (row.change.kind === 'wait' || row.change.kind === 'unwait' || row.change.kind === 'sent')),
  );
  const merged = [...changes, ...asideShown.map((row) => row.change)].sort((a, b) => a.seq - b.seq);
  for (const change of merged) {
    if (change.list === shown.key) apply(shown, change, owner);
  }
  return shown;
}

/** The todo of that key, open or closed. */
export const findTodo = (full: ShownList['full'], key: string): ShownTodo | undefined =>
  full.open.find((todo) => todo.key === key) ?? full.closed.find((todo) => todo.key === key);

/** Changes `shown`, replacing rather than altering any todo in it. A change naming a todo that is not there does nothing. */
export function apply(shown: ShownList['full'], change: QueuedChange, owner: Owner | undefined) {
  if (change.kind === 'make') {
    const second = change.fields.splitFromKey;
    const first = second === undefined ? undefined : shown.open.find((todo) => todo.key === second);
    if (first) {
      split(shown, first, change, owner);
      return;
    }
    shown.open.push(made(shown, change, owner));
    return;
  }

  if (change.kind === 'today') {
    if (change.after === '') shown.todayAfterKey = null;
    // Hatch takes a line only under an open, placed todo.
    else if (shown.open.some((todo) => todo.key === change.after && !todo.inInbox)) shown.todayAfterKey = change.after;
    return;
  }

  // A pick writes what a held change held back: it is Hatch's to lay, and shows on the next look.
  // A clock change is about the person, not a todo, and the screen already reads the setting.
  if (change.kind === 'pick' || change.kind === 'clock') return;

  const todo = findTodo(shown, change.todo);
  if (!todo) return;

  switch (change.kind) {
    case 'edit': {
      const { title, dueAt, askedBy, source, needsTicket, leftOutOfReport } = change.fields;
      // The specification is not in a whole list, so there is nothing to lay it over. The notes are, but nothing on a
      // phone edits them, so an edit of the notes is not laid over either.
      replace(shown, {
        ...todo,
        // Hatch ignores a blank title.
        ...(title?.to.trim() ? { title: title.to.trim() } : {}),
        ...(dueAt ? { dueAt: dueAt.to.trim() || null } : {}),
        ...(askedBy ? { askedBy: asker(shown, askedBy.to) } : {}),
        ...(source ? { source: origin(source.to) } : {}),
        ...(needsTicket ? { needsTicket: needsTicket.to } : {}),
        ...(leftOutOfReport ? { leftOutOfReport: leftOutOfReport.to } : {}),
      });
      return;
    }

    case 'state': {
      if (todo.state === change.state) return;
      if (change.state === 'open') reopen(shown, todo, change.afterKey, change.beforeKey);
      else close(shown, todo, change.state, change.madeAt);
      return;
    }

    case 'place': {
      if (todo.state !== 'open') return;
      stepUp(shown, todo.key);
      shown.open = shown.open.filter((other) => other.key !== todo.key);
      const at = between(shown.open, change.above, change.below) ?? 0;
      shown.open.splice(at, 0, { ...todo, inInbox: false });
      return;
    }

    case 'comment': {
      replace(shown, { ...todo, comments: [...todo.comments, noteComment(change, change.body, owner, change.repeat ? REPEAT_KIND : '')] });
      return;
    }

    case 'file':
      replace(shown, {
        ...todo,
        needsTicket: false,
        filing: {
          project: change.project,
          type: change.type,
          ...(change.title !== undefined && { title: change.title }),
          ...(change.description !== undefined && { description: change.description }),
        },
      });
      return;

    case 'wait': {
      // A done or dropped todo waits on nothing. A ticket the todo did not name is tied to it only by this wait, so `unwait` can take it away again.
      if (todo.state !== 'open') return;
      const same = (ticket: TodoTicket) => ticket.key !== '' && ticket.key.toLowerCase() === change.ticket.toLowerCase();
      const have = todo.tickets ?? [];
      const tickets = have.some(same)
        ? have.map((ticket) => (same(ticket) ? { ...ticket, waits: true } : ticket))
        : [...have, { key: change.ticket, title: change.shown?.title ?? '', column: change.shown?.column ?? '', landed: false, waits: true, linked: false, ...(change.shown ? {} : { unchecked: true as const }) }];
      replace(shown, { ...todo, tickets });
      return;
    }

    case 'unwait': {
      const same = (ticket: TodoTicket) => ticket.key !== '' && ticket.key.toLowerCase() === change.ticket.toLowerCase();
      // A ticket the todo is tied to only by the wait goes with it; one with no word on it either way stays.
      const tickets = (todo.tickets ?? []).flatMap((ticket) => (!same(ticket) ? [ticket] : ticket.linked === false ? [] : [{ ...ticket, waits: false }]));
      replace(shown, { ...todo, tickets });
      return;
    }

    // As `PUT /issues/{key}/comments/{id}/sent` does: only a draft takes it, and one already marked keeps its first time and name.
    // The todo stays as it is. Nothing here sends anything.
    case 'sent': {
      const sentAt = iso(change.madeAt);
      const comments = todo.comments.map((one) =>
        one.id === change.comment && one.kind === 'draft' && !one.sentAt ? { ...one, sentAt, sentBy: owner?.name ?? '' } : one,
      );
      replace(shown, { ...todo, comments });
      return;
    }

    case 'time': {
      const added = change.countedSeconds ?? change.ranSeconds;
      replace(shown, { ...todo, countedSeconds: (todo.countedSeconds ?? 0) + added, countedByPerson: withTime(shown, todo, owner, added) });
      return;
    }

    case 'assign': {
      const { assignee } = change;
      const member = assignee && shown.members.find((one) => one.personId === assignee.id);
      const to = assignee ? { kind: assignee.kind, id: assignee.id, name: member?.name ?? '' } : null;
      replace(shown, { ...todo, assignee: to, given: givenFor(shown, to, owner, change.madeAt) });
      return;
    }

    // As `POST /todos/{key}/handoff` does: nothing for a todo that is not open; a note alone where it is already theirs.
    case 'handoff': {
      if (todo.state !== 'open') return;
      const note = change.note?.trim() ?? '';
      const comments = note === '' ? todo.comments : [...todo.comments, noteComment(change, note, owner)];
      if (todo.assignee?.kind === change.to.kind && todo.assignee.id === change.to.id) {
        replace(shown, { ...todo, comments });
        return;
      }
      // Given to an agent, the todo stays where it stands: only a hand-off to a person puts it in their inbox.
      const toAgent = change.to.kind === 'key';
      const member = toAgent
        ? shown.members.find((one) => one.agentId === change.to.id)
        : shown.members.find((one) => one.personId === change.to.id);
      replace(shown, {
        ...todo,
        assignee: { kind: change.to.kind, id: change.to.id, name: (toAgent ? member?.agent : member?.name) ?? '' },
        inInbox: toAgent ? todo.inInbox : true,
        comments,
        given: givenBy(shown, owner, change.madeAt, note === '' ? null : -change.seq),
      });
      return;
    }
  }
}

/**
 * The todo's shares with `seconds` added to the owner's, most seconds first. A share is matched by name, as the
 * rest of `keep` matches the owner; where there is none, the list member of that name gives the person. Where
 * the owner is unknown or no member is called that, the shares are as they were.
 */
function withTime(shown: ShownList['full'], todo: ShownTodo, owner: Owner | undefined, seconds: number): TodoTimeShare[] {
  const shares = todo.countedByPerson ?? [];
  if (!owner) return shares;

  const own = shares.find((share) => share.name === owner.name);
  if (own) return sortedByTime(shares.map((share) => (share === own ? { ...share, countedSeconds: share.countedSeconds + seconds } : share)));

  const member = shown.members.find((one) => one.name === owner.name);
  return member ? sortedByTime([...shares, { personId: member.personId, name: member.name, countedSeconds: seconds }]) : shares;
}

const sortedByTime = (shares: TodoTimeShare[]): TodoTimeShare[] => [...shares].sort((a, b) => b.countedSeconds - a.countedSeconds);

/** A comment laid by a change: never one of Hatch's own ids, which are positive. */
function noteComment(change: { seq: number; madeAt: number }, body: string, owner: Owner | undefined, kind = ''): TodoFull['comments'][number] {
  return { id: -change.seq, author: owner?.name ?? '', body: body.trim(), kind, createdAt: iso(change.madeAt) };
}

/** The member the owner is, by name, as the phone knows nobody else's id. */
function ownerMember(shown: ShownList['full'], owner: Owner) {
  return shown.members.find((one) => one.name === owner.name);
}

/** The owner as the giver of a todo. Null where the phone does not know who the owner is. */
function givenBy(shown: ShownList['full'], owner: Owner | undefined, at: number, commentId: number | null): TodoGiven | null {
  if (!owner) return null;
  return { by: { kind: 'person', id: ownerMember(shown, owner)?.personId ?? '', name: owner.name }, at: iso(at), commentId };
}

/**
 * How a todo reached `assignee`, as Hatch reads every todo: given by the owner
 * when somebody else has it, and nothing when the owner has it or nobody does.
 * Null too where the phone does not know the owner.
 */
function givenFor(shown: ShownList['full'], assignee: TodoFull['assignee'], owner: Owner | undefined, at: number): TodoGiven | null {
  if (!assignee || !owner) return null;
  const mine = ownerMember(shown, owner)?.personId === assignee.id || (assignee.name !== '' && assignee.name === owner.name);
  return mine ? null : givenBy(shown, owner, at, null);
}

/** A todo made on this phone: at the bottom, in the inbox, under the id of the change until Hatch gives it a key. */
function made(shown: ShownList['full'], change: Extract<QueuedChange, { kind: 'make' }>, owner: Owner | undefined): ShownTodo {
  const { title, dueAt, assignee, askedBy, source, needsTicket } = change.fields;
  const member = assignee && shown.members.find((one) => one.personId === assignee.id);
  return {
    key: change.id,
    title: title.trim(),
    state: 'open',
    inInbox: true,
    askedBy: askedBy ? asker(shown, askedBy) : null,
    source: source ? origin(source) : null,
    dueAt: dueAt?.trim() || null,
    needsTicket: needsTicket === true,
    leftOutOfReport: false,
    assignee: assignee ? { ...assignee, name: member?.name ?? '' } : null,
    given: givenFor(shown, assignee ? { ...assignee, name: member?.name ?? '' } : null, owner, change.madeAt),
    createdAt: iso(change.madeAt),
    closedAt: null,
    tickets: [],
    comments: [],
    events: [],
    madeHere: true,
  };
}

/**
 * The second half of a split, as Hatch makes it: right below the first, placed where the first is placed and in the inbox
 * where it is, with the first's asker, source, due date, holder and report mark and nothing of its own to say. A line that sat under
 * the first is carried under the second.
 */
function split(shown: ShownList['full'], first: ShownTodo, change: Extract<QueuedChange, { kind: 'make' }>, owner: Owner | undefined) {
  const base = made(shown, { ...change, fields: { title: change.fields.title } }, owner);
  const second: ShownTodo = {
    ...base,
    inInbox: first.inInbox,
    askedBy: first.askedBy,
    source: first.source,
    dueAt: first.dueAt,
    assignee: first.assignee,
    // The first's mark travels: a split of a todo the client's report leaves out is left out too.
    leftOutOfReport: first.leftOutOfReport === true,
    // Carried from the first, not given to whoever holds it.
    given: null,
    needsTicket: false,
  };
  const at = shown.open.findIndex((todo) => todo.key === first.key);
  shown.open.splice(at + 1, 0, second);
  if (shown.todayAfterKey === first.key) shown.todayAfterKey = second.key;
}

function replace(shown: ShownList['full'], todo: ShownTodo) {
  const swap = (other: ShownTodo) => (other.key === todo.key ? todo : other);
  shown.open = shown.open.map(swap);
  shown.closed = shown.closed.map(swap);
}

function close(shown: ShownList['full'], todo: ShownTodo, state: 'done' | 'dropped', at: number) {
  stepUp(shown, todo.key);
  shown.open = shown.open.filter((other) => other.key !== todo.key);
  const closed: ShownTodo = { ...todo, state, inInbox: false, closedAt: iso(at), closedHere: true };
  // Newest first.
  shown.closed = [closed, ...shown.closed.filter((other) => other.key !== todo.key)];
}

/** Back between the neighbours named where either is still open and placed; else into the inbox, at the top. */
function reopen(shown: ShownList['full'], todo: ShownTodo, afterKey?: string, beforeKey?: string) {
  shown.closed = shown.closed.filter((other) => other.key !== todo.key);
  const at = between(shown.open, afterKey ? [afterKey] : [], beforeKey ? [beforeKey] : []);
  const { closedHere: _closedHere, ...rest } = todo;
  shown.open.splice(at ?? 0, 0, { ...rest, state: 'open', inInbox: at === null, closedAt: null });
}

/**
 * Where a todo goes among `open`: after the first of `above` that is still open
 * and placed, else before the first of `below` that is; null where none is.
 */
function between(open: ShownTodo[], above: string[], below: string[]): number | null {
  const placed = (key: string) => open.findIndex((todo) => todo.key === key && !todo.inInbox);
  const first = (keys: string[]) => keys.map(placed).find((index) => index >= 0);

  const after = first(above);
  if (after !== undefined) return after + 1;
  return first(below) ?? null;
}

/** A today line under a todo that is leaving its place steps up to the placed todo above it, as Hatch moves it. */
function stepUp(shown: ShownList['full'], key: string) {
  if (shown.todayAfterKey !== key) return;
  const index = shown.open.findIndex((todo) => todo.key === key);
  shown.todayAfterKey = shown.open.slice(0, Math.max(index, 0)).findLast((todo) => !todo.inInbox)?.key ?? null;
}

const trimmed = (text: string | null | undefined): string | null => text?.trim() || null;

/** As Hatch reads it: nothing in it is nobody, and a member picked without a name gives their own. */
function asker(shown: ShownList['full'], value: AskedByValue): TodoFull['askedBy'] {
  const personId = value.personId ?? null;
  const name = trimmed(value.name) ?? shown.members.find((one) => one.personId === personId)?.name ?? null;
  return name === null && personId === null ? null : { name: name ?? '', personId };
}

function origin(value: SourceValue): TodoFull['source'] {
  const [kind, quote, link, name] = [trimmed(value.kind), trimmed(value.quote), trimmed(value.link), trimmed(value.name)];
  return kind === null && quote === null && link === null && name === null ? null : { kind: kind ?? '', quote, link, name };
}

const iso = (at: number): string => new Date(at).toISOString();
