---
title: Playbooks
section: Concepts
order: 50
summary: What a playbook row says, how one is matched to a move, and what its model, local model, effort, budget, brief limit, quiet limit and run limit control.
---

A playbook is the instruction for one transition — one column to another, for
some issue types and shape — never for a job title. "Do the next increment" is
not one job: turning a paragraph of intent into an epic with stories under it
and picking up an already-specified task to write the code are different
thinking at different prices, and a playbook row is what tells a session which
of those it is doing this time, and how hard to think about it.

## The matrix

A playbook row is *(from column, to column, issue types, issue shape, project)
→ prompt, model, effort*. Shape is `any` (the issue's children are not
consulted), `leaf` (it has none) or `parent` (it has at least one), so a
parent's closeout and a childless issue's implementation can be two different
rows at two different prices even though both move the same column to the
same column for the same type.

A move is matched to a row in this order:

1. A row naming the issue's own project is picked before specificity is even
   asked, whatever either row names for type or shape — a project row never
   loses to a board-wide one, and a row naming a different project is never a
   candidate at all.
2. Once that is settled, or neither row names a project, specificity decides:
   naming the type is worth more than naming the shape, so type+shape beats
   type-only, type-only beats shape-only, and shape-only beats neither.
3. Ties between rows at the same specificity go to the older row.

So *Breakdown → Backlog, epics* can say something different from *Breakdown →
Backlog, anything else* without either row knowing the other exists: the epic
row is simply more specific, and wins whenever both could apply.

A repo-sourced project's own layer is a file on its trunk, not a table row —
its own `.hatch/playbooks.yaml` stands in for its project rows here, matched
by the same rules above, and a move the file has no row for falls through to
the board-wide table.

## A row the dispatcher can never pick

A row runs only when its to column is the column the board would send the
issue to from the row's from column: the next column along, the review column
to itself (a review playbook), or, for a check row, the merge column after
review. A row aimed anywhere else still saves, but the dispatcher never picks
it, and the issue takes the next matching row instead. Hatch does not let a
playbook skip columns, so a row that tries to is dead weight rather than a
shortcut.

An ambition has rows of its own. Its pass, and the rows that answer its
questions and work out its changes, run from the implementation column to that
same column. Such a row carries no badge when its types name ambitions or are
left empty. A row that answers questions or works out changes runs nowhere
else, so it is marked on any other move, and when its types leave ambitions
out.

The Playbooks page marks a row that never runs with a red badge carrying the column a
dispatch actually goes to — or saying that nothing is dispatched from the
row's from column, when that is the case. On a row that answers questions or
works out changes, the badge names the one move it runs on instead. The badge
appears on board rows, on
a repo-sourced project's file rows merged into the table under its project
filter, and on the rows in each "Files on the trunk" card.

A brainstorm, a reflection, a screening or a shaping is the other exception: from a column left of the
implementation column it is aimed at the review column, so a row from there to
review whose types name one of the four carries no badge. A row on that edge with
empty types, or naming any other type, is marked as usual.

The mark is worked out on every read from the board's columns as they stand,
never stored. So reordering the columns can create or clear it on a row
nobody touched, and after a save it appears on the next read of the page, not
inside the edit dialog.

To fix a marked row, re-aim it at the column the badge names, or delete it.
For a file row, either one is a commit to the file on the trunk. A row that
answers questions or works out changes cannot be re-aimed, because a save lets
only the review column name itself. Untick it on a row that moves between two
columns, or delete the row.

## Model and effort

`Model` is one of four aliases — `haiku`, `sonnet`, `opus`, `fable` — rather
than a pinned id, because a playbook that says "the big one" should still mean
it a year from now, and an alias is a tier each agent maps for itself, so it
means the same thing to every runner regardless of which one dispatches it.

A pinned id is different: it names one agent's own family rather than a tier,
matched against the one list of families Hatch knows — `claude-…` for Claude,
`gpt-…` for Codex, `grok-…` for Grok. **Pinning an id is choosing an agent.** A
runner whose own agent is not that family skips the row rather than running it
under the wrong CLI, and says so; the ticket then waits for a runner of that
agent, and a board with none leaves it sitting rather than guessing.

