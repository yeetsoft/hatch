---
title: Peck
section: Start here
order: 35
summary: A second page on the same Hatch, at /peck/, and what it does so far.
---

Peck is a page of its own that ships with Hatch, beside the board. Open it at
`<your-hatch-origin>/peck/`.

It uses the Hatch sign-in. A browser already signed in to the board is signed in
to Peck too, and a browser that is not is sent to sign in and then back to the
Peck address it asked for. Where [the wall is off](the-wall-off-on-and-required),
Peck opens for the person at the machine, or offers **Sign in** if Hatch cannot
tell who is at the browser.

Peck has a look of its own: cream, ink and orange, in its own two typefaces. It
follows your device's light or dark setting, and has no switch of its own. The
first screen is [your list](#the-list): the one you used last, or, on a phone
that has used none, the first of your lists by name. A last list you can no
longer see is ignored, and Peck opens another. Where you are in no list, the
first screen says this Hatch has Peck, with your initial beside the name in the
top bar, and says **You're not in a list yet.** Its one button, **See what's
next for Peck**, opens this page.

## Open it from the board

While Peck is on, the board's top bar has the Peck mark, an orange egg ticked in ink, right after the
Hatch logo. It is named **Peck**, and its tooltip says so. Where the bar is
short of room it is a **Peck** row behind the **Menu** button, with the other
pages. It opens Peck in the same
window, as a new page: the board does not draw Peck inside itself, and it does
not open a new tab.

While Peck is off, there is no mark and no link. If the board cannot tell whether Peck is
on, there is no link either, and nothing else on the board changes.

An installed Hatch stays in its own window when you follow the link, because
its scope covers `/peck/`.

While you are clocked in, a mark right after the Peck mark says **Clocked in**
and the time so far, such as `2h 5m`. On a phone it is behind the **Menu** button, with
the **Peck** row. Pressing it opens Peck's note form in the same window, so a
note on your work is one press from any page. The board asks Hatch when a page
opens and when the window comes back into view, and the time moves on its own
between the two. If you are not clocked in, or the board cannot tell, there is
no mark. The public demo has none.

## Open the board from Peck

Peck's mastheads carry the Hatch mark too, right after the Peck mark,
named **Hatch**: the list, the home screen, Sort, Time, a work session's page,
the form that adds a session, a list's report, the note form and a todo's
page. Pressing it opens the board, whether you are signed in, signed out, or a
phone is holding another person's lists. With no signal the mark
waits: it is dimmed, pressing it does nothing, and a screen reader reads it as
"Hatch needs a connection" instead of as a link. It is a link again as soon as
signal returns, with no reload.

A todo's page has no Peck mark, so there the Hatch mark sits right after Back.
The meeting screen and the review that ends it do not carry it: a meeting is
run to its end, and a link out of Peck would lose the room's place, so Back is
the way out. Focus has no masthead and carries nothing.

In a browser tab the board opens in the same window. In an installed Peck it
opens the board in the browser, in a new window, and the mark's name says so:
**Hatch, opens in the browser**. Peck's window is scoped to `/peck/` and the
board is outside it, so a link in the same window would hand Peck's window to
the system and lose it.

Peck's scope is not widened to `/` to avoid that. The board's own installed app
claims `/`, two apps on one scope leave the browser to choose which window a
link opens in, and Peck would capture every board address on the phone.

## The list

`/peck/lists/{list key}` shows one list: how today stands, and every open todo
you placed, in rank order. `/peck/` opens it: see [Open it from the
board](#open-it-from-the-board) for the page itself, and [Changing
lists](#changing-lists) for which list it is.

The masthead carries the list's name with a chevron, the headline **Today**, and one line in
the label face: how many are still to go above your line, and how many are
done today, as `4 to go · 3 done today`. **To go** counts the open todos
placed above your line. **Done today** counts the list's todos done since
midnight on your phone's own clock, whoever ticked them; a dropped todo does
not count. Under that line, **Report** opens [the list's report](#the-report).

Below the masthead and the [strip](#the-strip-under-the-masthead) are two
sections, **Before the line** and **Next**, each labelled with its count. A
todo in the inbox, one done and one dropped are never rows: only a placed,
open todo is. Between the sections is a dashed rule in the accent colour,
reading **Today's line** - under the todo your line sits under, or at the top
where it has none. The line drags the same way a row does: see
[Drag the line](#drag-the-line).

A row shows the egg, which is a checkbox (see [Tick a todo off](#tick-a-todo-off)), the title, who asked (an avatar and their name,
where somebody is named), a mark for where the ask came from - a meeting,
Slack, email or elsewhere - how old the ask is, how many comments it has
where it has any, and "{name} has it" where the todo is somebody else's. A row
whose todo needs a ticket shows `# ticket`, in IBM Plex Mono, among those marks;
it says only what the todo's **Needs a ticket** field holds and files nothing. A row
whose todo names a ticket ends with a chip: the first ticket's key, in IBM
Plex Mono, and the column it stands in, as `HA-12 · In Progress`. A todo with
more tickets adds `+2` for the rest. A chip that does not fit beside the
row's other marks wraps to a line of its own. With no signal the column may
have moved since, so the chip adds when Hatch last answered for the list, as
in "as of 09:14"; with signal it does not. A ticket you may not see reads
"outside your scope" where its key would be, with "landed" after it where it
has, and no column. Age
is one unit - `now` under a minute, then `12m`, `3h`, `4d`, `6w` - counted from
when the ask was made and moving while the screen stays open. An empty section
says so in a few words, and a list with no placed, open todo says once that
the list is clear, in place of the two sections.

### The capture bar

At the foot of every list is the capture bar: one line to type in, with an
orange `+` beside it. It is always there once the list is on the phone, and
it sits above the keyboard when the keyboard is up.

Type a line and press **Enter**, or press the `+`. The line becomes one new
todo: the line is its title, it lands in the list's inbox, and it is yours,
unless a mark in the line says otherwise (below).
Its where-it-came-from is set to **other**. The inbox banner's count goes
up at once, from the phone's own copy, so it works with no signal; with
signal the queue sends it, and the todo takes its key when Hatch answers.
The field is cleared and keeps its focus, so the next line can be typed
straight away with the keyboard still up.

Type `@`, `>` or `→` and the names the list has heard from sit above the
line, most recent first, each with its colour. Letters after the mark narrow
them, ignoring capitals and accents. Tap one and the whole name takes the
place of that word, with the line keeping its focus. After `>` and `→` only
the list's members are offered. A name is remembered from the first use: one
typed on a todo is offered back from the next line on, even before the phone
has signal to send it, and nothing asks whether to add it.

#### Marks in a line

Marks in the line set the todo's fields, and come out of the title. A mark
counts only at the start of a word, so `Send it!`, `#123` and `a@b` stay as
typed. The spaces close up where a mark was.

| Mark | Example line | What it makes |
| --- | --- | --- |
| `@name` | `@dana send the deck` | Titled "send the deck", asked by Dana. Where the name is a member's, their login goes behind it; otherwise it is set as typed. |
| `>name` or `→name` | `>sam water the beds` | Titled "water the beds", given to Sam. Only a member can do a todo: `>pat` with no member Pat stays in the title and sets nothing. Given to someone else, it is out of your line. |
| `!` on its own | `call the vet !` | Titled "call the vet", placed in today, at the end of it. `Send it!` keeps its exclamation mark. |
| `#` on its own | `fix the gate #` | Titled "fix the gate", needing a ticket. `#123` is text. |
| `^when` | `pay rent ^fri` | Titled "pay rent", due the next Friday, today counted. |

`^when` reads `^today`, `^tomorrow`, a day's name in full or three letters
(`^fri`, `^friday`), a day and month either way round (`^12 dec`,
`^dec 12`: the next such date, this year or next), and a date as
`^2026-12-12`. A `^` it cannot read, such as `^31 feb`, stays in the title as
typed. If a mark is repeated, the last one wins.

A name after `@`, `>` or `→` is one word, unless the words that follow begin
a name the list knows, in which case the whole name is taken: `@dana smith`
takes both words where Dana Smith is known, and only `dana` where she is not.
A line that is marks alone has no title and makes nothing.

While the field has focus a legend of the marks sits above it, in the mono
label face: `@ who asked → who does it ! today # ticket ^ due`. As you type,
each field the line sets shows as a chip under the field: the asker with
their colour, `→ Sam`, `! today`, `# ticket`, `^ Fri`. The chips wrap
rather than scroll. The todo's row then shows the same: who asked, `Sam has
it`, `# ticket` and `^ Fri`.

With `!` the todo is queued as one `make` carrying every field, followed by
the two changes that place it just under the last todo of today and move
today's line under it. Without `!` it goes to the inbox. A todo given to
someone else with `>` is not placed, though the `! today` chip shows.

A line of nothing but spaces makes nothing, and the field stays as it was
typed. A title can be at most 300 characters: a longer line is refused with a
sentence under the bar and the text stays, for you to shorten.

#### A repeat ask is caught

If you type what is already on the list, Peck says so rather than file it
twice. It compares the line's words, with its marks already taken out, with the
words of each **open** todo on this list, from the phone's own copy. Capitals,
accents and punctuation do not count, nor do the small words `a an the to for of
on in with and it`, nor a word said twice. A todo done or dropped is never
matched. A todo matches where the line shares at least two of its words and has
at most one word of its own that the todo lacks: `Price the Android work` finds
`Price Android work`; `Call Sam` does not find `Call Dana`. Where several
match, the one sharing most words is taken.

Once the line has rested for 0.4 seconds with no typing, a card shows above the
bar, headed **Already on your list**. It quotes the todo, says who asked it and
how many times it was asked before ("Asked by Dana · asked 2 times before"), and
asks **Is this the same ask?** Typing again hides it at once. Both buttons keep
the keyboard up.

- **Count it** counts the line as that todo asked again. It adds a comment on
  the todo, "Asked again by Dana.", marked as a repeat ask. Dana is the `@name`
  in the line, or, in a meeting, the person chosen as asking; with neither there
  is no asker, and in a meeting the comment names the meeting too ("Asked again
  by Dana in Fernhill weekly."). The line is cleared and keeps its focus, and
  under the bar a line says `Counted on “Price Android work” · asked 3 times` for
  four seconds. If nothing was kept, the line goes back, as a failed todo does.
- **Add as new** makes the todo from the line as if nothing had matched.

**Enter** with the card showing counts it. Enter before the card has shown, on a
line that matches, shows the card and does nothing else: it never files the
duplicate, and never counts a match you have not seen. Enter on a line that
matches nothing makes the todo as always.

**Escape**, and **Add as new**, are how to add it anyway. Either one remembers
the line's words as declined: while the words stay the same there is no card and
Enter makes the todo. Escape closes the card and keeps the line. Any change of
words, including clearing the line, forgets the decline.

Counting works with no signal: the comment is queued like any change, and shows
on the todo from the phone's copy at once. It needs a Hatch that takes a comment
of kind `repeat`; one that does not refuses it, like any change it will not take.

### Meeting mode

For an hour of asks, a meeting has a screen of its own. It is the capture bar
with a record of who is asking, and a running tally of what was captured.

**Start one.** A list offers **Start a meeting**, above its inbox banner. It
asks for a name, offered as the list's name and today's date ("Fernhill 6
Dec"), and opens the meeting. A blank name is not started, and a name can be
at most 200 characters. Only one meeting runs on a phone at a time: starting
another asks whether to **End it and start**, or **Keep it going**.

**Tap who is asking.** Under the head, **Who's asking?** shows a chip for each
person. The first chip, **Add person**, offers the names the list has heard
from, most recent first, or takes a new name typed; the person joins the chips
and is the one asking at once. Tap a chip and that person is who asked, for
every line, until you tap another. Tap the chosen chip again and nobody is
chosen. A name in the line overrides the chip for that line only:
`@theo` makes the line Theo's and leaves the chip where it was. After `@`, the
people at the meeting are offered first.

**Type.** Under the chips, **Your notes** counts the lines captured, oldest
first. Each shows the time it was made, in the mono label face, its title and
its chips. A line counted as a repeat ask rather than made into a todo
(see [a repeat ask is caught](#a-repeat-ask-is-caught)) shows its time, its
title and the mark "asked again", with no chips, and counts in **Your notes**
like any line. The legend and the capture bar sit at the foot, and every mark
works as it does on the list. Each todo made here says it came from a
**meeting**, with the meeting's name, and its page reads "From Fernhill
weekly". It lands in the list's inbox as any capture does.

**Leave and come back.** The back arrow returns to the list and leaves the
meeting running. The list shows a banner naming the meeting, and **Back to it**
returns to it. Closing Peck and opening it again opens the meeting: `/peck/`
goes to a running meeting, not to a list, and the back arrow is the way out.

**End it.** **End meeting** opens a review at `/peck/lists/{key}/meeting/review`.
Its head names the meeting, how long it ran, how many todos it made and how many
asks it counted again. Each todo the meeting made is a row with its title and
chips, and three choices:

- **Keep** leaves the todo where the capture put it: the inbox, or today where
  `!` placed it there.
- **Drop** closes it as dropped, the way Drop does anywhere else.
- **Give** offers the list's people and sets who does it, the same as `>name`.

A row you do not touch is kept, so the review is quick to walk past. Below the
todos, **Asked again** lists the asks counted again, each with the todo it was
counted against. They have no choices. **Done** writes every choice, ends the
meeting, clears it from the phone and goes to the list. Nothing is written
before Done: the back arrow returns to the meeting, still running. Each choice
is queued with the time it was made, so a review done with no signal lands on
the right day once it is sent. If a write fails, the meeting stays running and
Done can be pressed again.

A meeting lives on the phone, in the same database as the copy of your lists,
so all of this works with no signal. Its todos are queued and sent like any
other. Hatch does not know a meeting is running: only the todos it made, each
carrying where it came from. Signing out of Peck on the phone clears the
meeting with the rest.

### The inbox and Sort

A new ask lands in the **inbox**: nobody has placed it in the rank yet, so
writing one down never waits on deciding where it goes. A todo is in your
inbox while it is unplaced and is yours or nobody's; one given to somebody
else leaves it for theirs. The inbox is meant to reach zero. The list is
not: it is fine for the list to stay full for days, as long as nothing new
is waiting to be placed.

While your inbox holds anything, a banner sits above the list: the count on
an orange tile, **To sort**, and a **Sort** button. It says nothing of how
long the list is - only the inbox nags. With an empty inbox there is no
banner.

While the inbox holds a todo that came back because its ticket landed, the
banner says so on a line of its own under **To sort**, as in **1 ticket
landed**, or **2 tickets landed · 1 shelved** where some of them went to a
deferred column. The count on the tile includes those todos. With none, there
is no such line. See [a ticket landed](#a-ticket-landed).

**Sort** opens at `/peck/lists/{list key}/sort`, its own address, so the
phone's own Back leaves it for the list. It shows your inbox one todo at a
time: the title, who asked, where it came from with the
quote, and how old it is, with a line above saying how far along you are,
as `2 of 5`. A todo that came back comes first, because its ticket
[landed](#a-ticket-landed) or your agent returned it with a
[draft](#a-draft-from-your-agent), the most recently returned first; the new asks
follow, oldest first. Under the todo are four buttons, each at least 44 pixels tall
and reachable by keyboard:

- **Today** places it just above your line.
- **Later** places it just below your line.
- **Give to someone** asks which of the list's other people. The todo
  becomes theirs, stays unplaced, and leaves your inbox for theirs. Not
  offered in a list with nobody else in it.
- **Drop** marks it dropped, no question asked.

A todo somebody gave you says so under its age: **From {name}**, and the day.
Where they sent a note with it, the note is set under that as a quote, in plain
text. A todo given from Sort, or handed over at capture, says who it came from
the same way, with no note. The todo is not placed: it waits in your inbox for
you to say where it goes.

A todo your agent returned with a [draft](#a-draft-from-your-agent) says **Draft
from your agent** there instead, and the day, with the first lines of the draft
under it, as it was written.

Each choice is sent through the same queue as any other change in Peck, so
Sort works the same with no signal. It waits a few seconds before it is
sent, so a bar at the foot offers **Undo**, the same as a tick does; making
another choice, or leaving Sort, sends the one before it at once. A todo
sent several times the same way in one walk - Today, say, twice in a row -
keeps the order you sorted them in: the first one stands first.

**Skip** leaves a todo in the inbox and moves on to the next; it comes back
once everybody else in this walk is through. **Undo** takes the last choice
back and shows that todo again. A todo that lands in your inbox while Sort
is open - caught, or given to you by somebody else - joins the end of the
walk.

Once you reach the last one, Sort says the inbox is clear, with a button
back to the list. Leaving partway - Back, or a link elsewhere - keeps every
choice you made so far.

When the next todo shows, the focus moves to its title, and a screen reader
hears how far along you are. Sort holds at 390 pixels wide, in light and in
dark, the same as the list does.

### A ticket landed

A todo that waits on a ticket comes back to the **inbox** when the last ticket
it waits on lands, or is moved to a deferred column and so shelved. It does not
go to today: whether to tell whoever asked, and when, is yours to decide, so
Peck puts it where a new ask would be and leaves the placing to you. It is in
your inbox by the same rule as any other: it is yours, or nobody's. A todo
given to somebody else comes back to theirs.

- **First in Sort.** Todos that came back this way come before the new asks,
  along with those your agent returned with a [draft](#a-draft-from-your-agent),
  most recently returned first. The new asks keep their order, and **Skip** still
  sends a todo to the end of the walk.
- **The mark.** In Sort and on the todo's page the todo carries a mark in
  words, with the word first: **Landed: HA-12, Mend the gate, Review**, giving
  the ticket's key, its title and the column it reached. For a ticket in a
  deferred column the word is **Shelved** instead, as in **Shelved: HA-12, Mend
  the gate, Parked**. It is never colour alone, and a screen reader hears it
  before the todo's title in Sort. To somebody who may not see the ticket it
  says only **A ticket landed**, with no key, title or column.
- **Sort's four choices are the same.** **Today** places the todo just above
  your line.
- **When the mark goes.** The mark is worked out each time, not kept. Once the
  todo is placed or closed it is out of the inbox and the mark goes; in the rank
  its row keeps the chip, with the column the ticket reached. If the ticket
  leaves its landed or deferred column before you sort the todo, the todo is
  back in **Waiting on Hatch**, out of the inbox, with no mark.
- **No signal.** Where tickets have moved waits for signal, so nothing arrives
  while the phone has none. When it next refreshes, the todo is in the inbox.

### Waiting on Hatch

A todo that waits on a ticket is not yet yours to do, so it steps out of the
rank. An open todo that waits on a ticket which has not landed is in neither
**Before the line** nor **Next**, and sits in a fold of its own, **Waiting on
Hatch**, above **Done today**. Shut, the fold shows its count. Open, each row
shows the title, who asked and the chip, with no egg to tick, and opens the
todo's page. Placed todos come first, in rank order, then those from the
inbox, oldest first. A todo gets there when Hatch says it waits, or when you
press **Wait on it** on its page (see [a todo's page](#a-todos-page)); it
leaves when the ticket lands or when you press **Stop waiting**.

- The fold is kept as you left it on this phone, shut at first, and is not
  drawn at all when nothing waits.
- A todo that waits on several tickets stays in the fold until the last has
  landed, and then leaves it for the inbox, where it is marked (see [a ticket landed](#a-ticket-landed)).
- A todo that names a ticket and does not wait on it stays in the rank, with
  its chip. A todo made with [Pull in](issues#pull-in), from a board issue's
  own page, is one of these: it starts in the inbox, named from the ticket, and
  never waits on it until you press **Wait on it**.
- A todo in the inbox folds too. Once it waits it is out of the inbox's count
  and out of **Sort**, and in the fold; when the ticket lands, or you press
  **Stop waiting**, it comes back to the inbox.
- A wait Hatch refuses leaves the fold: the todo stands where it stood, and the
  refused-change sheet gives Hatch's own sentence.
- A todo whose ticket is still to be filed waits the same way, from the moment
  the change is queued on the phone. Its row says **Ticket files when you
  land** where a ticket's key would be, beside the key of any ticket it already
  has, and it no longer says it needs a ticket. When Hatch answers, the row
  shows the new ticket's key and its title and goes on waiting on it; the
  column shows once a refresh has told the phone, and one follows the answer.
  If Hatch refuses the change, the todo is back where it stood and says it
  needs a ticket again.
- A fold row is not dragged, so the rows in the rank are the only ones that
  move. If your line sat under a todo now in the fold, dropping a row so that
  the line follows a different one writes the line under the row you can see,
  and the todo that waits may come out in **Next**, not **Before the line**.

### With your agent

A todo you have given your agent has nothing for you to do until the draft
comes back, and your agent runs only when you start it. So the list keeps
what is out in a fold of its own, **With your agent**, above **Waiting on
Hatch** and **Done today**, or the todo you gave away on Monday is forgotten
by Friday. Shut, the fold shows its count. Open, it says once, above its rows,
"Your agent drafts when you run it."

Each row shows the title, who asked, and how long your agent has had it, in
the same short form as the age of any row (`3h`, `2d`). Its title opens the
todo's page. Each row has **Take it back**. So does **Who does it** on the
todo's page, while your agent has the todo.

**Take it back** makes the todo yours again. It is the same write that sets
who has a todo, so it goes through the queue and works with no signal, and
the todo stands where it stood: in the rank if it was placed, in the inbox if
it was not.

- The fold is kept as you left it on this phone, shut at first, and is not
  drawn at all when your agent has nothing.
- A todo your agent has is in the fold and nowhere else: not in **Before the
  line** or **Next**, not in the inbox, and not in the masthead's "to go"
  count or the count in the list switcher. Focus and **Sort** pass over it.
- The fold never nags. It says how long, and nothing more: only the inbox
  asks for your attention.
- To everyone else on the list a todo somebody's agent has is that person's.
  If it is placed it shows in their rows and says "Mary's agent has it", with
  the person's own name; it is never in their inbox.
- A todo that your agent has and that also waits on a ticket is in this fold
  alone.
- A fold row is not dragged, as the rows of **Waiting on Hatch** are not.
- Giving your agent a todo, and the draft it comes back with, are not part of
  the list: this fold only shows what is out and lets you take it back.

### Tick a todo off

The egg at the left of a row is a checkbox. Tap it to mark the todo done. A
screen reader says "Done: " and the todo's title, and the tap area is at
least 44 pixels square, wider than the egg. Peck asks nothing first. The row
leaves the list at once, and the counts in the masthead follow.

For five seconds a bar at the foot of the screen says "Done: " and the title,
with **Undo**. Undo puts the todo back exactly where it stood, between the same
neighbours and with your line where it was. Ticking another todo replaces the
bar.

A tick is a change like any other: it is kept on the phone and sent when there
is signal, so it works with none. The done time Hatch records is the moment you
ticked, not the moment the tick arrived.

The egg on [a todo's own page](#a-todos-page) is the same checkbox, and ticks
and offers Undo the same way.

Done todos go to a fold at the foot of the list, **Done today**. Shut, it shows
how many. Open, it lists the todos done since midnight on your phone's own
clock, newest first, whoever ticked them. Each shows the filled egg, the title
struck through, who asked, and the time it was done, and "{name} ticked it"
where somebody else did. The fold is a button that says whether it is open, and
Peck keeps it open or shut on this phone, as you left it. With nothing done
today it is not drawn.

To take a tick back later, tap the filled egg in the fold. The todo is open
again, at the top of **Before the line**: a todo you reopen is one that was not
finished, so it is today's. For a person who has asked their device for less
motion, a row that arrives does not fade in.

A list key that is nobody's, or one you are not in, says so in a sentence and
shows no todo, once the phone has had its first look at Hatch; before that it
shows neither the sentence nor a list. The screen draws the same with no
signal, from whatever is kept: see [what Peck keeps on the
phone](#what-peck-keeps-on-the-phone).

### Changing lists

The list's name in the masthead is a button. Press it and a sheet lists every
list you are in, by name, each with how many todos are above your line there,
as `4 to go`. The list that is open has a tick. Choose a list to open it; Peck
remembers it, and `/peck/` opens it next time. Escape, **Close** or a tap
outside shuts the sheet without changing list. It works from the keyboard, and
tells a screen reader whether it is open or shut.

The sheet reads the copy kept on the phone, so every list is there with no
signal. The last list used is kept on the phone and nowhere else; [signing
out](#signing-out) clears it with the rest.

### Making a list

**New list** is at the foot of the sheet of your lists. A person in no list sees
the same button on the screen that says *You're not in a list yet*. Either one
asks for a **Name** and a **Key**. Peck suggests the key from the name: the
initials of its words, or the first four characters of a single word, in
capitals. Type in the key field and the key is yours, and the name stops
suggesting one. A key is two to six letters or digits and starts with a letter;
Hatch makes it capitals.

Where Hatch refuses a name or a key, its own sentence shows under the field it is
about, such as *ABC is already taken*. When it is made, the list opens at once,
empty, with you as its owner, and it becomes the last list used.

Making a list needs signal, and is never queued: a key has to be unique on Hatch,
and a list made with no signal could not promise that. With no signal, **Make
list** is disabled and the sheet says *Making a list needs signal.*

### The list's people

At the right of the masthead are the people in the list as avatars, your own
first. Where there are more than three, three show and a count says how many
more, as `+2`. Your own avatar is still the way to [sign out from
Peck](#from-peck).

The other people's avatars, and their count, are a separate button. It opens a
sheet that lists the list's people and says who its owner is. Where you are the
only one in the list, a dashed **+** stands in their place, so a new list can
add people.

The owner adds a person by typing part of a name: Peck offers the people Hatch
already lists for an assignee, never a key, and not anybody already in the list.
Choose **Add** to add them as a member, and **Remove** beside a person to take
them off. Your own row has no **Remove**. Where Hatch refuses, as it does when a
list would be left with no owner, its own sentence shows in the sheet. Somebody
who is not the owner sees the same sheet and can change nothing on it. Only
people who have a login on Hatch can be added; a list is seen only by its
members.

Adding and removing people need signal, and are never queued. With no signal the
owner's **Add** and **Remove** are disabled and the sheet says *Changing people
needs signal.* The sheet, like the form above it, works from the keyboard, keeps
the focus inside while it is open, and gives it back when it is shut.

### Setting up your agent

An agent is one of your own keys, used by a session on your own machine - never
by Hatch's server, which never calls a model, and never by the night loop, which
never takes a todo. A key reaches a list only while you are a member of it, and
only your own: Peck offers nobody else's.

A key is made on the [Runners page](/runners), never in Peck, and kept out of any
repository. **Your agent**, the first row in the sheet of a list's people, says
which of your keys is let in, or **None**. Tap it to open a picker of your own
live keys, and None. Picking a key lets it in; picking None takes it out; the
one already in does nothing. Letting a different key in over one already there,
or taking one out, first says how many of the list's open todos it holds now -
*None will come back to you* or *N will come back to you* - and asks to go on,
since those todos come back to you before the swap or the removal is made.
Where you hold no live key, the picker says so and links back to this page.

Once a key is in, give `hatch` that same key on the machine the session runs on,
with `hatch config --key <key>` (`hatch config` on its own creates one instead,
where the wall is off - see [the CLI reference](cli-reference#config)).

Letting a key in or taking it out needs signal, and is never queued: with no
signal the row says so and opens nothing.

A session you start on your own machine with that key runs `hatch todos` to
list what it has, reads each one with `hatch show <key>`, writes what it
asks for, and posts it with `hatch comment <key> --draft -`. The session never
sends a todo anywhere else and never closes one itself: a draft hands the todo
straight back to the top of your own inbox, for you to read and send on.

### What your agent can and cannot do

Your agent can do four things with a todo it holds - one assigned to it, in a
list you let it into:

- **Read it**, with its notes, who asked and where it came from.
- **Read its comments and its trail**, to see what has happened to it.
- **Comment on it**, to say what it found or what it needs from you.
- **Post a draft**, an answer that hands the todo back to you.

Everything else stays with you. Your agent cannot close a todo, drop it or
reopen it; hand it on or say who has it; place it in the rank or send it to the
inbox; change its title, notes, due date, who asked or where it came from;
delete it or attach a file to it; file a ticket from it, make it wait on one or
stop a wait; split it or keep time on it; or claim it, start it or move it.

When a session tries, it is told why in one sentence - *closing a todo is a
person's call, not an agent's - comment on it, or post a draft and it goes back
to them* - and nothing is changed. A todo the agent does not hold is not there
to it at all. See [what a key may not do](api-reference#what-a-key-may-not-do-to-a-todo)
for the routes.

## Rank a todo

Drag a row up or down the list to say what comes first. The row is the whole
handle; there is no grip to aim at.

- **By finger:** hold a finger on a row for about a third of a second without
  moving it. The row lifts and follows your finger, and drops where you let
  go. A swipe that starts on a row still scrolls the page: only a held finger
  lifts. While a row is lifted the page keeps still, and the list scrolls by
  itself when the row nears the top or the foot of the screen.
- **By mouse:** press on a row and move a few pixels.
- **By keyboard:** tab to a row, press **Space** to lift it, **Up** and
  **Down** to move it, and **Space** to drop it. **Escape** puts it back where
  it was. A screen reader says where the row stands as it moves, as in
  "Wash up, 3 of 9, before the line".

Drop a row on the far side of today's line and it lands on that side: above
the line it is today, below it it is next. Every other row stays on the side it
was on. A drop shows the new order at once. A drop where the row started
changes nothing, and neither does a tap: a tap on a row never counts as a drag,
and a drag never counts as a tap. Letting go of a row, even where it was
lifted, never opens its page.

A new order made by somebody else shows in the list, but never moves a row from
under your finger: it waits until you drop.

With no signal a drag works the same, and the new order waits on the phone like
any other change (see [what Peck keeps of your
changes](#what-peck-keeps-of-your-changes)). A move is said by the todos the
row now sits between, never by a number, so it lands where you put it among the
todos still there, and never clashes with somebody else's.

### Drag the line

Today's line drags by the same finger, mouse and keyboard gestures as a row
(see above). A drop writes only the line - never a todo - through the same
queue as everything else, and it can stand above every row, so nothing is
today, or below every row, so everything is.

It never clashes: the line is yours alone, so dragging it never asks you
anything, even where you moved it from another phone a moment before. The
last move, from whichever phone, is the one Hatch keeps.

## A todo's page

Tapping a row, whether in the list or in **Done today**, opens that todo's own page, at
`/peck/lists/{list key}/todos/{todo key}`. **Back** returns to the list,
scrolled to where you left it.

A todo made on the phone with no signal has no key yet, so its page opens at
the id Peck gave it instead, and shows no key in the bar. Once the key
arrives, the page shows it and the address changes to match, without losing
your place.

Under the bar - **Back**, the list's name and the todo's key, in IBM Plex
Mono, and the **More** button - are the egg and the title, then one row for each field. Every field
changes where it stands: tap it, change it, and the change shows at once.
There is no **Save** button and no edit mode, and each save is one change to
one field, kept on the phone and sent as the others are, so it works the same
with no signal. Each control is at least 44 pixels tall, has a name a screen
reader says, works by keyboard, and gives the focus back to itself when its
sheet or picker shuts.

- **Title.** Tap it to edit it in place. **Enter**, or leaving the field,
  saves it; **Escape** puts the old title back. A title with nothing in it is
  refused with a sentence and nothing is saved; leaving the field empty puts
  the old title back.
- **Asked by.** The avatar and name, and the day it was added. Tap it for the
  names this list has heard from, the most recent first, with a box to type a
  new one. **Nobody** clears it. With nobody, it says so. Once the todo has been
  asked again (see [a repeat ask is caught](#a-repeat-ask-is-caught)), a line
  under the day says "Asked 3 times": the first ask and each repeat. A todo
  asked once says nothing.
- **Where it came from.** Pick meeting, Slack, email or elsewhere, or **None**;
  edit the name of the meeting, channel or thread, the quote and the link,
  each saved on leaving it. A link that does not start with http:// or https://
  is refused with a sentence. A saved link opens in the browser. A name, a
  quote or a link with no kind is kept as elsewhere. A todo can say which
  meeting it came from: with a name, the page reads "From Fernhill weekly" for
  a meeting or "From #support on Slack" for a channel.
- **Due.** The date, or **No date**. Tap it for the phone's own date picker;
  **Clear** takes the date off. A date that has passed says **Overdue** in
  words, not by colour alone, unless the todo is done or dropped - closed work
  is never overdue.
- **Needs a ticket.** **Yes** or **No**; a tap flips it, and it is saved as it is
  tapped, with no signal too. It is the source of a row's `# ticket` chip. It is
  only a mark: setting it files no ticket in Hatch.
- **Client's report.** **Included** or **Left out**: whether the todo is marked
  to be kept from the client's report. A tap flips it where it stands, and it is
  saved as it is tapped, with no signal too. A todo that is left out stays in
  the list for everybody in it, and its row looks like any other.
- **Who does it.** **You** for you, a name for anyone else, **Nobody yet** for
  a todo nobody has. Tap it for the list's people, and **Nobody**. While your
  own agent has the todo it reads **Your agent**, with **Take it back** beside
  it (see [With your agent](#with-your-agent)); in somebody else's page it
  reads their name and "'s agent".
- **Time.** The time counted on the todo, in all, between **Who does it** and
  **In Hatch**. It counts only seconds that were counted, never the time a
  clock ran. It reads as "41 min" or "2 h 05 min", and "under a minute" for
  less than one. Where more than one person has time, the row opens to show
  each person's share, most first, with **You** for you. A todo with no time
  has no row. It lists no stretches: the time endpoint has those. A stretch
  still waiting on the phone to be sent is not counted yet. It is read from
  the phone's copy, so it shows with no signal.
- **In Hatch.** Drawn only where the todo names a ticket, or its ticket is still
  to be filed, between **Who does it** and **Talk**: one card for each ticket, with its key, a link to the
  ticket on the board that opens in a new tab, its title, and the column it
  stands in. Under the title a bar shows how far the ticket has come: one
  segment for each column the board draws that is not deferred, in the board's
  order, filled up to the ticket's column. A ticket in a terminal column fills
  every segment. A ticket in a deferred column fills none and the card says
  **Shelved**. A screen reader hears the same in words, as in "In Review, 6 of
  8", so nothing is said by the fill alone. A ticket you may not see has no
  bar. The bar is as of the phone's last refresh, and an operator who adds,
  removes or reorders a column changes it at the next one. A row on the list
  keeps its chip and gets no bar. Nothing on a card changes anything; to move a
  never waits on it until you press **Wait on it**.
- A todo in the inbox folds too. Once it waits it is out of the inbox's count
  and out of **Sort**, and in the fold; when the ticket lands, or you press
  **Stop waiting**, it comes back to the inbox.
- A wait Hatch refuses leaves the fold: the todo stands where it stood, and the
  refused-change sheet gives Hatch's own sentence.
- A todo whose ticket is still to be filed waits the same way, from the moment
  the change is queued on the phone. Its row says **Ticket files when you
  land** where a ticket's key would be, beside the key of any ticket it already
  has, and it no longer says it needs a ticket. When Hatch answers, the row
  shows the new ticket's key and its title and goes on waiting on it; the
  column shows once a refresh has told the phone, and one follows the answer.
  If Hatch refuses the change, the todo is back where it stood and says it
  needs a ticket again.
  would be, with no link and no title, and "landed" where the column would be
  if it has. With no signal each card adds when Hatch last answered, as in "as
  of 09:14".

  An open todo's cards have one button each, at least 44 pixels tall, reachable
  by keyboard, and named for the ticket, as in "Stop waiting on HA-12". It asks
  nothing: the change is queued and the page changes at once, with no signal
  too. A ticket the todo waits on has **Stop waiting**, and a sentence under it
  says the todo stays off the list until the ticket lands, then comes back to
  the inbox. After it the todo leaves the fold; a ticket it is also linked to
  keeps its chip and card, and one it was tied to only by the wait loses both.
  A linked ticket that has not landed and that the todo does not wait on has
  **Wait on it** instead, which folds the todo into **Waiting on Hatch** at once,
  from the rank or the inbox. A ticket that has landed, one you may not see, and
  every ticket of a done or dropped todo has neither button.

A field that somebody else changed too, while you were away, says **Needs you**
in words beside its name. Tap it for the question about that field alone; the
other fields go on working. Who does it never says it: the last change made
stands.

**Talk** lists every comment, oldest first, each with who wrote it, when, and
its text as markdown, sanitized the same way a comment on the board is. An
agent's draft is a card of its own: see
[A draft from your agent](#a-draft-from-your-agent). A
comment that counts a repeat ask carries the mono mark "Asked again" over its
text.
**What happened** is a fold, shut at first, of the todo's trail in plain
words - who made it, who changed what, who ticked it - newest first. Where a
change was made at one time and reached Hatch at another, the trail gives
both. Where a ticket sent the todo back to the inbox, the trail says so with no
name: "Its ticket landed, so it came back to the inbox", or "Its ticket was
shelved, so it came back to the inbox".

For a todo whose ticket has landed, its card under **In Hatch** says what is
left to do: "Tell Mary it landed." where the todo says who asked, otherwise
"Tell whoever asked it landed." For a shelved ticket it says "This ticket was
shelved." The line stays after the todo is placed, and goes when the todo is
done or dropped, or when you stop waiting on the ticket.

A comment bar sits fixed at the foot of the page, above the on-screen
keyboard. Sending a comment adds it to Talk at once, and through [the queue
of changes](#what-peck-keeps-of-your-changes) like any other; an empty
comment is never sent. Where you have let an agent into the list and it does
not already have this todo, the bar gains a second button: see
[Ask your agent](#ask-your-agent).

The egg is the checkbox of a row, larger. Tap it to mark an open todo done, and
tap a done todo's egg to open it again. For five seconds after a tick a bar says
"Done: " and the title, with **Undo**, above the comment bar and the on-screen
keyboard.

**More** opens a sheet titled **This todo**. It holds:

- **Drop**, for an open todo. Peck asks nothing first. The page says
  **Dropped** and the day at once, and for five seconds a bar says "Dropped: "
  and the title, with **Undo**, which puts the todo back where it stood.
- **Reopen**, in place of Drop, for a todo that is done or dropped. It puts the
  todo back at the top of Before the line, as unticking a todo in **Done today**
  does.
- **Wait on it**, for an open todo only, after **Drop**. It opens a sheet,
  [Wait on a ticket](#wait-on-a-ticket). A done or dropped todo has no such
  action.
- **Split**, for an open todo only. See [Split a todo](#split-a-todo) below. It is
  left out of the menu for a todo that is done or dropped, not shown off.
- **Copy link**, which copies the todo's address and says **Copied** for a
  moment. A todo made on the phone and not yet sent has no key, so no address:
  the button is off, and says "Not sent yet, so it has no link".
- **Hand off**, for an open todo in a list with somebody else in it, or where you
  have an agent in the list and it does not already have the todo. See
  [Hand off](#hand-off) below.
- **Hatch it**, for an open todo, which files a ticket from it. See
  [Hatch it](#hatch-it) below. It is first in the menu where the todo says it
  needs a ticket, and right after **Drop** where it does not.

A dropped todo's egg is off, and a screen reader says "Dropped: use Reopen in
the menu": Reopen is the one way back. Choosing something in the sheet shuts
it, and the focus goes back to **More**. A change to a todo's state is kept and
sent like any other, so ticking, dropping and reopening all work with no
signal. A todo whose state somebody else changed too says **Needs you** beside
the egg; tap it for the question.

### Wait on a ticket

**Wait on it**, in **More** on the todo's page and in Focus's row of ways out,
is how you find a ticket and make the todo wait on it. It shuts the menu and
opens a sheet with one box, **Ticket key or words**, and the focus in it. Type a
whole key such as HA-12, a number, or some words from the title, and the sheet
lists the tickets that match, each with its key, its title and its column.
Choosing one makes the todo wait on it, with nothing asked: the sheet shuts,
the todo folds into [Waiting on Hatch](#waiting-on-hatch) at once, and its row
and its card show the key and the column. It is queued and sent like any other
change.

- A ticket that has landed, in a done or a deferred column, is not offered, nor
  is one outside your scope, nor one the todo already waits on. A todo is never
  offered, only tickets.
- Finding a ticket by words needs signal. Peck waits a moment after you stop
  typing before it asks, and shows only the answer for what is in the box now.
- With no signal there is no search, and the sheet says "No signal, so Peck
  cannot search. Type a whole ticket key to wait on it." A whole key typed in is
  still offered, as **Wait on HA-12**. Choosing it queues the wait, and the row
  and card show the key and say "Checked when signal returns". When signal
  returns, Hatch checks the key: if it takes the wait, the card fills in the
  title and column at the next refresh; if it refuses, the todo leaves the fold
  and the refused-change sheet gives Hatch's own sentence.
- **Enter** in the box chooses the first ticket listed. Each ticket is a button
  at least 44 pixels tall with a name a screen reader says, as in "Wait on HA-12,
  Mend the gate, To Do", and the sheet holds at 390 pixels wide, in light and in
  dark.

A todo that is done or dropped says which, and when. All of it - the fields,
Talk and the trail - is read from what the phone keeps, so the page is whole
with no signal, the same as [the list](#the-list) is.

An address naming a todo that does not exist, or that is on a list you are
not in, says so in a sentence and links back to your lists.

**Focus**, beside the egg, opens [Focus on that todo](#focus-on-one-todo).

### Split a todo

**Split** turns one todo into two. It is in **More** on the todo's page, after
**Wait on it** and before **Copy link**, and in the row of ways out in
[Focus](#focus-on-one-todo). It opens a sheet titled **Split this todo**, with two
boxes: **First**, which holds the todo's title, and **Second**, which is empty.

- **Split** is off until both boxes say something. A title is one line, and at most
  300 characters, as in the capture bar; a longer one leaves **Split** off and says
  so under the box.
- Enter in **Second** splits.
- Change **First** to rename the todo as you split it. Left as it was, the todo's
  title is not touched.

Pressing it shuts the sheet and the second todo shows at once, right below the
first, on the same side of the line.

The two are peers. **What the second keeps** from the first: who asked, where it
came from, the due date and who does it, and its place in the rank. A line you
had drawn under the first now sits under the second, so the second is not carried
above it. **What stays with the first**: its comments, its time, its notes and the
ticket it is linked to. The second starts with none of those.

Each todo's trail says it: the first says it was split in two, making the second,
and the second says it was split off the first. A todo made on the phone and not
yet sent has no trail until Hatch has sent it.

It works with no signal. The second is made through
[the queue of changes](#what-peck-keeps-of-your-changes), and the rename waits
behind it. Where the first was made on the phone and not yet sent, the second
waits for it. A clash over the rename holds the rename and never the second todo.

From a todo's page you stay on the page. In [Focus](#focus-on-one-todo) the screen
stays on the first todo, the address does not change, and the second is the next
todo, so **Done** on the first opens it.

The sheet works by keyboard, keeps the focus inside while it is open, and gives it
back to the button you pressed when it shuts. Every control is at least 44 pixels
tall. It holds at 390 pixels wide, in light and in dark, and in Focus's three looks.

### Hand off

**Hand off** gives an open todo to somebody else on the list, or to your own agent. It is in **More**
on the todo's page, after **Copy link**, and in the row of ways out in
[Focus](#focus-on-one-todo). It opens a sheet titled **Hand off**.

- **Who it can go to.** Under **Hand off to** are the list's other people, each
  with an avatar and a name, as radio buttons. Where you have let an agent into
  the list, **Your agent** comes first, above the people, with the agent's mark
  beside the words; it is the only key a todo can be handed to, and only your
  own. Never nobody: to give a todo to nobody, use **Who does it** on the page.
  In a list with nobody else in it, **Hand off** is offered only where you have an
  agent. It is not offered for a todo your agent already has, nor for one that is
  done or dropped. With no agent, the sheet and the offer are as they were.
  [Ask your agent](#ask-your-agent) below reaches the same agent two more ways,
  from Focus and from a todo's page.
- **The note.** A box called **Note**, which you can leave empty. A note is a
  comment on the todo, so it shows in Talk, and the person it goes to reads it in
  Sort. Spaces round it are cut off, and a note of nothing is not sent.
- **Hand off** is off until somebody is picked.

Pressing it shuts the sheet and the todo shows at once as theirs, from what the
phone keeps. For five seconds a bar says "Handed to " and the person's name (or
"Handed to your agent"), and the title, with **Undo**. The hand-off waits on the phone that long, so **Undo**
sends nothing and the todo stays as it was. Leaving the page, or the page going
into the background, sends it at once.

From a todo's page you stay on the page. **Who does it** now names the person,
and under it says **From** your name and the day. The note is in Talk. Handed to
your agent, **Who does it** says "Your agent has it". From
[Focus](#focus-on-one-todo), the next todo above the line opens, as it does after
**Not now**; **Undo** goes back to the one you handed off.

The todo lands in the other person's inbox, unplaced, for them to place. Sort
shows it with **From {name}**, the day, and your note as a quote. Handed to your
agent, it goes to no inbox: it stays where it stands in the list, as the agent's.

It works with no signal: the hand-off waits in the queue of changes, and the
[strip](#the-strip-under-the-masthead) counts it. Where somebody else changed who
has the todo in the meantime, **Who does it** says **Needs you** and the question
asks which to keep; until you pick, nothing of the hand-off shows as sent. Keeping
yours sends the note as well.

The sheet works by keyboard, keeps the focus inside while it is open, and gives it
back to the button you pressed when it shuts. Every control is at least 44 pixels
tall and has a name a screen reader says. It holds at 390 pixels wide, in light
and in dark, and in Focus's three looks.

### Ask your agent

Where you have let an agent into a list, three ways all end the same place as
**Hand off**'s **Your agent** row above: your agent gets the todo, with what you
typed as a note, and everything that follows - **Undo**, the todo showing as its
own at once, the queue with no signal - is [Hand off](#hand-off)'s. With no
agent, none of the three shows.

- In [Focus](#focus-on-one-todo), a dashed box between **What moved?** and the
  row of ways out: the agent's mark, **Ask your agent**, and the sentence "It
  drafts when you run it. You read it before anyone does." **Draft it** opens a
  sheet titled **Ask your agent**, with an optional box asking **What do you
  want?** and its own **Draft it**, always on. An empty box sends no note, and
  the todo is the ask. Pressing it moves Focus on to the next todo, the same as
  **Not now**.
- On a todo's page, the comment bar reads **Comment, or ask your agent** and
  gains a second button beside **Send**, 44 pixels square, with the agent's mark
  and named **Ask your agent** for a screen reader. It sends what is typed as
  the note and clears the bar; **Send** still only comments. You stay on the
  page.
- The [hand-off sheet](#hand-off) itself, picking **Your agent**.

The box is drawn, and the bar's second button shows, only for an open todo your
agent does not already have.

Your agent runs only when you run it, never on its own and never in the night
loop, so asking it waits the same way [hand-off](#hand-off) does: with no
signal, the box, the sheet and the bar all say "No signal. Your agent is told
when this phone has signal." Asking still works and waits in the
[queue](#what-peck-keeps-of-your-changes) until signal returns; the bar's
button points at the sentence for a screen reader.

Every control here is at least 44 pixels tall, works by keyboard, and has a
name a screen reader says. It holds at 390 pixels wide, in light and in dark,
and, for the box, in Focus's three looks.

### A draft from your agent

A **draft** is what your agent writes for you to send: a reply, say, or a note to
whoever asked. Hatch never sends one. Peck has no mail, chat or share for it: you
read it, copy it, and send it yourself, wherever it needs to go.

When your agent posts a draft on a todo it has, the todo comes back to you, in
your inbox, and comes before the new asks in [Sort](#the-inbox-and-sort). A todo
that was done or dropped in the meantime stays closed; the draft is kept on it.

On the todo's page, under **Talk**, and in [Focus](#focus-on-one-todo), under
**Progress**, the draft is a card with the agent's mark and the label **Draft
from your agent · not sent**. To another person on the list the label names
whose agent it is, as in **Draft from Mary's agent · not sent**. The text is shown
as markdown, sanitized as a comment's is.

**Copy** puts the draft on the clipboard as the agent wrote it, markdown and all,
and says **Copied** for a moment. Where the browser will not let Peck use the
clipboard, the card selects the text and says to copy it by hand.

**I sent it** is the card's other button. After you have sent the draft where it
needed to go, press it: the label changes from **not sent** to **sent** with the
day, as in **Draft from your agent · sent 7 Dec 2026**, and the button goes. **Copy**
stays. It records only that you said so: Peck sends nothing, and neither does
Hatch. The todo stays open, so you tick it when the ask is finished. Peck offers
**Undo** for five seconds, and until they run out nothing is queued, so **Undo**
sends nothing. The todo's trail gains a line, `Mary said the draft was sent`,
with the time. Where somebody else on the list said it, the label names them
(**sent 7 Dec 2026 by Theo**). Two people who both say it was sent say the same
thing, so it is written once. Only a person on the list can say it; an agent is
refused. You cannot change a draft in Peck: copy it and change it where you send it.

The draft is part of what the phone keeps, so the card, **Copy** and **I sent it**
work with no signal; the mark waits in [the queue of changes](#what-peck-keeps-of-your-changes)
until Hatch can be told. Both buttons are at least 44 pixels tall, work by keyboard,
and a screen reader calls them **Copy draft** and **I sent it (this draft)**. The
card holds at 390 pixels wide, in light and in dark, and in Focus's three looks;
long lines wrap.

### Hatch it

**Hatch it** files a ticket on the board from an open todo. It is in **More** on
the todo's page, and in the row of ways out in [Focus](#focus-on-one-todo). It
opens a sheet titled **Hatch it**. It is left out for a todo that is done or
dropped, not shown off.

- **Project.** It starts on **Choose a project** the first time, and on the
  project you filed into last for this list after that. The choices are the
  boards you can see, as the phone last read them.
- **Type.** **work**, **epic**, **story**, **task** or **bug**. It starts on
  **work**, and on the type you used last for this list after that.
- **Title** and **Description.** They start as the todo's title and its notes,
  and you can change either before you file. The ticket gets what is in the
  boxes, not what the todo says.
- **Hatch it** is off until a project is chosen and the title has something in
  it. With no project kept on the phone, the sheet says so, and the button stays
  off.

The board sees the title and the description, and nothing else from the todo.
The list's name, who asked, the comments and the due date stay in Peck. The sheet
never offers a list.

Pressing it shuts the sheet and changes nothing on the todo. The todo says
**Ticket files when you land** where a ticket's key would be, and waits in
[Waiting on Hatch](#waiting-on-hatch) as soon as the change is kept. With no
signal it is kept in the queue of changes, the
[strip](#the-strip-under-the-masthead) counts it, and the ticket files when
signal returns: once, however many times the phone sends it. While it waits,
**Hatch it** is off, and says "A ticket from this todo is waiting to file", so a
second tap can never make a second ticket.

On the todo's page, a todo that already has a ticket also has **Hatch another**
under its cards in **In Hatch**. It opens the same sheet, and is off for the same
reason while a ticket waits to file.

From a todo's page you stay on the page. From [Focus](#focus-on-one-todo), the
todo is out of the way, so Focus moves on to the next one, the same as after
**Hand off**, and with no next it closes to the list. There is no **Undo**: the
change is in the queue and the strip lists it.

The sheet works by keyboard, keeps the focus inside while it is open, and gives it
back to the button you pressed when it shuts. Every control is at least 44 pixels
tall and has a label a screen reader says. It holds at 390 pixels wide, in light
and in dark.

## Focus on one todo

Focus is one todo on a screen of its own, for when you are working on it. It has
two addresses, and both survive a refresh:

- `/peck/lists/{list key}/focus` is Focus on the list's top todo. Peck looks
  for that todo each time the screen is drawn, and leaves the address as it is.
- `/peck/lists/{list key}/focus/{todo key}` is Focus on that todo. A todo made on
  the phone with no signal has no key yet, so it opens at the id Peck gave it
  instead; once the key arrives the address changes to match, without losing
  your place.

**Focus** in the list's masthead opens the first. **Focus**, beside the egg on a
todo's page, opens the second. It is off, and says why to a screen reader, for a
todo that is done or dropped.

The top todo is the first open todo above your line, in rank order, that is yours
or nobody's. A todo given to somebody else is skipped, and so is one folded away
as [waiting on Hatch](#waiting-on-hatch), which is not above the line. With no
such todo, Focus says so in a sentence and links back to the list, and
**Focus** in the masthead is disabled, with a screen reader told why.

From the top, the screen shows a close button and the word **Focus**; who asked
and where it came from, with the day, saying only what the todo has; the title;
and the quote, where the todo has one. Under the quote is the clock card, for an
open todo: this sitting as `18:42` in large type (`1:02:05` from the first hour),
with a line under it saying `this sitting · 41 min on it in all`, which is every
minute counted on the todo, by anyone. At the right of the card is **Pause**.
Pressing it stops the clock and the button reads **Resume**; **Resume** starts
it again, and the time of the pause is left out of the sitting. Under **Progress** it lists the todo's
comments, oldest first, each with its time, and its day when that is not today.
An agent's draft is [the card with **Copy** and **I sent it**](#a-draft-from-your-agent), under its
time.

**What moved?** and **Log** add a note. A note is a comment on the todo, the same
one the comment bar on a todo's page sends: it shows under **Progress** at once,
goes through [the queue of changes](#what-peck-keeps-of-your-changes) like any
other, and is never sent empty.

Where you have let an agent into the list, next is the dashed box described in
[Ask your agent](#ask-your-agent). It is not drawn where you have none, nor for
a todo your agent already has.

Above the foot is a row of ways out. It holds every action in the one list that
**More** on the todo's page draws too: **Drop** or **Reopen**, **Hatch it**, **Wait on it** and
**Split** for an open todo, **Copy link**, and **Hand off** where the list has
somebody else in it. A way out added to the list shows in both. The row takes no
room where the list is empty. **Drop** says **Dropped** and offers **Undo** for
five seconds, and Focus stays on that todo, with a **Next** button, until you
press it or leave.

At the foot are **Done** and **Not now**. **Done** is the wide button in the
accent colour. It marks the todo done, the same change the egg on the list makes,
through the queue, and opens the next todo. **Not now** sits beside it and
changes nothing: it writes nothing to the todo, which stays where it was in the
rank, and opens the next. A line above them says **Next:** and the next todo's
title, or **Last one.** where there is none.

The next todo is the next open one above your line, in rank order after this one,
and after the last it goes round to the top. It skips a todo somebody else has,
and any you said **Not now** to since you opened Focus. Moving on swaps the
address for the next todo's, so the history does not grow and **Close** still
returns to where you came from. With no next, Focus closes to the list, and the
list says in one line, at the top of the page, how many todos were done in Focus and how
many are left above the line.

**Split** opens the [split sheet](#split-a-todo). Focus stays on this todo and the
second one is the next, so nothing else moves: the address, your note and the
todos you passed are as they were.

**Hand off** opens the [hand-off sheet](#hand-off). Once you press its button the
todo is the other person's (or your agent's), so its clock stops and Focus moves
on to the next one, the same as after **Not now**, and with no next it closes to
the list. A bar offers **Undo** for
five seconds; it brings you back to the todo you handed off.

**Hatch it** opens the [Hatch it sheet](#hatch-it). Once you press its button the
todo waits for its ticket, so Focus moves on to the next one, the same as after
**Hand off**, with no **Undo**.

On the right of the top is which one this is among today's, as **2 of 4 today**:
the todos done today and the open ones above your line down to this one, over the
todos done today and every one above the line, a todo somebody else has
included. A todo that is not above the line shows no count.

If the todo is closed from somewhere else while Focus is on it - another device,
or another member of the list - Focus keeps it on screen, says who marked it done
or dropped it, and offers **Next** in place of **Done** and **Not now**.

**Close** returns to where you came from: the list, scrolled where you left it,
or the todo's page. Opened at its own address, with nothing of Peck's behind it,
it goes to the page of that todo, or to the list for the top todo.

**Pick a look.** The three dots at the top right of Focus open a menu. Under
**Look** are three choices: **Night**, **Day** and **Orange**. Picking one
changes Focus at once and leaves the menu open, so you see it. **Night** is the
look until you pick another: Peck's dark colours. **Day** is Peck's light ones.
**Orange** puts the orange behind everything, with dark text, a darker orange
for cards and dark outlines on the buttons. None of them follows the device's
light or dark setting. A look is for Focus only: the list and a todo's page
still follow the device.

The look stays on that phone, the same for every list. It goes nowhere else, not
to Hatch and not to another phone, and signing out of Peck leaves it, since it
says nothing about a todo. A browser that will not keep it shows Night.

**Turn the clock off.** The same menu holds **Keep time on my todos**, a switch
that is on until you turn it off, in the menu of a todo and in the one with no
todo. Turned off, Focus draws no clock card and starts no clock, whatever opens
it, and a todo's page still shows the time already kept. It is yours, not the
phone's: Peck queues the change like any other, so it holds for every device you
use the next time each has signal, and nobody else's changes. A clock running
when you turn it off stops and is kept as it would on **Pause**, or asks first
where it ran more than two hours. Time already kept stays, and time already
queued is still sent. Turn it on and Focus starts a clock on the todo it is on.

Focus reads what the phone keeps and writes through the queue, so it works with
no signal, and the [strip](#the-strip-under-the-masthead) stays under the top. It works at
390 pixels wide, and every control is at least 44 pixels tall.

### What focus counts

Only while **Keep time on my todos** is on. Turned off in Focus's menu, nothing below starts, on any device you use.

The clock counts each minute of a person's once, however many devices ran it, and the first stretch to arrive keeps it. Focus left
running on a phone while you work on another device counts those minutes one time, and a piece shorter than ten seconds is not counted.

The clock starts when Focus opens on an open todo, and nothing is sent yet: the phone keeps the start time, and the clock is read
from it, so locking the phone or using another app does not stop it. It stops, and the time is queued like any other change, on
**Pause**, **Close**, **Done**, **Not now**, **Next**, **Drop**, **Hand off** and signing out. The next todo starts a clock of its
own. **Split** does not stop it. Leaving the app does not stop it either: opening Peck at `/peck/` with a clock still running goes
straight back to Focus on that todo, once each time Peck is opened, with the time right.

A todo closed from somewhere else stops the clock at the time it was closed. A clock with no signal runs and is counted the same,
and is sent when the signal comes back. Pausing and then reloading starts a fresh sitting, since only a running clock is kept.

A stretch that ran more than two hours is not sent as it is: a sheet asks whether all of it counted before any of it is kept, on
**Pause**, **Close**, **Done**, **Not now**, **Next**, **Drop**, **Hand off** and signing out alike. Two hours or less never asks.
The sheet offers three answers: **All of it**, **None of it**, or **It ended earlier**, which opens a range from the stretch's
start to its end to say when, starting at the last note, pause or split on it. Nothing in the sheet can say more time than the
clock ran, and none of it is typed in by hand. The next todo's clock does not start, and the sheet comes back at every launch of
Peck, until it is answered.

A [list's report](lists-and-todos#the-report) adds up this time for any dates, everybody's together. It takes the time that counted,
from each stretch's start, and only the part that falls inside the dates asked for. Nothing built for the board counts it.

Your own Focus time inside [a work session](#time) is shown there too, the same way: the part of each stretch that falls inside
the session's own start and end. It adds no hours to the session, and nothing about Focus itself changes for it being shown there.

## The report

`/peck/lists/{list key}/report` adds up one list over any dates: what came in, what went out, who
asked, what went to engineering and how long it took. Open it with **Report**, under the counts in
[the list](#the-list)'s masthead, where **Time** stands beside it: that one is [your work sessions](#time). **‹ Back** returns to the list. What each figure counts is in
[a list's report](lists-and-todos#the-report).

**It needs signal.** Hatch adds it up, since the phone's copy does not reach far enough back. With
no signal the page says so and keeps the period control, and it reads again when the signal
returns. A report already on screen stays while the period is the same.

### The period

Choose **This week**, **Last week**, **This month**, **Last month** or **Pick dates**. Pick dates
takes a first day and a last day, then **Show**. It refuses a last day before the first, and more
than 366 days. Weeks start on Monday, days are your device's own, and the report opens on this week.

The address keeps the days themselves, such as `?week=2026-11-30`, `?month=2026-11` or
`?from=2026-11-03&to=2026-11-14`. Reload it, or send it to another member of the list, weeks later:
it shows the same days. One offset from UTC covers the whole period, so a period with a clock change
in it puts some day edges an hour out.

### What it shows

- **Came in**: todos made. A week or month is also compared with the one before. One still
  running is compared with the whole of the one before.
- **Went out**: done and dropped, said apart.
- **Open**, or **Open now** while the period runs: todos open at its end, and how far that moved.
- **Median to done**: from asked to done, over the todos done.
- **Time**: the [time everybody kept](#what-focus-counts), and each person's share where more than
  one kept some.
- **Asked again**: how many todos were asked for more than once: those with a repeat ask in the
  period, open, done or dropped. Each counts once.
- **Who asked**: todos in and out for each name. Yours reads **You**.
- **Where it came from**: meetings, Slack, email, elsewhere, or not said.
- **In and out, by day**: asks in and todos out, a pair of bars for each day, came in on the left and
  went out on the right, from one baseline. A **Chart** and **Table** switch sits above it; it opens
  on the chart, and the choice stays on that device. The table holds the very same numbers, a row for
  each bar with a totals row beneath. The chart is named for a screen reader and sums itself up in a
  sentence: how many came in, how many went out, over how many days, and the busiest day. Colour is
  never the only sign: a legend names each colour, came in is always the left bar, each bar has its
  number above it (where the bars are too narrow, the number shows when a bar is pointed at, touched
  or reached with the arrow keys), and the two bars of a pair have a gap between them. Up to 31 days
  are drawn by day; a longer period is drawn by week, each named by its Monday, and the card then
  reads **In and out, by week**. A week that starts before the period counts only the days inside it.
  On a phone the bars narrow to fit, and past a least width the chart scrolls sideways inside its own
  card, never the page. A period with nothing in or out says so.
- **With engineering**: tickets sent, how many of those landed, how many were shelved, how many
  todos came back and how many shipped. Shipped tickets open on the board. One you may not see is
  counted and not named.
- **Oldest still open**: up to five todos, with who asked and how old each was at the period's end,
  or now. One asked for more than once by then also says how often, as in **asked 3×**. Each opens [its page](#a-todos-page). A todo closed long ago since may not be on your
  phone any more, and its page says so.
- **Time by todo**: the most first. Ten show, and a button shows the rest.

### The client's version

The masthead has a switch, **Written for**, with two buttons: **For you** and **For** and the list's name. The second reads
the report as the person you send it to would: what was delivered, who it was for and what engineering shipped, in plain words. The
address keeps the choice as `&for=client`, so a reload, or a link sent to another member, opens the same version. Changing the period
keeps it.

It holds:

- **A sentence or two** made from the counts. The first says how many things were done, in words that name the period: "This
  week", "In the week of 30 Nov", "In November", "From 3 to 14 Nov" or "On 30 Nov". A period with nothing done says
  "Nothing was delivered", and nothing more. The second says, for the parts that have something to say, how many new asks were taken
  in, how many went to engineering and how many of those have shipped. A part with nothing in it is left out, and so is a
  second sentence with no part left.
- **Delivered**: the todos done in the period, in groups by who asked, the largest group first and ties by name. A group is headed
  **For** and the name and its count. Each line is the todo's own title, as written. To change a line, change the todo. Each opens
  [the todo's page](#a-todos-page). A group shows three, and a button shows the rest. Todos asked by nobody, or by you, stand last
  under **Also done**, however many there are, so the version you send never has a group headed with your own name. A dropped todo is
  not listed and does not count as done.
- **Shipped by engineering**: the tickets that shipped in the period, by key and title. Each opens on the board. A ticket you may
  not see is not named: the list ends "and 1 more", or, where none can be named, says how many tickets shipped. A section with
  nothing in it is not drawn.

It never holds:

- A todo [left out of the report](#a-todos-page), in any count, line, title or hour. Hatch leaves it out before it adds anything
  up, so nothing here hides it after the fact. The same goes for a ticket linked only to todos left out.
- Anything of how fast, how old or how often: no chart, no table, no median, no repeat asks, and no comparison with the week before.
- Hours, until you choose them.

**Leave a todo out** on its page, with **Client's report**: a tap flips it between **Included** and **Left out**.

**Send it** is a panel beside the report, and above it on a phone. It says this is what you send and that clients never see Peck, and how many todos
were left out of the period.

**Include hours** is a tick in that panel, off the first time. The hours stand beside it. Ticking it adds how much time went into the
work to the second sentence, and the panel then says how much time the todos left out had. The hours are the time kept on todos that
are not left out, cut to the period. Peck keeps the tick for each list on this phone alone. Where no time was kept in the
period, there is no tick, and time on todos left out does not offer one.

**Copy as text** is a button in that panel. It puts the client's version on the clipboard as plain text, for you to paste into an
email or a message. Peck sends nothing: you do. The text runs in this order:

1. The list's name and the period, then the opening sentences.
2. **Delivered**, then each group's heading and a line for each todo, beginning "- ".
3. **Shipped by engineering**, then a line for each ticket, with its key and title.

Every todo of every group is a line, however many the page folds behind "Show more". It is line breaks and hyphens and nothing else,
with no markdown and no HTML, so it reads right in a plain-text email. Hours are in it only while **Include hours** is ticked, and a
todo left out is never in it. The page says **Copied** for a moment. Where the browser refuses the clipboard, Peck shows the text in
a box, selected, and says to copy it by hand. It copies what is on the screen and makes no call, so it works with no signal once the
report has been read.

**Download PDF**, in that panel too, saves the client's version for the period on screen as a file, ready to send: the list's
name and the period, the opening sentences, every delivered todo under its group, and the tickets that shipped, each written
out in full and never a link or a button - there is nothing on the page to press. Hours are in the file only where **Include
hours** is ticked, and a todo left out is in none of it. It is in the light look, on Letter paper, with a group's heading
never the last line of a page; a long report runs on to more pages, numbered in the footer. The file is named for the list and
the period's last day, `Fern Street report 2026-12-04.pdf`, a character the file system refuses becoming a hyphen. While it is
made the button says "Preparing…" and cannot be pressed twice; where it cannot be made, the sentence saying why stands under
it, and with no signal it says so instead of trying.

## Clock in and out

**Clock in** says you are sitting down to work. It starts a work session: a start, and an end once you clock out.
It is a person's own, not a list's, and it is not the clock that [Focus](#focus-on-one-todo) keeps on a todo.

A person who is not clocked in sees **Clock in** under the counts in a list's masthead, and on Peck's first screen
when they are in no list, beside **New list**. One press starts a session now. [**Time**](#time) is there too, beside
**Report** in a list's masthead and beside **Clock in** on the first screen, and the line on the bar that says since when
and how long is a link to it.

While you are clocked in, a bar sits at the top of every screen: the list, a todo's page, Sort, the report, Focus,
meeting mode and its review. It says **Clocked in**, the time the session started and how long it has run, in
hours and minutes, such as `2h 5m`. The length moves each minute while a screen is open. The bar holds **Clock out**
and **What did you just do?**, which opens [the note form](#write-down-what-you-just-did). It stays at the top as the
page scrolls and never covers a screen's own bar at the foot.

**Started earlier?** shows for the first ten minutes. It takes a time of day and moves the start there: the latest
moment at or before now that reads that time, so today's, or yesterday's where the time is still ahead of now. That is
never more than 24 hours back. Where the new start would run into another of your sessions, or Hatch says no for another
reason, the bar shows Hatch's sentence and nothing changes.

**Clock out** is one press. Peck then shows a card with how long the session ran, **What was it for?**, **It ended
earlier** and **Done**. **What was it for?** is a one-line box, **Ticket** and **Save**: the line is the session's purpose, at most
300 characters, and it shows on [the Time page](#time). Once saved it stays on the card under the words `For:`.
A ticket the line names is shown as a chip on the Time page, as [below](#tickets-in-a-session) says: type its key in any
case, or press **Ticket** to find it.
**It ended earlier** takes a time of day between the start and now. The card stays until **Done**, or until you clock in
again. A session that has run more than 24 hours is not ended by one press: **Clock out** asks for a date and time
first, from the start to 24 hours after it, or to now where that is sooner, and ends nothing until it has one.

A todo you make or finish while clocked in joins the session as a line, **Made** or **Done**, among its notes: on [the
note form](#write-down-what-you-just-did), on [the Time page](#time) and on [a session's page](#a-sessions-page). A
session [added after the fact](#add-a-session) gathers none.

Clocking in, clocking out, moving a start or an end, saving a note and saving a purpose are never queued. Each needs
signal, and with none says so and does nothing else. The bar keeps counting from the start the phone holds. A session you start on one device shows on
your others the next time they look, with no reload, and so does its end.

Signing out of Peck clears what the phone holds of the session, the card and any note you had typed and not saved.
Hatch is not told: the session keeps running there, and shows again when you sign in. The routes are in [the API
reference](api-reference).

### Write down what you just did

**What did you just do?** on the bar opens the note form, from any screen. It has an address of its own,
`/peck/note`, so a link can go straight to it. The form is not drawn over itself: on the form the bar leaves the
button off. The back arrow returns to where you were; opened by its address with nothing of Peck's behind it, it goes to
your lists.

The form is a box labelled **What did you just do?** and **Save**. **Ctrl+Enter**, or **Command+Enter**, saves too.
A blank box sends nothing, and **Save** waits until there is text. After a save the box is empty and has the cursor,
so the next note can be typed at once. A note is saved on the session running, as plain text with markdown.

On a computer the box is the same editor the board's comment box writes in: markdown is highlighted as you type,
coloured for Peck's own look and the device's light or dark setting. On a touch screen, or until the editor has
arrived, it is the plain box instead - Monaco does not support touch.

Under the box are the session's notes so far, oldest first. Each has the time it was made, as `14:05`, and a short date
before it where it was not made today. The text is drawn as markdown, the way a todo's comments are.

A todo you made or finished in the session is a line among the notes, in time order with them: **Made** or **Done** in
bold, the todo's title, and the time as a note's time reads. The title opens the todo. A todo you can no longer see, such
as one in a list you have left, reads `Made a todo you can no longer see`, with no title and no link. A line has no
buttons here: it is deleted on [the session's page](#a-sessions-page), and it is never edited.

Each note has **Edit** and **Delete**. **Edit** opens its text and its time, as a date and time, with **Save** and
**Cancel**; the time stays between the session's start and now, and **Save** sends only what you changed. **Delete**
asks once, `Delete this note?`, with **Delete** and **Keep**, since the text is lost. Both need signal, and a refusal
shows Hatch's own sentence beside the note and changes nothing. The list changes in place.

A note typed and not saved is still in the box when you open the form again on that phone, even after the screen was
closed. It goes when the note is saved, when the session it was typed in is no longer the one running, and when you
sign out.

Notes are never queued, as the clock is not. Saving needs signal: with none, **Save** says `Saving a note needs signal.`
and the text stays in the box. The notes are read from Hatch each time the form opens, and again when signal returns,
and the phone keeps no copy of them; with no signal they say `Notes need signal to show.`. Where a save is lost on the
way, the same note sent again is written once. Where Hatch refuses a note, such as for a session that has ended, the
form shows Hatch's sentence.

With no session running the form says so and offers **Clock in**.

Name the tickets you worked on by typing their keys, such as `HA-12` or `ha-12`, or press **Ticket** under the box.
**Ticket** opens a search for a ticket by its key or by words in its title. Each ticket it finds is a row with its
key, its column and its title, and pressing one writes its key into the box where the cursor was, with a space either
side where one is needed, and puts the cursor after it. A ticket that has landed is offered too, since a note is as
much about a ticket that is done. A ticket you may not see is never found. **Ticket** is under every note box: this
one, the one that opens with **Edit**, and the one that opens with **Add a note** on [a session's
page](#a-sessions-page). So is [**Attach**](#attach-a-file).

The search needs signal. With none, the sheet says `No signal, so Peck cannot search. Type the key into the note
yourself.` and offers nothing; a key you type yourself works as ever.

### Attach a file

Put a picture or a file in a note. **Attach** is beside **Ticket**, under every note box: the one on this form, the one
that opens with **Edit**, the one that opens with **Add a note** on [a session's page](#a-sessions-page), and each note
on [Add a session](#add-a-session). It opens the phone's own chooser, which offers the camera, the photos and the files.
Pick one file; **Attach** picks one at a time.

On a computer you can also **paste** a picture into the box, and **drop** files on it. Both work in the editor and in the
plain box alike. Over the box a file shows `Drop to attach`. Several files dropped together are uploaded in order, one
to a line; if Hatch refuses one, the ones after it are not sent, nothing is written, and the sentence names the file.

The file goes to Hatch with no project named. While it uploads the box says `Uploading a file…`, and **Save** waits, so a
note is never saved before its link is in it. Then the link is written into the text where the cursor was, as markdown:
a picture as an image, `![door.png](/api/images/…)`, and any other file as a link under its own name,
`[invoice.pdf](/api/attachments/…)`. A picture over 2 MB is drawn smaller before it is sent, as the board does; any other
file is sent as it is.

A file Hatch refuses, such as `That file is larger than 25 MB.` or `that file is empty`, shows Hatch's own sentence under
the box and leaves the text as it was. Attaching needs signal and is never queued: with none, **Attach** is shut and says
`Attach needs signal.`, and so does a paste or a drop.

A saved note draws a picture inside the note, no wider than the column. Any other file is a link, and opening it
downloads the file.

The note's text is the only record of what is attached. Take the link out of the text, and the file is no longer on the
note. The file itself is not deleted from Hatch: Peck never deletes one.

**Who can read an attached file.** Hatch does not tie a file to the note it was attached to. Once a link exists, any
person signed in to Hatch and approved, and any API key, can read the file at that link - not only someone who can see
the note. The link holds a long random id, so it cannot be guessed, but anyone who has it can use it. Do not attach what
only the people on the note should read.

### Tickets in a session

Hatch reads the keys out of a session's purpose and its notes, and the page shows the tickets they name as chips under
the purpose, in the order each first appears: on the note form, on [the Time page](#time) in the list and in [the
calendar](#the-calendar), and on [a session's page](#a-sessions-page). Each chip is a link that opens the ticket on the
board in a new tab, and shows the key and the column the ticket stands in. A screen reader also hears its title and type.

A key in a note's text that names one of the session's tickets is a link too, whatever case it was typed in, and stays
as it was typed. A key that names no ticket, or sits in a code span or inside a link of its own, stays plain text.

A ticket you may not see is a plain chip reading **outside your scope**, with no link, and `landed` after it where it
has. The chips are read from Hatch with the session: after you save, change or delete a note, the page reads the session
again, so a key you have just typed shows as a chip. If that read fails, the chips stay as they were.

## Time

`/peck/time` lists the work sessions you have kept, a month at a time, with each one's hours and what is in it.
Open it with **Time** beside **Report** in a list's masthead, by pressing the time on [the
bar](#clock-in-and-out) while you are clocked in, or with **Time** on Peck's first screen when you are in no list.
**‹ Back** returns to where you were. The sessions are your own: nobody else's is ever shown, and an agent's key
cannot read them.

**It needs signal.** Hatch lists them, since the phone keeps no copy of past sessions. With no signal the page says
`Time needs signal. It reads again when signal returns.`, keeps the month control and offers **Try again**; it reads
again when the signal returns. A month already on screen stays while the month is the same, and clocking in or out
shows on it at once.

The page opens on this month. The two arrows in the masthead move to the month before and the month after; the next
is shut on this month, since no session starts in the future. The address keeps the month, such as `?month=2026-11`,
so a reload or a copied link shows the same one. Days are your device's own, read by one offset from UTC for the whole
month.

The masthead says the month, the total hours of its ended sessions and how many sessions it has. Under it the
sessions are grouped by the day they started, the newest day first, each day headed by its date and its hours. A
session that crosses midnight is under the day it started, and its end carries a short date, such as `22:00–1 Dec
00:30`.

**Round hours** is in the masthead: **Exact**, **Quarter hour** or **Half hour**. It rounds every session's hours to
the nearest step, a tie going up, and is off (**Exact**) until you choose otherwise; the choice is your own and holds
on every device. Changing it changes every figure on the page at once. A session a step moved shows its exact length
beside its hours, as `2.50 h · 2:37`; one that rounds to nothing is still listed, as `0.00 h`. A session you are still
in is never rounded, whatever the step.

Each session shows when it started and ended, and its hours as a decimal to two places: `09:00–11:30 · 2.50 h`. That
line is a link to [the session's own page](#a-sessions-page), so it can be copied or opened in a new tab. It
shows its purpose where it has one, and its notes in order, each with its time, a short date before it where it was
made on another day than the session began, and its text drawn as markdown. A note of more than six lines, or more than
400 characters, is folded: **Show more** opens it and **Show less** folds it again. The tickets the purpose and the notes
name are [chips](#tickets-in-a-session) under the purpose, and a key in a note that names one is a link.

A todo made or finished while the session ran is a line among its notes, in time order: **Made** or **Done** in bold,
the todo's title as a link that opens it, and the time, with a short date where it was on another day. A todo you can
no longer see reads `Made a todo you can no longer see`, as plain text. The Time page gives a line no buttons.

Under the notes, a session says how much of it you spent in [Focus](#what-focus-counts), as `1 h 10 min in Focus`, where any of
it was; a session with none draws nothing here. Under that, the todos Focus time falls on are listed, the most time first, each
opening its page; time on a todo you can no longer see is added into one row, **todos you can no longer see**, which sorts in by
its own seconds too. This adds no hours to the session - a session's hours, and the day's and the month's totals, are its own
start and end alone - and nothing about Focus itself changes: opening it does not clock you in, and clocking out does not stop it.

A session you are still in is listed first and marked `Running · 1h 12m so far`. It is in no total, since it has no
end yet. The day and month totals add up the hours on screen, so what is on screen always adds up.

A month with no session says so in a sentence and offers **Clock in**. **Clock in** is in the masthead too, for a
person who is not clocked in, and so is [**Add a session**](#add-a-session), which is how you put a day right after the
fact. The routes are in [the API reference](api-reference).

### The month as a CSV

**Download CSV** is in the masthead, under **Round hours**, in the list and in the calendar. It saves the month on
screen as a file, one row for each session that has ended, so the hours can go into a spreadsheet. A line beside it
says how many sessions the file holds, as `3 sessions in the file.` A session you are still in is left out until you
clock out, and the line says so. A month with no session shows no button, and one with none ended has it shut.

**It needs signal.** The file is made by Hatch each time you press the button, since the phone keeps no copy of past
sessions. While it is on its way the button says **Preparing…** and does nothing more if pressed again. With no signal
it is shut and says `Download CSV needs signal.`; where Hatch refuses, the page says why in its words.

The file is named `work-sessions-2026-11.csv` for the month it holds, and opens as UTF-8, so a spreadsheet reads
accents and dashes as they were written. It has one row for each session, oldest first, and no totals row. Its columns:

- **Date**: the day the session started, as `2026-11-03`.
- **Time**: when it started, on a 24 hour clock, as `09:10`.
- **Hours**: its hours as a decimal, to at most two places, rounded by your [**Round hours**](#time) step, such as `2.5`.
- **Purpose**: the session's purpose where it has one. Where it has none, Hatch makes one from its notes: the first line
  of each note, with a heading or list mark taken off, joined with `; `, then ` - ` and the ticket keys those lines do
  not already hold. It is cut at 300 characters, ending in `…`. Todo lines and Focus are never used. A purpose that
  starts `=`, `+`, `-` or `@` gets a `'` in front, so a spreadsheet does not read it as a formula.

### The calendar

The **View** switch in the masthead, beside the month arrows, changes the page between **List** and **Calendar**. The
two read the same month: moving a month, the totals and rounding in the masthead, and the sentence for no signal are
the list's own. The address keeps the choice beside the month, `?month=2026-11&view=calendar`, so a reload or a copied
link opens the same view. The list is the default and is written with no `view`, so an address you already hold is
unchanged. Moving a month keeps the view.

The calendar is the month as a grid of weeks, Monday first, as a list's report starts its weeks. Today is marked with
the word **Today** and a thick outline. A day outside the month is dimmed and empty. Each day shows its sessions in the
order they started, each as its start and its hours, such as `09:00 · 2.50 h`, and the day's total. A session you are
still in is drawn on the day it started as `09:00 · Running`, with a dashed border, and is in no total. A session is a
link to [its page](#a-sessions-page). **Add** on a day opens [the form](#add-a-session) with that day filled in; a day
after today has none, since the form refuses one. An empty month still draws the grid, since every day has **Add**.

A day shows its first three sessions. Past three it says `+2 more`, and pressing that opens the list at that day:
`?month=2026-11&day=2026-11-05`. The list scrolls to the day and puts focus on its heading.

On a screen narrower than 48rem, a phone, a day has no room for its sessions and shows its number, how many sessions it
has and its hours, one under another. Today's number is filled in. Pressing a day, by tap, **Enter** or **Space**,
selects it and lists its sessions under the grid, with **Add**. Moving to another month clears the selection. A session
listed there is drawn as on the list, so its [ticket chips](#tickets-in-a-session) show with it.

**Keys.** The grid is one place on the **Tab** key: today where it is in the month, else the 1st. The arrow keys move
between days: **Left** and **Right** by a day, **Up** and **Down** by a week, **Home** and **End** to the first and
last day of the week in the month. A move that would leave the month stays where it is. **Tab** from a day then reaches
that day's own links. A screen reader hears each day's date, whether it is today, how many sessions it has and their
hours, such as `Tuesday 10 November, today, 2 sessions, 3.50 hours`, or `no sessions`.

Nothing on the calendar is told by colour alone: today is a word and a thick outline, a running session is a word and a
dashed border, a pressed day is marked selected and has a thick outline, and a day outside the month is empty.

### The month's tickets

Under the month's sessions, in the list and in the calendar alike, **Tickets** names each ticket the month's sessions
mention in a purpose or a note, once each, in the order they were first named. A line is the ticket's key, its title
and its column, and it is a link: it opens the ticket on the board, in a new tab, at `/issues/HA-12`. The section is
read on its own from `GET /api/me/work-sessions/tickets`, so it needs signal; with none it says `Tickets need signal. It
reads again when signal returns.` and offers **Try again**. A month already drawn stays drawn through a read that brings
nothing back. It is not drawn until the sessions are, so the page's own waiting sentence is not said twice.

**Copy as text** puts the brief on the clipboard. Its first line is `Tickets named in November 2026`, the month's name
with its year, then a blank line, then a line for each ticket:

```
- HA-12 · A title · In Progress · 3 Nov, 5 Nov
```

The days are those a session naming the ticket started on. Where the browser refuses the clipboard, the text is shown
in a box, selected, to copy by hand, with the same note the report gives.

**Download** saves the same brief as markdown, named `tickets-2026-11.md`. It opens with `# Tickets named in November
2026`, and each line makes the key a link to the ticket at the address the page is open at:

```
- [HA-12](https://hatch.example/issues/HA-12) A title · In Progress · 3 Nov, 5 Nov
```

A title's line breaks are folded to one line, and in the file its markdown marks are escaped so it reads as written.

A ticket you may not see is never named. It is counted: the brief ends with a blank line and `and 2 more outside your
scope`, or `and 1 more` for one, in italics in the file. A month that named no ticket says `No ticket was named in
November 2026.` and shows neither button.

**Hours are not in the brief.** It names tickets and the days they were named, and nothing of how long a session ran;
the hours stay on the page above it and in [the report](#the-report).

### Add a session

**Add a session** is in the masthead beside **Clock in**, and in a month with no session. It opens a form at
`/peck/time/new` for time you did not clock. **This is the ordinary way to put right a day the clock was not used**: open
the month it was in, press **Add a session**, and give the day, the start and the end. Any day in the past is taken, in
any month or year. In a month gone by the form opens on that month's last day, so you land in the month you were
reading; in this month it opens on today. Change **Day** to the day it was.

The form has these fields, each with a label:

- **Day**, a date that cannot be later than today.
- **Start** and **End**, as clock times on that day. An end that is not after the start is read as the next day's, so a
  session that ran past midnight is `22:00` to `01:30`.
- **Hours**, a decimal such as `1.5`. **End** and **Hours** work each other out: type `1.5` and the end is set 90 minutes
  after the start; set the end and the hours show to two places, exact, as `1.33`. Whichever you typed last stands.
- **What was it for?**, the purpose, as on [a session's page](#a-sessions-page), with **Ticket** under it. Where the
  key will not fit in the 300 characters, nothing is written and a line beside **Ticket** says so.
- **Notes**, as many as you like. **Add a note** opens a box and a time; leave the time blank and the note is placed at the
  end of the session. Each box has its own **Ticket**, which writes a key where the cursor is, as in [the note
  form](#write-down-what-you-just-did), and its own [**Attach**](#attach-a-file), which puts a picture or a file in the note. **Save** waits while a file is uploading. **Remove** takes a note off the form. Each box is [the same
  editor](#write-down-what-you-just-did) a computer gets elsewhere in Peck, and the plain box on a touch screen.

**Save** is shut until a start and an end are known. It writes the session and its notes together, so a refusal writes
none of them, and then it returns to the Time page on the month the session is in, with the session in its place.
Where Hatch says no, its own sentence shows and everything you typed stays, so you can mend it and press **Save** again.
A session that would run into another of yours is refused with a sentence that names the other by its day and time, such
as `this would run into the session that started 2026-12-05 09:00 and ended 2026-12-05 11:00`. A session may be added
while you are clocked in, so long as the two do not overlap. One that ends in the future, or is more than 24 hours long,
is refused too. Sessions that touch end to end, one ending when the next starts, do not overlap.

Pressing **Save** again after an answer was lost writes the session once. **‹ Back** and **Cancel** return to the Time
page without writing anything. Adding a session needs signal and is never queued: with none, the form says `Adding a
session needs signal.` and keeps what you typed.

### A session's page

Any session may be changed, the one you are in and any that ended, whenever it was. Open one by pressing its time on
the Time page. It has an address of its own, `/peck/time/{id}`, which survives a reload and can be copied. **‹ Back**
returns to the Time page of the session's month. The heading is the day the session began.

**It needs signal.** Hatch holds the session, so the page reads it each time it opens, and again when signal returns,
and the phone keeps no copy. With no signal it says `A session needs signal. It reads again when signal returns.` and
offers **Try again**. A session Hatch no longer has, such as one deleted on another device, says so and offers **Back
to Time**.

The page has these fields, each with a label:

- **Start** and **End**, as a date and time. Where the session is still running, the end is not a box: the page says
  `Its end is set by Clock out.`, and **Clock out** on the bar ends it. When you do, the page turns into an ended
  session's with no reload.
- **Length**, the span between the two as they stand in the boxes, in hours and minutes, such as `2:37`. It moves as you
  type, and is blank where the two times are not a span, such as an end before the start. For a running session it is
  `Length so far`.
- **Hours**, as Hatch last saved them, to two places, rounded as your [**Round hours**](#time) step says. Peck does no
  rounding of its own, so **Hours** moves when you press **Save**, not as you type.
- **What was it for?**, the session's purpose: one line, at most 300 characters. Clear it and save to remove it. **Ticket**
  is under it, as under a note, and writes a key where the cursor is, unless the key would not fit.

**Save** sends only the fields you changed and shuts until one has changed. Hatch holds what you save: where it
says no, its own sentence shows beside the field it belongs to, the end if you changed the end, else the start, else
the purpose, and nothing you typed is cleared. A change that runs into another of your sessions, or is
more than 24 hours long, is refused this way. A note that would fall outside the new times moves to the nearest end of
the session, and none is lost; the page shows the notes as Hatch now has them.

Under the fields are the session's [ticket chips](#tickets-in-a-session).

Below them, as on the Time page, the session says how much of it you spent in [Focus](#what-focus-counts) and lists the
todos it was on, most time first, each a link to its page; nothing is drawn where the session has none. It moves with **Save**:
changing the start or the end changes how much of your Focus time now falls inside the session.

Under that are the session's notes, oldest first, each with **Edit** and **Delete** as in [the note
form](#write-down-what-you-just-did), here on any session. The todos made or finished in the session are lines among
them, **Made** or **Done** and the todo's title, which opens the todo. A line has **Delete** and no **Edit**: it asks
once, `Delete this line? The todo stays.`, with **Delete** and **Keep**, and the todo is not touched. It needs signal,
and a refusal shows Hatch's sentence under the line and keeps it. A session with only lines does not say `No notes.` **Add a note** opens the same two boxes, with **Ticket** and [**Attach**](#attach-a-file), with the time at the
end of an ended session, or now for a running one, and you may pick any time inside the session. The text box is
[the same editor](#write-down-what-you-just-did) a computer gets elsewhere in Peck, and the plain box on a touch
screen. Each save needs signal and shows Hatch's sentence where it is refused.

**Delete session** asks once, `Delete this session and its 3 notes?`, with the number of notes that go with it, and
**Delete** and **Keep**. Where the session has todo lines it counts them too, `Delete this session and its 2 notes and
1 todo line?`, or `...its 2 todo lines?` with no notes. **Delete** removes the session, its notes and its lines, and the page returns to the Time page of its
month. A session you are still in may be deleted too: the bar then goes, as it does after **Clock out**. Nothing is
queued: with no signal the sentence says so and nothing is deleted.

## Install it

Peck installs as an app of its own, named Peck, with its own icon: an egg with
a tick on it, on orange. It sits beside Hatch, and installing one does not
install the other.

**Android, Chrome.** Open `<your-hatch-origin>/peck/`, sign in if asked, then
menu (⋮) → **Install app**.

**iPhone, Safari.** Open the same address, then Share → **Add to Home Screen**.
Sign in if asked.

**Desktop, Chrome or Edge.** Open the same address and use the install icon at
the right of the address bar.

An installed Peck is the one a browser keeps storage for: see [what Peck keeps
on the phone](#what-peck-keeps-on-the-phone).

## Working with no signal

Once you have opened Peck with signal, it opens without it, at `/peck/` and at
any address under it, and every list you are in is still there to read: see
[what Peck keeps on the phone](#what-peck-keeps-on-the-phone). [The
list](#the-list) draws from this kept copy, signal or none, and so does plain
`/peck/`: it opens the list you used last. Only a phone that holds no list yet
still says **Couldn't reach Hatch.** with no signal. The browser keeps Peck's files only where Hatch is served over
HTTPS, or from the machine you are at. The editor is never among the files it keeps - a touch screen never needs it,
and a screen with no note box never asks for it - so with no signal, [the plain box](#write-down-what-you-just-did)
is what you get, and nothing breaks.

With signal, Peck asks Hatch for the page first, so a new deploy shows at once.
A new version of Peck never replaces the one you are using. Peck looks for one
when it is opened, when it comes back to the front, and when signal returns. A
new version downloads quietly and waits. It takes over at a quiet moment: when
Peck is opened, before the first screen is drawn, or when Peck goes to the
background and nothing is in use. Text you have typed and not saved, and an
open sheet, count as in use. The page then loads again at the same address, and
the database on your phone is not touched. Closing Peck and opening it again
always brings the new version.

Turning Peck off, or a person no longer being a User, removes the kept files
the next time Peck is opened with signal. A Peck that is off is then not found,
and somebody who is no longer a User is sent to sign in. Having no signal, being
signed out, or an error from something between you and Hatch removes nothing.

### The strip under the masthead

Every screen of Peck has a strip under its masthead. It says whether there is
signal, what is waiting, and what needs you. It shows one state at a time, in
this order, and no strip at all when there is nothing to say:

1. **No signal.** The browser says it is offline, Peck's last look at Hatch
   found none, or Peck is waiting to try again. It reads "No signal. Everything
   still works." and, when changes are saved on the phone, how many on the
   right: "6 saved". With none waiting there is no count.
2. **Signed out.** Hatch's sign-in ran out, and there is signal. It reads
   "Signal is back. Sign in to send." with "6 waiting" on the right. With
   nothing waiting it reads "Signal is back. Sign in to catch up." and has no
   count. It shows on the same dark strip as no signal. See [When your sign-in
   runs out](#when-your-sign-in-runs-out).
3. **Sending.** Peck is sending what you did offline. It reads "Back online.
   Sending." with "4 of 6" on the right, and a rule under it filled as far as
   it has sent. It shows only after
   Peck has been sending for one second without a break, so a look that finds
   nothing to send never flashes it. While Peck is sending, signal is taken as
   back, so an old failure does not hold the strip on no signal.
4. **Needs you.** Hatch held back or refused a change, and it waits for you. It
   reads "One needs you." or "2 need you.", and after a send in this window,
   "Sent 5 of 6. One needs you." with "5 of 6" on the right. After a reload
   there is no send to count, so it says only who needs you, with no count.

With no signal, no signal shows, even if the sign-in has run out too. Only the
window that is sending shows "Back online. Sending." Another window of Peck shows
the count of changes waiting. Hatch failing and the phone's own storage failing
show no strip here.

A tap anywhere on the strip opens a sheet that says more. Escape, the **Close**
button and a tap outside close it, and an open sheet counts as in use, so a new
version of Peck waits.

- **Waits for signal** says what waits until you land: filing tickets ("Hatch
  it" is saved, and the ticket is filed when you land), your agent (it starts
  when you run it, so asking it waits for signal), and news from others. Peck cannot know
  what others changed or which tickets moved while you are offline, so it says
  they show when you land, and when your copy is from, as a time like `09:14`.
  Everything else works with no signal, and each change keeps the time it was
  made.
- **Sending what you did offline** lists the changes still waiting, in the order
  you made them, each with its time and the todo it is about. Under the list it
  says Peck then catches up on what others changed, how many are sent ("4 of 6
  sent"), and each ticket filed as it is written ("Filed HA-3200").
- **Sign in to send 6 changes** is the sheet of the signed-out state. See below.
- **Needs you** asks one question at a time, with "N left" over it while more
  wait. A question is either a clash or a refusal. The strip and a todo's
  "needs you" mark both open it; the mark opens it only where a screen gives it
  a way to.

  A **clash** is a field you and somebody else both changed while you were
  offline. The sheet names it ("You and Theo both renamed", or "someone" where
  Hatch did not say who) and shows both values on cards: yours, with when you
  made it, and theirs, with who and when. A change that clashed on several
  fields is asked once for each. A value with nothing in it reads "empty", a due
  date reads like `5 Dec 2026`, the client's report reads "Included" or "Left
  out", and a long value scrolls inside its card.

  Tap the card to keep. The sheet then says "Kept yours." or "Kept theirs." with
  **Undo**, and for five seconds nothing has been queued: Undo, or closing the
  sheet, takes the choice back and the question is asked again. Closing Peck
  inside the five seconds does the same. After them the choice is queued like any
  change, as a `pick` that names only the held change, the field and the side,
  and is sent when there is signal. Hatch writes your value if you kept yours
  and the field still holds what it clashed with, and leaves the field alone if
  you kept theirs. Either way it adds a comment on the todo with the value that
  was not kept, whose it was and when it was made, so nothing is lost. Keeping
  theirs also drops any change of yours still waiting for that field, since you
  have given that value up. If the field has changed again by the time the pick
  arrives, the pick itself clashes, and the sheet asks again with the new
  value.

  When you change one field of a todo more than once offline and each clashes,
  the older clash is folded into the newest: you are asked once for that field,
  about your latest.

  A **refusal** shows the change, when you made it, and the sentence Hatch gave
  for refusing it. **Resend** puts the change back in the queue as it was made,
  **Discard** lets it go, and **Copy** puts the text it carried (a title, notes,
  a specification or a comment) on the clipboard so that nothing you typed is
  lost. A change with no text, such as marking a todo done, has no Copy.

Times are 24-hour `HH:mm`, in the zone the phone is in. A screen reader hears
the state in a sentence, with no counts, when it changes.

### Where one todo stands

Peck also has a small mark for a single todo, and two chips for its ticket. The
ticket chip is on [the list](#the-list) and on [a todo's
page](#a-todos-page); the mark has no screen yet. A mark that says needs you
becomes a button, to open the sheet above, wherever a screen gives it a way to
open.

The mark says one thing at a time, the first of these that applies:

1. **needs you.** Hatch held back or refused a change to the todo.
2. **sending.** Peck is sending a change to it now.
3. **on this phone.** A change to it waits to be sent.
4. **sent.** Shown for four seconds after Peck sends the change, then nothing.
   A mark that first appears after the change has gone shows nothing.

As with the strip, only the window that is sending says sending or sent.

Beside it is what was done last and when, such as "Done 14:02", "Added 14:10"
or "Renamed 14:20". The other words are Edited, Dropped, Reopened, Moved,
Commented and Filed.

A todo with a ticket asked for and not yet filed has a chip that reads "Ticket
files when you land". A todo tied to a ticket has a chip with the ticket's key
and column, and `+N` for the tickets after the first. While there is no signal
it adds when Hatch last answered for the list, as in "as of 09:14".

## What Peck keeps on the phone

The first time Peck opens signed in, it keeps every list you are in, not only
the one on screen, in one database of its own on that browser. For each list it
holds everything Hatch has for it: the members, your [today
line](lists-and-todos#the-today-line), every open todo, every todo closed in the
last four weeks, and each todo's fields, tickets, the time counted on it, in
all and for each person, comments and events,
with the names of the people who ask. It also keeps your role in the list, and the [meeting](#meeting-mode) running, if one is. This
is [the whole-list read](api-reference#a-whole-list), one call for each list.

Peck looks again:

- when it opens;
- when it comes back to the front;
- when the browser says signal has returned;
- once a minute while it is open and in front.

Each look sends the mark Peck holds for each list, so a list that has not
changed costs a short answer. Each list records when Hatch last answered for
it, on the phone's clock, so a screen can say "as of 09:14".

Each look also reads the work session running now, if you are [clocked in](#clock-in-and-out), as its id
and when it started, or that you are not. The phone keeps that to count the bar from, and a look that cannot read it
leaves the last copy. The card shown after a clock-out is held in memory only, and a reload drops it. The one other
thing kept of the session is the note you have typed and not saved: see [the note
form](#write-down-what-you-just-did). The notes themselves are not kept on the phone.

Each look also reads who you are, and whether you keep a clock. The phone keeps
that one setting, **Keep time on my todos**, and takes Hatch's answer on each
look, unless a change of it is still waiting to be sent, when the phone's own
stands. A look that cannot read it leaves the last value, and a phone that has
never read it keeps the clock on.

A list you were added to arrives on the next look. A list you left, or that
was deleted, goes on the next look. Only Hatch's own answer takes a list off the
phone: a look that fails never does.

A look that fails changes nothing. It is all or none: Peck writes only once
every list has answered, so a look cut off half-way leaves the last copy
whole. One list that keeps failing holds the others back too. It says why it
failed, for the strip that will tell you:

- **No signal.** The call did not reach Hatch, or something else answered, such
  as the sign-in page of a plane's Wi-Fi. Only an answer from Hatch itself
  counts.
- **Signed out.** Hatch answered and does not know who you are, or you are
  waiting for approval. Peck does not jump to sign in while it is reading.
- **Hatch is failing.** Hatch answered with an error, or with something Peck
  could not read.
- **Storage.** The browser would not let Peck read or write its own database.

The database records whose it is, as `GET /api/me` names
them, and has a version number: a later shape of it is reached by a step that
keeps what is there. Peck asks the browser once to keep its storage, and
remembers the answer. The browser may say no.

A browser may clear a site's storage on its own, when the phone is short of
room, and with it any changes not yet sent. It is less likely to for an
installed site. Installing Peck is what makes a browser keep its storage:
[install it](#install-it).

Safari clears the storage of a site that is not on the home screen after seven
days of using Safari without opening that site. A Peck on the home screen is not
counted that way. Source: WebKit, ["Full Third-Party Cookie Blocking and
More"](https://webkit.org/blog/10218/full-third-party-cookie-blocking-and-more/),
March 2020, checked 2026-12-05.

Beside the database, the phone keeps small choices in the browser's own
storage: whether each fold is open, [the look](#focus-on-one-todo) Focus
wears, under `peck.focus.look`, and, for each list, the project and type a
ticket was last filed into, under `peck.hatchit.` and the list's key (the type
starts on `work`, and a project Hatch no longer offers reads as none chosen).
None is a todo, so signing out leaves them.

The database also holds the board projects you may file a ticket into, each as
its key and name and nothing else. Every refresh reads them again; a read that
fails leaves the last list and does not fail the refresh. Signing out clears
them with the rest of the copy.

The copy is not encrypted. Anyone holding the phone while it is unlocked can
read it, until somebody signs out of Peck on it.

## What Peck keeps of your changes

A change is saved on the phone the moment it is made, with or without signal,
and is still there after Peck is closed, the phone restarts or a new version of
Peck arrives. Sending the queue is covered below.

The changes are the ones [Hatch takes as a
queue](api-reference#a-queue-of-changes): a new todo; a new title, notes,
specification, due date, asker or source; whether it needs a ticket, and
whether it is left out of the client's report; done, dropped and open again; a
comment; a place in the rank; a move of your today line; filing a ticket
from a todo; making a todo wait on a ticket, and stopping; giving a todo to somebody, or to nobody; and handing a todo to
somebody with a note. Peck keeps them in the same database as the lists, in the order
you made them. Each has an id and a time made on the phone, and says what each
field it changes held when you last saw it.

What Peck shows is Hatch's last answer with your waiting changes laid over it,
so a change shows at once. A later look replaces Hatch's answer only: your
waiting changes are laid over the new one, and nothing you did goes back. A
change to a todo that Hatch no longer sends is kept, and shows nothing.

- A todo made on the phone has no key until it is sent. It can be listed,
  opened and changed like any other.
- A ticket filed from a todo is not filed until the change is sent.
- A wait, or a stop, shows at once and is sent with the rest. If Hatch refuses
  it, the copy stands as Hatch left it and the refused-change sheet says why.
- A todo is given to somebody, or to nobody, by a change of its own. It
  does not say what it replaced, so it never clashes: the last one made stands.
- A hand-off says who had the todo when you made it, so it can clash, unlike a
  plain give. If somebody else changed who has it first, Peck sets the hand-off
  aside and asks you, and writes nothing of it until you pick. A hand-off
  waits five seconds for Undo before it is queued.
- The kept lists hold no notes and no specification. A change to either is kept
  but not shown, and says nothing of what the field held, so Hatch will not
  see that somebody else changed it first.

Two Peck windows on one phone see each other's changes without a reload.

The queue goes up to Hatch while Peck is open, in the order you made it, a
batch at a time. A change is never written twice: sending the same one again,
because an answer was lost or Peck closed mid-send, is safe. Hatch answers each
one written, held back in part, or refused; a held or refused change is set
aside, with what Hatch said, and stays laid over your copy until you choose
what to do with it. Only one of your windows sends at a time; a browser with
no way to say which window that is sends from every one, which is just as
safe, since a change is never written twice either way.

## Signing out

Signing out of the board clears Peck's database from this phone: the lists it
kept, the queue of changes it was holding, any of them Hatch had set aside,
who the phone belonged to, which list you had open last, the work session it held and any note typed and not saved. Hatch is not told the session ended: it keeps running there. Nothing of you is left behind for the next person to
pick the phone up.

When Peck holds changes that have not been sent to Hatch, the board asks first
and says how many. **Stay signed in** is the default: it has the focus, and
Escape means the same. **Sign out and lose them** signs out and clears the phone
anyway. Changes Hatch set aside count as unsent, because they are lost too.

The clear also runs when the board cannot reach Hatch, so an offline phone is
emptied as well.

### From Peck

Your initial at the right of the masthead is a button. It opens a sheet that
says who is signed in, how many lists are on this phone, and when they were last
refreshed, as a time like `09:14`, or **Not yet** before a first refresh.
Escape, the **Close** button and a tap outside close it, and the focus goes back
to your initial.

Signing out here is the same choice as on the board. With nothing waiting, the
sheet offers **Sign out**, which signs out at once and goes to sign-in. With
changes that have not been sent, it says how many, such as "3 changes have not
been sent.", and what it offers depends on signal:

- **With signal:** **Send them first**, which has the focus, and **Sign out and
  lose them**. **Send them first** shows how far the send has got and signs out
  once nothing is left. If Hatch sets a change aside, or some still cannot be
  sent, the sheet says so and asks again as it does with no signal. Closing the
  sheet while it sends keeps you signed in.
- **With no signal:** **Stay signed in**, which has the focus, and **Sign out
  and lose them**. Peck takes it that there is no signal when the browser is
  offline, its last look at Hatch found none, or it is waiting to try a send
  again.

**Sign out and lose them** never has the focus.

Peck clears itself the same way as the board does, with no signal needed either:
it empties at once, and tells Hatch once it can reach it, trying again each
time Peck opens, comes to the front, or signal returns, until it answers. From
then on,
every window of Peck on that phone - this one, and any other open at the time
- shows one plain page in place of everything else: **Signed out**, with
nothing on it but a link to sign in. Peck reaches Hatch again on its own
only once Hatch has been told. Until then the phone stays on **Signed out**,
whoever Hatch says is signed in, and Peck keeps trying to tell it. Once Hatch
has been told, if somebody has signed in again on this browser since, Peck
starts over as theirs; otherwise it sends the browser to sign in.

A lost phone keeps its copy until somebody signs out on it. Revoking its
sign-in stops it reading and sending the next time it tries, but leaves the
copy on the phone.

Hatch cannot clear the copy from afar. A revoked sign-in and a lapsed one get
the same answer, so Peck cannot tell a lost phone from one that was only away.
Anyone who loses a phone should revoke its sign-in at once.

Peck's own worker and the files it has cached are left alone by all of this.
They hold nothing of the person who signed out, only the shell Peck draws
before it knows who is there.

## When your sign-in runs out

Your Hatch sign-in can run out while you are away: it lapses, or somebody
revokes it. Peck takes a 401 from Hatch on any call, and a 403 saying you are
waiting for approval, as the sign-in having run out. **Nothing is lost.** Peck
keeps the copy of your lists and every change in the queue, and keeps them for
as many launches as it takes. Only signing out on the phone, or choosing to
clear them as described below, removes them.

While you are signed out:

- Peck does not leave for sign-in on its own when the phone holds a copy of
  your lists. With no copy yet, there is nothing to keep, and it goes straight
  to sign in as before.
- The copy still shows, and a change you make still joins the queue. Nothing is
  sent and nothing refreshes. Peck asks Hatch once each time it would have
  looked, to learn when somebody signs in again, even in another window.
- The strip says "Signal is back. Sign in to send." and the number waiting.
- The sheet opens by itself once per launch, when the state begins, and after
  that only when you tap the strip. It is titled "Sign in to send 6 changes"
  and says your Hatch sign-in ran out while you were away, that nothing is
  lost, and that the changes stay on the phone until you sign in. **Sign in**
  goes to Hatch's sign-in page and brings you back to where you were, and the
  queue goes up. **Later** closes the sheet and leaves the strip.

Opening Peck with signal after your sign-in ran out sends the browser to sign
in, as it does for anybody who is no longer a User, and the files on the phone
are left as they were. The signed-out state shows when a call fails in a page
that is already open, or when Peck is opened with no signal and signal then
comes back. With the wall off Hatch never refuses, so this state never shows.

### Somebody else signs in

If the person who signs in is not the one the phone's lists belong to, Peck
shows and sends none of it. Peck compares the name Hatch gives with the one it
kept, when it opens and again each time signal returns or Peck comes to the
front. It then says whose lists the phone holds and how many of their changes
were never sent, and offers two choices. Your initial is not in the masthead
meanwhile, since [signing out from it](#from-peck) would clear those lists.

- **Clear them and carry on** removes those lists and changes from the phone for
  good, and loads Peck again as the person who signed in.
- **Sign out so Mary can sign in** (with the name of the first person) signs out
  of Hatch and touches nothing on the phone. Peck then goes to sign in. If Hatch
  cannot be told, the choices show again.

No change is ever sent under another person's name. Peck cannot tell two
people with the same name apart, so it compares the name and the kind of
sign-in, and no more.

## Turn it off and on

Peck is on until somebody turns it off.

An admin does that with the **Peck is on** switch on the board's
[Settings](/settings) page, and turns it back on the same way. Where
[the wall is off](the-wall-off-on-and-required), the person at the machine can.
Everybody else sees on that page whether Peck is on, and cannot change it. A key
or a signed-in person who is not an admin that tries through the API is refused,
and nothing is written.

While Peck is off:

- Every address under `/peck/` is not found: the page, a deep link, the
  manifest, an icon, a script. It is the answer a Hatch built without Peck
  gives.
- A browser that is not signed in is still sent to sign in first.
- The API's [list](api-reference#lists) and [todo](api-reference#todos) routes
  refuse, and say that an admin can turn Peck on in Settings. The issue routes
  the board also calls stay open, for a todo's key too.
- `GET /api/peck` still answers any signed-in person or key with whether Peck is
  on. See [the API reference](api-reference#peck).

Turning Peck off deletes nothing. Turn it on and the page is back as it was.

The server that took the change shows it at once. Any other server of the same
Hatch shows it within 30 seconds.
