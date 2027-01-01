---
title: Issues
section: Concepts
order: 20
summary: What hangs under what, and what the board does with each field on a ticket.
---

A ticket crosses the columns [the lifecycle of a ticket](the-lifecycle-of-a-ticket) describes. This
page is about the fields that travel with it along the way.

## Types, and what may hang under what

Ten types: work, ambition, epic, reflection, brainstorm, screening, shaping, story, task, bug. On the issue page the type is a pill in the Details card's edit mode; pressing it opens the ten types under it, each as its tile and its word. Work leads every list that offers a type - the pill, the board's Types filter, the bulk page, the playbook dialog - and the New issue dialog opens on it. A child composer starts on work wherever work may hang - under a work ticket, an epic or a reflection - and starts on task under a story or a bug, as it always has. The tile is a coloured outline with a picture on it, a rounded square for ambition, epic, work, story and task and a disc for reflection, brainstorm, screening, shaping and bug (a light bulb for the brainstorm, a funnel for the screening, a ladder for the shaping, a briefcase for the work ticket), so the type reads without the colour. The ambition wears the Hatch egg on the brand gradient, where the other nine wear a picture on a colour of their own. A list that mixes columns - an issue's children, a search, the bulk page - draws the tile as an outline before work starts, solid while it is under way, and with a small tick once it has landed; the board keeps it solid, since its column already says so. The type badge, the pill and every step wear the page's own plain face, and only the tile carries the colour. Picking one sets it and folds the band, as the Priority and Pre-approval sections say of theirs. The New issue dialog's Type field is the same pill, drawn a size larger, as are that dialog's Priority and Pre-approval pills, its steps, its Parent picker and its project tiles. The Progress card's composer (titled Epics on an ambition's page, where the Progress name belongs to the forecast section), where a child is filed under an ambition, epic, reflection, work ticket, story or bug, picks the child's type the same way, and its band offers only what that parent may take: under an ambition it offers `epic` alone. Any type but an ambition may have no parent at all —
the ordinary state of a freshly captured bug, or an epic with nothing broken
out of it yet. Where one does have a parent, the model allows exactly this:
an epic hangs under an epic, a reflection or an ambition, a work ticket hangs under a work ticket, an epic or a reflection, a story hangs under a work ticket, an epic or a reflection, a task hangs under
a work ticket, a story, a bug, an epic or a reflection, and a bug hangs under a work ticket, an epic, a story or a reflection.

A brainstorm is a round of ideas for a project, and its session files them as pitches, for a person to decide under [Proposals](pitches). It takes no parent and no children, so the issue page and the New issue dialog draw no Parent field and no child composer for one, and no type hangs under it. The pitches it files name it as their source, and the epics a yes on one files point back at it as the issue they were filed from; neither is its child. The server refuses filing a brainstorm under anything, filing anything under a brainstorm, and retyping an issue to a brainstorm while it has a parent or a child. Retyping one with neither works, and so does retyping while the same patch clears the parent. Nothing files a brainstorm by itself yet: one filed by hand is a leaf to the loop, like a parentless task.

A screening is a read of waiting pitches, the project's own and those from outside, to see which are worth a look. It takes no parent and no children, so the issue page and the New issue dialog draw no Parent field and no child composer for one, and no type hangs under it. The server refuses filing a screening under anything (*a screening takes no parent*), filing anything under a screening, and retyping an issue to a screening while it has a parent or a child. Retyping one with neither works, and so does retyping while the same patch clears the parent. [The board files them](pitches#when-a-screening-is-filed), and one filed by hand is a leaf to the loop, like a parentless task.

A work ticket is a size of work that holds other work, to any depth. It hangs under nothing, another work ticket, an epic or a reflection, and a work ticket, a story, a task or a bug may hang under it, so a work ticket may sit under a work ticket at any depth. The server holds filing, moving and retyping to this, and a refusal says *a work ticket*, never *a work*. Retyping looks both ways when the old type or the new one is work: a story with tasks becomes work, and back; an epic with an epic or a reflection beneath it does not become work, and neither does a task under a story or a bug; work with a work ticket beneath it becomes an epic, never a story, a task or a bug; and work under a work ticket becomes a story, a task or a bug, never an epic. It is filed from the New issue dialog, the issue page, `POST /api/issues` with `type: "work"`, or a chat message that says `type: work`, `file this as work`, `work: ...` or `a work ticket for ...`; the bare word in a message such as *make this work on phones* is just a word. `type = work` finds it in a search, and a closed one is listed in the changelog. A work ticket with children is run as an epic is: the board carries it and what is under it, and holds it until its children are done. One with no children is moved as a story is, but the stock playbook rows name no work ticket, so nothing builds it until a row says so.

A shaping is a draft of an area's next levels, for a person to read. It takes no parent and no children, so the issue page and the New issue dialog draw no Parent field and no child composer for one, and no type hangs under it. The server refuses filing a shaping under anything (*a shaping takes no parent*), filing anything under a shaping, and retyping an issue to a shaping while it has a parent or a child. Retyping one with neither works, and so does retyping while the same patch clears the parent. Nothing files a shaping yet, and no playbook row is written for one: one filed by hand is a leaf to the loop, like a parentless task.

An ambition is the largest aim, broken out into epics. It takes no parent, so the issue page and the New issue dialog draw no Parent field for one, and it takes only epics: an epic's Parent picker lists ambitions beside epics and reflections. An epic of epics becomes an ambition by retyping it on its page. The server refuses the retype while the issue has a parent, or a child that is not an epic, and it refuses retyping an epic under an ambition to anything but `epic`. The Plan page draws every epic and ambition, an ambition with its tile and its epics beneath it. [The Ambitions page](ambitions#the-ambitions-page) lists every ambition across projects with where it stands. [Ambitions](ambitions) is the place to start: it walks from an idea to a running ambition, and holds everything else written about them.

That is wider than the planning habit of an epic taking stories and a story
taking tasks. The habit is a way of breaking work down, not a rule the model
enforces — a task may hang directly under an epic, and a bug under either an
epic or a story.

## How a ticket reads

A ticket is read by a person first. These rules say how it should read.

- A title is a handful of words. Name the thing, not the ticket about the thing. Five words is plenty; ten is too many.
- An epic opens with a summary: two or three short paragraphs, before any heading.
- A story opens with one sentence: who gets what once it lands.
- A task may be technical, but its title still reads as a sentence.
- Sentences are short and say who does what. No stacked clauses. No coined names for things the repository already names. Spell out an acronym once.
- A comment leads with the outcome; the sha and branch follow.
- A work-log title says what the session did, like a commit subject.

A title that passes: `Tickets in a human voice`. It names the thing, in four words.

A title that does not: `Weave: more human voice`. `Weave` is a coined name, and the title says nothing a reader could picture.

A story summary that passes: `A person reading a ticket can tell in one sentence what they will get.`

A story summary that does not: `Weave unifies the title, summary and comment surfaces under a shared voice contract, so that every ticket, however filed, reads alike.` It names a coined thing, and the clauses stack.

The API asks for these rules and never enforces them. A ticket that breaks one is still a ticket.

## Description and specification

An issue carries two texts. They are kept apart on purpose.

- The **description** is what a person wrote. A session never edits it, and the API holds it to that: a key that sends a changed description is refused.
- The **specification** is a second text on the issue, for what Hatch has to say about it. Anyone who may edit an issue may write it, a key or a person. The one edit takes both fields.

A session writes the Specification, its plan and acceptance criteria included, and leaves the description to the person, who may always edit their own.

The refusal is a 403 with one sentence: `changing an issue's description is a person's call, not an agent's - a session writes "specification"`. It fires when a key sends a description that differs from the one the issue holds, character for character. Clearing a description counts, and so does sending one to an issue that has none. Nothing in a refused request is written: no field, no event, no change to the updated time. A key that cannot see the issue still gets a 404. A key that sends back exactly the description the issue holds is not refused, and the rest of its edit goes through, so a session that reads an issue and writes it back still works. A person's edit of a description is never refused.

Each text has its own history: a change to the description writes `redescribed`, and a change to the specification writes `respecified`, each holding the text before and after. Both read empty on a new issue and share one length limit. The API also says who last wrote each text and whether that was a person or a key (`descriptionWrittenBy`, `descriptionWrittenByKind`, `specificationWrittenBy`, `specificationWrittenByKind`).

Readers pick the text they show on purpose. Most read the Specification where the issue has one and the description where it has none: an ambition's one-line summary, the Ballot's excerpt, the chain `hatch pr` writes into a pull request, and the card for a bug filed from a finding. An ambition's principles and the files a shaping session is handed read both texts, since each write follows the writer: a key's attached file links from the Specification and a person's from the description, and promoting an answer lands in the Specification where the ambition has one and in the description where it has none. Remanding an issue to the Dream Board reads the description, the person's own words, and falls back to the Specification only where the description is empty.

### Acceptance criteria

[The split read](api-reference) answers a ticket's acceptance criteria as a numbered list, for a ticket with nothing under it. It reads them from the Specification where there is one, and from the description where there is none.

It reads the first section headed by one of these, in any case, with or without words after:

- Acceptance
- Acceptance criteria
- Acceptance criterion
- Done when
- Done means
- What done means
- What done looks like

The heading may be a `#` heading of any level, or a whole line in bold, which a colon may follow. A `#` section ends at the next `#` heading of its level or higher, and a bold one at the next heading or bold line. A heading that says `Split off` ends it too, whatever level the criteria sit at, and is never searched for them: a split quotes the criteria it moved under that heading, and they are not the ticket's own.

Each top-level list item is one criterion, with whatever is nested under it. Where the section holds no list, each paragraph is one. Where it holds a list, the paragraphs beside it are answered apart. A list inside a code block is not read.

Cutting a ticket in two needs at least two criteria. With fewer, the read says to write them under `## Acceptance criteria` in the Specification.

### Cutting one ticket in two

