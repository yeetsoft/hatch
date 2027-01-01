---
title: One increment and the loop
section: Running agents
order: 20
summary: What `hatch work` and `hatch go-to-work` do, every flag they take, and how a night ends.
---

An **increment** is one ticket, one process, one agent session: it claims a
ticket, runs the session, writes up what happened and lets the ticket go. The
**loop** is increments back to back, a fresh process for each, so no session
carries a night's context into its last ticket, and the earliest decisions in
that context are the ones nobody can audit afterwards. Both need a checkout, or
a workspace to clone into ([the runner](the-runner)); `hatch --help` lists every
command, and `hatch work -h` and `hatch go-to-work -h` say what these two take.

## One increment: `hatch work`

```
hatch work                        the next actionable issue anywhere on the board
hatch work AER-12                 ...or this one, whatever else is above it
hatch work --under AER-1          ...or the next one under that epic's subtree
hatch work --mine                 ...or the next one assigned to you
```

A key names the ticket, and `--under` and `--mine` each narrow where to look
for one, so a key with either is refused.

```
hatch work --dry-run              print the prompt and exit
hatch work -i AER-12              a session you sit in, rather than a headless one
hatch work --quiet                say nothing until it is finished
hatch work --model opus --effort xhigh AER-12
hatch work --agent codex          which agent CLI spawns the session
hatch work --no-keys              read no keys from this terminal
hatch work --repo /path/to/a/checkout    also serve that checkout, repeatable
hatch work --workspace /clones           clone what the board binds, into /clones
```

- `--dry-run` claims nothing, spawns nothing and clones nothing, even where a
  workspace is set, and prints the prompt a session would be handed ([what a
  session is told](what-a-session-is-told)). It beats `-i`. Ahead of the
  prompt it prints the header a claimed run would have acted on: `# <KEY>
  <From> -> <To>`, `# model <model>, effort <effort>`, the playbook line, and
  `# tools: <denied, or "all">`.
- `-i` runs the session in your terminal instead of headless. There is no
  readout then, since the terminal is the session's.
- `--quiet` prints nothing until the increment is finished.
- `--model` and `--effort` beat the playbook for this run only. They are one
  opinion about one ticket, which is why the loop has neither.
- `--agent` beats `HATCH_AGENT` for this run: `claude`, `codex`, `grok` or
  `ollama`.
