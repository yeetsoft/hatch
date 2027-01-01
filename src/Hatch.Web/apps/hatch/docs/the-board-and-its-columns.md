---
title: The board and its columns
section: Concepts
order: 10
summary: The seven columns a stock board ships with, and who moves work out of each.
---

This is the stock board, which is what the **Hatch** logo at the left of the
bar opens, unless the person chose Ambitions or Portfolio in the Home screen
card on the Settings page: the board is the home page otherwise. It also has its own
address, `/board`, which draws it for everybody whatever their home screen.
A person who chose one of them has the logo for it, so a **Board** row
takes that page's place in Track, in the bar or behind the **Menu** button; anybody else's
Track menu has no Board row of its own. An operator may rename its columns, add more and
reorder them, so nothing below depends on a name: each column is described
by what happens in it, and the names are only what a fresh install calls
them. [The lifecycle of a ticket](the-lifecycle-of-a-ticket) follows a
ticket across them.

## The seven stock columns

In order, left to right:

- **Draft** — an idea being written; nothing reads it. A person moves it on.
  The board loads its first 30 cards; the header counts all of them, and
  **Show all N** loads the rest.
- **Breakdown** — turn the draft into a specification, with acceptance
  criteria on the issue and children under it. A session moves it on. Loaded
  like Draft: the first 30, the header counting all, **Show all N** for the rest.
- **Backlog** — specified work awaiting selection by a person. It is the gate
  between "somebody wrote a paragraph" and "a pull request is open". A person
  moves it on, except where the board carries it (see the hops below). Loaded
  like Draft: the first 30, the header counting all, **Show all N** for the rest.
- **To Do** — analyse the work until implementing it is mechanical. A session
  moves it on.
- **In Progress** — write the code, get it green, push it, and put it up for
  review. A session moves it on.
- **In Review** — read the pull request, wait for green, merge. A person moves
  it on. A session steps in only for a pull request that has stopped merging
  cleanly or whose build has failed, and that increment starts and ends in
  the same column.
- **Done** — shipped, and terminal. Only a person moves work into it, or the
  close hop below, which carries a pre-approved parent, or a parent in a project
  whose **A passing check approves the merge** setting is on, and a declared
  no-code ticket under the same rule. The board loads the 30 latest cards of a
  Done column and the header says how many the column holds in all. Where there
  are more, **Show all N** under the cards loads the rest of that column
  alone, never the whole board; each column is pressed on its own. It stays
  pressed for the visit, through reloads and the board's own refresh, until you
  leave the page. A dependency arrow to a Done card that is not loaded is not
  drawn until you press it, and the same holds for a Draft, Breakdown or
  Backlog card past the first 30. A card dropped on the empty foot of a column
  with cards not loaded goes to the true bottom of the column, below the ones
  not loaded, and the next read draws it out of the list.

