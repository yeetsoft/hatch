---
title: What a session is told
section: Running agents
order: 40
summary: The prompt a session is handed, section by section - what each part is for and when it appears - and how the agent CLI is started around it.
---

Every increment's prompt is the **playbook** matched for that column move and
issue type ([playbooks](playbooks)), then a run of sections the runner writes
from the board: the ticket, where the tree stands, what has already been
decided, how to reach Hatch, and where to stop. A session needs nothing it was
not told, because it starts with no memory of the board and nobody to ask. The
playbook text comes first, above a `---` rule; everything under the rule is
the runner's.

To read a real one, run `hatch work AER-12 --dry-run`: it composes the prompt
for that ticket, prints it and exits, claiming nothing and spawning nothing
([one increment and the loop](one-increment-and-the-loop)).

## The prompt, section by section

Each heading below is the heading the prompt itself uses, in the order the
runner writes them. Only some appear on any one prompt; each says when.

### The ticket

Always. The key, the type and the title; the move, which reads as an advance
from one column to another, as resolving conflicts with the trunk, or as fixing
a failing build; the parent and the ready and due dates, where the ticket has
them; and then the brief.

The brief is the ticket's Specification where it has one, and its description
where it has none. A ticket with no Specification gets the prompt it always
did. Where there is one, two lines stand above it:

- A line saying whose text it is: `The ticket's Specification, written by a
  session:` where a session last wrote it, `The ticket's Specification, last
  edited by a person:` where a person did, and `The ticket's Specification:`
  where the board names no writer.
- A line saying the person's own description is on the ticket too, and that
  `hatch show KEY` prints both.

The person's description does not ride along in the prompt. The brief limit
bounds what a prompt carries, and two texts would let one ticket cost twice what
the limit allows; a session that needs the person's words runs `hatch show`.
A ticket with no brief at all prints `_No brief. That is itself worth noting on
the ticket._` where the text would be. Where a move has a size limit, a section
says the next increment reads a brief of at most that many characters, and that
the board sends a longer brief back for another analysis session.

### What was split off