- `--no-keys` reads no keys from this terminal; [what it prints](#what-it-prints) has the keys.
- `--abort-merge` clears any merge in progress in a checkout before resetting
  it - the loop's own interrupted one, or somebody else's - discarding
  whatever was uncommitted in it, and carries on. Without it, at an
  interactive terminal, a merge in the way prints an orange banner naming it
  and waits 30 seconds for `a` to abort it and carry on the same way; with
  keys off (a pipe, `--no-keys`, `TERM=dumb`, or redirected output) it
  refuses the run at once, as it always has (see "the workspace could not be
  reset" [below](#bounds-timeouts-and-stopping)).
- `--repo` and `--workspace` each replace their setting (`HATCH_REPOS`,
  `HATCH_WORKSPACE`) for the run rather than adding to it. `--workspace off`
  never clones.

`work` does touch git. It fetches and resets each checkout the ticket uses,
goes onto the ticket's branch, and puts the tree right afterwards, exactly as
the loop does. The one difference is a dirty tree: `work` refuses one ("commit
or stash them first"), where the loop stashes it, because somebody is sitting
there and the changes are theirs.

It beats once against **Agents → Runners**, so an increment run by hand shows
beside the loops rather than being a session nobody can see.

### The claim

A claim is a five-minute lease on the ticket, taken before the session spawns
and refreshed by a heartbeat every `max(5s, ttl/5)` — four heartbeats inside
one lease, so one missed beat is never the difference between holding it and
losing it. A `409` on a heartbeat carries a `reason`: `expired` or `cleared`
(the holder's own token, simply gone) and `taken` (somebody else's token now)
all mean the lease really is gone, and the runner kills the session and its
whole process tree at once, writing nothing further for it - the same as a
legacy bare-string refusal, which names no reason at all.

`quiet` and `run-time` are the two reasons that are not a lost lease: the
holder's own token, refused for going quiet or for running past its
playbook's own cap rather than for being gone. The runner races both rather
than wait on either - it times the ticket's own quiet window itself, a few
seconds early, and stops the session on its own before a heartbeat could
ever be refused that way; the run-time cap it times from the claim's own
take, with no margin, since the server's own cap runs from that same
instant. Either way the token is still this runner's, and the increment
reports it as a stall rather than a lost lease, so the usual
let-go-then-flag ladder ([Stalls](#stalls)) applies to it the same as a
session that simply ended without moving the ticket.

A runner's own release says why it let go the same way. A session that ended
in an error, or never started, releases with the reason `error`, and every
release that names an outcome carries the session's id, so the work-log row
it stamps is that session's. A Hatch that does not know `error` is asked
again with the outcome kept and the reason dropped.

What counts as a word on the claim is a line the session prints, and, while a
tool call is running, the runner's own `still running: <the call>, <n>m`,
carried at least once a minute. A long test run inside one call therefore needs
no polling: the session can wait out a single call of any length the agent
itself allows (ten minutes for a shell call) without being stopped for quiet.
The line names the call and its minutes, never its output. It stops when the
call returns, is not sent while the session thinks or writes between calls,
and ends once a call has stayed open past the agent's own timeout, so a hung
call is still caught - unless the claim carries a run-time cap, in which case
it carries on past that timeout until the cap itself stops the run; with no
cap, as before. A session whose turn has ended while its process runs on, to
wait for background work, is carried the same way: the runner says
`waiting on background work, <n>m`, on the same terms as a call, until the
session starts a new turn. A `--quiet` session prints nothing and carries none
of it. Any other heartbeat
failure is weather and is retried, but one that keeps failing past the
ticket's stall lapse (`Hatch__StallLapseMinutes`, five by default) or its
playbook's quiet limit stops the
session itself rather than let it keep working a ticket the board may already
have handed to somebody else.

A playbook naming its own run-time cap is the one wall-clock limit on an
increment: the runner stops the session once the claim has run that long from
its take, whatever it is doing and however recently it last spoke, and reports
it the same way a quiet stop is reported. A playbook naming none, or a cap of
zero, starts no such watcher, and a session otherwise runs as long as it has a
lease to renew. Ctrl-C waits up to ten seconds for the session's own output to
drain before it lets go.

### What it prints

The opening banner, `🥚🥚🥚🥚🥚 STARTING WORK ON <KEY>`, names the ticket, what
the increment is for (a move, a conflict or a failing build), the model and
effort, and the runner's name with which increment of the night this is. The
session's tool calls stream under it, with a thinking-token pulse and a
heartbeat naming what it is still waiting on: the agent CLI's own default
output prints nothing until the run ends, and four minutes of blank terminal is
indistinguishable from a hang.

The session opens and closes with its own id, `hatch: session <id>` followed
by `hatch:   join it with  <resume command>`, the agent's own (`claude --resume
<id>`, `codex exec resume <id>`, `grok -r <id>`, and for `ollama` `codex exec resume
--oss --local-provider ollama <id>`), so either end of a run
carries the command to reattach to it. It closes with one more line, `hatch:
done` or `hatch: ended with an error`, the minutes, the turns and the cost:
`hatch: done in 4m12s, 9 turns, $0.86`. `--quiet` holds every line back until
the increment finishes, then prints that closing prose whole, exactly as an
attended run would have seen it as it happened. A glyph row closes it:

```
🐣   the ticket moved, a conflict was resolved, or a fix was pushed
🥚   it did not move
🍳   the session exited badly, was interrupted, or lost its lease
```

`🍳` outranks the other two. A pass that spawns no session prints no banner.

On an interactive terminal (not redirected, not `TERM=dumb`, and never
`work -i`) a readout is pinned to the bottom. Its rows are the issue; whether
the agent is alive (elapsed, tokens, how long it has been quiet, and what it
was last inside of); one bar per usage window the agent CLI reports; and the
runner's own row. Under it is a legend of keys, read only where the readout
draws and stdin is a terminal. Anywhere else one line says so and names Ctrl-C
and `--stop-file`. `--no-keys` keeps the readout and drops the keys and the
legend.

With `HATCH_LOG` set (`hatch config --log on`), a `work`, `go-to-work` or
`do-my-work` run also keeps a plain-text copy of everything it says, beside
the readout rather than instead of it. Its first line names the file,
`hatch: logging to <path>`; the file is
`<command>-<runner name>-<yyyyMMdd-HHmmss>.log`, one stamped line per line said,
with the colour and the readout's redraws left out and stale-lock notices
included. No `tee` or `Tee-Object` is needed, and the screen is unchanged. It is
off unless asked for, and `work -i` never keeps one. A night is one file: a
restart appends to the same file (`hatch: logging to <path> (continued)`), and
the next night starts a new one. A name already taken - by an earlier night or
by another runner starting the same second - gets `-2`, `-3` before `.log`.

```
n   check now, skipping the wait: ends the idle nap early (the loop only)
s   stop after this increment; press again to undo
c   cancel: asks, then ends the run as Ctrl-C does
p   pause and resume: still heartbeating, takes nothing
k   skip this increment: asks, then ends only this one, touching the ticket no further
?   swap the legend for a longer one
```

A skip counts neither as a failure nor as a success, so it leaves the
failure streak where it was. Every key that changes what the runner does writes
a line to the log.

### Exit codes

```
0    an increment ran, whatever the session exited with; or the ticket was
     carried across a column with no session, or a conflict or failing build
     had already cleared
1    a refusal: no agent CLI, an unreadable board, a flag it does not take, a
     tree it could not reset or that is dirty, a --mine key that belongs to
     nobody, a refused runner name, or the runner itself failing
2    nothing to do: the board is idle, the ticket is blocked or somebody else
     has it, or it needs a person to say which of two branches
130  interrupted
```

With `-i`, the exit code is the session's own.

### A check increment

An issue whose column has a check playbook ([Rows that edit, and rows that
judge](playbooks#rows-that-edit-and-rows-that-judge)) runs the same increment
with one difference throughout: it ends in a verdict, not a move.

The tree is read before anything is applied, in every checkout the increment
entered: `git status --porcelain` must be empty, and `HEAD` must be exactly
where the runner left it. Only then does the runner ask the board to apply
the session's verdict.

- **A fail is an ordinary move.** The first one sends the ticket back to the
  build column with the findings as a comment, and counts as progress, not a
  stall.
- **A second consecutive fail is held.** The board moves nothing and asks a
  person instead; the runner writes no comment of its own.
- **A dirty tree, a moved `HEAD`, or a session that ended with no verdict at
  all counts as a stall** ([Stalls](#stalls)) — nothing is applied, and
  issues filed during the session count for nothing: a check that filed
  children and recorded no verdict is still a failed increment.
- **A tree check or an apply call that itself fails counts no stall.** The
  runner prints the error and says it does not know whether the tree was
  clean, or whether the verdict was applied.
- **A lost lease, a usage limit, a preemption or a hard limit skips the tree
  check and the apply call altogether** — none of them is this ticket's
  verdict to apply.

`hatch work --dry-run` prints the two destinations under the `# tools:` line:
`# check: pass -> <column>, fail -> <column>`. No other playbook prints that
line. `hatch work -i` runs the same tree check and the same apply, but
attended, so nothing is let go or counted as a stall: it comments that the
verdict was not applied on a changed tree, that the session ended without one
on no verdict, and says so on the terminal with no comment at all if the
apply call itself fails.

### A change increment

A dispatch that carries a change ([The change to work out](what-a-session-is-told#the-change-to-work-out))
moves nothing and files nothing, so neither the column nor the capabilities can
say it worked. The runner reads the ambition's changes from
`GET /issues/{key}/changes` once the session ends, finds the change the dispatch
named by its id, and compares the epics that have an outcome recorded on it
with the epics the dispatch listed.

- **An outcome on every epic is worked.** The row is released `worked`, the
  increment is no stall, and it stands even if the session wrote no work-log
  title. The runner reads no capabilities for it.
- **One outcome missing is a stall** ([Stalls](#stalls)). The epics without one
  are named in the outcome, and the ticket is let go or flagged as any stall is.
- **A read that fails, or a change the board no longer lists, counts no stall.**
  The runner prints the error and says it does not know whether the change was
  worked out.
- **A lost lease, a usage limit, a preemption, a refused model, a signed-out
  agent, a session that never started or a hard limit ends as it does today**,
  and the outcomes are not read.

The runner cuts no branch and opens no pull request, and the work-log row
carries the change's id as `changeEventId`.

### A design increment

A dispatch for a marked ticket still to be designed
([The design to leave](what-a-session-is-told#the-design-to-leave)) moves
nothing, so the column cannot say it worked. The runner reads the ticket again
once the session ends and compares its `designDoneAt` with what it was at the
start.

- **A design time that was not there before is worked.** The session ran
  `hatch designed`. The row is released `worked`, the increment is no stall, and
  no stall comment is written. A session that asks a question and stops is
  released as worked in the same way, as for any question.
- **No design time, no move and nothing filed is a stall** ([Stalls](#stalls)),
  as it is for any increment that changes nothing.

The runner cuts no branch and opens no pull request.

## The loop: `hatch go-to-work`

`work` in a circle: the next actionable issue, one increment, ask again, until
the board has nothing an agent may move, and then wait and ask again every
interval.

```
hatch go-to-work                  until told to stop
hatch go-to-work --once           one pass, and out
hatch go-to-work --under AER-1    only inside that epic's subtree
hatch go-to-work --interval 300   seconds to wait when there was nothing to do (default 60)
hatch go-to-work --merge-interval 10     seconds between the merge train's checks (default 5, at least 30 while it drives no project)
hatch go-to-work --quiet          no per-increment stream, only what each one ended as
hatch go-to-work --agent codex    which agent CLI, once for the night
hatch go-to-work --no-keys        read no keys from this terminal
hatch go-to-work --repo /path/to/a/checkout    also serve that checkout, repeatable
hatch go-to-work --workspace /clones           clone what the board binds, into /clones
```

- `--once` is one pass and out. It heartbeats as a one-off and reads no
  instruction back, so a pause, a stop or a bound set on the board does not
  reach it, and it never restarts.
- A loop the board has told it drives no project looks at the merge trains every
  30 seconds, or at its own `--merge-interval` where that is longer. One not yet
  told anything, or driving a project, looks at its `--merge-interval`. When the
  board names a project for a loop that had none, its next look is at once.
- `--interval` and `--merge-interval` take at least one second; anything else
  is refused with exit 1. The interval is only what to do when a pass found
  nothing. The merge train keeps its own clock, so approved pull requests merge
  without waiting for it ([letting the loop merge for you](letting-the-loop-merge-for-you)),
  and the same clock opens a pull request a session left waiting because its
  runner could not reach the forge, when this runner drives the project
  ([a pull request that waits on its ticket](review-pull-requests-and-the-merge-train)).
- `--quiet`, `--no-keys`, `--abort-merge`, `--repo` and `--workspace` are as
  for `work`, except that `--abort-merge` clears the merge with no banner and
  no wait - a runner nobody is watching is told the answer in advance.
- `--agent` is resolved once, before the loop starts, and carried the whole
  night, unlike the model and effort, which the playbook settles fresh each
  increment.

A ticket key is refused here. This command's question is "what is next", asked
again and again, and one ticket cannot be the answer twice. One increment on a
named ticket is `hatch work AER-12`.

### Sharing a board

If you share one board with other people, each running their own agent on their
own budget, plain `go-to-work` takes anything on the board an agent may move
and skips every ticket assigned to a person, including your own.

```
hatch go-to-work --mine           only tickets assigned to you
hatch do-my-work                  exactly the same, every flag included
```

`--mine` takes only a ticket assigned to the person the key belongs to, or to
the key itself, and folds every other one. No one loop works both the shared
pool and your own tickets: run `go-to-work` for the pool and `do-my-work`
separately for your own.

A key that belongs to nobody has no tickets of its own, and is refused: the
loop ends its night (exit 1) saying so, and so does `work --mine`. Who sets a
key's owner is in [people, roles and keys](people-roles-and-keys).

### One pass, in order

1. **Usage probe.** For an agent that has a usage probe (Claude), the
   loop asks the CLI for its own usage, at most every two minutes and after an
   increment, so the bars are the account's and not the last session's. It is
   asked while the loop naps between passes too, however long `--interval` is,
   and each answer is beaten at once, so an idle runner's reading stays fresh.
   A reading that finds the session or weekly window already full, with a
   reset still ahead, starts the usage-limit wait below before a claim is
   even tried - a per-model weekly window at 100% still only narrows that
   model, the same as ever.
2. **Heartbeat and stop conditions.** The heartbeat says this runner is here
   and reads back what **Agents → Runners** would like it to do: paused, stopping, a
   different scope, different bounds. Anything the board changed is printed
   (`the board set --max-runs 3`). Then the bounds, [below](#bounds-timeouts-and-stopping).
   This is the one moment no claim is held. A one-off order from the page
   (work a named ticket, or take one ordinary pass) is read here too, and runs
   as the next increment even while paused, counting like any other.
3. **Age restart.** Under a checkout's wrapper script a loop that has run
   long enough asks to come back as a newer build ([Restarts](#restarts)). A
   downloaded `hatch` has no source to rebuild, so it never does.
4. **Pause.** Paused from the board or from the keyboard, it keeps
   heartbeating and takes nothing. The board wins if both are true. A
   `--standby` start is paused the same way, until the board's Go to Work sets
   it running. The board can also pause a session itself, after three releases
   in a row that spent nothing: its heartbeat is then answered *paused* for an
   hour, a claim from that checkout is refused, and a restart in the same
   checkout inherits the pause until it ends.
5. **Usage-limit wait.** A runner whose account ran out of usage takes
   nothing until it resets, obeying every bound and Ctrl-C meanwhile.
   However the wait ends - its reset time passing, the usage probe reading
   room, or the backstop - the runner runs one cheap check session before it
   claims anything. A reset that a session or a refused check reported is the
   exception: the probe never ends that wait early, nor moves its reset
   earlier, since the window the probe reads with room may not be the one that
   binds. Only its reset time passing, or the backstop, ends it. A reset given
   as a clock time is its next occurrence in the runner's own zone, and a time
   the clocks skip on a spring-forward day is the hour they jump to. A check refused for usage starts the wait again from the
   reset it names, and releases or comments on nothing. A check that passes
   lets the next pass claim. The session and weekly windows are judged
   separately: a weekly limit is not ended by a session window with room.
   A person's order runs without a check.
   A runner whose last two runs never started their agent waits the same
   way - five minutes, then fifteen, then sixty - and claims again only after
   a cheap session starts and answers ([Stalls](#stalls)).
6. **Review poll.** On the interval, pull requests in review are read for a
   failing build or a conflict, which become work of their own.
7. **Pick and claim.** The first issue the dispatcher clears, folding past
   everything it does not, and a claim on it. Ahead of everything comes a ticket
   [marked to be split](issues#marking-a-ticket-to-be-split), where the runner's
   `hatch` says it can split. The order is then an emergency issue
   in any project that is not paused, then an expedited project's work, then
   a normal project's, then a low project's, and last what is paused; a paused project's work is
   never picked, and a loop that cannot work an expedited project is handed the
   next project's. A low project's work is picked up only when no other
   project has work this loop can take. A heavy row is passed over while the
   session window is used past the board's threshold, and the next light row is
   taken; a row that is passed over is never claimed. No claim, no spawn, which is what
   keeps two runners off one ticket. If the ticket binds a repository this loop
   has no checkout of, it is cloned here, with the lease already held. A ticket
   that a hop carries across a column with no session is not an increment:
   `--max-runs` and `--once` do not count it, and the next pass starts at once.
8. **Reset.** Fetch each checkout the increment will use and put its tree on
   its default branch at the tip the remote has right now.
9. **Source check.** If the loop was rebuilt on the trunk under it, it stops
   here and asks to come back as the new build, holding no ticket.
10. **Conflict or build recheck, and branch entry.** A conflict or failing
    build is read again against the refs just fetched, and if it has cleared,
    nothing is spawned. The checkout then goes onto the ticket's branch.
11. **Spawn the increment**, and record what it cost and whether the ticket
    moved.

An increment that ran is followed by the next one immediately. While idle the
loop prints the reasons the board is folded once, again only when they change,
and `still nothing` every ten minutes.
While heavy rows wait on the session window, the idle line and the reminder
read `saving usage: ...` in place of "nothing on the board is an agent's to move"
and `still nothing`.

### Stalls

A ticket that did not move is a **stall**: the session ended with the ticket in
the column it found it in, or with a plain advance and no `work-log`, which
counts as not moved. A heavy row held for usage is never claimed, so it is never
a stall. Nor is a split: a session that ran `hatch split`
([Splitting an epic](issues#splitting-an-epic)) did work, so it is released
`worked` and reads `split, 2 set aside in AER-40`, whether its ticket moved or
not. One that [cut its ticket in two](issues#cutting-one-ticket-in-two) counts
the criteria that moved instead: `split, 2 criteria set aside in AER-52`, which
names the new half. Stalls escalate:

- **The first in a row is let go.** The loop comments why, with the command to
  resume that session, and the ticket is free for the very next pass, since most
  of the time whatever happened is weather. If another live runner could take
  the ticket, the one that let it go leaves it for them rather than being
  handed it straight back.
- **The second marks it stalled.** The loop comments and sets the mark, which
  blocks the next dispatch and badges the card. The board resumes the ticket
  by itself after 15 minutes (`0` never resumes it).
- **Three in a row hold it for a person.** The third stall is marked like the
  second, and after it the board stops resuming the ticket. A person's
  *Resume now* starts the count over.

A stall on the ticket's local model under `prefer` also takes the runner off
the ticket, so the next attempt runs on the ordinary model. The stall comment
says the attempt ran locally and names the model. This is not a recusal: it
still counts as a stall, and the claim is released `dropped`. Under `require`
the runner stays on. [The runner](the-runner#what-a-runner-refuses) has the
rest.

An open question on the ticket is itself the flag, so the second stall on a
ticket that already has one only comments. A session that asked a question is
no stall, and neither is one that recused: `hatch recuse` ends the increment
with the ticket released `recused`, free for another runner, with no comment
and no mark of its own. Nor is running out of usage, being preempted, a model
the account cannot spawn, or a skip with `k`: none counts toward a stall or
toward the three failed increments below, and a refused session is released
`unservable`, with no stall, mark or question. A session stopped by a hard
limit published what it left.

A session whose agent never started - the CLI ended before its first stream
event - is released `unstarted`: one comment carrying what the CLI wrote and
how it exited, no stall, mark or question, and neither counted nor resetting
the ticket's let-goes. A `--quiet` run is not read this way.

A session that ended because its agent is signed out - an expired OAuth
session, a rejected key, a prompt to log in again - is read the same way
whether or not the agent ever started a stream, and pauses the runner at once
rather than waiting for a second run: one comment saying the agent needs
signing in again, carrying the sentence it was recognised from.

Each of those machine faults is named on the release. A signed-out agent
(`agent-signed-out`), an agent that never started (`agent-not-starting`), a
ticket let go because this runner cannot sign commits (`signing`), a pull
request this increment left written and waiting (`forge`) and a pinned .NET SDK
that would not install before the session (`install`) each send their kind,
and what the tool said, with the release. The board writes both on the ticket's
`claim_released` event and links the runner's open failure of that kind to the
ticket. The issue page's History draws that release as its own line, `build-box
could not go on - its agent is signed out`, then what the tool said, then a link
to the runner's page. It is not a question: it carries no Ballot entry and no
`asked` event. A kind this build does not know is drawn as it came (`build-box
hit a failure (disk-full)`), and a release with no failure is drawn as before. A waiting pull request is named only where this runner wrote it during
this increment, so an old one is never named twice.

Two of these in a row pause the runner. It claims nothing and says on the
terminal that the agent is not starting and when it will check again: five
minutes first, then fifteen, then sixty if the check keeps failing. When a wait
ends, one headless session on the agent's cheapest model is asked for a single
word, in a temporary directory, with no ticket claimed. If it starts and
answers, the terminal says *the agent starts again - taking tickets* and the
next pass claims; its cost joins the night's spend and is said too. A run that
started, whatever its exit code, ends the streak. The closing tally says how
many runs never started and how long the runner was paused for it; a restart
mid-pause comes back paused to the same instant. What to do about it is in
[troubleshooting](troubleshooting#the-runner-says-its-agent-is-not-starting).
[Flow, WIP and the battery](flow-wip-and-the-battery) has the numbers.

Losing the lease is the one exception that cuts the other way: a takeover or
a clear is somebody else's increment now, so it is exempt from the ladder
above entirely - no comment, no stall, no outcome written. A claim gone quiet,
or run past its playbook's own cap, is not this: the runner stopped its own
session, the lease is still held, and the stall ladder runs exactly as it
would for a session that simply ended on its own - see [The claim](#the-claim).
Both are exempt from the three failed increments below the same way a hard
limit is, though: the runner stopped the session on purpose, which says
nothing about whether the increment itself was going well.

Running out of usage commits and pushes whatever the session left onto the
issue's own branch, and writes nothing on the ticket: no comment, no question.
The runner gives the ticket back as `usage-limited` with the session's id, and
the work log row carries that id. The terminal prints when the runner expects
to resume and the agent's resume command for that session (`claude --resume <id>`,
`codex exec resume <id>`, `grok -r <id>`, or `codex exec resume --oss
--local-provider ollama <id>`). A session that ran out of usage after it moved
or filed something is still given back as `worked`. Nothing blocks the next dispatch — the loop itself
stops taking tickets until the account resets, obeying every bound
meanwhile, and waiting out a limit still fetches its own checkout's trunk
every ten minutes, restarting as a newer build the same way a claimed pass
would if its own source changed there in the meantime.

### Bounds, timeouts and stopping

None is set by default. An unattended run that stopped for a reason nobody
asked for is a run somebody has to go and check on.

```
hatch go-to-work --max-runs 5             stop after five increments
hatch go-to-work --max-spend 20           stop once the night has cost $20
hatch go-to-work --max-tokens 2M          stop once the increments have reported two million tokens
hatch go-to-work --max-tokens-per-hour 200k   wait, not stop, while the last hour is over 200k tokens
hatch go-to-work --until 08:00            stop at that wall-clock hour (tomorrow, if it has gone by today)
hatch go-to-work --stop-file /tmp/stop    stop once that path exists
hatch go-to-work --project FIL --project AER   take only those projects' tickets
```

`--max-runs` and `--max-spend` take at least 0, so `--max-runs 0` stops before
the first increment. `--max-spend` counts priced increments only, and the
night's closing tally says how many were unpriced. `--max-tokens` takes a token
count - `500k`, `2M`, `1.5M` - and counts reported tokens only, so an increment
that reported none is not in the total and the tally says how many did not.
`--until` takes `HH:MM`.
`--stop-file` is refused if the path already exists, because otherwise an empty
board and a stale stop file would look identical.

`--max-tokens-per-hour` is the one bound here that **waits** and does not stop.
It takes the same token counts, and while the tokens reported by increments
that ended in the last sixty minutes are at or over it, the loop takes no
ticket, spawns nothing and keeps heartbeating. The terminal says `hatch: this
runner is over 200k tokens/hour - taking no tickets until 3:40am`, reminds you
with `hatch: still over 200k tokens/hour`, and when the oldest entries have aged
out, `hatch: back under 200k tokens/hour - taking tickets again`. An order sent
from the Runners page during the wait is spent (`order spent - over 200k
tokens/hour until 3:40am`) and nothing is claimed. It is not one of the three
failures: the wait records no increment, no failure and no token, so it moves no
other bound. One increment bigger than the count puts the loop over on its own
until that increment is an hour old, and the closing tally's `peak hour` line is
the number to size the count from. A value that is not a token count, `0`
included, is refused at startup.

They are checked between increments and through every wait, so the increment
in flight always finishes, is committed and is pushed. `--stop-file` is the one
to reach for from another terminal or another machine: with no pid to find and
no signal that could land mid-push, `touch /tmp/stop` ends the loop after the
increment in flight.

`--project` is the odd one out: it stops nothing, it narrows. A runner bound to
projects folds past every ticket in any other, a hop included, naming the
project it is bound to, and the merge train is unaffected. It is repeatable,
and a key is a project's key, upper-cased and de-duplicated for you. Unlike
the six bounds below, it is a fact about the running process, like a
checkout's remote - written on every heartbeat of any kind, loop or `once`,
not gated to a fresh loop's first beat, and no longer a person's to set from
the Runners page: a running loop's own binding is what the row shows.
`hatch work` takes the same flag for a one-off scan but never sends it on its
own heartbeat, so it never reaches the row.

The six bounds below, and tags, are also controls on **Agents → Runners**, and
a value set there is folded in on the next heartbeat, including being cleared
(*Watching the loop*). `--project` and `--dangerous` are read-only there,
drawn from the runner's own flags rather than set from the page: the row
always shows the latest heartbeat's own binding, never something seeded
once.

From the loop's side, a bound reaches that row when the loop starts fresh: a
loop started by hand, or the supervisor's first start. Its first heartbeat
writes the six bounds it was started with - `--max-runs`, `--max-spend`, `--max-tokens`, `--max-tokens-per-hour`, `--until` and `--under` -
and clears any the row held for a flag it was not given, so restarting by hand with `--max-runs` dropped leaves
no limit on the row rather than the old one. The supervisor's own restart
(exit 75, which carries the night in) writes none and keeps what the row
holds, so a bound edited on the page at midnight survives it. `hatch work` and
`go-to-work --once` never write them.

**Ctrl-C** lets go of the claim on the way out, prints the night, and exits 0
from `go-to-work` (`work` exits 130). SIGTERM and a closed terminal do the
same, and so do `c` then `y`. A second Ctrl-C is not handled, so the process
is killed at once and the ticket stays claimed until the lease ages out, five
minutes by default.

Other things end a run without a bound having been reached, all with exit 0
but the two marked, which exit 1:

```
three increments in a row failed        whatever is broken is broken for every ticket
the workspace could not be reset        every ticket after it would be built on the wrong tree (exit 1)
the board asked this runner to stop     the Agents → Runners page, mid-night
there is no agent CLI to spawn          nothing was ever going to run
the keyboard asked (s)                  after the increment in flight
a --mine pass the board refused         the key belongs to nobody (exit 1)
the night's totals could not be written for a restart
```

An increment fails when its session exits non-zero, or a clone fails; one clean
exit resets the streak. The run finishes by printing the night: why it
stopped, how many increments and what they cost, what moved, and what stalled.

A merge in the way is one cause of "the workspace could not be reset". At an
interactive terminal it asks before it stops the night: an orange banner
names the checkout and whose merge it is, and `a` within 30 seconds aborts it
and carries on; nothing in 30 seconds is "no action", and the run ends the
same way. `--abort-merge` is the way around asking at all - given at the
start, it answers the question in advance, so a runner nobody is watching
clears it and keeps going instead of ending the run there.

### Restarts

A loop whose own source changed on the trunk asks to come back as the new
build — exit 75, because a process cannot rebuild itself. Its own source is
`scripts/hatch.sh`, `scripts/hatch.ps1`, `src/Hatch.Cli` and
`src/Hatch.Contracts` — the loop itself, the contract it is built against,
and the two wrappers that run it.

```
hatch go-to-work --restart-after 60   come back as a newer build at least that often (default 30)
hatch go-to-work --restart-after 0    ...only when its own source actually changed
hatch go-to-work --no-restart         ...never
```

`0` is not "off" — it still asks, only on an actual change rather than a
clock running out. `--no-restart` is the only one of the three that is
really off.

Two more things turn restarts off before any of those flags is even read:
`--once`, since it heartbeats as a one-off and never comes back regardless;
and an unset `HATCH_NIGHT_STATE`, which only something standing over the loop
sets: a checkout's wrapper script, or a downloaded build's launcher, below. A
`hatch` started by hand has nothing standing over it, so it is the loop it
started as, and all three flags do nothing there. An unsupervised run also
prints one line, once before its first increment, saying so and naming
`scripts/hatch.sh go-to-work` (`scripts\hatch.ps1 go-to-work` in PowerShell)
as the way to get restarts back. That line is not printed under a launcher.

The supervisor is `scripts/hatch.sh`, or `scripts\hatch.ps1` in PowerShell on
Windows: it builds before its first launch as well as on every restart, so a night
never starts on a build older than the source in its own checkout (a build
that broke at startup, and whose fix has since reached the checkout, is
replaced by starting the loop again). The build is incremental, so with
nothing changed it compiles nothing and the loop starts within seconds.
It catches the 75, rebuilds and runs the loop again, carrying the
night's totals forward, so a restart cannot outspend `--max-spend`, re-open
`--max-tokens` or forget the last hour's tokens. A failed
build is never fatal, at the start or on a restart: the supervisor says so
and carries on with the binary already there rather than ending the night
over it. With `HATCH_RUNNER_BIN` set, or neither `make` nor `dotnet` on the
machine, nothing is built and the supervisor prints one line saying why.
`-h` and `--help` after `go-to-work` or `do-my-work` are not a night and are
never built for. On Windows, the
PowerShell supervisor runs the loop from a copy of the build made under
`%TEMP%`, since Windows will not let a rebuild overwrite a binary a running
process is still holding open.

A downloaded `hatch` supervises itself. The published builds are stamped as
downloads, and one started as `go-to-work` or `do-my-work` with nothing above
it becomes a **launcher**: it runs its own file again as the child, with
`HATCH_NIGHT_STATE` set to a file of its own, and waits. When the child exits
`75` the launcher starts it again with the same arguments, and any other exit
code ends the launcher with that code. It removes its state, and any file a
`--runners` set left beside it, on every way out it controls. `-h` and `--help`
start no launcher, and neither does a build nobody stamped, a loop that already
has a `HATCH_NIGHT_STATE` (every loop under the wrapper scripts, and every member
of a `--runners` set), or the container image's build.

The child owns the terminal, so keys, the footer, colour and width are as for a
loop started by hand. The launcher reads no keys and writes nothing while it
waits. On macOS and Linux it passes the first Ctrl-C, SIGTERM or SIGHUP it gets
on to the child, once; the child lets go of its claim, prints its tally, and the
launcher exits after it with its code. A terminal's Ctrl-C reaches both at once,
so a child under a launcher ignores a repeat of a signal it caught within two
seconds, and a person pressing it again later still ends it. On Windows the
console reaches the child itself and the launcher only waits.

A launcher has no source to rebuild, so a loop under one restarts for `hatch use`,
for its set, and for a change of build, and for nothing else: a change to Hatch's
own source in a checkout it serves is ignored, and `--restart-after` is still
accepted and does nothing.

A launcher also replaces its own file with a newer build it has kept, so a person
downloads it once. At every start of `go-to-work` or `do-my-work` as a launcher,
before anything else, a kept build that a board's record names as current and
whose sequence is higher than the launcher's becomes the file at the launcher's
own path, and the launcher says one line. After a change of build on macOS and
Linux the launcher also becomes the new build in place, with `execve`: the process
id, the terminal, the arguments and the night's state file are the same, and the
next loop starts as it would have, on the same build on trial, with the same holds
and the same state to fall back to. On Windows the running file is renamed aside
and the new build put at the path, the launcher carries on as it was, and the next
start runs the new file; a start starts the new file once and waits for it. Only a
build that passed the checks is copied, and it is run once more from beside the
launcher's file before the old file is given up. Where this fails the night goes
on with the build it has, with one line. See [Getting it](the-runner#getting-it).

A **change of build** is the board being on another build than the loop. The
board says so on the heartbeat reply, and the loop acts on it at the top of a
pass, after the stop conditions and before it takes a ticket, so no claim is
held and no ticket is started on the build it is leaving. A paused loop follows
its board too. It writes its request beside the night's state, exits `75`, and
the launcher fetches the build from the board, checks its hash and what it says
it is, keeps it, and starts the next child from it. When the board calls the
loop's build **behind**, it goes at once. For any other word (**ahead**,
**diverged**, or one a newer board invents) the board must have named the same
build on every beat for ten minutes first, so a rollback or two deploys in turn
does not make a loop bounce. A person's order, which the board clears when it is
read, is worked first and the change waits one pass.

Where the change cannot be made, the loop stays on the build it has and says one
line: the board names no download for this platform, the launcher is too old to
change build (it needs version 2), the request could not be written, or the
fetch or the check failed. A build that fails is not asked for again for a minute,
then two, doubling to an hour, and a build that ends before the board has
answered it is dropped for good. Under `--no-restart` and `--once`, from a
checkout's wrapper script, from a build nobody stamped and from the container
image, a loop never changes build. `--no-restart` and `--once` keep their meaning and the loop never
restarts. The night's totals carry across a restart exactly as under a wrapper
script: runs, spend, tokens, the hour's window, `--until`, the failure streak and
the log file.

The launcher tells the child three things through its environment:
`HATCH_NIGHT_STATE`, `HATCH_LAUNCHER_VERSION` and `HATCH_LAUNCHER_PATH`
([Environment variables](environment-variables)), and two more only when it has
something to say: `HATCH_BUILD_HOLD`, the builds it will not move to, and
`HATCH_BUILD_NOTE`, one line for the child to say at the start. The version is
one whole number, 3 so far, and it goes up when the launcher learns to do
something a child or the board should know about. Version 2 is the launcher that
changes build, and version 3 is the one that replaces its own file. Two more
variables, `HATCH_LAUNCHER_HANDOFF` and `HATCH_LAUNCHER_RESUME`, pass between a
launcher and the process that takes its place; the child never sees either. A child reads it before it relies on anything newer than version 1. Where the launcher is too old it carries on without that
thing and says so in one line; no pairing of launcher and child makes either one
exit.

Windows client editions refuse scripts by default (execution policy
`Restricted`). `powershell -NoProfile -ExecutionPolicy Bypass -File
.\scripts\hatch.ps1 go-to-work` runs the supervisor anyway, and
`Set-ExecutionPolicy -Scope CurrentUser RemoteSigned` allows it for the
account once; a clone carries no mark of the web, so `RemoteSigned` is
enough. Group Policy outranks both: if it is what refuses, it is the thing
to change, and no flag will get round it.

A loop that follows the active profile (one started without `--profile` or
`HATCH_PROFILE`) also restarts when `hatch use` moves the pointer. It looks
at the top of each pass, between increments and never inside one, and comes
back on the new profile's board with the night's totals carried. That holds
under a checkout's wrapper script and under a downloaded build's launcher alike.
Unsupervised, or with `--no-restart`, it stops instead and says why, since there
is nothing to bring it back. A pointer naming a profile with no file, or no valid name, is
ignored: the loop says so once and stays on the profile it started under. A
loop pinned with `--profile` or `HATCH_PROFILE` never looks.

In a `--runners` set every member that follows the pointer looks between its
own increments. The first to see it move exits `75`, and the set host writes
the set's `restart` file; every other member finishes the increment it is in
and follows, so the whole set comes back on the new board.
[Switching the set](the-runner#switching-the-set) has the detail.

The container runner never asks.

Exit codes:

```
0    the night ended, for one of the reasons above - Ctrl-C, SIGTERM and a
     closed terminal included
1    a refusal: a flag it does not take, a stop file that already exists, a
     lock it could not take
75   asking whatever stands over it - a wrapper script, or a downloaded
     build's launcher - to run it again (rebuilt first, by a wrapper script)
```

### One loop per served checkout

A loop is not limited to the checkout it is standing in: `--repo
/path/to/a/checkout` (repeatable) or `HATCH_REPOS` (checkout paths joined on
the platform's path separator) names others it serves too — which is what
lets one loop on a laptop work the two or three repositories already cloned
there, with no checkout of its own. Every named path is checked at startup:
it must exist and carry a `.git`, and a project's binding can only ever
match it once it has an `origin` — before anything is locked or claimed.

A second `go-to-work` naming any checkout this loop already serves is
refused, naming the pid of the one that already holds it. Two loops no
longer collide over the board — the claim divides it — but they would still
collide over a tree they share, one increment's reset landing in the middle
of another's branch. Two checkouts, two loops, and both are welcome, whether
each loop found its checkout by standing in it or by naming it.

The lock belongs to the checkout, not to a profile: its name is made from the
checkout's path alone. A second profile therefore cannot start a loop on a
checkout one loop already serves, whichever board either is pointed at.

The lock itself lives outside the checkout, under the system's temporary
directory, named for the checkout's canonical path rather than the path as
typed — so two spellings of the same checkout (a symlink, a different drive
letter case) still take the same lock. A lock left by a process that is no
longer running is cleared automatically, with one line on the terminal saying
so, rather than refusing a loop nothing is actually holding the checkout for.

### A loop that died

A loop that dies mid-increment - a crash, a closed window - takes only itself
with it. The agent it spawned keeps running in the checkout, and the claim
sits out its lease on a ticket nobody is working. So while a session runs, the
increment keeps a record of it beside the lock, under the system's temporary
directory and named for the checkout - never in the tree: the agent's pid and
when that process started, the ticket and the claim's token, the Hatch the
claim was taken against, and the session's id once it has been said. The
release deletes it on every outcome, and so does the loop's way out, so a
`--once` run leaves none behind.

The next `go-to-work` in that checkout reads the record as soon as it holds
the lock and before its own first claim. A pid that is still running **and**
started when the record says is the dead loop's session: the loop ends it and
everything it spawned, and waits for it to go. A pid that is gone, or that now
belongs to a process that started at another time (the number was reused), is
left alone. Then it releases the claim as `abandoned`:

- **released** - the claim was still the dead loop's, so the ticket gets one
  comment saying a loop died, the session was ended and the claim released,
  with the agent's resume command when the session had said its id;
- **already gone** - the lease had lapsed, been taken or been cleared, so
  nothing is said on the ticket.

One terminal line says which, and the record is deleted either way. A record
that names a different Hatch than this loop's is reported and left: it belongs
to a checkout pointed at another board. Only the loop does any of this -
`hatch work` writes and clears its own record and never acts on another's.
`abandoned` is neither a drop nor work, so it does not move the ticket's
let-go count.

There is a second lock, on the workspace, named `hatch-workspace-<fingerprint>`
for the workspace's canonical path and holding the pid and the standing
checkout. `go-to-work` takes it for the night and `work` takes it for the
increment — not `work --dry-run`, and not the read commands. It is released on
every exit, the restart included, and a stale one is cleared the same way.

A loop with none of its own checkouts of what a board binds can still serve
it. **Cloning is on by default**: an unset `HATCH_WORKSPACE` is a per-user
directory, one for each profile, and only `--workspace off` (or `HATCH_WORKSPACE=off`) never
clones — `hatch config --show` prints which this runner would do. Named or
default, the workspace is a directory the loop owns entirely, and it clones
whatever a project binds that it has no checkout of into
`<dir>/<host>/<owner>/<repo>` the first time a ticket needs it — a port in a
host, if there is one, spelled with `_` in place of `:`, since Windows will
not take a `:` in a directory name. A remote two projects both bind is
cloned once and served to both. A clone that fails releases the ticket,
comments on it with git's own line, and counts as a failed increment — three
of them in a row end the night the same way three failed spawns do. A
directory already holding clones from an earlier night is served as it is
found, nothing re-cloned.

A second loop that never named its own workspace, under the same profile,
shares the default one with the first rather than being refused: it serves
only the checkouts it already has and clones nothing, since the first loop
already owns whatever directory the default's clones land in. The default is
per profile - `workspaces/<profile>` beside the per-user files, or `workspace`
with no profile - so loops under different profiles have different default
workspaces and share neither. The members of a `--runners` set never share
one either: member 1 takes the workspace and each later member takes
`<workspace>.<n>`. A workspace may not sit inside a
named checkout, nor a named checkout inside it — a clone under a tree being
reset, or a tree under a directory of clones, is two owners of one path.

### What it does to your checkout

Before every increment, on every checkout the ticket's project is bound to —
so a session never has to work out its own base:

- It fetches, and puts the checkout back on the default branch at the tip
  the remote has it at right now — a binding's own base branch beats
  `origin/HEAD` for that checkout, and `HATCH_BASE_BRANCH` only ever
  overrides the checkout the loop is standing in.
- **Uncommitted and untracked changes go into a stash**, named for the hour
  it was taken. Nothing is discarded — `git stash pop` is how you get it
  back — and ignored files are never touched, so a dependency directory or a
  local `.env` is safe.
- A local trunk ahead of origin is reset to match it too — only `git
  reflog` keeps what it had, since this is the one case where committed
  work is not safe from the reset.
- A branch whose upstream on origin has been deleted is deleted locally too,
  named on the terminal with the short sha it pointed at, so `git branch
  <name> <sha>` puts it back.
- **Then it goes onto the ticket's branch.** If origin has one branch named
  for the key — the lowercased key, or that and a hyphen and anything — the
  checkout goes onto it at origin's tip and the trunk is merged in; a
  conflict is left in progress for the session, and the prompt says so
  ([what a session is told](what-a-session-is-told#the-branch)). With no
  branch, or only one already merged, the checkout stays on the trunk and
  the prompt names a branch to cut. With two or more unmerged branches, one
  that holds every commit of the others is taken, and a comment on the ticket
  says which; where they have diverged, the loop asks on the ticket which to
  use and spawns nothing. An answer naming a branch is the one used. In a project that
  lands on the trunk, the checkout stays on `<trunk>` when origin has no
  branch for the ticket, and the session pushes `<trunk>` itself; the
  runner never does. Never a rebase, never a force-push.
- **When the increment ends, the tree is put right before the ticket is let
  go**: a merge or rebase left half-done is aborted, uncommitted changes are
  stashed under a message naming the ticket, commits on the issue's branch
  that `origin` does not have are pushed to it (no force; a refused push is
  named on the ticket and nothing is overwritten), commits left on the local
  trunk are named on the ticket (moved to a `-rescued-` branch, which is not
  pushed), and a pull request whose branch has fallen behind the
  trunk gets the trunk merged into it on origin, when that merge is clean.
  Everything found is one comment on the ticket. The checkout is back on the
  trunk afterwards.

The practical consequence: work that matters is work that is committed. Do
not leave something half-finished in the tree and then start the loop in the
same checkout.

## Where the prompt comes from

Each increment's prompt, model and effort come from [a
playbook](/playbooks) — a row per column transition and issue
type, yours to change and never your agents': the API refuses the write
from a key, on purpose. [What a session is told](what-a-session-is-told) has
the prompt section by section.
