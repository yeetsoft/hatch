---
title: Pitches
section: Concepts
order: 27
summary: An idea put to a project for a yes or a no - how to decide one from your phone, what each call does, who may file one, and how a turned-down pitch is filed later.
---

The **Pitches** screen, at `/pitches` and second in the Track group of the primary nav, is where
ideas wait for a yes or a no. A [dream](dreams) is a line somebody wanted said. A pitch is the
next step: a title and a body, put to one project, that somebody has to decide.

## What a pitch is

A pitch belongs to one project. It has a title, a body written as Markdown, and a record of where it
came from: a brainstorm's key, or the name of the person or key that filed it. It is `waiting`
until somebody decides it, and then it is `filed` or `turned down`.

A pitch is not an issue. It sits in no column and the loop never picks it up. A yes is what turns it
into one: an **epic**, filed for you. See [the API](api-reference#pitches) for the routes.

## Deciding one

The page shows the waiting pitches **one at a time, oldest first**, because the person it is for
checks in now and then, often from a phone, and wants each call to be one press. The header counts
how many are waiting in your scope. The page narrows to the project scope of the tab, as the
Ballot and the Plan do.

A card shows the project's key, the title, the body, and where the pitch came from. A brainstorm's
key is a link to that ticket. Any calls already made on it are listed under the body: who made each,
whether it was a key, the call, and the reason.

Under that is a **reason** box, one or two lines high and optional, and three buttons:

| Button | What it does |
|---|---|
| **Yes** | Files the pitch as an epic, if you may. |
| **Yes, with design** | The same, and puts the design mark on the epic. |
| **No** | Turns the pitch down, with your reason if you gave one. |

**Skip** sends the card to the back of the queue. It writes nothing: a reload puts the queue back in
its first order.

After a call, the next card shows. A yes that filed an epic shows the epic's key as a link above the
next card for a few seconds.

## What a yes does, and who may file one

Every call is recorded. What else it does depends on who made it.

- **An owner or approver of the project** who says yes files the pitch. The epic has the pitch's
  title, its Specification is the pitch's body, and its description is your reason. It is
  pre-approved in your name, and starts in the first column a [playbook](playbooks) row covers for an
  epic. A pitch from a brainstorm files an epic filed from that brainstorm. The epic's own page links
  back to the pitch.
- **Anybody else** who says yes has their yes recorded, and nothing is filed. The pitch stays
  waiting for somebody who may. The card says so before you press: *Your yes will not file this.*
  After the press it goes to the back of the queue, so the same card does not return at once.
- **A key's call** is recorded and never files. A key can advise; it cannot decide.
- **Any person's no** turns a waiting pitch down.

Where no playbook row covers an epic, a yes that would file is refused, and the refusal names the
Playbooks page. Nothing is written until one does.

## The decided list

The **Decided** switch under the title shows the pitches already decided, the newest decision first,
a page at a time. A filed pitch links to its epic. A turned-down pitch shows the reason it was turned
down with, and the calls made on it.

## Filing a turned-down pitch later

A turned-down pitch keeps its three buttons in the decided list, so you can change your mind. A yes
from somebody who may file it files the epic, exactly as on a waiting pitch, and the row becomes a
filed one. A yes from somebody who may not is recorded, and the pitch stays turned down until
somebody who may says yes. A no on a turned-down pitch changes nothing but the record.

## When none is waiting

The page says that no pitch is waiting, and points to the decided list.

## From an epic back to its pitch

An epic a yes filed names its pitch under **Filed from** on its issue page, as a link. The link opens
this page on that one pitch: its card if it still waits, its row in the decided list if it does not.
