---
title: Watching the loop
section: Running agents
order: 50
summary: Where to see the loop working, what it landed, and what it is waiting on you for.
---

The loop runs unwatched - nobody has to sit and read a terminal while it
works. This page is where to see it working, what it did, and what it is
waiting on you for.

## Runners

**Agents → Runners** is a list of runners on the left and the selected runner's
detail on the right. On a phone they are two pages: the list, and the detail
behind a **Runners** link back to it. A runner is a key with its sessions
beneath it: the key is what gets created and revoked, and each checkout using it
is a session. `hatch runners` is the same read at a terminal, one line per
runner with its sessions indented beneath.

To make a runner, see [Create runner](people-roles-and-keys#runners-and-their-keys).

### The list

One row per runner, headed **Runners**. A page shows every runner, because a
person is looking; a key reading the same list gets its owner's runners, an
admin's key gets every one, and a key with no owner gets only the runners that
belong to nobody.

Each row opens that runner's detail, and has three lines:

- The glyph, the runner's name, and on the right an `x2` badge (or `x3`, and so
  on) when more than one session is live, a `preferred` badge when the runner
  carries the preferred mark, a `revoked` badge when it is, and one `failing`
  badge when it cannot do something now - never two, whatever the number of
  things. What failed is on its page.
- What it is doing: `Working HA-12 - <its last line>` (with `+1 more` when
  several sessions work), `Idle - <its last line>` (`Idle - seen 4 minutes ago` when
  it has sent none), `Paused`, `Stopping`,
  `Over 200k tokens/hour until 3:40am`, `Out of usage until …`, `Agent not
  starting until … - <what it said>`, `Agent needs signing in - <what it
  said>`, `Taken over by Ada since 12:58pm` (`Being given back - taken over by
  Ada since 12:58pm` while its loop puts its tree right), `Gone - last seen …`,
  or `Not started`. The full line is its tooltip.
- Its owner, or `no owner`, then the machine it runs on - or `{n} machines` when
  its live sessions are on several. A runner with a column rule closes the same
  line with it too, as `only Breakdown, In Review` or `skips In Progress,
  Testing`.

**The glyph** is the runner's most urgent state among its live sessions, ranked
gone, agent down, out of usage, throttled, taken over, paused or stopping,
working, idle, none. Its shape carries the state, so colour is never the only signal:

| State | Shape |
| --- | --- |
| Gone | ring with a diagonal slash, red |
| Agent down | ring with an exclamation mark, red |
| Out of usage | solid disc with a bar cut out, red |
| Throttled | half-filled disc, amber |
| Taken over | ring with a filled centre, amber |
| Paused, stopping | two vertical bars, blue |
| Working | solid disc, green |
| Idle | hollow ring, grey |
| Not started | dashed ring, grey |

An out-of-usage stretch keeps the reset and the window the loop reported, and
the record shows them: hover an out-of-usage cell in the board health strip's
runner lanes and it reads `out of usage until 14:00`, in your own clock. A
stretch recorded without a reset reads `out of usage`.

Throttled is amber, not red, because it heals itself when the hour turns and
nobody has to act. **Not started** is a runner that has never had a session, and
it is never drawn as **Gone**: a runner that has not started has not gone
missing. **Gone** is a runner that has had sessions and has none live now.

**Taken over** is a runner a conversation holds: its loop takes no ticket until it
is given back, so it counts as not available, as the API already counts it. It
outranks paused, working, idle and not started, and every state above it in the
ranking still wins - a runner that is gone, out of usage or throttled shows that
instead. Its page opens with an amber band saying who holds it and since when, with
a link to the conversation where you are that conversation's person. **Give back** is
on the band for the runner's owner and for an admin, never for anyone else, and
pressing it also stops the conversation's open turn. While the loop is putting its
tree right the row reads `Being given back` and the band says so, with no button.

A quiet loop is gone, and a gone runner holds no work back: the board judges it by its own beats - its heartbeat and its sessions - and never by its key still calling the board. A key that has never beat and never had a session has no last-heard time at all; where a runner's last-heard time is drawn, such as the runner strip in the queue, it says `never heard from`.

**From a terminal,** `hatch runners` says who is live and who is driving. A
runner's row closes with `drives HA AER` where it is the elected driver for
those projects, and with nothing where it drives none. A runner whose loop has
stopped beating while its key still calls the board is listed too, as `loop not
beating`, with `loop last beat 3h ago, key last called 2m ago` beside it: the
key is working and the loop is not, which is a loop to restart. A key that has
not called for the runner's silence limit is left out, as is a revoked one. The
Runners page and the board draw the list without those quiet loops. `hatch
runners --json` is the same read.

A session is live when it has not ended and has been heard from within the
runner's silence limit. Silence beats everything else: a runner that has stopped
answering reads `Gone` whatever it was last asked to do. Silence is ninety
seconds by default, which `Hatch:RunnerGoneAfterSeconds` changes; a value of
zero or less is not believed, and ninety stands. `Agent not starting until …`,
`Agent needs signing in` and `Paused by the board until …` rank below `Gone`
and above `Out of usage`: the agent itself, not the account, is the problem,
and a runner stuck here is left out of the board's peer set and is never
elected driver until the check passes. The last is not the agent's report: the
board stood the session down after it dropped three tickets in a row without
spending a token, and the line after the dash is the board's own. It reads the
same on the session's line and on the runner's row, in your own time zone, and
ends by itself when the time passes; the row then reads as it would without it.
The go-to-work control's reason line uses the same words.
`Over 200k tokens/hour until 3:40am` ranks below `Gone`, `Agent down` and `Out
of usage` and above `Paused`. It means the loop is waiting out its hourly token
cap and resumes by itself when the time passes. A runner that holds no hourly
cap reads `Over its hourly token cap until …`.

Runners with a live session come first, then the rest, each group by the most
recent time it was heard from and then by name. Revoked runners sit last, in a
collapsed **Revoked (n)** that opens by itself when you are looking at one of
them. There is no such group when none is revoked.

Below the list sits a **Local models** card: the board-wide table of Ollama
models, one row each with the Ollama id, its context length in tokens and its
memory footprint in gigabytes, in the order they were added. Add a row with the
three fields under the table, or remove one with its **Delete**. Footprint is
typed in gigabytes and kept in bytes. An id the server refuses - not an Ollama
id, or already in the table - is answered in the server's own sentence beside
the form, and nothing is added. The table says what a runner can be asked to
hold; it pulls nothing by itself.

