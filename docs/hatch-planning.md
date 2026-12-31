# Hatch: the shapes a planning session needs

Read this when the increment **files or reshapes work** — turning a draft into
an epic with stories under it, breaking a story into tasks, dating something
that cannot start yet, or moving a batch of issues at once.

An implementation increment does not need any of it: it reads one ticket, writes
code, comments the sha, and stops. [`CLAUDE.md`](../CLAUDE.md) carries what every
session needs and points here for the rest, so that a session which will never
file an issue does not pay for the shapes on every increment.

The canonical route table, with every verb and every refusal, is
[`hatch.md`](hatch.md#api-surface). This is the working subset.

## Planning a ticket

A planning session leaves the plan **on the ticket**, not in a chat log:

- `PATCH /api/issues/AER-12` with a `specification` carrying the acceptance
  criteria — what "done" means, in a form somebody else could check. The
  description is the person's own words and stays as written; a session never
  edits it.
- `POST /api/issues` with `parentKey: "AER-12"` for each piece the work breaks
  into. New work is a work ticket (`"type":"work"`); one too big to build in one
  go takes smaller work tickets beneath it, at any depth. An epic still takes
  stories, and a story tasks. A filing that names no `type` is a work ticket.
  A story only a person can do is filed with `humanWork: "human"` on that same
  call, so pre-approval cannot close it as finished with no code. A key may send
  `human` or `local` and nothing else: `agent` and `inherit` are refused, since a key can
  narrow what the loop picks up and never widen it. `local` is how an agent tracks
  work it is doing itself. To work an existing ticket, `hatch start <key>`; hand
  it back with `hatch local <key> --clear`.
  Human work is filed with its note on the same call, `humanNote: { do, minutes, with }`:
  one or two sentences saying what the person will do (300 characters), about how many
  minutes it takes (1 to 480), and, for tickets one person would do in one sitting, the same
  short words (60 characters) so the waiting list shows them as one item. Each part is
  optional, and a key may send it: it is information and not permission. Later,
  `hatch human-note <key> --do "..." --minutes 20 --with "..."` changes it.
- A project lets keys pick models (`keysPickModels` on the project) by default,
  and an owner can turn it off. While it is on, the same call takes
  `planningModel`, `planningEffort`, `codingModel` and `codingEffort`: for example
  `"planningModel": "sonnet"` on a story that needs little planning. A key sets or lowers a pick and never raises or clears one;
  `./scripts/hatch.sh pick <key>` does the same on an issue that already exists.
  Where the setting is off, a filing that names a pick is a `403` and nothing is
  filed.
- `./scripts/hatch.sh depends <waits> <waited on>` for each pair that must land
  in order. Filing them is not saying so: the loop takes siblings in whatever
  order the board puts them in, so five stories that are a sequence are a chain
  of four edges, and five that are independent get none and go in parallel over
  several nights.
- Move it out of the drafting column: `POST /api/issues/AER-12/move` with
  the `statusId` of the column that holds specified work awaiting selection
  (**Backlog** on a stock board). `GET /api/board` names the columns.

## The two dates

Both go on the same `PATCH` as the specification, and either may be a date
(`2027-08-15`) or an instant (`2027-09-01T17:00:00Z`); `""` clears one.

- `readyAt` — the day the work *can* start. An issue whose ready date has not
  arrived is folded off the board, so anything waiting on a soak test, a renewal
  window or a date on a calendar is filed now and surfaces on its own. Prefer
  this to a note in the text saying "not until March", which is a note
  nobody will see in March.
- `dueAt` — the day it is *owed*, drawn on the card and warming from three days
  out. A past date is accepted without comment.

## Finding tickets, and editing a lot of them at once

```
GET  ${HATCH_BASE}/api/issues?ancestorKey=AER-12&type=task&statusId=2
POST ${HATCH_BASE}/api/issues/bulk
```

The filters are `projectId`, `type`, `statusId`, `parentKey`, `ancestorKey`,
`text` and `filedFromKey` (the issues filed from one issue, `""` for those filed
from nothing); they combine with AND and every one is optional. `limit` (1 to 2000,
500 when not given) and `offset` page the answer, in project key then number order:
it is a bare array, and a page shorter than `limit` is the last one, so a script that
means every match reads pages, adding `limit` to `offset` each time, until one is
short. Two filters are worth knowing:
`ancestorKey` returns everything below an issue at any depth — an epic's stories
and their tasks in one request — and `parentKey=` (empty) finds the issues with
no parent at all.

The bulk endpoint takes `keys` and any of `type`, `statusId`, `parentKey`,
`filedFromKey`, `readyAt`, `dueAt`, `projectId`, `moveDescendants`, `priority`,
`preApproval`, `humanWork` and `category`, with the same rules a
single `PATCH` follows: a field left out is left alone, and `""` clears one.
`category` (`feature`, `bug` or `none`) is not one of the person-only fields: a key
may set it here, and on `POST` and `PATCH`. `priority`, `preApproval` and
`humanWork` are the exception: each is a name (`inherit` is the clear, and
`""` or any unknown name is a `400`; `humanWork` takes `human`, `local`, `agent`
or `inherit`), and they are a person's call - a key
naming any of them gets a `403`, whatever the value, and nothing is written.
It answers with `changed`, `unchanged`, `failures` and `rekeyed` — a key that
refuses the edit is reported with its reason and left exactly as it was, a
moved key's old and new keys appear in `rekeyed`, and the rest of the batch
goes through. Re-applying the same edit writes nothing, so it is safe to run
twice.

Prefer it to a loop of `PATCH`es when moving a whole epic's worth of work: one
request, one audit timestamp, and one place to read what did not apply.

## Where a project stands

```
GET  ${HATCH_BASE}/api/plan             # every epic and work tree, and what it adds up to
GET  ${HATCH_BASE}/api/plan/AER-12      # one issue, and each of its children
```

Both count **leaves** — issues with no children — so a subtree's total is the
histogram of its leaf descendants by status, a parent's total is exactly the sum
of its children's, and a parent's own column never lands in its own total: a
story in In Review whose tasks are all in To Do reads as To Do, because the
tasks are the work. Ready dates are not consulted, because a card folded off the
board is still work.

Every total is the same shape: `leaves`, `done` (the leaves in a terminal
column), `waiting` (open questions on the issue and everything below it), and
`slices`, one `{ statusId, count }` per column in board order with the empty
ones left out.

`/api/plan` answers with `epics`: the roots of the listed tickets, each
carrying the listed tickets beneath it, so a tree is drawn once. Listed are
every epic, every ambition and every `work` ticket that has children. A `work`
ticket with none is never listed. The answer also has `loose`, the total of
everything under no listed ticket: the other parentless issues and what hangs
beneath them. Each leaf is in one root's total or in `loose`, never both.
`?projectId=` narrows both halves. A tree may cross projects. With no
narrowing, an epic under an epic of another project is drawn nested under it, and its card says its own
`projectKey`. Narrowed to one project, an epic whose parent is outside the
answer is a root of its own: its card has `parentKey` where the reader may see
the parent, and `parentBeyondScope` where their scope hides it. A total counts
leaves wherever they live, narrowed or not; a reader whose scope hides some
of them gets a total over what they can see, and the card says
`childBeyondScope`.
`/api/plan/{key}` answers with the issue's own total and its direct
children in rank order, each with its own and each card with its own
`projectKey`, a child in another project included; a child's `isLeaf` says
whether it has work beneath it or is the work.

Read the plan when the question is *which* project to further; then
`work --under AER-12` takes the next thing inside the one you picked.
[The level above the board](hatch.md#the-level-above-the-board) is where the
arithmetic is argued from.
