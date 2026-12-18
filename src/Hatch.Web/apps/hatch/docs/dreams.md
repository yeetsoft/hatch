---
title: Dreams
section: Concepts
order: 25
summary: A line worth keeping before it is work: where it is captured, how it is found, and what it means for one to be woven into an issue.
---

The **Dreams** screen, at `/dreams` and first in the Track group of the primary nav, keeps the
lines somebody wanted said before they are work. An [issue](issues) is work with a status; a dream
is what comes before one.

Under the title, the page says in three lines what it is for:

1. **Drop in** snippets of ideas that are not epics yet.
2. **Recycle** epics that are not ready.
3. **Weave** new work out of the cloud of the undefined.

## What a dream is

A dream is a line somebody wanted said - an idea, a complaint, a want - captured with no ceremony.
It may lean toward a project, or be left loose, leaning toward none.

A dream is not an issue. It carries no status, sits in no column and has no assignee, so the board
never dispatches it and the loop never picks it up. It is a place to put a thought down until it is
worth turning into a ticket, or never is.

What comes after a dream is up to you: weave it into an epic (see [Weaving an epic](#weaving-an-epic)),
or put an idea to a project as a [pitch](pitches), to be given a yes or a no.


## Writing one

Above the box sits the page's one **Project** picker, with a first tile, **No project**, for none.
What it holds is the project the dream leans toward: a dream posted with a project picked leans
toward it, and one posted with none picked leans toward none. A line beside the picker says what the
choice means. The picker is drawn whenever the board has a project.

The composer is an open box with no card around it, asking **What are you dreaming about?** in large
type. Under it runs a thin rule, faint while the box rests and full while it has focus. Type the dream
in the box, which reads markdown like any other description, and press **Post** just beneath it. On a
desktop the key hint beside Post says the shortcut: Ctrl+Enter (Cmd+Enter on a Mac) posts without
leaving the box. On a phone Post spans the width. Post stays dimmed while the box is empty.

The **source** is where it came from, and may be a web address. It is folded away behind the small
**Source** control on Post's row; press it and the field opens with the caret in it. A source with
text in it stays open, and is saved with the dream.

A posted dream appears at the top of the list at once when the list is open. The text falls into the rule as it fades while
the box empties, and the source folds again; with reduced motion on, nothing moves and the box just
empties. The picker keeps its choice, so a run of dreams for one project is a run of posts. If the
search or the filters would hide the new dream, they are cleared so it can be seen - all but the
picked project, which stays, and the list stays open. With the list folded (see
[Finding one](#finding-one)) there is no list to put it in: the box empties, the count on **Past
dreams** goes up by one, and a line under it says **Posted.** with a **Show it** button. Pressing
that opens the list with the new dream first. If the server refuses the dream, its reason shows under the box and what
you typed stays as you left it, ready to post again.

## From a Claude session

A session posts a dream through `hatch dream`, and the dream carries the session as its source, so
the list says where it came from. A claude.ai conversation has no command to call: paste it into
the box above as one dream, and note where it came from in the source. The command's flags are in
the [CLI reference](cli-reference).

## Editing and deleting one

Each dream in the list has an **Edit** button, which works as it does on an issue's description:
Edit and Preview switch between the box and the rendered words, and **Save** appears once the words
differ from what is stored. The new text shows in place, with no reload. If the server refuses the
change, its reason shows on that row and your draft stays as you typed it. Only the words are
editable; the lean and the source are set when the dream is posted.

**Delete** asks first. Cancelling the question, or a refusal from the server, leaves the list as it
was, and a refusal shows its reason on that row. Deleting a dream also removes it from the "Drew on"
of any issue it was woven into, and the question names those issues. Each row keeps its own draft
and its own reason, so editing or deleting one never touches another.

An edit does not run the search again: a dream whose new words no longer match the search stays in
the list until the next time it loads.

## Finding one

The history is folded when you arrive: a bare `/dreams` draws neither the search row nor the list.
One control under **Weave an epic**, **Past dreams**, opens both, and pressing it again folds them.
It carries a magnifier glyph and a count in the mono face, which is the picked project's total - the
same dreams the list would hold with that project and no search - so it holds while you search. The
list fades in when it opens; with reduced motion on it just appears.

Open lives in the address, as `open=true`, so Back undoes an open or a close, a reload keeps it and a
pasted link reproduces it. The list is also open whenever the address carries `q`, `loose`, `issue`
or `remandedFrom`, so the links the issue page and the board's remand notice make
(`/dreams?issue=KEY`, `/dreams?remandedFrom=KEY`) arrive open and filtered. Folding the list removes
`open` and clears those four, and leaves `projectId` alone.

The search box matches any word, not every word: a query of two words finds a dream that has either.
That is unlike the Search page, which wants all of them. The results are narrowed by the project
picked above the box, and by a loose-only toggle that keeps only the dreams no issue has drawn on.
The box keeps what you type, spaces included; the address and the search carry it with the spaces
at either end removed.

With a project picked, the list holds that project's dreams and the dreams that lean toward no
project, and none of another project's. With none picked it covers every project. The pick is
written to the address as `projectId`, so a reload keeps it and Back undoes it.

In a tab [scoped](the-board-and-its-columns#scoping-a-tab-to-projects) to some projects, the list
shows those projects' dreams and, always, the dreams that lean toward no project. The picker lists
only those projects, after **No project**. A `projectId` in the address that the scope does not hold
is dropped, and the list reads as if no project were picked.

The URL carries the search, so a link to a query is a real link: paste it to somebody and they see
the same dreams.

## Woven into an issue

An issue can be recorded as having drawn on one or more dreams. That is what **woven into** means,
and it is a record, not a move: the dream stays where it was, and the issue keeps the list. A dream
woven into an issue shows a chip linking to that issue; a dream with no issue woven into it is a
loose one. The call that writes the record is `PUT /issues/{key}/dreams`, described in the
[API reference](api-reference).

## Remanded from an issue

Shelving an issue and its open tree ([the board and its columns](the-board-and-its-columns#column-flags)) writes a
dream of its own: the issue's title and description (its Specification, where the description is empty, so the dream is never a bare title), so the thought is not lost once the tickets are
parked. A dream remanded from an issue shows a chip reading "remanded from" the root issue, linking
to it, with "and N more" after it when the remand carried descendants along. That chip is a record,
the same as a woven-into chip: the issues it names stay exactly where the remand left them, in their
deferred column, whether or not they are ever picked back up. Deleting a remanded dream moves none of
them - the question asks first and says so, naming the root the way the chip does.

The issue page carries the other half of the record. An issue a dream was remanded from shows a
**Remanded to a dream** section with the dream's first line, linking to the Dreams page filtered to
it, and when and by whom it was remanded. The section stays once the issue is moved back onto a lane
- it says "It is back on the board" in place of "It is still in a deferred column" - and only
disappears if no dream was ever remanded from that issue.

`remandedFrom=KEY` on the Dreams page's own URL is the filter behind that link - paste it to somebody
and they see the same list, the way every other filter on this page does (see
[above](#finding-one)); the page also offers a button to clear it.

## Weaving an epic

**Weave an epic** is a section of the page, always open, under the composer
box. Its heading is large and in the gradient ink, with a line under it saying
what a press does: it files an epic woven from the dreams and takes you to it.
It has no project control of its own: it uses the picker above the composer.

Below is a mode pill, in the top bar's gradient, wearing the current mode's
name. Pressing it opens a band of four steps - **Seed**, follow a thread you
name; **Most pressing**, the thread the dreams return to with the most
urgency; **Most common**, the thread the most dreams touch; and **Next
step**, the nearest step toward the vision, given what has already shipped -
each with its hint as text, not only as a `title`. Escape folds the band
with no change; picking a step folds it, swaps the pill and sends the step's
own mode. The current mode's hint sits under the pill too, always shown,
even on a phone. Choosing **Seed** shows a **Seed** box that spans the
section and is typed at the same size as the dream box, over the same rule,
which goes full while it has focus. It follows the search box above until
you touch it - the moment you have typed in it, even to clear it, it keeps
its own text and stops following search.

The epic is filed into the picked project, or into the one project when the
board runs only one, even with none picked. **Weave**, a pill in the top bar's
gradient, sits under the controls, and takes the full width on a phone. While
it cannot be pressed, a line beside it says why: there is no project to weave
into, no project is picked (with more than one project and none picked an epic
has no home), or the mode is **seed** and the seed is empty. Below the mode,
**Choose the dreams** is a switch. On, it hands the weave the dreams
currently listed, in the order they are shown, as the ones to start reading
from, and opens the search row and the list to show exactly what that is -
in mode **Seed** with a seed typed and no search of its own, turning it on
previews the seed by searching the list for it. Off, it folds the list and
the weave names none and the session finds its own. A hint under the switch
says which: off, "The weave reads every dream and finds its own."; on, "The
dreams below go in first, and search and filters change them." Closing the
list any other way - the magnifier, a Back navigation - turns the switch off
too. While it is on, a line above the rows counts how many dreams are on
screen, and it changes as the search, the filters or Show more change that
count.

Pressing **Weave** files an **epic** - in the breakdown column, briefed to be
woven from the dreams - and takes you straight to it. A refusal shows beside
the button and leaves every control as it was, ready to press again. While
the epic is being filed the heading's gradient moves, and it stops when a
refusal shows; under reduced motion it does not move at all.

The brief the session reads is the epic's [Specification](issues#description-and-specification), written by the board and naming no writer. In seed mode the seed you typed is filed as the epic's description exactly as typed, with no quote marks and no sentence of the board's, and you are named as its writer; the session leaves it alone. The other three modes leave the description empty.

What happens next happens off this page: the loop's epic-breakdown session
reads the dreams the brief points at, gives the epic a title of its own in
place of `Weave: <seed>`, unless the epic's title is locked, writes the epic's Specification to open with a summary and
quote the dreams after it, files its stories, and records which dreams it drew
on - which
is what puts a **woven into** chip on each of them, the same chip a dream
gets from any other issue drawing on it (see [above](#woven-into-an-issue)).
Nothing on the Dream Board itself is edited by that session.

A remanded dream brings its tree with it. The session reads the shelved work
through the issue routes, names that tree in the epic's Specification, and moves
nothing out of its deferred column.

It is a person's press, not a key's: weaving spends a breakdown session at
the largest model, which is a person's call to spend, so an agent calling the
route is refused. Pressing also does nothing if nobody has told the board
which column an epic is born in - a weave is refused outright where no
playbook row covers the `epic` type. See the
[API reference](api-reference) for the route and its refusals.

## Shaping an ambition

**Shape an ambition** is a section of the page under **Weave an epic**. Its
heading matches that section's, with a line under it saying what a press does:
it files a draft ambition and takes you to it. It has no project control of
its own: it uses the picker above the composer, and files into the project
that picker names - or the one project, when the board runs only one.

The same form is drawn on the Ambitions page, in the **New ambition** dialog,
from the same component. There it has no heading or dreams line of its own - the
dialog's title is the heading - sends no dreams, and brings its own **Project**
picker, with the project already picked where there is only one. This page's
section draws and works as described here, dreams included.

**The box.** A box takes the words, typed at the same size as the dream box
and the **Seed** box, over the same rule, which goes full while it has focus.

**The dreams.** The section reads the **Choose the dreams** switch in the weave
section above it and has none of its own. On, a press sends the dreams listed,
in the order shown. Off, it sends none. A line in the section says which: "The
dreams listed go in, in the order shown." or "No dreams go in."

**The picker.** **Add images or videos** takes several files at once, from the
file chooser or by dropping them on the section; a "Drop to attach" overlay
shows while a file is held over it. It needs a picked project, because each
file is uploaded to that project. An image over 2 MB is redrawn smaller before
it is sent, as a dropped image on a description is; a video is sent as it is.
Each file added is a row with its name, its size and **Take off**, which
removes it before the press. A file the server refuses - or one that is not an
image or a video - adds no row: the server's own sentence shows beside the
picker, naming the file, and the others still go up. Changing the project takes
the files off, with a line saying so, because a file belongs to the project it
was uploaded to and the route refuses one linked to another.

**The press.** **Shape**, a pill in the top bar's gradient, takes the full
width on a phone, where the file rows stack. While it cannot be pressed, a
line beside it says why: there is no project to shape into, no project is
picked, a file is still uploading, or nothing was given - no words, no dream
sent and no file. Pressing it files the draft and takes you to its page. A
refusal shows beside the pill and leaves every control as it was. While the
draft is being filed the heading's gradient moves, as the weave's does, and
under reduced motion it does not move at all.

**On the draft's page** the description is your words exactly as you typed them, with
each file's link added after them, so the files are in the list of attachments
under it. You are named as its writer, since every word is yours. The draft has no
Specification, so the shaping session is handed your words as its brief. A draft
filed from dreams alone, with no words and no files, has an empty description: the
dreams reach the session through the brief, not through the text. A video is a
download row there: no player is built for it.

What happens next happens off this page: the loop's shaping session is told
what the draft was given, reads the words, the dreams and the files, and shapes
the ambition from them. The files it is handed are those either of the draft's texts links, the description's first and then any the Specification adds, each once; a person attaching a file adds its link to the description, and a key's goes to the Specification. Nothing on the Dream Board itself is edited by that
session. It is a person's press, not a key's: shaping spends a session, which is
a person's call to spend, so an agent calling the route is refused.
The press also does nothing where no playbook row shapes an ambition: the
project's key and the Playbooks page are named in the refusal. See the
[API reference](api-reference) for the route and its refusals.