### The detail

Five cards, in this order. Above them, a card with a **Failing** list and an
**Earlier** list is drawn when there is anything to put in either. **Failing**
has one line for each thing the runner cannot do now, `Cannot reach its forge
since 7:40pm - gh said: token expired`, or, for a failed install, `Cannot
install dotnet since 7:40pm - dotnet said: <the tool's last line>`; **Earlier**
has one for each that ended, `Cannot sign its commits - began 7:40pm, ended
8:10pm`. A list with no rows draws
no heading. A line whose failure cost a ticket its increment ends with those
tickets, each a link: `- cost HA-12, HA-15`.

**Identity and key.** Its name, the key's prefix, when it was created, when it
was last used, and when it was rotated or revoked, where either has happened. The
owner is an admin's to change, from a list of people and *nobody*; everyone else
reads it as text. **Rotate key** and **Revoke** are an admin's too, and neither
appears on a revoked runner. A **Behind** badge beside the name means a live
session's own build has fallen behind the board's. A downloaded runner follows
its board by itself within a pass, so one that stays **Behind** is one that could
not update (its heartbeat names the build, and the loop says why in its log) or
one run with `--no-restart` or `--once`; restart it against a newer deploy, and a **Rebuild** badge means one has fallen behind its own checkout's
source (run `make build-hatch` in that checkout, or start its supervised loop again, which builds first). A
**Launcher behind** badge means the downloaded launcher that started the loop is
older than the one this board's build knows: start the loop again from a fresh
download (from the Runner page), and the badge goes with the old process. Where
the launcher replaces itself, which a later release brings to macOS and Linux,
starting the loop again is enough. The three never mean the same thing, and any
of them, all or none can be true of one runner; a session started outside a
checkout holding Hatch's source never shows **Rebuild**, and a loop with no
launcher, such as one under `scripts/hatch.sh`, never shows **Launcher behind**.
A failed save in this card says so inside it.

**What it may work.** **Tags** (one per line; empty is any runner), **Under**
(an epic to stay inside, like `AER-930`; empty is the whole board, and a link
beside it opens the ticket) and **Refuses models** (one per line, like `fable`
or `claude-opus-5`; empty refuses none), saved together with **Save settings**,
or undone with **Revert**. The loop adopts a changed tag list on its very next
heartbeat, saying so once - `hatch: the board set --tag ...`, or `--tag off`
for none. A refused model binds sooner: on the board's very next dispatch read,
not the next heartbeat. An entry that is neither an alias nor a pinned id of
an agent this runner can run is refused in the card, before anything is sent.
Tags are set only here, or by a `PATCH` on the runner; the CLI never sends
them. The refused models are the exception: the CLI has its own door to the
same route, in the [CLI reference](cli-reference). A runner that refuses
models says so on its row in the list, as `refuses fable`, and a caller who
cannot edit reads `Refuses:` beside `Tags:` and `Under:`.

