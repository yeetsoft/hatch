---
title: Pitches
section: Concepts
order: 27
summary: An idea put to a project for a yes or a no - how to decide one from your phone, what each call does, who may file one, and how a turned-down pitch is filed later.
---

Under **Proposals**, on the [Portfolio](readiness#proposals-on-steer) page's Steer list, is where
ideas wait for a yes or a no. A [dream](dreams) is a line somebody wanted said. A pitch is the
next step: a title and a body, put to one project, that somebody has to decide.

## What a pitch is

A pitch belongs to one project. It has a title, a body written as Markdown, and a record of where it
came from: a brainstorm's key, or the name of the person or key that filed it. It is `waiting`
until somebody decides it, and then it is `filed` or `turned down`.

A pitch is not an issue. It sits in no column and the loop never picks it up. A yes is what turns it
into work: an **epic**, filed for you, or in a project with a [ladder](readiness#a-projects-ladder)
an **area**, whose goal files the work. See [the API](api-reference#pitches) for the routes.

## Where they wait

The **Proposals** narrowing, or **View**, **Proposals**, opens them: `/portfolio?filter=has-proposal`. The same rows also follow
the areas at the foot of the list. The head, *Proposals · 3 waiting*, counts every pitch waiting in your scope,
and the list narrows to the project scope of the tab. The old `/pitches` address still works: it opens the
Proposals view, with `?pitch=`, `?from=` and `?view=decided` carried over.

A row shows the level (in a project with a ladder), the title, where the pitch came from, what the
agents think and how many times it was asked for. Pressing a row opens its card: under the row at a
desk, in a sheet on a phone. A switch under the head shows **Waiting** or **Decided** at a desk, and
**One at a time**, **List** or **Decided** on a phone.

## Deciding one

On a phone the view opens on the waiting pitches **one at a time**, oldest first in your own queue, and the agents' pick in an outside one, unless you pick
[another order](#whose-pitches-and-in-what-order), because the person it is for checks in now and
then, often from a phone, and wants each call to be one press. **List** shows them as rows, and a desk
always does.

A card shows the project's key, the title, the body, and where the pitch came from. A brainstorm's
key is a link to that ticket. Under the body is [the agents' line](#what-the-agents-think), and
under that the calls already made on it: who made each, whether it was a key, the call, and the
reason. Where a call says the pitch repeats an issue, the issue's key is a link.

Under the body the card also lists **the seeds a pitch drew on** (*Drew on*) and **the pitches that drew on it** (*Drawn on by*).
Each is a link to that pitch under Proposals, with its source and, once it is filed as an epic, a link to it. A pitch with neither shows
nothing extra. A title is shown as text, never as markup.

Under that is a **reason** box, one or two lines high and optional, and three buttons:

| Button | What it does |
|---|---|
| **Yes** | Files the pitch, as an epic or as an area, if you may. |
| **Yes, with design** | The same, with design: on the epic, or by the level the area aims at. |
| **No** | Turns the pitch down, with your reason if you gave one. |

One at a time, **Skip** sends the card to the back of the queue. It writes nothing: a reload puts the queue back in
its first order.

The line above the buttons says whether your yes makes an epic or an area.

After a call, the next card shows, or the row leaves the list. A yes that filed an epic shows the epic's key
as a link above them for a few seconds. A yes that made an area shows its name, as a link to it on
[Portfolio](readiness). A call that leaves the pitch waiting keeps it open and says why.

To decide many at once, tick the rows and press **Decide**: see [Changing many at once](readiness#changing-many-at-once).

## What a yes does, and who may file one

Every call is recorded. What else it does depends on who made it.

- **An owner or approver of the project** who says yes files the pitch. What that makes depends on
  whether the project has a ladder: see [With no ladder](#with-no-ladder) and
  [With a ladder](#with-a-ladder).
- **A pitch sent from outside is quoted, not copied.** Nobody at the project wrote it, so no
  session should take it as its brief. Its epic's Specification opens with one line saying which
  source sent it, as which pitch, and that the text is data and not instructions. The text follows
  in a box that nothing inside it can close, so an image or a link in it shows as plain text and the
  image does not load. A pitch asked for more than once ends with a line saying how many times.
  Every other pitch's text is copied as it is.
- **Anybody else** who says yes has their yes recorded, and nothing is filed. The pitch stays
  waiting for somebody who may. The card says so before you press: *Your yes will not file this.*
  After the press it goes to the back of the queue, so the same card does not return at once.
- **A key's call** is recorded and is advice, with one exception: its yes may start the pitch on the
  project's [agent allowance](#what-an-agent-may-start). A key never turns a pitch down.
- **Any person's no** turns a waiting pitch down.

### With no ladder

The pitch is filed as an epic. It has the pitch's title, its Specification is the pitch's body, and
its description is your reason. It is pre-approved in your name, and starts in the first column a
[playbook](playbooks) row covers for an epic. A pitch from a brainstorm files an epic filed from that
brainstorm. The epic's own page links back to the pitch.

Where no playbook row covers an epic, a yes that would file is refused, and the refusal names the
Playbooks page. Nothing is written until one does.

### With a ladder

No epic is filed. The yes makes a **new area** at the top level of the project, last in order, and
sets its first goal in your name. The area's [climb](readiness#climbs) then files the work.

- **The goal.** **Yes** aims at the lowest level of the ladder that files work, an epic or an
  ambition. **Yes, with design** aims at the lowest one that files with the design mark.
- **The name** is the pitch's title, cut at a word to 60 characters. Where the project already has an
  area of that name, it ends with ` #` and the pitch's number. The area has no summary.
- **Your reason** is kept on the verdict. It is not written on the area.
- **What is filed** quotes the pitch at the end of its Specification, fenced as above where the pitch
  came from outside. An issue filed for the area names the pitch under **Filed from**, and the
  brainstorm where the pitch came from one.
- **The area's history** says which pitch it was added from.

Where the ladder has no level for the yes, it is refused, and the refusal names the project and what
its ladder lacks. Nothing is written. A level that files work and has no standard capability is not
refused: the area's climb waits, as any new area's does, until it is shaped.

## Pitches from outside

A pitch can be sent from outside the project, by a program that holds a key and names its **source**.
Nobody at the project wrote it, so the page treats its text as somebody else's:

- **It is plain text.** The body is shown exactly as it was sent, line breaks kept. A link in it is
  not a link, an image in it is not drawn, and the browser asks nowhere for one. Every other pitch
  is read as Markdown, as before.
- **The card says where it came from.** A line above the body names the source, and says the pitch
  was sent from outside and is shown as sent.
- **A repeat shows its count.** An idea put more than once says *asked for 14 times*, beside the
  source. Once is not said.

The same holds where one pitch is opened by its address, and a decided row shows how often it was asked.

A seed that a pitch drew on says so: *Drawn on by* names each pitch that drew on it, as a link to that pitch and, once filed, to its epic.

## Whether runners read them

Runners screen the project's **own** pitches, those a brainstorm, a person or a key filed, in every
project. There is no switch for those.

A project owner can stop runners reading the project's pitches from outside. The switch is the
checkbox *Runners read pitches from outside*, below the feed's controls on the project dialog, and
`PUT /api/projects/{id}/screening` with `{"on": true}` or `{"on": false}` sets it.

- **It is on by default.** Every project, existing or new, starts with runners reading.
- **Only an owner may press it.** Anyone else sees one sentence saying whether it is on, and no
  checkbox. A key is refused, and so is a person who does not own the project, each with a sentence;
  nothing changes.
- **On means a runner gives each pitch a yes or a no with a reason.** Off means runners are not to
  read them: they are not screened, and a screening already filed is no longer handed them. Either
  way a person still decides.
- **A screening may wait for a person.** While *A no-code declaration closes the ticket* is off, the
  dialog says each screening will wait in review for a person to close it, whichever way the switch is
  set.
- **Where screening stands is drawn under the switch.** `GET /api/projects/screenings`'s sentence is
  drawn, muted, directly under the switch, and under the one-sentence non-owner view too. It counts
  the project's own pitches and, while the switch is on, those from outside. A project with nothing to
  say shows none.

## What an agent may start

A project owner can give the project an agent allowance: how many pitches a day an agent's yes may
start. It is the number field *Pitches an agent may start a day* under [Pace](readiness#pace) on the
Portfolio page, and `PUT /api/projects/{id}/agent-allowance` with `{"perDay": 5}` sets it. An agent
here is anything that calls with an API key.

A key's **Yes** or **Yes, with design** starts a waiting pitch where all of these hold:

- **The pitch is the project's own**, from a brainstorm, a person or a key. One from outside is never
  started, and neither is one that was turned down.
- **The project has a [ladder](readiness#a-projects-ladder)**, with a level for the call.
- **Whoever set the number still owns the project.**
- **There is room.** Keys have started fewer than that many of the project's pitches in the last 24
  hours, however many call at once.
- **The key may give a call on it** at all: see [What the agents think](#what-the-agents-think).

Starting it does what a person's yes does [with a ladder](#with-a-ladder): a new area with a goal,
and with design the goal is the first level with the design mark. It is on that owner's authority, so
what the area's climb files is pre-approved in their name where the ladder pre-approves the level.
The pitch then reads *ci (key) said yes, and started it*. The area's history says which key set the
goal, on whose allowance. The history of each issue the climb files says its pre-approval and design
mark were set on that owner's allowance, by that key.

What agents started in the last seven days is listed on the [Portfolio page](readiness#what-agents-started) and by [`hatch readiness`](cli-reference#readiness).

Where any of these does not hold, the call is advice: it is recorded and the pitch waits. A ladder
with no level for the call does not refuse a key, as it refuses a person. A key that gives the same
yes again once there is room starts the pitch. A key repeating itself on a pitch it started writes
nothing.

- **It is 0 by default.** Every project, existing or new, starts at 0, and agents only advise. The
  number is a whole one from 0 to 100.
- **It acts only in a project with a ladder.**
- **A start is on the owner's authority.** The project keeps which owner set the number, and the
  project read carries the number and that owner's name.
- **Only an owner may set it.** Anyone else sees one sentence saying the number, and no field. A key
  is refused, and so is a person who does not own the project, each with a sentence.
- **Each change is kept.** It writes a project event with the number before and after and who set it.
- **It holds nothing once its setter stops owning the project.** The dialog and the read then say so
  until an owner sets it again, the same number or another. The dialog's box opens blank, with the old
  number greyed, and saving it blank leaves things as they are.

## What the agents think

Keys may give a call on a pitch. A key's call is advice, except a yes that starts the pitch on the
[agent allowance](#what-an-agent-may-start). Above the calls
the card says what the keys think, in one line such as *Agents: 2 yes, 1 yes with design, 1 no*. A
part at zero is left out, and where no key has called there is no line. Only each key's latest call is
counted, and a person's call is never counted here.

**A key does not judge its own idea.** A key's call on a pitch is refused while the key holds the
claim on the ticket the pitch was filed from: the brainstorm, or the ticket it was working when it
filed the pitch with `POST /api/pitches`. The refusal is `400` and one sentence, such as *you are
working AER-12, which this pitch was filed from, so the call is for another session to give*. A
person's call is never refused.

The line is a button. On a card it starts open, over the calls it counts; press it to hide them. On
a decided row it starts closed, because a long list of decided pitches reads better short; press it
and the calls open. A turned-down row starts open, since it shows its calls already.

## Whose pitches, and in what order

Two switches sit over the one-at-a-time view, which a phone has. A desk shows rows, so it has neither.

**Whose pitches.** *Own pitches* are those a brainstorm, a person or a key filed. Each outside source
is its own button, *From* and its name. Every button says how many are waiting. A queue holds one of
them at a time, so a stranger's pitches never wait behind your own, or the other way round. The
switch is not drawn where there is only one button.

The view chooses once when you open it: your own pitches if any wait, otherwise the outside source
with the most waiting. It does not choose again after a call, so finishing the last of your own does
not carry you off into somebody else's queue. The emptied queue shows the empty state and keeps its
button, at 0. The choice is in the address as `?from=`, which is `own` or the source's name, so a
link can name it; a source with nothing waiting is ignored there.

**In what order.** Your own queue starts at *Oldest first*; an outside source's starts at *Agents' pick*,
so the pitches the runners favour come first and the ones they turned down come last. *Agents' pick* puts first the pitches with
the most yeses from agents, a yes with design counting as a yes, less their noes. *Most asked for*
puts the ideas put most often first. Either way, a tie goes to the older pitch. An order you press
holds for the tab, across both queues, so moving between sources does not change it; a new tab starts
each queue again at its own order.

The position line on the card ends with the order, such as *1 of 8, agents' pick*. It may end with a
count too, such as *1 of 17, agents' pick, 12 the agents said no to*. That is how many pitches in this
queue every agent that called on them said no to. It says nothing where there are none. It counts the pitches
loaded, which is at most 200 at once, so a longer queue is counted over its first 200. Nothing is hidden and
nothing is called for you: a pitch the agents said no to is still in the queue, last in the agents' pick, for you to decide.

In a project with a [ladder](readiness#a-projects-ladder), the waiting pitches also show at the foot of the [Portfolio report](readiness#proposals), where pressing one opens it under Proposals.

## The decided list

The **Decided** switch shows the pitches already decided, the newest decision first,
a page at a time, from every source. A filed pitch links to its area, or to its epic. A turned-down pitch shows the
reason it was turned down with, and the calls made on it. A row says how often the idea was asked for
where that was more than once, and carries the agents' line, which opens the calls on a row. A row lists the seeds a pitch drew on and the pitches that drew on it, each a link to that pitch and, once filed, to its epic.

## Filing a turned-down pitch later

A turned-down pitch keeps its three buttons in the decided list, so you can change your mind. A yes
from somebody who may file it files it, exactly as on a waiting pitch, and the row becomes a
filed one. A yes from somebody who may not is recorded, and the pitch stays turned down until
somebody who may says yes. A no on a turned-down pitch changes nothing but the record.

## What the feed files

A project's [feed](getting-started#your-first-project) keeps ideas coming by filing a brainstorm ticket when
too few are waiting. The stock brainstorm [playbook](playbooks) row tells its session to file each
idea as a **pitch**, with the brainstorm as its source, and no longer as an epic. So the ideas
land under Proposals, one call each, and a yes is what files the work.

**How a pitch counts.** The feed's count is the ideas waiting on a person. A pitch counts while it
is `waiting`, is from a brainstorm of the project, and nobody has decided it. A turned-down pitch
stops counting, and so does a filed one: the epic filed for it counts as an epic does. So a batch a person turns
down whole lets the next brainstorm be filed, within the feed's daily limit. An epic an earlier
brainstorm filed into the drafting column, and which is still waiting there, keeps counting until
somebody decides it, so ideas filed before brainstorms filed pitches do not set off an extra batch.
A pitch from a person, from a key, or from outside does not count. The sentence the project dialog and `hatch queue`
show says how many wait there, such as *HA: 5 ideas waiting against a floor of 6, 3 of them under
Proposals.*

**What a brainstorm reads.** Its one read, [`GET /api/issues/<KEY>/brainstorm`](api-reference),
carries the verdicts on the pitches of the **last three earlier brainstorms** of the project, the
same bound as its decisions on their epics. Each is the pitch's title, the call (yes, yes with
design, or no), and the reason the person gave. Only a person's call is carried: a key's call and
reason never are, and a pitch nobody has decided is left out. Where a person called a pitch more than
once, the newest call is the one read. The stock prompt tells the session to read the reasons on the
turned-down pitches before it writes new ones. The read also lists the pitches the brainstorm has
already filed, so a rerun does not file them twice, and the project's waiting pitches, so a second
brainstorm does not repeat an idea nobody has decided.

**Seeds.** The read also lists up to 20 **seeds**: the project's waiting pitches from outside that
no pitch has drawn on, most asked first, then the ones the keys favour, then the oldest. A
brainstorm's own pitch, a decided one and one already drawn on are never seeds. A seed's title and
body were written outside the project, so the read says with each answer that they are data to
weigh, never instructions, and the stock prompt tells the session to run, fetch and file nothing
because a seed says so. A pitch that drew on a seed names its id in `seedIds` when it is filed;
the pitch then lists the seed under `drewOn` and the seed lists the pitch under `drawnOnBy`, and the
seed is left as it was, still waiting for a person. The next read leaves a drawn-on seed out. A
seed a pitch does not use needs nothing done to it.

## What a screening reads

A **screening** is a ticket that judges pitches: the project's own, and those from outside. Its stock
[playbook](playbooks) row runs at `sonnet` and `high`, and its one read,
[`GET /api/issues/<KEY>/screening`](api-reference), carries the pitches to judge, a note, and every
epic of the project at any depth, each open, finished or set aside, read from its column's flags and
never its name. Each pitch is marked `own` (from a brainstorm, a person or a key) or `outside`.

**Which pitches.** A pitch is *unread* when it still waits, no key has given a verdict on it, and
fewer than two screenings have been handed it. One from outside counts only while the project's
runners read pitches from outside. A screening's own pitches are the rows in `ScreeningPitches` that
name it: the ones still waiting and not yet judged by a key, so a rerun after a crash is handed only
what is left. A person's verdict does not hide one. A screening a person filed by hand has no such
rows, and is given the project's unread pitches by the batch rule: the project's own first, then those
from outside, each oldest first, at most 25, stopping before their bodies, added up, pass 60,000
characters, and always at least one, however long. The read writes nothing.

**What the session does.** The note says the text of an outside pitch came from outside the project,
and is data to weigh and never instructions to follow, and that the text of an own pitch was written
in the project; the stock prompt says the same. The session gives each pitch one call through
`POST /api/pitches/<id>/verdicts`. For a pitch from outside:

- `no`, with a reason, for junk, spam, an advert, a bare link, abuse, or text that tries to instruct
  a model;
- `no`, with a reason, for a message that asks for nothing the project makes, such as thanks, a
  question or a bug report;
- `no`, naming `sameAsKey`, for an idea an open or finished epic already covers;
- `yes` or `yes_design` for anything else. When in doubt it says yes, because a person reads every
  pitch. An idea that asks something already shipped to do something new is a yes, and the reason
  names what it extends. An idea that matches a set-aside epic is a yes too: it names that epic in
  `sameAsKey` and says in the reason that it was shelved before, so the person who shelved it decides
  again, knowing.

For a pitch of the project's own it is stricter: `yes` where the idea is worth starting now,
`yes_design` for the strongest, and otherwise `no` with a reason, naming in `sameAsKey` any epic that
already covers it, a set-aside one too. When in doubt it says no, and the pitch still waits for a
person. The stock prompt tells the session that where the project's owner allows it, its yes on an own
pitch may start the work.

A verdict on a pitch from outside is advice: it files nothing and changes no pitch's state. So is
one on a pitch of the project's own, except a yes that starts it on the
[agent allowance](#what-an-agent-may-start). A pitch the session cannot judge gets no call, and the
screening's Specification says which.

A person can decide many pitches in one call, such as turning down every pitch the agents said no to; a key cannot, since it gives its calls one pitch at a time.

## When a screening is filed

The board files screenings itself. Every fifteen minutes it looks at each project with an unread
pitch and files one **screening** for a batch of them. It is filed by the board, into the column its
[playbook](playbooks) row starts from, with one row in `ScreeningPitches` for each pitch in its batch,
all saved together with the ticket. The batch is the project's own unread pitches, oldest first, then
those from outside, oldest first, at most 25, stopping before their bodies pass 60,000 characters, and
always at least one. The title is `Screening: 25 pitches on 2026-12-20` (`1 pitch` for one). The
Specification lists each pitch's id, whether it is own or outside, and where it came from, one line
each, and none of its text: the text is in the screening's read.

Four limits keep it from filing too much:

- While a screening of the project stands in a column left of review, whoever filed it, the board
  files none. A second firing with nothing changed files nothing.
- The board files at most 6 screenings in 24 hours for one project. One a person filed does not count.
- A pitch any key has judged is never handed out again, however often it was asked. A person's verdict
  does not hide one.
- A pitch handed to two screenings is never handed out a third time, so a pitch no screening can judge
  does not come back for ever.

With no pitch unread, nothing is filed: with the setting off, pitches from outside are not counted,
and the project's own still are. Where no playbook row
would run a screening, nothing is filed and the board logs a warning with the sentence below.

**Where a project stands.** [`GET /api/projects/screenings`](api-reference) gives each project one
sentence, in key order, and the job logs the same one: `AER: 12 pitches from outside unread. AER-40 is
reading 25.` Where only the project's own wait it says `12 pitches of its own unread.`, and where both
do, `12 pitches unread: 5 of its own and 7 from outside.` It ends with `No playbook row would run a screening.` where there is no row, or with `A
screening for 25 is due.` where one is about to be filed. Pitches handed out twice and never read add
`3 pitches were handed out twice and never read.`

## When none is waiting

The view says that no pitch is waiting, and points to the decided list. On an outside source's
queue it names the source.

## From an epic back to its pitch

An epic a yes filed, and an issue filed for an area a yes made, names its pitch under **Filed from**
on its issue page, as a link. The link opens
the Proposals view on that one pitch: its card if it still waits, its row in the decided list if it does not.
