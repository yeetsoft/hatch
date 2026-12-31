---
title: Ambitions
section: Concepts
order: 22
summary: Take an idea to a running ambition in the browser, then every part of how an ambition works.
---

An ambition is the largest aim Hatch tracks: what you are driving at, written as a few capabilities that each say how anyone would tell it is true. Sessions carve epics under it, a pass at a time, and check every capability against the trunk until all of them hold. Take an ambition when the aim is bigger than one epic and you cannot yet say which epics it needs; take an epic when you already know the work.

An ambition can also begin from a gap on the [Portfolio](readiness) page: **Put on the board** on an area's goal files one ambition for the capabilities in the gap that have nothing behind them.

## From an idea to a running ambition

Every step below is a press in the browser. Each ends with a link to the part further down that holds the detail. A person who works from a terminal has `hatch capability` and `hatch serves` too, and [the CLI reference](cli-reference) lists them.

### Say what you want

Open **Ambitions** in the Track menu on the nav bar, or behind the **Menu** button on a phone or a narrow window, and press **New ambition**. Pick the project if the dialog has not already, write what you want in plain words, and add images or videos if they help. Say what you are driving at, not how to build it.

Press **Shape**. Hatch files a draft ambition and opens its page. Only a person can press it, because shaping spends a session. It needs a project with a row on the Playbooks page that shapes ambitions, and says so by name where there is none. The form is described in [Shaping an ambition](dreams#shaping-an-ambition), and [A draft ambition](#a-draft-ambition) says what happens next.

### Read what the session wrote

A session picks the draft up on its own. While it works, the row on the Ambitions page reads Shaping. When it ends, the draft has a title, a [Specification](issues#description-and-specification) and capabilities, and stands one column on, in the column after the one that shapes it (Backlog on the stock board). The row now reads Ready, and nothing runs yet. What you wrote stays in the description, in your words.

Read all three. Does the title say what you meant? Does the Specification? Do the capabilities cover it? Each capability has a short name: do the names tell them apart? Edit the Specification by hand where it is wrong. To have the session try again, move the draft back to the column that shapes it (Breakdown on the stock board).

If every session should keep to some rule, add it under a `## Principles` heading in the description, one bullet each. The session may have written some in the Specification already. [Principles](#principles) says how a session reads them.

### Make each capability checkable

On the ambition's page, the Capabilities section lists each capability as two lines: what has to be true, and how anyone would tell. You can also give one a short name, which is optional and shows above the two lines. Press **Add a capability** to add one, and use the controls on a row to edit, name, reorder or remove it.

A good capability is one a stranger could settle by looking at the trunk and saying yes or no. "Search is fast" cannot be settled. "A search over ten thousand issues returns in under a second, and the benchmark test in the repository shows it" can. If the second line reads like a hope, change it until it reads like a check. [Capabilities](#capabilities) has the limits and the rules.

### Give it a budget and a pace

Both sit on the same page. **Epics at once**, in the header card, is how many epics a pass may have open under the ambition. It reads as one where you leave it unset. The **Budget** card takes a dollar amount, which is how much the ambition may cost. A budget is optional, and with none nothing ever counts as spent.

Start small on both. You can change either while the ambition runs. [Budget](#budget) says what happens when it is spent.

### Start it

Press **Start it**, on the Ready row or in the ambition's page header. It asks first, and names how many capabilities a pass will check, how many epics run at once, the budget or that none is set, and the pre-approval level. Confirm, and the ambition moves into the implementation column and reads Running. From then on a pass runs by itself whenever the ambition has room. [A draft ambition](#a-draft-ambition) has the detail of starting it, and [Passes](#passes) says what a pass does.

### Answer the Ballot

A session that cannot decide asks you. A question that holds work on an ambition's tree appears in two places on the Ambitions page: the **Waiting on you** tile at the top, and the **On you** part of the ambition's row. Either opens the Ballot, which shows one question at a time. Press an option, or write your own answer with **Say something else**. [How the operator answers](questions-and-decisions#how-the-operator-answers) says all of what the Ballot offers.

One question to expect is about the budget. When it is spent, a pass asks whether to raise it or stop. Answering "raise the budget" raises nothing: you set the higher amount on the Budget card, and that is what lets the next pass carve.

### Watch it run

The Ambitions page lists every ambition with its stage as a pill and one sentence saying what it needs next. The stages mean this:

- **Shaping**: a session is writing the title, Specification and capabilities. The description stays as you wrote it.
- **Draft**: it has no capabilities yet.
- **Ready**: it has capabilities, and waits for you to start it.
- **Running**: it stands in the implementation column, and a pass runs as soon as a runner takes it.
- **Budget spent**: its budget has run out, so it carves nothing until you raise or clear it.
- **Complete**: the newest verdict on every capability is that it holds, so a pass has nothing left to do.
- **Stopped**: it stands past the implementation column, where no pass runs.
- **Done** and **Shelved**: it stands in a closing or a deferred column, and sits under the fold at the foot of the list.

[Stages](#stages) holds the exact rules. Each row also shows its capability bar, the epics open under it and what has been spent, and the ambition's own page lists every pass with what it judged. [Since you last looked](#since-you-last-looked) says how the page tells you what changed while you were away.

### Stop it, or change it while it runs

Four things stop an ambition from carving more work:

- Its budget is spent. The next pass carves nothing and asks you what to do.
- Every capability holds. Carving stops, and a pass still runs to judge again, in case the trunk stops holding.
- You move it out of the implementation column, to a later one. No pass runs there. Move it back in to start passes again.
- It reaches a closing column, or a deferred one.

A spent budget refuses only a new epic: an epic already open, and the work under it, finishes.

To change an ambition that is running, edit it where it stands. Add, edit or remove a capability on its page: a session can only change them before the ambition starts, so this is yours. A session then works out what the change does to each epic under it, and an epic that now serves nothing waits for you to shelve it or keep it running. Raise or clear the budget on the Budget card, and change **Epics at once** in the header card. Either gives the next pass room. [Changing an ambition](#changing-an-ambition) has the detail.

## The parts, in full

What follows is the whole of how an ambition works, one part at a time: its capabilities, the passes that check them, how a draft becomes a running ambition, what a change to one does, its budget, the Ambitions page and its principles. Each part is written to be looked up, so read the walk-through above first.

## Capabilities

A capability is one thing an ambition says has to be true, written as a
statement and a line saying how anyone would tell. An ambition holds an
ordered list of them. Each is a row of its own, not text in the description or the
Specification, so it can be counted and, later, judged.

A capability that sits in an area of [Portfolio](readiness) shows the area and
the level under its statement, e.g. *Billing, TRL 6* or
*Alerts › Email alerts, TRL 6*. One in no area shows neither.

A capability belongs to a project, and an ambition may drive it. A person or a
session can also add one to a project with no ambition, from the project's own
route, and edit, judge and remove it there; it has no position until an ambition
drives it. Through an ambition's own route, only an ambition takes capabilities,
and any other type refuses with a sentence naming it. An epic serves only the
capabilities of the ambition above it, so one with no ambition is refused until
that changes. Both lines are one line each, up to 300 characters, and neither may
be blank. A capability can also carry a short name: one line, up to 60
characters, and optional. Where it has none, the start of its statement stands
in for it - the statement whole if it is 60 characters or fewer, otherwise cut
at the last word that fits and ended with an ellipsis. Adding one appends it, or puts it at the position given and moves the
rest down. Editing changes either line or the name, reordering names every capability in
the wanted order, and removing one closes the gap. The positions always run 1 to
n.

A person can change an ambition's capabilities anywhere on the board. A session
can read them anywhere, but can write one an ambition drives only while the
ambition is left of the implementation column. A capability no ambition drives
has no such promise, so a session may write it in any column. Once the ambition is in that column, past it, done
or deferred, a session is refused: what an ambition asks for is settled before
the work starts, and changing it after is a person's call.

Each change shows on the ambition's History as its own line: added, edited,
named, moved or removed. Naming a capability, or clearing its name, is not a
change to what the ambition asks for, so it sends no session to work out what it
does to the epics in flight. An ambition that holds capabilities cannot be retyped to
anything else until they are removed. Deleting the ambition does not delete them:
they stay on the project, with their verdicts and history, and no longer have a
position. Moving the ambition to another project takes them with it, and a
project that still holds capabilities cannot be deleted.

An ambition shaped before the capability rows existed may still carry a
`## Capabilities` heading in its Specification, with a table of its own under
it. That table is never read: passes judge the capability rows above, not
prose in the Specification. Where the heading is still there, a note says so
at the top of the section, naming two ways to clear it - delete the table
from the Specification, or move the ambition back to the column that shapes a
draft into capabilities, where the project has one. A table in the
description is never flagged: the description is the person's, never read
for this. Saving the Specification without the heading removes the note at
once, with no reload.

A session records whether a capability holds, with what was looked at and a
sha, as one of three words: holds, does not hold, or cannot tell. A capability
carries every verdict it has ever been given, and its state - what anyone
reading the ambition sees - is always the newest one, or "not checked" with
none. A key may record a verdict in any column, including past the
implementation line that gates the rest of a capability's row: settling what
an ambition asks for is a person's call, but checking whether it holds is not.
Each verdict shows on the ambition's History too. This is a different thing
from a check session's pass or fail against a live claim, which the board
still calls a verdict elsewhere - the word is already taken, so a capability's
own is never called that on its own.

An epic may serve some of an ambition's capabilities. A person or a session
links an epic to the capabilities it serves, and only to those of the ambition
the epic hangs beneath, however many epics and reflections lie between. The
link reads from both ends: the epic lists what it serves, and each capability
lists the epics that serve it. A session may change the links in any column.
An epic cannot be moved out from under an ambition while it still serves one of
its capabilities; unlink it first. Each change shows on the epic's History as
"serves changed". Deleting the epic or the capability removes the link and
nothing else.

An ambition's own page opens with a line reading "Ambitions / " and its
title, where "Ambitions" links back to [the Ambitions page](#the-ambitions-page)
under the tab's own scope - the one way back to it from an ambition's own
page. Under that, right after Details, is a header card: the stage as a pill
and the sentence under it, the capability bar and its legend, and a row of
facts - the project, **Epics at once** (editable right there, the same field
Details' edit form and read view show under that name for an ambition), how
many passes have run, and the pre-approval level. The stage, the sentence,
the bar and the limit are read narrowed to this one key
(`GET /ambitions?key=`, see [the Ambitions page](#the-ambitions-page)), so
this card and the ambition's row there can never disagree about where it
stands. Under the header card, on an ambition that has begun, comes
[the Progress section](#the-progress-section), then the ambition's own words:
its Description, where "Principles" and "Out of scope" are headings rather than
cards of their own. Both come before Capabilities; no other type moves its
Description. Every other section below keeps the order it always has.

Both show on the issue page. An ambition's page draws a Capabilities
section above Epics: one row per capability, in order, with its statement and
how to tell, its state as one of "Holds", "Does not hold", "Cannot tell" or "Not
checked", what the newest verdict looked at, its sha, its author and its date, and the
epics that serve it. An ambition with none says so and shows the `hatch capability add`
command to start one. An epic's page draws a Serves section. For a person, an
epic that hangs beneath an ambition, at any depth, always draws it, even when
the epic serves nothing: it lists every capability of that ambition with a tick
box, its number, its statement and its state, the ones the epic serves ticked.
An epic beneath no ambition draws the section too, wherever its project has
capabilities no ambition drives (loose capabilities): they list under their own
heading, "Project capabilities no ambition drives.", below the ambition's own
when there is one, each with a tick box, its statement and its state but no
number, ticked and saved with the rest in the same **Save**.
Change the ticks and press **Save**, and the whole set is sent at once and
replaces what the epic served; the section then shows the saved set, and the
ambition's Capabilities section and the Ambitions page show it too. A refusal
appears as a sentence in the section and leaves the ticks as they were. Anybody
who is not a person, such as a runner's key, reads the list as before: each
capability the epic serves, with the ambition it belongs to and that
capability's state, with no tick boxes and no Save, and no section at all when
the epic serves nothing. An epic beneath no ambition draws nothing only when
its project has no loose capability either and it serves nothing, and no other
type draws either section. A loose capability the epic serves reads as its
project key and its statement, with no number and no link. Each state is a pill,
green, red, amber or grey, and looks the
same on Serves, on each verdict in Passes and for the outcome in Latest change.

A person signed in, or working at the console with the wall off, can add, edit,
reorder and remove a capability from the Capabilities section itself — a key,
or a browser nobody has signed into, sees the section exactly as above, with no
control on it. **Add a capability** takes a name, a statement and a how-to-tell
line, and puts the new row last. The name is optional and takes up to 60
characters. **Edit**, on a row, opens all three in place; **Save** writes them
and **Cancel**, or Escape, restores the row untouched. Emptying the Name field
and saving clears the name. A row with a name shows it above the statement, and
everyone who reads the page sees it, a key or a signed-out browser included; a
row with none shows the statement and how-to-tell line alone. **Remove**
asks first, naming the epics that serve the capability — removing it unlinks
them — and removes it once confirmed. **Move up** and **Move down** write the
new order at once; the first row has no Move up and the last no Move down.
Each control names its own capability for a screen reader and works from the
keyboard. A refusal from the server shows as its own sentence beside the
control that caused it, and what was typed stays in the field. Reordering
writes no event an ambition's History shows as a change — only an add, an edit
or a remove does — so moving a row is never something a running ambition's
session has to work out the consequences of. On an ambition that has reached
the implementation column, the section says once that a session will work out
what a change does to the epics in flight, and that naming a capability is not a
change: a name saved alone adds nothing to Latest change. The Latest change
section below shows a change the moment the write lands, with no reload needed.
The CLI door — `hatch capability add` — stays, and is what an ambition with no
capabilities yet shows in place of the form to a key or a signed-out browser.

An ambition's page also draws Epics in flight, between Capabilities and
Epics. It lists each direct child in a column that is neither terminal nor
deferred: the key as a link, the title, the column's name, and the capabilities
the epic serves as numbered badges. One line says how many are open and how many
the ambition runs at once, in the shape "2 open, runs 2 at once"; an ambition
with no limit set runs one. With no open epic the section says so. On a phone the
column and badges stack under the title. No other type draws it.

The card that lists an ambition's child issues is titled **Epics** on an
ambition's page, because the Progress name is the next part's. Every other type
keeps **Progress** for that card.

## The Progress section

Under the header card, an ambition's page says when the ambition is likely done
and how far that moved in the last two weeks. The section is titled **Progress**
and is drawn only once work has begun: where the ambition stands in the
implementation column, or in a column to its right, a terminal one included. An
ambition to the left of that column, or in a deferred column, draws no such
section, since there is nothing yet to forecast. It collapses like the others
and remembers that under its own key, apart from the card of epics.

Its one row holds a chip and a line. The chip says how the likely finish moved
since two weeks before today: "12 days sooner", "10 days later", "Steady",
"First forecast", or "Too early to say" where there is no range yet. Where every
capability is delivered it says "Complete". Its colour is one of the capability
bar's four, and its words say the same thing, so it reads without the colour.

Hovering over the chip or focusing it with the keyboard opens a tooltip. Its
heading names the period the chip compares with, such as "Compared over 16 – 30
November". Under it is one line for each day's capabilities that were added or
removed in that period, oldest first, those added before those removed:
"2 capabilities were added on 21 November". A period in which none changed lists
none.

Beside the chip is one line saying when the ambition is likely done: "Likely
done 9 Apr – 5 May, at the pace so far". The dates are in your own time zone.
Where the range rests on one pace alone, the line says which: "at the pace since
it started" or "at the pace of the last three weeks". Where there is no range,
the line says why instead:

- **Too early.** "Too early to say: 2 more capabilities must be delivered before
  there is a forecast", counting how many more are needed.
- **Complete.** "Every capability is delivered".
- **No pace.** "Nothing was delivered lately, so there is no forecast".

Every date and figure comes from `GET /ambitions/progress`, read for this
ambition alone; the page works none out. The read is made apart from the rest of
the page, so while it loads the section says "Loading…", and where it fails the
section says so in its own line and every other section still draws. On a phone
the chip stacks above the line, and nothing scrolls sideways.

### Whose words the section uses

The section has no switch of its own for this. Its words follow **Written for**
in [Report mode](#report-mode): the choice is made there, and this browser
remembers it. Where none is remembered the section reads Client, and an
unreadable stored value reads as Client too. Client is what is described above
and below: it says "delivered", and no issue key appears in the section. Team
uses the board's own words, and every figure stays the same:

- The line says "Every capability holds", "Nothing came to hold lately, so there
  is no forecast", or "Too early to say: 2 more capabilities must hold before
  there is a forecast".
- By stage heads its columns Not started, Carved, In flight, In review and
  Holds, and an amber card says "Waiting on a person".
- A card's tooltip names each epic serving it by key and then title, such as
  "HA-12 Reading the board". With none it says "Holds. No open epic serves it."
  for a capability that holds.
- The chart's legend says **Hold** and **In flight** for the two marks Client
  calls Delivered and In progress. A step's tooltip reads "2 capabilities came to
  hold, 5 hold in all", the blue bar's "Today: 5 hold, 2 in flight, of 9", and
  the sentence a screen reader hears says "hold" too.

### Reading the chart

Under the switch, set to **Over time**, one chart shows the capabilities
delivered over time against the capabilities the ambition holds. It counts
capabilities, never percentages: whole numbers stand up the side and months run
along the bottom. The legend under it names each mark the chart draws.

- **Delivered** is the green step line, tinted beneath. It runs from the day the
  ambition started to today and steps up on each day capabilities were delivered.
  A capability that held and later stopped holding is not on it, so the line only
  rises, and it ends at the count the header's bar shows as holding.
- **Capabilities in the ambition** is the dark step line. It opens at the count
  the ambition started with. Each later day that changed the count is a step,
  labelled with its size and day, such as "+1 capability, 2 Jan". Several changes
  on one day make one step. Past today the line runs on dashed, at today's count.
  Where two labels would run into each other, one is left out; its tooltip still
  says it.
- **In progress** is the short blue bar at today. It rises from the delivered
  count by the number of capabilities in flight, and is not drawn with none.
- **Today** is the black line.
- **Likely range** is the grey fan. It runs from the delivered count today to the
  scope line at each end of the range.
- **Likely finish** is the green band lying on the scope line across the same
  range.

Where there is no range there is no fan and no band, and the line above the chart
says why. The chart starts on the day the ambition started, or at its first
capability where it has no start day. It ends a week past the likely range, or
four weeks past today where there is none, and never more than 26 weeks past
today: a range that runs further is cut at the edge, with its end date written
there.

Each step of either line, the blue bar, the fan and the band has a tooltip, which
opens on hover or on keyboard focus: the day, what changed and the count after
it, or, for the fan and the band, the likely range in words. A screen reader hears
one sentence for the whole chart: how many of how many capabilities are
delivered, and the likely range or why there is none.

### The stage view

Under the likely-finish line is a switch, **Over time | By stage**, and under it
the view it is set to. The chip and the line show in both views. A first visit shows Over time,
the chart above. The browser remembers the choice, and it holds for every
ambition.

**By stage** is five columns, in this order: Not started, Planned, Building, In
review and Delivered. Written for the team they read Not started, Carved, In
flight, In review and Holds, as [above](#whose-words-the-section-uses). Each is headed with how many capabilities stand in it. A
column with none is still drawn and says "No capabilities". Each capability is a
card in the column of its stage, in position order, with its number in a dot and
its short name. The first of these that is true puts a capability in its column:

- **Delivered.** Its newest verdict is holds, whatever its epics say.
- **Not started.** No open epic serves it.
- **In review.** An open epic serving it stands in the review column, or in a
  column to its right.
- **Building.** An open epic serving it stands in the implementation column, or
  in a column to its right.
- **Planned.** An open epic serves it and none has reached the implementation
  column.

Where several open epics serve one capability, the furthest of them decides.

The dot is the one on a [report card](#reading-a-card), in the same colour for the
same state. A capability [waiting on a decision](#the-state-of-each-capability) has an
amber card and dot in whichever column it stands, and the card says "Waiting on a
decision".

Hovering a card, or reaching it with Tab, opens a tooltip headed with its number,
such as "Capability 3", that names by title each open epic serving it. With no
such epic it says "Delivered. No open epic serves it." for a delivered
capability, and "No open epic serves it yet." otherwise.

The counts agree with the header card's [bar](#the-capability-bar). Delivered is
what the bar counts as holding, and Not started is what it counts as not started.
Planned, Building and In review together are what it counts as in flight and as
waiting on a person, and the amber cards are the ones waiting. On a phone the
columns stack, each under its heading, and nothing scrolls sideways. Light and
dark both use the capability bar's own colours.

## Passes

A pass is a session on an ambition standing in the implementation column, aimed
at that column itself rather than the next one. A person starts the first one
by moving the ambition into the implementation column; after that, a pass runs
again on its own whenever the ambition has room. An ambition that has not been
started yet is a [draft](#a-draft-ambition), and a pass never runs on one.

It reads each capability against the trunk and records a verdict — holds, does
not hold, cannot tell — with what it looked at and a sha, the same way any
session records one; see [Capabilities](#capabilities) above.

It carves at most as many epics under the ambition as its own limit allows
(`wipLimit`, read as one where unset), less however many are already open,
each epic saying which capabilities it serves, and leaves the ambition
standing where it is — an ambition is never carried on by a pass, only by the
operator.

A pass that is cut short — it runs out of usage, loses its lease, is stopped
for going quiet or for running too long, or crosses the hard token limit — is
not counted as a pass, even if it recorded verdicts first. The ambition is not
folded, so the next free runner takes it; the verdicts stay in the Passes
section. A pass that carved an epic before it was cut short still counts.

Carving stops on its own once every capability's newest verdict is holds: a
key filing or moving an epic under that ambition is refused, with a sentence
saying every capability holds and nothing is left to carve. A person is never
refused this way, and an ambition with no capabilities yet is never refused
either. The pass still runs and judges again each time, since only a pass
finds out that the trunk has stopped holding — it carves nothing and comments
on the ambition that nothing was carved and why.

Once a settled ambition has reached that point, the queue and `hatch queue`
say so instead of the generic "a pass ran and nothing has opened room since":
with every capability holding, they say a pass has nothing left to do and a
person closes it; with its budget spent instead, they say a person raises it
or clears it before the next pass. An unfinished ambition whose last pass filed
nothing under it and asked no question is sent back by the board itself, with no
session: it moves to the column that shapes ambitions, and the board writes a
comment on it, "Sent back to be shaped again: its last pass, on 2026-12-07, could
neither carve an epic nor find every capability holding." The epics already under
it keep running. Once it is shaped again it waits for you to start it. The board
sends it back only where there is room for another epic and the ambition is not
waiting on a question or a change. Where no playbook shapes ambitions, or the
column that does is protected or not left of the implementation column, the board
holds it for a person instead, and the sentence says to move it back to that
column, or that a person reshapes it.

An ambition's issue page has a Passes section, after Epics in flight, reading
`GET /issues/{key}/passes` on the same tolerant terms as Capabilities: a
failure is a sentence in the section, not the page's error. Every pass is an
entry, newest first. Each is read from one work-log row that ran from the
implementation column and ended worked or with no outcome; its verdicts and
comments are the ones timed between the row's start and end. An entry is
headed by its work-log title (or the word Pass, where the row has none), its
date and the sha it judged against. Each capability it judged is a line with
the position, the state word and, where that word changed from the pass before,
a mark saying so, followed by what was looked at, its sha, its author and its
date.

A row from before the ambition had its type was an epic's pass, so its verdicts
were never recorded as data. Its entry says "Verdicts not recorded as data"
in place of the lines. A verdict timed inside no row's window is listed as its
own entry, "Recorded outside a pass", dated at the verdict's own time. The page
works that out when it reads, and nothing is stored for it. Every entry's own
comments follow, rendered the way the Comments section renders a body. The
verdict lines sit in a grid on a desktop and stack one per line on a phone.

## A draft ambition

A draft ambition is one that stands left of the implementation column and has
not been started. It is sent to the row that shapes it once, and then it waits
for a person to start it.

**What it holds.** A draft filed with **Shape** has your words as its description,
exactly as you typed them, with a link to each file you gave added after them. You
are named as the description's writer, and no session edits it. The draft has no
Specification until the shaping session writes one, so that session is handed your
words as its brief, and the files you linked are handed over with them.

**Where it stands.** A draft stands in the from-column of the row that shapes
ambitions, Breakdown on a stock board. A person files it into that column, or
presses **Shape it**, drawn on the Ambitions row and on the ambition's own
page header for a draft whose project has such a row. The press is a plain
move into that column - no session and no confirmation - and the row then
reads `shaping`. Where the project has no such row, the press is absent, and
the draft's stage sentence says the two ways on: add capabilities by hand, or
add a row that shapes ambitions on the Playbooks page.

**The row that shapes it.** Hatch sends one session at a draft standing in that
column, to the [row flagged as shaping an
ambition](playbooks#rows-that-shape-ambitions). The session is an ordinary
advance, so it ends with the draft in the row's to-column, Backlog on a stock
board. Only a flagged row on that exact move is matched, and only for an
ambition: an epic, a story, a task or a bug on the same move gets its own row,
never this one. Where the project and the board each have one, the project's wins.
The stock row tells the session to give each capability a short name of at most
60 characters. Where the runner's `hatch` is too old to take `--name`, the
session adds the capability without it and says so in a comment on the draft.

**Where it stands after.** Once the draft stands in the to-column, nothing is
aimed at it. It is not shaped again, and it is never sent to a pass. A draft
with a capability already on it - written by hand, with no session - reads
`ready` the same way, whether or not the project has a shaping row.

**What the queue says.** A draft with no flagged row for its move reads
`waits for a person to start it - move it into "<implementation column>"`,
where the quoted name is the board's implementation column. It no longer asks
for a playbook. A row that does not shape ambitions never covers a draft,
whatever its types: a row with its types left empty covers every other type on
that move, but not a draft, so a generic row into the implementation column
sends no session to it. Every other type with no row keeps the sentence it had.
An open question on the draft holds it the way it holds any ticket, with the
question's own sentence.

**Starting it.** Starting an ambition is a person's move into the implementation
column, save for one a [climb](readiness#climbs) files on a level the ladder
pre-approves, which the board starts. The press is offered as **Start it** on a `ready` row's Ambitions line and on its own
page header. Unlike Shape it, the press asks first: it names how many
capabilities a pass will check, how many epics run at once, the budget or that
none is set, and the pre-approval level, each read fresh when the press is made.
Confirming is the same plain move a drag already makes, and the row then reads
`running`. From there [a pass](#passes) runs exactly as it does for any ambition.
A person who moves a shaped draft back into the from-column gets it shaped
again.

**A climb's ambition is not shaped before it starts.** The board files it with
its capabilities already on it, so no session is aimed at it for shaping, even
where it stands in the from-column of the row that shapes, and it reads `ready`
there. Once it has been started it is shaped again like any other.

**Both presses are a person's.** Neither is a new route or a new permission -
each is the ordinary move route, gated the way a drag into that column already
is, and a refusal (a protected column, a full one) shows as the server's own
sentence beside the press. A key is offered neither: each is a move a person
may already make by hand, and a key gains nothing from a button standing in
for a drag it was never offered either.

## Changing an ambition

A change is what happened to an ambition's capabilities since the last change
was worked out: every capability added, edited or removed, read as a group
rather than stored on its own. Reordering is never part of a change - it does
not say what anything has to be, only what order the rows sit in.

An epic beneath the ambition can carry an outcome on a change: carries on (the
epic's work still stands), not touched (the change did not reach what this
epic serves) or serves nothing (the change means this epic no longer serves
anything, usually because what it served was removed). Each comes with a line
saying why. An outcome is a record of a session's judgment, not a move - the
epic's own column stays the board's to change, same as a capability's verdict
is a record and never a move either.

This is a different thing from the word outcome on a work log row, which says
whether a session's increment moved its ticket (worked, dropped and the rest) -
the two are never the same thing, the way a capability's verdict and a check
session's are not.

Recording again for the same epic on the same change replaces the outcome and
the why; once a person has decided one, it cannot be recorded over. Each
recording shows on the epic's own History, naming the ambition, the outcome
and the why - not on the ambition's, since the judgment is about the epic.

An epic whose outcome is serves nothing waits for a person, and there are two
presses. Both are a person's only: a key cannot make either, and each answers
once per outcome.

- **Shelve it** moves the epic and the open work under it into the first
  deferred column, the way deferring them by hand would, and records the
  decision. Work already closed or already deferred stays where it is. Whoever
  waits on a shelved issue is told on their own ticket. It follows the same
  access rule as any move into that column, and it needs an epic that is still
  open.
- **Keep it running** records the decision, who made it and when, and moves
  nothing. The epic stays on the board and the outcome is closed.

Each shows on the epic's own History as `change to AER-12: shelved` or `change
to AER-12: kept running`. A shelved epic can still become a dream: the remand
door on the epic's own page is how.

**When the session is sent.** A running ambition, one standing in the
implementation column, is sent to the row marked *works out changes* when its
newest change has not been worked out and at least one open epic beneath it was
filed before that change's newest event. An open epic is a direct child in a
column that is neither done nor shelved. An epic filed after the change was
written with it in view, so it is not weighed, and on its own it sends no
session. A board with no such row sends nothing, and the ambition runs as it
always did.

The session goes ahead of an open question and ahead of the pass. With a change
and a question both waiting, the change is worked out first and the question is
answered on a later look. A full room and a pass that has already run do not
hold it, since working a change out opens no epic.

It is sent once for each change. A session that ends `worked` and names the
change on its work log row closes it, and the ambition reads as it did before.
A row that ended any other way leaves the change waiting, so it is sent again.
A capability added, edited or removed after that is a new change, and sends a
new session. A session that works a change out never counts as a pass, so it
neither settles nor holds the next one. `hatch queue` shows the row as `works
out what a change does to 3 epics`.

**On the ambition's page.** An ambition's page has a Latest change section,
after the Budget card and before Epics in flight, reading
`GET /issues/{key}/changes` on the same tolerant terms Capabilities and
Passes do: a failure is a sentence in the section, not the page's error. An
ambition that was never changed draws no section, and no other type draws
it. Only the newest change is drawn - an older one's own outcomes are never
shown under it.

It opens with what was changed, one line per event: a badge saying Added,
Changed or Removed, then the words - struck through on a removal, the old
ones struck through beside the new ones on a change, plain on an add. A
change not yet worked out says so in one sentence, "This change has not been
worked out yet. A session will work out what it does to each epic.", and
draws no epic lines and no presses even where outcomes already exist, since a
session may still replace them.

Once worked out, one line follows for each epic with an outcome: the key as a
link, the title, and the outcome - carries on, not touched or serves nothing
now - with its why. An outcome of serves nothing, on an epic that is still
open and has no decision yet, carries the two presses the epic's own page
describes: Shelve it, which asks first naming how many open issues move with
it, and Keep it running, which decides at once. Either calls the decision
route and the section reloads. Once decided, the line reads who decided it
and when, in place of the presses; an epic that has since closed or been
deferred by another door shows its column instead. A refusal from the route
is shown as its own sentence beside the presses. On a phone the outcome and
the why stack under the epic's title, and the two presses wrap to fit the
width.

## Budget

An ambition can carry a dollar budget: how much it may cost. It is optional. An ambition has none until a person sets one, and nothing asks for one.

**What it counts.** Spent is the summed cost of every session logged on the ambition and on everything beneath it, at any depth and in
any project, since the ambition began. A session that carried no price adds nothing; the read says how many there were. The budget is
spent when that sum reaches it. An ambition with no budget is never spent, whatever it has cost.

**Who sets it.** Only a person. A key can read the budget but not write it, and no other route, the edit or the bulk edit, takes one.
`PATCH /issues/{key}/budget` sets, changes or clears it: a positive number of dollars to the cent, or an empty string to clear. Only an
ambition takes one; any other type is refused with a sentence naming its type. Each change is on the ambition's trail with the old amount,
the new one and who made it.

**How spent is read.** `GET /issues/{key}/budget` adds the work log up on each read; nothing stores the figure, and the issue itself
carries neither the budget nor the spend, because the issue is read once for every card on the board. The sum is the same whoever reads it,
including a person whose scope hides a project that holds one of the ambition's epics. A session reads it with `hatch api GET`;
there is no `hatch` command for it.

**What happens when it is spent.** Once the budget is spent, a key that files an epic under the ambition, or moves one under it, is
refused. The sentence says the budget is spent and names both amounts: `the budget of AER-12 is spent - $52.00 of $50.00 - so no epic is
filed under it until a person raises it`. A person is never refused, and an ambition with no budget is never refused, whatever it has cost.
An epic already under the ambition may re-send its own parent with no refusal.

The ambition's pass reads the budget before it carves. With the budget spent it carves nothing, asks one question on the ambition and
comments the pass. The question names the budget and the amount spent, and offers two answers: raise the budget, or stop here. The
ambition's pass waits in the queue until a person answers. Answering "raise the budget" raises nothing: the person sets the higher amount
on the ambition, and that change is what lets the next pass carve. Where an answered question already says to stop at this amount, the
pass does not ask again; it still carves nothing and still records its verdicts, so the page shows what holds once the last work lands.
A pass still runs when an epic under the ambition closes, and after "stop here" it files nothing.

**Work in flight finishes.** Only a new epic is refused. An epic already open under the ambition, and the stories and tasks beneath it,
are worked as before. The budget on its own does not fold the pass: one pass has to run to ask the question. A change to the budget opens
room for the next pass, the way a change to Epics at once does.

**On the ambition's page.** An ambition's page has a Budget card, after Capabilities and before Epics in flight, and no other type draws
it. With a budget set it draws a bar, then a bold line such as "41% spent, for 1 of 6 capabilities", the dollars spent and the budget, and
a sentence that at 100% the ambition stops carving and asks, and that work already in flight finishes. The capabilities that hold come from
the Capabilities read the page already makes. Once the budget is spent the card says so in words as well as by the bar's colour. With no
budget it shows the dollars spent so far and says no budget is set; it does not warn. Where some sessions carried no price, it says how
many, so the figure reads as at least that much. A person sets, changes and clears the budget from the same card, and a refusal from the
API is shown beside the field as its own sentence. If the budget cannot be read, the card says so and the rest of the page is untouched.

## The Ambitions page

The Ambitions page, at `/ambitions`, is the first row of the Track menu on the nav
bar, and sits under Track behind the **Menu** button on a phone or a narrow
window, except for a person who made it
their home screen (below): the logo is theirs to Ambitions, and a **Board** row
stands in its place in Track, in the bar or behind that button. It lists every ambition across every
project, in one read, each with the stage it is at and what it needs next. It
follows the tab's project scope the same way Plan and Ballot do, and nothing is
stored for it.

A person may make this page their home screen, in the **Home screen** card
on the Settings page, where [Portfolio](readiness#the-portfolio-page) is the
other page offered beside the board. The root address (`/`) then opens Ambitions, and the
**Hatch** logo leads here too; the board is the default, and what a person
who has chosen nothing gets. The board is never lost to the choice: it has
its own address, `/board`, which the **Board** link, the console's
**Go to Board** and the queue command all open. A key reads the choice (`home` on `GET /me`)
but cannot change it - `PUT /me/home` takes a person only. See [the board
and its columns](the-board-and-its-columns) and
[the API reference](api-reference).

In Steer, which is [what the page opens in](#report-mode), the heading has a
primary press, **New ambition**, on both profiles. It opens a
dialog of the same name, holding a project picker, a box for the words and
**Add images or videos**; the project is already picked where the tab's scope
names exactly one, or where the board has only one. **Shape** files the draft
ambition and opens its page, as on the Dreams page, which is where the form
comes from ([Shaping an ambition](dreams)); a refusal shows as the server's own
sentence and the words stay. The dialog offers no dreams. The press files into
the column where a session shapes the ambition, which the New issue dialog does
not, and it is not drawn for a key: shaping is a person's press.

Above the rows are two tiles, side by side on a desk and one above the
other on a phone. They are the board's own tiles: the same card, the same
small heading and the same large line. Together they start and end where the
rows do. With no ambition in the tab's scope, neither is drawn.

The first tile, **Waiting on you**, is what waits on the reader. Its large
line counts the questions at the hold level anywhere on an ambition's tree,
the ambition itself included: "3 decisions", or "1 decision". Under it, a
sentence says how many open issues those questions hold and how long the
oldest has waited: "Holding 4 open issues. The oldest has waited 9 hours."
An issue held by two questions counts once, and so does a story beneath an
epic whose own question already holds it. Under a minute it reads "The
oldest was just asked." Then comes one line for every question: the
ambition, the key of the issue the question is on, the first words of the
question, and how long it has waited. The four sit on four columns, so two
lines read as a table; the whole line links to the Ballot, under the tab's
scope, and so does the **Open the ballot** link below them. With none
waiting, the tile is one sentence, "Nothing is waiting on you.", with no
large line and no link. Where the read behind the tile fails, the tile says
so in a sentence of its own, and the second tile and the rows still draw.

The second tile, **Capabilities that hold**, counts them: "N of M" is the
capabilities whose newest verdict holds, over every capability of every
ambition in the tab's scope. An ambition in a finished or a shelved column
is left out of both numbers, so a closed ambition does not read as parts done
for good; a scope holding only such ambitions reads "0 of 0". Under it, "2
more in flight. 1 newly holding this week." counts the capabilities not yet
holding that an open epic is working on, and those that hold now whose unbroken run of holds began in the
last seven days. A "does not hold" or "cannot tell" verdict between two
"holds" ends the run, so the later one starts it again.

A row is the ambition's title, linking to the ambition's own page, its
project key and its stage as a pill, and under them one sentence saying what
the ambition needs or waits for. Under that comes the summary: the first
sentence of the ambition's [Specification](issues#description-and-specification), or of its description where it has no Specification, as plain text, in ink, cut at 200
characters with an ellipsis. It skips what is not prose: comments, fenced
code, headings, tables and rules. A list marker or a `>` is dropped, a link
keeps its words and an image goes. An ambition with no description, or none
that holds a sentence, has no such line. Beside that, "N capabilities" with a bar and a
legend: one segment and one legend entry per count that is not zero, each in
its own colour, the segments in proportion to each other. An ambition with no
capabilities says so instead: "This ambition has no capabilities yet." Last,
"In flight, N of M" (M its own limit, read as one where it has none), then,
with at least one epic open, "N open, runs M at once" and each open epic by
its key, title and column, with the numbers of the capabilities it serves as
badges, or a dash where it serves none. With no epic open the third part
says so instead: "No epic is open under this ambition." With no ambition in the
tab's scope, the page says in two sentences what an ambition is - "An ambition is what you are
driving at, broken into capabilities that are each checked against the trunk
on every pass. A person starts one by saying what they want, and a session
shapes it." - and offers the same press as the heading, in place of a bare
"No ambition in scope." Last comes a fourth part, **On you**, which says what
waits on the reader and what the ambition has cost. It reads "1 decision" or
"N decisions": the open hold-level questions on the ambition and on everything
beneath it that the reader may see. Questions at the build or merge level,
answered ones, ones on closed issues and ones on
[parked](questions-and-decisions#parked-tickets) tickets are not counted. Pressing the count
opens the Ballot under the tab's scope; the row does not name the issue a
question holds, and the Ballot does. With none, it says "No decision waits on
you." in muted words. The count ignores the tab's project filter, as the
row's open epics do, so it can count a question in another project that the
tile above and a narrowed Ballot leave out; the same holds for a question
beneath an issue the reader cannot see. Below it is one budget line: "41%
spent" against a budget, "$12.50 spent" with none, and "Budget used up: 104%
spent" once the budget is spent. It leaves out the note about sessions that
carried no price, which the ambition's own page gives.

Each row is a card, and its four parts sit on four columns set once for the
whole list, so the head, the capabilities, the epics and what is on the reader
start at the same place on every row, with their first lines level; in the
epics, the column and the capability numbers also line up from one epic to the
next. On a phone the four parts of a row, and the words of a line in the first
tile, stack one above the other instead of running side by side, and nothing
scrolls sideways.

An ambition's own page draws the same stage pill and sentence, and the same
capability bar and legend, in the header card right after Details - narrowed
to that one key (`GET /ambitions?key=`), so a row here and that card can
never disagree about where the ambition stands. See
[the issue page](#capabilities) above.

### Stages

An ambition's stage is the first of these that is true of it. The server works
it out on each read, from the same rules [the queue](watching-the-loop) uses,
and finds each column by what it is ticked or where it stands, never by its
name.

| Stage | When | The sentence under it |
|---|---|---|
| Done | It stands in a terminal column. | It stands in "*column*", which closes work. |
| Shelved | It stands in a deferred column. | It stands in "*column*" and is set aside until a person moves it. |
| Shaping | It stands in the from-column of the playbook row that shapes ambitions for its project. | It is being shaped into a title, a Specification and capabilities. |
| Draft | It stands left of the implementation column and has no capability. | It has no capabilities yet. |
| Ready | It stands left of the implementation column and has at least one capability. | Nothing runs until a person starts it - move it into "*implementation column*". |
| Budget spent | It stands in the implementation column and its budget is spent. | Its budget is spent - raise it or clear it before the next pass. |
| Complete | It stands in the implementation column, has capabilities, and the newest verdict on each is "holds". | Every capability holds, so a pass has nothing left to do. |
| Running | It stands in the implementation column. | What the queue says where it is holding the pass for room, or because the last pass took what it could; otherwise: A pass runs as soon as a runner takes it. |
| Stopped | Anything else: it stands past the implementation column, where no pass runs. | It stands in "*column*", and a pass runs only in "*implementation column*". |

A board with no implementation column has no column a pass runs in, so every
ambition there that is not done, shelved or shaping is Stopped, and its
sentence says that. The shaping row is read from the Playbooks page, so a row
that only a repository's own playbook file holds does not make an ambition read
as Shaping.

A running ambition's sentence speaks for the pass's room alone.
[The queue](watching-the-loop) says everything else that can hold a pass, and a
question at the hold level also shows in the strip above the rows.

Rows are grouped by stage under a heading with the stage and its count, such as
"Running, 2", in this order: Budget spent, Running, Stopped, Complete, Ready,
Shaping, Draft. A stage with no ambition has no heading. Done and Shelved
ambitions are folded under one closed line at the foot of the list, "N
finished", which opens to show them. Inside a group, and inside the fold, rows
keep board order: by column, then by rank, then by id.

### The capability bar

The bar's four counts are read afresh on every visit, never stored, and a
capability is counted once, in the first of these that is true of it:

1. **Holds.** Its newest verdict is "holds".
2. **Waiting on a person.** At least one open epic serves it, and every open
   epic that serves it is waiting on a person.
3. **In flight.** At least one open epic serves it (and did not already
   count as waiting on a person above).
4. **Not started.** None of the above - including a capability whose newest
   verdict is "does not hold" or "cannot tell", or one never checked at all,
   as long as no open epic serves it.

An open epic is a direct child of the ambition standing in a column that is
neither terminal nor deferred, the same reckoning [Epics in
flight](#capabilities) above uses. An epic is waiting on a person when any of
three things is true of it: a question at the hold level is open on it or on
an ancestor, the ambition itself included; it is flagged dangerous and some
question, at any level, is open on it or an ancestor; or it is itself held.
A question on a story beneath the epic does not make the epic wait - other
work under it can still move - though that question still shows in the
**Waiting on you** tile above the rows. A column with no playbook is not read as waiting on a person
here; [the queue](watching-the-loop) is where that is said.

For example, an ambition with four capabilities and two open epics might
count: one capability held (its newest verdict is "holds"); one capability
in flight (an open epic serves it, and that epic has no question or hold
against it); one capability waiting on a person (an open epic serves it, and
a hold-level question is open on that epic); and one not started (no open
epic serves it, whatever its own verdict happens to be). The bar draws one
segment each for holds, in flight, waiting and not started, and the legend
beneath it reads "1 hold, 1 in flight, 1 waiting on a person, 1 not
started."

### Since you last looked

Below the rows, **Since you last looked** says what changed under the
ambitions in the tab's scope since your last visit, and how long ago that
was. Each line is its kind, then its words, newest first, and the whole line
is a link:

- **Now holds.** A capability's newest verdict became "holds": its statement,
  the ambition, and what the verdict looked at. It links to the ambition. A
  capability that came to hold and stopped holding in between draws no line.
- **Carved.** An epic was filed under an ambition: its key and title, and
  "serves #1, #2" or "serves no capability yet". It links to the epic. An
  epic that already existed and was moved under an ambition later is not a
  line.
- **Decided without you.** A [question](questions-and-decisions) beneath an
  ambition was answered by a session, went ahead on its recommendation, or was
  settled by the board after waiting too long: the key and what the work went
  ahead on. It links to the Ballot, under the
  tab's scope.
- **Asked you.** A question at the hold level was asked beneath an ambition
  and is still open: the key and the question's first line. Several on one
  issue make one line, "3 questions are waiting". It links to the issue.

The section shows at most 30 lines, and a last line, "and N more", counts the
rest. With nothing changed it is one sentence, "Nothing has changed since you
last looked." On your first visit it covers the last seven days and says so.
On a phone the kind stacks above the words. With no ambition in the tab's
scope it is not drawn, though opening the page still counts as looking. Where
what changed cannot be read, the section says so in a sentence and the rest of
the page still draws.

Opening the page in Steer is what counts as looking; opening it in
[Report mode](#report-mode) does not. There is no press to mark the
lines as read. The visit is recorded once the section has been read and drawn,
and only once for each time you open the page, so changing the scope or coming
back to the tab keeps the lines running from the same instant. A failed read
is not counted as a look. The last visit is kept for you, the person, on the
server and not on the device, so a phone and a desk agree. It is one visit for
the whole page: a look under a narrow scope counts for every project. A key
reads the changes from an instant it names, or the last seven days, and never
records a visit - see [the API reference](api-reference).

### The likely finish

For every ambition, `GET /api/ambitions/progress` says how far along it is
and when it is likely done at the pace so far. Nothing is stored: the answer is
worked out each time from the ambition's own history, the record of every
capability added, removed and judged. A client matches its rows to the
Ambitions rows by key. [The API reference](api-reference) lists every field.

**When a capability counts as delivered.** At any instant, a capability is
delivered when its newest verdict at or before that instant says "holds". It
was delivered at the moment its unbroken run of holds began: the oldest
"holds" with nothing but "holds" after it. A "does not hold" or a "cannot
tell" ends the run, and a "holds" after that starts a new one, so a capability
that stopped holding and came back is delivered from the day it came back.

**What is in scope.** The capabilities added at or before the instant and not
removed at or before it. A capability that was removed leaves the count, and
leaves the delivered count with it, whatever its verdicts said.

**Two paces.** Each is capabilities delivered per day.

- *Since the start*: the capabilities delivered, over the days since the
  ambition started. Until a full day has passed the days read as one. An
  ambition that has never started has no since-start pace.
- *Recent*: the capabilities delivered whose run began in the last 21 days
  (three weeks), over 21. A run that began exactly 21 days ago counts. Where none did, the
  recent pace is 0.

**The range.** What remains is the scope minus the delivered. Each pace gives
a finish: the instant plus the remaining capabilities divided by the pace, in
days. The earlier finish is the start of the range and the later the end, and
the range rests on **both** paces. Where one pace is 0 or missing, the range
rests on the other alone, its start and end the same instant, and says which
(**since-start** or **recent**). The answer is a pair of instants, not days:
the client draws the days in the reader's own time zone.

**When there is no range.** The first of these that is true says why, in this
order:

1. No capability is in scope: *too early*, and three more are needed.
2. Every capability in scope is delivered: *complete*.
3. Fewer than three are delivered: *too early*, and it says how many more
   are needed to make three.
4. Both paces are 0 or missing: *no pace*.

**An example.** An ambition has eight capabilities. It started on 1 November
and is read on 1 December, 30 days later. Six are delivered: three on 3, 5 and
8 November, and three on 24, 26 and 28 November. Two remain.

- Since the start: 6 delivered in 30 days is 0.2 a day, so the two that remain
  take 10 days, which is 11 December.
- Recent: the last 21 days begin on 10 November, so only the three delivered in
  late November count. 3 in 21 days is one every 7 days, so the two that remain
  take 14 days, which is 15 December.

The likely range is 11 to 15 December, resting on both paces. Had nothing been
delivered since 10 November, the recent pace would be 0 and the range would be
11 December alone, resting on the since-start pace.

**How far the range moved.** The same arithmetic, handed the same history and
the start of the period instead of its end, gives the ambition as it stood
then: `AtStart`, beside `Now`. Nothing is stored, so nothing is looked up. Where
both reads have a range, the report compares the middle of each, the instant
halfway between its ends, and says how far apart they are in whole days,
rounded to the nearest. A middle that moved by three days or fewer is
**steady**: a little drift is not news. Anything further is **sooner** or
**later**, and the number of days says which way (negative is sooner). Where
there was no range at the start of the period, because fewer than three
capabilities were delivered, this is the **first** forecast and there is
nothing to compare it with. Where there is no range now - the ambition is
complete, or too early to say - nothing is reported as moved, since there is no
slip to report.

**Why it moved.** A move comes from one of two things: capabilities delivered,
which bring the finish closer, or capabilities added to scope, which push it
out. `Because` names the second: every change of scope after the start of the
period and up to its end, one entry for each day on which scope changed, oldest
first, with how many capabilities were added and how many removed that day. A
day is the reader's day, in the offset the client sends. A verdict is not a
change of scope and is not listed. A report can read an entry as "2
capabilities added on 8 January". It is empty where scope did not change.

**A move, worked.** Read over the fortnight to 8 January, an ambition had a
likely range whose middle was 20 February at the start. On 8 January two
capabilities were added. Now the middle is 8 March: 16 days later, so the move
is **later** by 16, and `Because` holds one entry, 8 January, 2 added. Had the
middle been 22 February instead, two days on, the move would be **steady**.

**What the chart is drawn from.** The chart on an ambition's page is drawn from
three more fields of the same answer, and from nothing else. A day is a day in
the reader's own time zone.

- *Delivery days.* Each day on which a capability that is delivered now was
  delivered, with how many there were, what each one says, and the epics
  directly under the ambition that closed that day. A day with no delivery is
  left out, even if an epic closed on it. A capability that stopped holding and
  came back appears only on the day it came back, and a removed one does not
  appear.
- *Scope steps.* Each moment the number of capabilities in scope changed, with
  the number from then on. Drawn as a step line, it starts at the first
  capability.
- *Open epics.* The epics under the ambition that are open now: the day each was
  filed, its column, whether it waits on a person and why, and the capabilities
  it serves. They match the Ambitions row's.

### What landed in the period

`GET /api/ambitions/progress` also says what each ambition delivered between
`from` and `to`: the capabilities that came to hold, the epics that shipped,
and the stories that landed. It is the row's `Period`, with three lists, each
empty where there is nothing to report.

"In the period" means at or after `from` and before `to`. Something that
happened exactly at `to` is not in it.

- **Capabilities that came to hold.** A capability is listed when it is in scope
  and holds at `to`, and its unbroken run of holds began in the period. One that
  held before the period and has held ever since is not listed. One that held,
  stopped holding and held again is listed once, on the day it held again,
  whether the first hold was inside the period or not. One that stopped holding
  and has not held since is not listed, nor is one that began holding after
  `to`. Each carries its position, its statement and the `Day` its run began,
  which is the reader's day by `offsetMinutes`. They come in position order. A
  capability removed since `to` is not listed.
- **Epics that shipped.** An epic directly under the ambition is listed when it
  stands in a terminal column now and closed in the period. An epic that was
  reopened and closed again counts on its latest close. An epic under an epic,
  and one in a deferred column, is not listed. Each carries its release note, the
  positions of the ambition's capabilities it serves, and which of those hold.
  Newest first.
- **Stories that landed.** A story in a terminal column that closed in the
  period is listed when it sits directly under one of those epics, or directly
  under an epic that is still open. A story under an epic that closed before the
  period is not listed - it was reported with its epic. Nor is one under a
  deferred epic, or one under an epic of an epic. Newest first, each naming the
  epic it is under.

"Still open" and "holds" are read now, not at `to`. So on a past period, a
story whose epic closed after `to` is not listed, and a capability an epic
serves shows as holding if its newest verdict holds today. Capabilities
delivered in the period, though, are the ones that held at `to`.

### The stage of each capability

`GET /api/ambitions/progress` also says how far along each capability is. Every
row carries one entry per capability, in position order, with its short name,
its stage, whether it waits on a person and the keys of the open epics that
serve it. The stage is the first of these that is true:

- **Delivered.** Its newest verdict holds, whatever its epics say.
- **Not started.** No open epic serves it.
- **In review.** An open epic serving it stands in the review column or right of it.
- **Building.** An open epic serving it stands in the implementation column or right of it.
- **Planned.** Otherwise. A board with no implementation column reads planned
  here, unless an epic is in review or beyond.

Where two epics serve one capability, the one furthest along decides. An open
epic is one that stands in a column that is neither closed nor set aside. No
column is found by its name, so renaming every column changes no stage. The
entries are the four counts on each row of the page, drawn one capability at a
time: delivered entries are **Holds**, not started entries are **Not started**,
and the other three stages together are the capabilities in flight or waiting
on a person. The stage is the board as it stands when read; the range of a
progress read moves none of it.

### The state of each capability

Each capability entry also carries a **state**, the colour of its dot, in four
words. It is the first of these that is true:

- **delivered.** Its newest verdict holds.
- **waiting.** Open epics serve it, and every one of them waits on a person.
- **in-progress.** Open epics serve it, and at least one does not wait on a person.
- **not-started.** Otherwise.

The stage says how far along the work is, in five words; the state is four, and
is the rule behind the counts on each row, so counting the dots gives the same
**Holds**, **Waiting**, **In flight** and **Not started** as the bar. Each entry
also carries what the capability says is true now, and each row carries the first
sentence of the ambition's Specification, or of its description where it has no
Specification, and the instant the board was read.

### The project's report note

The progress report is built from figures. A project's report note is the one
part a person writes: a few sentences saying what the period was about, or what
the reader should look at first. A project holds one note, with who wrote it and
when, and no history. Deleting the project deletes it.

Any person whose scope holds the project may write it, through
`PUT /api/projects/{id}/report-note`. A key may read it and may not write it.
A note is at most 1,000 characters, and saving a blank one clears it. Saving
puts today's date on the note, also where the words have not changed: it says
they still stand. The note is plain text, and is never read as markdown or HTML.

The report reads, `GET /api/ambitions/progress` and
`GET /api/ambitions/report`, carry the note on each row of the project's
ambitions, only where it was written inside the row's period, both ends
included. An older note is not carried. In the whole report read from each
ambition's start the periods differ, so one row may carry the note and another
of the same project may not. An ambition the report does not count gives the
report no row, so a project with no counted ambition has no note in it. Report
mode draws it, as the next section says.

### Report mode

The switch beside the title, **Steer | Report**, picks what the page shows.
**Steer** is the page as the rest of this section describes it, and what the
page opens in. **Report** is a progress report to read or to show. The part in
force reads as pressed. On a phone the switch spans the page's width, under the
title.

The address holds the choice. Report mode adds `view=report`, as in
`/ambitions?view=report`, and pressing **Steer** takes it out. Any other value
of `view` opens Steer. The tab's project scope stays in the address either way.
Each press is a new history entry, so the back button returns to the mode
before, and a copied link opens in the mode it was copied in.

Report mode draws one sheet. The heading has no **New ambition**, and the
tiles, the rows and **Since you last looked** are not drawn. Opening it does not
count as a visit: **Since you last looked** still runs from your last look at
Steer.

Between the heading and the sheet is one row of controls: **Covering**,
**Written for**, **Share** and **Download PDF**, in that order. It wraps on a
narrow screen, and under a touch screen each control is at least 44px tall.

- **Covering** picks the period the report covers: **Last 2 weeks**, **Last 4
  weeks** or **Since each ambition started**. Two weeks is what the page opens
  on. The address holds it as `covering=4w` or `covering=start`; two weeks
  writes nothing, and any other value of `covering` reads as two weeks.
  The address may instead name two dates, `from` and `to`, as in
  `/ambitions?view=report&from=2027-01-01T09:00:00Z&to=2027-01-15T09:00:00Z`.
  Each is an instant, read as the server reads one: `2027-01-15T09:00:00Z`, a
  date-time with an offset, or a bare date, which is midnight UTC. With both
  there and in order, the report covers that period and no other, and the
  likely-finish read is asked with exactly those two instants. With one missing,
  either not an instant, or `to` before `from`, the report opens on the last
  two weeks, as it does for an unknown `covering`. Dates in the address win
  over `covering`. While the address names dates, **Covering** has a fourth
  choice, named for the period, such as "2 – 15 January", and it is the one
  chosen. Picking any of the other three takes `from` and `to` out of the
  address. With no dates in the address the fourth choice is not drawn.
- **Written for** is a switch, **Client | Team**, for whom the report is
  written. The address holds it as `for=client` or `for=team`. It is a wording,
  not a permission: anyone who can open the page can read either. Your choice
  is remembered in this browser, per browser and not per person, so a person
  who writes for the team is not asked again on every visit. Where the address
  has no `for`, the page opens on what the browser remembers, and on Client
  where it remembers nothing; a `for` that is not `client` or `team` reads the
  same as none. A `for` in the address wins over what the browser remembers.
- **Share** opens a menu with up to three items: **Copy link**, **Download PDF** and, for a person who may
  set a report schedule, **Post to Slack on a schedule…**.
  **Copy link** copies the page's address with `view`, `covering`, `for` and the scope all written out, even
  where they are the defaults, so the link opens the same report whatever the
  other browser remembers. On a named period it writes `from` and `to`, to the
  second, in place of `covering`, so the link opens that period on any day.
  The press says "Link copied" beside the menu. **Download PDF** is the same
  press as the one at the end of the row; see [Download PDF](#download-pdf).
  **Post to Slack on a schedule…** opens a dialog headed "Post this report to Slack". It lists every
  Slack room that carries a project in the tab's scope, from `GET /api/chat/report-schedules`, each with
  a tick box, the channel's name and what it carries. Tick a room and choose **Every** (week, 2 weeks
  or 4 weeks), **On** (a weekday), **At** (a time) and **Written for** (Client or Team); a room ticked
  for the first time starts on 2 weeks, Friday, 09:00 and Client. Under those is a tick, **Attach the
  PDF, for people in the room who cannot sign in to Hatch**: ticked, each post carries the report as a
  file as well as a message, and Save and **Post one now** send it as `attachPdf`. It is off unless
  ticked, it needs the `files:write` permission on the Slack app, and the room's card on the Chat
  screen has the same tick; see [the PDF](hatch-in-slack#the-pdf). Under the fields a line reads "Next
  post: Friday 29 January at 09:00, covering 16 – 29 January." It is the server's own reckoning, read
  again each time a field changes; where the read fails the line says so and **Save** still works.
  Times are shown and typed in your own time zone, and the browser's zone name goes with each save. A
  schedule set in another zone is shown at your own weekday and time. **Save** writes only the rooms
  whose row changed: a ticked room is set, and an unticked room that had a schedule loses it. A room
  that is refused says why under its row and the dialog stays open. **Post one now** posts to each
  ticked room with what its row shows, saved or not, and saves nothing; each room then says "Queued" or
  the server's sentence, such as that there is nothing to report. **Cancel**, the close button and
  Escape write nothing. The item is shown only to an admin, or to the local person of a host with no
  sign-in; a room's own switches (Changelog, Questions and Problems) are untouched. Rooms are added
  and changed on the Chat screen. See [the progress report](hatch-in-slack#the-progress-report).
- **Download PDF** is the last control in the row. It downloads the report as a
  file; see [Download PDF](#download-pdf).

Changing the period or who it is written for replaces the address and adds no
history entry, so one press of the back button still leaves Report mode. (A
change of mode, by contrast, is a new entry.) Changing **Written for** keeps the
dates.

The report also has a print view, at `/ambitions/print`, and it is what the PDF
prints. A person may open it: it takes the same `scope`, `covering`, `from`,
`to` and `for`, draws the report laid out for Letter paper in the light theme,
and has no menu and nothing to press. It starts with the masthead, the summary, the note, the
figures, the chart without its open-epic rows, the epics that shipped and what
**Delivered** (Team: **Holds**) and **Likely done** mean. A new page then holds
the cards, every story that landed and the titles of what is coming up. A long
report runs on to more pages.

The head of the sheet reads **Progress report** over a title:

- With one project in the tab's scope, that project's name, after its logo where
  it has one.
- With several in scope, their names, such as "Alpha, Beta and Gamma", and no
  logo.
- With no scope chosen, "Every project". Where Hatch holds only one project, its
  name instead, after its logo where it has one.

Beside it are today's date and the period the report covers, such as "29
November 2026" over "Covering 16 – 29 November 2026". The period follows
**Covering**: the last two weeks is today and the 13 days before it, and the
last four is today and the 27 before it, as in "Covering 2 – 29 November
2026". **Since each ambition started** has no one start, so it reads
"Covering each ambition since it started". A period that crosses a month names
both, as in "23 November – 6 December 2026", and one that crosses a year names
both years. Today is your own day, not the server's, and a date reads day then
month in every browser, whatever its locale. On a phone the date and the period
stack under the title.

A period named by two dates is named from its first whole day to the day it
ends in, on your own days. One from 1 January at 09:00 to 15 January at 09:00 is
"2 – 15 January" (the masthead reads "Covering 2 – 15 January 2027"), and the
one before it, from 18 December at 09:00, is "19 December 2026 – 1 January". A
start in the first hour of a day counts as the start of it, so a clock change
inside the usual two weeks does not make it 13 days. Where the period holds no
whole day before the day it ends in, it is named for that day alone, "29
January". The choice's label carries a year only on an end that is not in this
year; the masthead always does.

Every section says the period in one set of words, made from the days in its
name: seven days is "in this week", fourteen "in these two weeks", twenty-eight
"in these four weeks", one "on 29 January", and any other "from 2 to 15
January" (or "from 23 November to 6 December", or "from 20 December 2026 to 2
January"). The summary, the figures and the heading over what landed all use
them.

Where the period ended before today, the masthead gives the day it ended in
where it would give today's date, and one line under the toolbar says so: "This
report covers a past period", and which parts are as they stand today. A
capability's state is read live, so the ambitions listed, the capability
counts, the open epics, each stage, what comes next, the spend (Team only) and
the team's note are as they stand today. The likely finish, what was delivered,
what landed and why the scope moved are as they were at the end of the period.

Under the masthead is one paragraph that says where the ambitions stand. It is
built from the figures below it and from nothing else: no session writes it, so
the same numbers always give the same words. In this order, it says how many
ambitions are running, how many are complete and how many finished in the
period; how many capabilities are delivered, and how many of them in the period;
which ambition is likely to finish next, and by when; and one sentence for each
ambition whose likely finish moved by more than three days, with the reason
where the read gives one, such as "2 capabilities were added on 8 January". An
ambition is running when it is in the implementation column and some
capability does not yet hold, complete when every capability holds, and
finished when it reached a closing column in the period, so the three counts
add up to the ambitions the report counts. A part with nothing to say is left
out. The paragraph follows **Covering** in its words for the period and
**Written for** in its wording: the client's reads "delivered" and names no key,
and the team's reads "hold" with the key after each title. It comes with the
same read as the figures, in both wordings, so pressing **Client** or **Team**
fetches nothing. With no ambition to count there is no paragraph, and the
sentence below stands alone.

Under the paragraph, and above the figures, is **A note from the team**: a
tinted block holding the project's report note. It is drawn as plain text with
its line breaks kept; nothing in it is read as markdown or HTML. It is drawn from
the note the report's own rows carry, once for each project, so a note written
outside the period is on no row and is not drawn. With no note in the period the
block is absent, in both views. Where the report covers several projects it draws
one block for each project with a note, each headed with its project's name.
Client view shows the note and not who typed it. Team view adds a foot to the
block, "Written by Ana on 25 November".

In Team view a person can write or change the note. **Edit note** is on the block
where there is one, and alone on its own line where there is none, so a first
note can be written. It is not drawn in Client view, and not for a key, which may
read the note and may not write it. Where the tab's scope names exactly one
project, or Hatch holds only one, **Edit note** is that project's. With several
projects in scope, the button on a block is that block's project's, and the one
alone on its line opens a project picker first.

A note is drawn from the report's rows, so **Edit note** is offered only for a
project with [an ambition the report counts](#report-mode). With none in scope
there is no button. The picker lists only those projects, and is skipped when
there is one.

**Edit note** opens a dialog with a text box, a count against the 1,000-character
bound (the words are counted after trimming, as the server counts them),
**Save**, **Clear note** and **Cancel**. The box opens holding the project's
stored note, read from `GET /api/projects/{id}/report-note`, which may be older
than the period: a line then says when it was written and that this report does
not show it. Saving puts today's date on it. **Save** is not pressable over the
bound, or with nothing written; **Clear note** is drawn only where a note is
stored. **Save** and **Clear note** write the note and the report is read again, so
the block draws from a fresh read, or goes. A refusal shows as the server's own
sentence, and the dialog and the words stay. On a phone the block spans the sheet
and the dialog fits the screen.

Below the paragraph are the report's figures: four cells in a row, and a fifth
in Team view. They come from one read, `GET /api/ambitions/report`, so the
numbers are the server's and the page only lays them out. The read is made for
the tab's scope and the period; pressing **Client** or **Team** fetches
nothing and only changes the words. Until it answers the sheet says "Loading…".
If it fails, the sheet says "The figures could not be read." and why, and the
masthead still draws.

**Which ambitions are counted.** Each ambition in the implementation column,
and each that reached a closing column inside the period. Under **Since each
ambition started** every finished ambition is counted, each from the day it
started, or the day it was filed where it has no start. An ambition that is
Ready, still being shaped or only a draft is not counted, so it is not among
"21 of 52"; the ones that come next are listed apart, under
[Coming up](#coming-up). With none to count, the sheet says one sentence and draws no
figure: "No ambition is under way in this scope, and none finished in this
period."

The figures, each in the words of the reader the report is written for:

- **Capabilities delivered** (Team: **Capabilities that hold**) is how many
  capabilities hold, of all of them, as in "21 of 52". Beneath it is the
  capability bar over the same totals, with all four counts in words, zeros
  included, and "+11 in these two weeks": how many capabilities came to hold in
  the period, where the period reads as **Covering** does ("in these four
  weeks", "since each ambition started"). The bar's four counts read
  **delivered**, **in progress**, **waiting on a decision** and **not started**
  for the client, and **hold**, **in flight**, **waiting on a person** and **not
  started** for the team. Each has its own colour, in light and in dark, and the
  count is always said in words, never by colour alone.
- **In progress** (Team: **In flight**) is the bar's own in-progress count, so
  it leaves out the capabilities that wait on a person. Beneath it is "across 5
  open epics · 2 more waiting on a decision", or "on a person" for the team. The
  second clause is left out where nothing waits.
- **Shipped in these two weeks** is how many epics reached a closing column in
  the period, as in "4 epics", with the stories that did beneath it, "17
  stories". The label follows **Covering**.
- **Likely next to finish** is the title of the unfinished ambition whose
  likely range ends soonest, with "by 30 Jan" beneath it, on your own day. A date
  in another year than this one adds the year, "by 30 Jan 2027". Team view puts
  the ambition's key beside the title. A finished ambition is never next, even
  one that closed with capabilities still to hold. Where no unfinished ambition
  has a range yet, the cell reads "Too early to say" and nothing under it.
- **Spent** is in Team view only. It reads "$412.50 of $900.00": what has been
  spent, against the budgets added up. Where an ambition has no budget it reads
  "$412.50 spent" instead, and a line says how many have none, "1 ambition has
  no budget" or "2 ambitions have no budget". Where a session carried no price,
  a line says the figure is a floor, in the words [Budget](#budget) uses.

Client view shows no money and no key anywhere. On a phone the cells go two by
two and the fifth takes a row of its own; nothing scrolls sideways.

#### Reading a lane

Under the figures, **Where each ambition stands** draws one lane for each
ambition the report counts, in the same order. It comes from the same read as
the figures, and draws nothing while that read is on its way, where it failed or
where no ambition is counted.

On the left of a lane are the ambition's title, a small capability bar and "7 of
9 delivered", and under those a chip and a line that say when it is likely to
finish. Written for the team the count reads "7 of 9 hold", with the
ambition's key beside the title.

One time axis serves every lane. It runs from a week before the earliest start
to a week past the latest range or outline drawn, with the months along the
top. It runs at least a week past today and no more than 26 weeks past today. A
range or outline that goes further is cut flat at the right edge, and beside a
cut range its end date is written, as in "to 5 May". On a long axis only every
second month, or every third and so on, is named, so the names do not run
together. An axis that crosses a year says the year on its first name and on
each January. Today is the dark line down the lanes, under the **Today** pill.
Every day is your own day, not the server's.

- **The pale bar** is the run so far, from the day the ambition started to
  today. A finished ambition's bar ends on the day it finished, and "Finished 12
  Jan" follows it, past today's line where the bar ends close to it. An ambition
  with no recorded start has no bar.
- **A green dot** sits on each day capabilities were delivered, with the number
  inside it. The days are those of the whole run, not only the period
  **Covering** names. Days whose dots would overlap are drawn as one dot holding
  the sum, so a narrower window merges more of them. A day before the axis
  begins, such as a verdict recorded well before the start, sits at the left
  edge.
- **The violet bar** is an epic open under the ambition, one row for each, under
  the lane in the order the read gives them. Its title is on the left, with the
  key beside it written for the team. The bar runs from the day the epic was
  filed to today, thinner than the pale bar; one filed before the axis begins is
  cut flat at the left edge. Its tooltip says where it stands and when it was
  filed, as in "Building · filed 12 Nov". After today's line a chip says where
  the epic stands, then which capabilities it serves, as in "serves #1, #4". An
  epic that serves none says nothing more in the client's report, and "serves no
  capability yet" in the team's. Where too little lane is left after today for
  the chip, it goes under the bar, against the right edge. The chip reads:
  - **Waiting on a decision** ("Waiting on a person" for the team): the epic
    waits on a person, whatever column it is in. It comes first because it is
    the one you can act on. Its dot is the waiting colour.
  - **Building**: it stands in the implementation column.
  - **In review**: it stands in a column after the implementation column.
  - **Up next**: it stands in a column before the implementation column, or
    there is no implementation column.

  The team's chip is the column's own name instead of those three. Which of the
  three an epic is comes from the order of the board's columns and the column
  ticked as the implementation column, never from a column's name, so a renamed
  column still reads right. Landed epics are not drawn: they show as a green dot
  and under **Landed** in the dot's tooltip. A lane with no open epic draws no
  rows and says nothing about it, the rows wait until the board's columns have
  loaded, and a phone leaves them out.

Past today a lane says when the ambition is likely to finish. It is a range
worked out from the pace so far, never a date somebody promised;
[The likely finish](#the-likely-finish) says how it is worked out.

- **A dotted line** runs from today to the range.
- **The green-tinted capsule** is the likely range, with its dates above it, as
  in "25 – 30 Jan". The same range is the line on the left, "Likely 25 – 30
  Jan". A range that falls on one day reads "Likely 30 Jan" and is drawn at the
  smallest width a capsule has.
- **The dashed outline** shows where the range stood at the start of the period
  **Covering** names. An unfinished ambition that is not complete has one where
  it had a range then, even if it has none now.
- **The line under the two** runs from the middle of the outline to the middle of
  the range, where the range moved more than three days. It reads "← 12 days
  sooner" or "10 days later →", followed by why the ambition's scope moved in the
  period, where it did: "10 days later → 2 capabilities were added on 8
  January". After "sooner" a "·" comes before the reason.

The chip says the same in words, with a colour that decorates them:

- **12 days sooner** and **10 days later**: the middle of the range moved that
  far since the start of the period.
- **Steady**: it moved three days or fewer. The outline is drawn and no line
  under it.
- **First forecast**: there was no range at the start of the period, so there is
  no outline.
- **Too early to say**: there is no range yet. The dotted line fades out to the
  right under the same words, and the left column has no line. Its tooltip says
  how many more capabilities must be delivered before there is a forecast, or
  that nothing was delivered in the last three weeks.
- **Complete**: every capability holds. The lane draws no dotted line, range or
  outline, and its line reads "Every capability delivered" ("Every capability
  holds" for the team).

An ambition that finished in the period keeps its "Finished 12 Jan" and has no
chip, line or mark past today.

Under **Since each ambition started** there is no earlier range to compare with,
so no outline and no moving line is drawn, and a chip reads **First forecast**,
**Too early to say** or **Complete**. The summary names no move either.

Every mark has a tooltip, which opens when the pointer rests on the mark or when
the keyboard reaches it: **Tab** moves from mark to mark, and **Escape** closes
the tooltip. A touch does not open one. The bar's says "Started 3 Nov, 26 days
so far", or the start, the finish and the days between. A dot's says the day,
each capability delivered that day by its statement, with its written name first
where it has one, and under **Landed** each
epic that reached a closing column that day, by its title; the team also reads
the epic's key. A merged dot lists each of its days. The range's says "Likely to
finish between 25 and 30 January, at the pace so far"; where it rests on one
pace alone it says which, "at the pace since it started" or "at the pace of the
last three weeks". The outline's says "On 16 November the likely finish was 6 –
11 February". The faded dotted line's says why there is no range.

A screen reader hears each lane as a sentence: its title, how many capabilities
are delivered, the day it started and on how many days capabilities were
delivered, then the likely range and how far it moved. A sentence for each open
epic follows it: its title, where it stands, which capabilities it serves and
the day it was filed.

The legend under the chart names **The run so far**, **An open epic** where a
lane has one, **A day capabilities were delivered**, **Today** and **The likely
finish**, and **Where it stood at the start of the period** where a lane draws
an outline.

On a phone each lane is a block: the title with the chip beside it, a lane across
the page with its own months and today's line, then one line, such as "5 of 17
delivered · likely 9 Apr – 5 May". The lane draws the dotted line, the capsule
and the outline with no words on it. With no range the line reads "5 of 17
delivered", a complete ambition's reads "Every capability delivered", and a
finished one's adds the day it finished. Nothing scrolls sideways.

#### Reading a card

Under the lanes there is one card for each ambition the chart has a lane for,
in the chart's order, and for nothing else. An ambition that is ready or being
shaped is listed under **Coming up**, and a draft, stopped or shelved one is not
in the report. Cards stand two to a row on a desk and one to a row on a phone.
They come from the same read as the chart and the figures, and ask for nothing
of their own. A card says what the ambition is, how far along it is and what is
being worked on now.

- **The head** is the ambition's title, which links to its own page and keeps
  the tab's scope, with its key beside it written for the team. Beside them is
  the chart's own chip for how far the likely finish moved, such as "12 days
  sooner", "Steady" or "Too early to say", so a card and a lane never word the
  same move two ways. Under them is the first sentence of the ambition's
  Specification, or of its description where it has no Specification.
- **The dots** are one for each capability, in position order, with the
  capability's number inside. The number is there so a dot is told apart without
  its colour. The colours are the capability bar's own:
  - **A filled green dot** is delivered ("holds" for the team).
  - **A blue ring** is in progress ("in flight").
  - **An amber ring** is waiting on a decision ("waiting on a person"): open
    epics serve it and every one waits on a person.
  - **A dashed grey ring** is not started.

  The dots wrap onto more rows rather than scroll. Each can be reached with
  **Tab**. Hovering or focusing one opens a tooltip with the capability's
  statement and its state in words; where the capability has a written name,
  the tooltip leads with it. Its accessible name says the same, as in
  "Capability 3. Refunds are possible. Waiting on a decision."
- **The count line** follows, as in "7 of 9: 7 delivered · 1 in progress · 1
  waiting on a decision". A state that counts none is left out. Written for the
  team it reads "7 of 9: 7 hold · 1 in flight · 1 waiting on a person", and an
  ambition with no capability says "No capabilities yet" and draws no dots.
- **Now** lists the epics open under the ambition, each with the same chip the
  chart gives it, and the team also reads each epic's key. With none open it
  says "Nothing open right now." Until the board's columns have loaded, a
  client's epic that is not waiting shows with no chip rather than a wrong one.
- **Three facts** close the card:
  - **Likely done** is the range as the chart words it, as in "25 – 30 Dec".
    It reads "Too early to say" where there is no range yet, "Complete" where
    every capability is delivered, and "Finished 12 Jan" for one that closed.
  - **Since the period's start** is how many capabilities were delivered in the
    period **Covering** names, as in "+3 delivered" ("+3 hold" for the team), or
    "No change". Under **Since each ambition started** it counts the whole run.
    How far the date moved is the chip's to say.
  - **Started** is the day the ambition started, in a report written for the
    client, or "Not recorded". Written for the team it is **Spent** instead:
    what was spent against the budget, as in "$12.50 of $30.00", or just what
    was spent where there is no budget, and "At least" before it where some
    session carried no price.
- **The reason** is one sentence at the card's foot where the read gives one for
  a move, such as "2 capabilities were added on 8 January."

Written for the client a card uses the words Delivered, In progress, Waiting on
a decision and Not started, and shows no key and no money. Written for the team
it uses the board's words: holds, in flight, waiting on a person and not started.

#### What landed

Under the cards, a section headed with the period's words, such as "Landed in
these two weeks", lists what was delivered in the period, grouped
by ambition. It says what is behind the green dots. It comes from the same read
as the figures, from each row's [period](#what-landed-in-the-period), and makes
no call of its own.

There is one group for each ambition with an epic or a story that reached a
closing column in the period, in the lanes' order. An ambition with nothing
landed has no group. With nothing landed at all, the section says "Nothing
landed in this period."

A group is headed by the ambition's title and a count, such as "1 epic shipped,
4 stories landed". A part that counts none is left out. The count is of what the
group draws.

- **Shipped epics** come first, newest first. Each has a green tick, which a
  screen reader hears as "Shipped", the day it closed and its title. Under the
  title is the epic's line: its release note, whole and rendered as markdown,
  as an issue's description is. An epic with no release note shows its title
  alone. Then come green badges, one for each capability it serves that holds
  now.
- **Their stories** that landed in the period are listed under each epic, newest
  first, each with its day.
- **Open epics** with a story that landed follow, in board order. Each has its
  title, the same chip the lanes give it, blue badges for every capability it
  serves, whether or not that one holds yet, and those stories, each with its
  day. They are drawn once the board's columns have been read, since the chip
  says where an epic stands among them.

A badge shows the capability's number. Resting the pointer on it, or focusing
it, shows what the capability says is true, and **Delivered** or **In
progress** (written for the team, **holds** or **in flight**). A touch screen's
tap opens no tooltip.

Stories are listed by title for both readers. Written for the client a title is
plain text, with no key and no link. Written for the team each key stands beside
its title, and the two link to the issue under the tab's scope. A release note
is shown as it was written, so a link or a key typed into one is there for both.

Days are worded as the lanes word them, in your own time zone. On a phone a row
of badges wraps and nothing scrolls sideways; a table or a code block too wide
for the page scrolls inside its note.

#### Coming up

Under the landed section, a section headed **Coming up** says which ambitions come
next, for a reader who asks what is next as well as what is running. It lists
two runs, each only where it has something in it:

- Ready ambitions: each with its title, how many capabilities it has ("9
  capabilities", "1 capability") and the first sentence of its Specification,
  or of its description where it has no Specification.
  The client's heading is **Ready to start** and the team's is **Ready**.
- Ambitions being shaped, under those: each with its title and the first
  sentence of its Specification (its description where it has no Specification),
  and a capability count only where it has any.
  The client's heading is **Being shaped** and the team's is **Shaping**.

The team's view puts each key beside its title. The client's shows none. A title
links to the ambition's own page and keeps the tab's scope.

It lists no date, since an ambition that has not started has no pace to forecast
from. It leaves out drafts, ambitions that are running or finished, stopped
ones and shelved ones, and it says nothing about the order they will start in.
It does not depend on the period: it is read now, and is drawn where no ambition
is running or finished in the period. With nothing ready or being shaped the
section is not drawn. It is a list to read, so nothing in it starts or shapes an
ambition.

#### The foot of the report

The report ends with **How to read this report**, the last section on the
sheet. It holds three definitions, in the words of the reader **Written for**
names:

- **Client**: **Delivered**, **Likely done** and **Sooner or later**.
- **Team**: **Holds**, which names the newest verdict, then the same **Likely
  done** and **Sooner or later**, with "hold" where the client reads
  "delivered".

They say what [The likely finish](#the-likely-finish) works out: a capability is
delivered when its newest verdict is "holds"; the range comes from two paces,
since the start and over the last three weeks, and appears once three
capabilities are delivered; and a move of three days or less is steady. The
words are fixed text, not written by a session. Where they differ from that
section, that section wins.

Under the definitions one line says when the board was read, such as "Board read
on 15 January at 09:02.", and under it, "Prepared with Hatch". The time is when
the server read the board, in your own time zone, not when you opened the page:
a report left open for a day still says when its figures were read. The year is
added only where it is not this year. On the PDF the "Prepared with Hatch" line
is not drawn here: the footer of every page carries it, with the page number.

The section is drawn from the same read as the figures, so pressing **Client**
or **Team** fetches nothing. It is not drawn while the read is on its way, after
it fails, or where no ambition is counted. On a phone the three definitions
stack in one column.

#### Download PDF

**Download PDF** gives the report as a file, for the projects the tab is
narrowed to, the period **Covering** shows and the words **Written for** shows.
There are two presses of it: the last control in the toolbar, and the second
item in the **Share** menu, under **Copy link**. They are the same link. Its
address is `/api/ambitions/report.pdf`, with one `projectId` for each project in
the scope (none where the tab is not narrowed), the period as `from` and `to`
(`to` is sent only for a period that has ended or one the address names by two dates; for the last two or four weeks and for since each ambition started it is left out, and the server reads at now), the `offsetMinutes` of your own
time zone, so the days in the file are yours, and `written`, which is `client`
or `team`. Changing the scope, **Covering** or **Written for** changes the
address of both presses before the next one, so an address copied from either
is the file on screen. The route takes a key as it takes a person, and a key
reads the same file from the same address.

Pressing it fetches the file and saves it under the name the server gives, so
the browser never saves a refusal as a PDF. While the file is on its way both
presses read **Preparing…** and do nothing when pressed again. A press with
Ctrl, Cmd, Shift or Alt held, or with the middle button, is left to the browser,
which opens or saves the address as it does for any link.

The file is the report's print view on Letter paper in the light theme, whatever
theme the page is in, and it is written for whoever the switch says: **Client**
or **Team**. The first page holds the masthead, the summary, the note, the
figures, the chart without its open-epic rows, the epics that shipped and what
**Delivered** (Team: **Holds**) and **Likely done** mean, with the line that
says when the board was read. A short report, with a note of a sentence or two
and a few epics that shipped, fits all of that on page 1 and takes two pages:
the cards start page 2, followed by every story that landed and the titles of
what is coming up. A report too long for page 1 runs on to more pages, and a card
is never split across two. The definitions on paper are shorter than the ones on
screen, and mean the same. Nothing on paper is set smaller than 12pt for body
text or 9pt for a caption. The footer of every page reads "Prepared with Hatch ·
1 of 2", "Prepared with Hatch · 2 of 2" and so on; those are the only places
the words appear on paper, while the screen's Report mode keeps its own line.
The file holds what you can read: a project you cannot see is not in its rows,
its title or its name.

The file carries the pictures that a release note in the report names, as the
page shows them: an image attached in Hatch that you can read, drawn no wider
than the page. A picture at an outside address is not fetched, so the file shows
its description in its place. A team note is plain text, so it has no pictures.

The file is named `<project> progress <yyyy-MM-dd>.pdf`, the day being the last
day the report covers, in your time zone: `Alpha progress 2026-11-30.pdf`. With
more than one project in the scope the names are joined by commas and "and",
`Alpha, Beta and Gamma progress 2026-11-30.pdf`, and with none, "Every project"
stands in their place. Characters a file name cannot hold become a hyphen.

Where the server cannot print, the press returns to **Download PDF** and the
server's sentence is shown under the toolbar, in red, until the next press. The
sentences are:

- No browser is installed for it: "The report could not be printed because no
  browser is installed for it: the Deployment overview page of the docs says
  where it comes from, and `make browsers` installs it."
- The web bundle the print view is drawn from is not built: "The report could
  not be printed because the web bundle it is drawn from is not built."
- It took too long: "The report took longer than 30 seconds to print, so it was
  given up." (The number is the server's limit, 30 seconds unless it is set otherwise.)
- The browser stopped: "The report could not be printed: the browser stopped
  before it had drawn the page."

A refused period, or a `written` that is neither `client` nor `team`, is a 400, and
its sentence is shown the same way. A server that does not answer at all reads "The report
could not be downloaded."

## Principles

An ambition's description can hold a `## Principles` heading, with one bullet per principle beneath it, and so can its Specification. Both texts are read: the list is the description's bullets in the order written, then any bullet the Specification adds, each once. Two bullets are the same where they match trimmed and without regard to case. Those headings, on an ambition's own two texts, are the only place anything reads a principle from - an epic that is not an ambition carries none, whatever a heading of the same name on its own description might say.

Both are read because a person may write either: a press on an answered question lands in the Specification where the ambition has one, and in the description where it has none. A session that read only one would lose the other's principles from its prompt.

Every session dispatched on an issue under an ambition, at any depth, is told each principle in its prompt, straight after the ticket's own description - see [the prompt, section by section](what-a-session-is-told#principles). A person can edit the bullets by hand, the way either text is edited, and the next session dispatched reads whatever is there.

A person can also grow the list with a press rather than typing a bullet: promoting an answered question appends its sentence as one, under the heading, adding the heading itself where the ambition had none yet. [Questions and decisions](questions-and-decisions#making-an-answer-a-principle) says where the press sits and what it does.

