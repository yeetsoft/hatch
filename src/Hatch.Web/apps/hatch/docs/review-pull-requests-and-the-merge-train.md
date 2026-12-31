---
title: Review, pull requests and the merge train
section: Concepts
order: 70
summary: Where a branch stops being one session's and becomes the project's, and what the pull request recorded on an issue is for.
---

Review is where a branch stops being the session's and starts being the
project's. Most of what happens here is asked of git and the forge by the
runner, never of a session: whether the branch merges with the trunk, whether
its build passed, and what the forge says of its pull request are all read
without anyone spending an increment on them.

## The pull request on the issue

An issue holds one pull request address, and it does three jobs.

- **It is the one place the ticket says where the work is being reviewed.** It
  is a single URL rather than a list: it answers where the review is *now*, and
  every earlier value is already in the issue's event log. It is what a person
  opens six months later, and what [`hatch pr`](cli-reference#pr) prints for a
  key.
- **Recording it is part of finishing.** An increment that ends in review
  having pushed a branch with no pull request recorded is refused as
  unpublished: a comment on the ticket says so, and the second time in a row
  the board asks whether one has been opened. A [pull request written and
  waiting](issues#a-pull-request-waiting-to-be-opened), which `hatch pr KEY
  --title ... --body-file ...` leaves when the forge cannot open it, counts as
  published for this: the work is written down and only needs opening.
- **The forge's own account of it is kept beside it.** Its merge state, its
  review decision and the head commit it was read at are stored with the
  address, and the merge train reads that.

The address does not drive the checks on the branch. Neither the merge check
nor the build is read from it — the merge check is made on the issue's
branch, and the build is asked of the forge for the repository — so a pull
request nobody recorded still has its build read.

### What members will see

A pull request's description can say what a change should look like to the
people who use it, under a level 2 heading reading `## What members will see`.
When the pull request merges and closes its ticket, the board comments that
section on the ticket, under a line linking the pull request. The text is as it
stood at the merge, whether the merge train or a person merged it. A repository
opts in by using the heading, and no project setting turns it on or off.

The section ends at the next level 1 or 2 heading, at Hatch's envelope block or
a `🤖 Generated with` line, or where the description does. A section holding
only HTML comments counts as none, and one over 4,000 characters is cut short.
No comment is written when the ticket's description, Specification or a comment
already holds the section word for word. Only the ticket the pull request is
recorded on gets one, not the tasks closed with it, and a ticket moved on by
hand before a runner saw the merge gets none. The section never holds up a
merge.

### A pull request on the wrong ticket

A pull request can end up recorded on a ticket it does not belong to. The
runner that drives the project puts it right on its own, with no session. An
issue in review with no pull request recorded, no no-code declaration and
one branch on origin named for it gets the one open pull request the forge
lists from that branch, aimed at the trunk and not from a fork. A comment says
the runner recorded it and where it found it.

If another ticket held it and a key recorded it there, the runner takes it off
that ticket first, and each ticket gets a comment naming the other.

It leaves the pull request where it is when a person recorded it, when the
board does not say who did, or when the other ticket was filed from an outside
pull request. The ticket in review gets one comment naming the holder, once per
runner run. It also writes nothing when the forge lists no pull request from the
branch or more than one, and it never touches an issue in the merges column, one
that lands on the trunk, one with a no-code declaration, or one whose project
the runner does not drive.

### A pull request that waits on its ticket

When the runner that wrote a branch could not open its pull request, `hatch pr`
leaves the title and body on the ticket. The runner that drives the project
opens it from there, within a minute, with no session and nobody asked. The
ticket then carries the url, the waiting text is gone, the pull request's body
holds the ticket's chain the way `hatch pr` writes it, and one comment names the
runner that opened it, who left the text, and the url.

Before it opens anything, the runner looks. A pull request already open from the
ticket's branch is recorded instead, and none is opened. A branch that is gone
from origin, or whose tip is neither the commit the text was written at nor a
descendant of it, is left alone: the runner says so once on the ticket and once
in its terminal, and the text stays. The title and body are opened exactly as
written.

A failed open or record is one line in the runner's terminal and is tried again
on the next check; a forge that cannot be reached also makes the runner report
its forge as failing, so another runner takes over driving. The runner does not
touch a ticket outside the review column, one in a project that lands on the
trunk, or one whose repository it holds no single checkout of. With no runner to
drive the project, the text waits, nobody is asked anything, and the queue says
that no live runner is eligible to drive it. Where the merge train has work ready and no
runner can drive it, the goose opens a `train-no-driver` finding on its next sweep, naming each
live runner and why it cannot drive (see [the goose](the-goose#train-no-driver)). Once the pull request is open it is
an ordinary one in review: a pre-approved ticket is merged by the loop as any
other.

## The build check and the merge check

Code decides here, not a prompt. The runner asks git whether the branch merges with the trunk, asks the forge how the build on its tip came out, and writes each answer onto the issue; the board reads what the issue holds and applies one rule. Both answers are kept per repository, because a project may bind several and a passing one must not hide a failing one.

The merge check says whether the branch merges with the trunk. It has four verdicts:

| Merge check | Means |
|---|---|
| `clean` | the branch merges with the trunk; nothing for a session to do |
| `conflicted` | it does not, in the files named |
| `none` | no unmerged branch on origin is named for the issue, or the pull request's head branch is not on origin |
| `ambiguous` | two or more are, and the board will not guess which is the issue's |

The build check says how the checks on the branch's tip came out. It is about one sha, since a verdict about any other sha says nothing about the branch as it stands. It also has four verdicts:

| Build check, about one sha | Means |
|---|---|
| `passed` | every check concluded, none failed |
| `failed` | every check concluded and at least one failed; each failing check is named, with a link |
| `pending` | something is still queued or running, including a run that has not started its jobs; nothing is fixed until every check has concluded, so one increment sees every failure at once |
| `none` | no check ran on the sha; a push's checks take a moment to appear, so the runner keeps asking for ten minutes before it believes it |

Checks from scheduled runs are not counted, so a nightly job's failure never reads as a broken build. A run started by hand still counts.

The pull request is the pointer to an issue's change. Once an issue has one, the branch it comes from is the issue's branch, whatever it is called: both checks, the runner's update of the branch and the merge train read that one branch on origin, and a branch that is only named for the issue's key is not looked for or counted, so a second one never holds the issue. The runner reads the head branch off the forge with the pull request's state and tells the board; a contribution that came from outside brings the same branch with it, until a session replaces its pull request with another one: from then on the branch of the pull request on the ticket is the one that is checked, and the contributor's branch is not. `none` then means that branch is not on origin, and the review and merge columns say so by name, as "its recorded branch `<name>` is not on origin". Only an issue with no pull request yet, or one the runner has not read yet, is matched by name, as before.

An issue in review is dispatched on these two and nothing else. The board reads them in this order:

- Any `conflicted` is conflict work, and it outranks the build. The merge commit gives the branch a new sha, so the build's answer is about to be stale, and a conflicting pull request often gets no CI run at all.
- `none` and `ambiguous` are folds that say why, not work.
- Only a `failed` build, on the sha the merge check read, in a repository that merges cleanly, is build work - unless it fails only as the trunk does. Where the trunk has an outage, its build names an issue that fixes it, and every check the branch's build failed is one the outage has failed, the row is not sent to a session: it says "its build on `<sha>` fails as `main` does (api) - waiting for AER-12 to fix the trunk", and it waits for that issue the way it would wait for a dependency, so it is never listed as deadlocked. It holds while the fix merges and the trunk's next build runs, and lifts when the trunk passes or the issue is let go. A branch that also fails a check the trunk has not failed is still build work, and so is the issue that fixes the trunk.
- Once the trunk passes again, a build that failed only the checks the outage had failed is the trunk's too, as long as the build began before the pass and the branch does not already hold the trunk. The row is not sent to a session either: it says "its build on `<sha>` failed as `main` did - its branch is brought current now that `main` passes", names the driver that will do it (or says no live runner is eligible), and is marked for it. The driver then asks the forge to bring the branch current, once, and no session runs; the rebuilt branch is judged afresh, and a rebuild that fails is build work. In the merge column the same branch is brought current whatever the project's update-before-merge setting says, since that is the only fix. A branch that holds the trunk, or whose build began after the pass, is still sent back. A contribution's branch the project does not have runners work is left as it was, as long as the ticket records the contribution's own pull request; a replacement pull request recorded on the ticket is worked like any other.
- `pending`, a verdict about a different sha, no verdict at all, `passed` and `none` are all nothing for an agent to do.

A clean branch whose build passes, or that has no build verdict at all, is also waiting on a person: the row says "it waits for an owner or approver to approve it". An `express` issue is carried through the columns marked to be skipped but not past review, so its row adds "express does not carry it past review". Only a `preapproved` issue is carried past review by the board itself. Two things carry it: the approve hop, which needs a pull request recorded on the issue and a merge column after review, and the close hop, which needs children or a no-code declaration. A `preapproved` issue with none of these is a dead end, and its row says so instead of "nothing for an agent to do": it is pre-approved, nothing carries it past review until a pull request is recorded on it, and the fix is `hatch pr <KEY> <url>`. A dead end is also marked deadlocked, with everything that waits on it. On a board with no merge column after review, recording a pull request would move nothing, so the row keeps the plain sentence. A second dead end is a row whose branch is on origin but adds nothing to the trunk - a sibling task's pull request carried the same change first, and the trunk was merged back in. The runner's merge check is then `none` and names the branch, and the row says "everything on its branch `<name>` is already in <trunk>" with the way out: `hatch pr <KEY> --clear`, then `hatch pr <KEY> --none "why"`. That row is a dead end whatever its pre-approval, since no hop carries a pull request with nothing to merge. "Is not on origin" is said only when origin has no such branch. So does a pre-approved issue whose pull request the merge judge holds.

A runner that cannot read builds - no forge CLI, not signed in, a host it cannot reach - costs nothing: the issue is explained as it was before builds were read.

Neither check costs an increment. The runner takes both on a clock between increments, asking `ls-remote` first and fetching only where a branch moved, and only a conflict or a failed build is ever handed to a session. A flaky check on a branch is a failure, and the board does not re-run it. A build that fails again on the tip an increment itself pushed is not sent to another agent: the board marks the ticket stalled and resumes it after a pause, and holds it for a person after several in a row. [One increment and the loop](one-increment-and-the-loop#stalls) has the counts.

## When review is a session's

The review row and the ambition's pass row — [the eighteen rows Hatch seeds](playbooks#the-eighteen-rows-hatch-seeds) — are the only two rows whose two ends are the same column. What still tells them apart: the review row edits the tree, fixing a conflict or a failing build; the pass row is denied every tool that would let it. One playbook, at its own model and effort, answers both the conflict dispatch and the build dispatch.

The runner adds one of two sections to the prompt depending on which; [what a session is told](what-a-session-is-told) has the fuller treatment of each. A conflict dispatch gets a `## The conflict` section — the branch, the trunk, both shas and the files that conflict — and the session starts on the branch with the trunk merge already in progress. A build dispatch gets a `## The failing build` section — the branch and its sha, each failing check named with its link, and up to 150 lines of its log ending at the last `##[error]` line, the lines leading up to the failure and not the cleanup that follows it — and the session starts with the trunk already merged in and no merge in progress.

The playbook tells the session to read whichever section is there and find the failure, then fix that and whatever it broke — and nothing else, since this is not the increment to improve the change. It builds and tests with the repository's own commands until they are green, commits and pushes to the same branch, and never rebases, force-pushes, or pushes to the trunk. It comments the new sha on the ticket and leaves the ticket in the column it is in. A check that turns out flaky rather than broken is still reported on the ticket, not papered over.

It is not a check. A check playbook is the one kind of row that cannot move its own ticket at all; the review row can move its ticket, and is told not to. See [playbooks](playbooks) and [the lifecycle of a ticket](the-lifecycle-of-a-ticket).

Starting and ending in the same column, such an increment cannot be judged by whether it moved the ticket the way an advance is. A conflict increment is judged by the verdict git gives the branch on origin afterwards: nothing conflicts is resolved, not a stall; still conflicts is a stall, naming the files. A build increment is judged first by whether it pushed, since CI has not run by the time it ends: a new tip reads as "fix pushed, build pending"; a tip that did not move is a stall. Before either is spawned, the runner re-reads the branch, or the build on its tip, and spawns nothing if the problem it was dispatched for has already gone.

## Protected columns, and who may move into them

A protected column is one of the flags [Column flags](the-board-and-its-columns#column-flags) defines, alongside **Merges PR**, which always carries it too — this section is about who may act once a column carries it, not about the flag itself.

Only an owner or an approver of the issue's project may move work into a protected column by hand — never a key, never a dispatch. A key attempting it is refused outright, whatever column: moving work into a protected column is an owner's or approver's call, not an agent's. A person without the role is named instead: only an owner or approver of the project may move work into it.

Of the board's own hops, only the approve hop crosses a protected column's gate. A pre-approval is that owner's or approver's own permission, already given on the ticket in advance; the hop carries it out the moment the board can see it is true, and decides nothing for itself. The project's merge-train driver makes it on its next tick, so a pre-approved ticket whose build has passed and whose branch merges cleanly does not wait for a runner to finish a session; a runner between sessions makes it too, before it claims any ticket. Every other hop that would land in a protected column is refused the same way a person without the role is.

A check's pass applied from the review column crosses the same gate, on a project with *A passing check approves the merge* turned on: that setting is the owner's or approver's own permission too, given on the project rather than the ticket, and the apply carries it out the same way the approve hop carries a pre-approval out. See `docs/hatch.md`, 'Check' for the column rule and 'The five paths past the terminal guard' for why it is a path and not a hole.

That permission only matters once a review row is actually matched against the merge column, which on such a project it now can be. A branch with nothing to fix — no conflict, no failing build — used to leave the ticket sitting in review for a person to move by hand; now it is matched against the merge column's own playbook row instead, the same as an ordinary advance to the next column, and goes straight there with no session run for it. Only a clean branch reaches this: a conflict or a failing build is still fix work in review first, whatever the setting.

Trying the move any other way answers with a 403 — the gate working, not a fault in the key. Setting a board up for the check's own path end to end is [its own walkthrough](letting-the-loop-merge-for-you#a-passing-check-approves-the-merge).

## The merge train

Every ticket standing in a project's merges-PR column takes a place in that project's own train — one queue per project, never a board-wide one, so two projects' pull requests never wait on each other. The train does not ask how a ticket reached that column: a person's drag, the approve hop's pre-approval, or a passing check under *A passing check approves the merge* all land it there the same way, and all ride the train identically from there. The order is the same priority tiering the rest of the board uses: [priority](issues#priority) first, then the ticket that fixes a failing trunk, then rank. That ticket is the head unless its pull request is on hold or pushed back; its priority is not changed. An expedited ticket therefore goes ahead of a normal one even when it sits behind it in rank.

**How a train runs.** Six rules say it, and the merge trains dialog's **How a train runs** button shows the same six beside the lines they explain. The dialog reads its numbers from the board, so a board with other settings shows other numbers; the ones below are the defaults.

1. **Each project has its own train.** Tickets in Approved wait in one line per project, and two projects never wait on each other. A project that lands on its trunk has no train.
2. **The order: priority, the trunk's fix, rank.** Highest priority first: emergency, expedited, normal, low, economy, paused. Inside one priority the ticket that fixes a failing trunk goes first, then the column's own order.
3. **Only the head moves.** The head is the first ticket that is neither held nor going back, and only it is merged or brought current. Every 5 seconds the driver merges it, brings it current, or waits for its build.
4. **Held is stepped over. Red goes back.** A held ticket waits for a person or for the trunk's fix, and the train goes round it; a parked ticket is not in the line at all. A conflict, or a build that fails on its own, sends a ticket back to review.
5. **A ticket boards when it is approved.** An owner or approver moves a ticket to Approved. A pre-approved ticket boards by itself once its pull request is recorded and its branch is ready to merge or only needs bringing current; where a project's passing check approves the merge, the check does.
6. **One runner drives each train.** The longest-running live loop that may merge for the project drives, and a runner the board has not heard from in 90 seconds does not. If the head stays ready for 10 minutes and the driver has not acted, the board passes the train to the next runner.

The head of the train is the first ticket in that order that is neither held nor being sent back to review. A ticket is held, and stepped over, while the trunk is failing and a ticket is named as its fix and this one would be brought current from it, or its build fails only checks the trunk fails — the train waits for the fix, and the fixing ticket itself becomes the head — or when its pull request is closed or still a draft, when its branch is missing or ambiguous, when its pull request changes a playbook file or `.hatch/dependencies.json` — a person merges that one, whatever its pre-approval — or when its tip has had no checks past the settle window, on a project that requires them, and the forge does not call it clean. A ticket is sent back to review, and stepped over, when its branch conflicts with the trunk or its build failed on the sha just judged clean, on a check the trunk has not failed. A build that is still running is neither: that ticket stays the head, and the train waits on it until it settles. Every other ticket in the column shows a sentence naming the head and its own position behind it — `hatch queue` prints it too — and is not acted on until its turn comes, however actionable its own ticket would otherwise read.

**A parked ticket is left alone.** A ticket is parked when it is paused - by its own priority, by one above it or by its project - and its column is not done. A parked ticket in the merges column is not in the line: it is never the head, is not brought current, merged or sent back to review, and takes no position. `hatch queue` and the trains dialog give it the pause's own sentence. One in review is not brought current after a trunk outage or carried into the merges column, and a pull request waiting to be opened for it is not opened. An empty pull request on it does not finish it, and one that landed on the trunk is not carried on. The board still reads its branch, build and pull request, and a pull request merged by hand on the forge is still recorded and moves the ticket as it would any other. A parked ticket named as a trunk's fix holds nothing: the trunk reads as having no fix named, so the tickets it held are judged as their checks stand. The name stays, and counts again when the ticket comes back. A ticket that comes back takes its place by priority and rank.

**An empty pull request.** A pull request that changes no files has nothing to review or merge. When the project's driver finds one, in review or in the merges column, and git agrees that its branch adds nothing to the trunk, it finishes the ticket with no code, closes the pull request without merging it, keeps the branch, and comments on both. It does this on its own clock, so it does not wait for a runner to finish a session. No runner merges a pull request that changes no files. Where the board will not finish the ticket (it is paused, say, or waits on a question), the pull request stays open and the ticket says why it is not merged.

A pull request somebody closed without merging can end up in the same place: the trunk takes the same change another way, and the branch adds nothing to it. The closed pull request still counts the files it had, so the driver asks git alone. When the merge check the board holds says the branch adds nothing, and git agrees after a fetch, the driver finishes the ticket with no code, keeps the branch and comments on the ticket, once. It writes nothing on the pull request. A branch that still holds changes is left alone, and so is a ticket the board will not finish. The build the board shows for a ticket in review with a closed pull request is the one on the branch's tip.

The same goes for a ticket somebody already moved to a done column. Its pull request is still closed when it changes no files and git agrees, with a comment on the pull request and one on the ticket; the ticket stays where it is. This covers tickets closed in the last 30 days, and it only looks at the repository's 100 newest open pull requests. A pull request that does change files is left to a person, in any column.

A pull request merged by hand on the forge closes its ticket without the train: the driver reports the merge within a tick, and any other runner holding a checkout within a minute, and even when the branch is already deleted. A tick is 5 seconds for a driver and 30 for a runner the board has told it drives nothing, so in a project no live runner drives the report can take up to a minute and a half. Merging, bringing a branch current and sending one back wait for the elected driver. A runner whose forge sign-in has failed is not elected, so it never holds a project up; it drives again from the beat after it says the forge works. A runner whose forge account is rate limited, which it says with a time the limit lifts, is still elected but is passed over as driver until that time, while another elected runner is not limited; the train's election says when the limit lifts and who drives instead. Where every elected runner is limited the limit changes nothing, and a runner that is both limited and passed over for a stall gives way to one that is neither.

A runner that drives a project keeps being told so. The board names the projects a runner drives, and the runner trusts that list only for as long as the board allows a runner to go unheard from, ninety seconds unless the board says otherwise. A runner that is busy on one long ticket asks the board again every third of that time, without sending a heartbeat, so it goes on driving. A runner the board has stopped hearing from, or can no longer ask, stops merging, bringing branches current, sending them back and landing within that time, and says so in one line naming the projects. It still reports a merge somebody made by hand. When the board names a project for it again, one line says it drives again.

**Two names on a train: who is elected, and who last acted.** The elected driver is the board's answer to who should drive a project. The runner that last acted is a different fact: the one that last merged, brought a branch current, sent one back, opened a waiting pull request or landed a ticket on that project, as the board stored it when it happened. The train panel in the work queue, a runner's **Last acted on** line on the Runners page and the sentence `hatch queue` prints for the head of a train show them side by side, and the last actor never stands in for the driver. Where they are the same runner it is named once: `driven by Jeff, which last merged AER-7 3 minutes ago`. Where they differ one sentence names both: `elected driver Jeff, but Annie last acted on it, having merged AER-7 3 minutes ago`. Where nobody is elected and a runner has acted, the sentence names the runner that acted: `no runner is driving it, but Annie last acted on it, having merged AER-7 3 minutes ago`. A train nobody has acted on reads as it always did. A short difference is normal, because a loop may act on a list up to one bound old; the sentence states it and raises no alarm. Only the head's sentence in `hatch queue` carries the clause: the line saying a written pull request waits for the driver to open it is unchanged.

Only the head is touched on a tick - with one exception: a review row marked for the driver, after a trunk outage, is brought current whatever its place in the train. A clean branch whose build passed merges; a clean branch that is behind the trunk is brought current with it first, and waits for the next tick. When a merge is reported, every other clean check on that repository and trunk stops holding the trunk at once, so the next ticket reads "bringing its branch current from" the trunk, never "ready", until the driver has done so on its next tick. The check keeps its trunk and branch commits, so the runner still reads the branch again on its own clock. A project that does not bring branches current is unaffected, and still merges a clean, green branch that is behind. Nothing behind the head moves, whatever its own branch and build would otherwise allow. The train acts in the repository the pull request is in, which its url names, even when the project binds several and that one is not the first; a runner without a checkout of that repository leaves the ticket to one that has.

**Merging without bringing a branch current.** Bringing a branch current costs a second build for every pull request, one after another, since every merge moves the trunk under the next. A project owner can turn that off: untick *Bring a branch current with the trunk before merging it* in the project's settings, under how its work lands. The train then merges a branch that merges cleanly with the trunk and whose own build passed, even when the trunk has moved on since. A conflict still sends the ticket back to review, a failing build still does, and a playbook or dependency file change still waits for a person. What no build has read is the merged result, so two pull requests that each pass alone can break the trunk together. The trunk's own build catches that after the merge, and the fix goes forward. Leave it on where a green trunk matters more than a fast train. A forge rule that demands up-to-date branches still applies, unless the runner's sign-in may get past it: the train merges with `--admin`.

The forge brings a branch current. Where it will not with the runner's sign-in, because the trunk's side changes a CI workflow file and the `gh` token has no `workflow` scope, the runner makes the same merge with git and pushes it over its checkout's own remote, and the ticket says so. `gh auth refresh -s workflow` on that machine lets the forge do it again. Any other refusal is said on the ticket once per pull request head, and the runner keeps asking. [Troubleshooting](troubleshooting#the-merge-train-stands-on-a-branch-it-cannot-bring-current) has both.

A head that can be acted on and is not, for `Hatch__TrainStallMinutes`, passes its driver over to another live runner that could drive the project. While none is live, the passed-over runner is the driver again, so a runner that goes quiet after taking the train - a laptop that sleeps - hands it straight back.

**Restarting a train.** A train that looks stuck can be started over by an owner of the project or an admin, signed in as a person: `POST /api/trains/{key}/restart`. A key cannot do it. The board forgets what it was watching: the head's clock starts again as though the head had just been seen, and every runner it had passed over is forgotten. Each loop that holds a checkout of the project is told about the restart on its next heartbeat, until it says it heard. The loop forgets what it was holding on that project: the refusals it had commented, the builds it had read and the lines it had said, so a refusal that still stands is commented again on its next look at the head. It says one line in the terminal naming the project, then tells the board it heard. What it holds on other projects is left alone. The head ticket gets one event saying who restarted the train. A second restart replaces the first and asks every loop again. A restart merges nothing, approves nothing, moves no ticket and skips no check: the train goes on from the same place, and judges the same head by the same rules. [`GET /api/trains`](api-reference) shows the newest restart under `election.restart`: who asked and when, which loops heard it, whether the driver has stayed silent for twice the time a runner may go unheard from, and the first thing the driver did afterward - a train act or a comment on the head.

None of this spends an increment or a session. The runner acts on its own clock (a driver's is `--merge-interval`, 5 seconds by default; a runner that drives nothing waits at least 30), separate from the clock that reads the build and merge checks above — [`--merge-interval`](cli-reference#go-to-work) against `--interval`. A ticket can therefore be merged under a session that is still working it: if that session's own earlier push already left the branch clean and green, and its turn in the train had come by the time the train ran, the train merges it. That is the design, not a race to fix.

**One read of every train.** [`GET /api/trains`](api-reference) answers a person or a key once for every project the caller may see: each train's trunk, its driver, what happens next and every approved ticket in merge order, the parked ones apart, and every ticket in review. Nothing in it is worked out twice. The trunk holds the build (passes, fails, runs or not known), its commit, its failing checks, the ticket named as its fix and the last ticket to arrive, with who merged it only where the project's stored last act is that merge. The driver is the runner the election names, with when it was last heard from, its last act, who is next in line and its newest comment on the head. Each approved ticket carries its place, its state (ready to merge, bringing current, waiting on checks, in line, held for a person, held for the trunk, going back, or riding another ticket's pull request), the board's own sentence and who moves it next: the driver, the forge, a runner, its turn, another ticket, a person or nobody. A parked ticket has no place and no `why`; it is listed apart from the line, its state is parked, its sentence is the pause's and a person moves it. A parked ticket in review reads parked too. A train whose approved tickets are all parked has an empty lamp. The sentence is the one `hatch queue` prints, character for character, and a state is read from the judge's reason, never from the words of a sentence. Every ticket in review the caller may see is listed under its project too, blocked or not, by priority, then the ticket that fixes a failing trunk, then column order, with a count. A review row has the same fields, and its state is boarding, waiting on checks, held for the trunk, needs approval, being fixed, pull request waiting, blocked, or riding another ticket's pull request. Its sentence is the queue's own, character for character, taken from one scan of the board whatever number of tickets are in review, and its state is read from the review judge's marks and not from the words. A blocked row whose sentence names nobody says that nobody moves it next. Every row but a ride also explains itself. Its `why` says where it stands in its own list, and names the first of priority, the ticket that fixes a failing trunk, and the column's own order that puts the row ahead of it behind another. Its `why` also carries `facts`, those three, worded by the board with what each one came to for this row, so a client draws them and works nothing out. Its `steps` say who does what until it merges. Its `questions` lay out what the board asked of it, each answered, decided (where the row stopped) or not reached, and where an answer rests on a stored check they name the commit, branch, runner and time, and say whether the trunk has moved since. The thirteen questions of an approved row, in the order the board asks them, are `pr-open`, `checked`, `conflict`, `one-branch`, `build-failed`, `forge-caught-up`, `holds-trunk` (left out where the project does not update before merging), `build-finished`, `build-passed`, `protected-file`, then `head`, `driver-live` and `driver-merges`; the first ten are the merge judge's own, and for a ready row the one that decides is the first of the last three that fails. A review row lays out the review judge's `no-code`, `checked`, `conflict`, `one-branch`, `build-failed`, `build-finished` and `build-passed`, and a clean row adds a last question, `approval`, decided as needing an owner or approver or as boarding by itself; a ticket that rides a story has the one question `rides`, and one whose pull request is written and not opened has the one `pull-request-opened`. A row that lands on its trunk lays out `landing-recorded`, `seen-on-trunk`, `build-read`, `build-failed`, `build-finished` and `build-passed`. Its `events` are its five newest, newest first, and may be as old as the answer itself, as its comments are. Each entry also says how a ticket boards its train: by a person, by itself where it is pre-approved, and by a passing check where the project has that on. A project with nothing in review or approved is still in the answer. A project that lands on its trunk has no train to board, so its rows say the commit their work landed at and what they wait on, and its lamp speaks of them: empty when none is in review, standing where a ticket waits for a driver and none can drive, waiting otherwise. Its next reads, for example, "LAB-5 is on main. It is done when main's build passes." A project that merges pull requests keeps a lamp that speaks of approved tickets alone. A train's lamp is one of four: empty when nothing is approved; standing when the board has passed a driver over on the head and the head is still there, or when work is ready and no runner can drive the project; moving when the head is ready to merge or to bring current and a driver is live; waiting in every other case. The answer is built once for each caller scope and shared for `Hatch:ReviewShareSeconds`, and it ends early at the moment the driver would be heard from no longer. Runners and comments are not among the things whose change ends it, so a driver's liveness and last words may be as old as that life, which the answer's `bounds` says along with how long a runner may go unheard from and how long the board watches a ready head.

**Who may drive, in the same read.** Each train's `election` names every runner the caller may see on that project - the driver first, then the rest that can drive, then one the board has passed over, then the rest by name - and where each stood on eight tests, asked in order and stopping at the first one failed: heard from lately, a loop and not retired, its agent up, its forge signed in, a checkout of the project's repository, its owner able to see and merge in the project, not set aside by a person, and not passed over, on this head while another runner could take it or while its forge is rate limited and another runner's is not. Each test comes back passed, failed or not reached, and the standing is said in one sentence - `Drives. It has run longest of the 3 that can drive.`, `Cannot drive. Not heard from in 90 seconds.`, `Passed over at 12:11 UTC. Britta drives instead.`, `Rate limited by its forge until 12:40 UTC. Britta drives instead.`, and one for every other cause. `election.watch` says how long the board has watched the project's head and, where nothing moves it first, when it next passes the driver over; `election.press` says whether this caller may change who drives: an owner of the project, or an admin, signed in as a person. With the wall off, the local person may; a key never may, whatever its owner's role.

**Setting a runner aside.** A person who may press can set one runner aside from one project's train, and put it back. A runner set aside cannot drive that project, but still drives its other projects and still takes work; it takes effect on the runner's next beat. It differs from the board's own pass-over in two ways: it lasts until a person puts the runner back, where a pass-over is forgotten when the head changes; and it holds when nobody else can drive, where a pass-over hands the train straight back. The project then has no driver, so its lamp reads Standing while it has a ticket that is not held. Each runner's row says whether setting it aside would leave nobody able to drive (`leavesNone`), and the election lists who was set aside, by whom and when (`setAside`). Each press writes `runner_set_aside` or `runner_put_back` on the head ticket's trail with the person who pressed; with no head it writes nothing there, and the list still says who and when. Only a signed-in owner of the project, an admin, or the person at a board with no sign-in may; a key is refused.

**Choosing the driver.** By default a train goes to the able runner that has run longest. A person who may press can instead choose one runner to drive a project, and clear the choice. Only a runner that passes every test can be chosen: the refusal names the test it fails. While the chosen runner passes every test, it drives, whoever has run longer. When it stops passing - it goes quiet, loses its checkout, is set aside, or the board passes it over because the head stood too long - the usual rule fills in, and the project's election says three things: who is chosen, the test it fails, and who drives instead. The choice stays, so the chosen runner drives again the moment it passes every test, with no press. If the board passes the chosen runner over and nobody else can drive, it gets the train straight back, as any runner does. Clearing the choice returns the project to the runner that has run longest. Each press writes `driver_chosen` or `driver_cleared` on the head ticket's trail with the person who pressed; with no head it writes nothing there, and the election still says who chose and when. Only a signed-in owner of the project, an admin, or the person at a board with no sign-in may; a key is refused.

**The merge trains dialog.** The board's train button, and `>trains` in the console, open every project's train from that read in one dialog: the lamps counted at the top, and for each project with something approved or in review a line with its Next sentence, its trunks, its driver and how many tickets are approved and in review, and then the tickets themselves: an Approved section in merge order, a Parked section under it where any approved ticket is parked, a gate line saying how a ticket boards here, and an In review section. Each row has one state chip, the board's sentence unchanged and who moves it next. The fourteen states read *Ready to merge*, *Bringing current*, *Waiting on checks*, *In line*, *Held, needs you*, *Held for the trunk*, *Going back*, *Rides another ticket*, *Boarding*, *Needs approval*, *Being fixed*, *Pull request waiting*, *Blocked* and *Parked*. The seven who move a ticket next are a letter in a ring with words beside it: D the driver, F the forge, R a runner, # its turn, T another ticket, P a person and ! nobody. Pressing an approved or in-review row opens a panel under it with its `why`, `steps`, `questions` and `events`, and links to open it, its pull request and to close the dialog and bring it up on the board; pressing again closes it, and a ride has no panel to press open. The driver's box has a **Driver** button: pressed, it opens a panel under the box that says who may drive the project and why the one that does, and pressed again it closes. A read landing while it is open leaves it open. The panel ends with **What you can do**: three presses - restart the train, set the driver (or any runner in its row) aside, and choose the driver - for an owner of the project or an admin, greyed out with the board's own sentence for anybody else. A restart asks first, then shows who asked and when, that the driver heard it, and what it did next, or that the driver is silent; a press the board refuses shows its sentence beside it. Each press is written on the head ticket's trail with who pressed it, and none merges, approves or moves a ticket. It reads every 5 seconds while it is open, and at once after any press. [The merge trains](the-board-and-its-columns#the-merge-trains) describes it, and what the Driver panel shows. It works out nothing the read does not say.

### A pull request nobody on the board knows

A pull request opened on a bound repository by somebody who never went through a ticket has no issue to ride the train on. The elected driver of the project files one: on its own tick, an open pull request that no issue records — on its `pullRequestUrl` or on a contribution — becomes a `task` standing in review, with the pull request, its head branch, its author's login and the forge's word for how they relate to the repository recorded on it. Review is the column left of the first terminal one, found by what is true of the board and not by its name. From there it is an ordinary ticket in review.

The project is the one that binds the repository; where several do, the one whose primary repository it is, else the lowest project id. The ticket's title is the pull request's title, and its description is a header — the pull request's number and link, `@login (association)`, the head branch, when it was opened, and which project took it and why — and then the pull request's body, exactly as written. A title that begins with an issue's key and a body whose first line links that same key name where it came from, and that is recorded too.

A pull request Hatch itself opened carries more than that: its body hides its own issue's whole chain, own ticket first and root last, inside an envelope the forge shows as a collapsed details block. Reading it, the filer hangs mirrored copies of the chain's epic and story (or whatever it was) under one another, each a real issue standing in review with its own contribution record naming the origin and no pull request, and the ticket it files for the pull request itself hangs under the nearest of those — see [Contribution](issues#contribution) for what the mirrored tree looks like and how a type that cannot legally hang under its own ancestor here is folded instead. A second pull request from the same originating epic finds what the first already mirrored and creates nothing twice. A body with no envelope, or one the reader cannot make sense of, is filed the plain way instead, same as any other outside pull request.

Only the driver files, and a runner that does not drive the project reads nothing for it. A project with `filesContributions` off is never asked at all, on or off the train. Two ticks, or two runners across an election, file a pull request once: the board refuses a second record for the same pull request, and a runner that loses that race says so and comments on the ticket it made in error. A failure part-way — the ticket made but not recorded, or recorded but not moved — leaves a ticket you can see, and the next tick finishes it instead of making another.

The filer also tells whoever opened the pull request which ticket it became: the first line of the pull request's description becomes a link to the ticket, or, where the description cannot be edited, a comment on the pull request says the same. See [Contributions](#contributions) for what they see.

Everything else is passed over, and said once per pull request per run with its reason:

- it was opened less than ten minutes ago — it is filed once it is older;
- its branch is named for an issue of any project on the board, which is a branch the loop made;
- it is a draft;
- it comes from a fork, or the forge did not say it does not;
- it merges into a branch other than the repository's bound base;
- its author is not a member, owner or collaborator of the repository;
- the board already holds it, because another runner filed it first.

[`hatch queue`](cli-reference#queue) run inside a checkout of the repository lists the pull requests it would pass over, and why.

Adding the column, naming an approver and choosing the forge's own shape are covered start to finish elsewhere and not repeated here: [letting the loop merge for you](letting-the-loop-merge-for-you).

## Tests that need a second try

A test that fails and then passes within one run leaves the check green, so nobody has to look. Hatch files a bug when the same test does that in two runs within seven days, on any branch.

**Saying so from CI.** Write a check annotation titled exactly `Passed on the second try`, one for each test. The first line of its message is the test's name. The rest is what the first try failed with. On GitHub Actions that is a `::warning title=Passed on the second try::` line. Any CI that writes the annotation is covered, and one that does not files nothing. The runner driving the project reads the finished runs and tells the board; CI needs no Hatch key. Runs from a forked repository are not counted.

**What is filed.** One bug at normal priority, with no pre-approval, titled `Flaky test:` and the class and method. It links each run with its error, and it asks for the test to pass first time with none skipped, removed or weakened. Until that ticket closes, later runs are comments on it. Where an open ticket of the project already names the test, that ticket gets the runs and nothing is filed. After it closes, the count starts again. A project files at most three such bugs in a day; a test held back by that is filed by a later run.

**Turning it off.** It is on by default. An owner clears **File a bug for a test that keeps needing a second try** in the project's edit dialog on the Projects page, and from then on nothing is recorded.

## A nightly run that fails

A nightly run can fail with nobody watching. Hatch turns the failure into a bug and keeps it open as later runs keep failing the same way.

**Saying so from CI.** Write a check annotation titled exactly `Nightly run failed`. The first line of its message is the run's name, such as `Runner image`. The rest is what failed. Any CI that writes the annotation is covered, and one that does not files nothing - there is no setting for this. The runner driving the project reads it in the same look it reads [tests that need a second try](#tests-that-need-a-second-try) in, with no extra call to the forge.

**What is filed.** One bug at normal priority, with no pre-approval, titled `Nightly run failing:` and the run's name. Its Specification links the run and holds the rest of the message. While the bug is open, a later run of the same name is a comment on it. Once it closes, a run from before the close is left alone, and a later one files a new bug.

**Turning it off.** There is none. A project's CI writing no `Nightly run failed` annotation is what turns this off - **File a bug for a test that keeps needing a second try**, above, does not: a project with that cleared still gets a bug for a failed nightly run.

## Contributions

A contribution is work that came from outside the board: a pull request somebody else opened, or the mirror of an issue on another Hatch. This section is the reading order for how one gets from the forge to Done; each step is told in full where it is linked, and not again here.

**What is filed, and what is passed over.** The project's elected driver files an open pull request that no issue records as a `task` in review, with the pull request, head branch, author and the forge's word for the author's association recorded on it. It passes over a pull request younger than ten minutes, a draft, a fork's, one aimed at another branch than the bound base, one from an author who is not a member, owner or collaborator, and one on a branch named for an issue of any project on the board. `filesContributions` on the project decides whether it is asked about at all, off by default. The full list, and `hatch queue` showing what a checkout would pass over, are in [a pull request nobody on the board knows](#a-pull-request-nobody-on-the-board-knows).

**What the person who opened it sees.** Once the pull request is filed, its description opens with a link to the ticket, `[KEY](…/issues/KEY)`, then a blank line, then the description as it was. Where the description already opens with that link, nothing is written. Where it cannot be read or edited, or the link would take it past the forge's limit of 65536 characters, the same link is a comment on the pull request instead. The title is never changed. The ticket carries one comment saying which happened, with the forge's reason where there was one, or that the pull request could not be linked. Linking never delays the move to review. A runner that restarts forgets a link it still owed.

**What arrives with a Hatch-made pull request.** A pull request another Hatch opened carries its issue's whole chain in its body. The filer reads it and stands the epic and story above the pull request in review as real issues, each marked a contribution with its origin and no pull request of its own, with the pull request's own ticket under the nearest. [The mirrored tree](issues#the-mirrored-tree) says how the chain is read, how a type is folded, and what a body it cannot read does; [Contribution](issues#contribution) says what the record holds.

**How it is approved at the epic level.** A person reads the epic, not each diff, and pre-approves the mirrored epic once. Nothing else is a person's move after that. Each contribution under it that is clean against the trunk and green is carried into the column that merges pull requests by the approve hop, [the merge train](#the-merge-train) merges it, and the epic is closed by the close hop once every child is done. A child that is red or conflicted is not carried: it waits, and the epic stays open behind it while the others merge. [The lifecycle of a ticket](the-lifecycle-of-a-ticket) lists the hops, and [letting the loop merge for you](letting-the-loop-merge-for-you) covers pre-approval itself.

**A member's own pull request.** A project member can have a forge account and a switch recorded on them ([people, roles and keys](people-roles-and-keys)). When a pull request opened under that account is filed and the switch is on, the ticket is filed pre-approved for that member, with no person pressing anything: once it is in review, clean against the trunk and green, the approve hop carries it into the column that merges pull requests and the merge train merges it. The ticket's contribution line and the filer's line both say `pre-approved for` and the member's name. It happens only when the runner's key belongs to an owner or approver of the project (or the project has no owner, or the wall is down); where it does not, the pull request is filed as any other and the ticket carries one comment saying why. A ticket that already has a level of its own is left alone, and so is a pull request from anyone whose account is not recorded, or whose switch is off.

**What holds by default.** A runner does not push to somebody else's branch. A pull request filed pre-approved for a member is the exception: a runner fixes its conflicts and its build whatever the setting below says, because the ticket carries a person's approval already. A contribution whose branch conflicts with the trunk or whose build failed is left in review for a person, and is listed under **Contributions runners will not work** in the attention panel ([watching the loop](watching-the-loop)). The project's **Runners work contributions** setting, off until an owner turns it on, lets a runner resolve the conflicts and fix the build on such a branch instead. Moving a contribution into the column that merges pull requests asks first in the browser, and `hatch move` refuses it without `--contribution`: merging it merges someone else's branch.

`docs/hatch.md` carries the same shape for the code's side: "Contribution" under the domain model, and "The approval column".

## Landing on the trunk

A project's landing setting — an owner's choice, on **Manage → Projects** — can read *on the trunk* instead of *by pull request*. A ticket in such a project never carries a pull request: review is still where its branch stops being a session's own, but there is no column to merge it into and nothing for the train to read. If a pull request is recorded on one anyway, that ticket goes back under the pull-request rules above.

A session in such a project pushes its branch's commit onto the trunk directly, and then records where that landed in place of opening a pull request: `hatch landed <key> [<sha>] [--repo <path>]` writes the sha, the trunk ref and the repository the work reached it in. [`hatch landed`](cli-reference#landed) has the command in full.

The two checks above are about a branch, and a landing has none, so the question changes: it is about the trunk itself. Once a runner has confirmed the commit's sha is on the trunk, what is judged is whether the trunk's own build passes there — read off whatever commit currently holds the trunk's tip, not the sha that first landed. A commit that landed clean and was later followed by a broken one therefore reads as held until the trunk is green again, and nothing says which commit broke it. A trunk build that read no checks at all settles after the same settle window the merge section names: it holds where the project requires checks, and lands where it does not.

When the trunk's build fails, a project can file a bug for it. The project's owner chooses, beside the bug's priority, pre-approval and column, which **Model** and **Effort** it runs on; unset, that is `fable` at `max`, because finding why a trunk build broke is the hardest bug there is. The bug asks for the cause, the evidence for it, a fix for that cause, and whether the same mistake was seen before. Where it was, the fix also adds something that keeps it out; a first-time cause needs nothing more. A stopgap is either a fix that only hides the failure — raising a limit or timeout, adding a retry, or skipping a test — or a fix for one more case of a repeated cause with nothing that keeps it out. It is allowed only with an issue filed for what is left to do at the same priority, then marked with `hatch stopgap` so a person approves it. Where the board refuses the cause link because the priorities differ, the mark goes without `--cause` and names the issue in its reason.

There is no pull request to merge, so nothing merges it. The ticket is carried straight into its project's first terminal column the moment the trunk holds the commit and the trunk's build there passes, with nobody pressing anything — the same kind of automatic step a merged pull request takes elsewhere. A comment on the ticket says so, naming the trunk and the sha.
