---
title: Flow, WIP and the battery
section: Concepts
order: 80
summary: How the WIP limits, the fold, stalls, the battery and preemption keep a loop that can work any ticket from working all of them at once.
---

A loop that can work any ticket will work all of them at once. Nothing about a
ticket being ready stops a second one being ready too, and a third, until a
board that was meant to move one thing forward at a time has a dozen half-done.
Every mechanism on this page exists to stop that: a limit on how much may be in
progress, a rule that an issue the board will not dispatch says so, a rule for
a session that moved nothing, a reading of the account the loop is spending,
and a way for urgent work to take a runner that is busy with something less.

## WIP limits

The WIP section is one set of columns, the ones ticked **WIP** — see [the board
and its columns](the-board-and-its-columns) for the flag. A limit is a number
on the section, and the section counts work in two slices, always both and
always in this order:

- `story,bug` — a story or a bug counts here.
- `epic` — an epic counts here.

A `work` ticket counts by its shape. One with children counts with the epics, and
one with none counts with the stories and bugs, so what this page says of a story
holds for it too. A ticket in the section that gains its first child moves to the
epic slice, even where that takes the slice over its limit. Nothing is moved back.

A task counts toward neither, so tasks are never held by a WIP limit. Each
slice has its own limit, and a slice with none still exists and still reports
its load; it just has nothing to hold anyone back with.

A limit is measured as that slice's load across the whole WIP section, not per
column: five stories and bugs spread over three WIP columns are five against
the one limit.

A pause frees the slot it would have held. A paused issue, or one in a paused
project, is not counted in the section's load: a person set it aside, and the
section does not keep room for it.

A limit is either a number or a multiple of runners, written `3x` for three per
live runner. A multiple follows the fleet: it grows when a runner joins and
shrinks when one goes, and the band says how it was reached, `WIP 24 of 30 (3 × 10
runners)`. To choose one, use Little's law: the work in progress is the finish
rate times the time each item spends in progress. Estimate how many items your
fleet finishes in the time one takes to get through the section, and divide by
the number of runners - that quotient is about the multiple to start from. Too
high a multiple lets work pile up half done; too low leaves runners waiting on
a slot. Watch how often the band reads *full*, and move it a step at a time.
With no runner counted the limit is the multiple itself, so work can still come in.

Exempt work frees its slot too. An issue is exempt when it is waiting on a person,
or on a runner nobody has, so it cannot move however free the section is. An exempt
issue is not counted in the load. Hatch checks five reasons in this order and names
the first that applies: "it is human work", "held for a person", "an open question
holds it", "no live runner can take it", and "every open child is exempt".
`hatch board` prints the count after the slice's line, with each exempt issue and
its reason beneath. Work a runner holds, or that has a runner anywhere under it,
always keeps its place in the count. When an issue stops being exempt, it counts
again and may leave a slice over its limit. Nothing is moved back.

The browser board's own band carries the same count, beside "on the way" in a
limited slice's parenthetical - `(1 on the way, 8 exempt)`. Once a slice has
anything exempt, hovering or focusing that parenthetical opens the same list
as text: each exempt issue as a link, its title and why, ending in a count of
however many sit past what the reader may see.

An epic also carries a limit of its own, over its direct stories and bugs — how
many of them may be in the WIP section at once. A work ticket that has children
carries one too, called *Children at once* on its page; one with no children
has no such field. It is held beside the
section-wide limit, not instead of it, and it is off by default: an epic with no
number set holds none of its stories back.

When a slice is full, the move into the section is held, and the sentence says
which slice or epic is full and at what count:

- *the WIP section is full — 5 of 5 stories, bugs, and work tickets are in it*
- *an epic is at its limit — 1 of 1 of its stories, bugs, and work tickets is in
  the WIP section*, naming the epic

The band above the WIP columns names its first part with a count alone and
prefixes the epic part with its words: `WIP 3 of 5 · epics and work tickets with
children 1 of 2`.