A card's place within a column is its rank, floated first by its own
priority tier (see [Rank and ordering](issues#rank-and-ordering) and
[Priority](issues#priority)) — and, before that, by the level of the project
it sits in: an expedited project's cards float above every other project's in
each column, a low project's sink below every normal project's, and a paused
project's sink below those. A paused card leaves its column altogether, for
[the Parking Lot](#the-parking-lot) under the board. Inside its own priority
the card of the issue that fixes a failing trunk goes first, ahead of rank;
an expedited card still goes before it, and its priority is not changed or
shown differently. Once the trunk passes, rank decides again.

A card's priority and pre-approval marks say where the level came from and
whether it is honoured, on hover: "expedited on AER-12", or "pre-approved on
AER-12, not honoured in OPS" for a level set on a parent in another project
that stopped at the line. A level that was not honoured reads as none or normal
on the card itself, so it wears a dim, dashed mark of its own. The parent row
says the same of a pull: "AER-12 is in progress, but its pull is not honoured
in OPS". Where the parent is outside your scope the sentence reads "from an
issue outside your scope" and names nothing more.

A wrench on a card means a failing trunk names this issue as its fix. Hover it
to see which trunk is failing and which checks. It clears at the next board
refresh after the trunk passes, and a card with no wrench is no taller for it.
The issue's peek and the header of its page wear the same wrench.

## Who moves work

There are three answers to who moves a ticket out of a column:

- **A person.** Nothing else will.
- **A session.** Some playbook names the column as its `from` for that
  issue's type, so the loop dispatches a session to work the ticket there and
  move it on.
- **The board, with no session.** This is a hop: the board carries the ticket
  one step on by itself.

A ticket a person has marked for **Design** gets one more session first, in the
column the row marked *designs* stands in (Breakdown, on the stock board). While
it is marked and not yet designed, that row runs and no hop carries the ticket;
once somebody says the design is done, the ordinary breakdown runs. A board with
no row that designs holds a marked ticket instead, and says so.

Which of these a column is comes from the playbook matrix, never from the
column's name. A column no playbook names as its `from` is a person's. One
column can be a session's for a story and a person's for an epic, because a
playbook names the issue types it applies to. Rename **Breakdown** to
anything you like and it is still a session's; add a column nobody writes a
playbook for and it is a person's.

A ticket a person has asked a session to
[split](issues#marking-a-ticket-to-be-split) is offered to a runner in the column
it stands in, and nothing else moves it. Its card wears `✂ to be split`, and the
mark's title says what it waits to be split at.

The hops the board makes are below. A work ticket with children is an epic
wherever they say epic, and one with none is a story wherever they say story.

- **Express skips** — an express issue is carried past a column ticked
  **Express skips**.
- **Epics** — an epic is carried toward the column where code gets written
  once it has children.
- **Under** — a story or bug in a column ticked **Express skips** is carried
  on, with no session, while its parent epic stands in the column where code
  gets written.
- **Parent pulls** — a child is carried on, out of a column ticked **Parent
  pulls**, while its parent stands in the column where code gets written. Out
  of the column that feeds it, only a child its parent already planned is
  carried: a task under a story, not a story under an epic (whose analysis cuts
  it into tasks), and not a child too long to stay in the column where code
  gets written. Those are analysed as usual.
- **Sendback** — a childless issue whose brief is too long for its playbook is
  carried back to the column that feeds the column where code gets written. It
  is the one hop that moves a ticket left.
- **Approve** — a pre-approved issue in review, whose pull request is current
  and would merge cleanly, goes into the column ticked **Merges PR**.
- **Close** — a parent in review with every child done, when it is pre-approved
  or its project has **A passing check approves the merge** on, or a ticket
  that declared it was finished with no code, when it is pre-approved or its
  project has **A no-code declaration closes the ticket** on, goes into the
  first Done column to its right. The merge setting alone does not carry a
  declared ticket. Without either, a declared ticket waits in review for a
  person.

[The lifecycle of a ticket](the-lifecycle-of-a-ticket) follows one ticket
across every column and hop above, start to finish.

## The merge trains

The train button in the header, after the flow view, opens **Merge trains**: every
project's merge train in one dialog, so what merges next, how the trunk stands and who
drives are in one place instead of four. On a phone the button is **Merge trains** in
the Filters section. The console's `>trains` opens it too.

The dialog reads when it opens and again every 5 seconds while it is open (the
read's own `shareSeconds`, where it gives one), and stops when it closes. Its top
says how long ago it was read, and counts the lines by lamp: *standing*, *waiting*,
*moving* and *empty*. Escape closes it and puts focus back on the button.

The **How a train runs** button at the top, which is there even before the first read
has landed, opens a page of rules above the lines and closes it again. Six numbered
rules say how a train runs, each in two sentences with the chips it speaks of, and
under them a key to who moves a ticket next: all seven, with nobody in red. Every
number in them comes from the read: how often the driver looks, how long a runner may
go unheard from and how long a ready head is watched. Where the read gives none, the
sentence does without. A link goes to
[the same rules in the docs](review-pull-requests-and-the-merge-train#the-merge-train).
The page stays open while the dialog reads again, and the lines below it do not move.
On a phone the rules stack one under another and the key is one column.

While any train the reader can see is *standing*, the button wears a red pip on its
corner, on a phone as well as on the desktop. A train stands when the head has been
ready longer than the board's watch allows, or when it has tickets that are not held
and no runner can drive the project. Nothing else lights the pip: a *waiting* train
does not. The pip is a dot that does not pulse or move, and it is not the only sign:
the button's tooltip and its name for a screen reader then end in how many trains
stand (*1 train is standing*, *3 trains are standing*). The board already reads
[`GET /api/attention`](api-reference), which names the standing trains, so the pip
costs no request of its own. Where nothing stands, the button is as it was.

The work queue's own short lines about trains stay, and its footer has a link beside
**Refresh**, **Open the merge trains**. Pressing it closes the queue and opens this
dialog. A row under **Stalled merge trains** in
[the attention panel](watching-the-loop#what-is-waiting-on-you) opens this dialog
too, at that project's line: the line is scrolled into view and takes focus.

Each project with something approved or in review is a line, in the order the read
gives. A line's heading is the project's mark and name, its lamp as a word, and the
**Next** sentence, which is the board's own. Under it:

- A row for each repository's trunk: the branch, its build as a word (*passing*,
  *failing*, *running* or *not known*), the commit, and the last ticket to arrive with
  who merged it and when. A failing trunk names its failing checks and the ticket
  fixing it.
- The driver's box: who drives, when it was last heard from, its last act and who is
  next in line. On a *standing* line the box is red and carries the driver's last
  words on the head ticket. Where no runner can drive the project, the box says so.
  The box ends in a **Driver** button, described below. On a *standing* line it also
  carries **Restart the train**, which opens the panel and asks first; on a phone it
  takes the full width. Where a person chose a runner to drive and it does not, the box
  says who is chosen, why it does not drive and who drives instead.
- How many tickets are approved and how many are in review.
- **Approved**, headed "3 tickets, in the order they merge": each approved ticket
  in the order the read gives, never sorted by the dialog. A priority that is not the
  one above it gets a label. A rail runs down the left: the head of the train is a
  filled stop, a held ticket hangs off it on a short spur, and a ticket going back
  carries a return mark.
- **The gate**, one line between Approved and In review, saying how a ticket boards
  here: an owner or approver moves it, the board carries it where it is pre-approved,
  or the project's passing check approves it. Where none is set it says so.
- **In review**, every ticket in review the read gives, counted, on a dashed rail.
- A row shows its place, its key (a link to the ticket), a mark for a priority that
  is not normal, its title, its tags, one state chip, the board's sentence exactly as
  the read gives it, and who moves it next on the right. The chips are the flow view's
  colours. Who moves it next is a letter in a ring with words beside it: D the driver,
  F the forge, R a runner, # its turn, T another ticket, P a person, and ! nobody,
  in red. A row may have two. On a phone a row stacks, and nothing scrolls sideways.
- A project that lands on its trunk has no Approved section and no gate. The heading
  over its tickets says why: this project lands on its trunk, so it has no pull
  request, no approved column and no train.
- Pressing an approved or in-review row opens a panel under it; pressing it again
  closes it, and opening another closes the first, even in a different project.
  A ticket that rides another has no panel. The panel has five parts: why it stands
  where it does, with the board's own facts and sentence; what happens next, as
  numbered steps; what the board checked, in order, with each question answered,
  deciding, or greyed as not reached; the ticket's own recent events; and links to
  open the ticket, its pull request, and to close the dialog and bring the card up
  on the board.

**Driver** opens a panel under the box, and pressing it again closes it; a screen
reader is told whether it is open. A read landing while it is open leaves it open.
A project folded into the foot row has no driver box, so no panel. The panel is headed
"Who may drive OPS, and why Britta does", and shows:

- A table with a row for each runner the read gives and a column for each test the
  read names, in the read's order. The dialog keeps no list of tests: a test a
  later release adds is drawn with no change to the dialog. Today they are *Heard
  from*, *A loop*, *Agent up*, *Forge works*, *Has a checkout*, *May merge* and *Not
  passed over*. A cell is a tick, a cross, or a dash for a test not reached (the
  tests are asked left to right and stop at the first that fails), and reads
  *passed*, *failed* or *not reached* to a screen reader.
- Under each runner's name, *running since Monday* (or *today*, or a date from a
  week ago), or *heard from 4 minutes ago* for a runner not heard from within the
  read's `runnerGoneSeconds`. The driver's row is marked **Driver**, and the last
  column is the read's own result in words.
- One line under the table: of the runners with every tick, the one running longest
  drives.
- **The board's own watch**: one sentence saying since when the head has been ready,
  when the driver was passed over, and when it will be passed over again, in UTC,
  with a meter reading, for instance, *4 of 10 minutes* (the 10 is the read's
  `boundSeconds`). Where the board watches no head the read's own sentence says so
  and there is no meter. The meter is measured from when the read was made, so it
  moves only when a read lands.
- A project nobody can drive opens the same panel, every row saying why.
- **What you can do**, at the foot of the panel: three presses, each a button.
  **Restart the train** asks in a row under the cards - *Restart OPS's train? Britta
  hears it within 30 seconds. Nothing is merged by this press.* - and then a line shows
  what came of it: *asked*, with who and how long ago; *heard*, once the driver's loop
  has said so; and what the driver did next. A driver that has not heard it in twice
  the time a runner may go unheard from is said plainly to be silent, and the line
  stops waiting. **Set aside** asks first too, and each runner's row has its own press,
  with who set it aside and when beside **Put back**; where setting a runner aside would
  leave nobody able to drive, that is said in red before the press. **Choose the
  driver** lists every runner: one that fails a test is greyed with the reason, and with
  one runner able the button is greyed and says who the only one is. A chosen runner is
  marked on its row, and the card says who chose it and when, and offers **Clear the
  choice**. Choosing acts on one press, with no question first.
- Who may press: an owner of the project, or an admin, signed in as a person. Anybody
  else sees all three greyed out, with the board's own sentence once; none is hidden. A
  press the board refuses (a runner that cannot drive, a name it does not know) shows
  the board's sentence beside the press, and the dialog reads again at once after any
  press, done or refused. Each press is written on the head ticket's trail, with who
  pressed it. None of them merges, approves or moves a ticket.

On a phone, 720px and under, the table folds to each runner and its result.

Projects with neither fold into one foot row, which names any no runner can drive.
Where no project has either, one line says so and still names each project's driver
and any project no runner can drive.

A read that fails keeps the last picture and says it failed and how old the picture
is; a first read that fails says so and offers to try again. The dialog works out
nothing itself: every state, order and sentence in it is the board's, from
[`GET /api/trains`](api-reference).

## The Parking Lot

A paused ticket waits under the board, so the columns hold only work that can
move. The Parking Lot holds every [parked](questions-and-decisions#parked-tickets)
ticket: one paused by its own priority, by an ancestor's or by its project's,
in a column the board draws that is not a done one. Those cards are not drawn in
their columns, and the column's count and **Show all** number leave them out.

It rests as a strip under the columns that reads **Parking Lot**, how many are
parked and where: *6 parked*, *Draft 2 · To Do 4*. With nothing parked in the
tab's scope there is no strip. When no column but a done one holds a ticket,
the note at its right end reads *Everything in view is parked*.

Press the strip, or focus it and press **Enter** or **Space**, to open it. A
cell opens under each column but a done one, as wide as that column, and the
lot takes two fifths of the board's height. Each cell scrolls by itself. A cell
loads as many cards as a limited column does, and **Show all** loads the rest.
The lot stays open through the board's own refresh, a reload and **Back**.
Opening the board afresh starts it closed, and nothing about it is saved.

A ticket goes in when it, or something above it, is set to
[Paused](issues#priority), and comes out when that is set back. A card in the
lot is read and opened like any other, but it cannot be dragged, and nothing can
be dropped there. Its status can still be set from its peek or its page. A story
or childless work ticket that its parent draws as a dot goes where the parent goes.

Set a ticket to **Paused** from its peek or [the console](#the-console) on the
board and its card leaves its column at once. A chicklet in the corner reads
**AER-12 parked**, with **Undo**. **Undo**, or **⌘Z** (**Ctrl+Z**) on the board,
puts back the level the ticket had of its own, **Inherit** included, and the
card returns to its place. It takes back parkings and moves newest first. If
the ticket's priority has been set again since, **Undo** changes nothing and the
chicklet says so. Setting another level on a parked ticket brings its card back
at once. Parking an epic or story takes what follows it out of the columns with
the board's next read. A ticket in a done or deferred column, or already parked,
raises no chicklet.

A card in the lot says why it is parked. Its first mark is a `⏸` and a few
words: the time it has been parked (`12d`) where the ticket was paused itself,
`with AER-12` where a ticket above it was, and `with its project` where its
project was. Where the ticket above is one you may not see, the mark reads
`with a ticket above it` and shows no key. Hovering or focusing the mark gives
the whole sentence, such as *Parked 12 days ago by Cass Nebula*, and leaves out
*by* where nobody is recorded. Where the ticket was parked to wait for a
decision, the sentence ends with it: *Parked 12 days ago by Cass Nebula.
Waiting for: Has the payments provider approved our account?* The mark itself
stays as short as it was, and a ticket parked under an epic says the same,
naming the epic as it always did. Where the question is on a ticket you may not
see, the sentence says *Waiting for a decision on a ticket you cannot see* and
shows no key or words. The peek and the issue page say the
same in one line under the title, and add what brings the ticket back: set its
priority, resume the ticket above it, or ask an owner to resume the project.
The question there is a link to the ticket it is asked on; the peek holds it to
one line and the issue page shows it whole.
Once that question is answered, the mark reads `answered 3d` in place of how
long the ticket has been parked, and the line and the mark's title add the
whole answer and how long ago it was given - with no answer and no name where
the ticket the question is on is one you may not see.
A ticket that is not parked has no such line.

A person can pick a day to look at a parked ticket again. It is set on the
parked line, in the peek or on the issue page, of a ticket whose own pause
waits for a decision: a date under the line, **Set** to save it and **Clear** to
take it off. Nothing is saved until **Set** is pressed. The day can be today or
later. Where a day is set, the line ends *Look again on 3 March.* and the card
wears a small `🗓` beside its `⏸`, and the mark's hover sentence ends *Look again
on 3 March* too. A ticket parked under an epic says the epic's day in the same
words, with no control of its own: the day is set on the ticket that waits.
Answering the question keeps the day, and lifting the ticket's pause clears it.

A parked card wears no age chip and no aged tint, and a due date on it is drawn
as a date and never as late. Its `?` mark for an open question and the runner's
mark for a claim stay as they are.

Nothing in the lot is worked, counted or timed. No runner picks up a parked
ticket, the column counts leave it out, its card wears no
[age](#cards-show-their-age), the flow view draws no band or arrow for it, and
**Needs a person** never matches it.

The strip follows the tab's scope and the board's filters. Its number is the
number of cards the open lot draws, and under a filter that matches none it reads
*none match the filter*. Asking [the console](#the-console) for a parked ticket,
or pressing **Show it on the board** for one in the work queue or the merge
trains, opens the lot and rings the card. Moving a parent to a done or deferred
column lists its parked children with the rest, whether the lot is open or not.

A phone's stacked board draws the lot as one more section after the last
column, not as a strip. Its head reads **Parking Lot** and how many are parked,
and it is closed until it is pressed. Open, the cards are grouped under the dot,
name and count of each column that has any, and a tap on a card opens the issue.
A card there wears the same `⏸` mark and words. A group with more cards than the
page loads has **Show all**. It stays open through **Back** and follows the
filters and the console as the strip does. The **Full board** on a phone draws
the strip and cells. Parking a card on the stacked board moves it into that
section and raises the same chicklet and **Undo**.

A paused card in a done column is not parked: it stays there, faded, with the
bare `⏸`, as the card under the cursor in a drag is drawn.

## Narrowing the board

On a desktop window the header is one row, left to right: **Search**,
**Project**, **Types**, **Needs a person**, **Contributions**, **…** (More filters), the count
(*N of M*) and **×** (Reset filters) while a filter is set, then Go to Work,
the work queue, the flow view and the merge trains. New issue is not in this row: it is the
**New** button in the top bar, first in its right-hand group, on every page (a
plus alone where the bar is short of room). The
work queue also opens from [the console](#the-console) with `>queue`. The train button, after the flow view, opens
[the merge trains](#the-merge-trains) with `>trains`. **Search** rests narrow
and widens while you type in it. **Project** shows only its key (or **All**)
when closed, and its open list keeps the full names. **Types** opens a checkbox per
type, each with the number of cards it holds; hovering a row shows **Only**,
which keeps that row alone (on a touch screen it is always shown). **All** and
**None** sit at its foot: **None** leaves the board blank on purpose, with the
count reading *0 of N*, and **×** brings every type back. The choice, None
included, is remembered in this browser; a choice saved as every type but `work`, or but `work` and `shaping`, or but `work`, `shaping` and `screening`, and so on back through `brainstorm` and `ambition`, reads as all ten. **Needs a person** (tooltip: "Cards only a person can move")
shows only the cards a person has to move: ready human work (a card set to
**Human**, not **Local**, that is not paused, has no start date ahead and waits
on nothing open; blocked human work wears a hollow grey ◇ whose tooltip says
why, and is left out), a card holding a question nobody has answered, and a card whose
row in the work queue no pass and no live runner will move - a deadlock, a step
with no playbook, a stall, a ready step no live runner can take, or a step
waiting on a person. It does not show a card waiting on a dependency, a full
WIP section, a family or its turn, a running session, a merge train's head that
a live runner drives (it reads **Building**), nor one the queue does not read. An
epic shows when it, or a story it carries, qualifies. Human work and questions
show at once; the cards that need the queue appear once the queue lands, and a
failed read shows its sentence beside the board. It works with the flow view on
or off, and is not remembered between visits. **Contributions** has three
choices: **All** (the default, a contribution drawn with everything else),
**Only** (just the cards with a contribution record) and **Hidden** (every card
but those); the count and **×** treat it like any other filter, and the choice
is remembered in this browser as the types are. A contribution's card wears a
mark beside its type glyph and names where it came from; see
[Contribution](issues#contribution). Dropping one into a column that merges pull
requests asks first. **…** opens the filters kept
out of the row: **Category**, **Assignee** and **Filed by**. The button is lit
while any is set, its tooltip names them, and the count and **×** include them.
**Category** is *Any*, *Feature*, *Bug* or *None*, and it reads the card's own
category, never its type, so a bug-type ticket with no category is under
*None*. An epic that draws its stories inside its own card stays when it or one
of those stories matches. **Filed by** lists everyone who
filed a card on the board, hidden cards included, each with the number of cards
they filed, sorted A-Z. **Only**, **All** and **None** read as they do in
**Types**, and **None** leaves the board blank with the count reading *0 of N*.
A name nobody has a card for any more drops out of the choice. None of the three is
remembered between visits. **×** returns every filter to its default and is
drawn only when one is set. On a phone the row folds everything past the search
box behind **Filters**, a button at the right end of the search box's line. The
section it opens holds the filters (**Category**, **Assignee** and **Filed by** stay inline
beside the others, and **×** is there), then Go to Work or Pause with its status,
then the work queue, the flow view, the merge trains, the health strip's button and the view
switch. While a filter is set the button is tinted and the count (*N of M*) is
drawn beside it. See [Hatch on your phone](hatch-on-your-phone) for the whole
section.

**Open in Search** is the last control in that row (last in the **Filters**
section on a phone, where it spans the row), and it is drawn only while a filter
is set and at least one card shows: a filter that shows no card, such as **Types**
or **Filed by** at **None**, has nothing to open. It opens Search in the same tab
with the filter written in the box as [HQL](hql#the-search-page), in the order
**Project**, **Types**, **Category**, the **Search** box, **Assignee**, **Filed by**,
**Contributions**, then the Done column's fold, joined by "and". **Types** at All writes nothing; one type
reads `type = bug` and several `type in (bug, task)`. A **Search** box holding
one issue key some card carries or hangs under reads
`(key = AER-12 or parent = AER-12)`; anything else reads as `title ~ "words"`,
with terms that hold no letter or digit dropped. Names are quoted, **Project**
and a key are not. A board that folds old Done cards writes
`(closed is empty or closed >= -48h)`, so Search finds the same issues. The
button's tooltip names what stays behind. **Category** reads `category = bug`, and *None* reads `category = none`. **Contributions** at **Alone** reads
`contribution is not empty` and at **Hidden** `contribution is empty`.

One part of the filter stays behind, because Search cannot ask for it:
**Needs a person**, which Search cannot ask because it is partly the work queue's reading. Search says so under its box, beside the sentence that it carried the
board's filter. The match is not exact, and the page says in what ways: words
match the title only, where the board's box also matches the key, the type and the
parent's key; `assignee = "name"` matches a person and a key of the same name;
the person's own to-do lists can appear when **Types** is **All**, since HQL
cannot leave them out; and HQL refuses a query over 1,000 characters, so a very
long box shows Search's sentence about it instead of results. Back returns to the
board with the whole filter as it was - the box, **Needs a person**,
**Category**, **Assignee** and **Filed by** included - kept on that history entry and nowhere
else, so it is forgotten once the entry is.

The **Project** picker is drawn only when Hatch has more than one project,
and **All projects** is a choice like any other. It and the type filter are
remembered per browser, in `localStorage`, across pages, reloads and
restarts. A `?project=KEY` link opens that project whatever this browser
remembers, and the browser remembers it afterwards. A second control in the
bar scopes the whole tab to projects: see
[Scoping a tab to projects](#scoping-a-tab-to-projects). Under a scope the
picker lists only the scope's projects, its empty choice reads **All in
scope**, it is not drawn when the scope holds one project, and a
`?project=` or remembered project outside the scope is dropped.

A column that shows no card is drawn at half the width of one that does, so
empty columns stop pushing the busy ones off screen. That covers a column with
no cards at all and one whose cards the current filters all hide (it still says
*N hidden by the filter*). It widens again, with no reload, the moment a card
shows in it: a filter cleared, a card filed, moved or dropped in, a live update.
A column whose only cards are folded behind **+ N waiting** keeps its full
width, since the fold is work one click away. A drag does not widen the narrow
columns; each is still a full-height drop target. The phone's stacked layout
is unchanged.

A filter or a search only sees the cards the board has loaded. Over a limited
column (Done, Draft, Breakdown or Backlog) that shows only 30 cards, a column
with more behind it says *The
filter may match some of the N cards not loaded.* and offers **Show all** under
it, the same press as above. While a filter is on, the header counts the cards
that match among the loaded ones.

On a touch screen, press and hold a card until it lifts, then drag it to a column. A quick tap opens the issue and a swipe scrolls the board. Hold a lifted card near the top or bottom edge to scroll.

## Scoping a tab to projects

Above the board, the bar carries a second control: which projects *this
browser tab* is looking at. Scoped, it shows each project's mark and key,
filled; unscoped, it reads **All projects** in an outlined pill, its caret
turning over while the panel is open. Opening it shows every
project as a checkbox — ticking or unticking one writes the scope
immediately, and unticking the last one means every project again, same
as never scoping at all.

Each row also carries that project's level, next to its name. An owner of
the project sees three buttons, in this order: a green up arrow that
expedites it, a muted down arrow that makes it low priority, and a pause mark
that pauses it. The down arrow's label reads *Deprioritize* and, on a low
project, *Stop deprioritizing*. A glyph is outlined when the project is not at
its level and filled solid when it is; it half-fills while the pointer or
the keyboard focus sits on it, before anything has changed. Pressing the
arrow on a normal, low or paused project expedites it; pressing it again on an
expedited one sets it back to normal. Pressing the down arrow on a normal,
expedited or paused project makes it low; pressing it again on a low one sets
it back to normal. Pressing pause on a normal, expedited or low project pauses
it; pressing it again on a paused one sets it back to normal. Only one level
holds at a time, so pressing a different glyph moves the project straight to
that glyph's level, with no stop at normal in between. The row redraws at once
on a press, and if the write is refused the row goes back and the panel shows
the refusal's own sentence. Anyone who is not an owner sees a plain mark
instead — one filled glyph, titled *Expedited*, *Low priority* or
*Paused* — and nothing for a project at its normal level. A paused project
stops the clock on its issues: see *Cards show their age*.

Beside the trigger, never inside it, a small cluster says which projects are
expedited, low or paused without opening the panel. A green up arrow leads a
run of pills, one for each expedited project; a muted down arrow leads a
second run for the low ones; a pause mark leads a third for the paused ones.
Each pill is in its project's own colour and carries its key, and the pills
overlap slightly, the first on top. Hovering a run names it, as
*Expedited projects: …*, *Low priority projects: …* or *Paused projects: …*.
Nothing is drawn when no project is expedited, low or paused. The same glyphs
also sit inside the trigger, before its caret — the down arrow between the
other two, when any project is low — so pressing one opens the panel like the
rest of the trigger. An owner sees an **×** on a pill when the pointer or focus is on it
(always, on a touch screen, which has no hover); pressing it sets that
project back to normal and the pill goes at once, with no reload. Anyone who
is not an owner sees plain pills, each titled with the project's name, and no
×. Where the top bar is short of room the pills are not drawn, and shorter
still the trigger is compact ([the order the bar folds
in](getting-started#the-top-bar)). Compact, it reads **All** when
unscoped. Scoped, it shows the first project in scope as
its chip, then **+N** for the others, though its hint and its accessible name
still give every project's name. The glyphs still ride inside it, before the
caret. To set a project back to normal where there are no pills, open the panel and press
that project's glyph on its row. No strip is drawn under the bar.

The scope lives in the address bar, as `?scope=KEY,KEY` — project keys,
comma-separated. A link you click carries the tab's own scope forward; a
link you paste or are sent means exactly what it says, with no
browser memory behind it, so two tabs can hold two different scopes at
once. Projects, Statuses, Playbooks, Runners, Get the runner,
Users, Settings and Docs ignore it — none of them is an issue
list. Later sections on this page, and this app's other pages, say where
else it reaches.

In a Hatch with three projects, `AER`, `FIL` and `GEO`, three tabs can each
look at one of them:

1. Open the board. The control reads **All projects**, with every box ticked.
2. Untick `FIL` and `GEO`. The address gains `?scope=AER` and the tab's title
   becomes `AER - Hatch`.
3. Duplicate the tab. The copy opens on the same address, so it starts on the
   same scope, `AER`.
4. In the copy, tick `FIL` and untick `AER`. Its address becomes
   `?scope=FIL` and its title `FIL - Hatch`; the first tab is untouched.
5. Duplicate once more and, in that copy, untick `FIL` and tick `GEO`. Its
   address becomes `?scope=GEO` and its title `GEO - Hatch`. Three tabs,
   three scopes, three titles, side by side.

An issue's page is the exception: its tab reads `Hatch - ` and the issue's
key and title, such as `Hatch - AER-12 Order form`, whatever the scope. Leave
the page and the scope's title comes back. See
[Keys and numbering](issues.md#keys-and-numbering).

**A link you click keeps the scope; a link you paste means what it says.**

On the board, cards of projects outside the scope are not drawn, and are not
counted in *N hidden by the filter* (nor in *N of M*), because the scope sits
upstream of the filter row. **New issue** offers only the scope's projects
and opens on the first of them when the filter and the remembered project are
outside it. **Go to Work** starts your runners; the project a runner works in
is its own `--project`, set where it is started, not here.

An issue outside the tab's scope still opens from a link, says so under its
header, and offers to add its project to the tab in one press.

**Search → Bulk edit** changes only what Search found, and in a scoped tab
that is the scope's issues: its Project facet lists the scope's projects and
its hits are theirs. Its *move to project* target
is deliberately not narrowed, because moving an issue out of a scope is an
edit, and the result names the issues that left. **Manage → Import** offers
only the scope's projects in its Project chooser, and has the project already
chosen when the scope holds one. See
[Import and bulk edit](issues#import-and-bulk-edit).

**Track → History** and **Agents → Leaderboard** follow the scope too.
[History](watching-the-loop#history-and-the-work-log) lists only the events
of the projects in scope, and the
[Leaderboard](watching-the-loop#leaderboard) covers only the sessions run
against their issues.

**Plan** follows the scope too. Its project picker lists only the scope's
projects, reads **All in scope**, and is not drawn for a one-project scope;
picking none draws the epics of every project in scope. A `?project=` outside
the scope is dropped from the address.

**Search** follows the scope too. Its Project filter lists only the scope's
projects, reads **All in scope**, and is not drawn for a one-project scope;
with none chosen the results are those of every project in scope. A
`?projectId=` outside the scope is dropped from the address.

**Search** also finds an issue by a title it used to have, not only its
current one. A result found that way lists the old titles under the current
one, newest first, and reads "previous title" under Matched.

**Search**'s one box takes either HQL or words, and shows which it was read
as under the box, with a control beside it to force either reading. See
[the Search page](hql#the-search-page).

**Track → Dreams** follows the scope too. Its list holds the dreams of the
projects in scope and every dream that leans toward no project, which always
shows. Its one **Project** picker, above the composer, lists only the scope's
projects after **No project**. A `?projectId=` outside the scope is dropped
from the address. See
[Dreams](dreams#finding-one).

**Reports → Timeline, Cumulative flow, Changelog and Consumption** follow the scope too.
Each one's project control lists only the scope's projects, and is not drawn
for a scope of one project. See [Reports](flow-wip-and-the-battery#reports).

## The console

Press `/` on any page and a prompt opens over it. Type an issue's key
(`HA-3`, `ha-3` or `ha3`), its number (`3`), or words from its title, and the
list narrows as you type. A title word matches from the start of a word in
the title - `dash` finds "Dashboard filters", but `ash` does not. **↑↓**
move, **↵** opens the highlighted row and **esc** puts it away. Paste a whole
key (`HA-455`, any case, with the hyphen) and press **↵**, and you land on that
issue at once, with no lookup first, even before the list has filled: on the
board, a card the board holds is peeked, and any other key opens its issue
page, which says so when the key names nothing. Move the highlight with
**↑↓** or the mouse first, and **↵** takes that row instead. Hold **⌘** with
**↵** (**Ctrl+Enter** elsewhere; **Shift** or **Alt** with **↵** work too) and the
same row opens in a new tab, in this tab's scope, while this tab stays as it
was, with no card peeked. The installed app has no second tab, the command
list has no page to open, and the question after a move is answered, so in
those three a held key does what **↵** alone does. The last row,
**Search everything**, carries what you typed to the Search page, verbatim -
read there the same way Search always reads a box, HQL included - the way to
find an issue by a title it used to have, since the console itself matches
current titles only; with a held key it opens Search in a new tab. A key or a number finds closed issues too, not only the
ones on the board: each project knows the highest number it has handed out,
so typing `455` lists issue 455 of every project that got that far, at once.
The rows for keys the page already holds show their titles right away; the
rest show the key with a dim `…` where the title goes, and fill in a moment
after you stop typing, when the console asks the server once. The rows run
most recently active first: the board's own matching cards at once, and the
rest in that order when the server answers, so a number shared by an old closed
issue and one being worked on now lists the one being worked on first. A key
typed whole, `ha4` for HA-4, still leads. When the numbers name a key the page
holds no card for, the console asks; when it holds a card for every one, it
sends nothing. The highlight stays on the first row until you move it, however
the answer reorders the list. More than fifty
keys say `50 of 112 — keep typing`. It is not a
shortcut while you are typing:
`/` in a text box, a description editor, or the board's own search box is a
slash.

Press `?` and the console opens the same way, on its help list: the prompt
already holds `?`, and the list names the prefixes and then the keys: `/`, `?`
and **⌘P**. **Backspace** empties the prompt and the console lists issues, as if you
had typed the `?` yourself. Like `/`, it is a character while you are typing:
in a text box, a description editor or the board's search box, `?` types `?`.
It opens nothing with Ctrl, Cmd or Alt held, and nothing under a dialog other
than the board's peek, or while a card is being dragged.

Press **⌘P** (**Ctrl+P** elsewhere; either works on every platform) and the
console opens, in place of the browser's print dialog, wherever `/` opens it and
from a text box, a description editor or the board's search box too. On a Mac,
Ctrl+P in a text box is the caret key (up a line) and is left alone, in the
console's own prompt as well. Under a dialog other than the peek, and while a
card is being dragged, it prints as before, and so does the report's print view
(`/ambitions/print`), which has no console. With the console open, **⌘P** again
closes it and opens the print dialog once the console is off the page, the same as
`>print` (**Print this page**). When the chord opened the console, its footer
shows `⌘P print` (`Ctrl+P print` elsewhere), and the help list says the same in
two lines: the chord also opens the console, and again, or `>print`, prints the
page.

Press `c` on any page and the New issue dialog opens, with its title box
empty and ready to type in. It is the same dialog the top bar's **New issue**
button opens, and the button's tooltip says `c`. There is one dialog, and it
serves every page. On the board it opens on the project the board's filter
names, offers the projects the filter offers, lists the board's own cards as
parents and its own columns for **Starts in**, with no read of its own. On any
other page it opens over that page, on the tab's first project and offering
only the tab's projects, and reads the board for its parents and columns.
What you typed and closed is still there when you open it on another page, in
either direction. The dialog opens with a plain title bar, which
titles the dialog by project and type, as in *New story in AER Aerie*. Under it
a band in the chosen project's colour holds **Project** and nothing else, and
**Type** is the first field below the band. Picking
another project or type changes the title and the key in the footer, and
another project changes the band's colour; the three presses in the footer, **File it**, **File and open** and **File
and open in new tab**, wear the project's colour too.
**File it** files the issue and leaves you where you are, with a chicklet
in the corner; **File and open** files it and goes to the new issue's page, with
the tab's scope kept. On the board it reloads the board first, so Back returns
to a board with the new card drawn. **File and open in new tab** files it and
opens the new issue's page in a second tab, with the scope kept, while this tab
stays on the page it was on, as **File it** leaves it. The first two presses are on the keyboard,
from any field in the dialog, the description editor included: **⌘↵** or
**Ctrl+Enter** presses **File it**, and the same with Shift held presses **File
and open**; the third has no chord. On a phone the three presses stack in the footer. Like `/`, it is a letter while you are typing:
in a text box, a description editor or the board's search box, `c` types `c`.
It opens nothing with Ctrl, Cmd or Alt held, so Ctrl+C and Cmd+C still copy,
and nothing while a dialog, the peek or the console is open, or while a card
is being dragged. The dialog opens on *epic*; a
type you pick and file carries to the next filing for as long as the tab is open,
whatever the page.

While you file one issue you often notice another. A button, **Another new
issue**, sits on the dimmed page beside the last dialog, outside it, and opens
another New issue dialog to its right. There can be up to three at once, in one
row on one dimmed page, each as wide as the others and none wider than a lone
dialog; the button is drawn only while one more would still be wide enough to
use, so on a narrow window there are fewer, and on a phone there is one dialog
and no button. A new dialog opens as a first one does, on the default project
with its title box focused. Each is its own: its project, type, fields,
attachments, error line and probable key are its own, a refusal shows in the
dialog that was refused, and a file dropped on one attaches to that one. Filing
one, or cancelling it, closing it or pressing Escape in it, closes that one
alone, and the others keep what was typed and close up the row. **File and
open** in one goes to the new issue's page and leaves the others open over it.
A dialog closed without filing keeps what was typed, and the next one opened
brings it back. Making the window narrower closes nothing: a row too wide for
the window scrolls sideways. In a dialog that is narrow, Priority and
Pre-approval and the footer's presses stack, as they do on a phone, whatever
the width of the window. A click on the dimmed page closes the dialog only when
it is the only one open.

The dialog's **Starts in** field sits between **Parent** and **Who works it**. It
draws the columns a new issue may be born in, in board order, with the leftmost
pressed: a new issue starts there unless you press another, and a dialog you
leave alone files exactly as it always has. A Deferred or Done column is not
offered. A Protected column is shown but disabled, with the reason as its
tooltip, unless you are an owner or approver of the chosen project; change the
project and the blocked columns are checked again, and your pick stays where it
is still allowed and falls back to the leftmost where it is not. Filing into a
column whose WIP section is full is refused, and the dialog stays open and
shows the server's own sentence. The steps wrap onto further rows on a phone. **Who works it** offers four steps,
Inherit, Human, Local and Agent, and says in its hint what Local means.

Press Escape on the board and the flow view's banding goes off, and the band
button reads unpressed. Escape goes to the smaller thing first: with a dialog
open (a card's peek, the work queue, New issue) the first Escape closes the
dialog and the banding stays, and the second turns it off. With several New
issue dialogs open, the first Escape closes the one that holds focus, and with
focus in none of them the last one; **⌘↵** and **Ctrl+Enter** file that same
dialog, one issue for one press. An open filter
menu folds, and the board's search box clears, before Escape reaches the
banding. It does nothing with Ctrl, Cmd, Alt or Shift held.

The first character of the prompt says what it lists:

| Prefix | Lists |
| --- | --- |
| none, or `/` | issues, as above (`/ha-3` is `ha-3`) |
| `>` | commands |
| `?` | this list of prefixes and keys; **↵** does nothing on it |

The prompt's verb (**go**, **run** or **help**) and the status line say which
is on. A search for an issue cannot start with `>` or `?`.

A command is a sentence you can find by any words in it, in any order, ignoring
case and punctuation: `>board`, `>go board` and `>goto board` all find **Go to
Board**. Names that start with what you typed come first, then names with a part after
an arrow that does (`>todo` finds **Status → To Do** before **Go to Docs**),
then any other match. A bare `>` shows the
first eight commands, with "8 of N" in the status line, until you type.
**↑↓** move, **↵** runs the highlighted one and **esc** puts the prompt away.
The commands are:

- **Go to** each page the primary nav lists, plus **Board** and **Settings**.
  The tab's scope is kept. **Go to Users** is there for an Admin only, as it is
  in the nav.
- **New issue** opens the same dialog the top bar's **New issue** does. It is the
  one dialog every page shares. On the board it takes the board's cards,
  columns and projects, on the project the board's filter names. On any other
  page it opens over that page, on the tab's first project and offering only
  the tab's projects. A draft and the type last filed are kept from one page
  to the next. There **File it** stays on the page and leaves the
  chicklet, **File and open** opens the new issue's page, with the scope
  kept, and **File and open in new tab** opens it in a second tab and stays.
- **Open the work queue**, found by `>queue` or `>work`. On the board it opens
  the same queue the header button does. On any other page it lands on the
  board, with the tab's scope kept, and the queue open; reloading the board or
  coming back to it with Back does not open it again.
- **Open the merge trains**, found by `>trains`. On the board it opens the same
  dialog the train button does. On any other page it lands on the board, with
  the tab's scope kept, and the merge trains open; reloading the board or
  coming back to it with Back does not open it again.
- **Theme → Auto**, **Theme → Light** and **Theme → Dark**, the three choices
  of the theme switch. You stay on the page you were on.
- **Print this page**, found by `>print`. It closes the console and opens the
  browser's print dialog, so the printed page does not show the console.
- On the board only, the filter rows. **Filter → Needs a person**
  switches the same button in the filter row, and says **on** or **off** at
  its right according to what the board shows now. When the board offers more
  than one project there is a **Filter →** row per project (`>filter ha`), named as
  the Project picker names it; taking one sets the project and writes
  `?project=`. **Clear filters** is there only while a filter is set, and
  returns every filter to its default as the **×** in the filter row does. The
  console closes when you take one, and the board changes under it. Off the
  board none of these rows is offered.
- **Status** and **Status → <Column>**, offered only where an issue is in
  view. See below.
- **Ask the Assistant**, offered only where an issue is in view, like
  **Status**. It closes an open peek and opens the docked Assistant panel on a
  new conversation about that issue, without leaving the page. See
  [the Assistant](the-assistant.md).
- **Priority**, **Pre-approval** and a **Priority → <Level>** and
  **Pre-approval → <Level>** for each level, offered where an issue is in view
  and you are a person, not an API key. See below.

The console follows the tab's scope. In a tab scoped to projects, an issue
outside the scope is not listed for a key prefix or for words from its title.
Type its whole key (`FIL-1`, not `FIL-`) and it is listed first, marked
**[out of scope]**, because a whole key can only mean that issue.

### Setting an issue's status

With an issue in view, `>status` lists the board's columns, deferred ones
included, with the issue's own column marked **current**. Taking one moves the
issue there, exactly as the status bar on its page or the status picker in the
board's peek would. A bare `>` offers **Status** first, and every column is
also a command of its own, **Status → <Column>**, so `>done` and `>todo` go
straight there. **esc** in the column list goes back to `>`; a second **esc**
puts the console away.

The issue in view is, in this order:

1. the issue whose page you are on. The page hands the console its own issue
   and its columns, so this works even for an issue closed long ago that the
   board no longer shows;
2. the card the board's peek is open on;
3. the card that had keyboard focus when you pressed `/` on the board. Tab to
   a card, press `/`, type `>todo` and **↵**, and the card moves and the
   **Undo** chicklet appears.

On any other page, or on a board with no card focused or peeked, there is no
issue in view and no Status row.

A column you cannot move the issue to is listed dimmed and marked **blocked**,
and the status line says why when you land on it: only an owner or approver may
move work into a protected column, and a column that merges the pull request
needs the issue to have one. **↵** on it does nothing. The current column says
**Already in <Column>**. These are the same reasons the status bar gives.

When the move closes or shelves an epic or story that has open work under it,
the console asks, in place of the dialog the page would open:
**Close its 3 open children too?** (**Shelve** for a deferred column), with
**Yes** and **No**. **Yes** moves them too and the page's progress shows it;
**No** and **esc** leave them where they are. A refusal for some of them is
said in the status line and the question stays, and **Yes** again is safe.
Either answer puts the console away.

A refusal from the server shows in the status line in its own words and the
console stays open. Two confirmations keep their own dialogs: a move into a
column whose work-in-progress limit is full, and a contribution moving into a
column that merges pull requests. The console closes and the dialog opens, as
it does from the status bar.

What opening a row does depends on the page. On the board the card is ringed
and peeked, or peeked alone when the board's filter is hiding it, and on the
board `/` also opens the console over a peek that is already open. On every
other page the row opens the issue's own page, with the tab's scope kept on
the address. Off the board, opening the console sends nothing: typing a key
and pausing asks the server once, and rows already listed stay while it
answers.

### Setting an issue's priority and pre-approval

With an issue in view, `>priority` lists the six priority levels and
`>pre-approval` lists the three pre-approval levels, in the order the
controls on the issue's page and in the board's peek draw them. Taking one
sets it, the same call those controls make, and the page then reloads, so the
console and the mouse always agree. `>expedited` and **↵** on an issue page
sets it Expedited and the status bar's pill shows it; on the board with a
card peeked, `>paused` and **↵** sets it Paused, the card redraws, and the
peek's pill agrees, even if you set a level in the peek by hand a moment
before. Every level is also a command of its own, **Priority → <Level>** and
**Pre-approval → <Level>**, so `>expedited`, `>paused`, `>express` and `>none`
go straight there. **esc** in a level list goes back to `>`; a second **esc**
puts the console away.

The issue's own level is listed dimmed and marked **current**, and says
**Already <Level>**; **↵** on it does nothing. An inherited level is not the
issue's own, so it is not marked.

Setting **Pre-approved**, or lowering out of it, is for an owner or approver of
the issue's project. For anyone else those rows are dimmed and marked
**blocked**, and the status line gives the sentence the pre-approval control
gives: only an owner or approver of the project may set pre-approval. **↵** on
one does nothing.

Only a person is offered these rows. The controls draw a word instead of a
button for an API key, since the server refuses the write, and the console
follows. They are also absent where no issue is in view (see above).

The same two can be set on many issues at once from Search: with **Bulk edit**
on, the **Change** form has **Priority** and **Pre-approval** fields, and
**Pre-approved** there is for an owner or approver too (see
[Import and bulk edit](issues#import-and-bulk-edit)).

A refusal from the server shows in the status line in its own words and the
console stays open. A set that works puts the console away.

## Go to Work and Pause

The green **Go to Work** / **Pause** button sits leftmost in the header; on a
phone it is in the **Filters** section instead, and not drawn until that is
open. It
drives only your own loop runners — a loop started by hand or on standby
(see [Starting it at login](the-runner#starting-it-at-login)) — never
another person's, whatever your role. **Go to Work** sets each of yours to
running; **Pause** pauses the running ones. A press lands at the runner's next heartbeat: at once
if it is napping between passes, after the increment in flight otherwise.
With none of yours on, the button is disabled and the status says "No
runner"; press it to find the link to start one.

A one-word **status** sits right after the button — **Working**, **Pausing**,
**Stopping**, **Out of usage**, **Idle**, **Paused**, **Stopped**, **Off** or
**No runner** — coloured by its tone, so a fault shows. On a desktop window,
hover it for the whole line or press it to open the line with the ticket's
link and column, the project an idle loop is bound to, and, with none of yours
on, the **Start one at login** link. On a phone the whole line is drawn under the
button, inside **Filters**. It says what your loops are doing: working on a ticket;
pausing after or stopping after the ticket in hand; out of usage; idle;
paused; stopping; stopped unexpectedly; off; or no runner. When several of your loops are on it names
the one most worth saying and adds "and N more". It is blank while the runners
load, and it follows the runners poll (every 20 seconds) and every press. A
"Stopped unexpectedly" line becomes "No runner" two hours after the loop was
last heard.

## Column flags

A column's behaviour is a set of flags, ticked on the **Statuses** screen.
There are nine, and a column carries whichever of them it needs.

- **Done column** — landing here means the work shipped. Nothing is dispatched
  into one, it stamps the issue's closed time, and a dependency waits on it.
  The stock Done column ships with it ticked. A person or a key may tick it,
  and it is refused while **Protected** or **Merges PR** is ticked on the
  column.
  Ticking it also closes a [list's](lists-and-todos) todo standing in the column,
  and unticking it reopens that todo, whoever may see the list. Nothing is
  announced or filed for the todo: a list's work is not news.
- **Deferred** — shelved work. A Deferred column is not drawn on the board and
  has no drop target of its own, and the board's read sends none of its cards,
  since none is drawn; the issue page's status bar and the peek's
  status picker are the way in, and the one drag that reaches it is the dream
  cloud. Both lists also draw a second press, **to a dream**, beside each
  Deferred column, which opens the same dialog as the cloud with that column
  chosen: a remand without a drag. A board with no Deferred column draws
  neither the column's press nor this one. While a card is held,
  and only when the board has a Deferred column, a cloud reading **Remand to a
  dream** is drawn above the columns. Dropping on it moves nothing: it opens a
  dialog naming the column, the open work under the card and the dream's first
  line, and nothing is written until **Remand** is pressed. That is why it is
  safe where a column drop is not — a drag can overshoot a lane, but a
  slipped drop on the cloud only asks a question, and **Leave it on the
  board**, escape or the scrim sends nothing. A remand cannot be undone: the
  chicklet that follows names the card and what went with it, links to the
  dream, and has no **Undo**. No
  session starts work there, and the rollup leaves it out of every total. No
  stock column ships with it, any number of columns may carry it, and a person
  or a key may tick it. It is refused while **Protected** or **Merges PR** is
  ticked.
- **WIP** — whether a story, bug or epic standing in the column counts toward
  the limits in the WIP limits card above the table. In Progress and In Review
  ship with it ticked, and only a person may tick it. A tick left on a
  Deferred or Done column is ignored. An upgrade ticks the two only where the
  board still has columns of those names. [Flow, WIP and the battery](flow-wip-and-the-battery#wip-limits) covers
  what the limit is for and how to read the card above the table. A limit box
  takes a whole number, or `3x` for three per live runner; it reads back as `3x`
  and says under the box what it comes to now, `(3 × 10 runners)`.
- **Express skips** — an express issue standing here with no unanswered
  question is carried to the next column with no session. The Done column is
  never entered, and the flag says nothing about whose column anything is.
  Backlog ships with it ticked, on a board that is still exactly the stock
  seven. Only a person may tick it.
- **Parent pulls** — a child standing here is carried to the next column with
  no session while its parent stands in the column where code gets written.
  Backlog ships with it ticked. Only a person may tick it.
- **Agent files here** — an issue filed by a program is born in this column
  instead of the leftmost one. Backlog ships with it ticked. Only a person may
  tick it, one column at a time: ticking it unticks the old one. A Deferred or
  Done column is refused. With none ticked, agent-filed issues are born
  leftmost. A person who picks **Starts in** on the New issue dialog, or a
  program that names a `statusId`, overrides it for that one filing.
- **Code written here** — the column where code gets written. A dependency
  holds the move into it, a story's open tasks hold the move out of it, and
  **Parent pulls** reads the parent's position against it. No stock column is
  seeded with it ticked. Only a person may tick it, one column at a time, and
  a Deferred or Done column is refused. With none ticked, Hatch uses the
  column just left of review, which is In Progress on the stock board.
- **Protected** — only an owner or approver of the issue's project may move
  work into this column by hand: never a key, never a hop, never a dispatch.
  No stock column ships with it. Only a person may tick it, never a key. A
  Deferred or Done column is refused, and it cannot be unticked while **Merges
  PR** is ticked. Ticking it moves `Columns.AwaitingReview` one column left
  for every project on the board, not only the one adding the column, since
  that landmark steps back over any protected column it meets walking left
  from the first terminal one — see
  [a passing check approves the merge](letting-the-loop-merge-for-you#a-passing-check-approves-the-merge).
- **Merges PR** — the runner merges an issue's pull request once it stands in
  this column, current and green, with no session. No stock column ships with
  it. Only a person may tick it, never a key. It needs **Protected** ticked
  first, and a Deferred or Done column is refused.

**Runner tags** — a field, not a tenth flag: a list of [runner
tags](the-runner#what-a-runner-advertises) the column requires, the same way a
project or an issue can. They union with the project's, the issue's ancestors'
and the issue's own, the same union that gates every move a runner is
handed, in every column and on every hop — see the dispatcher's tag fold
(`docs/hatch.md`, "The dispatcher") for the exact rule. A column with none set
adds nothing to it; one with tags of its own gates every move out of it, hops
included, for a runner that does not advertise them all, and names the column
by name in the sentence it folds with. Set it in the **Runner tags** column on the Statuses screen, one tag per
line, saved the moment you leave the box; a refusal shows under the box
rather than at the top of the page. A column with tags draws them small under
its name on the board; one with none draws nothing.

## Example: an Approved column

Add an eighth column, between In Review and Done, and call it `Approved` —
every column name on this page is a placeholder, and nothing hangs on it
being this one. Tick **Protected** on it, then **Merges PR**; the second
checkbox refuses to tick until the first already has.

What that changes: a person moving a ticket into the new column by hand *is*
the approval, and the runner then merges the ticket's pull request once its
branch is current and its build is green, with no session reading the diff
and nothing spent. A ticket already pre-approved while it stood in review is
carried into the column by the approve hop above, with no person moving it at
all. [Review, pull requests and the merge train](review-pull-requests-and-the-merge-train) covers reading the pull
request itself, and the train an approved ticket joins behind whatever else
in its project is also approved.

The stock board still ships with exactly the seven columns above, and
`Approved` is never one of them. Adding it — naming an approver, and choosing
which of the forge's three shapes the repository is — is covered end to end
on its own page, not repeated here:
[letting the loop merge for you](letting-the-loop-merge-for-you).

Columns and their flags are the shape of the board. [Issues](issues) is what
moves across them: dependencies, deferring, and closing a subtree.

## Stories on epics

Stories on epics is a per-project setting that only an owner of the project
can change. An owner sets it in the project dialog, in its Board section, with
the "Show stories on epics, not the board" checkbox, and it is saved with the
rest of the dialog; anyone else sees a sentence saying what it is set to. It is
also written through the API ([API reference](api-reference)).

With the setting on, a project's stories are drawn on their epic's card
instead of as cards of their own. An epic with stories carries one dot per
story, in rank order, each coloured and titled from the column the story
stands in, and a count reading "N of M done". Only a story in the terminal
column counts as done: one in a protected column, such as a Merges PR column,
or in a deferred one does not, and a story past the done horizon is still
counted. An epic's count still includes the stories a Done column's limit left
out: they are done, so they join both numbers, though they get no dot or line
until **Show all** loads them. The header count of a Done column after **Show
all** is of the cards in that column, so it can read a little under the count
before it, because loaded stories fold onto their epic.

A story that is waiting on a person, with an unanswered question or held for
a person, draws a dark "!" in place of its dot. The count then reads
"N of M done · K needs me" (nothing is added at zero), a story's line shows
"!" and **Needs me** where the column name would be, and the strip's
screen-reader sentence adds "K needs you". A story stalled at the resume limit
is not marked.

A ticket is carried off the board exactly when the setting is on, it runs as a
story, and its parent runs as an epic standing in a column the board draws. A
story is one, and so is a [work ticket](issues#types-and-what-may-hang-under-what) with no children. An epic
is one, and so is a work ticket with children, so a work ticket can carry its
own children and still be carried by its parent. A task, a bug and a reflection
never are. Everything else keeps its own card, including a story whose epic is
missing, shelved or past the horizon. A carried work ticket gets a dot and a
line like a story, and counts in "N of M done". Whether a work ticket has
children is read from the whole tree, not from what the reader can see, so a
work ticket whose only child is in a project the reader cannot see still keeps
its card. A strip that carries a work ticket says "tickets" in its
screen-reader sentence ("3 tickets, 1 done"), judged by the children the board
loaded. A carried story is
never a card, at any column or fold stage, and the "hidden by the filter" count
on a column never counts one. With the setting off, the board draws exactly as
it always has.

The filter bar finds a carried story through its epic. Searching a carried
story's key or words from its title, the **Needs a person** switch, and the Category and Assignee filters
each draw the epic whose carried story matches. The Types and Project filters
judge the epic itself. The story is never drawn as a card.

An epic's card shows its stories two ways. Expanded, which is how every epic
starts, it draws one line under the dots for each story: the status icon in
the colour of the column the story stands in, its title cut to one line, and
the name of that column. Clicking a line opens that story's summary on the
desk without leaving the board; at phone width, where the board has no desk
behind it, it goes to the story instead.

The strip of dots and the count is a button. Pressing it collapses the card to
that strip alone and pressing it again brings the lines back. It can be
reached with Tab and toggled with Enter or Space, and it reports whether it is
expanded to a screen reader. Dragging the epic by its face still moves it; a
press on the strip is never a drag.

Which epics are collapsed is remembered per browser, under the key
`hatch.board.collapsedEpics` in its local storage. Only collapsed epics are
kept, so expanded is the default and a browser that has never collapsed one
holds nothing. A fresh browser, or one whose storage was cleared, sees every
epic expanded.

## The health strip

Above the columns, under the filter bar, a strip of five tiles shows in one look
whether work is moving, piling up, stuck or waiting on a person, and which
runners were up and doing what. On a phone it is one row of the five numbers
that opens into the tiles when tapped; see
[Hatch on your phone](hatch-on-your-phone).

The strip has one window control: **2h**, **4h**, **8h**, **12h** or **24h**.
It starts at 8h, and one choice sets every tile. Beside it a line says where the
window ends and how wide a bar is, as "to 15:40 · 20 min bars". Every
sparkline is cut into 24 bars on that one time axis, so the same bar is the
same moment on all four.

- **Moved** counts forward moves: the issues that went one column or more to
  the right. The big number is the window's count, and under it is the change
  from the window before, with an arrow: "16 vs prior 8h". More moves is green;
  fewer is amber, never red.
- **In flight** counts the issues in columns that hold work being done now. Its
  sparkline is three stacked bands: waiting, in flight and done, each read from
  the columns' flags rather than their names. The big number is the in-flight
  count, with the other two beside it. The tile's label opens the [cumulative
  flow](flow-wip-and-the-battery) report on the same window and the same projects;
  pressing the sparkline opens the dialog described below.
- **Oldest in flight** is the longest stay of an issue that has no children and
  is in flight, as a time such as `14h 20m`, or "none". A paused issue is not in
  play, so it is left out, and the time any issue was paused in its column is
  left out of its stay: the tile reads "none" when every issue in flight is
  paused. Unpausing brings an issue back at the age it had when it was paused. Under it is how many
  in-flight cards are past normal for their column, in amber with a warning
  sign, or "none past normal". The warning sign and the "N past normal" line
  are pressable, and say where they lead, as "Open the 3 issues past normal".
  With exactly one issue past normal, pressing either opens that issue. With
  more, pressing either opens the Oldest in flight dialog with its list
  narrowed to the issues past normal and scrolled into view, and does not open
  the dialog a second time. "none past normal" is plain text, and so is the line on a marked bar,
  where it is a time. On a phone the sign and the line are at least 44px tall,
  so the tile's line grows a little to hold them. The line under that names the oldest issue by key
  and column, as "AER-12 · In Review", and is a link that opens it. Point at the
  number or at that line, or focus either, and a note shows the issue's key and
  title, how long it has stood in its column, and that column's normal.

  The sparkline is stacked bands of the in-flight issues by age, across the 24
  bars: **past normal** at the bottom, **aging** above it and **healthy** above
  that, in red, amber and green. An issue is healthy for under half of its
  column's normal, aging from half up to the normal, and past normal beyond it.
  Past normal sits on the baseline because it is the band that matters. A fourth,
  grey band tops the stack, and only when an issue stands in a column that has no
  normal yet. The bands are scaled to the tallest bar, and a bar with nothing in
  flight draws nothing. On a bar the number becomes the oldest stay then, the
  second line says the time, and the line under it says the split, as "2 past
  normal · 3 aging · 9 healthy". The split is also in the tile's spoken label,
  so no band is told by colour alone.
- **Waiting on you** counts pull requests and questions waiting on a person,
  leaving out those on a [parked](questions-and-decisions#parked-tickets) ticket.
  The sparkline is steps. An earlier step leaves out what was waiting on a ticket
  that was paused then, and the time a ticket was paused is not part of its
  wait; the ticket's own pause, one above it and its project's all count. The
  big number is the count now, and under it is how long
  the oldest has waited. When nothing waits it takes the good tone, with a
  check mark that is said as "clear", and it says how long the board has been
  clear, as "clear for 3h 20m", or "clear for over 30d" when nothing has
  waited in as long as the read looks back. A question or pull request on a
  paused ticket is not counted as waiting then, so where pausing ended the last
  wait, the time runs from the pause. The line under it says how many
  moves were made in the window without a person, runners and the board
  together, as "47 moves without you". When no bar in the window had anything
  waiting, the sparkline is bars of those moves in the good colour instead of
  a flat line, and pointing at one says its count and its time. If something
  waited earlier in the window, the steps stay, so you can see when it
  cleared. When the read has no clear time to give, it says "nothing waiting".
- **Runners** draws one thin lane per runner that was up at any time in the
  window, at most eight, across the whole tile and without names: the hover
(and each cell's own tooltip) names each runner. Up now first, then most recently heard from, and a
  line under the lanes says how many are not drawn. The big number is how many
  are up of how many have a lane, with how many of those are paused underneath.
  Each cell in a lane is the most telling thing the runner did in that bar: a
  full bar is **moved a ticket** or **working**, told apart by shade; a
  dotted full bar is **let go or errored** - a stall, a drop or a failed
  session; a striped full bar is **out of usage or agent down**, from the
  state record, and the hover of an out-of-usage one names the reset where
  the record has one - `out of usage until 14:00`, in your own clock; a short bar is **idle** (up, nothing it could take) or **off**
  (no session open). An idle bar's hover says why where the board kept it:
  "idle - held by a WIP limit" when a WIP limit held the work the runner could
  have taken, "idle - nothing clear for it" when nothing was clear, and plain
  "idle" for a bar from before the board began keeping the reason; a hollow bar is **paused**, from the state record, worded
  "paused by the board" when the board itself imposed it. No cell is told by
  colour alone - every one is also a word in the hover, the key and the
  tile's own spoken label. Lanes ignore the project scope the rest of the
  board follows, but not the caller's own visibility: a runner's work in a
  project the caller cannot see reads as idle. A **Key** button at the tile's
  top right opens a legend naming all seven cells; press it, or hover or focus
  the tile. Press the lanes, or anywhere else on the tile that is not the Key,
  and its dialog opens, which draws every lane rather than eight.

Press the sparkline of **Moved**, **In flight**, **Oldest in flight**,
**Waiting on you** or **Runners**, or anywhere else on the tile that is not a link or a button,
and a dialog opens with that tile's window drawn large. On Runners, **Key** still
opens its own key, not the dialog. From the keyboard, focus
the sparkline and press Enter or Space; the arrow keys still mark a bar and do
not open it. Escape or a click outside closes the dialog and puts focus back on
the sparkline. Pointing at a tile only marks a moment, as before. Every dialog
is titled with the tile and its window, as "Moved, last 8h", and carries the
same window control: changing it there changes the strip's window too. Under it
is the chart on the same 24 bars, with times along the bottom and the scale's
top value at the side, then a legend naming every mark, then one sentence for
the marked bar - point at a bar, or step with the arrow keys, and it says that
bar's figures in words. The marks are told apart by pattern as well as shade.
The dialog draws from the same read as the strip and redraws as it refreshes.

- **Moved** stacks each bar by who moved: runners at the bottom, then a person,
  then the board. Under the chart are each one's total for the window and the
  window's total, with the total for the window before. The read has no
  per-source figure for that window, so it is one number.
- **In flight** draws the three bands, with each band's count at the marked bar
  (the last bar, now, at rest), and a link, "Open the cumulative flow report",
  to the report on the same window and projects.
- **Oldest in flight** draws the tile's age bands large: past normal at the
  bottom, then aging and healthy, and a grey band on top only when an issue
  stands in a column with no normal yet. Each band is a different pattern as
  well as a different shade, and the legend names every band drawn. The side
  scale is a count of issues, and a bar's sentence gives the oldest stay and the
  split by age.

  Under the legend is a list of every in-flight issue that has no children and is
  not paused, longest stay first, the stay being the time less any it was paused.
  A bar from before an issue was paused still counts it. Each row is one link that opens the issue, and shows its
  key and title, its column, and its time in that column. The time is also drawn
  as a bar against the column's normal. Every row shares one scale, and a mark on
  each bar shows where the normal falls, so an issue at twice its normal reads
  that way at a glance. A row whose column has no normal yet draws no bar and
  says "no normal yet". A row past normal carries the warning sign and the words
  "past normal"; the others say "aging" or "healthy". A two-way control above the
  list, **All** and **Past normal**, switches between every issue and those past
  normal alone, each side with its count. The past normal count is the tile's own,
  because both come from one answer. A list longer than the dialog scrolls inside
  it, and the dialog keeps its size.
- **Waiting on you** draws pull requests and questions apart, as two stacked
  areas, and says how long the oldest has waited now. Earlier points leave
  paused tickets and paused time out, as the tile's steps do. When nothing waits it
  says instead how long the board has been clear and since when, as a date and
  time ("since at least" when that is the read's own limit), the window's moves
  by runners, by the board and by a person, the share made without a person as
  "47 of 49", and how many issues were done in the window.
- **Runners** draws every lane, not eight: one row for each runner the read
  answers, with its name, whether it is up, paused or not up now, and when it
  was last heard from ("last heard 3h 10m before 15:40"), then its 24 cells,
  larger than the tile's, each with its own tooltip. The legend's seven lines show
  in the dialog with no button press, each beside a swatch of its cell. A side
  note says how many lanes there are. Point at a bar, or step with the arrow
  keys, and a line marks it across every row and one sentence names each runner's
  state there. With many lanes the rows scroll inside a box while the time axis
  stays in view; Up and Down scroll it when it has focus.

At rest the last three tiles show now, the bar still filling, Moved shows
the window's total, and Runners shows how many are up now. Point at any bar,
on any tile, and every tile marks that same moment: each number becomes its
value then, and the line under it says the time. On Moved the hovered bar's
count is split by who moved: a runner, a person, or the board. On Runners a
popover under the tile names every drawn runner's state at that moment. Move
off and the window's own numbers come back. From the keyboard, Tab to a
sparkline and use the left and right arrows to step a bar, Home and End to
jump, and Escape to clear. Every tile also reads sensibly from its text
alone, with its arrow or warning said in words.

Colour follows meaning, not direction, and no tile says anything by colour
alone. Light and dark each have their own values.

The strip refreshes with the board, every 30 seconds. A read that fails leaves
the last answer drawn; it never blocks the board or puts an error over it.
A board with no history shows no strip at all, with no placeholder and no error.

The button at the right of the filter bar, beside the flow view, hides and
shows the strip; on a phone it is inside **Filters** instead. While it is hidden nothing is read. Both choices, shown or
hidden and the window, are remembered per browser, under `hatch.board.strip.shown`
and `hatch.board.strip.window` in its local storage. A browser whose storage
cannot be read opens with the strip shown at 8h.

The strip follows the tab's [project scope](#scoping-a-tab-to-projects), as the
cumulative flow report does. It does not follow the filter bar: narrowing the
cards by assignee or type leaves the numbers alone.

The bars are rebuilt from the status trail, and a few early ones are
approximate:

- A check approving a merge, and a pull request held back by a conflict or a
  failed build, count as waiting on a person in an earlier bar. Only the
  attention panel can tell the difference today.
- Pre-approval is walked up the parents an issue has now, and ignores the
  project line a level may not cross.
- A question that went to the merge level, or one awaiting its look back, ends
  at a terminal column in an earlier bar yet counts now.
- Whether an issue has children is today's answer, not the answer then.
- A parent in a project you cannot see adds no level to an earlier bar.

The last bar is exact: it is the attention control's own count.

## Cards show their age

A card that has sat in its column longer than is normal for that column wears a
chip and a faint tint. The chip is a clock and the time in the column, such as
`14h 20m`; the tint is a pale indigo over the whole card, with no change to its
border. The chip carries the words, so the mark never rests on colour alone.
Point at the chip for the sentence: "In In Progress for 14h 20m. Normal here is
under 6h (p90, last 30 days)." It looks the same on the desk and on the phone,
in the light and the dark theme, and stays readable under a flow band when the
flow view is on.

Only a column in the middle of the board ages its cards. The first column does
not, a terminal column does not, and a deferred column does not: a card waiting
in the inbox, or finished, or set aside, is not late.

Normal is the 90th percentile of the stays that finished in that column over
the last 30 days, taken over work with no children. Time paused is left out of
each stay, whether the pause was the issue's own, came from an epic or story
above it or was the whole project's. A stay paused the whole time does not count. A column shows its normal
once it has ten stays that count; before that its cards show nothing. A card is
aged when its stay so far is longer than that.

A paused card shows no age, whether it is paused itself, takes `paused` from
an epic or story above it or sits in a paused project. A card that sets its own level under a paused one
keeps aging, but not inside a paused project, whose level is its own and is not
overruled by a card's. A card in an unpaused project under an epic in a paused one
keeps aging unless the epic itself is paused. Once a card is unpaused, its age carries on from where it stopped:
every pause in its current column is left out, so a card that stood two hours,
was paused for three days and was unpaused reads `2h` and counting. Pause its
whole project and every card in it loses its chip at the next read, and the
Oldest in flight tile reads *none*; set the project back and each card returns
at the age it had. The
sentence says how much was left out: "In In Progress for 14h 20m, not counting
3d paused. Normal here is under 6h (p90, last 30 days)."

A parent waiting on its children shows nothing, since the time it sits in a
column is the time its children take.

A card that is also waiting on an answer keeps its own warm wash and border and
still shows its chip. A card moved by hand loses its chip until the board is
read again, which happens on the next poll or action.