A session or a person can cut a ticket with nothing under it in two in one call, and no acceptance criterion is lost. The call is [`POST /issues/{key}/split`](api-reference#issues) with a `cut`, planned first with `cut=true` (see [splitting an epic](#splitting-an-epic)). From a terminal it is [`hatch split`](cli-reference#split) with `--keep` and `--park`. Who may call it is the split's own rule: a key only across the line of a claim it already holds.

The request says where each criterion goes, by the number the read gave it. A criterion on neither side is refused by name and quoted, so is a number the ticket does not have, and a criterion may be on both sides. Each side has at least one criterion, and the Specification sent for it must still hold every criterion placed on it. `standsAlone` is one sentence on why what stays is worth landing on its own.

What the cut writes:

- **The original** keeps its key, column, claim, branch, pull request and comments. It is given the Specification sent for it, with a `## Split off` section under it: the date, the question, where the rest went, the criteria that moved in their own words, the other tickets that moved and the code left on the branch. Its title changes only where one is sent, and a key may not change a `locked` title. Its description is never changed, and a `respecified` event holds the old Specification.
- **The new half** is the same type with the same copied settings, in the column the read named. Its Specification opens with what it waits for and a link to the original, and its description is empty. It waits on the original, and is parked: under a new parked epic or parent, with a second story between where one is needed, or, with no parent, parked itself holding the question.
- **What waited on the original** waits on both halves, less the tickets you say need only what stays or should not wait. One under the same epic that waits on both moves to the parked epic. One outside is told once, in a comment.
- **One comment** on the original says the question, what stays, what moved, what else moved, why what stays is worth landing, and any code left on the branch, quoting the criteria as they were.

A refusal writes nothing, and a stamp that no longer matches is a `409`: read the plan again.

### What the next breakdown session is shown

A session sent to break an issue down again is told what a person changed since
a session last wrote the Specification. Each text is shown its own way, and each
section is capped on its own ([the prompt's sections](what-a-session-is-told)).

- A **changed description** appears as the words removed and the words added,
  with the instruction to bring the Specification in line with it. It stops
  being shown once a session rewrites the Specification while the issue stands
  left of the column where code is written, since the board then takes the
  description as the one that session worked from. It also stops if the person
  puts the old words back.
- A **person's edit of the Specification** appears as the words removed and
  added, with the instruction to keep it: a rewrite carries their change
  through and does not put back what they took out. It stops being shown on the
  same rewrite, and if the person puts the old words back. A session's own
  later writing is never shown as a person's.

A change in spacing alone is no change for either text.

### Changing your mind part-way

A person who has started work and then changes their mind edits the description,
then moves the ticket to the column where tickets are broken down. Not the
backlog: a hop carries an express ticket out of the backlog with no session, so
nothing would revise it. This is a person's move. It is not the move a ticket
makes when its brief is over the playbook's limit and it is sent back
unanalysed.

Once the ticket is there, with work under it:

- **Everything under it waits**, at any depth, until the ticket is moved on
  again to the column that feeds implementation. No session is spawned for a
  child and no hop carries one. A session that already holds a child finishes
  its increment first. The issues page and `hatch queue` say why each child
  waits.
- **The next session is the breakdown session**, and it is shown what changed:
  the words taken out of the description and the words put in, the playbook's
  own words on what to do with the children, and where each child stands. See
  [What the next breakdown session is shown](#what-the-next-breakdown-session-is-shown)
  and [the prompt's sections](what-a-session-is-told#the-description-has-changed).
- **It revises, and does not start again.** It brings the Specification in line
  with the description as it now reads. It rewrites the Specification of an
  unfinished child the change touches, keeping any edit a person made to it. It
  files what is now missing. It leaves finished work alone: a child that has
  merged stays merged, and a change that undoes it is a new child.
- **It asks before dropping a child.** Where an unfinished child is no longer
  needed, the session asks on that child, says what changed, and names two
  choices, shelve it or keep it. That child waits for the person's answer. The
  session moves no child to a terminal or deferred column; that stays a
  person's.

Moving the ticket on lifts the wait for everything under it at once.

### How the page and the peek draw them

The issue page and the board's peek draw the two texts the same way, in the same order.

- The description comes first, wherever the page draws it. Where a person last wrote it, its heading says so: "Description, written by a person". Otherwise it says only "Description".
- A ticket the upgrade left whole, rather than splitting its two texts, carries one line under the description's heading: "Left whole when old tickets were split:", then the reason in a sentence, then "Editing the description takes this line away." The page and the peek say it in the same words as `hatch show`. A person's save of the description takes the line away at once, without a reload, and a ticket the upgrade did not leave whole shows no such line. The history words a split too: its badge reads "texts split", and its row says which text became the Specification and which came back as the description, with no arrow between them.
- The specification follows at once, in a section of its own with a tinted ground and a rule down its left edge, so you can tell at a glance which words are Hatch's. Its heading says "Specification, written by Hatch" where a key wrote it, and "Specification, edited by a person" once a person has changed it.
- An issue with a specification and no description, or only blank space, shows the line "No person has written a description." and an "Add a description" button where the description would be. It names no writer, since no person wrote anything, and it draws no empty box and no fold. Pressing the button opens the editor, with a Cancel beside it that brings the line back. After a save, both texts are drawn without a reload.
- An issue with no specification shows no empty section for one. The section appears once the specification exists.
- Once a specification exists, the description is folded when the page opens, and a press opens it. The page remembers that choice for every issue that has both texts, apart from the choice it remembers for issues that have a description alone. The peek does not fold anything.
- Each text has its own editor, and saving one sends that text alone. After a person saves the specification, its heading says a person edited it without a reload.
- The History section draws a specification edit as it draws a description edit.
- The History section shows the newest hundred events; "Show older events" under it reads the next hundred and draws them below, until a page comes back short.

## Tickets filed before the texts were kept apart

A ticket filed before the description and the specification were kept apart held one text. On most of them a session wrote that text, over what the person first wrote. When a board is upgraded, Hatch reads each such ticket from its own history and splits it.

### What the upgrade did

It ran once, as the board was upgraded and before anything was served. Nobody pressed anything. It read every ticket that holds a description and names no person as its writer, closed ones too, and looked at who wrote each text in turn. The first text counts as written by whoever filed the ticket.

Hatch tells a person's name from a key's by who holds the name today. A name is a person's where a person holds it, and the local person counts when the wall is off. It is a key's where a key holds it, and a revoked key still counts. The board has two names of its own, `the board` and `Hatch`, and both count as keys. One name is never looked up: `operator`, which a history holds where Hatch could not tell who was writing. A ticket with it in its history is [left whole](#left-whole).

What it did to a ticket depends on what the history said:

- **Only a person wrote it.** The text stays as the description, and now names that person.
- **Only a key wrote it.** The description is empty, and the text is the specification, naming the key.
- **A person wrote it, then a key wrote over it.** The person's last words are the description and name them. The key's words are the specification and name the key. Where the ticket already held a specification, it kept that one, and the key's older text stays in the history.
- **A person edited it after a session rewrote it, or the history does not say.** The ticket is left whole. See [Left whole](#left-whole).

Nothing was lost. Every text the split moved is in the other field or in the ticket's history. The History section shows a `texts_split` event on each split ticket, with both texts as they were and as they are. The upgrade did not touch the updated time, so no list was reordered and no ticket reads as touched that day.

No ticket's brief changed. A session is handed the same words it was handed before, and the record of the last breakdown followed the split, so a ticket under way was not disturbed.

A board upgraded before the fix in the paragraph above had already split such a ticket, under the name `operator`, as a key's. The next upgrade puts it back: both texts go back as they stood before the split, and the ticket is left whole for the unknown writer `operator`, the same way a ticket upgraded after the fix would have been. A ticket somebody has since changed - its texts, or a later edit to either - is left exactly as it is. The History section shows a `texts_put_back` event on each ticket this puts back, beside the `texts_split` event it answers, which stays.

### Left whole

Hatch leaves a ticket whole where its history cannot say who wrote the text. It would not guess, since a wrong guess puts a person's words under Hatch's heading with nobody told. Nothing is wrong with the ticket. It reads as it did before the upgrade.

A ticket left whole says why, in one of these sentences. `hatch show` prints it on a `left whole:` line.

- **The name is no person's and no key's today.** A name in its history, which it prints, belongs to nobody now. It may be a key since renamed or removed.
- **Part of its history was written under "operator".** That is the name Hatch gives a caller it cannot identify. A person typing with nobody signed in was recorded under it, and so was any other unidentified caller, so Hatch cannot say who wrote. It leaves the ticket whole even where a person or a key goes by that name today.
- **The name is both a person's and a key's.** A person and a key hold the name, so Hatch cannot say which of them wrote.
- **A person edited the description after a session rewrote it.** The last words are a person's, but most of them may be a session's. Splitting would move a person's last words out of their description, so it moves nothing.
- **Its history does not join up.** The history joins up when each edit starts from the text the one before it left, and the last edit left the text the ticket holds. Where a step does not fit, Hatch cannot trust the rest.

### What you can do about one

- **Edit the description.** This takes the line away, and the text is then what you chose to leave there, as on any ticket. Any way of changing it counts: the edit, a file you attach, or a principle you promote. A change to the specification or the title does not take it away.
- **Put words back by hand.** The History section lists every text the ticket has held, in its events. Copy the words you want from there into the description or the specification.
- **On a ticket left whole for "operator".** Where the words are all yours, nothing has to be done: they are where you left them, and an edit of the description takes the line away. Where a session wrote some of them, move those into the specification by hand.
- **Wait for a split by name.** A ticket left whole for a name may be split later, once a person says whose the name was. That idea is on [the Dream Board](dreams): a person says whether an old name was a person's or a key's, and the tickets left whole for it are split. The board does not do it yet. A ticket left whole for a name keeps that name on it, so those tickets can be found and counted.

## Keys and numbering

The key shown everywhere, `AER-12`, is **computed** — the project's own key
and the issue's number, joined by a dash — and never stored, so there is
exactly one fact about a key anywhere and no chance of two copies
disagreeing after a rename. The number is minted from the project's own
counter, never from counting what is already there: a deleted issue's
number is never handed to the next one, so an old link becomes a dead link,
never a different ticket. Moving an issue to another project mints it a new
number there, and its old key goes dead the same way. Its parent and, by
default, its children keep their links to it across the move.

An issue's page puts its key and title on the browser tab, as `Hatch - AER-12
Order form`, so you can find the issue among your tabs. A rename or a move to
another project changes the tab at once. While the issue loads, or when it
cannot be found, the tab reads `Hatch - ` and the key from the address. The
board's peek keeps the board's title.

## Parent and children

Parentage is optional, and checked on every write: the parent has to exist,
be a legal type for this one (above), and form no cycle. It may stand in
another project. The one exception is a task under a story or bug that shares
[one pull request](#one-pull-request): the task has to stay in that story's
project, since one pull request is one branch in one repository, and the
refusal names the story. The web picker - the issue page's Details card and
the New issue dialog - lists candidates from every project you can see. Both
Parent pickers also ask the server for what is typed, after a short pause, and
list any issue of a legal type by key, number or title words, closed ones
included - the dialog asks once a project is chosen. The board's rows and the
server's make one list, in this order: the issue whose whole key you typed
(`AER-4`, `aer-4` or `aer4`); then the issue's own project before the others;
within each, key matches before title matches; and the most recently active
first. On the issue page the picker holds no candidates of its own and lists
only what the server finds once something is typed: the page does not read the
whole board. Moving an issue to another project carries only the
children that are in its own project, and the parent stays: the moved issue
keeps its own parent, and a child in another project, or one left behind with
`moveDescendants: false`, stays where it is and keeps its link to the moved
parent. A parent's own progress is read from its children, not from its own
column — the totals count **leaves**, issues with no children of their own,
so a story standing in review with every task still in To Do reads as To Do,
because the tasks are the work and not the story's own column.

**Change a child's column from its row.** On an issue's page, each child in
the Progress section draws its own column as a pill you can press, and an
ambition's Epics section does the same. Pressing it opens the same band of
columns the status bar offers, and choosing one moves that child only,
without opening it. A child with children of its own draws the pill beside
its meter. The row refuses what the child's own page would refuse: a
protected column is disabled unless you are an owner or approver of the
child's project, and a column that merges pull requests is disabled for a
child with no pull request. A full column raises the work-in-progress dialog
for that child, a **To a dream** press beside a deferred column opens the
remand dialog, and a move into a terminal column offers to close the open work
beneath the child. After a move, focus stays on the child's pill, even if its
row has changed place.

**Change several children at once.** A **Select** button sits at the top of the
Progress section, or the Epics section on an ambition, once it lists at least
one child. Pressing it draws a tick on every row, and a line under the head
holding a tick for every row, how many are ticked, and a status pill. The head
tick ticks every row, clears them when all are ticked, and is drawn mixed when
only some are. The pill is disabled while nothing is ticked. With ticks it
opens the same band of columns a row's pill does, without the **To a dream**
press, and a column any ticked child would be refused is disabled, with a
reason that names that child. Choosing a column asks first: the dialog counts
the children and names each by key and title, says which are already in that
column and stay as they are, and which have open work beneath them. The move
takes the ticked children alone, not the work beneath them. **Leave them**
sends nothing and keeps the ticks; **Move them** sends one request. Afterwards
the ticks clear, Select stays on, and a line under the head says how many
changed and names each child the server refused, with its reason. A child
refused for a full column can then be moved alone from its row, which offers
the override. Pressing Select again hides the ticks and clears them. The ticks
belong to the page and are not in the address.

Where a parent is in progress but its pull is not honoured across a project
line, the Parent field, the board card's parent row and the peek say so in one
sentence: "AER-12 is in progress, but its pull is not honoured in OPS". When
the parent is outside your scope the sentence reads "from an issue outside your
scope, not honoured in OPS", and names nothing more.

## Filed from

An issue also records which issue's session filed it, and the issue it was
filed from lists what was filed from it. That is provenance and nothing more:
it holds nothing, orders nothing and blocks nothing, and an issue filed from
one that is still open is picked up exactly as any other. It can point at an
issue in another project, and it clears itself if the source is deleted. It is
set when an issue is filed, or changed later with an edit, and every change
leaves a line in the issue's history. The rework task filed when a person
[overturns a look-back question](questions-and-decisions#looking-back) is filed
from the issue the question was on.

The field sits on the issue page too, in the Details card's edit view, right
after Parent. What it holds is read on the same page in its own section,
alongside the issues filed from this one — omitted when there is neither a
source nor anything filed. Its picker does the same lookup Parent's does, and
offers any issue but this one, closed ones included.

An issue that a [climb](readiness#climbs) filed has a *Filed for* line naming
its area and level, with the area's name linking to that area on Portfolio.

**Plan** draws its own meter from this same rollup, one row per epic in the
house, per ambition, and per work ticket that has children. A work ticket with
no children has no row. It counts in the total of what it is under, or in
**Under no epic**. An epic under an epic of another project is drawn inside it, with its
project key beside its own. Narrowed to one project, an epic whose parent is
elsewhere is drawn as a root of its own, with a line saying what it is part
of, or only that it is part of work outside your scope. Where a reader's
scope hides some of an epic's tree, the total is over what they can see and
a line says the tree goes on. In a tab scoped to projects its own Project picker follows the same rule
as the board's: see
[Scoping a tab to projects](the-board-and-its-columns#scoping-a-tab-to-projects).

## Todos

An issue's page shows a **Todos** section, with a count, for the todos tied to it in the lists the
reader is in. Each row gives the todo's key, its title, the name of its list, whether it is open, done or
dropped, and how it is tied, in words:

- **Pulled in from this ticket** - the todo was made from this ticket with [Pull in](#pull-in).
- **This ticket was filed from it** - the todo is the source this ticket was filed from.
- **Waits on this ticket** - the todo cannot start until this ticket lands.

A todo can be tied in more than one way, and then its row says each. A row opens the todo in
[Peck](peck). The section only reads: nothing in it changes a todo or the ticket. It is drawn only when
there is something to show, so a reader who is in none of those lists, or on an install where Peck is
off, sees no section at all - the same page, the same ticket, with nothing about the todos. The
same todos print on a `todos:` line in `hatch show`.
A todo's own key answers `hatch show` and `hatch comment` for the agent that holds it, and refuses `hatch move` and every other
change in a sentence: see [what your agent can and cannot do](peck#what-your-agent-can-and-cannot-do).

## Pull in

The issue page carries a **Pull in** button, beside **Delete**, drawn only where [Peck](peck) is on.
It opens a dialog offering the caller's own lists and a title, which starts as the issue's own title
and may be changed, and **Add** makes a todo from it, filed from this issue - see [Pulled in from a
board issue](lists-and-todos#pulled-in-from-a-board-issue) for what that link does and does not do.
The dialog says where it landed, with a link to the todo's own page in Peck; pulling the same issue in
again makes another todo. A caller in no list is told so, with a link to Peck instead of a list to
choose. Any type, in any column, a landed one included, may be pulled in.

## The changelog task

A screening and a shaping are the two types left out: closing one files no task, and the changelog never lists it. When a top-level issue closes in a project with a repository that keeps a
changelog file, the board files a task under it, `Record <KEY> in the
changelog`, and the closed issue's history shows a `changelog_task_filed` event
naming the task. The task's text is the board's own, so it is stored as the
task's Specification, names no writer, and leaves the description empty. The
task never appears in the file itself. See
[the lifecycle of a ticket](the-lifecycle-of-a-ticket#the-changelog-task).

## Rank and ordering

A card's place in its column is a rank picked by the server, never the
client. A drop says only *before this card* or *after this card*, and the
number in between is computed on the board's own side, so a browser and a
script can never disagree about where a card landed. Dropping at the very
top or bottom, or between two cards with no room left between their ranks,
is handled the same way — the server either reaches past the end or
renumbers the column first, without the client ever seeing a rank.

Within a column, the dispatcher reads cards in rank order, so dragging a card
up in its column is what gets it worked sooner. The float that reads a card's
own level ahead of rank — see [Priority](#priority) — carries its project's
level too, in the order that section already names. Inside one level, the
issue that fixes a failing trunk goes first, ahead of rank; the level itself is
untouched, and once the trunk passes rank decides again.

## Ready and due dates

A pair with different jobs. `ready` is a gate: an issue whose ready date has
not arrived yet is folded off the board entirely, which lets a ticket be
filed the moment it is thought of rather than the moment it can start — buy
a certificate in September, and the renewal appears on the board next August
on its own. `due` is a deadline, drawn as a chip that warms starting three
days out; a past due date is accepted without comment, since recording that
something was owed last Tuesday is half of what a tracker is for. Both are
optional, and both are written as either a bare date or an instant. Each
field reads the chosen day back in words under its inputs, in the viewer's
language, with the time when one was set; the time box is marked optional,
and the New issue dialog calls the first field "Ready to start". In that
dialog both dates sit last, under a **Dates** heading that is folded when the
dialog opens. Press it, or press Enter or Space on it, to show the two fields.
Folding keeps what you entered, and a folded heading names a date once one is
set, with its day, so a dialog never files a date you cannot see.

## Priority

Six levels, lowest to highest: paused, economy, low, normal, expedited,
emergency — and a seventh word, inherit, that is not a level at all. Inherit
is the default: it sets nothing of its own, and the ticket reads whatever its
nearest ancestor is set to. `emergency` goes to the top of the walk, before
anything else; `expedited` goes first, after emergency; `normal` sits in the
middle of the six, and a ticket set to it by hand stops the walk the same way
any other level does — it says "normal, and don't look further up", which is
a different thing from never having been touched; `low` is reached only
after every normal ticket, and only while an unattended pass is on pace;
`economy` is worked only when an unattended pass finds usage that would
otherwise go spare; `paused` is set aside, and nothing picks it up again
until a person sets it back.

For every level but the bottom three it is purely a sort key, not a gate —
an emergency ticket that is blocked is still blocked. Paused, economy and
low are gates too: paused always, economy and low only for an unattended
pass, since naming the ticket by hand gets it regardless. A level is
inherited live from the nearest ancestor that sets one — a real normal
included, which stops the walk there rather than passing it through — so
raising an epic's level is a single press that reaches every story and task
under it that is still at inherit; read back as, for instance, "expedited
(inherited from AER-12)". Raising a ticket's level this way is what the
house calls *expediting* it; setting a descendant to normal by hand is how it
opts back out from under that. A level set on a parent in another project, and stopped at
the line, reads "expedited on AER-12, not honoured in OPS" beside the pill; one
from an issue outside your scope reads "expedited from an issue outside your
scope", with "not honoured" added where it was stopped. Both are said on a
board card too, in the tile's hover text or on a dashed mark.

On a board card the level reads off the type's tile and the card's left edge.
Emergency is a flame behind the tile and an amber stripe; expedited is a
smaller ember and a blue stripe; economy is a faded tile and a grey stripe;
low is a `↓` in the row beneath and a grey stripe; paused is a `⏸` there and
a faded card. A paused card is not in its column at all: it waits in
[the Parking Lot](the-board-and-its-columns#the-parking-lot), at full ink, where
its `⏸` carries a few words (`12d`, `with AER-12`, `with its project`). The peek
and the issue page carry a line under the title saying why it is parked, what it
waits for where a [split](#splitting-an-epic) parked it to wait for a decision,
and what brings it back. The question is a link to the ticket it is asked on.
Where that pause waits for a decision, the same line has a date to pick a day to
look at the ticket again, with **Set** and **Clear**. The line then reads *Look
again on 3 March.*, the card wears a small `🗓` beside its `⏸`, and a ticket
parked under an epic says the epic's day with no control. Lifting the pause
clears the day. A card at normal in a low project wears the same `↓`, and its
hover
text says the project is low; one at normal in a paused project wears the `⏸`
the same way. Red on a card means a bug and nothing else, so emergency is
amber, not red. Hovering the tile gives the type, then what its priority and
pre-approval say, in words.

A project has a level too: paused, low, normal or expedited. An expedited project's
clear work is picked up before any other project's, whatever level its tickets
sit at, though an emergency ticket in any project still goes first; the other
projects' clear tickets are held back, naming it. A low project's work goes
last: it is picked up only when no other project has clear work, and its
tickets are held back until then. A paused project is set
aside whole: nothing in it is picked up, an emergency ticket included, and its
tickets read "project AER is paused". A runner that cannot work the expedited
project is handed the next project's work instead.

The level is a pill in the issue page's status band, beside Status and
Pre-approval, and the same pill sits in the board's peek. Pressing it opens
onto seven steps under the row, Inherit and then the six levels, the issue's own
setting marked; picking one sets it and folds the band. Normal is a level of its
own, and reads "Normal" even under an expedited parent, while Inherit is the
step that takes the parent's level. The pill wears the level in effect, and says
where it was inherited from. The New issue dialog starts at Inherit and files no
priority; choosing Normal files `normal`. The forms that file a ticket with no
parent - the project's auto-heal bug setting, the trunk-build bug and the
finding bug - draw the six levels with no Inherit. A key-holder sees the word,
with where it was inherited from, and nothing to press.

Many issues can be set at once from Search: **Bulk edit** has a **Priority** field (see [Import and bulk edit](#import-and-bulk-edit)).

## Dependencies

An edge, shown as `depends` on the ticket that waits and `blocks` on the one
waited on, gates two things and two only: being picked up and written — the
move into [the column where code gets written](the-board-and-its-columns) —
and a parent pulling a child into that same column while the parent is
already there. Everything left of that still moves: a ticket waiting on
another still goes through breakdown, still lands in backlog, and is still
analysed. An edge clears only once the issue it names reaches a terminal
column, merged rather than merely in review, and a dependency an ancestor
holds reaches everything below it — a task under a blocked story is blocked
too.

Add a dependency's picker asks the server for what is typed, after a short
pause, and lists what it finds - any issue by key, number or title words,
closed ones included, without the issue itself, what is above or under it, and
what it already waits on. The issue whose whole key you typed comes first, then
key matches before title matches, and the most recently active first. Nothing is
listed until something is typed. Each row above it is read by its key, so the
page does not read the whole board.

## One pull request

Whether a story's tasks share the story's own branch and pull request,
instead of a branch and pull request each, merged one after another. A
project holds a default, off unless an owner turns it on, and a story may
override it — on, off, or back to inherit — through `hatch one-pr`. The
setting locks once any task under the story has started, since work begun on
one branch cannot be moved onto the other. A project that enforces its default
takes no override at all: `on` and `off` are refused there, and only `inherit`
is accepted. Moving a story or bug into such a project returns an override with
nothing started under it to inherit; one with started work keeps its override.

The project's own policy is set on **Manage → Projects**, **Edit**, **Landing**
— an owner's alone, beside the project's one-pull-request default — between
*Stories may set their own, either way* (the default) and *Every story follows
the project*. Turning on the latter returns every override that exists on a
story or bug with nothing started under it to the project's default; one with
started work keeps its override. Anyone who is not an owner sees the choice
read out, but cannot change it.

Under such a project, the issue page draws the three steps disabled, with the
reason — that the project enforces its default, and that an owner can make it
optional on the Projects page — as their title. The line beneath still says
what is in effect: `On · the project's default, enforced` or
`Off · the project's default, enforced` for a story or bug with nothing of its
own to keep; `On · set on this story before the project enforced its default;
locked` or the `Off` and `bug` forms of it for one whose override predates the
policy and was kept because its work had started. A task's line is unchanged
by any of this — `inherited from` the story it is under, whatever the story's
own line reads. The New Issue form, which has no story yet to lock, shows one
muted line in its place instead of the steps, saying that the chosen project
enforces its own default, and files no setting of its own for the one-PR field.

## Pre-approval

Three levels: none, express, preapproved — and a fourth word, inherit, that
is not a level at all. Inherit is the default: it sets nothing of its own, and
the ticket reads whatever its nearest ancestor is set to, the same way
priority is. With nothing set anywhere above it, it reads none. A ticket set
to `none` by hand is a real level and stops the walk: it says "none, and don't
look further up", so it opts out from under an Express or Pre-approved parent
and is not carried or approved on that parent's say-so. That is a different
thing from never having been touched.

The level is a pill in the issue page's status band, beside Status and
Priority, and the same pill sits in the board's peek. Pressing it opens onto
four steps under the row, Inherit and then the three levels, the issue's own
setting marked; picking one sets it and folds the band. None is a level of its
own, and reads "None" even under an Express or Pre-approved parent, while
Inherit is the step that takes the parent's level. The pill wears the level in
effect, and says where it was inherited from. The New issue dialog starts at
Inherit and files no pre-approval; choosing None files `none`. The forms that
file a ticket with no parent - the project's auto-heal bug setting, the
trunk-build bug and the finding bug - draw the three levels with no Inherit. A
key-holder sees the word, with where it was inherited from, and nothing to
press.

Moving between inherit, none and express is a move into the board's
send-back column and takes the same gate; raising to or lowering from
`preapproved` still needs an owner or approver.
`express` carries a ticket
past a column ticked [Express skips](the-board-and-its-columns), with no
session, as long as it has no [unanswered question](questions-and-decisions).
`preapproved` carries it further: once its pull request is green and
current, or once every child is done, the board carries it on by itself,
with nobody reading the diff first — a move [the lifecycle of a
ticket](the-lifecycle-of-a-ticket) calls the hop.

One thing holds `express` back. A ticket marked a [stopgap](#stopgap-plans)
with no cause issue is not carried: a person approves the plan first. The
queue says so in one sentence, "a stopgap with no cause issue - a person
approves the plan", as a wait on a person. A person's own move of the ticket is
untouched, and a ticket not marked at all is carried exactly as before.

Many issues can be set at once from Search: **Bulk edit** has a **Pre-approval** field, and setting Pre-approved there is an owner's or approver's act, as here (see [Import and bulk edit](#import-and-bulk-edit)).

## Stopgap plans

A plan that leaves the cause free to break the build again can be marked a
stopgap. That is a fix that only hides the failure, or a fix for one more case
of a repeated cause with nothing that keeps it out. The mark takes a short
reason of at most 500 characters and links to the issue for what is left to do,
the cause or what keeps it out:
`hatch stopgap AER-5 "what it is" --cause AER-6`. `hatch stopgap AER-5` reads
it, `hatch stopgap AER-5 --clear` removes it, and `hatch show` prints it as
`stopgap:`. The cause must stand at the stopgap's own priority, so a stopgap
never outranks or hides behind the fix it covers. Moving the ticket does not
clear the mark. A stopgap with a cause linked is carried by express as any
other ticket is; deleting the cause leaves it with none, and it waits for a
person again.

On a board card the level reads off the type's tile: express is one line
behind it, and pre-approved is three lines behind it and a tile that leans
forward. A card that is both pre-approved and emergency streams its flame back
off the leaning tile.

The level is a pill in the issue page's status band, beside Status and
Priority, and the same pill sits in the board's peek. Pressing it opens the
three levels under the row. Only an owner or approver of the project may set
or lower `preapproved`, and the band says so on the steps it locks. A
key-holder sees the word, with where it was inherited from, and nothing to
press. A level that was not honoured reads beside the pill, "pre-approved on
AER-12, not honoured in OPS", and one from an issue outside your scope reads
"express from an issue outside your scope". The remedy is the same band: an
approver sets the level on the issue itself.

Inside one project a level reaches every descendant, whoever set it. From a
parent in another project it reaches a descendant only while the person who set
it could set the same level on that descendant themselves: an owner or approver
of its project for `preapproved`, someone who may move work into the column
that feeds implementation for `express`, and a live person for a priority, with
the project in that person's scope. With sign-in off and nobody enrolled, the local person is a live person, for a runner's reads as for yours. The one exception is the pause a session makes by
splitting an epic: it names no person and reaches every ticket moved under the new epic,
in any project, until someone changes the epic's priority. Take their role away and the level stops
reaching the descendant on the next read. A level with nobody recorded as its
setter, as every level set before setters were recorded, stays inside its own
project. Where a level did not reach, the ticket's `preApprovalPassedOver` and
`priorityPassedOver` name the ancestor that carries it, and the queue says
"pre-approved on AER-1, not honoured in OPS" where it would otherwise have
moved the ticket on.

A running parent pulls a child in another project the same way: only while the
person who started the parent (`startedBy`) could have moved that child into the
next column themselves - a live person with the child's project in scope, and an
owner or approver where the column is protected. Inside one project nothing
changes. Where the pull is not honoured, the child's `pullPassedOver` names the
parent, and the queue says "OPS-1 is in progress, but the person who started it
has no say in AER, so a person moves it". A parent started by nobody pulls
nothing across a line.

## Picks

A pick is a model and an effort an issue asks for on one kind of move. The
**planning pick** covers planning moves and the **coding pick** covers coding
moves. A pick only lowers what the playbook would otherwise run; it never raises
it, and the issue's own model or effort override beats it
([how a pick is read](playbooks#when-one-issue-says-the-matrix-is-wrong-about-it)).

The issue page shows both in its Details card, with who set them. A half that
was never picked is left to the playbook, and a side with neither reads "the
playbook decides". **Edit** sets, changes or clears each model and effort, and
the history says what changed.

A person may set, raise, lower or clear a pick. A session's key may only set one
where there is none or lower one. A project's **Keys may set or lower picks** is
on by default, and an owner can turn it off
([people, roles and keys](people-roles-and-keys)).

## Local model

Three levels: none, prefer, require — read live from the nearest ancestor
that sets one, the same way priority is. `none` runs on the cloud model, as
every ticket always has. `prefer` uses a local model where one can do the
work and falls back to the cloud model where none can. `require` runs only
on a local model and never falls back quietly. The level reaches everything
beneath the ticket that sets it, so an epic set to `prefer` has every story
and task under it preferring too, until one of them sets its own.

The level is a pill in the issue page's status band, after Pre-approval.
Pressing it opens the three levels under the row, and a press saves. The
Details card names the level and the ticket it was inherited from, once it
is not none, and a board card at `prefer` or `require` wears a small mark.
Any person may set it. A key-holder sees the word, with where it was
inherited from, and nothing to press.

At `require`, every move under the ticket whose playbook row names a local
model runs on that model, and only on a runner that lists it; the move waits
until one does, and the ticket stalls as any other would if that model cannot
finish it. A row with no local model runs as it does today, and the issue's own
model override still wins. See [the local model](playbooks#the-local-model) on
a playbook row.

At `prefer`, a move whose row names a local model runs on it when a local
runner is free to take the move, and on the row's ordinary model when none is.
A local runner is free when it is live, runs the `ollama` agent, is running
rather than paused, holds no ticket, lists the model, and nothing on the ticket
rules it out - its tags, an omitted runner, a refused model or a missing
`has`. A runner that is working or paused is not free, so the cloud never waits
on a GPU. While one is free, a cloud runner is told the ticket is left for it,
and `hatch queue` prints the sentence. The issue's own model override still
wins, and a row with no local model runs as it does today. The work answer
says which model the session runs on, and `modelFellBack` where it is the
ordinary one.

## Title level

A level on each issue that says how far a session may change its title. There
are three, by name: `rewrite`, `tidy` and `locked`. `tidy` is the default: every
issue starts there unless its filing named another level, and every issue filed
before the level existed reads `tidy` too.

The level is each issue's own. It is not read from a parent: a story under a
locked epic is `tidy` until somebody sets it otherwise. A filing through the API
may name one, in the one save; else it is set afterwards.

A person sets it, with `PUT /api/issues/{key}/title-level`, and any person who may
edit the issue may. An API key cannot: the call is refused, since how far a session
may touch a title a person wrote is the person's to say. Each change is written to
the issue's history as a `title_level_changed` event naming the level it was and the
level it became, and setting the level the issue already holds writes nothing.

On the issue page the level is a pill in the status band, after Human work, under
its own label, Title level. It wears the level's word and a shape of its own: a green
light for `rewrite`, a yellow one for `tidy` and a red one for `locked`. The word and the
shape say the level too, so it never rests on colour alone. Pressed, it opens a band
with one step for each level, and each step carries its word and a sentence on what
it allows: at `rewrite` a session may give the title a new title, at `tidy` it may fix
spelling, grammar and length and the title stays recognisably as written, and at
`locked` it may not change it. A press saves the level and the pill shows it. The step
for the level the issue holds is marked and cannot be pressed. Where the title is a
stand-in the board made up and the level is not `locked`, the band adds a line saying
so and that a session may still replace it. Any person who may edit the issue may press
it; the pill opens no gate and has no approver lock. A key holder sees the word alone,
with no button. The board's peek has no Title level pill. The history says the change
in words, `Tidy → Locked: a session may not change it`, under a `title level` badge.

The New issue dialog carries the same pill, drawn at the ordinary size, beside the
title box. It starts at Tidy and files no level; choosing Rewrite or Locked files it in the one
save, so the issue is born at that level and the history holds no `title_level_changed`
for it. A key holder sees the word, with no button.

`hatch show` prints the level on a `title level:` line, with a few words on what it
allows. A session is told the level on every prompt, by name and with what it allows,
whatever its playbook row says (see [what a session is
told](what-a-session-is-told#reaching-hatch)).

The stock playbook rows that give the ticket in hand a title keep to the level: the
epic, story and task breakdown rows and the row that shapes an ambition. At `rewrite`,
or where the prompt says the board made the title up, a row asks for the title it
always did, a handful of words, or one short line that names the change for a task. At
`tidy` it fixes spelling, grammar and length and leaves the title recognisably as
written. At `locked` it leaves it. Where the prompt names no level, the row sends the
session to `titleLevel` and `titleStandIn` on `GET /api/issues/<KEY>`, which any runner
answers. The epic row no longer tells a weave by the letters `Weave: `; whether a title
is a stand-in is the prompt's to say. A row a person edited keeps its words, so it may
still say to retitle; the prompt's line on the level reaches the session all the same,
and at `locked` the API refuses the change.

At `locked`, the issue edit keeps to it. A key that sends a different title to a locked
issue is refused with a 403 and one sentence, "this issue's title is locked - changing
it is a person's call, not an agent's", and nothing in the request is written. A key
that sends back the title the issue holds is not refused. A person who retitles a locked
issue is never refused, and the issue stays locked. A locked issue whose title is a
stand-in still refuses a key: a person who locks a title has made it theirs. At
`rewrite` and `tidy` the edit refuses nothing, and a session is trusted with how far it
changes the title.

Separately from the level, an issue can be marked as carrying a title the board made
up itself. These are the titles the board composes when it files an issue: a weave,
a shaped draft, a reflection, a changelog task, the task a question overturn files,
the bug for a failing trunk build and the bug filed from a finding. An issue a
person files, one a key files, one plan import files, and every issue filed before
the mark existed, is not marked, since nothing records which old titles the board
composed. The mark goes the first time anybody retitles the issue, a person or a
key, and never comes back; sending the same title again leaves it. The mark is no
level - a marked issue still reads `tidy`, and setting the level leaves the mark
alone - and `hatch show` says so on a `stand-in:` line.

## Category

A category on each ticket that says whether it is a new feature or a bug fix,
whatever its type. There are three, by name: `feature`, `bug` and `none`.

A ticket takes its category once, when it is filed. A filing that names one gets
that one, `none` included. A filing that names none gets `bug` for a `bug` type,
else its parent's category, else `none`. Retyping the ticket, moving it under
another parent or changing a parent's category changes nothing afterwards.
Tickets filed before the category existed read `none`, old bugs included.

A person or an API key sets it, at filing or later, with
[`POST /api/issues`, `PATCH /api/issues/{key}` or the bulk
edit](api-reference#issues). Each later change is written to the ticket's history
as a `category_changed` event, and setting the category it already holds writes
nothing. A todo carries no category.

The board's peek says a feature or a bug in its row beside the type, and nothing for `none`.
The board filters on it too (see [the board](the-board-and-its-columns)).

A search reads it: [`category = bug`](hql#fields). It reads the ticket's own, so
a `bug`-type ticket at `none` is not among them. `hatch show` prints it on a
`category:` line.

On the issue page the status band ends with a **Category** pill, after Title level,
under its own label. It wears the category's word and a shape of its own: `✦` Feature
in green, `✖` Bug in red and `○` None in grey. The word and the shape say the
category too, so it never rests on colour alone. Pressed, it opens a band with one
step for each category, each with its word and a sentence, and a press saves it and
the pill shows it. The step for the category the ticket holds is marked and cannot be
pressed. It works from the keyboard, and on a phone the steps stack to a column. A
person who may edit the ticket may press it, and so may a key holder, since the API
lets both. The history says the change in words, `None → Bug`, under a `category`
badge.

The New issue dialog has the same pill beside Type, on one row, which stacks on a
phone. Until it is pressed it shows what the ticket will be filed with: Bug for the
bug type, else the chosen parent's category, else None. It files no category until
pressed, so the server's own rule decides; a press files that category in the one
save, and the history holds no `category_changed` for it. The child composer has no
category pill: a child takes its parent's.

## Human work

A four-state override saying who works a ticket: `inherit` (the default),
`human`, `local` or `agent`. The live value is read at request time from the nearest
ticket — itself first, then each ancestor — whose own value is not `inherit`;
with nothing set anywhere it is `agent`. Nothing is copied, so moving a ticket
to a new parent changes the live value at once. Unlike priority and dangerous,
the walk stops at an explicit `agent`, not only at an explicit `human`, so a
child can opt back out from under a parent a person has claimed.

`human` says a person does the ticket by hand; `local` says somebody is
working it outside the runners, on their own machine. To everything but its
name, its sentence and its mark on the board it is human work: it parks in the
WIP section and holds the trunk-fix election the same way. A child under a
`local` parent reads `local`, from the parent.

A `human` ticket — its own value or the nearest ancestor's — is refused by
`work/next`, `work/queue`, `work/{key}` and a hop with a kind sentence: "human
work - a person does this one, and no runner picks it up", or "human work
from `HA-12` - ..." when the value is inherited. That is the sentence of ready human work. One
that cannot start yet says what it waits on, with "human work, " in front: "human work, `HA-12` is
not done, and this cannot be implemented until it is", or "human work, not workable until ..." for a
start date ahead. In the flow view only ready human work wears Needs you. A `local` ticket gets
"worked locally - somebody is working this outside the runners, and no runner
picks it up", or "worked locally from `HA-12` - ...". Moving it by hand, on the
board or with `hatch move`, is unaffected — the override is dispatch's own
reading, not a lock on the column.

Set with `PUT /issues/{key}/human-work`, `{ "value": "human"|"local"|"agent"|"inherit" }` -
a person's call, with two writes a key may make: `local`, where the ticket's own
value is `agent` or `inherit`, and `inherit`, where it is `local`. A key can never
set, lift or convert `human`; every other write by a key is refused. A key's `local` is
refused (`409`, naming who is working) while anybody holds a live claim on the
ticket, an ancestor or a descendant; the check cannot tell a session's own claim
from another's. Setting the value a ticket already holds writes nothing.

It may also be set when filing: the New issue dialog's **Who works it** field,
between Starts in and Design, offers Inherit, Human, Local and Agent and starts at Inherit,
which sends nothing. Its hint says what Local means: somebody is working it outside the
runners, and no runner picks it up. A key holder sees the word alone, with no button. The same
choice is `humanWork` on `POST /issues`. It is born in the one save with the
issue, so the history holds `created` and no `human_work_changed` event. A key may
send `human` or `local` and nothing else, which lets a breakdown file a story only a person
can do, or one the agent does itself; any other name from a key is refused with the route's sentence and
nothing is filed. An unknown name from a person is a 400. The issue page shows the live
value, its own value and the ticket it was inherited from, beside Local
model; the status bar and the facts say **Local** for a local ticket, naming the
ancestor when inherited. A board card marked human wears a ◆ mark, and one marked
local a ⌂ mark in the primary colour, each with a tooltip carrying the same source. A card
that is ready human work, own or inherited, also has a faint purple background, so it stands out from across the
board; local keeps the plain one. Blocked human work, which is paused, has a start date ahead or waits on
an open ticket, keeps the plain background too: its mark is a hollow grey ◇ and its tooltip says why.

A card with ready human work anywhere beneath it, at any depth, wears a strong purple border, so an epic
held up by a person reads so from across the board. The border goes once that work is done, deferred or blocked.
A human card never wears it; a local card may.

On an issue's page, the Progress section (Epics, on an ambition) and each row in it show which way to
drill while ready human work waits beneath: work a person can start now. They wear the same purple,
and the section's heading says "human work ready below", which shows when the section is folded. A row
says "human work · ready" when it is itself ready, and "human work ready below" when ready work is
further down, even under a done story. A row that is blocked human work says "human work · blocked" in
grey, with no purple, and its tooltip says what it waits on; a blocked row with ready work beneath says
that too, and keeps the purple edge. Blocked, done, deferred and Local work mark nothing above them.

The issue page also lists the nearest ready human work near the top, above the status bar and after any claim or stall
panel, under "Human work ready below". Each row is the issue's key as a link and its title, five at most, and the last
line jumps to the Progress section (Epics, on an ambition) with the scope kept in the address. The list holds ready human
work only: blocked work is passed through to the ready work beneath it. It cannot be folded, and draws nothing when no
ready human work lies below.

The card's peek draws the same list, ready human work only; each row opens its issue.

### Ready or Blocked

An open human-work ticket opens on a strip directly above the status bar, after the open questions, the claim, the
stall panel and the Human work list. It says whether a person can do the work now. It cannot be folded, and it draws
nothing on a done, deferred, local or agent ticket.

**Ready** is a purple pill, "◆ Ready", beside "A person can do this now. No runner picks it up." Under it, in grey,
is why: "It waits on no other ticket.", "The ticket it waits on is done." or "All 3 tickets it waits on are done."

**Blocked** is a red pill, "◇ Blocked", with one line for each reason that applies, in this order: paused, a start
date, the tickets it waits on. Under the line for the tickets, one row for each that the reader can see: its key as a
link, its type, its title and its column, as the Depends on section draws them. A ticket it waits on that is itself
ready human work also says "human work · ready". Where it also waits on a ticket outside the reader's scope, a last
row says "Waits on an issue in a project outside your scope"; where the reader can see none, that sentence is the whole
reason. A ticket above this one that the reader cannot see is called "a ticket above this", with no key. Where the
ticket's own dependencies hold it, the first line ends with a **Depends on ↓** link to that section. The strip has no
button.

The card's peek leads with the same strip, one size down, in the same words and with no Depends on link.

Many issues can be set at once from Search: **Bulk edit** has a **Human work** field (see [Import and bulk edit](#import-and-bulk-edit)).

### The note on human work

A ticket can carry a note saying what a person will do, three parts, each optional: **What to do** (one or two
sentences, 300 characters), **Minutes** (a whole number from 1 to 480) and **Done with** (60 characters, shared by
tickets a person would do in one sitting, such as "Letters asking for written leave"). A person or a key may write
it: it is information and not permission, so it changes nothing about who works the ticket, and a key that may write
it still cannot set or lift a person's `human`.

On the issue page a **Human work note** card sits directly under the status bar while the ticket's human work is Human, or
once it carries a note. It has three fields, one for each part, each saved when you leave it, keeping the other two
as they stand. Where there is no sentence it says nobody has written what to do. Each change is a line in the
history. At a phone's width the fields stand one to a row and are at least 44 pixels tall.

Set with `PUT /issues/{key}/human-note`, with `hatch human-note`, or when filing as `humanNote` on `POST /issues`
(born with the issue, with no history line). The waiting list shows a ticket's sentence and minutes. A ticket with no
sentence shows its title, says nobody has written what to do, and counts 30 minutes unless the note gives minutes.
Tickets of one project with the same **Done with** words, in any case, are one item that names each, adds their
minutes and counts what any of them holds; the same words in two projects are two items. A ticket that stops being
human work keeps its note and leaves the list.

## Design

A mark a person puts on a ticket to say: this idea wants designing before it is
broken down. It is a plain on-or-off toggle, off by default. It does not
inherit: a story under a designed epic is not designed, and there is no live
value to read up a tree. It sits beside Local model and Human work in what a
person decides about a ticket.

A marked ticket is **designed** once somebody says the design is done. Until
then, in the column where the row that designs stands (Breakdown, on the stock
board), the board sends the row that designs and not the ordinary breakdown, and
carries the ticket by no hop. Once it is designed, the ordinary breakdown runs.
Where no row on the board designs, a marked ticket left of the column where code
gets written is held, and says so. A ticket in any other column to the left is
untouched until it reaches the design column.

Set with `PUT /issues/{key}/design`, `{ "on": true|false }` - a person's call,
never a key's. Turning it on records when (`designedAt`); turning it off clears
that in the same write. Setting the value a ticket already holds writes nothing
and leaves its updated time alone. Each change writes one `design_changed`
event, `{ from, to }`, both sides booleans.

A ticket can also be filed marked, with `design: true` on `POST /issues`. The
New issue dialog's **Design** field, between Who works it and One pull request,
offers No and Yes for every type and starts at No, which sends nothing: a key
names `design` at all, even as `false`, and is refused, so a key holder sees the
word `No design` with no button. Once an issue is filed the next dialog opens at
No again. That is the one flag with a trail at birth: the same save writes `design_changed`
beside `created`, where a local-model or title level named at filing is born
with no second event.

Saying the design is done is `POST /issues/{key}/designed`, which a key or a
person may call. It records when (`designDoneAt`) and writes one `designed` event;
on a ticket that is not marked it is refused, and on one already designed it
changes nothing. The design is done again from scratch when the mark is turned
off and on, and when a person changes the description, since the design answered
the old one. A session's write to the Specification leaves it alone.

The ticket and its board card carry `design`, `designedAt` and `designDoneAt`,
and nothing else. There is no bulk edit for it.

On the issue page the status bar has a **Design** pill, between Human work and
Title level. It reads `Design` when the mark is on and `No design` when it is
off. Pressing it opens a band with `No` and `Yes`, the current one marked and
not pressable; pressing the other one changes the pill with no reload. A key
holder sees the same words with no button, since the route is a person's.

After Design and before Title level the bar has a **Fixes the trunk** checkbox.
A person ticks it to name the issue as the fix for its project's failing trunks;
once ticked it says which trunk and which checks, for example `main: build, test`,
naming the repository first where more than one trunk is named. Ticking and
unticking change the page with no reload, and the attention row for the failing
trunk links to the issue while it is ticked and offers *File a bug* again once it
is not. An unticked box is disabled, and its hover title says why, on an epic or
an ambition, on a work ticket with a child, on an issue in a finished or deferred column, and where no trunk of
the project is failing. A ticked box is never disabled for those reasons, so a
finished issue can be let go. A key holder sees the state as words with no box,
since the route is a person's.

A marked card wears a small green pencil mark on the board, and no other card
wears one. Hovering it reads the sentence for its state: while `designDoneAt`
is empty, `Marked for design` and how long ago the mark was turned on; once it
is set, `Designed` and how long ago the design was done. The peek of a marked
card carries the same sentence on a `Design` line. The page's facts list has a
`Design` line too, and it reads `Waiting for design` until `designDoneAt` is
set, then `Designed` and how long ago. An unmarked issue shows none of these.

## A pull request waiting to be opened

Work can be written and pushed and still have no pull request, when the place
it was written could not open one. The ticket then carries the pull request
itself: its title, its body, the branch and sha, the repository's remote, the
name that wrote it and why it was not opened. The issue page's facts panel
shows its `Pull request` row reading `Written, waiting to be opened`, with the
runner, the reason and when, and the title opens to the branch and the body as
written. A `pull request waiting` chip sits under the title. A session writes it with
`hatch pr KEY --title ... --body-file ...` when the forge cannot open the pull
request from where it worked, and carries on; where the forge can, that call
opens the pull request and records its url instead. The page has
nothing to edit or delete it with: a person records the pull request's url, as
they would any other, and that clears it. Until then the ticket still counts as
having no pull request recorded, but the attention panel does not list it as
in review with none, and the loop does not refuse an increment that ended in
review with one waiting as unpublished.

## Finished with no code

A one-line reason, at most 200 characters and trimmed, saying that a ticket
finished with no code: an investigation, say. `hatch show` prints it as
`no code:`, and the issue page's facts panel shows a `No code` row reading
`Finished with no code: <reason>`. A childless ticket wears the 😎 glyph on
its board card and in the peek, in whatever column it stands in, with the
reason in the glyph's title. It goes when the declaration is cleared or set
aside.

A ticket with a child never wears the glyph, whatever it declared and
whenever: a story, a bug, or an epic is carried by its children's own code,
so a declaration on it says nothing, and the card answer follows the
children as they stand. The declaration itself is unchanged — it still shows
on the issue page and in `hatch show`, and still stands in review for the
close hop and the attention panel.

A session sets it with `hatch pr KEY --none "reason"`. A person sets it from
the issue page: the edit view's **Finished with no code** field, with **Save**
and **Clear**. Both call `PUT /api/issues/{key}/no-code`, and the
history shows a `no_code_changed` event whose actor is whoever made the call.

The route refuses while the ticket has a pull request recorded, or a branch on
origin in a repository its project counts: it answers 409 with a sentence
naming the ticket and what it has, and `hatch pr --none` exits `1` with the
same sentence. A reason over 200 characters is a 400.

One case declares a ticket that does have a pull request: a pull request with
nothing to merge. Either it is open and changes no files, or it was closed
without merging and its branch adds nothing to the trunk. A runner reports it
with `POST /api/work/{key}/emptied`, and the board declares the ticket with a
reason naming the pull request, the branch and the trunk. The pull request
stays on the ticket, and a ticket in the merge column goes back to review. The
board refuses where its own merge checks
disagree, or where the ticket is claimed, held, stalled, paused, human work, or
has an open question or open children.

A ticket a person already moved to a done column is not declared: its empty pull request is closed with `POST /api/work/{key}/closed`, and the ticket does not move.

Clear it on the issue page, or send `""` to the route; a whitespace-only
reason also clears, and an absent reason is a 400, so clearing is always said.
Moving the ticket into a column left of review clears it too, and writes a
`no_code_changed` event naming the column. A terminal column or a deferred one
does not clear it. A session claiming the
ticket while it stands left of review clears it as well, and so does that
session's claim ending, whether it let go or an operator cleared it: the
declaration belongs to review, and a ticket that is being worked again is not
finished with no code. Each writes a `no_code_changed` event naming the column
it stood in (`standing`). A ticket in review or to its right, in a terminal
column or in a deferred one keeps it through a claim. Left alone, a stale
declaration would reach review and wait there for a person to close it. A branch turning up on origin, or a pull request being
recorded, sets it aside instead, and writes a `no_code_set_aside` event
carrying the old reason.

A declared ticket in review waits for a person to close it. It closes with no
session when it is pre-approved or its project has **A no-code declaration
closes the ticket** on, and only once any children are done. The project's *A
passing check approves the merge* setting does not carry it, since it is not a
person's word that nothing was built. [The lifecycle of a
ticket](the-lifecycle-of-a-ticket) and [the board and its
columns](the-board-and-its-columns#who-moves-work) already say this.

## Contribution

An issue can say it came from outside: a pull request somebody else opened, or
the mirror of an issue on another Hatch. That is its contribution record, one
per issue, and it is written by a runner through its own route, never by editing
the issue. It holds the pull request URL, the head branch, the author's login
and the forge's own word for how they relate to the repository (`CONTRIBUTOR`,
`NONE` and so on, kept as given), where it originated (the other Hatch's
address, project key and issue key, if there is one), and when and by which
runner it was filed. A mirrored ancestor has an origin and no pull request, so
its URL and branch are empty. Where the issue was pre-approved for the project
member whose pull request it is, the record also names them (`preApprovedFor`).

The record is write-once. Writing it again with the same pull request changes
nothing, and a different one is refused. One pull request is one issue: a URL
another issue's record already holds is refused, naming that issue. Where the
issue has no pull request of its own, the record's becomes it; where it has a
different one, the write is refused and nothing is written. The first write adds
a `contribution_filed` event carrying the URL, branch, author and origin, and
who it was pre-approved for.

A new record with a pull request URL pre-approves its issue when the author's
login is the forge account of a project member whose pre-approval switch is on,
the issue has no level of its own, and the key that writes it belongs to a person
the project's merges would accept (an owner or approver, or anybody where the wall
is down or the project has no owner). The issue then reads `preapproved`, set by
that member, with a `pre_approval_changed` event naming them. Where the key
fails that check, the record is still written and the ticket gets one comment
saying why. This is the one place the server sets a level for a key's write.

How a contribution is filed, approved at the epic level and merged is told in order on [the review page](review-pull-requests-and-the-merge-train#contributions); `docs/hatch.md` carries the record and the envelope under "Contribution", and the approval path under "The approval column".

### The mirrored tree

A pull request a Hatch instance opens for its own issue carries that issue's
whole chain in its body, own ticket first and root last. The outside filer
reads it before filing: for each ancestor, root first, it looks for an issue
this project already mirrored from the same instance and key
(`originInstance`/`originKey`) and leaves it exactly as it is where it finds
one, or else creates a real issue of the ancestor's own type, titled and
described from it (`Mirrored from <instance> <key>`, then the ancestor's own
description), gives it a contribution record naming the origin with no pull
request, and moves it into review - so a person reads and approves the epic
or the story, not the diff. The pull request's own ticket hangs under the
nearest of these, and carries the pull request itself on its own record.

Mirroring never refuses a pairing: `reflection` folds to `epic` since a
reflection is a board's own cadence artefact and has no standing as anyone
else's ancestor, and a type this board does not know folds to `task`, as does a `brainstorm`. Where
the type a chain gives still cannot legally hang under its natural parent
here, the issue hangs under the nearest ancestor it can instead, and its
description says so. A pull request whose body carries none of this - no
envelope, or one that cannot be read - is filed as a plain, parentless
contribution, as it always was; a reader that found an envelope but could not
make sense of it says why in the record's own note instead of failing the
filing.

`hatch show` prints a `contribution:` line for an issue with a record, the issue
and its board card carry it as `contribution`, and `GET /issues` can ask whether
a pull request or an originating key is already here with `pullRequestUrl`, or
`originInstance` and `originKey`.

### How it reads on the board and the issue page

An issue with a record wears a **contribution mark** on its board card and in
the issue page's header: an arrow pointing in at a bracket, drawn as an open
stroke, so it still reads in a greyscale render. It sits beside the type glyph
and never replaces it, so a mirrored epic is an epic and a contribution at once,
on any type. A card with no record wears nothing new.

Beside the mark is the **origin badge**: the originating key and the instance's
host where the record has them (`AER-12 · hatch.example.org`), the key alone
where it has no instance, otherwise `@login`. Where the record's instance is an
`http` or `https` address the host is a link to it; any other value is shown as
text. The link is only an address, and Hatch never fetches it. The record keeps
no origin issue URL, so the link goes to the instance and not to the issue.

The issue page's **Origin** section lists the issue's mirrored ancestors, root
first, each with its key, type, title and origin badge, read from the parents'
own records. It is left out where no ancestor has a record, and an ancestor past
the board's done horizon is not listed.

A move of a contribution into a column that merges pull requests asks first, in
the browser: dropping its card, pressing that column on the peek's status
picker, or pressing it on the issue page's status bar shows a confirm naming the
origin and saying that merging it merges someone else's branch. **Leave it**
sends nothing; **Move it** moves it. Any other move, and any move of an issue
with no record, asks nothing new. [`hatch move`](cli-reference#move) refuses the
same move unless it is given `--contribution`. Bulk edit does not ask.

## Runner tags

A ticket's own say over which runner may work it — a project may
require tags too, the same shape. What a runner is actually held to is the
union of all three: the project's own, every ancestor's own, and the
ticket's own, rather than whichever is nearest. By default nothing is
required anywhere, so most tickets say nothing about tags at all; a runner
that advertises none of what is required is skipped, the same way a
dependency or a hold would be.

The field sits on the issue page, in the Details card's edit view, right
after Assignee, and opening it takes nothing beyond being able to open
the ticket at all — the same as its title and description. Every tag it
inherits is read out underneath, one sentence per source in the order the
union itself is built: the project first, then each ancestor in turn, naming
where each one came from.

## Dangerous

A one-line reason, at most 200 characters, saying why running a ticket's work
could destabilise a machine: security testing, performance or load testing,
or crashing or hanging processes on purpose. It is read live from the
ticket's own row, else the nearest flagged ancestor's — down the subtree and
never up — and the issue page names the ancestor it came from when the reason
is not the ticket's own.

It is not a tag: every runner takes flagged work unless its own operator has
turned it away (see [the runner](the-runner#what-a-runner-advertises)), so no
board stalls on a ticket for carrying the flag. The field sits on the issue
page, in the Details card's edit view, right after Runner tags; emptying it
clears the flag.

## Omitted runners

A runner named against a ticket that is then never handed that ticket. Each
omission carries the runner's name, an optional reason of at most 200
characters, who recorded it and when. A runner can recuse itself from a
ticket it ought not to take, and a person can omit one from the issue page.

It is inherited by everything under the ticket, a union down the tree: a
child cannot widen what its parent said. An omission a ticket only inherits is
therefore lifted on the ancestor that holds it, never on the child, and the
issue page names that ancestor beside each inherited name.

An omission a person or another key made stays until somebody lifts it. A
runner's own omission of itself - a recusal - lasts only as long as the ticket
stays in the column where it was made: when the ticket changes column, by any
route and in either direction, every recusal on it ends, so a runner that
recused in In Progress is offered the ticket again in In Review. History names
the runner and the whole reason for each recusal, and says when a move ended
it. A task inherits its story's recusals, and those end when the story moves,
not when the task does. A name that is no longer a live runner (see [the
runner](the-runner#the-runners-name)) stays listed, marked *not a runner on
this board*, so a runner that comes back under the same name finds the
omission still standing.

The list sits on the issue page, in the Details card's edit view, right after
Dangerous: every omission the ticket carries, with **Lift** on each of its
own, and below it **Omit a runner** — a picker over the runners you can see
that also takes a typed name, a reason with a 200-character counter, and a
button. A refusal appears beside the field and what you typed stays. The
read-only card and the peek show the same list as a fact. Opening it takes
nothing beyond being able to open the ticket at all, the same as Runner tags
and Dangerous.

## Held

A person's own mark, set from the ticket's **Hold for me** button and read
back as **Held** — never a key's, and never set by a session. A held ticket
is folded out of dispatch unconditionally, and stays folded until a person
clears it. That is different from a stall, which a session leaves behind and
which the board resumes on its own after a wait — see [the lifecycle of a
ticket](the-lifecycle-of-a-ticket).

## Deferring an issue

Reached from the ticket's own status bar, or from the board's peek — never
from a drag onto a column, since a drag can overshoot a lane and work should
not be shelved by accident. The one drag that reaches the shelf is the dream
cloud, a door that asks first: dropping a card on it moves nothing until the
dialog it opens is answered, and answering it remands the card, and the open
work under it, to a dream. Deferring a ticket with open work under it shelves that
work too, in one step, the same way closing a subtree does below.

Each deferred column in the status bar and in the peek's status picker has a
second press beside it, **to a dream**. It opens the same dialog the cloud does,
with that column chosen, and the same **Remand** confirms it. The issue page
reloads and shows where the dream went. A press the move into that column
would refuse, for a protected column, is refused here too.

Two things follow: a [deferred](the-board-and-its-columns) ticket does not
clear a dependency — only work that lands does — so everything waiting on it
gets a comment saying the gate still holds; and a deferred ticket drops out
of its parent's rollup entirely, counted neither done nor outstanding.

## Closing a subtree

Moving a ticket with open work under it into a terminal column asks a
question naming exactly that work, rather than closing it silently — the
single biggest way a board used to disagree with reality, an epic reading
"shipped" while eleven tasks sat open underneath it. Taking the cascade
lands every one of them in whichever [Done column](the-board-and-its-columns)
the parent itself landed in; a ticket that has already stopped, terminal or
deferred, is left exactly where it is, never re-closed in a different
flavour.

Closing a ticket settles no `merge` question still open on it: the work went
ahead on the recommended option before you were asked, and the question keeps
waiting, now as a [look back](questions-and-decisions#looking-back) on the
Ballot, until you keep it or overturn it.

## Marking a ticket to be split

A person can mark a ticket to be split, take the mark back, and have it end by
itself. A marked ticket is offered to the next free runner on the row that
[splits](playbooks#rows-that-split), in whatever column it stands, and nothing
else happens to it meanwhile. Only a runner whose `hatch` says it can split is
sent.

On the screen the press is **Have a session split it**, in the
[split dialog](#splitting-an-epic-at-its-blocker) of a ticket with nothing under
it. The press takes the question in the first field, or the words typed over it,
and is off while the field is empty. The dialog closes and a note in the corner
reads `AER-20 will be split by the next free runner`.

While the ticket is marked, its page and its peek say
*Waiting to be split at: <question>*, who asked and how long ago, with
**Take it back**. Where no playbook row splits, the page says so in the server's
sentence. The card wears a short mark, `✂ to be split`, whose hover and focus
say the first sentence, and a runner's claim shows as it does for any session.
The page reads itself again while the ticket is marked. When the split is made,
the comment is in the thread and both halves are linked. Where the session
declines, its reason is in the thread, the question is open again and **Park it
whole** is the first press. A key reads the words and is offered no press.

Set it with `PUT /issues/{key}/split-request`, naming the question a split is
meant to answer. Send `{ "questionId": 12 }` for an open question already on the
ticket, or `{ "words": "where does it come apart?" }` to file a new one in the
same save. Exactly one of the two, or the route answers `400`. A key is refused
with `403`: deciding a ticket wants splitting is a person's call. Setting a
ticket that is already marked writes nothing and answers the ticket as it is,
whatever the body; to change the question, take the mark back and set it again.
Each write adds one event: `split_asked`, naming the question, or `split_unasked`.

A ticket that is finished, set aside, parked, in a protected column or has
tickets under it cannot be marked. The route answers `409` in one sentence, in
the same words a split itself uses for the first four.

Take it back with `DELETE /issues/{key}/split-request`. The question stays where
it is.

A session that holds the ticket's claim can decline the mark with
`POST /issues/{key}/split-request/declined`, `{ "reason": "..." }`, sending the
claim's token as `heldToken`. It adds the reason as a comment, writes one
`split_declined` event and clears the mark. The question stays open, since the
person still wants it answered. A caller with no live claim on the ticket, a
person, or a ticket that is not marked is refused.

The mark ends by itself, in the same save as what ended it, and each ending
writes `split_unasked` with a `reason`:

| reason | when |
| --- | --- |
| `withdrawn` | a person took it back |
| `split` | a split was made of the ticket, or it was the ticket a split cut |
| `answered` | the question the mark names was answered |
| `child` | the ticket gained a ticket under it, by filing or by moving one |
| `finished` | the ticket was finished |
| `deferred` | the ticket was set aside |
| `parked` | the ticket's own priority was set to paused |

A parked ancestor leaves the mark alone. A ticket made by a split never inherits
the mark.

### What the board does with a marked ticket

Marked tickets come before every priority tier, emergency included, so the next
pass takes one. They park no tier: the rest of the board stays open.

These hold a marked ticket, and `hatch queue` says the first that does:

1. a live claim;
2. a stall or a hold made after the request;
3. a paused project or a pause above the ticket;
4. no row that splits - add one on the Playbooks page, or take the request back;
5. a protected column, where the ticket was moved after the request;
6. the usage pace of a low or economy ticket;
7. whatever is about the runner asking: `--mine`, its repositories, projects,
   tags, omissions, models, refused models and columns, and a full session window
   for a heavy row;
8. a `hatch` that has not said it can split.

Nothing else holds it. Its questions, what it waits on, a ready date, human work,
an assignee, a full column and an idle pull request do not: a person asked, and a
split writes no code. It is never left for another runner.

Asking for a split lifts a stall or a hold made before it, with one `resumed`
event. Taking the request back does not restore either.

While the mark stands, no hop carries the ticket, the merge train passes it over
as it passes a parked one, and a push-back or an empty pull request is refused. A
report that its work reached the trunk is still taken, and ends the mark as
`finished`. A session already running finishes its increment first. The question
the mark names
is not on the Ballot or the waiting list, and its
[clock is stopped](questions-and-decisions#when-a-question-waits-too-long); the
time still counts toward its wait. `hatch questions`, Search and the ticket page
still list it.

`hatch queue` and `hatch show` say `waiting to be split at:` and the first line of
the question, cut at 200 characters. The issue read carries the same sentence as
`splitWaiting`.

The ticket and its board card carry `splitAskedAt`, `splitAskedQuestionId` and
`splitAskedQuestion`, the question's words. All three are empty on an unmarked
ticket. The words cost one read, and only where some ticket in the answer is
marked.

## Splitting an epic

An epic with one ticket stuck can be split, so the rest finishes. The stuck
tickets, and whatever waits on them, move under a new epic that is paused and
carries the question that has to be settled first. What is done, and what is
free to go on, stays where it was and can close.

A person splits an epic once the read of what would move looks right (see
[the API reference](api-reference#issues)). A session splits with
[`hatch split`](cli-reference#split), only under a claim of its own, and never
parks an epic whole: where nothing would stay, it asks the question instead.
The read says
which tickets move, which stay, and which story is cut in two: a story with
done work and stuck work gets a second story under the new epic for the stuck
part.

What the split does, in one step or not at all:

- The new epic is filed beside the original, in the same column and under the
  same parent, filed from it, and paused. It carries the original's settings,
  so the tickets under it behave as they did.
- A moved ticket changes nothing but its parent. A priority of its own goes back
  to inherit, so the pause reaches it.
- A day chosen to look again goes on the new epic, where the question is, and
  is written with its `look_again_changed` event in the same step. Where the
  epic is parked whole, the epic itself holds it.
- The question goes with the work. One asked on the epic is set aside and asked
  again on the new epic. One asked on a ticket that moves stays there. Typed
  words become a new question.
- The new epic waits on whatever the original still waits on, and whatever
  waited on the original waits on both, except the tickets you name. A ticket
  elsewhere that waits on a moved one gets one comment saying so.
- The original's Specification gains a `## Split off` section naming the date,
  the question, the new epic and the tickets that moved. The new epic's opens
  with what it waits for, then carries the original's text. Neither reads as
  somebody's edit, and no description changes.
- Every ticket the split touched shows a `split_off` event in its history.

The original then finishes and closes as any epic does, once what stayed is
done. Every session sent to it is told what left, so the moved work is not
counted as missing or filed again (see
[what a session is told](what-a-session-is-told#what-was-split-off)).

If the board changed since you looked, or two people split the same epic at
once, the second is refused and asks you to read the plan again. When nothing
would stay, the epic itself is paused instead and nothing new is made.

### Splitting an epic at its blocker

A person splits from four places. **Split** is beside the status on an epic's
own page, on an open ticket under it that the board calls stuck, and on any open
ticket with nothing under it. It is in the peek on the board too. It is not
offered on a ticket that is done or parked. The fourth is [**Not
now**](questions-and-decisions#how-the-operator-answers), beside an open
question on the issue page or the Ballot.

A ticket with nothing under it may also be given to a session to split, which is
[marking it](#marking-a-ticket-to-be-split):

- **Under no other ticket**, the dialog asks what it waits for, then *Is all of
  it blocked, or only a part?* It offers **Park it whole**, and under it **Have a
  session split it**. The **Look again on** day goes with Park it whole alone.
- **Under another ticket**, it is the dialog below, with *Only part of AER-20 is
  blocked?* and **Have a session split it** under the lists.

The dialog is about the epic, wherever it was opened. Its heading reads
`Split AER-12 at its blocker`. Nothing is written until its one press, so
everything that will happen is on screen first:

1. **What is it waiting for?** is the question the new epic carries. Where a
   ticket that moves has an open question, its words fill the field and that
   question is the one used - including a ticket that only starts moving on a
   later tick, not only the ones ticked when the dialog opened. Change the
   words and a new question is asked instead; typed words, and a question the
   caller opened the dialog with, are never replaced by one found later.
2. Two lists. **Moves to a new epic, parked** shows each ticket with why it
   moves: the board's reason where it is stuck itself, or `waits on` the
   ticket whose move takes it along. **Stays, and finishes** shows each with
   its column, and a count of what is done. A story with done work and stuck
   work is cut in two, so it heads a few tickets on each side.
3. Opened on a blocked ticket, that ticket is ticked. Opened on the epic, the
   tickets the board calls stuck are ticked. Every open ticket on either side
   has a tick, so an epic with nothing stuck can still be split. A ticket in a
   parked column has none.
4. Every tick and untick asks the server again, and the lists stay as they
   were while it answers. Where a cut is refused, for instance a ticket
   unticked that waits on one that moves, the server's sentence shows above
   the lists and the press is off.
5. **New epic** holds the suggested title. Type over it to change it.
6. Under the lists: when the epic can close, each ticket elsewhere that waits
   on something that moves, and each ticket that waits on the epic itself with
   a tick, `waits for both halves`. Untick one and it will not wait on the
   new epic.
7. **Look again on** is an optional date under the question, empty to begin
   with and no earlier than today (UTC). It is the day to look at the parked
   half again, and its [parked line](the-board-and-its-columns#the-parking-lot) reads
   it. It shows where the epic is parked whole too. A day before today, or a
   whole epic with a day and no question, turns the press off and says why: a
   day is read only where a question is waited for. A key never sends one.

**Split and park** makes the split. The page reads again, and a note in the
corner reads `AER-12 split. AER-40 is parked`, with a link to the new epic.
**Leave it as it is**, Escape and the cross send nothing, while nothing has
been pressed. Once **Split and park** is pressed, though, leaving only closes
the dialog: the split still goes through, the page still reads again and the
corner still says what was made.

If the board changed since the plan was read, the server refuses the press.
The dialog says so, reads the plan again in place and keeps what you typed.
Where nothing is done and nothing would stay, the dialog says so instead of
listing, the question is optional, and the press is **Park it whole**. A ticket
with nothing under it and under no other gets the two presses above instead. On a phone the two lists stack, what moves
first, and the presses stay in view.

The public demo answers the read from its sample and refuses the press, as it
does for every change.

### Where the rest of a split is

The issue page of a ticket that was split says so, one line for each split,
under the title: *Split on 30 December. The rest waits in AER-40*, with AER-40
a link. The new epic's page says *Split from AER-12*, linked the same way. A
ticket split a second time gets a second line. The lines come from the ticket's
history, not from it being parked, so a split ticket keeps them after it closes.
A ticket that was parked whole, with no new epic, says what it waits for in its
parked line and has no split line, since there is no other half. A ticket
paused by hand has neither. Where you may not see the other half, the line says
*Split from a ticket you cannot see* and shows no key.

## Import and bulk edit

**Manage → Import** reads a directory of `.md` files, previews what each one
would become against the board's own columns, and copies it in - retiring
the source file stays a deliberate manual act, never this page's. In a tab
scoped to projects the Project chooser lists only those, and a tab scoped to
a single project has it already chosen.

**Search → Bulk edit** changes one thing about many issues at once, straight
from the results. On the Search page a **Bulk edit** button sits on the results
line. With hits listed it turns bulk edit on; with none, or while a search
loads, it is drawn disabled, and a sentence beside it says bulk edit needs
results. Turning it on puts `bulk=1` in the address, so Back turns it off and a
pasted link opens Search with it on. It is not a filter: it does not light
**Reset**, and Reset leaves it as it is. The old **Manage → Bulk edit** address,
`/bulk`, opens Search with it on, keeping a `scope` it was given; the menu row
and the page are gone. Turning bulk edit on or off keeps the sentence the board's
**Open in Search** put under the box, which only a changed search drops.

Every row on Search has a tick, with bulk edit on or off, and no hit starts
ticked: a bulk edit changes the ticked issues and no others. The tick in the
table's head ticks every loaded hit, or clears them all when every one is
ticked, and is drawn mixed when only some are. The results line says how many
are ticked after its count, such as `50 of 340 · 3 ticked`, and reads
`0 ticked` when none is. A tick is the page's own and is not in the address, so
a reload or a pasted link opens with nothing ticked. Any changed search clears
every tick - the box, **Read the box as**, a filter, **Reset** or a changed
scope - so an issue the page has stopped listing is never changed. Turning bulk
edit on or off leaves the ticks as they are. Changing the search keeps bulk edit
on and clears the last result. **Show more** and **Load all** add their rows
unticked. Where more match than are loaded, **Load all** loads every match, up to 500;
where more than 500 match, the page says so and the search needs narrowing,
since one bulk edit takes 500 issues at most.

The **Change** form is drawn above the table: type, column, parent,
**Priority**, **Pre-approval**, **Human work**, **Category**, project (with the choice to
move the issues under them too), ready date and due date.
Every field starts at *leave alone*, and a column that one of the ticked issues
may not move into is disabled, with a reason that names that issue. The parent
field finds any issue, closed ones included, by key, number or title words,
within the tab's scope, and keeps its *leave alone* and *no parent* choices
beside *An issue*.

The three new fields offer the choices an issue's own page does, in the same
words and order: Priority is Inherit, Emergency, Expedited, Normal, Low,
Economy or Paused; Pre-approval is Inherit, None, Express or Pre-approved;
Human work is Inherit, Human, Local or Agent. **Category** is Feature, Bug or None,
the same three words as its pill, and has no Inherit. *Leave alone* sends nothing for the
field. Any other choice sends its name, and **Inherit** takes the issue's own
setting off so it follows its nearest ancestor again. All three go in the same
request as every other field chosen, so one **Apply** is one request.
Setting **Pre-approved**, and changing an issue that is itself pre-approved,
is an owner's or approver's act, as it is on the issue's page: for anyone
else that choice is disabled, and its reason names the first ticked issue it
would be refused for. When the form also moves the issues to another project,
the person's rights in that project are the ones asked. The page makes no
other rule of its own: anything else the server refuses comes back against that
issue's key, with the server's own sentence, and the rest go through. These edits count in the result as any other:
changed, already like that, or refused.

**Apply** edits the ticked issues, not whatever the search would return if run
again later: the request names their keys. It is disabled while nothing is
ticked or no change is chosen, and with a sentence when more than 500 are
ticked. Afterwards the page says how many changed, how many were already like
that, each issue refused and why, each issue moved to a new key, and the issues
that left the tab's scope; then the search runs again from its first page. In a
scoped tab the hits are the scope's, while *move to project* still offers every
project; an issue moved out of scope leaves the table and is named in the
result. To find issues by parent or ancestor, write `parent = KEY` or
`under = KEY` in the box (see [HQL](hql#the-search-page)).

## Attachments

A file dropped onto the **New issue** dialog's body, or onto an issue's
**Description** section on the issue page or the board's peek, is uploaded
and linked into the description, in Edit or in Preview alike. While a file
is in the air over either area it reads `Drop to attach`. Several files
dropped at once are uploaded in order and inserted one per line. A file
dropped or pasted belongs to the project the issue, or the New issue dialog,
is in; one dropped before this landed, or dropped anywhere else, stays
unlinked.

A session can attach a file too: it uploads with its key to the issue it names,
and the board stores the file under that issue's project and links it at the end
of the Specification, opening it where there is none, and writes `respecified`
under the key's name. A person's attachment links from the end of the description
instead, and writes `redescribed`. (`POST /api/attachments` with a project still works, and
the session links what comes back itself). An MP4,
QuickTime or WebM video is stored as a video whatever type it was sent with.

A PNG, JPEG, GIF or WebP becomes an inline image; anything else becomes a
download link named for the file itself, routed through
[the API reference](api-reference). An image over 2 MB is redrawn smaller
in the browser before it is sent, and a shrunk GIF or PNG comes out as a
still PNG.

The upload lands at the caret when the editor is open and has one;
otherwise it lands at the end of the draft after a blank line, and Preview
switches to Edit to show it. Either way the draft is then unsaved until
**Save**, the same as typing is. A pasted image is uploaded the same way
and always lands at the caret.

A file over 25 MB is refused by the server, and nothing is inserted - the
server's own sentence appears under the editor instead. Dropping several
files at once stops at the first refusal: nothing from that drop is
inserted, and the sentence names the file that was refused.

An issue holds whatever its description links. Under the description -
on the issue page, on the board's peek, and in the New issue dialog,
directly after its own description box - a list draws one row per link,
each a name, a size and a download. The list reads the text as it is
being edited, not the saved description, so a drop or a paste shows a row
before **Save**, and removing a link from the text drops its row before
Save too. A pasted image is in the list like any other link, and one
pasted before this list existed still reads `image.png` - the paste
handler's own fallback name, unrelated to this feature. A link naming a
file that is no longer stored reads `(deleted)`, with no download. See
[the API reference](api-reference#attachments-images-and-import) for the
routes behind each row.

Each row also carries a **Delete**, which asks `Delete <file>? The links
to it in this description are removed too.` Saying no leaves everything
exactly as it was. Saying yes removes every link to that file from the
description, and - on the issue page and the board's peek - saves the
description at once if nothing else was being edited, so the stored
description never links a file that is gone; a description already
mid-edit keeps those edits unsaved, with the row and its link already
gone and Save still offered for the rest. Deleting an attachment is
person-only; uploading is not - see
[the API reference](api-reference#attachments-images-and-import).