A project can hold its own stories and bugs back too, by how many decisions it
owes. Give it a decisions limit and, while it owes that many - questions waiting
on an answer, and pull requests waiting on an approver, none of them on a
[parked](questions-and-decisions#parked-tickets) ticket, which waits in the
board's [Parking Lot](the-board-and-its-columns#the-parking-lot) - a story or a bug of it
cannot enter the section, from a move, a patch, a bulk edit or a filing. The
sentence names the keys to deal with first, up to five:

- *HA owes 6 of 6 decisions - answer the questions on HA-12 and HA-30, or
  approve the pull requests on HA-40, first*

It is judged after the other two, so where the section or an epic is full too,
theirs is the sentence said. A person may press *Move anyway*; an agent may not.
An owner sets the limit under Manage, Projects, Edit, and clears it with a blank
box. The project's row there shows `Decisions: 4 of 6 owed`, or `No limit`. The
*Move anyway* dialog for a held move says nothing more is started until the
named questions are answered.

Where both are full, the section's sentence is the one said. Either way,
nothing more is pulled in until something leaves.

## The fold

An issue the board will not dispatch is *folded*, and a fold always carries a
sentence saying why. These are the reasons, in the order the dispatcher asks
them — the first that applies is the one said:

1. **A ready date that has not arrived.** The issue is dated for later; see
   [issues](issues) for ready dates.
2. **An open question.** The issue is waiting on a person, not on an agent; see
   [questions and decisions](questions-and-decisions).
3. **An unmet dependency.** Something it waits on has not landed; dependencies
   are also on [issues](issues).
4. **An epic with nothing filed under it.** *Nothing is filed under it — an epic
   runs its stories, and it has none.*
5. **A full WIP section, or an epic at its own limit.** The two sentences above,
   each with a tail saying nothing more is pulled in until something leaves.
   When runners sit idle while this fold holds work back, the goose says so and
   names what fills the limit; see `wip-holding` in [the goose](the-goose).
   A project that owes as many decisions as its limit folds its stories and
   bugs the same way, with the sentence above and *nothing more is started
   until they are answered*. That one waits on a person, not on work leaving,
   so the loop leaves it until the questions are answered or the pull requests
   approved.
6. **No playbook for the move.** Asked last, because it is only worth saying
   about an issue that is otherwise a candidate; see [playbooks](playbooks) for
   how a move is matched.

A fold is free and never permanent. It is asked again on every
pass, so nothing is ever un-folded by hand: when the date arrives, the question
is answered, the dependency lands, a story is filed under the epic, a slot
opens or a playbook is written, the next pass finds the issue clear and
dispatches it.

`hatch queue` prints every issue a pass would look at and why — each row with
its sentence, or nothing where the issue is clear. It is `GET
/api/work/queue` underneath, and it is where to look first when a ticket
you expected to move has not.

## When an increment does nothing

A **stall** is a session that ends with the ticket in the column it found it
in; a plain advance with no `work-log` counts as not moved. It matters because
nothing about the board changed, so the next pass would pick the same ticket
and spend the same money, all night. Stalls escalate, and each is written on
the ticket:

1. **The first in a row is let go.** One comment says why, with the command to
   resume the session. There is no mark, and the ticket is free for the very
   next pass.
2. **The second is marked.** The comment is joined by a stall mark, which
   records when and why and blocks the next dispatch. The queue then says the
   ticket was *stalled N minutes ago* and *resumes itself after 15 minutes*.
   The wait is `Hatch:StallResumeMinutes`, and `0` never resumes a ticket
   unattended.
3. **The third in a row is held for a person.** `Hatch:StallResumeLimit`
   defaults to 3. After its window the queue's sentence becomes *stalled 3 times
   in a row … held for a person now*, and the board stops resuming it. A
   person's **Resume now** or **Hold for me** clears the mark.

The count is of consecutive releases that dropped the ticket. It starts again
after a release that worked, a change of status, or a person's answer.

A ticket an increment let go is also left to a different live runner: while
another runner could take it, the runner that dropped it is told to leave it,
and with only one runner nothing changes.

Some endings that look like a stall are not one, and count toward nothing:

- A session that spent nothing. If the session's work-log row shows no tokens
  and an error, the board declines the stall mark: the ticket keeps the record
  it had, the history says *No stall mark: the session spent nothing*, and the
  release is not added to the count above. The ticket is free for the very
  next pass. The cause is the runner's, not the ticket's. A session with any
  tokens, or one that ended without an error, is counted as before.
- Filing issues under the ticket. The ticket is measured against the children
  it had at dispatch, and a new key is progress.
- A session that asked a question. The open question is the flag.
- Running out of usage; the runner waits for the reset.
- Being preempted, below.
- Losing the lease.
- A hop, where no session ran.
- A hard limit, which published what the session left.

A separate counter ends the night: three increments in a row that exit
non-zero. The endings above do not count toward it either. See [One increment
and the loop](one-increment-and-the-loop#stalls) for the escalation as the
operator of a loop meets it.

## The battery

The battery is how much of the account an unattended pass would spend is left,
and when it comes back. It is optional by design: a person no runner has ever
reported for gets no battery at all, with no placeholder and no error — the
endpoint answers `204`. That is a supported state, and it is the default.

**Where the reading comes from.** The runner reports the account's usage on the
heartbeat it already sends, and on the claim heartbeat while an increment
runs. During a session the reading comes from the session's own stream; between sessions it comes from a `/usage` probe on its own
two-minute clock. That clock runs while the loop naps between passes, however
long `--interval` is, and each answer is followed at once by a heartbeat that
carries it. The same probe runs every two minutes through a running increment,
so the reading never ages past what the board trusts. Hatch keeps it per person and answers only the caller's own. A
person with two runners has one account, so the freshest whole reading wins
rather than a merge of the two.

**How soon the page follows.** The page itself re-reads every thirty
seconds, matching the claim heartbeat's own interval, while the tab is on
screen. A tab nobody is looking at asks nothing, and asks once when it is
brought forward, so an operator watching the console sees the battery move
within about a minute of them.

**What it shows.** The colour is decided on the client from the percentage
used: green under 50%, yellow from 50% to 79%, red from 80%. The battery takes
the worst window, the one with the highest percentage, and never the `extra`
credit-line row. Where the top bar is short of room the battery is its colour alone, a square with the glyph and no figure; its name and tooltip still say the percentage. Shorter still, it leaves the bar for a usage row at the top of the gear's panel, with the same colour, the percentage and the same dialog ([the order the bar folds in](getting-started#the-top-bar)). Opened, each window is two bars, spent and time gone; a dashed time bar
means no reset is known, and a window that has already reset reads as not
started. A reading is `ok` within five minutes of when Hatch received it and
`stale` after, still shown with its age; there is no other state. Below those
windows, every runner of this person's own draws a row - named, live or gone,
with its own age and, where it has reported one, its own two bars the same
way - so a person with two runners sees two rows and can tell which one a
number came from. Refresh re-reads Hatch's own row only. [Watching the
loop](watching-the-loop#the-battery) has the panel itself.

**What the loop does as it runs down.** An unattended pass reads the same
reading before it touches work at the bottom of the [priority](issues#priority)
scale:

- **Economy** work is taken only if every window of the account is ahead of its
  own pace with 10 points to spare.
- **Low** work is taken only if the session window alone is on pace.
- **Heavy** rows are skipped while the session window is used at or past a
  threshold, and the pass takes the next light row instead. A row is heavy when
  it runs on opus or fable (an alias or a pinned id) at `xhigh` or `max` effort,
  by its own override or its playbook's. A local model is never heavy. The
  threshold is a percent of the five-hour window, 80 until an admin changes it
  in the **Heavy rows** box on Settings. The queue shows the row as `saving
  usage: 84% of the session window used, past the 80% heavy rows wait under`, and
  the board's flow band says *Saving usage*. The window resets by itself, so the
  hold is never a stall. A window that has already reset, or one with no reset
  time, holds nothing.

Naming the ticket by hand, or a hop, skips all three gates. With no reading yet,
or a key owned by nobody, the economy and low gates fold, but a heavy row is not
held: it waits on a reading that says the window is used, never on the lack of
one. A runner whose account is spent waits for the reset, and none of that is a
stall. [One increment and the
loop](one-increment-and-the-loop#one-pass-in-order) has where the gates sit in a
pass.

**Not a budget.** Nothing is capped or metered by the battery. It reads the
account's own limits and decides nothing except those three gates. The cap on
what a run spends is `--max-spend`; see [bounds, timeouts and
stopping](one-increment-and-the-loop#bounds-timeouts-and-stopping).

## Preemption

A runner heartbeating on ordinary work can be told it has been **preempted**
when emergency-level work is actionable and nobody holds it. Nothing is
nominated or reserved in advance. It is decided at each heartbeat from the board
as it stands, which is what lets an urgent ticket walk the board on one runner.

The runner is told only when all five of these hold:

1. An emergency ticket is actionable and unclaimed.
2. The runner's own ticket is below emergency. Emergency work is never
   preempted, and that is judged by the ticket's *effective* level: a story or
   task under an emergency epic is as safe as one marked emergency itself (see
   [priority](issues#priority), which is inherited).
3. Its ticket is last in the dispatcher's order among the live claims not yet
   told: economy before low, and low before normal and expedited.
4. Fewer runners have already been told than there are emergency tickets
   waiting.
5. No live runner is free. A free one takes the emergency ticket on its own next
   pass, so preempting would spend a session to gain nothing.

When it is told, the session is cancelled, the tree is committed and pushed to
the ticket's branch, one comment names the emergency ticket, and the claim is
released as `preempted`. That is not a stall and not a failure: the night's tally
lists it separately.

## Reports

**Reports** turns this page's own mechanics into pictures: the Timeline
report draws when each epic was in flight and how long its work sat in each
column; Cumulative flow draws how much work sat in each column over time,
and where it is piling up, and a **Colour by** control lets that same stack
be cut by project instead of by column. The Changelog draws what landed, day,
week or month at a time. **Activity** answers what one person or key did:
pick an actor, and it reads the range as a headline (the total and the top
kinds in words), a graph of the rate of work over time, a rundown with one row
per issue touched, and beneath it the
trail of events as evidence, the newest 500 with a line saying so when more
existed. It opens on you when you are in the directory, and on nobody, with a
sentence saying to choose, when you are not; the address carries `?actor=`,
the project and the window, and an actor in the address who is not in the
directory (a revoked key, say) is still read. Nothing on it writes to the board.

The graph is one bar per day (or per hour, over a day or less), oldest first,
with a line through the rolling mean. **Events** and **Estimated hours** switch
what it measures and rescale the whole graph — the two never share an axis; a
day with nothing in it is a bar of no height, not a gap, and hovering its slot
says what it holds. Under the graph a sentence says what the line is (`3-day
rolling mean of events per day`), and a **Window, days** field changes how many
days the mean trails over, from 1 to 90; a value outside that is not sent. The
address carries `measure` and `window`, so a pasted link opens on the same
picture.

Past eight weeks a **Bars** / **Calendar** toggle appears beside the graph; at
eight weeks or under it does not, and the page always draws Bars. Calendar
draws one cell a day, Monday-to-Sunday columns, shaded by the same measure and
the same scale the bars use, so the two never disagree; a day with nothing in
it is still a cell, shaded palest rather than left blank, and its title names
the day and what it holds. The address carries `view=calendar`; eight weeks
or under, or anything else, reads as Bars.

The Timeline, Cumulative flow, Changelog, Consumption and Activity reports each follow the tab's
[scope](the-board-and-its-columns#scoping-a-tab-to-projects), and their project
control works within it. Under a scope it lists only the scope's projects, and
*all* means every project in scope: the Timeline's empty choice then reads **All
in scope** rather than **All projects**, and the others tick every
one of the scope's projects to begin with. A `?project=` in the address that
lies outside the scope is ignored, not rewritten. A scope of one project draws
no control at all, since there is nothing to choose between.

The **WIP** report draws this page's own meter over time instead: a block
per slice, its load and what was exempt beside the limit, and how many
runners sat idle, stepped across a window. It is house-wide and ignores a
scope, unlike the reports above.