Under **Refuses models**, a **Columns** section says which columns the runner
works: **Every column**, **Every column except** or **Only these**. The last
two draw a checkbox list of the board's columns - never a shipped or shelved
one - in board order, each a pill in the column's own colour. A lit pill is a
column the runner works and a dim one is a column it does not, whatever the
choice: under *except* a ticked column is dim, and under *only* a ticked column
is lit. **All** and **None** tick or clear every row, and the **only** beside a
row ticks that row alone. Under *Only these*, nothing ticked works nothing;
under *Every column except*, nothing ticked works everything. **Save settings**
sends the rule only when it changed, and it binds on the board's very next
dispatch read, like a refused model ([Refused columns](the-runner#refused-columns)).
A caller who cannot edit reads one line beside `Refuses:`: `Columns: every
column`, `Columns: every column except In Progress, Testing` or `Columns: only
Breakdown, In Review`.

Below the columns, a **Preferred** checkbox marks the runner as one that takes
work before runners without the mark. Its hint reads: *Takes work before runners
without this. With less work than runners, the others sit idle.* It saves with
**Save settings** and goes back with **Revert**, like the rest of the card, and
the request carries it only when it changed. A caller who cannot edit reads
`Preferred: yes` or `Preferred: no` after `Columns:`, with no control. The mark
is only a person's to set: the runner's owner or an admin, and a runner with no
key refuses it.

The web's work queue draws the same `preferred` badge beside a marked runner's
name in its list of runners, and on no other. The badge sits on that list, not on
the **Reading as** choice, which takes plain names.

Beneath them, **Declared by its sessions** is read-only: **Projects** is every
project any live session was started with (every project when none), and whether
each session **refuses dangerous work**, one line per session. Both are the
running process's own report, carried on every heartbeat and overwritten each
time, like its remotes; only a new process started with `--project` or a
different `HATCH_DANGEROUS` changes them. Projects narrows which tickets a
session picks up and nothing else: the merge train is unaffected, and an approved
pull request in any project still merges on its own clock. **Refuse dangerous
work** stops the board handing that session an issue flagged dangerous (see
[`hatch dangerous`](cli-reference#dangerous) for the flag).

**Bounds.** Five ceilings - **Max runs**, **Max spend**, **Max tokens this run**,
**Max tokens per hour** and **Until** (an hour, not just a day) - with **Save
bounds** and **Revert**. A session's own flags narrow these and never raise them.
When the runner is held under an epic, the card opens with `Also held under
HA-12`, linked. A line above the fields sums what the live sessions have used:
runs, spend, tokens this run and tokens this hour. [One increment and the
loop](one-increment-and-the-loop#bounds-timeouts-and-stopping) covers what each
bound actually does.

The two token boxes take a token count, like `500k` or `2M`, and show it back as
`500,000` when you leave the box. Empty clears the cap. A value that is not a
token count blocks **Save bounds**. When the board refuses a value, the refusal
appears under the field it names; any other refusal appears above the buttons.

**The two defaults a runner inherits when it holds no cap of its own** are set
on Settings, by an admin only - with the wall off, anyone at the keyboard. A
runner with none of its own runs under them, which is the `(default)` beside the
label of a token box. A box reading the site default shows empty, not the number
it inherits - saving with no edit leaves it inheriting, rather than locking that
figure in as the runner's own. Its hint names the figure it is inheriting instead
of the usual token-count wording, so the empty box is never mistaken for an unset
cap.

Each fresh start of a loop - one started by hand, or the supervisor's first
start - writes the bounds it was started with onto its runner on its first
heartbeat, overwriting an edit made here and clearing any bound the runner held
for a flag the loop was not given. A supervisor restart does not: it keeps what
the runner holds, so an edit made here survives it. A runner made by `hatch work`
or `go-to-work --once` never takes bounds from that heartbeat.

**Live sessions.** One block per live session, oldest first, so a block never
moves as it beats: its checkout, its state and how long ago it was heard from, and, when its
usage probe is off, `probe off: ` and the reason beside the state;
the ticket it holds, as a link, and the last line it printed (or `nothing yet`;
an idle session with no ticket shows its last line in that place);
its controls; its runs, spend and token budget; and its own bounds, narrowed by
its flags. A `go-to-work` loop that stops at one of its own bounds ends on
`Stopped: <why>`, for example `Stopped: --max-runs 3 reached`. The token budget
reads `used / cap tokens` for the night and `used / cap per hour` for the last
hour, each with a bar: green under 80% of the cap, amber from 80%, red at the
cap. A window with no cap reads `… tokens, no cap`, with no bar, and a cap taken
from the site default carries `(default)`.

A loop session's controls are **Pause** (or **Resume** on a paused one), **Stop
after this one**, and an order: a box for a ticket key with **Work this ticket**,
and **Run one pass**. An order not yet read is drawn as `ordered to work <KEY> by
<name>, <how long ago>`, with **Withdraw**, until the loop reads it; a loop holds
one at a time, so the order box is replaced by that line while it stands. The loop
takes an order at its next heartbeat, paused or running, then returns to what its
state says. A `once` session has no controls and says `one increment`.

A session the board paused for dropping three tickets in a row without
spending a token (`Paused by the board until …` - see [the
runner](the-runner#when-the-board-pauses-a-session)) draws one more control,
**Lift pause**, and no other session does. Pressing it ends the pause at
once rather than waiting out the hour: the row redraws without it on the next
read, the session's next heartbeat answers as normal, and its next claim is
taken. Three more releases that spend nothing pause it again. It never
appears on a session paused by its own agent (`not-starting` or
`signed-out`) - that is the runner's own to clear, by signing back in or
fixing whatever would not start. See
[troubleshooting](troubleshooting#a-session-keeps-getting-paused-by-the-board)
for what to check before lifting it.

**Pause all** and **Stop all** sit in the card's heading when at least one loop
session is live. **Pause all** acts at once. **Stop all** asks first - `Stop 3
sessions after their current increment?` - and each session finishes its current
increment, then stops; none is cut off partway.

A press only records what the board wants: the runner reads it between
increments, at its next heartbeat, never in the middle of one. Nothing on the
server starts or stops a process, which is why the same buttons work for a runner
in a container or on a laptop behind a router: the loop does the reading, and the
loop is what exits.

When live sessions span more than one machine, a note at the top says so: a key
is meant to be one machine, and tags and bounds are per runner. With none live,
the card says how to start one.

Each block ends in a closed **Machine** panel, showing what the session's last
heartbeat said about itself. It carries nine machine fields - `os`, `arch`,
`agentVersion`, `container`, `username`, `processStartedAt`, and the accelerator's
`acceleratorBackend`, `acceleratorMemoryBytes` and `acceleratorDeviceCount` - plus
`ip`, ten in all. The nine come from the CLI itself and are missing for a session
run by a CLI old enough to predate them, and the panel leaves a missing field
out. The accelerator reads as one line, `Accelerator cuda 24GB x2`: the backend,
the memory in gigabytes where reported, and `x` and the count only above one
device. A session that reports `none`, or nothing, draws no such line; so does
one whose runner talks to an Ollama server on another machine, which reports no
profile at all. Under it, a session that reports accelerator memory draws one
more line naming what its runner is asked to hold, `Holds fake:1b, fake:7b
(fake:1b pulled)`. `hold` is the rows of the local-models table that fit the
machine's memory and that the runner does not refuse, for an Ollama runner
only; an id is marked *pulled* where the runner's own heartbeat already lists
it among its models. An empty `hold` draws no line. `ip` is never one of the nine - it is the server's own
reading of the connection, taken after the forwarded header from the proxy in front of it is applied, so it is
set on every session regardless of CLI version, including one that sends none of
the other nine. The panel also names the session's host, its agent, its build (a
short sha and how long ago, or `dev build` for one that hasn't been stamped), the
repositories it serves and what it drives. Nothing else is collected: no
environment variable, no process id, no MAC address.

**Reading the two names on a train.** **Drives** is the board's election: the
projects this runner is the one to drive. Under it, **Last acted on** lists the
trains this runner was the last to act on, with what it did, on which ticket and
how long ago: `AER, having merged AER-7 3 minutes ago`. The two are kept side
by side and one never replaces the other. Where the runner is elected itself, the
line says only what it did. Where another runner is elected, the line adds one
clause naming it, `, though Jeff is elected to drive it`; where nobody is elected,
it says `, though no runner is elected to drive it`. A short difference is
normal, since a loop may act on a list up to one bound old. A runner that has
acted on no train draws no **Last acted on** line. The board's own record of the
act is `actedOn` on the runner, read from the project's stored act; this page
works nothing out for itself.

**Recent sessions.** The runner's last twenty sessions,
newest first: where, kind, when it started and ended, runs, spend and tokens. It
has no controls, and the card is left out when there are none. The
**Leaderboard** stays the place for spend over time and by session.

A runner's name is recorded for a (profile, checkout) pair, so one checkout run
under two profiles speaks to two boards under two names, and each board's page
shows it under the name recorded for that pair. See [the runner's
name](the-runner#the-runners-name).

### Who can do what

- **An admin** creates runners, changes their owner, rotates and revokes keys,
  and can do everything an owner can.
- **An owner** edits the runner's settings and bounds, controls its sessions, and
  uses **Pause all** and **Stop all**. The owner reads the key's facts as text.
- **Anyone else** sees everything read-only, and a line at the top of **Live
  sessions** reading `{owner}'s to control`.
- **With the wall off** the page draws the owner's view for whoever is at the
  keyboard, with no **Create runner**, **Rotate key** or **Revoke**: a runner
  makes itself when `hatch config` runs in its checkout.
- **A revoked runner** has no actions for anybody, and its settings read as text.

A key may read the runners and heartbeat as one, but never set a bound or a
control, since an agent that could raise its own **Max spend** could raise its own
budget.

### On the board

What keeps a runner's row live during an increment is its claim heartbeat, sent
every 30 seconds by default - a third of the time the board waits before it reads
a row as gone, so one missed beat is survived. A beat that lands after a read of
the runner list had already marked the session ended puts it back, so a working
runner never reads as gone for the rest of its increment. An issue page left open
on a claimed issue keeps itself current: it re-reads the issue every 15 seconds,
so it does not say *not heard from lately* while the claim is being renewed.

A runner holding a ticket shows on that ticket too. On the board, its card
carries a small robot head - blue while the runner is live, amber once it has gone
quiet on a lease it still holds. Live is judged per session: the key's own
heartbeat counts, and so does any one of its sessions still inside the gone
horizon, so a key running several checkouts at once draws the head lit while any
one of them is still being heard from, even if the others have gone quiet. The
issue page names the claim as `<runner> at <where>` - who holds it, and from which
checkout - since when, and the last line that checkout printed. Clearing a claim
by hand makes the ticket claimable again at once; the runner notices and stops at
its next heartbeat, within a minute by default, so until then its session may
still push or move the ticket. Clicking the robot head itself, rather than the
rest of the card, opens that runner's own page at `/runners/<name>` instead of
the issue.

The board's own **Go to Work** / **Pause** button sets the same state Pause and
Resume do here.

### How a loop ends its session

A `go-to-work` loop ends its own session when it exits, whichever way it
exits - a bound, `--stop-file`, a stop from the board, Ctrl-C - so a loop
started straight afterwards in the same checkout starts at once. The one
exception is the hand-over to a restarted build, which keeps the session for
its successor. A loop that crashed never ended its session, and it stays live
until it has been quiet for the silence limit. A fresh start that finds it says
so once - how long it will wait at most - and starts as soon as the session
goes. If that session beats again while the new loop waits, it is a real second
loop in the checkout, and the new one is refused with the usual "is already the
runner" sentence and exits 1.

## Leaderboard

**Agents → Leaderboard** is every session's work-log row, board-wide unless
scoped. Pick a range - **Last 24 hours**, **Today**, **Last 7 days**, **Last
14 days** (the default), **Last 30 days**, or a pasted window - and narrow it
to one issue and everything beneath it. Typing a key, a number or title
words asks the server for a match too, after a short pause, so the filter
also finds an issue closed long before the board's own done horizon. Below
the controls sit a spend-over-time graph, a **Top billing** list of the
costliest sessions in the window, and a table of every session in it,
sortable by tokens, requests, peak context, notional USD or when it ran. The
table's last column is **Outcome**: the word a release gave, or a dash for a
row from before the field existed - hovering a dropped row's cell names the
reason, in words (a quiet limit, a run-time limit, an error, or plainly that
the increment moved nothing). Nothing on this page writes - there is no
control that could, and the server refuses a browser outright. Under a
scoped tab the graph, the list and the table all cover only sessions run
against issues of the projects in scope, and the issue filter - including
what it looks up - offers only those issues.
[What a session is told](what-a-session-is-told#the-work-log-block) says what
goes into one of these rows in the first place.

An **Outcome** control sits beside the range: **Any** (the default),
**Worked**, **Moved nothing** and **Not known**. It narrows the graph, Top
billing and the table alike, so the three never describe a different
population, and writes itself to the address bar as `outcome`, left out at
Any. At **Moved nothing**, a fourth section, **What moved nothing cost**,
draws between the graph and Top billing: one row per playbook and reason -
sessions, tokens and notional cost, heaviest first, reasons read the same way
the table's hover does. The scoped tab and the issue filter narrow this
section exactly as they narrow the rest, and its cost column sums to the same
total the graph and the table show for the window.

## Reports

**Reports** is a row of the **Track** menu in the nav bar, beside Plan and
History, and opens on a card per report. **Timeline** answers when each top-level epic (or work ticket with children) was in flight,
and how long its work sat in each column, drawn in the board's own column
colours; **Cumulative flow** shows how much work sat in each column over time,
and where it is piling up; **Changelog** lists what landed, bucketed by the
hour, day, week or month, at the level a stakeholder reads - epics, or the
stories under them; **Rework** shows how much work came back, per project,
beside the window before; **Decisions owed** shows how many questions and pull
requests waited on a person, and who answered them; **WIP** shows how full
each work-in-progress slice was, how much of it was exempt, the limit, and how
many runners sat idle; **Where the time went** shows how finished tickets'
time split between an agent working and each kind of waiting. Cumulative flow carries its own **Projects**
control (drawn only where there is more than one project) - a checkbox per
project rather than the Timeline's one at a time - so the scope can be
narrowed to any of the projects. **All** and **None** sit at the foot of the
list, **All** greyed out while every project is ticked and **None** while
nothing is; **None** draws "No project is chosen." in place of the chart.
Beside **Projects**, a
**Colour by** control (also drawn only where there is more than one project)
cuts the same stack by project instead of by column. Hovering a row of
**Projects** shows **Only**, which keeps that project alone (on a touch screen
it is always shown). Last comes a **Category** control, drawn with one project
too: **Any** to begin with, or **Feature**, **Bug** or **None**, which counts
only the tickets filed with that category. The choice is kept in the address bar
as `category=bug`, and **Any** writes nothing. Dragging across the ruler above the Cumulative flow frames
the window: a highlight follows the pointer, and releasing sets the window to
the two instants dragged, whichever way the drag went, and **Length** reads
**Custom** (or the matching preset). A drag too short to mean anything does
nothing, and **Escape**, or releasing off the chart, cancels. **Earlier**,
**Today**, **Later** and **Length** still work on the result. A ticket counts as in
flight while it stands in any
column after the first that is neither done nor deferred - the first column is
where work waits, a done column is where it ended, and a deferred one is a
siding, so a stretch in any of the three is a gap in the drawing.

The Timeline has three controls. The window - **Earlier**, **Today**, **Later**
and a **Length**, ninety days to begin with - moves what is charted. **Length**
offers 1 hour, 2 hours, 6 hours, 12 hours and 24 hours before 1 week and up; the
five short ones end at now, where a week and longer end at the next local
midnight, and **Today** brings a window under two days long to now rather than
to that midnight. **Project** (drawn only where there is more than one) and
**Creator** narrow it to one project or one person's work. And an epic's row
can be hidden: a **Hidden** list appears beside the controls naming each one,
with **Show** beside it and **Show all** beneath, and what is hidden is
remembered for this browser only, never for anybody else looking at the same
board.

The Changelog opens on the last two weeks, not ninety days, with the same
window controls - **Earlier**, **Today**, **Later** and a **Length**. **Projects**
(drawn only where there is more than one) is a checkbox per project, as in
Cumulative flow, with the same **All** and **None**; **None** draws the same
sentence, "No project is chosen.", in place of the list. **Bucket** - hour, day, week or month, day to begin
with - sets how finely the window is cut: each bucket is a section headed by its own
date, and a stretch with nothing in it between two buckets is a line, "Quiet
from" one date "to" another. **Level** picks what a bucket holds, and the page
opens on story: each epic that had stories close in the bucket is a heading,
marked **Completed** where the epic itself closed there, with its stories
beneath; at epic, each epic closed is a card. A work ticket counts as an epic where it has children, and as a story where it has none. **Loose** is off to begin with;
on, an **Also landed** list under each bucket adds the bugs and the stories
with no epic that closed, at either level, and the work tickets with no children and no parent, with an emergency-priority one
tinted. A window in which nothing landed says so. Every control writes itself
to the address bar, leaving out what is still its default, so the address can
be sent to somebody and opens on the same answer, and Back is not walked
through each change.

**Copy as Markdown**, beside the controls, puts the whole loaded answer on the
clipboard - a `##` heading per bucket; at epic level a bullet per epic, its key
a link, its title and how much sat beneath; at story level a bullet per epic,
`(completed)` where it closed there, with its stories nested beneath. With
**Loose** on, an `Also landed` heading, a `###` under its bucket, and a bullet
per entry, an emergency one marked **Emergency**. Each key links to the issue
on the Hatch the reader was on, and a quiet gap is left out. A window in which
nothing landed pastes the same words the page shows. The button is not drawn
where the browser has no clipboard access, and a copy the browser refuses is
said so on the button itself.

**Consumption** lists what each epic consumed in a window - tokens, notional
dollars and runner time, the epic's own and everything beneath it - one row to
an epic, and to each work ticket with children. It opens on the last three months, with the same window controls -
**Earlier**, **Today**, **Later** and a **Length**. **Projects** (drawn only
where there is more than one) is the same checkbox per project, with **All** and
**None**. **Type** picks what a row is, epic to begin with (work tickets with children are listed beside the epics), or ambition, reflection, brainstorm, screening, shaping, work, story,
task, bug, or **All**; **Status** keeps the issues now standing in one column,
**Any** to begin with; **Category**, after **Type**, counts only the sessions of
tickets with that category - **Feature**, **Bug** or **None**, **Any** to begin
with - and the line under the title then ends "Only work on bug fixes is
counted." (or the same for features, or for tickets with no category), since a
row's figures are then smaller than its ticket's own page shows. The choice is in
the address bar as `category=bug`, and the **Download CSV** link holds it too. The table is sorted by clicking a column head - **Tokens**,
**Notional USD**, **Runner time** or **Last session**, the most recent first to
begin with - and the head of the sort in use says so. A row whose sessions
reported no price draws a dash rather than `$0`, and one with some unpriced
sessions draws what was priced and how many were not. A line over the table
gives the totals for every issue that matched, and under it **Spend over time**
draws the same filter as one bar per bucket, oldest at the left - an hour or a
day, as the server chooses - with a bucket in which nothing ran drawn as a zero
you can still hover; a bucket's hover names how many of its sessions reported
no price beside its total. The **Tokens** and **Notional USD** buttons over the
graph pick what it measures, one at a time and never on a shared axis, and the
choice is in the address bar as `measure`, left out at tokens. The axis and the
span are labelled from what the server answered, so a window it widened onto
its grid reads as the wider window. The table holds at most a
hundred rows: where more matched it says "The first 100 of 240 issues. The totals
cover all 240." above the table, so the larger total does not read as a bug. A
window in which nothing was consumed says so, and says when the log does run,
and still draws the graph as a row of zero bars; a filter under which nothing
was ever logged says that instead and draws no graph. A **Download CSV** link
beside the totals line hands the whole filter out as a file, uncapped where
the table reads only the first page. Every control
writes itself to the address bar, leaving out what is still its default.

**Rework** shows how much work came back, with a row for each project and one
for the board. It opens on the last seven days, with the same window controls
as the other reports - **Earlier**, **Today**, **Later** and a **Length**.
**Projects** (drawn only where there is more than one) is the same checkbox per
project, kept in the address bar as `project`; with none chosen the page says so
and reads nothing. A line over the table names the two windows. Every figure
is read against the window before, which is as long as the one shown and ends
where it begins, and each cell stacks three lines: this window, "before" and the
change. The columns are tickets done, the sessions spent on them and sessions
per ticket, and the sessions that errored having spent nothing, with the three
issues behind most of them, each a link to the issue. Then, for a project that
merges through pull requests, the pull requests merged, the fix-up sessions on
them, what those cost, their builds and the times a merge check turned to
conflicting, each beside its rate per pull request. A project that lands on the
trunk has no pull requests, so those cells read "none - lands on the trunk". A
figure that cannot be worked out, such as a rate with nothing merged, reads
"none", never 0. A fix-up cost says how many sessions were unpriced, since
unpriced is not free. Only the rework figures take a colour: more of them reads
red with a ▲, fewer reads green with a ▼. How much was done - tickets done,
sessions on them, pull requests merged and the raw totals - shows its change
with the glyph and no colour, since more of it is not worse. The glyph and the
sign carry the change on their own, so the colour is never the only signal. The
table scrolls sideways where the screen is narrow.

**Decisions owed** shows what waited on a person: the questions open and the
pull requests in review that nobody had pre-approved. A ticket paused at the
time is left out of that step, and no wait counts the time it was paused,
whether the pause was its own, one above it or its project's. The questions
asked, answered and lapsed are counted either way. It opens on the last
seven days, with the same **Earlier**, **Today**, **Later** and **Length**
controls and the same **Projects** control as Rework, all kept in the address
bar; with no project chosen the page says so and reads nothing. The chart is
one stacked bar per step, drawn for the chosen projects together: questions
waiting solid at the foot and pull requests waiting hatched above, so colour is
never the only signal. A step is an hour up to forty-eight hours and a day
beyond, so the default week is seven bars. Hover a bar for the instant it was
read, both counts and how long the oldest had waited. With exactly one project
chosen, and only if it has a decisions limit, the limit is drawn as a dashed
line labelled with its number. With several projects chosen there is no line,
since a limit belongs to one project. **The limit is the project's setting
today, not a history**: a limit changed during the window draws at its current
value for the whole window, and a window from before the limit was set still
shows it.

Under the chart, a table has a row for each project and one for the board:
questions asked, answered and lapsed in the window, the questions settled and
overturned, the median and 90th percentile wait from asked to answered, and the
pull requests approved. A lapse is not an answer, so it is counted apart and its
wait is not in the median. **Settled** counts the questions the board let go
ahead in the window because they
[waited too long](questions-and-decisions.md#when-a-question-waits-too-long).
**Overturned** counts how many of those a person has since overturned. An
overturn made after the window ends still counts, so an old window's figure can
rise. A settled question whose level a person then changed no longer counts as
settled. A wait with no answer behind it reads "none", never 0.

A second table, **Why they were asked**, counts the questions asked in the
window by the reason each gave for needing a person, in the same rows. It has
five columns for the reasons - **A user sees it**, **Costs money**, **Privacy
or law**, **Hard to undo** and **Only a person** - and a sixth, **No reason
given**, for the questions that named none. The six add up to **Asked** in the
table above. A third table names who answered and who approved, each marked as
a person, a key, the board or unknown, with a count; it reads for the chosen
projects together. The tables scroll sideways where the screen is narrow.

**WIP** is house-wide: unlike the reports above, it carries no **Projects**
control at all, and it ignores a scoped tab's own narrowing too - it always
reads every project together. It opens on the last seven days, with the same
**Earlier**, **Today**, **Later** and **Length** controls as the other
reports, kept in the address bar. A block draws one slice: its load as a solid
area, what was exempt stacked above it and hatched, the limit as a dashed
line (labelled "N per runner × M runners" where it is a multiple), and beneath
it a strip of how many runners sat idle - all sharing one time axis, stepped
rather than smoothed, so a step holds its value flat until the next one.
Hovering a step, or moving keyboard focus to one with ←/→, shows the same
card: load, exempt, the limit and idle runners; a step at its limit says so.
A tap does what a hover does. Dragging across the ruler frames the window the
same way Cumulative flow's does. A window with no slice set up at all says so
in place of the chart.

A footnote under the chart says what is read today rather than at each
instant: the WIP columns, the limits and whether a runner could take an issue
all come from today's settings, declarations and omissions - not the
window's own. The no-runner and every-child-exempt reasons, a stall's
let-go, and a pause are not rebuilt either, so exempt work here can be fewer
than the board shows now.

**Where the time went** reads the tickets that finished in the window, from
the first time each entered a section column to the first time it reached a
terminal one - its span - and says what that time went to. Time the ticket was
parked - paused, by its own priority, one above it or its project's, outside a
deferred column - is left out of the span, even while a runner was still on it,
and a ticket parked for the whole span is not listed. A bar a project and
one for the board is cut into seven reasons, always in this order: an agent
working, waiting on a person, held by a dependency or a date, held by the WIP
limit, waiting on a build, waiting on the merge train, and waiting for a
runner. Each reason has its own colour and its own pattern, so a bar reads
without its colours, and a segment wide enough carries its value. Hovering a
segment, or moving keyboard focus to it, opens a card with the reason, the
hours in all, its share of the time and the median ticket's hours; a tap does
the same, and Escape closes it. **Show** switches the bars between the **Share
of hours** and the **Median ticket**; medians are each taken on their own, so
they do not add up to one ticket, and the page says so under the bars. **Type**
narrows to one kind of ticket, and **Category** (**Any**, **Feature**, **Bug** or
**None**) to the tickets filed with that category. A table under the legend lists the tickets
that took longest first, by their span less the time parked, with what each mostly waited on; pressing a ticket's
button draws its own bar under the board's. A project with no finished ticket
says "No tickets" in place of a bar, and a window with none says so in place
of the chart. It opens on the last seven days, with the same window controls
as the other reports, and every control - window, **Projects**, **Type**,
**Category**, **Show** and the chosen ticket - is kept in the address bar. The gaps in how
the reasons are judged are listed under `/reports/time-split` in the
[API reference](api-reference).

## History and the work log

These are two different things. **Track → History** is every event across
every project, newest first, a hundred to a page, each one naming when it
happened, the issue, what happened, who did it and what changed. Under a
scoped tab it lists only the events of the projects in scope, and paging walks
those rows.
[People, roles and keys](people-roles-and-keys) says who a key or a person
can be.

An issue's own **Work log** section is different: one row per session run
against that issue, its title and summary - or *A session that did not say
what it did*, when it left neither - then its tokens, its notional cost, how
long it took, how many turns, and a command to resume it.

A session the runner stopped before it could report still gets a row, by the
tokens the runner had already counted off its stream - its cost always a dash,
since the runner never prices a session itself. Only a session that spent no
tokens before it was stopped, or one that never reported a session id, has no
row at all.

Beside the model and effort, a row says what set each: the **playbook row**, a
person's **override**, the project's **trunk-bug setting**, a playbook's **local
model**, a **pick** (planning or coding, with who set it), or the **runner
flag** (`--model` or `--effort`). Where something other than the playbook row
set a different value, the row's own value is named too. Where one thing set
both, it is said once, as in `sonnet/medium (playbook row)`. Where not, each is
said on its own, as in `haiku (coding pick by Bo Perigee, row: sonnet) ·
medium (playbook row)`. A row posted by a runner too old to say reads **source
unknown**, which does not mean the playbook row.

A row also says which model the session ran on. A cloud session names the
model and nothing more. A session that ran on a local model says it ran
locally and shows that model's digest, short, with the whole digest on hover. A
session that fell back names the ordinary model it ran on and says it fell back
from a preferred local model, with no digest. A row written before this was
recorded shows none of these. The digest is there because a tag can be pushed
again, so two sessions on one tag may have run different weights; it is read
before the session starts, so it is never the weights of a later pull. The
leaderboard's session list has the same model column. Nothing here measures
trust: the log says what ran, and a person reads it.

A row also says how the session ended, when its release said so: `worked`,
`dropped` and the like. A `dropped` row that came with a reason names it too,
as `dropped - quiet`, `dropped - run-time` or `dropped - error`. A row written
before this, or one whose release named neither, shows nothing added.

## The battery

In the nav bar, with no page of its own: your own Claude usage, as your own
runners last reported it (a reading of a Claude account, so absent for a
runner under another agent) - not a reading of the board's work, and drawn only
once one of your runners has reported a reading. The fill is how much of the
current session window has been spent; the ring around it is how much of
that window is left before it resets, drawn as a dashed track while the reset
time is unknown. Its colour is one of three bands by percent used, green under
50%, yellow to 79% and red from 80%, coloured by whichever of your windows has
the highest percentage. Pressing it opens every window your account
reports, each with its own percent used and how old the reading is, and a
button to refresh it. Below those windows, every runner of yours draws its
own row, named, live or gone, with its own age and its own windows - one row
for one runner. A row also says where its reading came from, `from the session
stream` or `from a probe`, and, when the runner's usage probe is off, `probe
off: ` and the reason; a reading that has not said where from shows neither.
The page itself re-reads every thirty seconds while the tab is on screen.
A tab nobody is looking at asks nothing, and asks once when it is brought
forward, so it follows a runner within about a minute.
The first reading waits for the page you opened to draw from its own read, or for three seconds, whichever comes first; the bar below waits the same way.
Where the top bar is short of room the battery is a square of its colour with
the glyph and no percentage; pressing it still opens the same windows, and its name and tooltip
are unchanged.
[Flow, WIP and the battery](flow-wip-and-the-battery) covers what the board
does with this reading.

## What is waiting on you

The control at the right of the bar is board-wide, not per person. At rest it
reads **Clear**; the moment anything needs a person or the loop is stuck, it
lights and opens a panel in two groups. A
[parked](questions-and-decisions#parked-tickets) ticket is in none of its lists
or its number; rows about a project, a trunk or a goose finding are not about one
ticket and stay.

Where the top bar is short of room the control is the robot alone in a square,
with no word and no counts. While anything waits, one dot sits at its top right, in the colour of
the worst thing waiting: red for a failing trunk build, a deadlock or a runner
out of usage (even with a review or a question beside it), amber for a
question, and white for a review or any other section that lights the control.
At rest there is no dot. Where there is no room even for that, the control leaves the bar altogether: it is a row at the top of the gear's panel, and the gear carries the dot ([the order the bar folds in](getting-started#the-top-bar)). The control's name still reads the full sentence, and
the panel is the same as on a desk.

**Human** - things only a person can clear, in the order to work through
them: **Findings**, **Trunk builds that fail**, **Backups**, **Stalled merge trains**,
**Unelected drivers**, **Deadlocked**, **Questions to answer**, **Human work**,
**Stalled issues**,
**Pull requests to review**,
**Approved, not merging**, **Landed, not done**, **Finished with no code**,
**Contributions runners will not work**, **Runner capacity**,
**Waiting on a runner**, **Waiting on another project's approver**.
**Findings** leads, because it is what [the goose](the-goose#findings) itself
judged wrong. Each row is the finding's sentence and how long it has been true,
counted from when the condition began, the way a question's wait is; it links to
the issue the finding is about, or to the project's board when it is about the
project. A link beside it, **Goose**, opens [the goose's page](the-goose#the-page),
where the finding is read in full. A finding with no bug yet has a **File a bug** button beside the row. It
opens a dialog that asks for the bug's Priority, Pre-approval and Column, as the
one on a failing trunk does; a finding that names no project also asks which
**Project** the bug goes in, and **File it** waits until one is chosen. Once the
bug is filed, its key is a link of its own in the button's place, beside the
row, with no wait for the next poll. If the goose has stopped, the first row says
so and says when it last ran, and links to [the goose's page](the-goose#the-page).
The section is simply absent when nothing was found and the goose is running,
like **Stalled merge trains**. Every finding lights the control and is counted,
and so is a stopped goose, once; neither adds a pill. A stuck merge train can
show twice: once as a row under **Stalled merge trains**, which is the board's
own watch and clears when the head moves, and once as a finding, which is the
goose's second clock and stays until a sweep stops seeing the condition. They
are two watchers reporting one fact, and neither hides the other.
**Trunk builds that fail** lists each failing trunk with a **File a bug** button, or the key of the issue that fixes it as a link. A runner whose project has auto-filing on does not always file: where a pre-approved issue is already in flight in review with a conflict or a failed build, or in a code column, that issue carries the fix instead and no bug is filed. The row then links to it, the issue carries a comment saying so, and the terminal reads `- AER-12 carries the fix` in place of `- filed AER-99`. Pressing the button yourself always files a bug. A failing trunk is read again every five minutes while its tip stays put, so a check that passes when started again clears it with no new commit.
**Questions to answer** opens with one row,
**Answer on the Ballot**, with the count of questions waiting, and it goes to
the [Ballot](questions-and-decisions#how-the-operator-answers); each question
is listed beneath it, smaller, with its issue key and what was asked, and goes
to that issue. The panel does not answer in place. **Contributions runners will not work** lists each
contribution in review whose branch conflicts with the trunk or whose build
failed, in a project that has not turned on **Runners work contributions**:
the key links to the issue, the pull request opens on the forge, and a
contribution mirrored from another instance names where it came from.
**Waiting on a runner** lists every issue whose next move no live runner can
take for want of a model, a tool, a dependency its project declares, or - where
the project allows only signed commits - a runner that signs them, and links to the Runners page, where each runner shows what it offers
([the runner](the-runner#what-a-runner-advertises) covers what that is); like
**Backups**, it lights the control and adds no pill to the bar.
**Human work** lists each open issue a person does themselves and can start
now: its [human-work level](issues#human-work) is human, set on it or
inherited, it is not paused, its own start date is not ahead, and nothing open
it waits on. Each row is the issue's key and title, and "from KEY" where the
level is inherited from that ancestor, and it opens the issue. It lights the
control, adds no pill, and an issue at the local-work level is not listed. A
blocked one is not listed or counted either - it joins the list on the next
read, once it is ready - and the section reads "No human work is ready." when
none is.
**Waiting on another project's approver** lists each issue that a level or a
pull from another project would carry, but that the loop does not honour,
because the person who set it has no say in this project. Each row is the
issue's key, its title and one sentence saying whose approval it needs, and it
opens the issue: set the level on the issue there, or move it. It lights the
control and adds no pill. Where you cannot see the epic it comes from, the
sentence says it is in another project and does not name it. **Backups**
appears only when the configured backup is failing or stale, and links to
Settings, where the folder is fixed. **Stalled merge trains** appears only when
a project's train has passed over every live runner that could drive it; each
row opens [the merge trains](the-board-and-its-columns#the-merge-trains) on the board,
at that project's line, scrolled into view and focused, from any page and in the scope
you have. It names the head ticket, the runner passed over and the one it went to, and
under that shows the newest comment on the head, which is where a driver that skipped
it says why. It no longer opens the head ticket. Which rows the panel
lists is as it was. A runner checking in again does not
clear it, and a runner passed over is not given the head back until the other one has
had a full window and been passed over in turn. With two runners and neither acting,
the row appears within two windows. It clears when the head moves on, and it does not
light the control.

**Unelected drivers** appears when a runner that is not a project's elected
driver has been acting on its merge train for longer than the window a runner
has to check in. That is a second loop working a train that another runner
holds: a leftover from an earlier run, or a copy started by hand. Each row links
to the ticket of the newest act, or to the project's board when that ticket is
gone, says which runner has been acting and for how long and which runner is the
elected driver now (or that no runner is elected), and under that shows the act,
such as `merged AER-12, 3 minutes ago`. A single act never lists, since the
election can move between a loop's ask and its act; it takes a run of them that
outlasts the window. The row clears when the elected driver acts, or when two
hours pass with no further act. A run that went quiet and then acts again is
still one run, so its first new act lists at once. It lights the control, and
adds no pill. Find the loop that is acting and stop it, or restart it so the
election settles.

Each row under **Stalled issues** is the issue's key, a link, its title, the
reason the stall gave when it gave one, and then one line for who has it: `resumes
in N minutes` while the loop will resume it on its own, `any moment now` once it
is past its window, `held by a person` when somebody pressed **Hold for me**, or
the board's own sentence when the board itself holds it, such as `stalled 3
times in a row, at this board's limit of 3 - held for a person now, not resumed
again`. Only a board-held row lights the control
and is counted; a loop-owned row or a person-held one is listed and does
neither, since one is already on its way and the other is somebody's choice. With
nothing to list, the section opens to *Nothing is stalled.* [One increment and the
loop](one-increment-and-the-loop#stalls) covers what a stall is.

Each row under **Waiting on a runner** is the issue's key, a link, its title,
and `in <column> - <the gap>`. The gap reads `no live runner offers fable`, or
`no live runner has pwsh 7 or newer and playwright-browsers`, or `no live
runner signs its commits` (a live runner that has not said whether it signs
counts as not signing, here); a move that needs more than one joins them with
`; `. A pinned id reads `pinned to <id> - no live
runner's agent is <agent>`. A board with no live runner at all lists nothing -
that is the *no runner* condition, not this one - and neither does a split
fleet, one runner lacking the model and another the tool, since no single
sentence is true of all of them. With nothing to list, the section opens to
*Nothing is waiting on a runner.* [hatch queue](cli-reference#queue) prints
the same list at the terminal, ahead of its rows, and the Runners page shows it
above its list for as long as it is not empty.

**Runner capacity** lists every project whose clear implementation steps no
live runner, or only one, can take - a narrower question than **Waiting on a
runner**'s: a runner capable of the move can still fold a step on a claim, a
full WIP slice, a question, a person or a dependency edge, and those are a
runner's own business, not a capacity gap. Each row names the project, how
many clear steps it has, links to the first ten, and reads either `N clear
steps: only <runner> can take them` or `no live runner can take them:
<runner>: <reason>; ...`. A project two or more live runners can take is not
listed at all. With nothing to list, the section opens to *Every project's next
steps have two or more live runners.* Unlike **Waiting on a runner**, only a
no-taker row lights the control - a one-taker row is information, not
breakage, and is not counted. The web's work queue - the button beside Go to
Work, next to the battery - shows the same two sentences next to a row's own
words, the way [hatch queue](cli-reference#queue) does at the terminal.

**Agent** - things the loop is already on: **Branches that
conflict**, **Branch builds that fail**. A separate **Failing runners** section
sits above both, and above **Out of usage**, for any of your own runners that
cannot reach their forge, sign their commits or start their agent, install a
tool they need, or that the board has paused. Each row says which runner, what
it cannot do, since when and
what the tool said, then what to do about it, and a click opens that runner's
page. It counts towards the badge, so the control says *1 runner is failing*,
and it clears itself when the runner is well again or has gone quiet. An admin
is also shown the failures of runners that belong to nobody. The owner is also
told in Slack, if they have linked their account: see
[Direct messages](hatch-in-slack#direct-messages). **Out of usage**
sits above **Human**, for any of your own runners that have run out, and clears
itself once the usage comes back; it lights a dot and is not counted.

A section with nothing in it shows only its heading, which is a button:
pressing it opens the section to its empty sentence, and pressing it again folds
it. A group with nothing in any of its sections folds the same way, to its group
heading alone, and opens to its section headings. A section or group with
anything in it is open and has no button, since there is nothing to hide.
**Findings**, **Backups**, **Stalled merge trains**, **Unelected drivers**, **Failing runners** and **Out of usage** are not
folded but simply absent when empty. **Pull requests to review** stays open while it has a
count to say - issues in review with no pull request recorded (not one whose
pull request is written and waiting to be opened), or held back by
the loop - because that is the only place it is said. The panel opens folded
every time, and nothing is remembered between openings. Pressing a heading never
closes the panel; Tab reaches every heading, and Escape closes it.

A card still wears a lock or an hourglass for a stalled or held issue, and the
issue's own stall panel is still where **Resume now** and **Hold for me** are
reached.
[Questions and decisions](questions-and-decisions) covers answering a
question; [One increment and the loop](one-increment-and-the-loop#stalls)
covers what a stall is and when the board resumes one on its own.