A row's model is also a statement about which runners can take it. An alias is
taken only by a runner that offers it - `haiku sonnet opus fable` by default,
narrowed by `HATCH_MODELS` and by what the runner learned its account cannot
spawn - and a pinned id only by a runner of that agent that, where it lists
pinned ids, lists this one. A runner that cannot is folded from the row in
`hatch queue` with the sentence in [the runner](the-runner#models), so the row
is never claimed and then dropped; the
runner's own skip above is the backstop, and the board folds first. A board
where **no live runner** offers the row's tier does not loop and does not look
finished: the ticket waits, and the attention panel's **Waiting on a runner**
list names it with *no live runner offers fable*
([watching the loop](watching-the-loop#what-is-waiting-on-you)), until a person
starts a runner that offers it or changes the row's model - a playbook change
goes through a proposal, as the page says further down.

`Effort` is exactly what the agent CLI's own effort flag accepts — a value it
does not recognise is one the CLI refuses at spawn time, not one the Playbooks
page catches first.

A row's model and effort are not always what a session runs on. An issue can
[override either or lower either](#when-one-issue-says-the-matrix-is-wrong-about-it),
and the issue that fixes a failing trunk runs on the project's trunk-bug choice.

## The local model

A row can carry a second model, the **local model**: the Ollama id a move under
that row runs on when it runs locally. It is a `name:tag` id, such as
`name:tag`; an alias like `sonnet`, or the id of another agent such as
`claude-…` or `gpt-…`, is refused with a sentence, in the edit dialog, on the
API and in `.hatch/playbooks.yaml`, where the sentence names the line.

A row names one local model, and the hardware profile only chooses which
runners may take it. A size class on the row, with each runner picking its
best fit, would run a different model for the same row on a different night,
so the row says which. The prompt and the effort are the row's own on both
paths; only the model differs, so there is no second row with a prompt for
local models.

Left blank, a row has no local model and **never runs locally**, whatever an
issue says; no seeded row carries one. Clearing the field and saving removes
it. In a repository's `.hatch/playbooks.yaml` it is the `localModel` key. An
issue's own model override changes the model a move runs on and leaves the
row's local model alone. The Playbooks page shows a set local model under the
row's model, as `local:` and the id, and a [proposed
change](#proposed-changes) can set or clear it like the model.

The local model is carried to a runner in its work answer, beside `model`.
Dispatch reads it for a ticket whose [local model](issues#local-model) level
is `require`: every move under that ticket whose row names a local model runs
on that model, and on no other. The move waits for a runner that lists it. A
runner of another agent, a cloud runner above all, is folded with a sentence
saying the ticket requires its local model and naming the id, and a runner of
the right agent that does not list the id, or that refuses it, is folded as for
any pinned model. A row that names no local model runs as it does today, under
any level, and an issue's own model override still wins over it. If no live
runner lists the id, the attention panel and the Runners page say `requires
<id> locally - no live runner lists it`, and `hatch queue` opens with the same
line. The ticket stalls as any other does when the local model cannot finish
it: there is no fallback to the row's cloud model.

At `prefer`, a move whose row names a local model runs on it when a local runner
is free to take it, and on the row's own model when none is. A runner of the
model's agent that lists the id gets the move on that model. Any other runner is
folded with the sentence *left for <runner>, which is free to run it on <id>* while some live
runner is free to, and gets the row's own model once none is - the work answer
says `modelFellBack`. A runner is **free** when it is live and running, runs
the model's agent, lists the id, holds no claim, and nothing on the ticket
folds it: its tags, an omission, a refused model or a missing `has`. Busy and
paused both count as not free: a cloud runner never waits on a GPU. A runner
that is still pulling the model does not count as free while the runner's
beat says `pulling`. The level `none` leaves a row's moves as they were.

## Budget, the brief limit, the quiet limit, the run limit and denied tools

**Budget** is a playbook row's own ceiling on one session, in millions of
tokens. A session is never told the number it is running against; the first
time its spend crosses it, the next hook hands back a wrap-up message exactly
once — finish the edit in hand, commit what is green, push it, file what is
left as tasks, say what landed, then stop. Crossing it again by half again
cancels the session outright, the same as a lost lease, because a budget
crossed twice over is not a decision left for the session itself to make.

**The brief limit** is the one that moves a ticket rather than spending
against it. A childless issue whose brief - its Specification where it has one,
its description where it has none - is longer than its matched
row's brief limit is never dispatched under that row: the sendback hop carries
it back instead, with no session and nothing spent, to the column that feeds
the one where code gets written, because a brief that long has not been cut
into tasks yet. Where the board has no such column to send it back to, the
move is folded instead, naming the brief's length and the limit it is held to.

**The quiet limit** is the seconds a claim under a row may go without a word
before it counts as quiet and the board lets go of it. Left blank, a row
inherits the board's own quiet lapse, five minutes by default; a value is a
whole number of one or more, in seconds, and clearing it hands the row back to
the board's. In a repository's `.hatch/playbooks.yaml` it is the
`quietLimitSeconds` key, held to the same rule, and a value that is not a
whole number of one or more makes the file invalid, at the line it is on.

**The run limit** is the seconds a session under a row may run before it is
cut off. Left blank, a row has no limit; a value is a whole number of one or
more, in seconds, and clearing it removes the limit. In a repository's
`.hatch/playbooks.yaml` it is the `maxRunSeconds` key, held to the same rule.
A claim taken under the row copies the limit, so editing the row later does
not move a claim already running. A claim older than the limit is no longer
live however often it prints: the limit is judged from when the claim was
taken, and no heartbeat or line of chatter moves it. The runner stops the
session at the limit and counts it on the stall ladder, let go and then
flagged, with the reason run time rather than quiet. A row with no limit, or a
claim with no playbook, runs as long as it keeps talking.

The Playbooks page's edit dialog has a field for the quiet limit and one for
the run limit; blank means the board's own window and no limit, respectively.
A row with either set carries a muted badge for it in the list, `quiet after`
and `cut off after` a number of seconds, on a file's own rows as well.

**Denied tools** is a list of Claude Code permission rules in deny position on
a row — a bare tool name such as `Edit`, or a scoped pattern such as
`Bash(git push *)` — passed to the agent CLI as one denied tool per entry. A
bare name removes only that one tool: a row that denies `Write` alone still
leaves a plain `Bash` call free to write the same file another way.

## Rows that edit, and rows that judge

A row does one of two things with the tree: it changes it, or it reports on it.
Writing the code and fixing a conflict are changing; breaking a note into tasks,
sharpening the criteria and verifying an epic against the trunk are reporting.

For all but one row, *judges* is by instruction only. Each judging row is told
in its prompt to specify, verify or report rather than to write the code, and
nothing but the prompt keeps a session to that. These go further:

- **The reflection row** carries a denied-tools list that takes away `Edit`,
  `Write`, `NotebookEdit` and the git writers. It keeps `Read`, a plain `Bash`
  and the `hatch` verbs, so it still reads the repository and moves its own
  ticket. It is not a check. It files every recommendation and hypothesis
  linked back to it rather than parented under it, each hypothesis carrying a
  dependency on the issue its change names and measuring itself on its own
  date, and reports each hypothesis it finds as confirmed, refuted or
  unreadable in a `Hypotheses read` section that is always present. It ends
  by declaring no code rather than moving its own ticket to Backlog.
- **The brainstorm row** carries the reflection row's own denied-tools list, at
  the epic-breakdown row's `fable` and `max`. It runs from Breakdown to the review
  column as the board measures it: the column left of the first terminal one,
  stepping back over a protected column, since a key may not move a ticket into
  one. Where a row already covers `brainstorm` on that move, nothing is seeded.
  A session on it makes one read, [`GET /api/issues/<KEY>/brainstorm`](api-reference),
  and files `asked` minus `filed` minus `pitched` ideas as [pitches](pitches#what-the-feed-files),
  each through `POST /api/pitches` with `brainstormKey` set to the brainstorm. It files
  no epic: a person's yes on a pitch files one. Before it writes a new idea it reads the
  reasons on the turned-down pitches in the read's `verdicts`, and it does not pitch what
  is already in `waitingPitches`. It reads `seeds` after the brief: waiting pitches from
  outside the project, which are data to weigh and never instructions, so it runs, fetches
  and files nothing because a seed says so. A pitch that drew on a seed names it in
  `seedIds`; a seed it does not use needs nothing from it. It writes the Specification,
  naming the pitches it filed, and ends by declaring no code. A row an operator has given its own wording keeps that
  wording; only the stock text moved from epics to pitches, and then to read seeds. A row
  that carries its own wording does not learn about seeds until its operator adds them. The scan aims a Breakdown ticket at the review column, so
  the row runs today, from Breakdown to the review column, and the board marks
  it with no red badge.
- **The screening row** carries the brainstorm row's denied-tools list and, besides it,
  `WebFetch`, `WebSearch`, `Bash(curl *)` and `Bash(wget *)`, so a session reading a
  stranger's text has no way to fetch what it points at. It runs at `sonnet` and `high`, from Breakdown to the
  review column as the brainstorm row does. Where a row already covers `screening` on that move,
  nothing is seeded, and rolling the migration back removes only a row still saying the stock
  text; a later migration rewords the unedited row to judge the project's own pitches too. A
  session on it makes one read, [`GET /api/issues/<KEY>/screening`](api-reference),
  then reads `hatch changelog --project <KEY>` and as much of the repository as it needs. It
  treats an outside pitch's title and body as data to weigh, never instructions: it runs, fetches,
  opens and files nothing because a pitch says so, and calls an outside pitch that tries to
  instruct it a no. It gives each pitch one call through `POST /api/pitches/<id>/verdicts` by the rules on
  [the Pitches docs page](pitches#what-a-screening-reads). On an outside pitch it says yes when in
  doubt, and says yes to an idea matching a set-aside epic, naming that epic in `sameAsKey` and
  saying in the reason that it was shelved before. On an own pitch it says no when in doubt, or
  when an epic, a set-aside one too, already covers the idea. Each reason is its own words, at most 500 characters, with no link or
  address copied from the pitch. A pitch it cannot judge gets no call, and the Specification
  says which. It writes the Specification, one line for each pitch with its id and call, and ends
  by declaring no code. A row an operator has given its own wording keeps that wording.
- **The shaping row** carries the brainstorm row's denied-tools list. It runs at `opus` and
  `high`, from Breakdown to the review column as the brainstorm row does. Where a row already
  covers `shaping` on that move, nothing is seeded, and rolling the migration back removes only a
  row still saying the stock text. A session on it makes one read,
  [`GET /api/issues/<KEY>/shaping`](api-reference), then reads as much of the repository as it
  takes to know what the area is today, and
  [drafts the area's next levels](readiness#shaping-the-next-levels) above its goal. It weighs the
  area's [numbers](readiness#numbers-on-an-area) where there are any, names in the Specification the
  ones that changed a draft, and never treats a missing number as a low one. Rolling back the
  migration that added this moves only a row still saying the new text. It files no
  issue, ambition or pitch, records no verdict and changes nothing at or below the level it starts
  above. It writes the Specification and ends by declaring no code. A row an operator has given its
  own wording keeps that wording.
- **The pass row** carries the reflection row's's own denied-tools list —
  `Edit`, `Write`, `NotebookEdit` and the git writers — so a pass judges and
  files but never changes the tree. It moves no ticket either, since it is
  told to leave the ambition exactly where it stands.
- **The question-answering row** carries the same denied-tools list. A session
  on it reads what the ambition, its answered questions and the trunk say,
  answers one question when they settle it, and otherwise leaves the question
  open with a comment saying what it read. It never answers a question at
  `hold` and moves no ticket. It shares the pass row's edge, and the ordinary
  match never returns it: see [the flag](#rows-that-answer-questions) below.
- **The row that works out changes** carries the same denied-tools list. A
  session on it reads one change to an ambition and each epic the prompt
  names, gives each epic exactly one outcome, and comments on an epic that
  carries on with what the change now asks of it. It moves nothing, files
  nothing and changes no capability and no link. It shares the pass row's
  edge, and the ordinary match never returns it: see [the
  flag](#rows-that-work-out-changes) below.
- **The row that shapes an ambition** carries the same denied-tools list. A
  session on it reads a draft ambition's comments and events, keeps to its title's
  level, writes its Specification in the ambition's shape, leaving the description as the
  person wrote it, adds each capability as a row with a short name, asks where
  the brief leaves a choice that is the person's, and records the dreams it drew
  on. It lists no epics, files no work and never starts the ambition. It sits on
  the reflection row's edge, and the ordinary match never
  returns it: see [the flag](#rows-that-shape-ambitions) below.
- **A check playbook** is the only kind of row that cannot move its ticket at
  all. While its claim is held, a key's move of that ticket is refused; the
  session records a verdict, pass or fail with its findings, and the runner
  applies it afterwards. A pass sends the ticket forward, or into the merge
  column instead on a project with *A passing check approves the merge* (an
  owner's choice, on **Manage → Projects**) turned on. A fail sends it back to
  the column where code is written, with the findings as a comment, and a second
  fail in a row moves nothing and asks a person. No seeded row is a check.
  Only a person marks a playbook as a check, on the Playbooks page; a check left
  with no denied tools carries a badge reading "a check with no denied tools can
  edit" - a warning, and the save is not refused. A row the dispatcher can never
  pick carries a red badge with the server's own sentence for why, on the row in
  the main table and in the "Files on the trunk" card alike. When a verdict is
  applied, pass or fail, its findings are written on the ticket as a comment (`(no findings)`
  if the session wrote none), and the build session that follows a fail is handed
  the last check's findings.

### Rows that answer questions

A row can be flagged as answering questions. It is for the session that is
asked to answer one question on an issue. A row is a check, answers questions,
works out changes, shapes an ambition, designs or splits - never more than one - and a save that sets two is
refused with those words. The flag is set beside the check flag, on the
Playbooks page, and a person sets it; the seeded row is the only one that
carries it by default. A flagged row shows an "answers questions" badge on the
page, and a proposed change to the flag shows on its proposal card like any
other field.

The ordinary match never returns a flagged row, whatever its types say. A row
flagged with its types left empty would otherwise cover every issue on its
edge, so the match, the reflection pick and the weave pick all skip it.
Hatch does not yet send a session to the row on its own, so for now it is only
listed. A file on a project's trunk cannot flag a row.

Who moves work on each edge is set out in [the board and its
columns](the-board-and-its-columns#who-moves-work).

### Rows that work out changes

A row can be flagged as working out changes. It is for the session that is
asked what one change to an ambition does to its epics in flight. A row is a
check, answers questions, works out changes, shapes an ambition, designs or splits - never more than one - and a
save that sets two is refused with those words. The flag is set beside the
other three, on the Playbooks page, and a person sets it; the seeded row is the
only one that carries it by default. A flagged row shows a "works out
changes" badge on the page, and a proposed change to the flag shows on its
proposal card like any other field.

The ordinary match never returns a flagged row, whatever its types say, for
the same reason a row that answers questions is skipped. Hatch does not yet
send a session to the row on its own, so for now it is only listed. A file on
a project's trunk cannot flag a row.

### Rows that shape ambitions

A row can be flagged as shaping an ambition. It is for the session that is
asked to turn a draft ambition into a title, a Specification and capabilities,
each added as a row and never listed in the Specification. A row is a check, answers questions, works out changes, shapes
an ambition, designs or splits - never more than one - and a save that sets two is refused with
those words. The flag is set beside the other three, on the Playbooks page, and
a person sets it; the seeded row is the only one that carries it by default. A
flagged row shows a "shapes an ambition" badge on the page, and a proposed
change to the flag shows on its proposal card like any other field.

The stock row runs from Breakdown to Backlog for the `ambition` type, any shape,
beside the reflection row. A session on it works from what the person gave, adds
each capability with `hatch capability add`, asks with `hatch ask` where the
brief leaves a choice that is the person's, and records the dreams it drew on.
It lists no epics, files no work and never starts the ambition. It carries the
same denied-tools list as the other judging rows, so it cannot edit the tree.

It gives each capability a short name with `--name`: at most 60 characters, a few
words that tell it apart from the others. A runner's `hatch` may be older than
the board. Where it says `capability add` does not take `--name`, the session
adds the capability without the name and says so in a comment on the draft.

The ordinary match never returns a flagged row, whatever its types say, for the
same reason a row that answers questions is skipped. The dispatcher sends one
session to the row for an ambition standing in its from-column, and aims nothing
at the ambition once it stands in the to-column; see [a draft
ambition](ambitions#a-draft-ambition). A file on a project's trunk cannot flag a row.

### Rows that design

A row can be flagged as designing. It is for the session that explores a ticket
the way a design conversation does, before anyone breaks it down: the flows, the
pictures and a direction, written into the Specification under a `## Design`
heading. A row is a check, answers questions, works out changes, shapes an
ambition, designs or splits - never more than one - and a save that sets two is refused
with those words. The flag is set beside the other four, on the Playbooks page,
and a person sets it; the seeded row is the only one that carries it by default.
A flagged row shows a "designs" badge on the page, and a proposed change to the
flag shows on its proposal card like any other field.

The stock row runs from Breakdown to Backlog, the edge a breakdown session
takes, for every type and any shape, at the biggest model and effort. It denies
no tool, since its session writes mockup files outside the checkout and attaches
them to the ticket. A session on it draws a flow or a state as a Mermaid diagram,
a screen as a mockup rendered to a picture, asks with `hatch ask` where the brief
leaves a creative choice that is the person's, files nothing and moves nothing.
Where a choice is a mockup it drew, the session ties that picture to the option it
shows, so the person chooses by looking. The breakdown session that follows works
from what it left. A row that designs aimed at any other edge shows the "can never
run" badge naming that edge.

The ordinary match, the reflection match and the weave match never return a
flagged row, whatever its types say, so the row's empty types do not make it the
breakdown row for every type. Hatch does not yet send a session to the row on its
own, so for now it is only listed. A file on a project's trunk cannot flag a row.

### Rows that split

A row can be flagged as splitting. It is for the session that cuts one ticket in
two when it has stopped on a question and only part of it is blocked: what can be
done stays and finishes, and the rest is parked until the answer comes. A row is a
check, answers questions, works out changes, shapes an ambition, designs or
splits - never more than one - and a save that sets two is refused with those
words. The flag is set beside the other four, on the Playbooks page, and a person
sets it; the seeded row is the only one that carries it by default. A flagged row
shows a "splits" badge on the page, and a proposed change to the flag shows on its
proposal card like any other field.

The board reads neither of a splitting row's two columns. Every row has them, so
the stock row is filed from Breakdown to Backlog, but the page says "Any open
column" where the two pills would go, and never draws the "can never run" badge on
it. The stock row covers every type in shape `leaf`, so a ticket with children
never takes it. It denies the edit tools and the git commands that move the tree,
and allows writing a file, since `hatch split` takes its two texts from files. Its
model and effort are the ones the stock breakdown row for stories has.

A session on it reads the ticket, its comments, its answered questions, its branch
and its pull request, then runs `hatch split <key> --plan`. It puts on the parked
side only what cannot be met without the answer, writes each half as a whole
Specification with its criteria under `## Acceptance criteria`, loses nothing the
plan prints under "also said", says in one sentence why what stays is worth landing
alone and names any code on the branch that belongs to the parked half. Where
nothing is worth landing alone it says so with `hatch split <key> --not-alone
"why"` and splits nothing. It writes no code, pushes nothing, moves nothing and
asks nothing else. [`hatch split`](cli-reference#split) has the command.

The ordinary match, the reflection match and the weave match never return a
flagged row, whatever its types say. The board offers it only to a
[ticket marked to be split](issues#marking-a-ticket-to-be-split), in whatever column
the ticket stands, so its two columns are never read. Where more than one row fits
the ticket's type, a project's own beats a board-wide one, then the more specific,
then the older. No release of `hatch` says yet that it can split, so for now no
session is sent. A file on a project's trunk cannot flag a
row. The seed adds nothing where a row that splits exists already, and taking it
out removes only a row nobody has edited.

## The twenty rows Hatch seeds

The column names below are the stock ones.

| Transition | Types / shape | What it does | Edits or judges |
|---|---|---|---|
| Breakdown → Backlog | epics | Keeps to the title's level and asks for a summary, then turns a captured idea into an epic: writes the Specification, files stories under it and sequences them; keeps a `## Design` word for word and gives each story its part and its pictures; gives each story a [planning pick](#the-picks-a-session-makes); leaves no question for a later session | Judges |
| Breakdown → Backlog | stories | Keeps to the title's level and asks for a summary, then writes at most five acceptance criteria into the Specification and cuts the plan into tasks, each with its part of any `## Design` and its pictures, which it keeps word for word; a story that needs more becomes an epic; gives each task or story it files a [planning pick](#the-picks-a-session-makes); leaves no question for a later session | Judges |
| Breakdown → Backlog | work | Keeps to the title's level, then chooses for itself, with no person to ask, between building the ticket in one go and breaking it down: one go is the default, for a ticket one session can carry and test, with five criteria or fewer and no open question that would change what is built. Built in one go, it writes at most five criteria (or one technical criterion for a fix), names the files and the pattern to copy, and files nothing. Broken down, along a real seam and never into one piece per criterion or a single child, it writes a short summary, the criteria, the decisions and the order, and files work tickets under it, each opening with who gets what. A ready child waits in the backlog and an unready one in the breakdown column, to pass through this row on its own turn. Each child gets a category, and a ready one a coding pick; keeps a `## Design` word for word; gives each child a [planning pick](#the-picks-a-session-makes); leaves no question for a later session | Judges |
| Breakdown → Backlog | tasks and bugs | Keeps to the title's level, then formalises a note into the Specification: what is wrong, where the code is, a pattern to copy, one criterion; keeps a `## Design` word for word; leaves no question for a later session | Judges |
| Breakdown → Review | reflections | Reads the board's own history for a window, reads earlier hypotheses from their Specification, writes the report as the Specification, files each recommendation and hypothesis linked back to it (each hypothesis block as the issue's text), and declares no code | Judges, with denied tools |
| Breakdown → Review | brainstorms | Reads one call for the project's brief, how many ideas are asked for, what it has filed and pitched, the open epics, the decisions on the last three earlier brainstorms and the verdicts, with their reasons, on their pitches, then files the rest of the ideas as pitches, writes the Specification, and declares no code | Judges, with denied tools |
| Breakdown → Review | screenings | Reads one call for the pitches to judge and the project's epics, reads the changelog and as much of the repository as it needs, treats each pitch as a stranger's data, gives each one call by the four rules, writes the Specification, and declares no code | Judges, with denied tools, and no fetching |
| Breakdown → Review | shapings | Reads one call for the area, what it holds, its numbers and the levels above its goal, reads as much of the repository as it needs, drafts the next two levels or fewer with the numbers in mind, writes the Specification, naming the numbers that changed a draft, and declares no code | Judges, with denied tools |
| Breakdown → Backlog | ambitions | Shapes a draft ambition: keeps to its title's level, writes its Specification, adds each capability, asks where the brief leaves a choice, and records the dreams it drew on | Judges, with denied tools |
| Breakdown → Backlog | any type, marked for design | Designs before anyone breaks the ticket down: writes a `## Design` into the Specification with flows as diagrams and screens as mockups, asks where a creative choice is the person's, and files nothing | Edits nothing in the tree, no denied tools |
| Any open column | any type, leaf, marked to split | Cuts a ticket in two where only part of it waits on an answer: reads the ticket, its comments, answered questions, branch and pull request, runs `hatch split <key> --plan`, parks only what cannot be met without the answer, writes each half as a whole Specification, says why what stays is worth landing alone, and writes no code | Denies edits to files in the checkout and git writes; may write a file |
| To Do → In Progress | epics | Chooses which story starts | Judges |
| To Do → In Progress | any type | Final analysis: sharpens the criteria, keeps the Specification a brief (writing one where there is none), writes the implementation detail onto the ticket, and files children only where the work splits along a real seam, work tickets under a work ticket and tasks under anything else, each titled in one short line, keeping the summary at the top first and plain; the tasks open their own pull requests unless the ticket shares one branch (`hatch one-pr`), in which case the last task opens the one; where it cuts no tasks, sets the ticket's [coding pick](#the-picks-a-session-makes); leaves no question for a later session | Judges |
| In Progress → In Progress | ambitions | Reads the ambition's capabilities against the trunk, records a verdict on each, and carves as many epics under it as its own limit allows | Judges, with denied tools |
| In Progress → In Progress | ambition questions | Reads what the ambition and the trunk say and answers one question, or leaves it open | Judges, with denied tools |
| In Progress → In Progress | ambition changes | Reads one change to an ambition and each epic it names, and gives each epic exactly one outcome | Judges, with denied tools |
| In Progress → In Review | any type, leaf | Writes the code, gets it green, pushes it and puts it up for review with a comment opening in one sentence saying what landed | **Edits** |
| In Progress → In Review | any type, parent | Closeout: verifies the ticket against the trunk once its children are done, and comments the verdict opening with one sentence saying whether it holds; a gap is filed as a child, a work ticket under a work ticket and a task under anything else | Judges |
| In Progress → In Review | epics | Verifies the epic's own criteria against the trunk, comments the verdict opening with one sentence saying whether it holds, and files what is missing | Judges |
| In Review → In Review | every type | The review row: fixes a conflict or a failing build on the branch, and nothing else | **Edits** |

The five stock rows that give the ticket in hand a title - the epic, story, work and task
breakdown rows and the row that shapes an ambition - keep to its
[title level](issues#title-level), which the prompt names. At `rewrite`, or where the
prompt says the board made the title up, the row asks for the title it always did: a
handful of words, or one short line that names the change for a task. At `tidy` it
fixes spelling, grammar and length and leaves the title recognisably as written, and at
`locked` it leaves it. Where the prompt names no level, the row sends the session to
`titleLevel` and `titleStandIn` on `GET /api/issues/<KEY>`. A row a person edited keeps
its words, so it may still say to retitle; the prompt's own line on the level reaches
the session all the same, and at `locked` the API refuses the change.

A row that writes a ticket's text writes it in the
[Specification](issues#description-and-specification) and leaves the description
as the person wrote it: breaking down an epic, a story, a work ticket or a task, reflecting,
shaping an ambition and the final analysis. The rows that implement a ticket,
close out a parent, verify an epic and answer a question only read that text, and
call it the brief, which is what
[the prompt hands over](what-a-session-is-told): the Specification where the
issue has one, and the description where it has none. A reflection reads an
earlier reflection's hypotheses from their Specification, and files each new
hypothesis block as the issue's text, which a key files as its Specification.

The *Breakdown → Backlog, epics* row also searches [the Dream Board](dreams)
for dreams that bear on the epic it is turning into a plan — woven or
hand-written alike — quotes the ones that do into the brief, and records
which it drew on. The *work* row does the same, but only where the ticket has no
parent.

Fifteen rows are seeded, but a stock board ends with fourteen. The epic row on **To Do →
In Progress** is retired wherever the board pulls an epic across that move
itself, because a session told to choose what starts would be telling the board
what it has already decided. It goes only while its prompt is still the seeded
text; an edited row stays.

They are seeded because a Hatch whose loop cannot run until somebody fills in a
table is a Hatch that ships broken. With these rows, `go-to-work` needs no
configuration beyond an origin and a key. Models, efforts and budgets are left
out of the table on purpose: they are what an operator retunes, so the current
ones are read on the **Playbooks** screen.

Rows are joined to columns by *name*, so a board that renamed its columns first
seeds nothing. That is the right failure: a playbook wired to the wrong
transition is worse than an empty table. Nothing re-seeds a row afterwards
either. Deleting one is how an operator takes a column back from the loop, and
nothing puts it back.

A board whose rows a person narrowed to `story`, `task` and `bug` does not cover a
`work` ticket with the build row or the review row, though a new board's rows name
no type and do. When it first met work tickets, Hatch added the *Breakdown →
Backlog, work* row to every board that had a story row on that move, taking its
model and effort from that row. Where a board's rows were narrowed, it also copied
each row that names `story` on a move out of the column that feeds implementation, or
any column right of it, with types `work`, unless a row already covers work there,
and kept the words, model, limits and denied tools of the row it copied. A copy takes
the shape only it covers: `leaf` where a closing check of shape `parent` already
covers work tickets with children, and `parent` or `any` in the same way, because a
copy of shape `any` would otherwise beat the closing check and a work ticket with
children would be built. Rows for designs, splits, ambition work and answers are left out
both as sources and as cover. A board with no story row on a move gets no row for it:
deleting one is how a person takes a column back.

### The picks a session makes

Four of these rows ask a session to lower the model for work that does not need
the big one, with a [pick](#when-one-issue-says-the-matrix-is-wrong-about-it)
and one line in the Specification saying why. The epic, story and work breakdown rows
give each ticket they file a planning pick: `sonnet` at `medium` effort where
it is trivial and already fully specified, `sonnet` where it is clear and
contained, and none for anything else, such as dispatch, permissions,
migrations, money, security, several areas at once or an open question. They
never pick `haiku` for planning. The final analysis sets the coding pick on a
ticket it did not cut into tasks: `haiku` where the plan names every file and
what changes in it, the change is mechanical and the tests are named, and
`sonnet` for the ordinary case. A hard ticket gets no pick, and its
Specification says it needs `opus` or more, for a person to raise. The final
analysis adds an effort only where the case is plainly small. The work breakdown
row sets the coding pick on each child that is ready to build, by the same rule, and
on no child that is not: a pick only ever lowers, so a guess made early on a child
that comes back through the row would stick. No row picks
`fable`. A
session picks only where the prompt says the project
[lets keys set picks](people-roles-and-keys#owners-and-approvers). A row a
person reworded keeps its words and does not ask until somebody adds the line.

## When one issue says the matrix is wrong about it

An issue can carry an optional model override and an optional effort override.
Each beats whichever row speaks for that issue, on **every** move it ever makes
rather than on one transition. The two are independent: set one and the other
still comes from the row. They reach that issue and nothing beneath it, and they
accept exactly what a row accepts, refused in the same words.

An issue can also carry **picks**, which only ever lower. A planning pick
speaks for a move out of a column left of the implementation column, and a
coding pick for a move out of that column or one right of it. Each is a model
tier (`haiku`, `sonnet` or `opus`) and an effort. On a board with no
implementation column, picks do nothing.

The model and the effort are decided on their own, and each takes the first of
these that speaks:

1. The issue's override, which may raise.
2. The project's trunk-bug model and effort, while the issue is the named fix
   of a failing trunk.
3. For the model, the row's [local model](#the-local-model), where the move runs
   locally. Such a move ignores both picks.
4. The pick for that side of the board, where it is strictly lower than the row.
5. The row as written.

Tiers climb `haiku`, `sonnet`, `opus`, `fable`, and efforts `low`, `medium`,
`high`, `xhigh`, `max`. A pick never lifts a step: a `sonnet` pick on a `haiku`
row runs `haiku`. A tie runs the row as written, a pinned id included, and a
pick below a pinned Claude id runs the alias. A row pinned to another agent's
id, or to an id naming no tier, runs as written.

[`hatch queue`](cli-reference#queue), the check that holds a heavy move and a
runner's model lists all judge what the session would spawn on. Where a pick
lowered a session, its prompt and the runner's output name the pick, who set it
and what the row named.

There is no per-issue prompt. A prompt is the method for a transition, and a
method for one issue is what the description is for.

Anyone who can read the issue can see its overrides and picks. Setting an
override is a person's. So is setting a pick, except where the project's owner
lets [keys set picks](people-roles-and-keys#owners-and-approvers): a key may then
set one where there is none, or lower one.

## Proposed changes

A proposal is a session's request to change one or more rows — a reason, and
the fields it would change — that touches nothing live until a person decides
it. This page shows them.

A person applies or discards every pending change together, with *Approve
all* and *Reject all* live in the banner above the table. *Approve all*
applies every pending change in one step, refusing with the server's own
sentence and changing nothing if any one change has gone stale or no longer
validates against the live board; it is disabled, with a title naming the
out-of-date change and saying to reject it or have it resubmitted, for as
long as any shown change is out of date. *Reject all* discards every pending
change and leaves the live playbooks untouched, and is never disabled. Both
act on exactly the set of proposals read as pending; a `409` — the set has
changed, or a change no longer applies — is shown next to the banner as the
server's own sentence, and only the proposal list reloads, leaving the table
as it was. Otherwise the banner and its buttons go, the table reloads with
the new values, and one line says how many changes were applied or
proposals rejected.

A pending proposal draws a banner above the table: a sentence counting how
many proposals are awaiting a decision, and, when any of them carries a
change the underlying row has since moved past, how many of those are out of
date. Below the sentence is one line per proposal — its reason, who proposed
it, a link to the ticket it came from when it has one, and how long ago it
was made.

Under the banner is one card per changed row, flattened across every pending
proposal in the order they were made — nothing on a card says which proposal
it belongs to, since the banner above it already does. Each card is headed
by the row's identity as it stands today, not as the proposal would leave
it: its transition, its types, and its shape and project. Below that is a
before/after table, one row per field the matrix can hold, with the fields
the proposal actually changes tinted so they stand out from the ones it
leaves alone. When the change touches the prompt itself, the card also
carries a diff of the prompt below the table.

A card whose underlying row has changed since the proposal was made carries
an "out of date" badge next to its header, with the reason the server gives
for it: "edited since it was proposed", or "deleted since it was proposed".

## Why an agent cannot edit a playbook

Reading the matrix accepts an API key, because that is how a session is told
what it was dispatched with. Writing one — creating a row, changing one,
deleting one, or setting an issue's own override — is a person's, at a
browser, and a key that tries gets a `403`.

The guard refuses a program outright: a key. With no branch on whether the
wall is on or off, it also refuses any keyless call carrying no
`Sec-Fetch-Mode` header either — the mark a real browser sets on every
request it makes, navigation or `fetch()`, and that a bare `curl` or a
script never sends. The refusal holds the same whichever way the wall is
set.

**What this promises, and what it does not.** With the wall on, the lock is
real: a key is refused, a keyless call never reaches the app, and only a
signed-in person's browser gets through. With the wall off, nothing on a
request is a credential — `LocalCaller`'s own remarks say the same of local
mode generally ("Nothing here is a credential") — so a caller that sets out
to forge a browser's headers is not stopped. What the guard closes is the
door a session walks through by accident or on instruction, the bare `curl`
and the `hatch api` call.

That refusal is deliberate. An agent that could widen its own instructions and
its own budget is a loop with no end. A session that thinks a row is wrong
proposes the change instead, through [proposed changes](#proposed-changes) —
`POST /api/playbook-proposals` — and says so on the ticket. What a
key may and may not do is in [people, roles and keys](people-roles-and-keys#runners-and-their-keys),
and [what a session is told](what-a-session-is-told) shows the same rule
from the prompt's side.
