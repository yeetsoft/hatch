---
title: Lists and todos
section: Concepts
order: 26
summary: A list is a place with a name and a key, made by one person, who owns it and may share it, and holding todos. What it is, who sees it, how to make one, how to share it and what a todo is.
---

A **list** is a place for work that belongs to one person, who may share it. It has a name and a key, the way a
project does, and the person who makes it is its **owner**. Nobody else sees it until they share it.

A list is not a board. The board, search, the plan and the project list never show one, and a
[scope](people-roles-and-keys#scope) does not reach it: a person scoped to nothing still sees their
own list, and a person scoped to everything sees nobody else's.

While [Peck is off](peck#turn-it-off-and-on), the list and todo routes refuse for everybody and nothing
is deleted; a member still reaches a todo through its issue routes.

## Who sees a list

Only its members: its owners, and the people an owner has added.

- **An admin who is not a member does not see inside it,** and does see that it exists. Being an
  admin does not open a list. [What an admin can see](lists-and-todos#what-an-admin-can-see) is
  its key, name and members, and no more.
- **A key does not see it,** not even a key its owner holds. A list is a person's, and a key is a
  program's.
- **To anybody else the list does not exist.** Asking for it answers `404`, the same as for a key
  no list has, so nobody can tell a list is there by asking.

Even its owner sees a list only through the list routes. The board, search and the plan leave it
out, and so do the project routes: a list's id gives a `404` there.

## What an admin can see

An admin reads `GET /api/lists/all`, and only an admin: a person who is not an admin is refused
with `403 not_admin`, and a key with `403 key_not_accepted`. It answers every list on the
installation, A to Z by key, with:

- its **key** and its **name**,
- **when it was made,**
- **who is in it,** each by person, name and role, and
- whether an **owner is left.** It reads `false` when every owner's person is gone, so that an
  admin can tell a list nobody can change any more.

It never carries a todo, a title or a count of todos, and no time that moves when a todo changes.
Reading is all it does: an admin who is not a member still gets `404` from every route that names
the list, and `GET /api/lists` still names only their own. What an admin may do to a list is in
[the next section](lists-and-todos#what-an-admin-can-do). With the
[wall off](the-wall-off-on-and-required) the local person reads the same answer an admin does.

## What an admin can do

An admin can clean up a list that nobody is looking after, without reading what is in it. There are
two acts, both an admin's alone: a person who is not an admin is refused with `403 not_admin`, and a
key with `403 key_not_accepted`. Both name the list's key in the body as well as in the path, so a
request aimed at the wrong list changes nothing: a body that has no key, or another key, is refused
with `400`. A key no list has, and a key that names a board, answers `404`.

- **Hand it to a member.** `PUT /api/lists/all/{key}/owner` with `{ "key": "TODO", "personId": "…" }`
  makes one of the list's own members its owner. It works only for a list with **no live owner**,
  and only for a member whose person still exists, whatever role they hold. The answer is the list
  as `GET /api/lists/all` reads it.
- **Delete it.** `DELETE /api/lists/all/{key}` with `{ "key": "TODO" }` deletes a list that has
  **no live member** at all, and answers `204`. It takes the list's todos, their comments and
  events, its attachments and its member rows with it. **The audit trail of every todo goes too**,
  as it does when a single todo is deleted: nothing of the list is kept.

A **live** member is one whose person still exists. A list the rule does not allow is refused with
`409` and a sentence that says why, and nothing changes:

- handing over a list that still has a live owner: an admin hands a list over only when no owner is
  left,
- naming a person who is not a live member of the list, and
- deleting a list that still has a live member. When it has no owner the sentence points at the
  hand-over, so that a member can be made its owner; when it has one, it says the owner looks after
  it.

A list that a playbook names is not deleted either, as a board project is not.

An owner who is still live keeps the list entirely: an admin cannot hand it over or delete it. That
is the privacy rule and not a gap. An admin never reads a todo, before, during or after either act,
and no answer carries one. Each act writes a log line saying who did what to which list.

## Making a list

A signed-in person makes a list by sending a key and a name to `POST /api/lists`:

```
{ "key": "TODO", "name": "My todos" }
```

- The **key** is two to six letters or digits, starting with a letter. It is written in upper case
  however it is sent.
- The **name** is required and at most 120 characters.
- A key that **any** list or board project already holds is refused with `409`. Keys are one
  namespace, so a list cannot share a key with a board.
- The key `ALL` is kept for the route that lists every list, and is refused with `400`, on a create
  and on a rekey alike.
- Only a person makes a list. A key is refused with `403`, and so is a program with no key. With
  the [wall off](the-wall-off-on-and-required) the local person makes one.

The caller becomes the owner and gets the list back with its members and their own role.

## Reading, renaming and deleting

| Call | What it does |
|---|---|
| `GET /api/lists` | The lists you are a member of, with each one's members and your own role. Empty for anybody with none. |
| `GET /api/lists/{key}` | One list. |
| `PATCH /api/lists/{key}` | Renames it, rekeys it, or both. An owner's alone. |
| `DELETE /api/lists/{key}` | Deletes it. An owner's alone, and refused with `409` while the list holds an issue. |

A rekey costs what a project's does: every reference to the old key that was written somewhere
else stops working.

A phone keeping several lists does not read each one's comments and events a todo at a time:
`GET /api/lists/{key}/full` answers everything the list holds in one call - its members, your own
today line, every open todo in rank order and every todo closed in the last 28 days - and a mark it
can send back next time to hear, with `304` and no body, that nothing changed. See
[the API reference](api-reference#a-whole-list).

## Letting a key in

A member may let one of their own keys into a list as their **agent**. It is the member saying that
this program acts for them on this list.

- **`PUT /api/lists/{key}/agent`** with `{ "apiKeyId": "…" }` lets the key in. Any member may, an
  owner or not, and it is a person's call for themselves: a key that calls it gets `404`, as it does
  from every list route. A second key replaces the first, so a member has one agent per list.
- **`DELETE /api/lists/{key}/agent`** takes it out again.
- Both answer the list's members, and each member carries `agent`: the key's name, or `null`. Every
  read of a list's members says it.

The key must be the caller's own and live. A key that is revoked, somebody else's or owned by nobody
is refused with `400` and a sentence.

**Letting a key in gives it the todos you give it, and nothing else.** A key reads and comments on
a todo while the todo is assigned to it and the key reaches the list - and on no other todo in the
list. It never reads the list itself: `GET /api/lists/{key}` and the list's todos and members still
answer it `404`, as does every write but a plain comment. The member's say-so is only half of it: a
key reaches the list only while all four hold, and each one stops it with no other change.

1. the member has not taken it out;
2. the key is not revoked;
3. the key still belongs to the member who let it in (an admin may hand a runner to someone else on
   **Runners**);
4. the member is still on the list.

**When it goes, its todos come back.** Replacing or taking out the agent gives the open todos it
held in that list back to the member, each with an `assignee_changed` event from the key to the
member, in one save. They keep their column and their place. A done or dropped todo keeps its name.
Taking the member off the list (`DELETE /api/lists/{key}/members/{personId}`) takes the agent row
with them and unassigns the open todos the agent held, with the member's own. A key revoked or handed
on stops reaching at once, and its todos read as nobody's from then on, as below, until the member
replaces or takes out the agent.

**Giving a todo to your agent.** A member gives a todo in the list to their own agent with
`POST /api/todos/{key}/handoff` (`to: { "kind": "key", "id": … }`) or `PUT /api/issues/{key}/assignee`,
and the queue's `handoff` and `assign` changes do the same. The agent is the caller's own, in that
list, and reaching it now. Any other key is `400` ("a todo is given to a person on its list - not to
a key"), and another member's agent is `400` with a sentence saying only its member gives it a todo.
The hand-off writes the assignee change and the note as a plain comment, and the todo's `given` names
the member. It does **not** send the todo to the inbox: the agent does not look at one, so the todo
stays in the rank or the inbox, where it was. A hand-off to an agent that already has the todo writes
only the note.

**What the key sees of a todo.** `GET /api/todos/mine` is the key's own open todos, across every
list it reaches, the longest held first, each with its key, title, list, who asked, where it came
from, due date and `given`. For a todo it has, the key reads `GET /api/issues/{key}`, its comments
and events, and the files its text links, and adds a plain note with `POST /api/issues/{key}/comments`
or a `comment` in the queue of changes. A question, an answer and a message on a todo are still
refused. A todo the key has is in no board read, in no search, plan or changelog, and the loop never
takes it. The todo is the key's only while both hold: take it back, or lose the reach in any of the four
ways, and it is `404` to the key on the next request.

**When the key stops reaching, the todo reads as nobody's.** A todo held by a key whose reach has
ended - any of the four above - reads `assignee: null` and `given: null` on every read, open or done.
Nothing is written when that happens, so the key holds the todo again if it reaches again, and the
history still names who held it.

## What a list stays out of

A list's todo is private to the list, and nothing outside Hatch is told about one. No Slack
message, changelog entry or goose finding is made for a todo, no report on the board counts it, and
the dispatcher never offers it. The one report that does is [the list's own](#the-report), which only
its members read. A todo shares the board's columns, so two things on the **Statuses** screen reach it:

- A column that holds a todo cannot be deleted. The `DELETE /api/statuses/{id}` answer is `409`
  with the count of issues, and it names none of them, so it does not say which list holds one.
- Ticking a column **Done** sets the closed time on each todo standing in it, and unticking it
  clears the time. Neither is announced, and no changelog task is filed. It also changes the
  [state](lists-and-todos#open-done-and-dropped) of every todo standing there.

Each route is listed with its answers in the [API reference](api-reference#lists).

## Todos

A **todo** is one thing to do, on a list. A member adds one, and every member of the list can read it,
edit it, comment on it and give it to another member. Nobody who is not a member sees it: to an
admin who is not on the list, and to every key but one, a todo does not exist, and each route that names its
key answers `404`, the same as for a key nobody minted. The exception is a key a member let in and gave
the todo to: it reads and comments on that todo while it has it ([Letting a key in](#letting-a-key-in)), and every other write
to it is refused `403` in a sentence saying it is a person's call ([what your agent can and cannot do](peck#what-your-agent-can-and-cannot-do)).

A todo is an issue of its own type, `todo`, so it has a key: the list's key and a number, such as
`TODO-3`. It is made one way, `POST /api/lists/{key}/todos`:

```
{ "title": "Buy milk", "description": "From the shop", "dueAt": "2026-12-24", "assignee": { "kind": "person", "id": "..." } }
```

Only the title is needed. The todo takes the list's next number and stands at the bottom of the
board's leftmost column that is neither done nor deferred. `POST /api/issues` refuses the type with a
sentence, and a list's id is no project to file an issue on. `GET /api/lists/{key}/todos` answers
`{ "inbox": [...], "ranked": [...] }`, each a list of cards. For the open todos, `inbox` holds the
ones not yet placed, newest first, and `ranked` the rest, in the order they stand in. `?state=done`
and `?state=dropped` answer the closed ones instead, in `ranked` with an empty `inbox`, newest first,
a page at a time: `limit` (50 unless sent, at most 200) and `offset`. A done todo is ordered by when
it was closed. A dropped one has no closed time, so it is ordered by when its last `status_changed`
event was written, and by when it was last changed where it has none. Sending `limit` with `open`
pages `ranked` alone; the inbox is always whole.

### Open, done and dropped

Every todo has a `state`, on each read of it: `open`, `done` or `dropped`. It is not stored on the
todo. Its column says it, by the two flags every column carries: a deferred column reads as
`dropped`, a terminal one that is not deferred as `done`, and any other as `open`. A board issue
carries no `state`.

- **Set it.** `PUT /api/todos/{key}/state` with `{ "state": "done" }`. Any member may, an owner or
  not. Another state, or none, is `400`.
- **The server picks the column.** Open is the leftmost column the board draws that is not terminal.
  Done is the leftmost terminal column that is not deferred. Dropped is the leftmost deferred column
  that is not terminal. A board with no such column answers `409` with a sentence naming the
  missing kind, and nothing changes.
- **Done sets the closed time; dropped has none.** A dropped todo has no closed time, so
  `status_changed`, written once for each change, says when. Reopening clears the time.
- **Setting the state it has writes nothing.** No event, and the updated time stays.
- **Placing.** A closed todo goes to the bottom of its new column. A reopened one goes to the bottom
  of the open column, unless the write names `afterKey` and `beforeKey` (the todos it stood between),
  which is what an undo sends.
- **The board's gates do not apply.** A protected column, a full WIP section and a claim never
  refuse a member. Nothing is announced: no Slack message, no changelog task and no deferral note.

Renaming or reordering a column changes the state of no todo. Ticking or unticking its **Terminal**
or **Deferred** flag changes the state of every todo standing in it. A column ticked both reads as
`dropped`, and is never the one a write picks for `done` or `dropped`.

### The inbox

A new todo waits in its list's **inbox** until a member places it in the rank, so nothing a person
was asked is ranked by accident. The inbox is a time on the todo, `inboxAt`, and never a column:
the todo stays in its open column and keeps its rank number, which is a place in the column the
board shares, not a position in the list. So placing todos never changes the order of the board's
issues in that column, and the board never changes the order of the list's todos, even when the
column is renumbered. A todo that exists when this lands is already placed, with no `inboxAt`; a
board issue never has one.

- **Adding puts it there.** `POST /api/lists/{key}/todos` leaves the new todo in the inbox. Its
  `created` event says so; no `inbox_changed` event is written.
- **Place it.** `PUT /api/todos/{key}/place` with `{ "afterKey": "TODO-2", "beforeKey": "TODO-5" }`.
  Either may be left out, for the top or the bottom; with neither it goes to the bottom. The todo
  leaves the inbox. Placing a todo that is already placed re-ranks it the same way, and stays
  out of the inbox. A neighbour must be an open todo of the same list that is itself placed:
  one in another list, a closed one or one still in the inbox is `400` with a sentence, and nothing
  is written. A closed todo cannot be placed (`409`).
- **Send it back.** `PUT /api/todos/{key}/inbox` puts an open todo back in the inbox, keeping its
  rank. One already there is answered unchanged and nothing is written. A closed todo is `409`.
- **Closing takes it out.** Closing a todo clears `inboxAt`. Reopening it with no usable neighbour
  (none named, or one that is closed, in the inbox or gone since) puts it in the inbox; reopening
  it between one or two usable neighbours places it.
- **The trail.** Entering or leaving the inbox writes one `inbox_changed` event on the todo, with
  `{ from, to }`, each a time or null. Re-ranking a placed todo writes none. A todo sent back because
  the ticket it [waited on](#waiting-on-a-ticket) landed carries a `reason` as well.
- **Splitting a todo mirrors it.** `POST /api/lists/{key}/todos`'s `splitFromKey` ([splitting a
  todo](api-reference#splitting-a-todo)) puts the second todo right after the first in the rank -
  placed if the first is placed, in the inbox if the first is - and writes no `inbox_changed` event
  of its own.

Both routes answer the `IssueDto`, and are a member's alone, as the state route is.

### Waiting on a ticket

A todo may wait on a board ticket: something that has to land before the todo can be done. A member
says so with `PUT /api/todos/{key}/waits/{ticketKey}` and stops it with `DELETE` on the same address.
Both answer the todo. Any member may, an owner or not.

- **It is a dependency.** The wait is a row of the table a board's dependencies live in, with the todo
  as the one that waits and the ticket as the one waited on. There is no table and no kind of link of
  its own. A todo may wait on more than one ticket, and a wait that is already there is not made again.
- **It is the todo's alone.** One `dependency_added` or `dependency_removed` event is written, on the
  todo, with the `from` and `to` a board's own carry. The ticket gets no event and its updated time
  does not move. A person who cannot see the list learns nothing of the wait from the ticket: not
  from its page, its events, the board, search or the plan.
- **The board does not know.** A ticket with a todo waiting on it is dispatched, counted and moved
  exactly as one without. Shelving it leaves no note on the todo. No board issue ever waits on a
  todo, and a ticket's `dependentKeys` never names one.
- **It comes back when the ticket lands.** A ticket has landed when it stands in a terminal or a
  deferred column. When a board issue moves into one - by any route that moves it, in the same save as
  the move - each open todo that waits on it goes back to its list's inbox, with `inboxAt` set to the
  time of the move, so the person who was asked hears about it. A todo that waits on several tickets
  comes back when the last of them lands, once, however many land in one save. Each todo sent back gets
  one `inbox_changed` event, `{ from, to, reason }`, where `reason` is `landed` for a terminal column
  and `shelved` for a deferred one. It holds no title and no ticket key. A todo already in the inbox is
  left as it is, with no event and the same `inboxAt`; a todo that is done or dropped, or does not wait
  on the ticket, is left alone. The wait is kept, and the todo still reads the ticket as landed. A
  ticket that leaves its column writes nothing on the todo, which reads as waiting again, and comes back
  again the next time the ticket lands. Whoever moves the ticket need not be in the list, the move
  answers what it always did and says nothing of any todo, and nothing goes to a room, no changelog
  task is filed and no runner is woken. It happens while Peck is off.
- **What it refuses.** A key that names no board issue the caller can see is `400`, `there is no
  AER-12`: a ticket outside their scope and a todo of any list read the same. A ticket in a terminal or
  a deferred column has landed, and is `409`. So is a todo that is done or dropped. Nothing is written.
  Stopping a wait that is not there writes nothing and answers the todo; stopping one on a ticket
  that has landed is allowed.
- **What the todo reads.** `GET /api/lists/{key}/full` names each ticket a todo waits on, with its
  key, title, column and whether it has landed. A ticket the reader may not see comes with a blank
  key and no title or column, and the todo still reads as waiting, and as landed or not. Each ticket also says whether it is linked apart from the wait (`linked`): true where the todo was filed from it or it was filed from the todo, false where the wait is the only link. A linked ticket still shows after Stop waiting; one that was only waited on does not. A wait on a ticket the reader cannot see reads not linked.
- **Deleting an end takes the wait.** Deleting the ticket, or the todo, removes it. Moving the ticket
  to another project keeps it.
- **From a phone.** The queue takes `wait` and `unwait`, with `todo` and `ticket`. Neither clashes:
  see [a queue of changes](api-reference#a-queue-of-changes).

### The today line

Each member of a list has their own **today line** in its rank. Everything above the line is what
that member means to do today; everything below it is not. Two people on one list have different
days, so the line is the member's own and not the list's: no read shows one member another's line,
and no route moves anyone else's. A member who has not set one has it at the top, which means
nothing is today.

- **Set it.** `PUT /api/lists/{key}/today` with `{ "afterKey": "TODO-4" }` puts the caller's line
  just under that todo. An empty `afterKey` puts it at the top. The todo must be an open todo of
  the list that has been placed; one in the inbox, a closed one or one from another list is
  `400` with a sentence, and nothing is written. The answer is `{ todayAfterKey }`.
- **Read it.** `GET /api/lists/{key}/todos` answers `todayAfterKey` for the caller (null at the top),
  and each todo in `ranked` says `today`, true or false, for the caller. A todo in the inbox is
  never today. A todo placed above the line is today; one placed below it is not.
- **It holds its place.** The line sits under a todo, not at a number, so renumbering the rank
  never moves it. When that todo is closed, dropped, sent back to the inbox or re-placed, the line
  stays where it was: it sits under the open, placed todo that was above it, or at the top where
  there is none.
- **It leaves no trace on a todo.** Moving the line writes no event on any todo and leaves every
  todo's `updatedAt` alone.
- **It goes with the person.** Taking a person off a list removes their line there, and deleting a
  list removes every line in it.

### Who asked, and where from

A todo can say who asked for it and where the ask came from, so a member can tell whose it is and go
back to the source. Both are optional.

**`askedBy` is who asked.** Most people who ask have no Hatch login, so it is a name, written as you
write it:

```
{ "askedBy": { "name": "Sam from next door" } }
```

Where the person does have a login, send their `personId` too. With no `name`, the todo takes the name
that person has at the time. They need not be on the list, and **naming them shows them nothing**: only
a member sees the todo. If that person is later deleted, the name stays and the `personId` is no longer
read.

**`source` is where it came from.** Its `kind` is `meeting`, `slack`, `email` or `other`, and is
required. A `quote` of what was said, a `link` back to it and a `name` - the meeting, channel or
thread it came from - are optional:

```
{ "source": { "kind": "slack", "quote": "could you look at the gate? it sticks", "link": "https://example.com/thread/12", "name": "#support" } }
```

The quote and the name are plain text, kept as typed, with the space at either end trimmed. The link
is an `http` or `https` address. An `askedBy` name is at most 240 characters, a `source` quote 2,000,
a link 500 and a name 200.

Send either one when the todo is added, or later with `PATCH /api/issues/{key}`. A patch that leaves a
field out leaves it alone. **To clear one, send it with nothing in it**: `{ "askedBy": {} }`, or every
member blank. Each object is written whole, so a patch that changes the quote sends the `kind` and the
`link` again. A change is noted in the todo's history.

`GET /api/issues/{key}` answers both, as do the add, the patch and the state write. The cards of the
list's todos do not.

**`needsTicket` says a todo wants a ticket filed for it.** It is a yes-or-no flag, `false` until somebody sets
it, and it files nothing: it is a mark for the people and the screens that read it. Send it when the todo is
added, or later with `PATCH /api/issues/{key}` as `true` or `false`. A change is noted in the todo's history
as `needs_ticket_changed`; sending the value the todo already holds is not a change. `GET /api/issues/{key}`
and `GET /api/lists/{key}/full` answer it, and a board issue answers `null`. A queued `make` or `edit` takes it
like any other field, and since a flag is last write wins, a `was` sent beside it is ignored.

**`leftOutOfReport` says a todo is left out of the client's report.** It is a yes-or-no flag, `false` until somebody
sets it, and it hides the todo from nothing: it is a mark for the screens and the reports that read it. Set it later
with `PATCH /api/issues/{key}` as `true` or `false`; the add does not take it. A change is noted in the todo's history
as `left_out_of_report_changed`, and sending the value the todo already holds is not a change. `GET /api/issues/{key}`
and `GET /api/lists/{key}/full` answer it, and a board issue answers `null`. A queued `edit` takes it, and a `was` sent
beside it is checked: two people who change it at once do not both win.

### Pulled in from a board issue

A board issue's own page offers **Pull in** - [see the issue page](issues#pull-in) - which makes a todo
from it: `POST /api/lists/{key}/todos` with `filedFromKey`, naming the issue. The link is made at
birth, the same `filedFromKey` an issue files with, and it names a board issue the caller can see,
never a todo or another list's. Given it with no `assignee`, and the caller is a person, the todo is
theirs; a key, or a caller with no person, leaves it unassigned.

The todo starts in the inbox, like any other. It does not wait on the issue - pulling it in is not
asking it to be ready, only naming it - so nothing folds it away, and it stands in the rank with its
chip once placed. Nothing is written on the issue itself: no event, and its updated time does not move.
Pulling the same issue in twice makes two todos, and a closed or deferred issue pulls in the same as any
other.

A todo's own patch still refuses `filedFromKey`, with a sentence and nothing written: the link is made
once, at birth, the same as every other field a todo's patch refuses - see
[`PATCH /issues/{key}`](api-reference#todos).

### What a member does with one

- **Read and edit it.** `GET`, `PATCH` and `DELETE /api/issues/{key}` take a todo. A patch may change
  its `title`, `description`, `specification`, `dueAt`, `askedBy`, `source`, `needsTicket` and `leftOutOfReport`.
- **Comment on it.** A comment on a todo is a plain note. A question, an answer or a message is refused
  with `400`: those belong to the loop's work on a board issue, and a question is announced to a Slack
  room.
- **Give it to a member.** `PUT /api/issues/{key}/assignee` takes a person who is on the list. Any other
  person, and a key, is refused with `400` and a sentence. Taking a person off the list clears
  the assignee from every open todo they held, each with its own `assignee_changed` event, in the same
  save. A todo that is done or dropped keeps its name.
- **Hand it off, with a note.** `POST /api/todos/{key}/handoff` takes `{ to, note? }` and gives an open
  todo to another member in one save: the assignee becomes `to`, the note (where there is one) is added
  as a plain comment, and the todo goes to `to`'s inbox, leaving its rank, so they decide where it lands
  rather than finding it already placed. Handing it to yourself, or to anyone not on the list, is `400`.
  Where the todo is already `to`'s, only the note is written. Every read of a todo says `given` - who
  gave it to whoever has it, and when - set by a hand-off and by every other way a todo changes hands.
  See [the route](api-reference#todos).
- **Attach a file or a picture.** An upload onto a todo, and the reads that serve it, work for a
  member and for nobody else.
- **Send a queue of changes.** A phone that has been holding changes sends them in one request,
  `POST /api/todos/changes`. Each is made, edited, closed, placed, commented on, filed as a ticket or moved under the
  today line through the same code as the single route for that write, and is answered on its own. A queue
  that is sent again after the signal dropped writes nothing twice: a change already written is answered
  `already_written`. See [A queue of changes](api-reference#a-queue-of-changes).
- **Keep both people's changes.** An edit or a close in a queue may say what each field held when the phone last saw it
  (`was`). Two people who change different things on one todo both keep their change; only a change to the very same
  field is held back, and the answer says what is there now and who put it there. See
  [Fields that clash](api-reference#fields-that-clash).
- **Pick a side.** Asked about a held-back change, a person picks their own value or the other one. The value not kept
  goes on the todo as a comment, naming whose it was and when it was made. See
  [Picking a side](api-reference#picking-a-side).
- **Say when it happened.** A change made on a plane and sent once the phone is back online carries
  `happenedAt`, and counts when it happened rather than when it arrived - a todo closed three days late is
  closed, and reported, three days back. See [A queue of changes](api-reference#a-queue-of-changes).

### What a todo leaves behind

A todo is a card with nothing that makes a card part of the loop:

- **No columns of its own.** It stands in a column of the board, and a patch that names `statusId`,
  `readyAt` or `projectId` is refused with `400`. It cannot be moved by hand, held back or put in
  another project: its state, above, is the one thing that moves it.
- **No playbook.** The loop never offers it, and the move, the claim, pre-approval, the playbook,
  questions, dependencies and human work all answer `404` for its key.
- **No pull request.** A patch that names `pullRequestUrl`, `filedFromKey` or `openedWaitingPullRequest`
  is refused with `400`.
- **No parent and no children.** `parentKey` is refused, no type may hang under a todo, and a todo is
  never retyped: nor can any other issue be retyped to `todo`.
- **No message.** Nothing done to a todo is announced to a Slack room or wakes a runner.

The board's own type picker never offers `todo`.

### A todo made or finished while clocked in

A todo you make or mark done while you are clocked in joins your work session (`/api/me/work-sessions`) as a line, in the same save as the todo. The same holds for the queue's `make` and `state` changes, a split, and a todo pulled in from a ticket. The rules, in plain words:

- The line goes on the session that covers the time it happened: the change's `happenedAt` where it has one, else now. That session may have ended since.
- With no session covering that time, no line is written and the todo is saved as it always was. The todo's answer is the same whether or not you are clocked in.
- Only making and marking done count. Dropping a todo, reopening it, and marking a done todo done again add nothing, and neither does closing a todo by ticking its column Done.
- A key adds none, your agent's included: a session is a person's own.
- A session holds one `todo_done` line for a todo. Done, reopened, then done again keeps the first line, and reopening leaves it.
- Deleting the todo deletes its lines. Delete a line yourself with `DELETE /me/work-sessions/{id}/entries/{entryId}`; the todo stays. A line cannot be edited.
- A line reads its todo as it stands now: a rename shows, and the todo reads as `null` once you can no longer see it, while the line stays.

### A draft from your agent

A draft is an agent's answer, kept on the todo. When your agent has finished a todo you gave it, it posts what it wrote as a draft on the todo's own thread. That is also how it hands the todo back: the todo returns to you at the top of your inbox, and the draft is there to read, edit and send yourself. Hatch never sends it anywhere - not to a Slack room, not by mail, not in your name. A todo you finished or dropped while your agent had it comes back closed, with the draft kept on it, and stays out of your inbox. See [drafts](api-reference#drafts).

## The report

A list's report says what came in and what went out over any dates, how much time the todos had, and what they sent to engineering. Any member reads it with
`GET /api/lists/{key}/report?from=…&to=…&offsetMinutes=…`, and nobody else does: no admin outside
the list, and no key, your agent included. In Peck it is [the report page](peck#the-report).

- **A todo comes in when it is made.**
- **It goes out once, done or dropped, if it is still closed when the period ends.** It counts on the
  day it was closed. A todo closed and reopened inside the period counts as neither. One reopened
  after the period still counts, so a period that has ended reads the same next month. Changing done
  to dropped without reopening is not a second exit: it goes out when it was first closed, as dropped.
- **The day is the reader's own**, by the offset sent. One offset covers the whole period, so a period
  that crosses a clock change is an hour out at some day edges.
- **A thing counts when it happened**, not when it reached Hatch. A todo closed on a plane three days
  ago counts three days ago.
- **Titles and names are as they stand now.** Correct a spelling and the past reads corrected.
- **Only what was done to a todo says whether it came in or went out.** Ticking a column **Done** or
  **Deferred** on the **Statuses** screen is not something done to a todo, so those counts do not see
  it. A deleted todo leaves the report.
- **Hours are everybody's.** The report adds up the [time](peck#what-focus-counts) every person kept
  on the list's todos, in all, for each person and for each todo, whether the todo is open, done or
  dropped. A stretch that crosses the start or the end of the period gives it only the part inside.
  A stretch you made shorter counts what you kept, not how long the clock ran. Somebody who has left
  the list keeps their hours under their name.
- **Asked again counts todos, not asks.** A todo is asked for again when somebody records a repeat ask
  on it in the period. It counts once, whether it is now open, done or dropped. A repeat ask is not a
  new todo, so came in does not change.

It also says how many todos were open at the start and the end, the median time from made to done,
who asked, where the asks came from, and the five oldest todos still open.

**The client's read leaves out the todos marked [left out of the report](#who-asked-and-where-from).** Add
`written=client` and a left-out todo is in none of it: not in a count, a row, a title, a key or an hour, and a
ticket linked only to such todos is not sent, shipped or shelved. A ticket linked to a left-out todo and to
another names the other alone. Without `written`, or with `written=person`, the read holds everything. Either
way `leftOut` says how many left-out todos came in, went out or had time in the period, and how much time they
had, so the client's read says how much it left out.

A ticket is the list's while one of its todos is linked to it: the ticket was filed from the todo,
the todo [waits on it](#waiting-on-a-ticket), or the todo was [pulled in](#pulled-in-from-a-board-issue)
from it. Stop a wait and it no longer counts, though a ticket filed from the todo still does.

- **Sent** is each ticket filed from a todo or waited on by one, once, on the first day either
  happened. It says whether the ticket had shipped by the period's end. Pulling a ticket in does not
  send it.
- **Shipped** is each of the list's tickets that entered a done column in the period and still stands
  in one, a pulled-in ticket included. A ticket reopened since is not shipped.
- **Shelved** is how many of the list's tickets moved to a deferred column in the period and still
  stand in one.
- **Came back** is how many todos were sent back to the inbox in the period because a ticket landed
  or was shelved.

A ticket on a board you cannot see is still counted, with no key, title or type. Ticking a column
**Done** or **Deferred** on the **Statuses** screen writes nothing on the tickets standing in it: a
ticket that became done that way is shipped on the day the column was ticked, and one that became
shelved counts on the day it was last moved, or made. Reading a report writes nothing on a ticket.

Every field is in the [API reference](api-reference#a-lists-report).

## Sharing a list

An owner adds a person who has a Hatch login with `PUT /api/lists/{key}/members/{personId}`:

```
{ "role": "member" }
```

The same call changes a person's role. `DELETE /api/lists/{key}/members/{personId}` takes a person
off the list. Both answer with the list's members. Only an owner may call either.

- **A list role is `owner` or `member`.** `approver` is a board's role and is refused with `400`.
  `member` is refused the same way on a board.
- **A person who does not exist is refused with `400`.** So is a key's id: only a person can be a
  member.
- **A list always keeps an owner.** Demoting or removing the only owner is refused with `409`. A
  list has no claim route, so there is no way back from none.
- **A person added sees the list at their next request.** A person taken off gets `404` for it at
  their next request, and `GET /api/lists` no longer names it. An owner may take themselves off
  while another owner remains, and then loses the list the same way.
- **A member whose person no longer exists is left out** of every answer, and counts for nothing.

## What a plain member may do

A plain member sees the list and its members. They may not rename it, rekey it, delete it, or
change who is on it: each of those is refused with `403` and a sentence saying only an owner may.
A person who is not a member still gets `404`, and so does every key.

A plain member holds no power on a board. A role on a list is read for that list alone, and it
does not let anybody approve or move work into a protected column.

Taking a person off a list also takes their name off the open todos they held in it. See [Todos](lists-and-todos#todos).
