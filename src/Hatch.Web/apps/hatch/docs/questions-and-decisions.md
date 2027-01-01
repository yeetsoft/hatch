---
title: Questions and decisions
section: Concepts
order: 60
summary: How a session asks for a decision it should not make, what an open question holds up, and where the answer is kept.
---

Some things are not a session's to choose: a product call, a name that will be
lived with for years, a tradeoff with no technically correct side. A session
that reaches one does not guess and does not quietly take whichever option is
easiest to build. It asks, and a person answers. The question is a record on the
ticket rather than a line in a chat, so the board can count it, show it and hold
the ticket until it is settled.

## Asking

A session asks with `hatch ask`, one question to a call, so each can be answered
on its own and a day apart from the others. The body is the question alone. The
tradeoffs go inside the options they belong to, each `--option` becoming
something the operator presses, and `--recommend` marks the one the session
would take — at most one.

A label is short enough to press and reads as a decision on its own:
`child-weighted`, not "weight each child equally". It becomes the answer's own
text, so it is worth getting right. Prose is for the answer that is genuinely
open-ended, where no short list of choices covers it.

A session that recommends also says two things about its recommendation, so the
board can later tell which questions are safe to settle without a person. How
hard it is to undo: `--undo easy` is one a person could reverse in one change,
with nothing outside the repository touched, and `--undo hard` is anything
else. And whether it needs a person to do something - run a command by hand,
make a secret, name the phones, sign in somewhere - which is `--chore`. Where
it does, `--fallback "Label: what it means"` names the one option that goes on
without a person. There is at most one, it is never the recommended option, and
it is only allowed beside a recommendation that needs a person. Each is a
refusal with a sentence and nothing written when it breaks those rules. A question
asked with none of them is accepted as it always was, and reads as nothing said;
the board treats that as never settling on its own. The marks are shown, *easy to
undo* or *hard to undo* under the question and *needs a person* or *goes on
without a person* beside an option, and the board reads them [when a question
waits too long](#when-a-question-waits-too-long).

A question can also say why it is a person's, with one of five reasons:
`user-sees` (what a user sees), `money` (what is paid), `privacy-law` (privacy or a
legal line), `hard-to-undo` (hard to undo once merged) or `person-only` (only a person
can do it). The API takes it as `reason` on the comment that asks, trimmed and
lower-cased; any other word is refused with a sentence naming all five, and nothing is
written. The API never requires it: a question with none reads as none given. `hatch ask`
always sends one, and refuses to ask without one, so a question from a session or a
person at a terminal carries a reason. The command does not judge whether it is true;
the report shows how they are used. The board counts the questions asked in a window by reason in the
decisions report, and the count for none given is there too, so the six add up to the
number asked.

An option can carry a picture, too. `--picture <image id or link>`, said straight
after the `--option`, `--recommend` or `--fallback` it belongs to, ties an
image attachment to that choice, so a decision about how something looks can be
shown rather than described. The value is an image's id or its `/api/images/<id>`
link. An option takes one picture, no two options share one, and the image has to
be on this board and either stored under no project or under the ticket's own.
`hatch questions` and `hatch answer` print `picture: <address>` under an option
that has one.

A fault of the runner's own machine is not a question either: a tool or a
sign-in the runner lacks is not a choice between named things. The session is
told to open its pull request with `hatch pr` anyway (the text waits on the
ticket for a runner that can), and to use `hatch recuse` with the reason where
the work itself needs what it lacks. The loop names the failure on the release
instead, so the ticket shows what was wrong with the machine.

A question the repository can answer is not one to ask. The session answers it
by reading, because a question the code already settles is a round trip through
a person for nothing. [What a session is
told](what-a-session-is-told#when-you-cannot-decide) has the instruction as the
session reads it, and [the CLI reference](cli-reference#ask) has the flags.

A session does not ask where the work can be split instead. When the answer needs
something outside the board, or a person said "not now", and the rest is worth
landing alone, it lands the rest and splits the blocked part off, so no question
holds the ticket. Where nothing would be worth landing alone, it asks.

Asking, answering, overturning and changing a question's level can also post
to a Slack room and keep it current - see [Hatch in Slack](hatch-in-slack#questions-in-a-room).
A question can be answered from that room too, with a button for each option,
by a person whose Slack account is linked to theirs in Hatch.

## The board's own question

One question is not a session's. When three runners have recused from the same
ticket, the board asks a person whether it should become human work. A recusal
keeps only that one runner off, so without this every new runner spends a
session finding out what the last one found.

The board asks and does not decide, because a recusal is sometimes the runner's
own gap and not the ticket's. It asks when a runner's own recusal brings the
ticket's standing recusals to three. Recusals end when a ticket changes column,
so every one counted stands in the column the ticket is in now. Every recusal
counts, whatever its reason: a reason is free text, and nothing reads it
reliably. The question quotes each runner and its reason, one line each, so the
person can tell a runner's gap from the ticket's.

It is written by the board, not by the runner whose recusal set it off, and it
names no person. It is asked at `hold`, so no runner is sent to the ticket until
somebody answers or the project's easy wait passes. It is graded easy to undo,
so [that wait applies](#when-a-question-waits-too-long). It offers **Make it human work**, recommended, and **Leave it
to runners**, and it reaches every room that takes questions for the project, with
a button for each answer.

The board asks once for each column the ticket stands in. It does not ask again
when a fourth runner recuses, or when a person lifts one recusal and another
runner adds its own. It does not ask at all where the ticket is already human
work, its own or through an ancestor.

**What the answer does.** **Make it human work** sets the ticket's own human work
to `human`, as the person who answered, and writes the same `human_work_changed`
event as the ticket's own control does. That holds however the answer arrives: on
the ticket, through the API or by a button in Slack. A key's answer sets nothing,
and neither does an answer from a person who may not set human work; the answer
is still written, and a press in Slack is told what happened. **Leave it to
runners** releases the hold and changes nothing else.

Which answer acts is stored on the question, not read from its words, and
nothing in a request can set it. A question asked by a session is only ever a
question.

**When nobody answers.** After the project's easy wait the board settles the
question on **Make it human work** and marks the ticket as human work, in the
same save. No runner is sent to it. The `human_work_changed` event names the
board (`Hatch`) as its actor and its payload carries `questionId`; the Ballot and
the chat message say the board did it. The board settles the question and does
not answer it, so it stays a decision to look back on. With no easy wait set, with
the ticket flagged dangerous or parked, or with the clock stopped, the question
holds as it always did. A question asked before this was added has no grade and
keeps holding until a person answers.

**Keep or overturn.** Keeping the board's decision changes nothing else, and
never sets human work again: a person who has changed the ticket's human work
since keeps their choice. **Overturn** takes the board's mark off and files no
rework task, since nothing was built. It restores what the ticket held before, but
only where the mark is still the board's: the ticket's newest human-work change
is the board's for this question and the ticket still reads `human`. A choice a
person made since stands. Only a person may lift it; a key is refused with
`403`, "lifting human work is a person's call, not an agent's".

`Hatch__HumanWorkAskAfterRecusals` is the number of recusals that makes the board
ask. It is `3` by default. `0` turns the question off. See
[Deployment overview](deployment-overview).

## When questions pile up

A project may carry a decisions limit, set by an owner. A waiting question
counts one decision owed, and so does a pull request waiting on an approver.
While a project owes as many as its limit, no story or bug of it is started: it
cannot enter the WIP section, and the loop does not dispatch it. The sentence
names the questions and pull requests to deal with first, up to five. Answering
a question, or approving a pull request, lowers the count; see [flow, WIP and
the battery](flow-wip-and-the-battery#wip-limits) for the sentence and the
override. An owner sets the limit under Manage, Projects, Edit; the row there
shows how many the project owes. Neither counts while its ticket is
[parked](#parked-tickets).

## Parked tickets

A ticket is parked when it is paused - by its own priority, one inherited from
above or its project's - and stands in a column the board draws that is not a
done column. It waits on nobody. The attention panel, the Ballot, the health
strip, the decisions limit and the goose's `questions-waiting` finding leave its
open questions and its waiting pull request out. The question stays open: the
ticket's page shows it and takes the answer, and `hatch questions` and Search
still find it. When the ticket comes back, both count again, and the time it was
parked is left out of how long they have waited. A ticket in a done column is
never parked. Once the question a parked ticket waits for is answered, its
card's mark and the parked line say so and how long ago - with no answer and
no name where the ticket the question is on is one the reader may not see -
and the ticket stays parked until its pause is lifted by hand.

One parked question is on the Ballot all the same: the question a session's
[split](issues#splitting-an-epic) is waiting for, until a person has seen it. A
person who parks work knows they did, and a session tells nobody, so the card
says who split the ticket, from which one and how many tickets were set aside,
and offers the question's options, the answer box and **Leave it parked**. It
comes after the questions that hold work and before the look-backs. A person's
answer takes it off, and so does **Leave it parked**, which leaves the question
open. Neither lifts the pause. A person who lifts the pause, or changes the
ticket's priority any other way, takes it off too, and the question is then
waiting in the ordinary way. A session's answer does not take it off, and a
session cannot press **Leave it parked**. Where the split cut one ticket in two,
the card says how many of its criteria were set aside, as in *2 of 5 criteria set
aside from AER-20*, quotes why the rest is worth landing and links to the comment
that records the cut. A reader who cannot see the cut ticket is told nothing of
it, and a split made before this was recorded keeps its count of tickets. Only the Ballot and the count on the
attention panel's **Answer on the Ballot** row include these: not the panel's
own list or the pill, the waiting list, the health strip, the decisions limit,
the decisions reports or the goose.

A parked question also comes back on the day a person chose to look at it again
(**Look again on**, on the ticket's parked line). From that date's midnight in
UTC, while the ticket is still paused and the question has no answer at all, the
Ballot holds one card for it, and the ticket stays parked. The card says the day
and how long the ticket has been parked, names it and how many open tickets are
under it, and offers the question's options, the answer box and two presses.
**Later** takes a day after today and takes the card off until then; on a card
that is also a split it ends the split's card too. **Give up** opens the remand
dialog, to shelve the ticket and what is under it and post a dream; it is drawn
where the board has a deferred column. The card says that none of these lifts the
pause. It stays until one of those, an answer given anywhere, the pause being
lifted or the ticket leaving the board - it does not come again each day, and
**Skip** only leaves it for the next visit. A ticket that is both split and due
is one card with both marks. These sit with the split cards, after the questions
that hold work and before the look-backs, the oldest first by its day, else by
its split. They count in the same places as a split card: the Ballot and the
**Answer on the Ballot** row, and nowhere else, and the question's clock stays
still.

## What an open question blocks

A question is open when no comment answers it. That is worked out on each read
and never stored, so a question cannot be open and answered at once.

How far the board holds a ticket depends on the question's level (see [the three
levels](#the-three-levels)). The ticket's strictest open question counts, and so
does the strictest one on any ticket above it, so a question on an epic reaches
every story and task beneath it.

An ambition is the one exception: a question asked on an ambition holds only
the ambition's own pass, at any level, and does not travel down to the epics
and stories under it - they are dispatched as if it were not there. The stock
pass prompt still tells a session never to ask one there regardless. A ticket
flagged dangerous is still held by the ambition's question, the same as by any
other ancestor's.

- At `hold`, every move of the ticket is folded with *"N unanswered question(s) -
  it is waiting on a person, not on an agent"*. Where the question is an
  ancestor's the sentence names that ticket: *"... on HA-12 - ..."*. That is the
  same for the queue pass, for a dispatch aimed at that one ticket by name and
  for a hop, and it lasts until the question is answered. Nothing is spawned at
  the ticket and nothing is built past the question on a guess. A fix for a
  conflict or a red build in a review column is held too, since it is a dispatch
  like any other. A passing check in the review column leaves the ticket where
  it is rather than carrying it into the merge column, and says so in a comment.
- At `build`, work is dispatched and built as usual, and only what would merge or
  close it is folded: the move out of review into the merge column or a done
  column (the approve hop and the close hop), and a passing check's advance
  there. The sentence reads *"N unanswered question(s) at build on HA-12 - it is
  built, and a person answers before it merges"*. A fix for a conflict or a red
  build still goes ahead. In a project that lands on the trunk there is no merge
  to hold, since building is landing, so the move into the implementation column
  is folded instead and the moves before it go ahead.
- At `merge`, nothing is folded: not a move, a hop or an advance, the approve
  and close hops included. The question does not go away when the board closes
  the ticket, after its pull request merges or by a close hop. It stays on the
  ballot, in the attention panel and in `hatch questions` until it is answered,
  as a look back. When a person moves the ticket to Done, the question drops
  from all of those: they have said they are finished with it.

Every one of these counts as waiting on a person, so the attention panel and
`hatch queue` read them the same way. A ticket flagged dangerous is the one case
that ignores the level: with any open question on it or above it, it is folded
with *"N unanswered question(s) on HA-12, and it is flagged dangerous (reason) -
a person answers before any of it moves"*.

One column is the exception. A column ticked **Merges PR** is judged on its
pull request's checks before any question is read, so a pull request there merges
whatever is open on its ticket.

What an open question does not block:

- A ticket that is not beneath it. The hold is on the one ticket and the open tickets under it; a ticket that only waits on it by `depends` is not named by `hatch ask`.
- A person moving the ticket by hand. Only dispatch reads the question.
- Commenting on the ticket, filing under it or reading it.
- The merge column, as above.

A `hold` or `build` question on a ticket in a terminal column stops counting.
The attention panel drops it and the issue page titles the section *Asked (n)*
instead of *Waiting on you (n)*, though the question stays open on the record. A
`merge` question does not stop when the board closed the ticket: it keeps
counting, and reads as a look back until it is answered. An answer given after
the ticket closed is marked as given after the fact.

A person moving a ticket to a terminal column ends that. A look back on it, an
unanswered `merge` question or a `build` or `merge` question only a session has
answered, leaves the attention panel, the Ballot, `hatch questions` and the
Ambitions page's decided lines. Its own page still lists it under *Asked (n)*
with its answer box, and moving the ticket back out of the terminal column
brings it back to the others. Who moved the ticket is read from its newest move:
a move the board made, which carries what it did (a merge, a close hop, an
approval), does not count. One limit: a key that moves a ticket with a plain
edit leaves no such mark and reads as a person's move, which house rules forbid.

A ticket in a deferred column is asked nothing more: every question on it, at
every level and whether a key answered it or nobody did, leaves the attention
panel, the Ballot, `hatch questions` and the board health count, and the
goose's `questions-waiting` finding no longer counts it. Its page titles the
section *Asked (n)* and says the ticket was deferred with these open; the answer
box stays. Moving the ticket back out of the deferred column brings every
unanswered question back, and a `hold` question holds it again.

The board asks too. A check that fails twice in a row posts a question in prose
and holds the ticket, and that one blocks exactly as an agent's does.

## The three levels

Every question carries a level saying how far work may go before it is answered.
`GET /api/questions`, `GET /api/issues/{key}/questions` and the ticket's comments
all read it, and `hatch questions` shows it beside who asked.

- `hold` - nothing moves. This is every question's default, and what a question
  asked before levels existed reads as.
- `build` - work is dispatched and built and stands in review, but is not
  merged.
- `merge` - the work merges, and the answer is looked over after.

Every question reads `hold` until a person sets another level, or the board settles
it (see [when a question waits too long](#when-a-question-waits-too-long)). Whoever may answer
a question may set its level, with `PUT /api/issues/{key}/questions/{id}/level`;
no owner or approver role is needed, because it only loosens what that same person
could end by answering. A key cannot: asking with a level is refused, and so is the
route, because a session cannot decide how far its own question lets it go.

`build` and `merge` are refused on a question with no recommended option, since a
session would have nothing to build on. A person may always lower an open question
back to `hold`, and an answered question's level cannot be changed at all. A change is on the
ticket's trail as `question_level_changed`, with both levels and the person's name.

## When a question waits too long

A project's owner may set a question clock: how many minutes an easy and a hard
question wait before the board settles them, and for each of the two whether it
settles to `build` or `merge`. It is stored on the project (`PUT /api/projects/{id}/question-clock`).
A project with no clock never settles anything, however long a question waits.

An owner sets it on Manage → Projects, under **Edit**, in **Question waits**: a
wait for questions that are easy to undo, one for hard ones, each a number of
minutes, hours or days. Two more choices say what happens when a wait ends, one
for easy to undo and one for hard: the work is built with the merge waiting, or
it is built and merged. So easy questions can go all the way to a merge while
hard ones are only built. A project that set one level before reads it for both
until an owner changes one. An
empty wait means that kind of question is never settled, and clearing both
waits clears the clock. Nothing changes until **Save**. A wait the server
refuses, such as one over 30 days, is shown in the server's own words beside
the waits, and the dialog stays open with what was typed. Anyone else reads the
waits and who set them there, with no control, or *Questions wait for a person*
where none is set.

**While every owner is away.** The same section holds a second pair, **While every
owner is away**: an easy and a hard wait that replace the usual ones for as long as
every owner of the project has an away date in the future (a project with no owner
is never away). Each box left empty means the usual wait applies to that kind, so
the pair can name one grade alone. The away pair uses the same two levels, and it may be
set with the usual pair empty. It is saved with the rest of the waits as one
setting: a save sends all four waits and both levels, so changing only the usual pair
keeps a saved away pair, and emptying all four clears the clock. Anyone who cannot
edit the project reads the away pair in the one sentence the dialog already shows.
When an owner is back, by clearing their away date or by its time passing, the
next sweep judges the question by the usual wait again, counted from when it was
asked. A question already settled stays settled. A person sets their own away
date on Settings, under **Away**; see [people, roles and keys](people-roles-and-keys).

Once a minute the board sweeps for questions that have waited past their project's
time and settles each one. It moves the question to the clock's level for its grade, stamps when it
did (`settledAt` on the question), writes one `question_level_changed` event, and
sends the question's chat message again at the new level. The board settles a
question only when all of this holds:

- It is unanswered and at `hold`. A level a person set, `build` or `merge`, is
  left as it is, and so is a question already settled once, and so is a question a
  person has set a level on since, settled or not.
- The project's wait for its grade has passed since it was asked, counted in elapsed
  time, less any time its ticket was [parked](#while-the-ticket-is-parked). The grade is
  the question's `undo`: an easy question waits the easy time, a hard one the hard time.
  A grade with no time set never settles, and a question with no grade never does.
- Its ticket is not parked.
- Its ticket stands outside a terminal and a deferred column.
- It has a recommended option that needs no person, or one that does and another
  option that goes on without one. A recommendation marked as needing a person is
  never taken: the board takes the fallback instead, and where there is none the
  question holds.
- Neither the ticket nor any ancestor above it is flagged dangerous.

A question that stores an action does it when it settles, as an answer would:
the board's [human-work question](#the-boards-own-question) marks its ticket as
human work in the same save, and that `human_work_changed` event has the board as its
actor and `questionId` in its payload. A person's answer after that does not act
again.

Nothing else changes about how work is sent. The dispatcher already reads a
question's stored level, so what a level lets go ahead is what it always was: at
`build` the work is built and stands in review, and its merge stays held until a
person presses; at `merge` it merges too. A question a person lowers back to
`hold` afterwards stays there. It is then no longer a look back, and the board does
not list it as its decision: a level a person sets is theirs, whatever level it is
set to next.

The option the board goes ahead on is the recommendation, or the fallback where the
recommendation needs a person. The wait is the grade's either way, although the
grade was given for the recommendation. The ticket's history and the chat message
name the option, and say so where the recommendation needed a person.

The event's actor is the board, not a person, and its payload is
`{ questionId, from: "hold", to, settled: true, grade, waitMinutes, option, needsPerson }`:
`option` is the label taken, and `needsPerson` is true where the recommendation needed
a person. A person setting a level writes the same event with only the first three
fields.

From then on the question is a [look back](#looking-back): the board decided, and
a person may keep or overturn it. A settled question at `build` is still on the
waiting list (`GET /api/waiting`), since its merge waits on that press; one at `merge` is
not, as nothing waits on it.

Overturning a question stamps it (`overturnedAt` on the question). The
[decisions owed report](watching-the-loop.md) counts, of the questions settled in
its window, the ones that carry that mark.

### While the ticket is parked

A ticket is parked when it is paused: by its own priority, by the nearest ticket above it
that sets one, or by its project's. The question clock does not run while a ticket is
parked, so an open question is still yours to answer when you come back to it. A question
on a parked ticket never settles, however long it has waited.

The time parked is not part of the wait. A question with a 60 minute wait, asked 20 minutes
before its ticket was parked, settles 40 minutes after the ticket comes back. Time parked
before the question was asked changes nothing. A clock a person stopped stays stopped.

While the ticket is parked, the question reads `The clock is stopped because the ticket is
parked.` and names no time. The Ballot [leaves the question out](#parked-tickets) until then.
When the ticket comes back, it names its new time. The question's
[Slack message](hatch-in-slack#the-questions-clock) is put right within a few minutes each
way. A level set on a ticket in another project parks only where the person
who set it may set it here, the same as for sending work. The one exception is the pause a
session makes by splitting an epic, which parks every ticket under the new epic in any project.

Every open question's own read carries the forecast the sweep itself decides by, in
`settle`: where it will settle, `at` and `option` (the recommendation, or the fallback where
the recommendation needs a person); where it never will, `why`, a
sentence (`whyText`) saying so, and `stoppedAt` where a person stopped the clock. Either
way it carries `needsPerson`, the recommended option's own flag, true whether or not this
settles. `why` is one of `stopped` (a person has stopped the clock), `level-set` (a person set its level), `no-wait` (the
project has no clock, or none for this grade), `no-recommendation`, `needs-person` (the
recommendation needs a person and there is no fallback),
`dangerous` (the ticket or an ancestor is flagged), `no-grade` (nobody said how hard the
recommendation is to undo), `parked` (the clock is stopped while the ticket is
[parked](#while-the-ticket-is-parked)) or `split` (the clock is stopped while a
[mark to split](issues#marking-a-ticket-to-be-split) names the question, which is also left off
the Ballot and the waiting list; the time marked still counts toward the wait). Where more than
one applies, `split` gives way to every other and `parked` to every one but `split`. A question already settled
carries only the wait it settled on and `needsPerson`; an answered question carries none
of this, since there is nothing left to forecast.

A person can stop a question's clock, with `PUT
/api/issues/{key}/questions/{id}/clock`, `{ "stopped": true }`, or with **Stop the clock**
on the question's [Slack message](hatch-in-slack#the-questions-clock); a key cannot. A stopped
clock never settles - its forecast reads `stopped` - and is never restarted: the only way
past it is an answer. Stopping an already-stopped clock writes nothing a second time. The
event is `question_clock_stopped`, payload `{ questionId }`, with the person as actor, and
it requeues the question's chat message at its current level, the same as a level change
does.

The Ballot card of an open question reads that forecast as one line under the pills: `Goes ahead on
"per-node" at 14:20, in 40 minutes. Easy to undo.` The time is the reader's own, and "Easy" or
"Hard" comes from the question's `undo`. Where the recommendation needs a person, the board goes
ahead on the fallback, and the line says why: `Goes ahead on "skip" at 14:20, in 40 minutes, since
the recommendation needs a person. Easy to undo.` Where the question never settles the line is
`whyText`. **Stop the clock** sits beside the
level control, only where a clock is running; pressing it calls the route above, the card reads
again and the line becomes `The clock is stopped. It waits for you.` A refusal shows as a sentence
under the button. A question the board has settled says so in its look back: `The board went ahead
on "per-node" at 14:20, after the 1-hour wait for easy questions, at build.` Where `waitMinutes` is
null, because it settled before the wait was recorded, the sentence leaves the wait out. The list by
issue says the same under a look back.

## What a session may answer

An ambition standing in the implementation column can be sent to answer one open
question beneath it, instead of running its pass. The board decides, and only
when all of this holds:

- The question is at `build` or `merge`. A `hold` question is never answered by a
  session, whatever the context says: it waits for a person
  ([the three levels](#the-three-levels)).
- It has no answer yet, and its issue has not closed.
- It is on an issue beneath the ambition, at any depth. A question on the
  ambition itself is never answered this way.
- Nothing from the question's issue up to the ambition is flagged dangerous, and
  the ambition is not either.
- No finished session has answered it already. A question is dispatched once: a
  session that ended `worked` and named the question takes it off the list, and
  one that was dropped does not.

Where two questions qualify, the newer one goes first. This comes before the
ambition's pass, so with both available the question is answered first. A board
with no playbook row marked *answers questions* runs the pass as it always has.

The work is dispatched on the ambition, not on the issue the question is on, and
`hatch queue` names both, as `answers the question on HA-12: <first line>`. The
dispatch carries the question itself as `answering`; see
[the API reference](api-reference#work-what-a-runner-asks-the-board-for).

The session reads the question in its prompt and records its answer with
`hatch answer <key> <id> "<text>"`, on the question's own issue, or comments
that the context does not settle it and stops
([the question to answer](what-a-session-is-told#the-question-to-answer)).
Either way it ends as worked, so a question it declined is not aimed at it again.

The answer is a session's own, so it reads as a look back: the person looks it
over on the Ballot afterwards and keeps or overturns it
([looking back](#looking-back)).

## How the operator answers

An unanswered question shows in four places, and a hold-level one on an
ambition's tree in a fifth:

- The **Ballot**, at `/ballot`. It has no place in the nav bar or the phone
  menu. You reach it from the attention panel's **Answer on the Ballot** row,
  from the **Waiting on you** tile on the Ambitions page, and with **Go to Ballot** in
  the console. It shows one question at a time,
  the one holding the most work first, as a card: the issue it is on, what it
  holds and its level - the open tickets on it and beneath it, and every open ticket that
  waits on any of those by `hatch depends`, followed to the end, counted the way the
  [waiting list](api-reference#the-thread) counts them, so a ticket you cannot see can add to the
  number but is never named, its options with the recommended one first, and **Say
  something else** for the rest. A question the loop decided without you is
  drawn differently: see [looking back](#looking-back). **Skip** moves to the next without writing
  anything, and a skipped question comes round again after the last. A switch
  under the header, **By issue**, shows the list instead, which lists every
  waiting question under the issues that enclose it, each issue drawn with the
  first lines of its Specification (its description where it has no
  Specification) above its questions, and a child issue nested
  inside its parent. It answers in place: each question is drawn as the issue
  page draws it, a look-back question with the same **Keep** and **Overturn**
  as the card, with who asked and when, its options as buttons with the
  recommended one marked, and the answer box and **Answer** button. The
  recommended option is one press and Enter away. Once the answer lands the
  question leaves the Ballot, an issue left with no question beneath it goes
  too, and the count in the bar drops without a reload. A refused answer shows
  its error beside the row, which stays with what was typed. Each issue on it
  also has **Preview**, which opens the issue in a dialog where its questions
  are answered the same way, and **Open in new tab**; the key opens the issue.
  The dialog is the board's peek, without the move, remand and delete
  controls: the status shows as a plain pill. Answering leaves it open and the
  Ballot behind it refreshes. It follows the tab's project scope, and a
  question answered elsewhere leaves it.
- A `?` badge with a count, on the ticket's card on the board.
- **Questions to answer**, in the **What is waiting on you** panel
  ([watching the loop](watching-the-loop#what-is-waiting-on-you)). It opens with
  a row, **Answer on the Ballot**, with the count, that goes to the Ballot. One
  smaller entry per question follows, oldest first, and opens the issue. The
  panel does not answer in place.
- The **Waiting on you** card on the issue page, where each question shows its
  options with the recommended one marked.
- Clicking the card behind the badge opens the peek with the same card drawn
  above the Description, answerable the same way. The badge clears on the
  board behind the dialog once it is.
- A hold-level question anywhere on an ambition's tree also shows atop [the
  Ambitions page](ambitions#the-ambitions-page), in the **Waiting on you** tile
  above the rows, each line linking to the Ballot.

The panel and the Ballot leave out the questions on a
[parked](#parked-tickets) ticket, but for a session's split that the Ballot
[has not yet told anybody of](#parked-tickets), and a ticket whose
[day to look again](#parked-tickets) has come, which only the Ballot shows.

**Not now** is for a question you cannot answer yet. It sits under the options,
or above the answer box where there are none, on the issue page's **Waiting on
you** card and on both views of the Ballot. It is not an answer. It opens the
[split dialog](issues#splitting-an-epic-at-its-blocker), with the question in
the first field and its ticket ticked as the blocked one. On an epic's own
question, the tickets the board calls stuck are ticked. A ticket under no other
and with nothing under it is offered **Park it whole** and **Have a session split
it**; one with nothing under it but under another ticket has the second press
under the lists. Pressing **Not now** writes
nothing, and leaving the dialog leaves the question open. Once a split is made
from the Ballot, the question's card goes and the next takes its place.

It is not drawn on a look-back, on a question that is answered or set aside, or
on a parked, finished or deferred ticket. The peek does not draw it, since it
has its own **Split**. Slack messages do not carry it.

Where the ticket links pictures, a row of small ones sits under the question in
each of those places that asks for an answer: the Ballot's card and its list by
issue, the **Waiting on you** card and the peek. A ticket's pictures are the
images its Specification links, then those its description links: each once, in
order of first appearance, at most 12. A picture is a link to
`/api/images/<id>`, relative or absolute, and its name is the link's alt text,
or `Picture 1`, `Picture 2` and so on where that is empty. An attachment link is
not one. A ticket with none shows no row.

Pressing a picture opens it in a viewer over the page: the picture as large as
the window allows, its name, **Previous**, **Next** and **Close**. The left and
right arrow keys step too. Escape closes the viewer alone, so over the peek the
peek stays open and the answer is as you left it. On a phone the viewer fills
the screen.

A question whose options carry pictures is a design choice, and draws as cards:
each option's picture over its label and detail, three to a row (two where there
are two or four options), one to a row on a phone. An option with no picture has
an empty frame the same size. Pressing the label does what pressing an option
does anywhere. Pressing a picture opens the viewer on that option, with its
label and detail, and **Previous** and **Next** step through every option,
including one with no picture. **Choose** in the viewer presses that option. The
thread draws the same cards under an answered question, with no **Choose**. A
picture shown on an option is left out of the row of ticket pictures, and with
none left there is no row.

Under each question's options, on the Ballot, the issue page's card and the
peek alike, a line says its level in words - *nothing moves until this is
answered*, *built but not merged until this is answered* or *merges now; the
answer is looked over after* - above three buttons, **hold**, **build** and
**merge**, with the current level marked and pressed. Pressing another sets it
([the three levels](#the-three-levels)) and the page reads again. A refused
change shows the server's sentence beside the buttons, and the level stays
where it was. A question that offers no recommendation says so and offers only
**hold**, since `build` and `merge` would be refused. An issue that shipped
with questions open shows no level control, because the level no longer
matters. The card's first line follows the strictest level among its
questions: at `hold` the ticket is not picked up again until they are answered;
at `build` it is built on the recommendation and waits in review; at `merge` it
is built and merged on the recommendation, and the questions wait for a look
back.

Choosing an option makes its label the answer's text. It does not send it:
**Answer**, or Enter, does. The box stays editable, so an answer the options did
not anticipate is typed over the label. An answer is one line. A longer reply,
or an answer with a caveat under it, is a comment.

From a terminal, `hatch questions` lists what is open and `hatch answer` settles
one, taking an option by its number ([the CLI reference](cli-reference#answer)
has the rest).

A question that has waited longer than `Hatch__GooseQuestionHours` (a day, by
default) opens one finding from [the goose](the-goose#questions-waiting), which
lists every such question, oldest first. It only says they are waiting; it
suggests no answer and answers none.

## Looking back

A look-back question is one of three kinds, each already decided without you:

- Asked at `merge` on an issue the board has since closed, with nobody
  answering: the work went ahead on the recommended option, and the question
  waited for your say ([what an open question blocks](#what-an-open-question-blocks)).
- Asked at `build` or `merge`, answered only by a session - an API key, never a
  person - whatever column its issue stands in, open or closed. A session's
  own answer to a question of its own kind reads the same way, by design: the
  mark is the author's kind, not how the answer was given.
- Settled by the board ([when a question waits too long](#when-a-question-waits-too-long)):
  at `build` or `merge` with nobody answering, because the board moved it there
  after it waited past its project's time. The work went ahead, or at `build` was
  built, on the recommended option, or on the fallback where the recommendation
  needed a person.

The Ballot draws any of them apart from an open one. Where a session answered,
*Answered by a session* names it, then the decision - the first line of its
answer - then *Found in*, with the rest of that answer rendered as markdown.
Where nobody answered at all, closed or settled, *Decided without you* names the option the
board settled on, or else the recommended one. Either way, a line under it says what has happened since: the
column the issue stands in, the day it closed, and whether its pull request
merged or its work landed on the trunk. A clause the board has nothing for is
left out. The pill still reads what it holds, as any question's does - usually
*Holds nothing* once an issue has closed, but not where a session answered one
still open, and still holding live work beneath it.

Two presses, on both Ballot views: the card, and the list by issue.

- **Keep** agrees with the loop. It records the decision - the session's own
  answer where one gave it, else the option the board settled on, else the
  recommended one - as your own answer,
  exactly as pressing that option on an open question would, and the card
  moves on. It is disabled only where neither a session answered nor an option
  was recommended, since there is then nothing to keep.
- **Overturn** disagrees. It shows the other options, where the question
  offered any - the recommendation among them where the board took the fallback -
  and the box. Choosing one, or typing your own, and pressing
  **Overturn** records that as your answer and files one task to bring the
  work in line. The card names the task as a link, and **Next** moves on. A
  refused overturn shows the server's sentence on the card and keeps what you
  chose and typed.

**Keep all**, one button on the one message a person is sent on
[return from being away](hatch-in-slack#while-you-are-away), does what Keep
does, once each, for every look back that message listed and that is still
open to it: in the person's own name, as their own answer. A decision
somebody else already answered by the time of the press is left as it is -
it is a person's answer already - and one overturned since the message was
sent is left alone too. The message is edited afterward to say how many it
kept; the rest still wait on the Ballot.

The task goes under the issue the question was on, or under its nearest
ancestor that can take a task where that issue cannot, since a task cannot
hang under a task. It lands in the leftmost column when a person overturns and
in the agents' column when an API key does. It is [filed from](issues#filed-from)
the issue the question was on.

## Making an answer a principle

Where a question has an ambition above it, at any depth, its answer can become one of that ambition's principles with a press. It shows in two places:

- On the issue page, under an answered question's own answer.
- On the Ballot's look-back card, as a checkbox beside **Keep** and **Overturn**. Ticking it adds the sentence box; pressing either button answers the question first and promotes right after.

Both start with the sentence prefilled from the answer, collapsed to one line, and it is the person's to edit before pressing **Promote** - an answer like `per-node` is not a rule anyone could hold to as written. It is a person's press alone: a key is refused, the way it is refused setting a question's level ([the three levels](#the-three-levels)).

The press refuses a sentence that the ambition's description or its Specification already holds as a principle. Otherwise it appends the sentence as a bullet under the `## Principles` heading of the ambition's Specification where it has one, naming the person as the Specification's last writer, and of its description where it has none, adding the heading itself where the text had none. Success names the ambition - *Now a principle of* and a link; a refusal shows the server's own sentence and keeps what was typed. The ambition's History shows it as `principle_promoted`, beside the `respecified` row (or `redescribed`, where the description took it) the same edit writes - the two land in the one save, so they read together.

## Where the answer lives afterwards

On the issue, as an answer comment bound to the question it settles, with who
wrote it and when. The question stays in the thread with its options, so the
alternatives that were not taken remain on the record. Which option was taken is
not stored separately: the answer's text is the option's label, and a second
record saying it in numbers could only come to disagree with the first.

A program's answer carries its kind: an answer an API key wrote is marked
*a session* beside its author, on the issue page's own comment thread and
wherever the Ballot draws it. An answer written before the column existed, or
one the board wrote in its own voice, carries no kind and draws no mark.

A later increment on the ticket is handed each answered question with its
answer and who gave it, as settled under *Decisions already made* ([what a
session is told](what-a-session-is-told#decisions-already-made)), and is told
not to ask again. Answering a question once is what stops the next session from
reopening it.

An overturn leaves the same answer comment and nothing more on the question
itself. The rework it files is a separate ticket, [filed
from](issues#filed-from) the issue the question was on — that task, not the
question, is where to look for what an overturn set in motion.

A question can also be **set aside**: nothing was decided, and it is asked again
on another ticket, with the same words, options, recommendation and undo grade,
and the level only where a person had set it. Splitting a ticket is what does
this; there is no press and no route for it on its own. The old question stays
in the thread with its options and reads *Not decided now. Asked again on
`AER-40`*, with a link. A reader who may not see that ticket is told *Asked
again on another ticket*, with no key.

A question set aside is not open. It holds no ticket, waits on nobody, never
settles, is on neither the Ballot nor the waiting list, and counts in no
decisions limit. It is not a decision either: a session is not handed it under
*Decisions already made*, and the decisions reports count it as neither answered
nor owed. Answering it, changing its level, stopping its clock or overturning it
is refused with a `409` that names where it is asked now, and a press on its old
Slack message says the same. Asking it again on a parked ticket sends no Slack
message, since it waits on nobody there. Where the new question is deleted, the
old one is open again.
