---
title: The goose
section: Running agents
order: 55
summary: The server's own sweep of the board, every minute, and how to read the record it keeps.
---

The goose is Hatch's watcher. Every minute the server looks over the board by
itself, with no runner working and no browser open, and writes down that it
did. When the goose is running, the record grows or its newest row's last
sweep stays recent. When it is not, nothing else on the board will say so.

## What a sweep is

A sweep asks each of the goose's checks two things: what did you look at, and
what did you conclude? Each answer is a line of plain text. The checks run in a
fixed order, one after another.

A check that fails does not stop the sweep. Its entry says it failed and
carries the error text, and the checks after it still run.

A sweep with no checks at all - were every one ever removed - still records
that it ran and nothing more. That is still the proof the watcher is alive.

Only one sweep runs at a time, even with several servers on one database. A
sweep that starts while another is running writes nothing. A sweep still
running when the next is due means the next one is skipped, not queued.

## The page

The **Goose** page, at `/goose` and in the **Agents** group of the nav, is
where all of this is read. You do not need the API for it. From top to bottom:

- **A line saying whether the goose is running** and when it last swept. A
  stopped goose says so in the attention panel's own words.
- **Open findings**, longest-standing first. A row says what is wrong, which
  check found it, its project, and how long ago the condition began.
- **What the board did**, newest first: a pause the board set on a runner, or a
  question it asked about a ticket. A row says what it was, when, where, and the
  reason or the question's first line. A standing pause links to its runner's
  page, where **Lift pause** is. An open question links to its ticket, where
  the answer buttons are. An ended pause and an answered question stay for the
  days kept, say so (the answer, and who gave it), and link to the same place
  without asking for a press.
- **Runs**, newest first. A row says when the run first and last ran, how many
  sweeps it holds, how long the slowest took, how many checks ran (and how many
  of them failed), and how many findings were open at its last sweep. The last
  sweep, because a run's entries are the latest sweep's.
- **Closed findings**, the one that closed last first. A row says how long the
  finding lasted and when it closed.

Press a run to open it in place: each check, with what it looked at and
concluded, or the error it failed with. Press a finding to open it: its
evidence, one label and value to a line.

