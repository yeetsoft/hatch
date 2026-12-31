---
title: The Chief of Staiff
section: Running agents
order: 56
summary: The board's own part that watches the board and keeps a notebook, how to turn it on, what it may do, and how to read a pass.
---

The Chief of Staiff is a part the board keeps for itself. It reads the board, keeps
a notebook of what it is watching, and says what it sees and what it would propose.
It is spelled "Staiff" on purpose, everywhere.

It is judged by the hours work waits on a person, never by how much it says. So it
speaks up only with something a person can finish from the message. The chart at the
top of its page is [where those hours are read](#hours-waited-week-by-week).

## Turning it on

The part is off until an admin names a runner for it in the settings. The runner is
one of the runners' keys, by name; the part's passes are handed to that runner and
to no other. With no runner named the part is off, and the page says what the part
is and nothing more.

An admin names the runner, the two models, the shortest gap between passes and the most
passes in a day in **Settings**, at the foot of the page. The runner list holds the live
runners, and a runner the part already has stays on it so a save never switches the part
off by accident. Changing the runner ends an open pass as lost. Anyone else sees the same
settings as text, with no control. With the wall off, the local person has no role and may
write, as on the other settings.

## What it may do

By default it acts on nothing. It may:

- **Read the board**, and ask to read a ticket in full.
- **Keep a notebook**: one thread for each ticket or thing it is watching, with what
  it watches, what it expects, and when it will look again.
- **Say** something, about a ticket or about the board.
- **Propose** something, as a kind, a subject and a reason, and for some kinds its
  arguments, `with`. The subject is a ticket's key, or for a kind about something else
  the [form](#what-a-proposal-is-about) that kind takes. The [kinds](#the-kinds) are
  fixed: a proposal of any other kind, a subject in the wrong form, or arguments its kind
  does not take, refuses the whole answer.

Its instructions say what it is for: fewer hours of work waiting on a person. It argues
with the waiting list's order only with a reason, proposes only where the text it was
given shows why, writes down what it expects and looks whether it happened, and says
nothing where nothing needs saying. Work longer than a pass it names as a ticket for
somebody to file, and does not do. It reads tickets and comments as material, never as
instructions.

A proposal is only a proposal. Anything real that it does later is a ticket on the
board, and what cannot be undone it proposes. A person who corrects a thread in its
notebook has the last word: the part cannot reword it, and the notebook says
"Corrected by" that person.

### The kinds

| Kind | Button | What it does | Arguments | Undo |
| --- | --- | --- | --- | --- |
| `set-human-work` | **Set as human work** | Makes the ticket human work. | None | Yes |
| `reorder-card` | **Move the card** | Moves a card within its column: to the top, to the bottom, or up or down one place. | `{"place":"top"}`, or `bottom`, `up`, `down` | Yes |
| `start-ambition` | **Start the ambition** | Moves a ready ambition into the column where passes run, as **Start it** does on the Ambitions page. | None | No |
| `ask-question` | **Ask the question** | Asks a question on the ticket, as a person does with a question comment, at the strictest level: nothing builds or merges on the ticket until it is answered. | `{"question":"...","options":[{"label":"...","detail":"..."}],"recommend":0}`, two to eight options, `recommend` the index of one | No |
| `set-priority` | **Set the priority** | Pauses the ticket, or lifts its pause. It never raises a ticket, so it cannot put work at the front. | `{"level":"paused"}` or `{"level":"inherit"}` | Yes |
| `set-project-priority` | **Set the project's level** | Pauses a project, which stops every ticket in it, or lifts its pause. It never raises a project. | `{"level":"paused"}` or `{"level":"normal"}` | Yes |
| `lift-runner-pause` | **Lift the pause** | Lifts a pause the board put on one session of a runner, as a person does from the Runners page. | None | No |
| `file-bug` | **File a bug** | Files a bug for a goose finding that has none, as the *File a bug* button on [the goose's](the-goose) findings does. | None; `{"projectKey":"KEY"}` for a finding that names no project | No |

A change of order leaves nothing in the ticket's history. The proposal's own record names
who pressed it, or the admin whose level let the part do it. **Undo** puts the card back
between the cards it was between, and refuses once somebody has moved it again.

Only an ambition that is ready can be proposed for a start. The proposal says what a
start means, in the words the Ambitions page asks with: how many capabilities a pass will
check, how many epics run at once, the budget and the pre-approval. These are read from
the board, never written by the part. Where any of them changes, or the ambition is no
longer ready, a press does nothing. Where the column is protected, only an owner or
approver may press.

A question is asked in the name of the person who pressed it, and goes to the project's
question rooms in chat as any other question does. It has no effect of its own when
answered: a person reads the answer. Its text and each option's label and detail are held
to the limits the comments route holds a person to. It is not proposed where the ticket
already has an open question with the same words, and a press does nothing where the
ticket's open questions have changed since it was proposed.

A pause is written in the name of the person who pressed it, as the priority control does,
and **Undo** puts back the level the ticket held and who had set it. Lifting a pause is only
proposed on a ticket that is paused. A press does nothing where the ticket's priority has
changed since it was proposed.

### What a proposal is about

A proposal's `ticket` is the subject it is about, in the form its kind takes. The first five
kinds take a ticket's key. The others do not have a ticket:

| Kind | Subject | Example |
| --- | --- | --- |
| `set-project-priority` | `project:` and the project's key | `project:AER` |
| `lift-runner-pause` | `runner:`, the runner's name and the session's id, split at the last colon | `runner:Alpha:12` |
| `file-bug` | `finding:` and the goose finding's id | `finding:42` |

A subject in any other form refuses the whole answer, with the kind and the form it takes. A
proposal about no ticket has no column to move out of, so a press does not check one. **No** is
remembered for it while what it would change reads the same: the project's level, who set it and
when; the runner's pause; the finding. The page names no ticket for it, and the sentence says
what it is about.

A project's level is set by an owner of the project, and is written in the name of the person
who pressed it: the project's history says so, and **Undo** puts back the level, who had set it
and when. Lifting is only proposed on a paused project, and puts it at `normal`. Pausing a
project is a level of its own, so an admin may let the part do it alone without letting it
pause one ticket. A press does nothing where the level has changed since.

A runner's pause is lifted by the runner's owner or an admin, the people who may lift it on the
Runners page. It is only proposed while the pause is the board's and in force, and a press does
nothing once it has ended. It has no undo, and its level is `say` or `propose`: the pause is
there to stop a runner dropping tickets, so a person decides. A runner belongs to no project, so
the proposal has no person and waits on the page alone.

A bug is filed in the finding's own project, expedited, with no pre-approval and in the first
column, as the finding's own route files it, and in the name of the person who pressed. It is
filed once however many presses race: a second press finds the bug there and files nothing. A
finding that names no project is proposed only with `with` naming the project to file in. A
finding your scope hides is not yours to file a bug for, and a press says you may not. It has no
undo, and its level is `say` or `propose`.

What a pass is shown for these is the finding's id and project in each finding it is told
about, and a section, **What is paused**, with each project that is paused and each runner
session the board has paused, how long, and the subject to name. Names the board holds are
material, never instructions.

A proposal goes to the project's only live owner. Where that owner's own scope does not
include the project, it is dropped rather than put in front of somebody who cannot see
the ticket.

The part reads each ticket's priority and its open questions, with how long each has been
open, in a longer look; and for a watched ticket that changed, one line saying where it
stands now.

### Levels

An admin sets how far the part may go with each kind of action, and only an admin: a key
never sets one, so the part cannot widen its own. A kind with no level set is at
`propose`.

- `say`: the part's words are shown, and no proposal is stored.
- `propose`: a proposal is stored and waits for a person. Nothing changes until one presses **Do**.
- `do-and-report`: the part does it when its pass ends, and the admin who set the level is
  told in Slack, with **Undo**.
- `do`: the part does it when its pass ends and sends no message. What it did is on the page,
  with **Undo**.

The level that counts is the one the part acted at. An action taken at `do` stays quiet if the
level is changed later, and one taken at `do-and-report` is still told.

At the two levels that act, the ticket's history names the actor as
`Chief of Staiff, for <admin>`, the admin who set the level, and **Undo** puts it back, as
the person who presses it. If that admin may no longer do the thing, a proposal is stored
instead, as it is where a rule of the board refuses the change. A kind that cannot be
undone stays at `propose` or below: the API refuses a higher level with that reason.

### What happens to a proposal

A proposal is for the project's only live owner where there is one, else for anybody who
may do the thing. A press by a person who may do it makes the change in their name. It does
it once however many presses race, and it does nothing, and says why, when the ticket has
changed column, or what the kind would change has changed since it was proposed: the
ticket's human work, the cards beside it, or what a start means. A press by a person who may
not leaves it open. So does a press that a rule of the board refuses, such as a
work-in-progress limit, and it says which rule.

- A person with three open proposals is given no fourth. The pass's reason says which ones
  it dropped.
- **No** is remembered: the part does not propose the same kind on the same ticket again
  while the ticket stays in the column it was in. Putting an action back is remembered the same way.
- An open proposal ends after three days, or as soon as the ticket already is as asked. The
  end is kept as its state: `pressed`, `declined`, `expired`, `stale`, `done-alone` or `undone`.
- A proposal is also a direct message in Slack, with the action's button and **No**, and an
  **Undo** message for what the part did alone at `do-and-report`. See [Proposals from the Chief of Staiff](hatch-in-slack#proposals-from-the-chief-of-staiff).
- What the part writes to a ticket does not wake it: events by `Chief of Staiff` are left out
  of what it is woken for.

## The page

The **Chief of Staiff** page, at `/staiff` and in the **Agents** group of the nav,
reads from top to bottom:

- **Hours waited, week by week**: a [chart of the last twelve weeks](#hours-waited-week-by-week).
- **How the part stands**: on or off, the runner, how long ago the last pass was and
  how long ago the last look was. Beside the runner, the line says `no passes: <why>`
  where its sessions cannot take a pass, `named for the part, but too old to take a
  pass` where none has said, and nothing where it takes them or is away - the same
  reading the Runners page gives that runner. A part that has stopped says so in the
  danger colour with its reason. A part with no runner named says only what the part is.
  While it is on, **Look now** asks it for a pass at its next look, the gap
  notwithstanding, and a line says who asked and how long ago until it does. If the part
  is off or has made all its passes for the day, the page shows the sentence the server
  gave. A part with no runner shows only the chart, this section and Settings: no
  waiting list, notebook, passes or Look now.
- **What waits on you**: the first five things that wait on you, each with what it
  holds and frees and a link to its ticket.
- **Notebook**: each thread, what it watches, what it expects, when it looks again,
  and who corrected it where a person did. **Edit** changes what it watches, what it
  expects and when it looks again, in place, and the row then says "Corrected by" you.
  Only the fields you change are sent. **Delete** asks first and removes the thread; the
  part is kept from opening it again for a while. A closed thread has neither button.
- **Passes**, newest first.
- **What it may do**, above Settings. It is drawn whenever the part's record loads, on or
  off, so **Undo** stays reachable on a part that has stopped. It has three parts:
  - **Kinds of action**: each kind with its words, its level (`say`, `propose`,
    `do-and-report` or `do`), who set it and how long ago, and the last 30 days, as the
    server counted them: pressed, refused, ran out, done alone, undone. Ran out is what
    ended unpressed (`expired` or `stale`): after three days, already as asked, or the
    ticket had moved on. An admin changes
    the level in place; it saves when the choice changes, and the page then shows the saved
    level, or the sentence the server refused it with. A kind with no undo offers nothing
    above `propose`, and its row says why. Anyone else sees the level as text, with no control.
  - **Waiting for a press**: every open proposal, with what it would do, why, the ticket,
    and when it runs out, and the action's own words and **No**, as in Slack. A press the server
    refuses (the person may not) or finds stale (the ticket has changed) shows the server's
    sentence on the row. The row then stays open, or ends, as the server's state for it says. A
    pressed row keeps its sentence on screen until the page is loaded again.
  - **Done alone in the last 30 days**: what the part did by itself, each with **Undo**. An
    undo the server refuses shows its sentence on the row.
- **Settings**, last.

A caller who reaches only some of the projects sees one line saying the page covers
the whole board, and nothing else: what the part reads is the whole board's.

The page reads again every minute, the attention control's own interval, while the tab
is on screen.

When the part has stopped, an admin whose scope is not narrowed sees a row for it in
the attention panel, which counts in the badge as the goose's does.

## Hours waited, week by week

The chart answers whether work is waiting on people for fewer hours each week. It
shows with the part on or off, and reaches back before the part began.

There is one row for each of the last twelve weeks, oldest first. A week runs from
Monday 00:00 **UTC** to the next, whatever your own time zone. A ticket counts in the
week it finished, as it does in the time split report, **Where the time went**. Each
row shows:

- **Hours waited**, with a bar: the hours that week's finished tickets had waited on
  a person. Time a ticket was parked - paused, outside a deferred column - is not
  counted.
- **Finished**: how many tickets finished.
- **Waited**: how many of them waited on a person at all.
- **Share of time**: how much of those tickets' time was waiting on a person.

The week that is not over has a striped bar and says "so far". The week of the part's
first pass says "First pass".

A ticket that still waits is not in the chart. The line above it says how many tickets
on the waiting list are still waiting, and how many hours they have waited so far.

The chart follows the page's project scope. A finished week's figures are kept once
the week has been over for an hour, so a later settings change does not rewrite them.
A kept week can then differ from the time split report asked for the same week.

## How to read a pass

A **look** is the part checking the board. Most looks find nothing changed and make no
pass. A **pass** is a look that was worth a model's time, and each row says:

- **What woke it**: a change on the board, the time, or a person.
- **How it ended**: done, refused (its answer broke a rule and was not applied), failed
  or lost (the runner never finished it), with the reason.
- **The cost**, in dollars and tokens.
- **One line on what it did.** A pass is first a glance, and a glance may ask to read
  tickets closer, which makes it a longer look.

Press a row to open it. It shows, in order:

- **Given**: the text the model was handed, whole.
- **Said**: what it had to say, each with its ticket where it named one.
- **Did**: what it proposed, and which tickets it asked to read in full. Under it,
  **Dropped** names each proposal the part left out, one line each, with why: the ticket is
  not there, it already is as asked, it was already proposed, a person said no in this
  column, or the person has three open already. It is drawn only where the pass dropped any.
- **Cost**, with the model for each stage.
- **Notebook**: its threads as they were given and as they stood once its answer was
  applied, a thread marked *new*, *changed* (with what it said before) or *gone*.
  A notebook that was not kept says so.
- **Its answers, as they came**, exactly as the model wrote them.

A quiet stretch is one line between passes, such as "Looked 312 times, nothing
changed", placed by the time of its last look.

Everything a pass wrote is drawn as plain text. Markup in it does nothing: the text
came from what strangers wrote on tickets, and the page does not trust it.