Only where work left this ticket in a [split](issues#splitting-an-epic): the
`splitOff` of `GET /api/issues/{key}/work`. It stands straight after the brief,
which may still ask for what left.

It says the work is not missing: a criterion met only by a moved ticket does not
count as missing, the work is not filed again, and the verdict names it as moved
to the new epic. Then each split, oldest first, gives its date, the new epic,
what the work waits for and the tickets that moved. A moved ticket in a project
the caller cannot see is only counted, and one that has moved back under this
ticket is left out. On a story whose tasks share its branch, it names the moved
tasks that had begun there: any commits pushed there stay and ship with this
story's pull request.

Where the ticket was [cut in two](issues#cutting-one-ticket-in-two), the section
also says a moved criterion is no longer the ticket's: it is not built, not
counted as missing and not filed again. The cut's entry gives its date, the new
half and what that waits for, then the criteria that moved in their own words,
in place of a list of moved tickets. Where code was left on the branch, it says
which, and that it stays unless it is broken or unsafe. A review of the ticket is
told the same.

Every session on the ticket is told this, a breakdown sent back included. The
new epic's and a second story's sessions are not, and neither is a ticket that
was never split.

### Principles

Only when the dispatch has an ambition above it, at any depth, and that
ambition has at least one principle. It comes straight after the
description, or after [what was split off](#what-was-split-off) where there is
some, ahead of every other section. It opens by naming the ambition by its key and
title and saying every session working under it holds to these principles, and
then lists one bullet per principle, as the ambition's own description wrote
them under its `## Principles` heading.

### The description has changed

Only when the person has edited the description since the Specification was
written from it. The board sends the text the Specification was written from;
the prompt compares it with the description as it now reads, word by word, and
prints the section only where the two hold different words. A change in spacing
alone, or a `\r\n` against a `\n`, is no change, and a board that sends no
record prints no section. It comes straight after the principles, ahead of every
other section.

A person who changes the description of a ticket with work under it, and sends
the ticket back to be broken down again, gets the breakdown session next: work
under it waits until the revised ticket is moved on, so nothing is built from
the old Specification in the meantime. See [Its children](#its-children).

The stock breakdown rows carry the words on what to do with the children, above
the rule, so a session sent back to a ticket with work under it is told in one
place what changed, what its row says to do about the children, and where each
child stands (see [Its children](#its-children)). A person sends a ticket back
by moving it to the column where tickets are broken down; [Changing your mind
part-way](issues#changing-your-mind-part-way) says what then happens.

It says the person's description has changed since the Specification above was
written from it, and how to read the marks: a word marked `[-like this-]` was
taken out, a word marked `{+like this+}` was put in, and a line such as
`... 4 unchanged lines left out ...` stands for lines that did not change.
Three unchanged lines are kept on each side of a change. The change itself
follows in a fence longer than any run of backticks inside it. A description
edited several times shows as one change, from the recorded text to the text as
it now reads. The section ends by telling the session to bring the Specification
in line with the description as it now reads, that `hatch show KEY` prints the
description whole, and to ask with `hatch ask` and stop where the change
contradicts something the Specification records as decided.

The change is capped at 40 KB. Past the cap the section prints the lines that
fit, says how many it left out, and says that `hatch api GET
'/api/issues/KEY/events?kind=redescribed&text=full'` holds every version of the
description, newest first, a hundred to a page, and to pass the last `id` as
`before` to read the next page.

### A person edited the Specification

Only when a person has edited the Specification since a session last wrote it.
The board sends the Specification as that session wrote it, and only where a
person made the edit, so a session's own writing is never shown as a person's.
The prompt compares it with the Specification as it now reads, word by word, and
prints the section only where the two hold different words. A change in spacing
alone is no change, and a board that sends no record prints no section. It comes
straight after the changed description where one prints, and straight after the
principles where it does not, ahead of every other section.

It says a person has edited the Specification above since a session last wrote
it, and how to read the marks, in the same words the changed description uses,
since that section may not be there. The edit follows in a fence longer than any
run of backticks inside it, from the Specification as a session last wrote it to
the Specification as it now reads. The section ends with three instructions:

- Keep their change. A rewrite of the Specification carries it through, and does
  not put back what they took out.
- The change may also hold a note a later session added, or a link to an
  attached file. Keep those too.
- Where their change and the changed description disagree, ask with `hatch ask`
  and stop.

The change is capped at 40 KB, counted on its own: a changed description at its
cap does not shorten it, nor the reverse. Past the cap the section prints the
lines that fit, says how many it left out, and says that `hatch api GET
'/api/issues/KEY/events?kind=respecified&text=full'` holds every version of the
Specification, newest first, a hundred to a page, and to pass the last `id` as
`before` to read the next page. The line above
the brief, "The ticket's Specification, last edited by a person:", stays as it
is.

### The question to answer

Only when the dispatch is an answering one: an ambition sent to answer an open
`build` or `merge` question beneath it
([what a session may answer](questions-and-decisions#what-a-session-may-answer)).
It comes after the principles, after the changed description and after the
edited Specification where either prints, ahead of the repositories. It names the
question's issue by key and title, as a link where the ambition's own link can
be used to make one and as the bare key where it cannot, and says who asked the
question and when. Then it gives the question as it was asked and every option
it offered, numbered, with the recommended one marked and each one's detail
under it. It ends with the level in one sentence: at `build`, the work built
past the question is built but not merged until the question is answered; at
`merge`, it is merged, and a person looks over the answer after.

### The design to leave

Only when the dispatch is a design one: a ticket marked for design, in the
column where the row that designs stands, before its design is done
([designing a ticket](issues#design)). There is no section of its
own ahead of the repositories; what it adds is in three places further down. In
*Reaching Hatch* it lists `hatch designed <key>` and `hatch attachment add <file>
--issue <key>`. *No pull request from this row* says the design goes on the
ticket, in its Specification or as an attachment, and not in a commit, and that
no branch is cut and `hatch pr` is not run. *Where this increment ends* says the
ticket stays in its column, that the session ends with `hatch designed <key>`
once the design is on the ticket and no question about it is open, and that
otherwise it asks and stops. It names no move and no pull request.

The sentence in *Reaching Hatch* about claiming being the marker, and the ticket
moving once at the end, is left out, since a design session moves nothing.

A session that records `designed` and leaves the ticket where it stands is not a
stall, and its claim is released as worked.

### Split this ticket

Only when the dispatch is a split one: a ticket a person marked to be split,
sent to the row that splits. The section says who marked it, when, and the
question it was marked at, in the question's own words; it names "a person"
where the board did not say who. It then says what the session is for: to split
the ticket where that question falls, or to say why it will not. It lists the
calls, `hatch split <key> --plan`, `--waits-for` or `--question` for a split, a
cut of one ticket in two, and `hatch split <key> --not-alone "why"` to decline.
[`hatch split`](cli-reference#split) has the flags.

*No pull request from this row* says there is nothing to push, so no branch is
cut and `hatch pr` is not run. The sentence in *Reaching Hatch* about claiming
being the marker is left out, as is `hatch start`. *Where this increment ends*
says the ticket stays in its column, and that the session ends by splitting it
or declining with a reason; where a decision is not its own it asks with
`hatch ask <key> --reason <why>` and stops. It names no move and no pull
request.

A session that splits, or declines, is not a stall, and its claim is released
as worked. One that does neither is a stall.

### The change to work out

Only when the dispatch carries a change: an ambition whose capabilities were
added to, edited or removed, sent to work out what that means for the epics
beneath it. It stands where the question to answer stands, straight after the
principles and ahead of the repositories, and never beside it. It opens with a
sentence saying why the session is there, then one block for each thing that
changed. A capability is named by its position, or by `#` and its id where it
has none now.

- `added capability 3:` and the new words, with `how to tell:` under them where
  there is one.
- `changed capability 3:` with `was:` and `now:` under it, the words before and
  after. `how to tell was:` and `how to tell now:` follow only when the two
  differ.
- `removed capability 3:` and the words it had.

Line endings in any of them are folded to spaces. Then comes the list of epics
to weigh, one line each: a link built the way the question's link is, and the
bare key where it cannot be, then the title, the column in brackets, and the
positions of the capabilities the epic serves, or `serves no capability`.

### Capabilities this epic serves

Only when an epic with every story finished is moving into the review column,
and it serves at least one capability: the ambition's or the project's own loose
ones. It says every story under the epic is finished, and asks for a verdict on
each capability against the trunk's tip, not the branch, recorded with `hatch
capability judge <id> holds|does_not_hold|cannot_tell --looked-at "..." --sha
<trunk sha>`. Then it asks for the verdicts to be said in the comment on the
epic. Each capability is a bullet, `- #41 Short name (holds)`, with `statement:`
and `how to tell:` under it; the state is the newest verdict's word, or
`not_checked`. Every field is folded to one line, so a capability cannot open a
heading or a code fence in the prompt. An epic that serves none carries no
section. It follows *Said to you since the last session* and comes before
*Known failures on this project*.

### What you were given

Only on a shaping dispatch: a draft ambition sent to the row that shapes it. It
stands after the principles and the change to work out, and ahead of the
repositories. It says what the person gave the draft, read when the dispatch is
built and stored nowhere.

Each dream recorded on the draft, newest first, as `Dream <id>` with
`(source: ...)` where it has one, and its words in full, each line quoted
with `> `. With no dreams it is one line: the person recorded none on this
draft. The same field, `shaping.dreams`, is on the `GET /work/{key}` answer. The
files the draft links are not here: they have their own section, below, as on
every other dispatch.

### The files the ticket links

On any dispatch that spawns a session, when the ticket's description or its
Specification links a file through `/api/attachments/{id}` or `/api/images/{id}`.
A ticket linking nothing has no section, and a hop carries none. It stands after
*What you were given* where there is one, and ahead of the repositories. A
shaping prompt lists each file here once, and nowhere else.

Each file is a line, in the order the links first appear and once each, with the
description's links before any the Specification adds: its name, its content
type and its size in bytes, then the command that fetches it,
`hatch attachment get <id>`. A link to a file that is no longer stored is listed
by its id as deleted, with no command, and the session is told to say so on the
ticket and not describe it.

It then says how to read a file, one paragraph for each kind that is listed. An
image: fetch it and open it with the file-reading tool. A video: the session may
not be able to open one, so it tries what the machine has for pulling still
frames out of it. Where nothing can, it writes in the Specification that the video
was not read, and asks the person what it shows with `hatch ask`, giving `--reason person-only`. Any other
file: open it if it is text, and say it was not read if it is not. The section
ends by saying never to describe a file the session did not open.

The list is `files` on the `GET /work/{key}` answer, read when the dispatch is
built and stored nowhere.

### Where this ticket came from

On any dispatch that spawns a session, when the ticket was filed from chat: by a
mention, an emoji, a project button, the `/hatch` command, a channel that files
every message, or a direct message. A ticket filed any other way has no section,
and a hop carries none. It stands after *The files the ticket links*
where there is one, and ahead of *How long the brief may be*.

It names the service and the channel. Where there is no channel name, as in a
direct message or a group direct message, it says so instead. It says the description is a chat message as it was posted,
with its thread where there was one, and not a written request. Whoever filed the
ticket may not be who wrote it. What Hatch works out goes in the Specification,
and the description stays the person's.

The origin is `chatOrigin` on the `GET /work/{key}` answer. It is kept on the
ticket when it is filed, with the channel's name as it read then. A ticket filed
before Hatch kept it has no section.

### The area and level this ticket was filed for

On any dispatch that spawns a session, when a [climb](readiness) filed the ticket
for a level of an area. A ticket no climb filed has no section, and a hop carries
none. It stands after *Where this ticket came from* where there is one, and ahead
of *How long the brief may be*.

It names the area and the level, then says what the level means and gives the
level's brief, as the project's ladder reads now. A level the ladder says nothing
of has the house's meaning and no brief. Where the ticket's Specification still
holds the brief word for word, the section does not repeat it, and says the brief
is in the Specification. The brief is otherwise quoted, line by line.

It is `climb` on the `GET /work/{key}` answer, read when the dispatch is built.
Nothing is copied onto the ticket, so a renamed area is named as it reads now, and
lowering or clearing the area's goal changes nothing.

### Repositories

When the dispatch has any. A line for each repository the ticket's project
binds: the checkout's path, its remote, and `(primary)` on the one the session
starts in. A repository with no checkout on this machine says so instead of a
path.

### This ticket fixes the trunk

On a dispatch for the ticket the board names as the fix for a failing trunk - one
filed from the failure, or one elected or ticked to it. For each such trunk: the
trunk and its repository, the sha it fails at, since when, and each failing check
with its link. Then the same ask a filed trunk bug carries in its Specification:
find the cause, show the evidence, fix that cause rather than hide it, say
whether it was seen before and, where it was, add what keeps it out. A first-time
cause needs nothing more. A failing trunk some other ticket fixes is not here.

The section is built from `trunkOutages` on the `GET /work/{key}` answer, so it
stays current as the trunk moves to a new sha. While the ticket is the named fix,
the session also runs on the project's trunk-bug model and effort, unless the
ticket has its own; once the trunk passes the section goes and the playbook's
values come back.

### The trunk is failing

On a dispatch that writes code, where a trunk of the project's repositories
fails and the ticket is not the one fixing it. One bullet for each such trunk:
the trunk and its repository, the sha it fails at, the checks, and `fixed by
<KEY>` or `nobody is fixing it`. The checks are those failing at the sha joined
with every one that has failed since the outage began, sorted and without
repeats - the same set review compares a branch's failing checks against. Every
name is folded to one line.

Where a trunk names a fixing issue, the section says, for that trunk's checks
alone: do not fix that failure on this branch; a check that fails for the trunk's
reason is a check that cannot run here, so do your own work, push, open the pull
request and move the ticket as the playbook says; say in the ticket comment which
check was left red and which issue is fixing it; the board holds the ticket in
review until the trunk passes; a failure of any other check is the session's own.
It overrides *green before pushed* for those checks alone. Where nobody is fixing
a trunk, the section says so, and the playbook's rule stands. A review item sent
to fix a check the trunk passes gets the same section.

A check's prompt, one denied git writes, and a shaping session get neither this
section nor the standing line under *Reaching Hatch*. A ticket that fixes a trunk
has *This ticket fixes the trunk* for that trunk instead. It is built from
`trunkOutages`, comes after *This ticket fixes the trunk* and before *Reaching
Hatch*, and is absent where no trunk is failing.

### The conflict

On a conflict dispatch, where the ticket's pull request no longer merges with
the trunk. The branch and the trunk with both shas, and the files that
conflict. It says what the conflict is and leaves what to do about it to the
playbook.

### The failing build

On a build dispatch, where the pull request's checks failed. For each
repository, the branch and the sha, then each failing check with its link and
the lines of its log that lead up to the failure. That is what makes a failure
fixable when it does not reproduce on this machine. The logs share a cap of
40 KB; past it a check's log is left out, with the command that prints it.

### The last check

When a check in the ticket's history failed and this dispatch is the
implementation column picking it back up. The check's findings, fenced, under
the same 40 KB cap.

### The branch

When the runner has entered, or decided not to enter, a branch. It opens by
saying it **overrides** whatever the playbook says about which branch to start
from or whether to cut one: a stock playbook still tells a session to cut a
branch from the trunk, and this is the correction. Then one line per
repository, in whichever of these states the tree is in:

- **One branch, entered.** The session is on origin's branch for this ticket,
  with how far ahead of the trunk it is. The trunk has been merged into it, and
  the section says what came of that: nothing to merge, a clean merge that is
  committed and not pushed, or a merge **left in progress with conflicts**,
  with the files named, to be resolved and committed before anything else. If
  this machine's copy was ahead of origin's, or had diverged, that is said too.
  Continue on it, and push to it. Where origin had other unmerged branches and
  this one holds every commit of theirs, the section names them and says not to
  push to them. If the recorded pull request is on one of them, it says to open
  one from this branch with `hatch pr`.
- **No branch.** The tree is on the trunk at origin's tip, with a name to cut.
  Cut it, push as the work goes, and open a pull request before the increment
  ends.
- **Already merged.** The branch for this ticket has already merged into the
  trunk. The tree is on the trunk, with a new name to cut.
- **Several.** Origin holds unmerged branches for the ticket that have
  diverged, so none holds the others. The
  tree is on the trunk, and the answer under *Decisions already made* says
  which to use.
- **A shared story's branch.** A task of a one-pull-request story works on the
  story's branch, not one named for itself. It pushes there and opens no pull
  request; the story's closeout does.
- **A project that lands on the trunk.** The tree is on the trunk at origin's
  tip: commit there and cut nothing.
- **The runner could not enter it.** The tree is on the trunk and the section
  says what went wrong.

What the runner does to a checkout, and why, is
[one increment and the loop](one-increment-and-the-loop#what-it-does-to-your-checkout).

The section may end with **one short paragraph about signing a commit**. The
runner has asked git whether it can sign in this checkout (see [signing
commits](the-runner#signing-commits)), and the paragraph says what to do about
the answer. Every row ends in something to do and none in a question, since
nobody is there to answer one:

- **Git cannot sign here, and the project allows unsigned commits.** Commits
  here are unsigned. Commit as usual, say "committed unsigned" in the closing
  comment, and do not ask. Where git is older than 2.31 it takes no override
  from the environment, so the paragraph gives the session the two settings to
  pass itself, as `git -c commit.gpgsign=false -c tag.gpgsign=false commit`.
- **Git signs here, and the project allows unsigned commits.** If a commit
  still cannot be signed, make it with `--no-gpg-sign`, say so in the closing
  comment, and do not ask.
- **The project allows only signed commits.** Never commit unsigned. If a
  commit cannot be signed, leave the work uncommitted, say so in a comment on
  the ticket, and stop. Do not ask.
- **Git is not set to sign, and the project allows unsigned commits.** Nothing
  is added.

A row whose playbook denies git writes makes no commit and gets no paragraph.
`work --dry-run` prints it too.

### Changed since this brief

Only when it has something to say, and only for an increment that moves the
ticket along - not a conflict or a build fix. A brief can go stale while it
waits, so for each repository path the brief names in backticks (a span such
as `` `.hatch/dependencies.json` `` or `` `src/Cli/Prompt.cs:40` ``; a word
like `hatch ask` or `true` is not a path and is ignored) this lists the commits
that landed on the trunk to that path since the brief was last set, newest
first: short sha, date, subject and body. At most 5 commits are shown per path
and 10 paths, and a path nothing touched adds nothing.

The section says plainly that the brief predates those commits, so a change it
asks for that undoes one of them is a question for the operator
(`hatch ask`), not an instruction to follow. The paths are read from the text
handed over as the brief. Its date is the last time that text was written: the
last `respecified` event where the brief is the Specification, otherwise the
last description edit, or the ticket's creation if it was never edited; a move
between columns does not change it. Where the board's events cannot be read, there is
no section rather than a guess.

### While it was parked

Only on the first session on a ticket after its pause is lifted. Commits show
none of an environment taken down, an account closed or a decision made
elsewhere while a ticket was parked, so the session is told it was parked. The
pause may be the ticket's own, one above it or its project's.

It says when and for how long, in UTC dates. Where the ticket, or one above it,
waited for a question, it gives the nearest such question and who gave each
answer, or says that it is still open, or where it is asked now if it was set
aside. A question on a ticket the caller cannot see is only said to exist. It
ends by asking the session to check the Specification against the trunk - the
files, routes, environments and accounts it names - before writing any code, or
before planning from it where the session writes none.

A pause shorter than a day is left out unless there was a question. The section
is gone once any session has claimed the ticket since the pause ended, even one
that failed before it started. `work --dry-run` claims nothing, so it shows it.
A hop spawns no session and carries none.

### Its children

When the ticket has any. Each child's key, type, title and the column it is in
now, so a session working an epic or a story sees where its parts stand
without asking the board.

A ticket a person sent back to be broken down again, by moving it to the column
where tickets are broken down, with work under it, is the work a session gets
next; its children are not handed out. Each reads as waiting on that ticket, at
any depth, until it is moved back to the column that feeds implementation. A
child a session already holds keeps its claim and finishes its increment. A child
the session has asked about, to shelve it or keep it, waits for the person's
answer as well. See [Changing your mind part-way](issues#changing-your-mind-part-way).

### This ticket was let go

When one or more increments in a row ended on this ticket without moving it,
and were let go quietly rather than flagged. The comments say why and what each
left behind. A session is told to read them and continue that work, not start
over.

### This ticket stalled

When a person, or the board itself, marked the ticket stalled directly. It
carries the reason that was given, and says once whether it has stalled once or
several times in a row. It stands in for a question and an answer nobody typed
into the comment thread.

### This ticket was sent back

When the brief was over the playbook's size limit for a move and the ticket was
sent back unanalysed. A ticket that can take children is told to cut the work
into child tasks, or child work tickets under a work ticket, each under the
limit. One that cannot is told to write the Specification as the slice it keeps
and file the excess as new tasks under the same parent, and that the limit
measures the Specification where there is one, so a short one brings it under
and the description is left alone.

These three sections are independent: each appears under its own trigger, and a
ticket can carry any of them, or none.

### Decisions already made

When questions on the ticket have been answered ([questions and
decisions](questions-and-decisions)). Each question with each answer and who
gave it, introduced as settled. The one thing a session must not do is reopen a
question somebody has already answered, so the answers are carried here rather
than left for it to find in the thread.

### Open questions you may build past

When a question is open on the ticket or on one above it, is at the `build` or
`merge` level, and has a recommended option ([questions and
decisions](questions-and-decisions)). Each one says who asked it and on which
ticket, the question, the recommended option with its detail, and the level
with one sentence on what it means for this session. At `build`: build on the
recommendation; the pull request waits in review until a person answers. At
`merge`: build on it; it merges, and a person looks over the answer after.
Where the board [settled the question](questions-and-decisions#when-a-question-waits-too-long)
on the fallback because the recommendation needed a person, the session also
reads *Going ahead on* with that option and its detail, and is told to build on
it, not on the recommendation, and why.
Then the session is told never to answer one of these and never to ask it
again. A `hold` question never appears here: nothing is dispatched past it.

The closing instructions add a paragraph asking the session to name each
question it built past, by key and the option it built on, in its comment on the
ticket and in the work-log summary, so the look back has something to read.
With no such question, neither the section nor the paragraph is written.

### Said to you since the last session

When a person left the agent a message while no session was running on the
ticket. A message sent mid-run reaches that run another way; one nothing read
is carried here instead, so it is neither lost nor delivered twice. Each says
who sent it and when, and asks the session to say on the ticket if it changes
its plan.

### Known failures on this project

When the ticket's project has active known failures: checks that were
confirmed as already failing on the trunk before any change, and so are not
caused by one. Each is a bullet: its id and name, `where:` when it applies only
somewhere, when and by whom it was last confirmed, a summary, and the evidence.
Every field is folded to one line, so a record cannot open a heading or a code
fence in the prompt. The section tells the session to cite a record that has the
same name and look in its ticket comment as `known failure #<id>` and not
diagnose it again, and to treat one that differs as a new failure that is its
own. It also says to retire a record the change fixes and to record a new one no
change caused, with `hatch known-failure`. A project with none carries no
section. It follows *Said to you since the last session* and comes before
*Reaching Hatch*.

### Reaching Hatch

Always. The `hatch` commands a session makes, to be run from the repository
root: `comments`, `start`, `move`, `comment`, `ask`, `recuse`, `install`, `depends`, `dangerous`, `known-failure`, `trunk`, and `api` for
everything else. The key is already in the environment, and the brief above is already
current, so there is no `show`: the prompt says `hatch show` would only print it
again. Where the brief is the Specification that sentence is left off, because
`hatch show` prints the person's description beside it. Two things change it:

- On a check's column, `hatch verdict` stands where `start` and `move` would,
  because a check ends with a verdict, not a move.
- With several repositories in play, it names which checkout is the root.
- `start` is printed only on the increment bound for the implementation
  column. On any other, the section says the claim is the marker and the ticket
  moves once, at the end.
- Beside the paragraph on filing through `api`, a sentence says that work which
  cannot start until another issue lands is declared with `hatch depends`, one
  call per edge, because filing issues in order does not order them.
- On an increment that writes code, a `hatch trunk` line follows the `known-failure` one: the
  trunk's builds, and who is fixing a failure. A paragraph after the block says to run it
  before fixing a failure the session's change did not cause; where it names an issue, to
  leave the failure to that issue; and where the trunk's build is still running, to ask
  again in a few minutes before starting a fix. A check's prompt, one denied git writes and
  a shaping session carry neither. The line names the project key where it is known.
- On a check's prompt, the `hatch dangerous`, `hatch known-failure` and `hatch depends` lines and the
  sentences on them are absent: a check records a verdict and does not flag or
  file work.
- `recuse` is the way out when the session finds the work is one this runner
  cannot do: it omits this runner from the ticket with a reason, and the loop
  moves on without a stall (see [Stalls](one-increment-and-the-loop#stalls)).
  A check's prompt carries it too.
- `install` puts a missing tool on this machine with no administrator. A
  session tries it before it recuses for a tool the runner lacks.

Every prompt, a check's included, also says that the description is the person's
and that the API refuses a key's change to it, so the session writes the
Specification instead. This holds whatever the playbook row says: a row a person
edited, or one in a repository's [playbook file](playbooks#the-matrix),
may still say to rewrite the description. A session whose row said so is asked to
say so in its comment, so the operator knows which row to bring up to date. The
prompt says it because the prompt is the one text every runner on this build
carries.

Straight after it, every prompt names the [title level](issues#title-level) of the
ticket in hand and what it allows. At `rewrite`, the session may give the ticket a
new title. At `tidy`, it may fix spelling, grammar and length, and the title must
stay recognisably as written. At `locked`, it changes nothing, and the API refuses a
key's retitle. A line follows saying the level holds whatever the playbook above
says, since a row a person edited may still ask for something else. Where the title
is a stand-in the board made up and the level is not `locked`, one more sentence says
so and that the session may replace it; at `locked` nothing is said about a stand-in.
The words speak of the ticket in hand, and the next section, on how a ticket
should read, still speaks of what a session files. Against a board that sends no
level, the prompt has no line about the title.

Every prompt but a check's also says whether the issue's project lets a session
pick models. Where it does, the line names `hatch pick <key> --planning|--coding
<model>[:<effort>]` and says a key only sets or lowers one. Where it does not,
the line says to send no pick. The rows that
[make picks](playbooks#the-picks-a-session-makes) read this line. Against a board
that does not say, the prompt has no line about picks.

### How it should read

Always, on every prompt, whatever the playbook row says. It states how a
title, a summary, a comment and a work-log title should read, in no more than
15 lines. It sits after *Reaching Hatch* and before the pull request or landing
section, so the rule about writing comes before the rules about pushing. The
rules are the ones in [how a ticket reads](issues#how-a-ticket-reads), quoted
shorter.

### Landing on the trunk

For a project that lands work straight on the trunk, in place of a pull request
section ([review, pull requests and the merge
train](review-pull-requests-and-the-merge-train)). There is no pull request:
merge the trunk in, never rebase, push, never force, and record the landing
with `hatch landed`. The increment is not done until it is recorded.

When the trunk's own copy of `.hatch/README.md` is missing or older than the
one this build ships, the section also asks the session to run `hatch readme
--file` before its last commit, and to commit the file in that same commit if
it printed `written` - never on its own. It is left out when the trunk's copy
is current, newer, or not a file Hatch wrote. It is asked for, not guaranteed:
a session that skips it is asked again the next time (see [the readme file](the-runner#the-readme-file)).

### Opening a pull request

Where the work goes to review on a branch. It gives the title form (the key,
then the subject as an area and a sentence) and the exact first line of the
description, a link to the ticket, and ends with the `hatch pr KEY --title ...
--body-file ...` call that opens the pull request and records it on the ticket,
which also writes the ticket's chain into the pull request's body. It says the
branch is pushed first, and that when the answer is that the pull request is
written and waits, the forge could not open it from there and a runner that can
will: the session carries on, moves the ticket and asks nothing. A pull request
opened another way is recorded with `hatch pr KEY <url>`. For a ticket whose tasks do not share a branch it adds that the
pull request is recorded on the session's own ticket, and that a plan written
on the ticket naming another ticket for it, a parent story for instance, does
not redirect that. In a one-pull-request story it adds that the closeout
increment, once the tasks are all pushed, opens the one pull request for all of
them.

### No pull request from this ticket

For a task on a shared story branch, in place of the pull request section.
Push to the branch and move the ticket on: it waits, with nothing of its own to
merge, until the story's pull request does.

Exactly one of *Landing on the trunk*, *Opening a pull request* and *No pull
request from this ticket* appears, always.

### When you cannot decide

Always. It opens with what the session decides for itself, because an open
question stops the ticket until a person answers. The session asks only when
the brief, the answers on the ticket and the repository leave a call open, and
one of five reasons holds, which it gives as `--reason`: `user-sees` (a user sees
it), `money`, `privacy-law`, `hard-to-undo` (once merged) or `person-only` (a
device check, a secret, shelving a ticket). Where none fits, the decision is its
own: it takes the option it would recommend and says which and why in its comment.
`hatch ask` refuses a call with no reason, and says the same. It decides the rest - how the work is
built, an internal name, a time limit, which branch, a small breakage met on
the way - and puts the decision and its reason in one line of its comment, for
a reviewer to overturn if they disagree.

It never asks for more than an earlier answer gave, such as a device's name
after an answer of `passes`: it writes what is recorded. It never asks whether
to wait for a person when the work can carry on without what they would add:
it carries on and says what was left out, unless the work would be wrong
without it. Outside a check it never asks whether to wait for another ticket,
since `hatch depends` says that, and where part of the work needs a key, site,
file or device only another runner or a person has, it lands the rest and files that part as
a task, or a work ticket where the ticket is one, unless that part is the point
of the ticket. It is human work where only a person can do it, and it is filed
even where the Specification says to ask. A check files and orders nothing, so
it is not told those two.

A session on a ticket that takes a cut is also told when to split and when to
ask. It asks when a person could settle the call from the Ballot. It splits when
the answer needs something outside the board, or a person said "not now", and
the rest is worth landing alone; where nothing would be, it asks. Work that is
only large is filed as tasks. A ticket with nothing under it is told both forms:
moving a blocked ticket under an epic whole, and cutting part of this one, with
`hatch split <key> --plan` and `hatch split -h`. A ticket with children is told
only the first, since a cut is refused on it. A check, and a session that
answers a question, works out a change, shapes an ambition or designs, is told
nothing about splitting. See [`split`](cli-reference#split).

Some things are not the session's to choose, and it is told not to
guess. It asks with `hatch ask`, naming the choices: `--recommend` for the one
it would take, `--option` for each alternative, `--reason` for why the call is a
person's, one call for each question.
Then it stops. An open question blocks the ticket from being dispatched at all,
and the open tickets beneath it with it (an ambition's question holds only what
beneath it is flagged dangerous), so nothing more is spawned at them until someone answers ([questions and
decisions](questions-and-decisions)). What the repository can answer, the
session answers by reading it.

With every recommendation it is also told to say how hard that recommendation is
to undo, with `--undo`: `easy` is "a person could reverse it in one change, and
nothing outside the repository is touched", and `hard` is anything else. Where
taking the recommendation needs a person to do something - run a command by
hand, make a secret, name the phones, sign in somewhere - it gives `--chore`,
and then names the option that goes on without a person with `--fallback`, or
says in the question that there is none. A fallback needs `--chore` and is never
the recommended option. The example `hatch ask` in the section carries the
flags.

A tool or a sign-in this runner lacks is not a decision, so the session is told
not to ask about it. Where *Opening a pull request* is in the prompt, it is told
to use `hatch pr` with a title and a body: where this runner cannot open the
pull request, the text is left on the ticket and another runner opens it. Where
the work itself needs a tool this runner lacks, it is told to try `hatch
install <id>@<version>` first, with the id and the version the repository
wants - read from `.hatch/dependencies.json` on the trunk, or from
`global.json` for a .NET pin - and carry on. It recuses only where `install`
refuses, quoting the sentence it printed; a reason is at most 200 characters,
so the quote is trimmed to fit. Where the work needs something else this
runner lacks, it uses `hatch recuse` with the reason. `hatch ask` stays for a
choice between named things.

The same section tells it to end a process that hung by the id of the one it
started: `taskkill /F /PID` on Windows, `kill` elsewhere. It is never to end
every process with a program's name, as `taskkill /IM`, `pkill` and `killall`
do, since that ends the operator's own windows and programs too. A check is
told the same, since a check runs commands too.

It also tells a session that starts a browser by hand, not through a test
driver or `hatch render`, to pass `--use-mock-keychain` so macOS does not ask
for the login keychain password, and to close the browser when the check ends,
even when the check fails.

### This ticket is express

Only on an express ticket ([issues](issues) has the levels). The loop carries
it on past any column marked *Express skips* with no session and no spend, and
an unanswered question is what stops that.

### This ticket is pre-approved

Only on a pre-approved ticket. Past what express does, once the ticket is in
review with a green, current pull request recorded, the loop merges it with
nobody reading the diff first. So the session is told to read its own diff
before it opens the pull request: that is the only reading it gets.

### Where this increment ends

Always. The column to stop in, or on a check the pass column and the fail
column, since a check ends with a verdict. No moves into a terminal column,
which only the operator makes. An increment that leaves the ticket where it
found it is recorded as having done nothing. No playbook edits: the API
refuses them on purpose, and the refusal is deliberate. A wrong playbook is
proposed instead, with `hatch api POST /api/playbook-proposals`, said
on the ticket, and left for a person to apply on the Playbooks page.

An answering dispatch ends differently, because it moves nothing. It says to
answer only if the ambition's brief, its answered questions or the
repository settles the question, and gives the call with the question's own
issue key and id filled in: `hatch answer <key> <id> "<text>"`, the first line
the decision and the lines after it where it was found. Otherwise it says to
write `hatch comment <key> "..."` that the context does not settle it, and
stop. The key in both is the issue the question is on, not the ambition. It
moves nothing, cuts no branch and opens no pull request, so there is no
[Opening a pull request](#opening-a-pull-request) section, whatever the
playbook row denies, and the sentence about claiming being the marker of
starting is left out. A session that ends normally is released as worked,
whether it answered or declined, and its work-log row names the question.

A change dispatch ends the same way, because it too moves nothing. It prints one
`hatch change outcome <ambition> <epic> carries_on|not_touched|serves_nothing
"<why>" --change <id>` line for each epic it named, the ambition, the epic and
the change's id filled in, and says what the three words mean. It says to
comment on an epic that carries on, with what the change now asks of it, and
that an epic that serves nothing is shelved by a person, not by the session. It
moves nothing, files nothing, cuts no branch and opens no pull request, so
[Opening a pull request](#opening-a-pull-request) and the sentence about
claiming are left out as they are for an answering dispatch. How the runner
tells that such a session finished is in [a change
increment](one-increment-and-the-loop#a-change-increment).

A design dispatch ends differently too, because it moves nothing. It says the
ticket stays in its column, and to put the design on the ticket and then run
`hatch designed <key>` once no question about it is open. Where a decision is
not the session's, it asks with `hatch ask <key> --reason <why>` and stops without running it. It
names no `hatch move` and no pull request. How the runner tells that such a
session finished is in [a design
increment](one-increment-and-the-loop#a-design-increment).

A shaping dispatch ends with the calls it makes, in this order: `hatch capability
add <key> "<statement>" --how "<how to tell>" --name "<short name>"` for each
row, `hatch ask <key> "..." --reason <why> --recommend "..." --option "..."` for each question,
`hatch api PUT /api/issues/<key>/dreams '{"dreamIds":[...]}'` to record the
dreams it drew on, and `hatch move <key> "<column>"` to the column the increment
ends in. It cuts
no branch and opens no pull request: the row denies `git push`, so
[Opening a pull request](#opening-a-pull-request) is replaced the way it is for
any row that denies it.

The prompt then ends with two things that are plain paragraphs, not sections,
not with a heading of their own: a ticket moving into review may be asked for
a release note, and every prompt asks for a `work-log` block saying what the
session did. What becomes of each is below, beside the hooks that reach a
session while it runs, the budget it runs under, and the inbox that carries a
message to it: [the work-log block](#the-work-log-block), [the release-note
block](#the-release-note-block), [hooks](#hooks), [the budget](#the-budget),
[the inbox](#the-inbox).

## How the session runs

The prompt is one half of it; the other is how the agent CLI is started. For
`claude`, the default:

- It runs **headless**, with permission prompts bypassed, since nobody is there
  to answer one and an unanticipated prompt would become a silent denial in the
  middle of a run no one is watching. That is a deliberate grant, which is why
  `hatch work` is something you type rather than something a scheduler does.
- The **model and effort** are the playbook's, with the issue's own overrides
  already folded in.
- Each repository other than the primary is added to the session as a
  directory, so it can read and edit the sibling checkouts.
- Each tool the playbook denies is passed as a denied tool, one per entry.
- An unattended `claude` session gets a reduced toolset (`Bash`, `Read`, `Edit`,
  `Write`, `Grep`, `Glob`, `Monitor`, `TaskStop`) rather than Claude Code's full
  one, since every request re-reads its starting context from cache and the
  unused tool definitions were most of it; `HATCH_CLAUDE_TOOLS` widens it. A
  `claude` CLI too old to know the flag is spawned without it, with one warning.
- The connectors signed in on the runner's Claude account are off for it:
  Hatch sets `ENABLE_CLAUDEAI_MCP_SERVERS=false` whenever it passes `--tools`,
  because without `ToolSearch` every connector definition is loaded in full and
  rewrites the prompt cache on turn 2. Export `ENABLE_CLAUDEAI_MCP_SERVERS=true`
  on the runner to bring them back, or set `HATCH_CLAUDE_TOOLS=default`, which
  sets nothing. An attended session is never changed, and neither are MCP
  servers a repository configures itself.
- An unattended `claude` session writes its prompt cache at the five-minute
  rate: Hatch sets `CLAUDE_CODE_PROMPT_CACHE_TTL=5m`, whatever
  `HATCH_CLAUDE_TOOLS` says, because a pause over five minutes between turns is
  rare and the hour's write costs more. Hatch sets nothing when
  `CLAUDE_CODE_PROMPT_CACHE_TTL`, `FORCE_PROMPT_CACHING_5M` or
  `ENABLE_PROMPT_CACHING_1H` is already exported on the runner, so exporting
  `CLAUDE_CODE_PROMPT_CACHE_TTL=1h` brings the hour back. An attended session
  is never changed.
- `hatch` is first on its `PATH`, is the same binary that spawned it, and
  inherits `HATCH_BASE` and `HATCH_KEY` from it - already
  pointed at the same board, with the key it holds.
- Where git cannot sign on this machine and the project allows unsigned
  commits, its environment carries `commit.gpgsign` and `tag.gpgsign` set to
  false, through `GIT_CONFIG_COUNT` and its numbered pairs, added after any the
  environment already held. For that increment only, and written to no
  settings file. See [signing commits](the-runner#signing-commits).
- On Windows nothing a session started outlives it: the loop puts each
  unattended session in a job and ends the job when the agent CLI exits, so a
  hung test or a window the session opened is gone before the loop goes on. A
  build server the session left, such as an MSBuild node, ends too, and the
  next build starts it again. macOS and Linux are unchanged.

The playbook's **budget** is never in the prompt. A session that crosses it is
told once, mid-run, to wrap up.

`codex` and `grok` differ. Codex has no bypass flag of its own: a denied `Edit`,
`Write` or `NotebookEdit` downgrades it to a read-only sandbox instead, and any
other denied tool it refuses outright, having no finer control. It carries no
hooks. Grok likewise carries no hooks, since the CLI loads them only from
fixed, trust-gated paths the runner cannot safely redirect.

Beyond the prompt, what the session knows is the repository's own `CLAUDE.md` or
`AGENTS.md` ([the agent block](the-claudemd-block)).

## The work-log block

Every prompt ends by asking for a fenced `work-log` block: a title naming
what the session did, a blank line, then a summary under 100 words.
The title is a plain sentence, like a commit subject, and the summary leads with
what landed. Written last, and once - the runner takes the *last* such block in whatever
the session said, so quoting the shape earlier in its own prose does not talk
it out of the one that counts, and a session that writes two is read by its
second.

Out of that block, the runner takes the first non-empty line as the title - a
leading `title:` dropped, clipped to 200 characters - and everything after it
as the summary, clipped to 2,000. Both go up as one row on the issue's **Work
log**, beside what the session spent: its cost, its tokens, its models, its
duration and the agent that ran it. Every session's row totals onto **Agents
→ Leaderboard** ([watching the loop](watching-the-loop)).

A block with nothing usable in it still puts a row up, marked **undescribed**
rather than left blank - and on a plain advance that otherwise left the
ticket exactly where it found it, the increment is judged not to have moved,
which is a stall ([one increment and the loop](one-increment-and-the-loop#stalls)).

A run that never reported at all - stopped for going quiet, for its run time,
for its hard limit, for a lost lease, skipped or interrupted from the
keyboard, or a CLI that fell over - still gets a row where the runner had
already counted tokens off its stream, carrying whatever `work-log` fence the
session wrote before it was stopped. Only a run that spent no tokens, or that
never reported a session id at all, puts up no row: a row of zeros would be a
claim to have done the work, not a record of it.

## The release-note block

Asked for only where it is read: an issue with no parent, moving as a plain
advance into the review column, never on a hop. Its shape depends on what the
issue is. An epic writes a feature announcement - one sentence, then a short
paragraph beneath it that may link into the docs as `/docs/...`, a
path and never an origin. Anything else writes one line, no body.

The note is capped at 2,000 characters and clipped rather than refused, and
the last `release-note` block in the session's output wins, the same rule
the work log follows. It is written under the claim - only while
the session's lease on the ticket is still live - and before the work log, so
a failure further down the increment cannot lose it. Writing none is fine:
the [changelog](/reports/changelog) then falls back to showing the
ticket's title, and either way a person can edit or correct the note from the
issue page.

A session on the board's changelog task is told something different, because
it is the one place a note nobody wrote can still be written. Where the
issue the task was filed for has no release note, the prompt says so and asks
for one, as a customer would read it: an epic gets a sentence announcing what
shipped with a short paragraph beneath, anything else one line. The fence line
names the issue, ` ```release-note AER-12 `, and the runner puts that block
to `AER-12` under the task's own claim. A plain `release-note` block on the
task still writes the task's own note. Where the note already exists, the
prompt carries nothing, and the task is not asked for a plain note as well.

## Hooks

A headless session runs under a settings file the runner writes outside
every checkout - under the system's temporary directory, so wiring it in
leaves `git status` showing only what the session itself changed - and hands
to the agent CLI for the run, deleting it when the run ends.

Two hooks live there always. After every tool call, one asks the board
through `hatch inbox` for anything said to the session since it last asked,
throttled to once every fifteen seconds; at the stop, another always asks,
and holds the session open until it has read what came back, so a session
finishing up does not end with a message still unread. A third, optional
one runs `rtk` ahead of every `Bash` call when an `rtk` binary is on `PATH` -
`HATCH_RTK=off` turns that one off, and nothing turns off the other two.

A `hatch work -i` session runs with no hooks at all: somebody is at the
keyboard, so nothing needs to reach it this way. Codex and Grok carry none
either - Codex because `codex exec` only honours hooks under a flag this
adapter will not send, and Grok because its CLI loads hooks only from fixed,
trust-gated paths this runner cannot safely redirect into. A message sent to
either mid-run waits for the session's next increment instead.

## The budget

The playbook's budget - millions of tokens - is never itself in the prompt;
a session is not told the number it is spending against. The first time a
session's tokens cross it, the next hook hands back the wrap-up message once:
finish the edit in hand, commit what is green, push it, file what is left as
tasks, say on the ticket what landed, then stop. It is said exactly once, not
on every call after.

Past the budget by half again, the runner stops the session outright rather
than asking it to wrap up - crossing a budget is not a decision left for
somebody else to make. See [playbooks](playbooks) for where a budget is set.

## The inbox

A person reaches a working session from the issue page's claim panel, in the
**Tell the agent** box - shown only while the ticket's claim is live, since
there is nobody running to read it otherwise. Sending it posts a comment of
kind `message`.

The hooks above are what carries it in: each delivers a message exactly once,
at most every fifteen seconds after a tool call and always at the stop, and
the session is told to apply it and say on the ticket if it changes the plan.
Anything said while no session was running waits instead for the next
dispatch, where it is carried under [*Said to you since the last
session*](#said-to-you-since-the-last-session) and marked read just before
the spawn - so it is neither lost nor delivered twice.