An open or closed finding has the same **File a bug** button the attention
panel has, and shows the bug's key once one is filed. Opened, a finding that
has a bug also shows the bug's key and column, the brief it was filed with, and
what each session on it reported, newest first: the title, the summary, when,
and which runner. Nothing is copied to the finding. The brief is the bug's own
[Specification](issues#description-and-specification), or its description where it has none, the reports are its [work log](watching-the-loop), and the runner
is read from the event that released each session. A session from before a
release named its runner shows none.

The page reads again every minute, the attention control's own interval,
while the tab is on screen; a tab nobody is looking at asks nothing, and asks
once when it is brought forward. A caller who reaches only some of the
projects sees the findings of their projects and no runs, with one line saying
that runs cover the whole board, and sees what the board did on the runners and
projects they reach. Each empty list says so: no runs yet, nothing open, nothing
closed in the days kept, and the board has done nothing by itself in the days
kept.

## How to read a run

The record is a list of **runs**, not a list of sweeps. A sweep that concluded
exactly what the one before it did is folded into that run instead of adding a
row, so a quiet board is one row however long it stays quiet. Each run shows:

- **First ran** and **last ran**: when its first and latest sweeps started.
  A run whose last sweep is recent is the goose still running now.
- **Sweeps**: how many sweeps it holds. Sixty in an hour is the goose keeping
  its pace.
- **Longest**: the slowest of those sweeps, in milliseconds. The page writes it
  as a duration, such as `340 ms` or `1.2 s`.

Open a run to see its entries: one per check, in the order they ran, with what
the check looked at, what it concluded, and whether it failed. The entries are
the latest sweep's. What a check looked at can change between folded sweeps
(three issues, then four); only a different conclusion, or a check that starts
or stops failing, starts a new run. How long a sweep took never does.

A new row, then, means something changed. The newest row's last-ran time is
how fresh the watcher is.

## Settings

All thirteen are server settings, set in the environment like any other
([Deployment overview](deployment-overview)):

| Variable | Default | Meaning |
|---|---|---|
| `Hatch__GooseIntervalSeconds` | `60` | Seconds between sweeps. Zero or less falls back to `60`. |
| `Hatch__GooseKeepDays` | `7` | Days a run is kept after its last sweep. `0` keeps everything. Less than that falls back to `7`. |
| `Hatch__GooseTrainReadyMinutes` | `30` | How long a merge train's head may be judged mergeable before the `train-ready` check below opens a finding. `0` turns the check off, and the `train-no-driver` check below with it; less than that falls back to `30`. |
| `Hatch__GooseUnclaimedMinutes` | `10` | How long a project may have ready work and a live, idle runner able to take some of it before the `ready-unclaimed` check below opens a finding. `0` turns the check off; a negative value falls back to `10`. |
| `Hatch__GooseNoRunnerMinutes` | `15` | How long a project may have ready work that no live runner can take before the `ready-no-runner` check below opens a finding. `0` turns the check off; a negative value falls back to `15`. |
| `Hatch__GooseWipIdleRunners` | `3` | How many live runners must hold no claim, for `Hatch__GooseWipIdleMinutes`, while the WIP section folds ready work, before the `wip-holding` check below opens a finding. `0` turns the check off; a negative value falls back to `3`. |
| `Hatch__GooseWipIdleMinutes` | `15` | How long that many live runners may hold no claim while the WIP section folds ready work before the `wip-holding` check below opens a finding. `0` turns the check off; a negative value falls back to `15`. |
| `Hatch__GooseRepeatClaims` | `5` | How many claims by one runner on one ticket, with the ticket not moving, make the `claim-repeating` check below open a finding. `0` turns the check off; less than that falls back to `5`. |
| `Hatch__GooseQuestionHours` | `24` | How long a question may wait before the `questions-waiting` check below opens a finding. `0` turns the check off; less than that falls back to `24`. |
| `Hatch__GooseChatSendMinutes` | `60` | How many minutes sends to a chat workspace or room may keep failing before the `chat-sends-failing` check below opens a finding. `0` turns the check off; less than that falls back to `60`. |
| `Hatch__GooseChatListenMinutes` | `60` | How many minutes a chat workspace's connection may keep failing to open before the `chat-listen-failing` check below opens a finding. `0` turns the check off; less than that falls back to `60`. |
| `Hatch__GooseStandingHours` | `4` | How many hours a ticket may stand in one column, with no runner on it and nobody it is waiting for, before the `standing-still` check below opens a finding. `0` turns the check off; less than that falls back to `4`. |
| `Hatch__GooseHopWaitingMinutes` | `10` | How many minutes a pre-approved ticket may stand ready for the board to move, with nothing moving it, before the `hop-waiting` check below opens a finding. `0` turns the check off; a negative value falls back to `10`. |
| `Hatch__GooseStuckMinutes` | `60` | How many minutes the board's own stuck mark, a ready step no live runner can take, or a ring or dead-end chain may stand before the `stuck` check below lists the ticket. `0` turns the check off and clears its rows; a negative value falls back to `60`. |

Each sweep also deletes the runs whose last sweep is older than the keep
window.

## Findings

Some checks do more than conclude a sentence: they watch for a condition that
has stood too long, and open a **finding** - a stored row with its own
sentence and evidence, kept until a sweep stops seeing the condition.

A finding carries which check opened it, what it is about (a project, usually),
when the condition it reports began, when the finding itself opened (once the
condition had stood the check's own bound), when it closed, and the bug filed
from it, if any has been. At most one finding is open at a time for a given
check and subject. A check that opens one may still refresh its sentence and
evidence on every later sweep the condition is still true; the two times it
began and opened never change once set. A closed finding is kept for the same
`Hatch__GooseKeepDays` window a run is, and only once its bug, if it has one,
has landed in a terminal column - an open finding is never deleted.

The goose never files that bug. A person does, by handing the finding to an
agent with `POST /api/goose/findings/{id}/bug`: it files one bug, in the
finding's own project, and stores it on the finding. The bug's title names the
problem, and its description is the brief (the finding's card reads it from the bug's Specification once the bug has one) - the sentence, when the condition
began, the evidence written out one line each, the check and its bound, and one
line asking for the cause and then either a fix or what a person has to do. A
finding that has already cleared can still be handed over, and its brief says
so. A second call answers the bug already filed. A finding that names no project
needs a `projectKey` in the call. No check counts a bug filed this way, so a
finding never watches its own fix.

### `train-ready`

Watches every project's merge train for a head - the row the train is acting
on next - that has been ready to merge, or needed its branch brought current,
for longer than `Hatch__GooseTrainReadyMinutes`. This is a second clock beside
the board's own stall watch, which only ever passes the driver over to another
runner: this one opens a finding a person can read even when there is no other
runner to hand the head to. The finding's sentence names the project and the
head, for example *"AER's merge train is standing: AER-12 is ready to merge
and has not"*; the evidence beside it names the head, the driver (or that none
is eligible), when the driver last acted in the project's merges column, how
many pull requests wait behind the head, and how many times a driver has
already been passed over on it. It needs no driver, so it also opens on a head
nobody could drive; `train-no-driver`, below, is the one that says why.

### `train-no-driver`

Tells a person, on the first sweep that sees it, that a project's merge train
has work ready and no runner able to drive it, and why each runner cannot. It
opens when the project's head is ready to merge, or needs its branch brought
current, and the board's choice of driver finds no runner that passes every
test. It has no bound: unlike `train-ready`, which counts from the head
becoming ready whether or not anybody could drive it, this one does not wait.
It closes on the sweep where a runner passes, the head changes, or the project
has no head. A head filed as the bug for another finding is left out, as
`train-ready` leaves it out.

A parked ticket is never a head, so a train whose approved tickets are all
parked opens neither finding, and the board passes over no driver for it.

The sentence names the project and the head, for example *"Nobody can drive
AER's merge train, and AER-12 is ready to merge."* The evidence names the head
and how it was judged, then one line for each live runner - one heard from
within `Hatch__RunnerGoneAfterSeconds` - giving its name and the first test it
fails, in the words the [merge train's page](review-pull-requests-and-the-merge-train)
uses: *"Cannot drive. It holds no checkout of AER's repository."* Where no
runner is live at all, one line says so instead.

It reads the choice of driver and writes nothing to it. It never picks a
driver, sets a runner aside or restarts a train; those are a person's own
presses. It has no setting of its own: `Hatch__GooseTrainReadyMinutes=0` turns
it off along with `train-ready`, since an operator who turned train findings
off meant both.

### `ready-unclaimed` and `ready-no-runner`

A person is told once a project's ready work has sat unclaimed - once while a
runner that could take it sits idle, and once while no live runner can take it
at all. Both read the same board the dispatcher does and add no rule of their
own about what is ready: a row the board's own scan calls clear, or held back
only behind higher-ranking work, that is not a hop and is not the merge
train's. Ready work filed as the bug for another finding is left out of both,
so a finding does not watch its own fix.

The two never both watch one project at once: a project with an idle taker is
`ready-unclaimed`'s to watch, and one with none at all is `ready-no-runner`'s.
Unlike the **Runner capacity** and **Waiting on a runner** sections of the
attention panel, which only ever say what is true right now, these say a
project has stood that way for a while - each has its own bound, below, and
neither opens until a project has stood past it.

`ready-unclaimed` opens once a project has ready work, a live runner able to
take some of it is idle, and nothing in the project has been claimed since the
condition began, for longer than `Hatch__GooseUnclaimedMinutes`. A claim taken
anywhere in the project restarts its clock, even one taken and released again
between two sweeps. Its sentence names the project and the count, for example
*"AER has 3 steps ready and no runner has taken one"*; the evidence beside it
names the steps (the first ten keys, and the count), each idle runner able to
take one and when it was last heard from, and the project's newest claim, or
that it has none.

`ready-no-runner` opens once a project has ready work that no live runner can
take at all - including a project with no live runner whatsoever - for longer
than `Hatch__GooseNoRunnerMinutes`. Its sentence reads *"AER has 3 steps ready
and no live runner can take them"*; the evidence names the steps the same way,
then, for each live runner, why it cannot take them, in the same words the
queue uses. With no live runner at all it says so, and lists when each known
runner - live or not - was last heard from.

### `wip-holding`

A person is told when runners stand idle because the WIP (work in progress)
section is full of work no runner can move, and which tickets fill it. The
dispatcher already folds a ticket whose move into the section would go over a
limit, and the queue names the tickets holding the slots, but only a person
reading the queue sees that. This check reads the same folds. It changes no
limit and moves nothing: it reports, and a person decides.

It opens once at least `Hatch__GooseWipIdleRunners` live runners have held no
claim for `Hatch__GooseWipIdleMinutes`, while the dispatcher folds at least
one ticket for a full limit. A live runner is one heard from recently that is
not paused, exhausted or retired. The subject is the limit that is full: the
section's slice, or one epic's own limit, which is reported apart from the
slices. A ticket over both limits counts under both. A runner taking a claim,
or the limit gaining room, closes it on the next sweep, and a claim taken and
released again between two sweeps restarts the clock.

The sentence reads *"3 runners idle for 15 minutes while the WIP section's
stories, bugs, and work tickets slice is full (6 of 6)"*, or names the epic:
*"... while AER-12's own limit is full (2 of 2)"*. The evidence gives:

- the limit and its load;
- how many tickets it folds, and the first five keys;
- each idle runner, and when it last held a claim, or that it has none on record;
- each ticket counted against the limit that no runner can move, with the
  dispatcher's own sentence for it - stalled and waiting to resume, an unmet
  dependency, a question that lets the work build - or, for a ticket that is clear, that no
  live runner's queue offers it and why. At most twenty are listed, then a
  count of the rest;
- how many counted tickets a runner could move, and how many are being worked.

A ticket whose priority is paused never appears: a paused ticket frees its
slot, so it is not counted against the limit at all. Nor does exempt work - human
work, a ticket held for a person, one with a question that holds it, or one no live
runner could take - since it frees its slot the same way.

### `claim-repeating`

Watches for one runner claiming one ticket again and again while the ticket
does not move. The board already counts the releases it can read as a runner
letting go, but it skips several ways a release can end - the agent never
started, the loop died, the ticket could not be served - so a runner can take
the same ticket many times and nothing else says so. This check counts the
claims instead, whatever outcome each release carried.

A **streak** is one runner's claims on one ticket, newest first, back to the
first thing that shows the ticket moved: a column change, a new commit seen on
its pull request or its build, or a claim by another runner. A finding opens
when a streak holds at least `Hatch__GooseRepeatClaims` claims and its newest
claim is under two hours old. It closes when the streak breaks, or when two
hours pass with no further claim. A ticket in a done or deferred column, and
one filed from a finding, is left alone.

The sentence names the runner, the ticket and the count, for example *"here:/one
has claimed AER-12 7 times and it has not moved"*. The evidence names the
runner, the number of claims, the first and the newest, how many releases
carried each outcome, the ticket's column, and whether it carries a stall mark
or a hold. Its first-claim time is when the finding says the condition began.

A new commit shows only once a pull request or a build verdict exists for it. A
push made before either leaves no mark on the ticket, so the check cannot see
it, and a runner that pushes every time without opening a pull request can
still read as a streak.

The check only says what it saw. It does not pause the runner, stall-mark the
ticket or change what is counted against it. The board acts on the same count
at a higher threshold: when one key at one checkout has claimed a ticket
`Hatch__RunnerPauseClaims` times (twenty) in the last hour without it moving,
it refuses the next claim and pauses the session - see [when the board pauses
a session](the-runner#when-the-board-pauses-a-session). The finding opens at
five and is unchanged. If you see one, see [a runner
keeps claiming one ticket](troubleshooting#a-runner-keeps-claiming-one-ticket).

### `questions-waiting`

Watches the questions still owed a person - the same ones the Ballot and the
attention panel list, so a question on a done issue is never counted - and
opens one finding when at least one was asked `Hatch__GooseQuestionHours` ago
or longer. It is about the board and names no project, so there is at most one
such finding open, and only a caller who may see everything reads it. A
question on an issue filed from a finding is left out. So is one on a
[parked](questions-and-decisions#parked-tickets) ticket, which is neither counted
nor named, so a finding that held only parked questions closes. Time a ticket
was parked is left out of how long its question has waited.

The sentence gives the count and the bound, for example *"3 questions have
waited more than 24 hours"*, and no duration. The evidence lists every question
past the bound, oldest first: the issue's key and title, who asked, when, and
the first line of the question. As questions are answered and others pass the
bound, it stays one finding with fresh evidence; it closes when none is past
the bound. It judges by age alone: it suggests no answer and answers nothing.
The condition begins at the first sweep that sees a question past the bound,
so its start can trail the question by up to one sweep interval.

### `standing-still`

Watches for a ticket that has stood in one column for hours with nothing set to
move it, whatever the cause. The other checks each watch one named cause. This
one is a clock on standing still itself, so a cause nobody has named yet is not
missed.

It watches leaf tickets in the columns from the implementation column up to,
but not including, the first terminal one. The merge column is left out,
because `train-ready` watches it, and so is a deferred column. A leaf is a
ticket with no child that is still work. A task waiting on its story's shared
pull request is not watched, since it moves when the story does; the story is
watched once every task under it is done or waiting on it.

A watched ticket is left alone while any of these is true:

- a runner holds a live claim on it;
- the queue says it waits on a person: a pause, a hold, a stall held for a
  person, a question waiting, human work, a ticket assigned to a person, or a
  next column only a person moves work into;
- it is in review, clean, and waits for an owner or approver to approve it;
- it was filed as the bug for a finding.

The clock starts on the first sweep that sees the ticket with none of those
true, and it runs `Hatch__GooseStandingHours`. It starts again when the ticket
changes column, when a runner claims it - even a claim taken and released
between two sweeps - and after any of the lines above has been true. It does not
read when the ticket entered its column, because the trail does not say when a
pause or a question ended: a ticket whose question was answered a minute ago
would open a finding at once.

The sentence names the ticket and its column, for example *"AER-12 has stood in
In Review with nothing set to move it"*. The evidence gives the column and when
the ticket entered it, the queue's sentence for the ticket or that it is clear,
the last claim with who held it and when it was released (or that there was
none), and the pull request recorded (or that none is). It closes when the
ticket changes column, when a runner claims it, or when it stops being watched.

The check only says what it saw. It moves nothing, claims nothing and files
nothing.

### `hop-waiting`

Watches for a pre-approved ticket that is ready for the board to move and that
nothing has moved. Some moves need no runner and no session: the board carries
the ticket on itself, such as approving a pre-approved ticket in review whose
build passed and whose branch merges cleanly, or closing a story whose last
task is done. Because they take no claim, the checks about ready work do not
see them, and `train-ready` only sees the merge column. This check is the one
that does.

A ticket counts when its next move is one of those two and the queue calls it
clear: no runner holds it, nothing waits on a person, and it is not waiting for
an owner or approver. A ticket filed as the bug for a finding is left out.

Each ticket has its own clock, which starts at whichever came last: it moved
into review, it was pre-approved, its merge check or build check changed, or
its pull request changed state. A story that is about to close also restarts
when its last task moves. A runner that only reports the same result again does
not restart the clock. The ticket counts once it has been clear for
`Hatch__GooseHopWaitingMinutes`.

The finding is one per project, so it reads, for example, *"AER has 2 tickets
ready for the board to move and nothing has moved them"*. The evidence names
each ticket, whether it is waiting on an approve or a close, and how long it has
been clear, up to ten and then a count. After that it says what each live
runner is doing: the ticket and column it holds, or that it is idle, or that no
runner is live. A person reading it can tell a busy fleet from an absent one.

The finding closes on the first sweep after every such ticket has moved. The
check only says what it saw. It moves nothing, claims nothing and files nothing.

### `stuck`

Watches every ticket the board cannot move on its own: one waiting on a
person, or one nothing will carry forward at all. It is HA-3549's own
summary, read from three places at once - the board's own stuck mark, a ready
step no live runner can take, and a ring or a chain behind a dead end that no
pass will ever clear - so a person sees the whole list in one place rather
than piecing it together from several.

A paused project or a paused ticket is left out: a person set it aside on
purpose, and that is not a failure to move it. A merge-column ticket waiting
on a driver is left out too while no runner is live at all, since with
nobody watching the board, nobody failed to drive it. A ticket in the board's
first column is left out as well, since it is still being written; it is
counted from the sweep after it moves on.

Each ticket has its own clock, which starts the first sweep it is seen on and
keeps running for as long as any of the three keeps naming it - a ticket
stuck for one reason and then another never restarts. It counts once it has
stood `Hatch__GooseStuckMinutes` (default 60).

This check opens no finding and files no bug: a ticket is stuck for as many
reasons as there are checks above it, and the run's own `Concluded` line is
the list, not a room message per ticket (each ticket is told once, below). It reads *"3 stuck: AER-12 (1h12m),
AER-9 (1h3m); 2 more under the bound"* for what it saw, and the comma-joined
keys whose clock has stood the bound, or *"none"*, for what it concluded -
never a time, so two sweeps with the same stuck set fold into one run. `0`
turns the check off and clears every row it holds.

**Who is told.** Each ticket past the bound is told once (`StuckOwnerMessages`,
HA-3550 and HA-3551), in one of two places. That one message is then edited by
this check's own sweep as the ticket's reasons change and when nothing about it
waits any more (HA-3968). A project's only owner hears of it in
one direct message. The owner is the one person with the role `owner` on the project
who is still in Hatch, with a confirmed Slack link in a workspace the project is
bound to - the oldest, by `ConfirmedAt` then `Id`, where there are two; an approver
does not count, and a link with its **Stuck tickets** switch off (`StuckTickets`
on `ChatLinks`, on by default) is not one. Every other ticket - two owners, no
owner, an owner with no usable link - is posted in the project's blockers channel, a room in a bound
workspace named for the project's key or name and `-blockers`, with the owners
named and those linked in that workspace tagged. The room's switches do not matter,
but a room on chosen projects needs this one chosen. Hatch makes no room: with none,
nothing is queued and nothing is remembered, so the ticket is told once a room is
added if it is still stuck. `ChatSubjects` remembers the ticket by its id
(`ticket:{id}`, or `stuck:{id}` for one told before its message was kept current
and never edited), as `direct` or `blocker`, only when a message is queued, so a ticket
is never told twice, in either place: not when it sticks again, not for a second
reason, not for a new owner. The run adds *"; 1 told, 2 with nowhere to go"* to
`Looked` when either is more than none; *nowhere to go* means neither a person nor a
room. A ticket whose message cannot be made is logged, left unremembered and tried
again on the next sweep. What the message says, and how to set the channel up, is
under [Hatch in Slack](hatch-in-slack#a-stuck-ticket).

### `chat-sends-failing`

Watches the chat workspaces and rooms that messages are failing to reach (see
[Hatch in Slack](hatch-in-slack#when-slack-is-down)). The sender keeps when a
run of failures began on the workspace, for an account or network failure, and
on the room, for one channel failing while the rest work. The check opens one
finding per workspace and per room whose run has lasted
`Hatch__GooseChatSendMinutes` (default 60). Sixty because the sender's wait
tops out at ten minutes, so an hour is six full retries and not a blip.

The sentence names the workspace, or the room and its workspace, when it began
failing, and what Slack said. The evidence gives the workspace or room
and how many messages wait. It names no project, so only a caller who may see
everything reads it. It closes by itself when a send to that room or workspace
works, or when the room or workspace is removed. `0` turns the check off and
closes what is open. A bug filed from it is titled *Messages to a chat room are
not getting through*.

### `chat-listen-failing`

Watches the chat workspaces whose connection is failing to open (see
[Hatch in Slack](hatch-in-slack#not-listening)). The listener keeps when a run
of refused connections began on the workspace. The check opens one finding per
workspace whose run has lasted `Hatch__GooseChatListenMinutes` (default 60).
Sixty because the listener's own wait tops out at ten minutes, so an hour is
six full retries and not a blip. A workspace with no app-level token never
gets one: not having set one up is not a failure.

The sentence names the workspace, since when it has not been able to listen,
and what Slack last said. The evidence gives the workspace. It names no
project, so only a caller who may see everything reads it - and unlike
`chat-sends-failing`, it keeps no room out, so the workspace's own room hears
it too, since sending still works when listening does not. It closes by
itself when the connection opens, or when the workspace or its app-level token
is removed. `0` turns the check off and closes what is open. A bug filed from
it is titled *Hatch is not listening to a chat workspace*.

### How a finding reaches the panel

A finding can also be posted to a Slack room, and edited there when it ends. See
[Goose findings in Hatch in Slack](hatch-in-slack#goose-findings).

An open finding is listed first under **Findings** in the Human group of the
[attention panel](watching-the-loop#what-is-waiting-on-you), longest-standing
first. Each row is the sentence and how long the condition has been true. It
links to the issue the finding is about when its subject is an issue in the
finding's own project - for `train-ready` and `train-no-driver`, the head, and for `standing-still`,
the ticket - and to the project's board otherwise. The bug filed from it, if any, is a link of its own, and so is **Goose**,
which opens [the page](#the-page) where the finding is read in full. Every open
finding is counted by the bar's control, which lights for it.

### When the goose stops

The panel also tells you when the goose itself has stopped, since a goose that
is not sweeping opens and closes nothing, and the list under it can go stale.
The goose has stopped when the newest run's last sweep is older than three
intervals, or, if no run is stored, when the server has been up for three
intervals. The page reading it judges this by its own clock; a sweep never
writes it, so a sweep that is wedged cannot say it is fine. The first row under
**Findings** then reads *The goose has stopped. It last ran 12 minutes ago.*, or
*It has not run since the server started.*, and counts as one thing waiting. The
row links to [the page](#the-page). It is shown to everyone, whatever their scope, because a person who cannot see a
run can still be hurt by there being none.

## Reading it from outside

The page reads three routes. `GET /api/goose/runs` lists runs, newest first,
without the per-check detail but with how many checks each holds
(`checks`) and how many of them failed (`checksFailed`), and takes a `limit`. `GET /api/goose/runs/{id}` answers one run with its
entries. `GET /api/goose/findings` lists findings, open ones first
(longest-standing first), then closed ones (newest first); `?open=true`
narrows it to the open ones. An API key may call all three; filing a bug from a finding is a person's press, and a key is refused it. A run holds what
was seen in every project, so a caller who may see only some projects gets an
empty list and reads every run as not found; a finding instead follows the
same scoping as the rest of the board - one naming a project is left out for a
caller who cannot see it, and one naming none is only in an unbounded caller's
list. See the [API reference](api-reference). `GET /api/attention` carries the open
findings and the goose's own state as well, so the panel needs no second
request.
