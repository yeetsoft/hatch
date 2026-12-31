---
title: The lifecycle of a ticket
section: Concepts
order: 30
summary: The columns a ticket crosses from idea to shipped, and who moves it out of each.
---

One ticket crosses the same run of columns from an idea to shipped work, and
each column is somebody's to move it out of. An operator may rename columns,
add more and reorder them, so nothing below depends on a name: each column is
described by what happens in it, and the names are only what a fresh install
calls them. [The board and its columns](the-board-and-its-columns) has the
columns themselves, and the flags that make each behave as it does.

## The seven stock columns

In order, left to right:

- **Draft** — an idea being written; nothing reads it. A person moves it on.
- **Breakdown** — a session turns the draft into a specification, with
  acceptance criteria on the issue and children under it, and moves it on.
  A ticket marked for **Design** is designed here first: a session on the row
  that designs writes the design into the Specification and says it is done,
  and only then does the ordinary breakdown run.
- **Backlog** — specified work awaiting selection. It is the gate between
  "somebody wrote a paragraph" and "a pull request is open". A person moves it
  on.
- **To Do** — a session analyses the work until implementing it is mechanical,
  and moves it on.
- **In Progress** — a session writes the code, gets it green, pushes it and
  puts it up for review.
- **In Review** — the pull request is read, goes green and is merged. A person
  moves it on, or, under a project's **A passing check approves the merge**
  setting, a passing check moves it the same way with nobody pressing
  anything — see
  [letting the loop merge for you](letting-the-loop-merge-for-you#a-passing-check-approves-the-merge).
  A session steps in only for a pull request that has stopped merging cleanly
  or whose build has failed, and that increment starts and ends in the same
  column.
- **Done** — shipped, and terminal. Only a person moves work into it, or the
  board itself, carrying a parent through once its children are done: a
  pre-approved one, or one in a project whose **A passing check approves the
  merge** setting is on; a declared no-code ticket is carried under its own
  rule below.

**Approved is not a stock column.** It is the optional eighth that a board adds
between review and Done, ticking **Protected** on it and then **Merges PR**. A
person moving a ticket into it by hand is the approval, and the runner then
merges once the branch is current and green. A board without one has review's
own person merge. [The board and its
columns](the-board-and-its-columns#example-an-approved-column) shows how to add
it, and [letting the loop merge for you](letting-the-loop-merge-for-you) covers
what has to be true before it merges with nobody watching.

Solid edges below are the seven stock columns and dashed edges the optional
eighth. The board may carry a ticket where the figure shows a person or a
session; those moves are [the hops](#the-hops-the-board-makes), covered below.

```mermaid
flowchart TD
  Draft -->|operator| Breakdown
  Breakdown -->|session| Backlog
  Backlog -->|operator| ToDo["To Do"]
  ToDo -->|session| InProgress["In Progress"]
  InProgress -->|session| InReview["In Review"]
  InReview -->|operator| Done
  InReview -.->|operator or board| Approved["Approved (optional)"]
  Approved -.->|board, after the merge| Done
```

## Who moves it out

There are three answers to who moves a ticket out of a column:

- **A person.** Nothing else will.
- **A session.** Some playbook names the column as its `from` for that issue's
  type, so the loop dispatches a session to work the ticket there and move it
  on.
- **The board, with no session.** This is a hop: the board carries the ticket
  one step on by itself.

Which of these a column is comes from the [playbook](playbooks) matrix, never
from the column's name. A column no playbook names as its `from` is a person's,
and one column can be a session's for a story and a person's for an epic,
because a playbook names the issue types it applies to. Rename **Breakdown** to
anything you like and it is still a session's; add a column nobody writes a
playbook for and it is a person's.
[Who moves work](the-board-and-its-columns#who-moves-work) says the same from
the board's side, and [Issues](issues) is what travels with the ticket as it
crosses.

## The hops the board makes

A hop is the board carrying a ticket with no session, on its own say-so. There
are seven kinds, and each is a condition and a landing column. A work ticket
with children is an epic wherever they say epic, and one with none is a story
wherever they say story:

- **express** — an express issue, standing in
  a column ticked **Express skips** with no question unanswered. It is carried
  to the column a session there would have been sent to.
- **epic** — an epic short of the column where code gets written, with
  something filed under it. A sub-epic follows its parent epic once the parent
  has reached that column; a top-level epic is carried only by the move that
  lands it there, so the move off the backlog stays a person's. It lands one
  column on, as a session would have sent it.
- **under** — a story or bug standing in a column ticked **Express skips**
  whose parent epic has reached the column where code gets written. It is
  carried to the column a session there would have been sent to.
- **parent** — a child standing in a column ticked **Parent pulls**, whose
  parent has reached the column where code gets written, with no sibling
  already holding the pull and none of its own dependencies unmet. It is
  carried to the column a session there would have been sent to. Out of the
  column that feeds the one where code gets written it carries only a task
  under a story, never a story under an epic, and never a child whose brief is
  longer than the playbook there allows; those are analysed first. A
  changelog task the board filed itself is the exception: it is carried
  whatever its parent's type and whatever its brief's length, since the board
  wrote the brief. One with no parent is not carried, as nothing pulls it.
- **sendback** — a childless issue standing right of the column that feeds the
  column where code gets written, whose brief is longer than its playbook
  allows. It is carried back to that feeding column.
- **approve** — a pre-approved issue in review with a pull request recorded
  that would merge cleanly or only needs bringing current. It is carried into
  the column ticked **Merges PR**.
- **close** — a parent in review with no pull request recorded and every child
  done, when the parent is pre-approved or its project has **A passing check
  approves the merge** on; or a ticket that declared it was finished with no
  code, when it is pre-approved or its project has **A no-code declaration
  closes the ticket** on. The merge setting alone does not carry a declared
  ticket. It is carried into the first terminal column to review's right.

They are asked in that order, and the order matters: nothing that already
qualifies for an earlier kind changes meaning by qualifying for a later one.
Six of the seven carry a ticket on; **sendback** is the one kind that moves a
ticket **left**. [The board and its
columns](the-board-and-its-columns#who-moves-work) names the flags the
conditions read, and [letting the loop merge for
you](letting-the-loop-merge-for-you) covers pre-approval.

The approve and close hops are the board's own version of the two moves a
person makes by hand off review, dashed the same as the optional column above.
Pre-approval carries either; the project's setting
([letting the loop merge for you](letting-the-loop-merge-for-you)) carries the
close for a parent whose children are all done:

```mermaid
flowchart TD
  InReview["In Review"] -.->|board, approve hop| Approved["Approved (optional)"]
  InReview -.->|board, close hop| Done
```

A [split](issues#splitting-an-epic) epic closes by these same rules. What moved
out is no longer its child, so only what stayed has to be done, and the session
that closes it out is told what left, so it does not count it as missing.

### The changelog task

Closing a top-level issue can make the board file one more ticket. A screening and a shaping are left out: closing one files nothing, and the changelog never lists it. When the
project has a repository that keeps a changelog file, the board files a task
called `Record <KEY> in the changelog`, in the column that feeds the one where
code gets written, so the file is brought current with no one asking. This is
not a hop: nothing is carried, and the task is a new ticket, filed by `the
board`. One such task stands at a time per repository; a later close files
another only once the first has been picked up, or once it has waited an hour
without being started, so one stuck task never holds the file back for good.
The task is always agent work, even under an issue a person kept for
themselves. It names the command to run, and finishes with no code when the
command prints `unchanged`.

## What each move costs

The three movers are not priced alike, and the difference is the reason hops
exist:

- **A session** is a model, one increment, a budget and a work-log row.
- **A hop** is a write on the board's own say-so. No model runs, nothing is
  spent, and no work-log row is written, because a hop is not an increment.
- **A person's move** costs nothing, and waits for a person.
