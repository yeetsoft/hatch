---
title: Hatch in Slack
section: Running agents
order: 60
summary: A start-to-finish guide to Slack in Hatch. Make the app from a manifest, connect the workspace, bind projects, set channels up as rooms and send a test message, then see what each message looks like and what to do when something goes wrong.
---

This page takes you from no Slack app to a room that got a message from Hatch.
Follow [the steps](#set-up-slack-start-to-finish) in order. The rest of the page
is for after: [what a message looks like](#what-a-message-looks-like),
[how to turn answering on](#turn-answering-on),
[how to file a ticket from Slack](#file-a-ticket-from-slack),
[what to do when something is wrong](#when-something-is-wrong),
[how to work through what waits on you in a few minutes](#a-few-minutes-in-slack),
and [when a room's progress report posts](#the-progress-report).

Connecting gives Hatch a workspace to speak in. An admin binds projects to the
workspace and sets channels up as **rooms**. Each room takes the kinds of
message and the projects it should carry. The Chat screen itself posts only a
**test message**, to show that a room can be reached. The other messages come
from the board.

The **Chat** screen, at `/chat`, is where an admin does all of it. It is under
**Manage**, after **Users**, and only an admin sees it. A key never reads or
writes a workspace, because a bot token can speak for the install.

You need:

- A Hatch you sign in to as an admin.
- A Slack workspace where you may install an app.
- For messages that link back to tickets, `HATCH_PUBLIC_URL` set to the address
  people open Hatch at, for example `https://hatch.<domain>`. Without it,
  messages still go out, but name the ticket with no link. See
  [Links are missing](#links-are-missing).

## Set up Slack, start to finish

1. **Open the Chat screen.** Open **Manage → Chat**. With no workspace
   connected, it says **No workspace is connected.**
2. **Make the app from the manifest.** The app is called **Quacker** in Slack,
   and its slash command is `/hatch`. Press **Copy manifest for a new app**. The manifest is
   also shown in the box under **App manifest**, so it can be selected by hand
   where the browser will not allow a copy. In Slack, create an app **from a
   manifest**, paste the manifest in, and pick the workspace the app is for.
3. **Install the app to the workspace.** Use the install button on the app's
   page in Slack.
4. **Copy the bot token.** On the app's install page, copy the **bot token**. It
   is `xoxb-` followed by more characters, joined by dots.
5. **Paste it into Hatch.** Paste the token into **Bot token** on the Chat screen
   and press **Connect**. Hatch asks Slack whose token it is and names the
   workspace from the answer, so you type no name. It worked when the workspace
   appears as a card of its own, with **Token set** under **Bot token** in the
   **Connection** group, and when it was **Connected**. The box is
   a password field and is emptied after every attempt, whether or not the token
   was accepted. Hatch never shows a token again: the card says only that one
   is held. If Connect refuses, see [Connect refuses](#connect-refuses).
6. **Bind a project.** The workspace's card has a **Projects** group with a
   checkbox for every project you can see. Tick a project to bind it to the
   workspace. Each tick saves at once, and the list is disabled while it saves.
   Untick to unbind. Binding touches nothing in Slack. A room can only carry
   projects bound to its own workspace, and unbinding a project takes it out of
   every room's chosen list on that workspace.
7. **Set up a room.** Under each workspace's card is a **Rooms on** card,
   named for it. Press **Add a room** to see the channels the app's token can
   see. Hatch asks Slack every time you press it, so a channel made a minute
   ago is there. While it asks, the card says it is reading. In the list:
   - A private channel is marked **Private**.
   - A channel the app has not joined says **Not invited yet. In Slack, open the
     channel and add Hatch.** See step 8.
   - A channel that is already a room says **Already a room**, and its **Add**
     button is off. A channel is one room only.

   The workspaces, the rooms and the channels are listed by name, ignoring case,
   so a room you have just added takes its place in that order.

   Press **Add** beside a channel. A new room starts with every switch off and
   **Every bound project** chosen, so it posts nothing until you tick something,
   except a project's [blockers channel](#set-up-a-blockers-channel). Each room has:
   - Four switches: **Changelog**, **Questions**, **Problems**, and **Problems
     that belong to no project**. A change saves at once.
   - A switch of its own for [every message in the channel](#every-message-in-a-channel):
     **File every message**, off until you tick it.
   - A choice of projects. **Every bound project** carries whatever the
     workspace is bound to. **Chosen projects** shows a checkbox for each
     project bound to this workspace, and the room carries only the ones
     ticked. If **Chosen projects** is picked and none is ticked, the room says
     **This room carries no project.** It posts nothing for any project. It does
     not fall back to every project.
   - A line for the progress report, apart from the switches. It reads
     **Progress report: every 2 weeks on Friday at 09:00, written for the
     client. Next post Friday 29 January.**, or **No progress report is
     scheduled.** Where a scheduled post has gone out, it goes on with **Last
     post 15 January, covering 2 – 15 January.** Beside it is **Edit**, or
     **Schedule the report** where there is none. A room that carries no project
     says a report needs one, and **Schedule the report** is off. See
     [From a room's card](#from-a-rooms-card).
   - A line for the flow report under it, in the same way: **Flow report: every
     4 hours from 09:00, with the week's chart at 09:00. Next post 13:00
     today.**, or **No flow report is scheduled.** Beside it is **Edit**, or
     **Schedule the flow report**, and **Post one now**. See
     [From a room's card](#from-a-rooms-card-1).
   - A line for the readiness post under that, in the same way: **Readiness:
     every 2 weeks on Friday at 09:00, written for the client, 2 areas left out.
     Next post Friday 29 January.**, or **No readiness post is scheduled.**
     Beside it is **Edit**, or **Schedule readiness**, and **Post one now**. See
     [Readiness from a room's card](#readiness-from-a-rooms-card).

   **Remove room** asks first, and names the channel. Nothing in Slack is
   touched, and the channel can be added again.
8. **Invite the app to the channel.** In Slack, open the channel and add Hatch
   to it. Then press **Add a room** again: the channel is no longer marked **Not
   invited yet**. You can do this before step 7 as well. A private channel gets
   nothing until the app is invited. A public channel gets the room's posts
   without an invite, because the app holds `chat:write.public`. Invite it there
   too if anybody is to [file a ticket](#file-a-ticket-from-slack) by mentioning
   the app, or if the room is to get the report's [PDF](#the-pdf), which Slack
   may refuse from an app that is not a member. For public channels,
   [Join every public channel](#join-every-public-channel) does the inviting for
   you.
9. **Send a test message.** Press **Send a test message** on the room. It posts
   one short message to the channel, and the button is disabled while Hatch
   waits for Slack. Under it a line says **Sent** when the channel got it. Open
   the channel in Slack and read it: that is the room working. If the line says
   something else, see [The test message is refused](#the-test-message-is-refused).

A room posts nothing else until one of the four switches is on and a project is carried, except
a project's [blockers channel](#set-up-a-blockers-channel), which its name
chooses. After that, the board does the posting. [The next section](#what-a-message-looks-like)
shows what it posts.

### Set up a blockers channel

A project's blockers channel hears once about each ticket that has been stuck for
an hour and has no one owner to tell directly: a project with several owners, or
an owner who has not linked Slack. See [A stuck ticket](#a-stuck-ticket).

Hatch does not make the channel. Make it in Slack, invite the app, add it as a
room (steps 6 to 8 above) and bind the project to the workspace. The name is what
chooses it: the project's key, or its name with each space a hyphen, then
`-blockers`. Case does not matter. For a project with the key `AER` named
`Aerie`, `aer-blockers` and `aerie-blockers` both do.

- **Its switches do not matter.** A room with every switch off is used. A room on
  **Chosen projects** still needs this project ticked, or it is not used.
- **More than one match.** A room named for the key beats one named for the
  name. Of the rest, the room added first wins.
- **No such room.** Nothing is sent and nothing is remembered. Add the room, and
  a ticket still stuck is sent on the next sweep.

## What the app asks for

The manifest asks for every permission at once, including those for things Hatch
does not do yet. That way an admin approves the app once, not each time Hatch
learns something new. A row that starts **Not used yet** changes nothing today.

| Scope | Why the app asks for it |
|---|---|
| `chat:write` | Post and edit room messages, direct messages and replies |
| `chat:write.public` | Post a room's messages in a public channel without an invite |
| `chat:write.customize` | **Not used yet:** post under another name and icon |
| `channels:read` | List public channels, for **Add a room** |
| `channels:join` | [Join every public channel](#join-every-public-channel), where a workspace has that ticked |
| `channels:history` | Read the thread a mention is in, or the message a [filing emoji](#with-an-emoji) reacts to, to [file a ticket](#file-a-ticket-from-slack), and hear a [reply that follows](#a-reply-that-follows) and [every message in a channel](#every-message-in-a-channel) that files them, in a public channel |
| `groups:read` | List private channels it is in, for **Add a room** |
| `groups:history` | Read the thread a mention is in, hear a reply that follows, and hear [every message in a channel](#every-message-in-a-channel) that files them, in a private channel |
| `im:write` | Send a direct message to a person |
| `im:read` | **Not used yet:** see a direct message's details |
| `im:history` | Read a direct message sent to the app, to [file a ticket](#in-a-direct-message) from it |
| `mpim:write` | **Not used yet:** open a group direct message |
| `mpim:read` | **Not used yet:** see a group direct message's details |
| `mpim:history` | Read the thread a mention is in, hear a reply that follows, and hear a [group direct message that mentions the app](#in-a-direct-message) |
| `users:read` | List members and their names, for [linking accounts](#link-your-slack-account) and naming who filed a ticket |
| `users:read.email` | Find a member by email, for linking accounts |
| `usergroups:read` | **Not used yet:** list user groups |
| `app_mentions:read` | Hear messages that mention it, to [file a ticket](#file-a-ticket-from-slack) |
| `reactions:write` | Put ✅ on an answered question, or ✅ and the type's emoji on a filed ticket, and take it off |
| `reactions:read` | Hear a reaction added to a message, to [file a ticket](#with-an-emoji) when it is the workspace's filing emoji or its own emoji for a type |
| `emoji:read` | **Not used yet:** list the workspace's emoji |
| `files:write` | Upload a progress report's or a readiness post's [PDF](#the-pdf) |
| `files:read` | Download a thread's screenshots, to [file a ticket](#file-a-ticket-from-slack) |
| `links:read` | Hear a [link to a ticket](#cards-for-pasted-ticket-links) pasted into a message |
| `links:write` | Draw a [card](#cards-for-pasted-ticket-links) under such a link |
| `commands` | Offer the [`/hatch` command](#the-hatch-command) |

The manifest also:

- Subscribes to these events: `app_mention`, `message.channels`,
  `message.groups`, `message.im`, `message.mpim`, `reaction_added`,
  `member_joined_channel`, `member_left_channel`, `channel_left`,
  `channel_created` and `channel_unarchive`.
- Gives the app a **Messages** tab a person can type in.
- Adds the `/hatch` command.
- Registers the domain of `HATCH_PUBLIC_URL` for link cards, and subscribes to
  `link_shared`. It does neither where that is unset, or is an IP address or a
  one-word host such as `localhost`.

Slack sends these events only while Hatch holds a connection to it, which needs
the [app-level token](#turn-answering-on).

**Slack now sends Hatch every message in the channels the app is in, and every
direct message and group direct message the app is part of.** Hatch discards
each one unless it acts on it, and today it acts on seven: a message that
mentions the app, [a reply that follows one](#a-reply-that-follows), a
[reaction naming the workspace's filing emoji](#with-an-emoji),
[any message posted in a channel set to file them all](#every-message-in-a-channel),
[a direct message to the app](#in-a-direct-message), the
[`/hatch` command](#the-hatch-command), and a
[link to a ticket, pasted or posted by another app](#cards-for-pasted-ticket-links). It does not
store or log the text of a message it does not act on. When a mention is inside
a thread, Hatch also reads that thread up to the mention, and what it quotes is
stored on the ticket, with the pictures it brings along.
Somebody joining a channel gets no answer yet.

### After an upgrade

An app keeps the permissions it was installed with. A new release of Hatch can
ask for more, and an admin adds them to the app they already have.

**Do not replace an app's manifest with the one on the Chat screen.** That one
is for making a new app. It names the app and its bot **Quacker** and holds no
description or colour, so pasting it over an existing app takes away its
description, its colour and any setting you made in Slack's own screens, and
renames an app you called something else. If you did paste it, add those back.

1. On the Chat screen, press **What's new in the manifest**. It is beside the
   copy button while a workspace is connected.
2. On the app's manifest page in Slack, choose **JSON** and copy all of it.
3. Paste it into the box under the workspace, labelled **Manifest from Slack
   for** the workspace's name, and press **Merge**.
4. Read the list of what changed, then press **Copy merged manifest**.
5. Paste it over the app's manifest in Slack's screen, replacing what was
   there, and save.
6. Install the app to the workspace again, and approve the permissions.
7. If Slack shows a new bot token, use **Replace token** under **Bot token** on the workspace's card,
   as in [Change a token](#change-a-token).

The pasted manifest stays in the browser: it is merged on the page and never
sent to Hatch.

Under each workspace's name are also the lines its app lacks, each block headed
by its place in the manifest. These come from Slack's own read of the app's
permissions alone, and the merge above does not depend on them: an app that
lacks nothing this way still says **This app has everything. There is nothing
to add.**, and merging its manifest can still find more to add. A line can be
listed that the app already holds, and adding it twice does no harm: leave the
one that is there. An app given a permission by hand, without its event, does
not have that event listed.

After changing `HATCH_PUBLIC_URL`, merging the manifest adds the new domain
under `features.unfurl_domains` and `link_shared` under `bot_events`. Take the
old domain out by hand; where the new address has no domain, take both out by
hand.

Where Slack cannot be asked, the workspace's block says why.

## Turn answering on

Answering a question from Slack needs a second secret: an **app-level token**.
It lets Hatch hold a **Socket Mode** connection to Slack, which is how Slack
sends it a button press without Hatch needing a public address. A question in a
room of a workspace that holds the token carries buttons: see
[A question](#a-question). A workspace with no token gets the same message
without them.

1. **Make sure the app asks for Socket Mode and Interactivity.** A new app made
   from the manifest on the Chat screen already does. An app made from an
   earlier manifest does not. Either merge the app's manifest as
   [After an upgrade](#after-an-upgrade) says, or turn on **Socket Mode** and
   **Interactivity** by hand in the app's settings. If Slack asks you to
   reinstall the app, do.
2. **Make an app-level token.** On the app's **Basic Information** page in
   Slack, under **App-Level Tokens**, make one with the `connections:write`
   scope. Copy it. It starts `xapp-`.
3. **Paste it into Hatch.** On the workspace's card on the Chat screen, paste it
   into the box under **App token** in the **Connection** group and press **Set
   app token**. Hatch asks Slack to check the token. If Slack accepts it, the
   setting says **App token set**. If not, the token is not stored and the
   sentence under the box says why: see [Set app token refuses](#set-app-token-refuses).

**App token** says one of three things:

- **No app token.** None is held. The button says **Set app token**.
- **App token set.** One is held. The button says **Replace app token**, and
  **Remove app token** is beside it.
- **The app token cannot be read. Paste it again.** One is stored but Hatch
  cannot open it, for instance because the secret key it was sealed with has
  changed. Paste it again to mend it, or use **Remove app token**.

The box is a password field. It is emptied the moment you press the button,
whether or not the token is accepted, and the token is never shown again.
**Remove app token** asks nothing, because the token can be pasted again. It
removes only the app token: the bot token and the workspace stay.

Accepting a token does not show that Socket Mode is switched on in the app.
Under the token, the **Connection** group has a **Listening** setting that shows
whether Hatch is listening. It says one of these, and is not drawn while no app
token is held:

- **Listening.** Hatch has a connection open to Slack, and says when it
  **opened**.
- **Not listening.** Hatch has tried and failed, in red. It says when it
  **first failed** and, where Slack gave a reason, **Slack said:** and the
  sentence. See [Not listening](#not-listening).
- **Not listening yet.** A token is held, and Hatch has neither opened a
  connection nor failed to. This is the short wait after a token is set, a few
  seconds.

Slack closes a connection every few hours and Hatch opens another, so a brief
gap, or a new **opened** time, is not a fault. The card is read again every half
minute while the page is open. Buttons are drawn while a token is held, whether
or not Hatch is listening at that moment.

## File a ticket from Slack

Anybody can file a ticket by mentioning the app in a message, in any channel the
app is in: one it has been invited to, or a public one it
[joined](#join-every-public-channel). The channel need not be a room. It needs the same
app-level token as answering, and an app made from a manifest
that asks for the `app_mentions:read` scope and the `app_mention` event. The
manifest on the Chat screen asks for both. An app made from an earlier one
needs them added, and installing again: see [After an upgrade](#after-an-upgrade).

```
@Quacker bug The export page will not load
It spins, then shows a blank page.
```

Write it the way you would ask a person. Hatch takes the request off the front,
so `@Quacker please file a DEMO bug: the export page will not load`,
`@Quacker create a story faster search` and `@Quacker new issue to push an empty
commit` file the work, not the request. It only does that when the front names
a ticket or a type, so `@Quacker add dark mode to settings` keeps its first word.
The asking around the title goes too: `can we`, `we need to`, `please`,
`thanks` and a closing question mark.

The first line left is the title, and every line under it is the description.
A first line too long for a title gives its first sentence, and the rest of it
opens the description. A line that gives the title wins: `title: Faster search`,
or `title - "Faster search"`. Lines that say only `type: story`,
`category: bug` or `project: DEMO` set those and are dropped, and a `details:` label goes. Slack's
bullets become a list in the description.

**A mention inside a thread brings the thread with it.** The ticket quotes the
thread's first message, whoever wrote it, and what people replied before the
mention, each by their Slack name, with a link back to the thread under the
quote. Screenshots follow the link. A name Slack does not give in time is
`Somebody`. Replies from apps are left out. A long thread is quoted from its
latest replies, and the earlier ones are counted.

Reading a thread needs the `channels:history`, `groups:history` or
`mpim:history` scope, for a public channel, a private one or a group direct
message. Where the app lacks it, or Slack otherwise will not give the thread or
does not give it in time, Hatch files the ticket from the mention alone and the
reply says `the thread could not be read`. An app installed before these scopes
were asked for needs installing again: see [After an upgrade](#after-an-upgrade).

**Screenshots in the thread come along.** PNG, JPEG, GIF and WebP pictures on
the thread's first message and its recent replies are stored on the ticket, as
a pasted image is, and shown at the end of its description: up to six, each up
to 25 MB. A reply that is only a picture counts. A picture that cannot be
fetched in time is left out. Downloading them needs the `files:read` scope;
without it the ticket is filed without them, and the reply does not say so. A
picture on the mention itself is not brought along.

A mention that asks what Hatch does, such as `@Quacker help` or
`@Quacker what can you do?`, gets an answer instead of a ticket.
Hatch answers in the message's thread, and puts ✅ and the type's emoji on the
message, the workspace's own where it has one and the standard one otherwise, 🧩
for a work ticket:

```
created 🧩 work DEMO-12 The export page will not load
Project: Demo (DEMO) · Type: work · Category: bug
[work] [epic] [story] [task] [bug] [HA]
```

The reply names the project, the type, the category where the ticket has one,
the key and the title, and adds `Title will be tidied` where Hatch guessed the
title. The buttons under it
[correct the ticket](#correct-a-ticket-from-the-reply). The reply
[follows the ticket](#the-reply-follows-the-ticket) when its title, type or key
changes, and when its category does.

- **The type** is named at the front or in the request: `ambition`, `epic`,
  `brainstorm`, `story`, `task` or `reflection`, with or without a colon after it, as
  in `story The page will not load` or `make a DEMO story for faster search`.
  `bug` is a category, not a type: see below. A `type: bug` line files the bug
  type. The type's emoji works too: 🪲 for the bug type, or the workspace's own, such as
  `:issue-bug:` (see
  [Your own emoji for the types](#your-own-emoji-for-the-types)). It can come
  at the end too: `Login fails on Safari, file it as a task`. Inside the
  request, other words work: `chore` for a task and `idea` for a brainstorm. A message that names no type files a **work ticket**, the kind a
  session breaks down itself: Hatch never guesses the type from the words, so
  `@Quacker The export page will not load` is a work ticket. Say `epic`,
  `story` or `task` to get that type. `work` is an ordinary word, so a message names a work ticket only on a `type: work` line, after "as" (`file this as work`), before a colon (`work: split up search`) or before a ticket word (`a work ticket for faster search`); `make this work on phones` and `Work queue is slow` file what they always did.
- **The category** is a ticket's other label, whatever its type. `bug` is read
  wherever a type word is read, as in `bug: the page is blank`, `file a bug:`
  or `file this as a bug`, and files a work ticket in the **bug** category,
  not a ticket of the bug type. `regression`, `defect` and `bugfix` do the same,
  and `feature` and `enhancement` set the **feature** category. Those five are
  read only inside a request, after "as" or on a `type:` line, so
  `@Quacker Feature flags are slow to load` files a work ticket with no
  category. A `category: feature` or `category: bug` line sets it too. A ticket
  of the bug type is in the bug category already, and a `type: bug` line or the
  bug emoji files that type. A mention in a thread takes the category of the
  thread's first message, as it takes its type. A press on a type button leaves
  the category as it is.
- **A front is a request only when it reads as one.** A type or ticket word
  after `the`, or one that starts a longer name, is part of the work:
  `@Quacker Make the issue list sortable` and `@Quacker Add a task list to the
  sidebar` keep every word and file work tickets. Where nothing marks the end of a
  request, as in `@Quacker new bug bounty page`, Hatch takes the type and the
  rest as the title, but it quotes the line as written at the top of the
  description, so a misreading never loses words.
- **A title that only points somewhere**, such as `the OP in this thread`,
  `ticket this` or `file this`, takes the thread's first message as the work
  when the mention is inside a thread. Where there is no thread, or its first
  message has no words, it takes the next line of the message as the title.
  With nothing beneath it, Hatch asks what the ticket should say and files
  nothing.
- **The project** is the workspace's one bound project, when it has only one.
  Otherwise it is the first of these that names one of the projects bound to the
  workspace:
  1. A project key in the request. In lower case it counts only before a type,
     a ticket word or a colon, as in `@Quacker demo bug The export page will not
     load` or `@Quacker make a demo epic for search`, since a short key is often
     just a word.
  2. A project key in the first line, written as the project writes it, where
     it reads as the project: before a colon, beside a type or ticket word, or
     after `for`, `in`, `to` or `under`. So `@Quacker please file a DEMO bug` and
     `@Quacker file this in DEMO` name DEMO, but `@Quacker Fix the UI spacing` does
     not name a project keyed `UI`, since a key is often an acronym in the work.
     A key that starts an issue key, such as the `DEMO` in `DEMO-12`, does not
     count.
  3. The channel's name. Hatch reads the channel name and each project's key and
     name as lower-case words joined by hyphens, and drops words from the end of
     the channel name until exactly one project matches. So `#demo` and
     `#demo-bugs` both file in the project with the key `DEMO`, or in one named
     `Demo`.
  4. A project's name in the first line, in any case. It comes after the
     channel because a name can be an ordinary word in the work.
  5. The room's project, when the channel is a room that carries exactly one.

  Lines below the first, and channels or people mentioned (`#demo-ops`,
  `@sam`), never name the project.

  When none of these names a project, Hatch asks which, in the thread, and
  files nothing yet. The question has one button for each project the room
  carries, or for every bound project where the room carries none or is no
  room; its text also names them, for a workspace whose buttons do not show.
  Press one and Hatch files the ticket in that project, as the member who
  asked, and the question becomes the reply to the filed ticket. Anybody in the
  channel may press. A room's chosen projects decide only this last step: a
  message may name any project bound to the workspace.

  While the question waits, Hatch keeps the text of the mention it came from,
  so a press can file it. It keeps it until a press files the ticket, or for 24
  hours, whichever is first; a later question drops any that have lapsed. A
  press after that says the question is no longer open, and the mention can be
  made again.
- **Who filed it** is the Hatch person the Slack member has
  [linked](#link-your-slack-account), or the member's own Slack name where they
  have not linked. Anybody in the channel may file: Slack decides who is in it.
- **Where it lands** is the column the workspace chose, set under **Ticket
  column** in the **Filing** group of the workspace's card on the Chat screen. With none chosen it is
  the column marked for filing, as a program's ticket does, and with none
  marked the leftmost column. A chosen column that has since become a done or
  a deferred one is passed over, the same way. The ticket is never held back by
  the column's work-in-progress limit.
- **How its title reads** is set so a runner can tidy it. A title the person
  wrote on a `title:` line is kept as written: the ticket is at title level
  `tidy`, and a runner may fix spelling, grammar and length only. Any other
  title is taken from the message, so the ticket is at level `rewrite`, and a
  runner may reword it. Where the title is only a guess, such as "the OP in
  this thread" with nothing else to go on, the ticket also carries the
  stand-in mark until somebody sets a real one.
- **What a runner is told** is that the ticket came from chat, and from which
  channel, so it reads the description as a message rather than a written
  request. A direct message has no channel, and the runner is told that no
  channel name is on record. See [What a session is told](what-a-session-is-told#where-this-ticket-came-from).

A workspace with no project bound and a message with no title each get a reply
in the thread saying so, and nothing is filed. A title longer than a ticket
allows is cut, and the whole message goes in the description.

### A reply that follows

A reply posted just after the mention, such as "details in thread", is added to
the ticket. Hatch appends it to the description, after a blank line, as an edit
by the person who filed. It does so only when all of these hold:

- the reply is in the thread the mention is in, or the thread it started;
- the same Slack member who filed the ticket wrote it;
- it arrives within ten minutes of filing;
- the ticket is still in the column it was filed in; and
- the description still has room for it.

Hatch says nothing and reacts to nothing, except to a reply that says only
[cancel](#cancel). Editing or deleting a reply in Slack
changes nothing on the ticket. A reply that mentions the app is not appended: it
files a ticket of its own. When one member files twice from one thread, their
replies follow the later ticket. A screenshot or other file on a reply is not
brought along, though the words beside it are. A reply posted while Hatch holds
no connection to Slack may be missed. Every other message changes nothing, and
its text is neither logged nor stored. The one text Hatch keeps is a
[pending question's](#file-a-ticket-from-slack), as described there.

### Correct a ticket from the reply

The buttons under the reply set the ticket's type or move it to another project,
with one press. The type buttons are `work`, `epic`, `story`, `task` and `bug`, and the
ticket's current type is shown as the primary button. There is one more button
for each other project bound to the workspace, by key, up to ten.

A press changes the ticket, edits the reply in place to say so, and writes the
change on the ticket as a **Retyped** or **Project changed** event, as an edit in
Hatch does. The event is by the Hatch person the member has
[linked](#link-your-slack-account), or by the member's Slack name where they
have not linked. A move gives the ticket the next number in the new project, so
its key changes, and takes the screenshots stored with it along. Pressing the
type the ticket already has does nothing.

A type press also swaps the type's emoji on the message the ticket was filed
from: the app takes off the one it put there and puts on the new type's, by the
same rule as when it filed. The ✅ and anybody else's reactions are left as they
are. If Slack refuses either step, the ticket is still retyped and the reply
still edited, and the next press swaps from the type this one tried. A ticket
filed before this was added, or from `/hatch`, keeps its message as it is, and a
move changes no emoji.

A press changes nothing, and tells whoever pressed, in a reply only they see, to
use Hatch, when:

- the ticket has left the column it was filed in;
- the ticket has a parent or children; or
- the message is not a reply Hatch can match to a ticket.

A member who has linked a Hatch account that cannot see the ticket's project, or
the project the button names, is refused. A member who has not linked is not
refused: anybody in the channel may file, so anybody may correct what they filed.
Hatch finds the ticket from the message the button is on, never from the button,
so a press cannot name another ticket. On [the /hatch command](#the-hatch-command)'s
private answer, which is on no message of Hatch's, it finds it from the stored
answer the button names, and only the person who ran the command can use it.
There is no Undo, and nothing here deletes
a ticket or retitles it.

### The reply follows the ticket

When a runner or a person changes the ticket's title, type or key, Hatch edits
the reply to match, within about a minute. This covers a reply in a channel and
in a direct message. `Title will be tidied` is dropped once a guessed title has
been changed.

The type's emoji on the message the ticket was filed from changes with the type,
on the same terms as the reply, whoever retypes the ticket: Hatch takes off the
one the app put there and puts on the new type's. Only the app's own emoji
changes. The ✅ and anybody else's reactions stay. A ticket filed before this was
added keeps its emoji, and a change Slack refused is not tried again.

Hatch stops following a reply:

- fourteen days after the reply, or after the question about which project;
- while the ticket is in a project the workspace does not carry, so a channel
  never learns that project's title or key. It follows again if the ticket
  comes back, or the project is added, within the fourteen days. A type button
  pressed meanwhile changes the ticket and leaves the reply as it is; and
- where Slack says the message or its channel is gone.

The answer to [the /hatch command](#the-hatch-command) is private, and Hatch
does not follow the ticket there; a press on its buttons replaces it. Where the workspace has no app-level token, the edited reply has no
buttons. A card posted in the channel from **Post in channel** is not followed
either: it is never edited once posted.

### Cancel

Where a ticket was filed by mistake, say `cancel` in the same thread. Hatch
answers in the thread with how to remove it, linked to the ticket: open it in
Hatch and use **Delete** on the issue page. It changes nothing itself.

It answers only when the member who filed writes it, in a reply or in a mention
(`@Hatch cancel`), within ten minutes of filing, as a message that says only
`cancel`, with or without a closing full stop or exclamation mark, in any case.
Anything else is read as before: a reply is appended to the description, and a
mention files a ticket of its own.

### With an emoji

With a **filing emoji** set on the Chat screen, adding it as a reaction to any
message files a ticket from that message's words, the same way a mention does:
the title, the type and the project come from the text, a surrounding thread is
quoted, and its screenshots come along. Hatch answers in the message's own
thread and puts ✅ and the type's emoji on the message, just as it does for a
mention. The ticket is filed in the name of whoever added the reaction, not
whoever wrote the message.

A message that already carries ✅ is not filed again, whoever adds the emoji
and however often. With no filing emoji set, or any other one added, nothing
happens and nothing is logged.

The workspace's own emoji for a type, such as `:issue-bug:` under `issue-{type}`
(see [Your own emoji for the types](#your-own-emoji-for-the-types)), file a
message too, as a ticket of that type, whatever its words say. The project, title
and description still come from the words, and it works with no filing emoji set.
A standard emoji such as `:beetle:` never files, nor does any reaction while the
workspace has no emoji of its own for the types, nor does the one for `todo`.
A type emoji on a message without ✅ is a request Quacker has not filed yet.
Where Quacker first asks which project, the ticket a button files keeps that type.

Set the filing emoji on the Chat screen, under **Filing emoji** in the **Filing**
group of the workspace's card: type a name
such as `ticket`, with or without colons around it. It cannot be set to
`white_check_mark`, the one Hatch puts on a message once it has filed it.
Beside the box, **Not saved** shows while its text differs from what is saved,
and **Saved** shows after **Save** until you change it again.
Reacting needs the `reactions:read` scope, and reading the message needs the
same `channels:history`, `groups:history` or `mpim:history` scope reading a
mention's thread does. An app made before these scopes were asked for needs
installing again: see [After an upgrade](#after-an-upgrade).

### The /hatch command

Type `/hatch` in any channel to file a ticket, look one up,
or ask how it works. **Only you see the answer.** Nothing is posted in the channel,
and the channel need not be one the app is in.

A filed or looked-up ticket's answer carries a **Post in channel** button.
Pressing it posts the ticket's title, type and column there as one ordinary
message, named `Shared by` your name, so you can check a ticket privately
before making it public. The private answer then says it was posted and
drops every button. Where Quacker cannot post there - a private channel it is
not in, or a direct message between two people - only you are told, and the
button stays so you can add the app and try again.

- `/hatch bug The export page will not load` files that ticket. The answer names
  the type, the key and the title, and the key is a link. The words are read as a
  [mention](#file-a-ticket-from-slack) is: the type first, then the title, with
  any detail under it, and the project from a key such as `DEMO` written first or
  from the channel's name.
- `/hatch DEMO-12`, in any case, shows that ticket's title, type, column and a
  link. It files nothing. Only a key on its own is a lookup: `/hatch DEMO-12 is
  broken` files a ticket titled that.
- `/hatch mine`, in any case, lists your open tickets: those assigned to the
  Hatch person your Slack account is linked to, in a column that is neither
  closed nor deferred, newest first. Each line shows the type, the key as a link,
  the title and the column. At most 20 are listed; where there are more, a last
  line says how many and links to Search, showing exactly those tickets. Only
  tickets of a project bound to the workspace and of a type the board shows are
  listed. A Slack account that is not linked to Hatch is told so, with a link
  to Settings: see [Link your Slack account](#link-your-slack-account). Only the
  word on its own lists: `/hatch mine is broken` files a ticket titled that.
- `/hatch search export page`, with `search` in any case, lists the tickets,
  open or closed, whose title holds every one of the words, newest first. The
  words are read as Go to reads them: a word also finds a longer one it starts,
  and `lights` finds `light`. Each line is drawn as `/hatch mine` draws it. Only
  tickets of a project bound to the workspace and of a type the board shows are
  listed. At most 20 are listed; where there are more, a last line says how many
  more (`more than 100 more` for a very common word) and links to Search,
  showing exactly those tickets. No ticket found is said in one sentence naming
  the words. `/hatch search` with no words, or with only punctuation, says how
  to use it. No linked account is needed. `/hatch search ...` is always a
  search, so to file a ticket whose title starts with "search", put the type
  first: `/hatch bug Search box is broken`. Slack shows the hint under `/hatch`
  from the app's manifest, so an app made earlier keeps its old hint until its
  manifest is merged: see [After an upgrade](#after-an-upgrade).
- `/hatch` alone, or `/hatch help`, says how to use it.

Only tickets of a project bound to the workspace can be shown, and only those
of a type the board shows. A key that does not exist, one in another project and
one of any other kind all get the same answer, `There is no ticket DEMO-99 here.`

Where no project can be chosen, the answer asks which, with a button for each
candidate, and only you can press them. Pressing one files the ticket, and the
answer takes the place of the question. Nobody else can answer your question for
you. Like a question in a thread, it is kept for 24 hours.

A ticket filed by command comes with the same type and project buttons as a
mention's reply, under its private answer. Only you can press them, and they
work for 24 hours after the answer was sent: a ticket filed by pressing a
project on the question counts from the answer, not from the question. A press
changes the ticket on the same terms as a reply's button, and the answer is
replaced to show the new type or key. A press by anybody else changes nothing
and says the answer is not theirs. A press after the 24 hours changes nothing
and says, privately, that the buttons have expired, with a link to the ticket.
A command never reads a thread, never reacts to a message, and starts no
follow-up: a reply you post later is not added to the ticket.

### Every message in a channel

A channel can be set to file a ticket from every message a person posts in it,
with no mention. On the Chat screen, tick **File every message** on the
channel's room. It is off for every room until you do, and a room with only this
switch on is fine. Add Hatch to the channel in Slack: it hears nothing from a
channel it is not in.

Each message posted to the channel files one ticket, the same way a mention
does: the title, the type and the project come from the text. The ticket is
filed in the name of whoever posted it, and Hatch answers in the message's own
thread. Where it cannot tell which project, it asks there with buttons. A
message that also mentions the app files one ticket, not two.

These file nothing and get no answer:

- a reply in a thread (one to a ticket you filed is still [appended](#a-reply-that-follows));
- a bot's post, an edit, and the note that somebody joined;
- a message with no words, or one that only says hello or help;
- any message while no project is bound to the workspace.

Turning the switch off stops it for the next message. The switch has no say over
[direct messages](#in-a-direct-message). Hatch needs the `channels:history` scope
for a public channel and `groups:history` for a private one: see
[After an upgrade](#after-an-upgrade).

### In a direct message

A direct message to the app does one of two things, by who sent it.

**If you have a runner, it starts a conversation.** This is for a member whose
confirmed [Slack link](#link-your-slack-account) is to a Hatch person who owns
a runner. Your message goes to one of your runners, as a message on the
[Assistant](the-assistant.md) page does, and the answer is posted in the
message's own thread: one message that is edited as the answer grows, then what
the turn changed on the board. Nothing is filed from the message itself.

- **The thread is the conversation.** Reply in it to carry on. A reply sent
  while the runner is still answering is told so and is not sent; send it again
  when the answer is finished. Each conversation also has its page in Hatch, and
  the first answer links to it.
- **Reply to Hatch's own message** about [a failing runner](#a-failing-runner)
  or a stuck ticket, in that message's thread, and a conversation starts with
  that message as its subject, so the agent knows what you are asking about. A
  reply to any other message Hatch sent starts nothing.
- **Which runner.** The one you chose under **Runner for Slack conversations**
  on **Settings**, if it can answer. Without a choice, your only runner that can
  answer. With several and no choice, Hatch asks in the thread with a button for
  each, once, and keeps what you said for a day. Only you can press them. A
  runner that cannot answer is passed over without a word.
- **When none can answer.** Where you have runners and none is running, or none
  offers conversations, the thread says so: each runner by name with when it was
  last seen, how to start one, and how to file a ticket without one. A
  runner that is picked and then refuses the message says why.
- **One to one only.** A group direct message, a mention in a channel and
  `/hatch` are as they were, and so are the people below.

**Anybody else files a ticket.** A member with no confirmed link, or a person
with no runner, sends the app a direct message to file a ticket, with no mention
and no channel. The title, the type and the project come from the text, the
same way a mention's do, and Hatch answers in the message's own thread. Where
the workspace has several projects and the message names none, Hatch asks there
with a button for each. `help` or `hello` gets the same help a mention gets.

In a group direct message, only a message that mentions the app files a ticket.

A reply in a thread files no new ticket; one to a ticket you filed is still
[appended](#a-reply-that-follows), whether or not you have a runner. Hatch's own
direct messages, such as news of a failing runner or a link to claim an account,
file nothing.

Hatch needs the `im:history` scope, or `mpim:history` for a group direct
message: see [After an upgrade](#after-an-upgrade). The buttons that ask which
runner need the app-level token, as the other buttons do; without it the thread
says to choose a runner on **Settings** and send the message again.

#### Taking over a runner

Where the assistant offers to take over your runner, the thread gets one message
with buttons, and that one message is edited as the takeover moves. It says what
the [page](the-assistant.md#taking-over-a-runner) says, in the same words.

- **The offer.** It says that the runner stops taking tickets while this
  conversation holds it. Where the runner is on a ticket it names the ticket and
  how long the runner has been on it, and the buttons are **Take over after**
  *ticket*, which waits for the loop to finish it, **Take over now**, which sets
  it aside, and **Not now**. Where the runner is on nothing the buttons are
  **Take over** and **Not now**.
- **Waiting.** Once you have asked, the message says what it is waiting for,
  with **Take over now** to stop waiting and **Cancel** to withdraw the ask.
  Where it is already setting the ticket aside, or the runner has no ticket,
  only **Cancel** is there.
- **Held.** The message reads *runner* **is yours** and carries **Give back**.
- **Giving back.** The message says it is giving the runner back, with no
  buttons. When the loop has taken it, the message says what was stashed and
  where, or that nothing was left uncommitted. A runner the board gave back
  after 30 quiet minutes says so. A cancelled takeover and a runner that stopped
  answering say so too.
- **Not now.** The message says the conversation carries on, reading only. Ask
  the assistant again for a new offer.

The message is the thread's account of the takeover, whoever moved it. One asked
for on the page shows in the thread, and one given back on the page is edited
there. Hatch checks about every five seconds, and an edit that changes nothing
is not made.

**Who may press.** Only the runner's owner, through a confirmed
[Slack link](#link-your-slack-account), and that goes for **Give back** too.
Anybody else who presses a button changes nothing and is told why in a message
only they see. So is a member whose Slack account is not linked, and anybody who
presses a message that has moved on. Where the board refuses the takeover, as it
does for a runner that is offline or has conversations switched off, the
message you pressed stays as it was and the reply gives the board's own reason.
Two presses start one takeover.

The buttons need the app-level token, as the other buttons do. Without it the
offer carries a link to the conversation in Hatch, where the page's buttons do
the same. An offer that nobody has answered for a day is left as it is, and a
press on it is refused.

## Join every public channel

Slack tells an app only about the channels the app is in. To mention Hatch in a
channel, somebody first has to add it there. An admin can have it add itself to
every public channel instead: on the Chat screen, tick **Join every public
channel** in the **Filing** group of the workspace's card. It is off until ticked, and it saves as soon
as you press it: **Saved** appears beside it, as it does beside **Ticket column** and each project tick.

**Private channels still need `/invite`.** No app can join a private channel
on its own.

**Add four events to an existing app first.** An app made from an earlier
manifest does not tell Hatch that a channel was created, or that the app was
removed from one, so a channel you remove it from is joined again. Merging the
app's manifest adds them, as [After an upgrade](#after-an-upgrade) says. They
need no new permission; install the app again if Slack asks you to.

While it is ticked:

- Hatch joins every public channel that is not archived and that it is not in,
  one at a time, about fifty a minute. A large workspace takes a while.
- A channel created or taken out of the archive is joined as it happens.
- It looks over the channels again every hour, and each time its connection to
  Slack opens again, and joins what it missed. Where Slack asks it to slow down,
  the rest waits for the next look.
- A channel somebody removes the app from stays out. Inviting the app back
  forgets that.
- Hatch posts nothing when it joins. Slack shows its own "joined" line.

Joining happens only while Hatch is listening to the workspace, so it needs the
[app-level token](#turn-answering-on), and the workspace's **Listening** setting reads **Listening**. Mentions
are answered as usual meanwhile.

- **A removal made while Hatch was not listening is missed**, and the channel is
  joined again. Remove the app once more.
- **Hatch then receives every message in every public channel.** It discards
  them as it does the rest (see
  [What the app asks for](#what-the-app-asks-for)): it neither stores nor logs
  one it does not act on.

Untick it and Hatch stops joining. It stays in the channels it joined.

## What a message looks like

Every message has a bold title, then a short body or facts, then a line of
links. The examples show the text, with `<domain>` standing for your Hatch's
address, and keys and titles made up. A message is posted once and then
**edited** as its subject changes, never posted again, so a channel reads as one
line per thing.

### A changelog message

When an issue with no parent closes, a room with **Changelog** on and the issue's
project hears of it. At first it is one line: "shipped", the type, then the key
and the title in bold.

```
shipped 📘 story DEMO-12 Tickets in a human voice
```

Each type has its own emoji: 🎯 ambition, 🏛️ epic, 📘 story, 🔧 task, 🪲 bug,
💭 reflection, 💡 brainstorm, 🔍 screening, 📐 shaping and 🧩 work. A workspace with its own emoji for the types names the type
with its emoji alone, since hovering one in Slack shows its name: see
[Your own emoji for the types](#your-own-emoji-for-the-types).

The key is a link to `https://hatch.<domain>/issues/DEMO-12` when links are
on. When someone writes the release note, the same message is edited to carry it:

```
shipped 📘 story DEMO-12 Tickets in a human voice
A ticket now opens with one sentence saying who gets what.
```

### A question

Asking a question posts a message to each room with **Questions** on and the
issue's project. It opens with ❓ and the ticket, the key a link to it. Then
come the question, and a line saying in words what the question's level means
for the ticket, with **Answer in Hatch**, a link to the Ballot. In a workspace
with an [app-level token](#turn-answering-on) each option is a button. The
recommended option comes first, green and marked **(recommended)**:

```
❓ DEMO-12 Tickets in a human voice
Which of these should the title follow?
⏸️ This ticket is paused until someone answers. · Answer in Hatch
[Five words (recommended)] [One sentence]
```

The line follows the level:

- `hold`: **⏸️ This ticket is paused until someone answers.**
- `build`: **🔨 Work goes ahead but won't merge until someone answers.**
- `merge`: **🚀 Work goes ahead and merges. The answer is checked afterwards.**

A question still on `hold` has one more line above that one, saying when it goes
ahead without you or why it waits, and a **Stop the clock** button while it will:
see [The question's clock](#the-questions-clock).

When the board [settles a question](questions-and-decisions#when-a-question-waits-too-long)
that waited too long, the message is sent again with a line above the level's
saying what it went ahead on, when, and after which wait, and a second where the
recommendation needed a person:

```
The board went ahead on "skip" at 14:20 UTC, after the 1-hour wait for easy questions, at build.
The recommendation needed a person, and nobody was there.
🔨 Work goes ahead but won't merge until someone answers. · Answer in Hatch
```

With no app-level token there are no buttons, so the options are listed
instead, numbered, the recommended one in bold:

```
❓ DEMO-12 Tickets in a human voice
Which of these should the title follow?
1. Five words (recommended)
2. One sentence
⏸️ This ticket is paused until someone answers. · Answer in Hatch
```

A question asked in prose has no options and no buttons. When no option, or more
than one, is recommended, no button is green. A button reads its option's label,
cut with an ellipsis if it is long.

When somebody answers, the same message is edited. The buttons go, the options
are listed, numbered, with the one picked in bold, who picked it, and a link to
change the answer on the Ballot. The app also puts a ✅ reaction on the
message:

```
❓ DEMO-12 Tickets in a human voice
Which of these should the title follow?
1. Five words (recommended) --> picked by Sam [change in Hatch]
2. One sentence
```

An answer typed in rather than picked leaves every option plain, and goes under
them in quotes:

```
1. Five words (recommended)
2. One sentence
Sam said: "Three words, if we can." [change in Hatch]
```

The name is shown with a capital first letter. If every answer so far came from
a key, it says **a program** rather than naming one. When an answer is
overturned and the question is open again, the buttons come back and the ✅ is
taken off. The detail is in [Questions in a room](#questions-in-a-room).

### A problem

When [the goose](the-goose) opens a finding, a room with **Problems** on and the
finding's project hears of it. The finding's sentence is the title:

```
Messages to workspace Acme have not got through since 2026-01-05 09:30 UTC.
Since 2026-01-05 09:30 UTC
```

When the condition ends, the same message is edited to start with **Ended:** and
to say when it began and when it ended:

```
Ended: Messages to workspace Acme have not got through since 2026-01-05 09:30 UTC.
Began 2026-01-05 09:30 UTC
Ended 2026-01-05 11:10 UTC
```

The sentence is the goose's own, so it differs from finding to finding. A failing trunk build, a stopped goose and backups that need a person
look the same way, and are described under [Goose findings](#goose-findings),
[Goose and backup messages](#goose-and-backup-messages) and
[Trunk build messages](#trunk-build-messages). So is a runner that cannot do
something, under [Runner failure messages](#runner-failure-messages).

### A progress report

A room with a [schedule](#the-progress-report) hears the progress report. The
title names the project and the period, the body is the report's opening, there
is a line for each ambition, then what landed, then the project's note if one was
written. Written for the client it looks like this:

```
Demo progress report · 2 – 15 January
2 ambitions are running. 8 of 12 capabilities are delivered, 3 of them in these two weeks.
▰▰▰▰▰▰▰▰▱▱ Weave · 7 of 9 · likely 25 – 30 Jan · 12 days sooner
▰▰▰▱▱▱▱▱▱▱ The Vault · 1 of 3 · too early to say · needs 2 delivered
Landed in these two weeks
• The chat never sees a vault value (The Vault)
And 13 stories inside them and inside epics still in flight.
A note from the team: Freeze starts on the 20th.
Open the report
```

Written for the team it says "hold" where the client's says "delivered", and puts
each ambition's key after its title:

```
Demo progress report · 2 – 15 January
2 ambitions are running. 8 of 12 capabilities hold, 3 of them in these two weeks.
▰▰▰▰▰▰▰▰▱▱ Weave (DEMO-12) · 7 of 9 · likely 25 – 30 Jan · 12 days sooner
▰▰▰▱▱▱▱▱▱▱ The Vault (DEMO-13) · 1 of 3 · too early to say · needs 2 to hold
Landed in these two weeks
• The chat never sees a vault value (The Vault)
And 13 stories inside them and inside epics still in flight.
A note from the team: Freeze starts on the 20th.
Open the report
```

**Open the report** goes to the report page, on the same period, the same
projects and the same wording. In a workspace with an
[app-level token](#turn-answering-on) it is a button under the message. In one
without, it is a link on the last line, as in the examples. Where Hatch has no
address to link to, there is neither. [What the message holds](#what-the-message-holds)
says what each line is.

### A flow report

A room hears a flow report when an admin [posts one](#post-a-flow-report-now), or when
its [schedule](#post-a-flow-report-on-a-schedule) comes due; a scheduled one is the
same message. The
title names the projects and the period, then come two lines of what shipped, then
the tickets that cannot move without a person:

```
Flow · Alpha and Beta · 09:00 – 13:00
Increments shipped: 6 in the last 4 hours · 4.2 per 4 hours over the last 7 days
Epics shipped: 1 in the last 4 hours · 0.6 per 4 hours over the last 7 days
Cannot move without a person: 3
• HA-12 The export page will not load · 1 unanswered question - it is waiting on a person, not on an agent · 3h 10m
• HA-9 Retry the upload · No live runner can take it - runner-1: no docker · 1h 5m
• HA-4 Split the importer · The board cannot move it · 1h 1m
Open the cumulative flow
```

**Open the cumulative flow** is a button in a workspace with an
[app-level token](#turn-answering-on) and a link on the last line in one
without. [What the message holds](#what-the-flow-message-holds) says what each line is.

### A readiness post

A room with a readiness schedule hears its readiness on its day, with nobody
pressing anything. An admin can also post it at once, from a room's card or with
`POST /chat/rooms/{id}/readiness`, described in the [API reference](api-reference).
Either way there is one message for each project the room carries that has an
area with a level, in the order of their keys. A post that came due while Hatch
was down goes out once, when it is back; the days it missed are not posted one by
one. On its schedule, a room that carries no project, or none with an area to
post, gets nothing, and the schedule moves on. Each message says what the
Portfolio page says for that project: a line of totals, a line for each area with
its level, its goal and how it moved, a line for each goal, and what moved.
Written for the client it looks like this:

```
Demo readiness · 15 January
2 areas on the 1 to 9 TRL scale · median TRL 5 · 1 goal · 1 moved up since 9 Jan
▰▰▰▰▰▰▱▱▱ Email intake · TRL 6 · Beta · goal 8 by 1 Mar · ▲ from 5
▰▰▰▰▱▱▱▱▱ Alerts · TRL 4 · Prototype
Email intake to TRL 8: 3 capabilities in the gap, 2 with work behind them
Moved since 9 January
Email intake rose from 5 to 6 on 12 Jan
Open Readiness
```

Written for the team it adds, under each area, what stops its next level, and
adds to each goal's line the keys of the work behind it:

```
Demo readiness · 15 January
2 areas on the 1 to 9 TRL scale · median TRL 5 · 1 goal · 1 moved up since 9 Jan
▰▰▰▰▰▰▱▱▱ Email intake · TRL 6 · Beta · goal 8 by 1 Mar · ▲ from 5
    To TRL 7: Retries has not been checked. On the board as DEMO-12.
▰▰▰▰▱▱▱▱▱ Alerts · TRL 4 · Prototype
    To TRL 5: Email alerts is being built.
Email intake to TRL 8: 3 capabilities in the gap, 2 with work behind them (DEMO-12, DEMO-14)
Moved since 9 January
Email intake rose from 5 to 6 on 12 Jan
Open Readiness
```

A project with a [ladder](readiness#a-projects-ladder) says *Level* where the
others say *TRL*, and its stage is the ladder's word for it. Each area's line
also names its level, as *Level 3 Shipped · Ideas*, and the line of totals reads
*on the 1 to 9 scale*.

The movement is counted from the room's last scheduled readiness post that was
sent. With none, it is counted over the 1, 2 or 4 weeks the request asks for. A
message too long for Slack drops the team's sentences first, then area lines,
then goals, and says how many it left.

**Open Readiness** goes to the Portfolio page, on the same project and from the
same date. It is a button or a link, as on a [progress
report](#a-progress-report). The message goes to this one room, whatever its
switches say. A post made by hand changes nothing about the room's schedule.

A schedule, and a post made at once, can send each project's readiness as a PDF
too. Ask for it with **Attach the PDF** [on a room's
card](#readiness-from-a-rooms-card) or [in the Portfolio page's
dialog](readiness#post-readiness-to-slack), or with `attachPdf` on either
[route](api-reference#chat).

- **It is the file Download PDF gives** on the Portfolio page, for that
  message's project, for the same reader and with the same areas left out. It
  counts what moved from the same instant as the message.
- **It is made once, when the message is queued.** A retry sends the same file.
  Once Hatch has made five scheduled readiness PDFs in a minute, the next
  schedule that asks for them waits: its messages and files post a minute or more
  later. One room's files are all made together.
- **The messages go first.** Each file follows as its own Slack message in the
  same channel, after the post's messages, one file every few seconds.
- **It never holds a message back.** Where a PDF cannot be made, its message
  goes without it, and the Chat screen says why. A refused upload is tried again
  and dropped as [the PDF](#the-pdf) of a progress report is, and needs the same
  `files:write` scope.

### Readiness from a room's card

The Portfolio page sets the same schedules for several rooms at once, with
**Post to Slack on a schedule…** in its heading: see
[Post readiness to Slack](readiness#post-readiness-to-slack).

The Chat screen shows each room's readiness schedule on its card, under the
progress report's line and above the flow report's, apart from the switches. The
line reads **Readiness: every 2 weeks on Friday at 09:00, written for the client,
2 areas left out, with the PDF. Next post Friday 29 January.** With no area left
out, or no PDF asked for, that clause is not there. A room with none reads **No
readiness post is scheduled.** A room that carries no project reads **A readiness post needs a project, and this
room carries none.**, and **Schedule readiness** is off. Where the schedules
could not be read, this line says **Could not read the readiness schedule.** and
the other two lines are drawn as they are.

**Schedule readiness**, or **Edit** where there is one, opens **Every**, **On**,
**At** and **Written for**, then the tick **Attach the PDF, for people in the room
who cannot sign in to Hatch**, as the progress report's do, and the areas of each
project the room carries. The tick is off until someone ticks it: see [the
PDF](#the-pdf). A project with no area says so, and does not stop a
save. Unticking an area unticks those under it. One under it can be unticked
alone, and ticking one under an unticked area ticks that area too. The areas
ticked are what a post covers. The server's **Next post** line is under them,
read again as you change a field, and says what the post covers: **Next post:
Friday 29 January at 09:00, covering what moved since 15 January.**

While every area is unticked, **Save** and **Post one now** are off, and the card
says **Tick at least one area.** **Save** writes the schedule, **Remove schedule**
removes it, and **Cancel** leaves it as it was. A refused write shows as a
sentence on the card, and the fields stay open. Saving or removing leaves the
switches, the projects, and the progress and flow schedules as they were. If the
areas cannot be read, the fields do not open, and the card says so.

Times are in your own time zone. Where the schedule was set in another zone, the
line says so: **Set in Europe/Berlin time.** Saving sends your zone, and a
schedule you did not change is not written, so it keeps the zone it was set in.

**Post one now** queues a readiness post at once and leaves the schedule alone. It
uses the open fields, else the saved schedule's, else Client, every 2 weeks,
every area and no PDF. Where the tick is on, each project's PDF goes with it. The
card says **Queued**, or the reason where nothing was queued.

## When something is wrong

Each of these is what you see, then what to do.

### Connect refuses

The sentence under the box is the reason, in Slack's or Hatch's own words.

- **Slack refuses the token.** It is wrong, was revoked, or was copied with part
  missing. Copy it again from the app's install page.
- **The workspace is already connected.** The sentence says to replace the token
  instead. Use **Replace token** on its card, as in
  [Change a token](#change-a-token).

### Set app token refuses

The sentence under the box is the reason, and the token is not stored.

- **That is not an app-level token; a Slack app-level token starts with xapp-.**
  The bot token was pasted by mistake, or part of the token was lost. Copy the
  app-level token from **Basic Information** in the app's settings.
- **That app-level token lacks the connections:write scope; make a new one with
  it.** Make a new app-level token with that scope, and paste it.
- Slack's own sentence, where Slack refuses the token. It is wrong or was
  revoked. Make a new one.

### Add a room shows a sentence

If Slack refuses when you press **Add a room**, its sentence shows in place of
the list of channels. Read it. A revoked token is mended by installing the app
again and using **Replace token**.

### The test message is refused

The line under **Send a test message** says why, in these words:

- **the app has not been invited to that channel; in Slack, add Hatch to it.**
  Invite the app, as in step 8.
- **that channel could not be found.** The channel was deleted or renamed away.
  Remove the room and add the channel again.
- **that channel is archived.** Unarchive it in Slack, or remove the room.
- **That token has been revoked in Slack; install the app again for a new
  one.** Install the app again, then use **Replace token**.
- **the app is missing a permission it needs; install it again.** Install the
  app again. Where that changes nothing, add what it lacks first: see
  [After an upgrade](#after-an-upgrade).
- Anything else is shown as Slack gave it.

### Links are missing

Messages name their ticket. They link to the ticket only when Hatch knows the
address people open it at, which is `HATCH_PUBLIC_URL`, and compose passes it to
the API as `Hatch__PublicBaseUrl`. With it unset, the Chat screen says
**Messages name the ticket with no link.** Messages still go out and name the
ticket. To make them link, set `HATCH_PUBLIC_URL` and restart the API. Hatch does
not guess the address from the runner's, as it does for a pull request.

### Messages waiting or dropped

**Sending**, in the **Messages** group of a workspace's card, shows how many
messages are **waiting** to be sent, how many were **dropped**, and the last
sentence Slack refused one with, as **Slack said:**, and how long ago. A
workspace with none of the three says **Nothing waiting**. The numbers refresh every half minute while the page is open. An
admin who may see only some projects counts only the messages about those
projects.

A report's [PDF](#the-pdf) counts too, as one more: waiting while it has not
been uploaded, and dropped when Hatch gives up on it or could not make it. A
dropped report with a PDF counts two. A file refusal shows as **Slack said:**
like any other, until the next message sent in the workspace clears it, or the
file is refused again. A PDF that could not be made reads **the PDF could not be
made:** and why, and it is not tried again.

- **Waiting** means Hatch is retrying. Read **Slack said:**: it is nearly always
  a channel the app is not in, or a token that was revoked. Mend that, and the
  message goes out on the next try.
- **Dropped** means a message was unsent for a day and Hatch gave up on it. It
  is not sent later. Mend the cause, and the next change posts as usual.

### Not listening

**Listening**, in the **Connection** group of the workspace's card, says **Not
listening** in red, with when it **first failed**. Hatch tries again by itself,
so mend the cause and it turns to **Listening** without anything pressed. Three causes are usual:

- **The app-level token was revoked.** Slack said so: the sentence names the
  token. Make a new app-level token with the `connections:write` scope, and
  paste it into the box under **App token**.
- **Socket Mode was turned off in the app.** The sentence says so. Turn **Socket
  Mode** on in the app's settings in Slack. Hatch tries again within ten
  minutes.
- **The server cannot reach Slack.** There is no sentence from Slack, or it
  names a connection that failed. A firewall or a proxy is nearly always the
  cause. The connection goes out from Hatch to Slack and nothing comes in, so
  the server needs to reach Slack's address and nothing more.

If **App token** says **The app token cannot be read. Paste it again.**, it does not
draw a sentence from Slack: the token is stored but cannot be opened, and
pasting it again mends it.

When a workspace's connection keeps failing, [the goose](the-goose) opens a
finding after `Hatch__GooseChatListenMinutes` of failing: 60 by default, and
`0` turns it off. See [the goose](the-goose#chat-listen-failing). Unlike a
finding about failing sends, this one is posted to the rooms that take
problems belonging to no project, this workspace's own among them, since
sending still works when listening does not.

### When Slack is down

Hatch writes a message into a queue in the same step as the change that causes
it, so a change on the board never fails because Slack is slow or away. A
sender then delivers the queue, and what it does when Slack refuses is this:

- A message that fails waits and is tried again after 10 seconds, then after
  twice the wait each time, up to 10 minutes.
- A `429` from Slack holds the whole workspace for the time Slack names, since
  every room in it is throttled together.
- An app that is not in the channel is retried too, because adding the app to
  the channel mends it; the message goes out on the next try.
- A message still unsent after a day is dropped, and counted on `/chat` as
  **dropped**.

### Sends that keep failing

When sends to a workspace or room keep failing, [the goose](the-goose) opens a
finding after `Hatch__GooseChatSendMinutes` of failing: 60 by default, and `0`
turns it off. See [the goose](the-goose#chat-sends-failing). The finding is
not posted to the room or workspace it is about, since that room cannot hear it.

### The report did not arrive

A room's [scheduled progress report](#the-progress-report) did not come when it
should have. Look in this order:

1. **Does the room have a schedule, and when is it next due?** `GET
   /chat/report-schedules` gives the room's `schedule` and its `nextPostAt`. A
   `nextPostAt` in the past means the job has not run since: Hatch was down, or the
   job is failing. It posts once, when it runs.
2. **When was the last one sent?** The room's `lastPost` says. If it is recent and
   `nextPostAt` is ahead, the schedule did its job and the next is not yet due.
3. **Is a message waiting or dropped?** Read [Messages waiting or
   dropped](#messages-waiting-or-dropped). A report that Slack refused is tried
   again, and dropped after a day. The sentence after **Slack said:** says why,
   usually a channel the app is not in. A dropped report is not lost from the next
   one, which covers it.
4. **Does the room carry a project?** A room that carries none gets nothing, and its
   schedule moves on. Add a project to the room.
5. **Was there nothing to say?** Where no ambition was running in the room's
   projects and none finished in the period, no message is posted, and the
   schedule moves on. The next post covers the quiet period.
6. **Does the host know the time zone?** A schedule that names a zone the host does
   not know is skipped, with a warning in the log, and stays due. Set the schedule
   again with a zone the host knows.

### The flow report did not arrive

A [flow report](#the-flow-report) was posted and the room did not get it. Read
the answer first: `{ queued: false }` with a reason means nothing moved in the
room's projects in the last 48 hours and nothing is stuck, so nothing was sent.
Where it answered `{ queued: true }`, the report is an ordinary message: look for
it under **Waiting** and **Dropped** on the delivery line, and read **Slack
said:** as for any other ([Messages waiting or
dropped](#messages-waiting-or-dropped)). Each post is its own message. For a
room on a schedule, see [Post a flow report on a
schedule](#post-a-flow-report-on-a-schedule): the slot's own message is one per
room and time.

### The readiness post did not arrive

A [readiness post](#a-readiness-post) was asked for and the room did not get it.
Read the answer first. `{ queued: false }` with a reason means no project in the
room has an area to post: none has a readiness area, or every one was left out.
A `409` with `This room carries no project.` means add a project to the room.
Where it answered `{ queued: true }`, each project's post is an ordinary message:
look for it under **Waiting** and **Dropped** on the delivery line, and read
**Slack said:** as for any other ([Messages waiting or
dropped](#messages-waiting-or-dropped)). One still unsent after a day is dropped,
so post it again.

A post the room's schedule was to make did not come. Look in this order:

1. **When is it next due?** `GET /chat/readiness-schedules` gives the room's
   `schedule` and its `nextPostAt`. A `nextPostAt` in the past means the job has not
   run since: Hatch was down, or the job is failing. It posts once, when it runs.
   One in the future means the day has not come.
2. **Is a message waiting or dropped?** Look for it under **Waiting** and
   **Dropped** on the delivery line, and read **Slack said:** as for any other
   ([Messages waiting or dropped](#messages-waiting-or-dropped)). Usually it names a
   channel the app is not in.
3. **A dropped post is not lost.** The next one reads what moved from the last post
   that was sent, so it covers the days the dropped one would have.
4. **Does the room carry a project with an area to post?** A room that carries
   none, or leaves out every area, gets nothing, and its schedule moves on.
5. **Does the host know the time zone?** A schedule that names a zone the host does
   not know is skipped, with a warning in the log, and stays due. Set the schedule
   again with a zone the host knows.

## Change a token

Use **Replace token** under **Bot token** on the workspace's card: type the new
token into the box there and press the button. The token has to be for the same workspace. A
token for another one is refused, and the old token stays. Replacing the bot
token keeps the app token.

## What each message says

The sections below are the detail behind [the examples](#what-a-message-looks-like).

## Goose findings

When [the goose](the-goose) opens a finding, a room that has **Problems** on
and carries the finding's project gets a message with the finding's sentence
and the time the condition began. The message links to the issue the finding is
about, when it names one, and to the goose page. Without `HATCH_PUBLIC_URL` there
are no links.

The message is edited in place, never posted again. It changes only when the
finding's sentence changes, so a finding that stands unchanged for a day is one
message. When the condition ends and the finding closes, the message is edited
to start with **Ended:** and to say when it began and when it ended. A finding
that was open before a room was set up never gets an **Ended** edit in that
room, and neither does one that opened before Hatch could post findings.

A finding that names no project goes to rooms with **Problems that belong to no
project** on. A finding about failing sends is not posted to the room or the
workspace it is about, since that room cannot hear it.

## Goose and backup messages

Two problems belong to no project: [the goose](the-goose) having stopped, and
the backups needing a person. Both go to rooms with **Problems that belong to no
project** on, and to no other. A room with only **Problems** on hears findings
about its projects and none of these. A [runner failure](#runner-failure-messages)
goes to the same rooms.

The goose has stopped when its last sweep is older than three intervals, or,
with no sweep stored, when the server has been up that long. It is the same rule
the attention page uses. The message says **The goose has stopped** and **Since**
the time of the last sweep, or the time Hatch first saw it stopped when there was
never one. It links to the goose page. When the goose sweeps again, the message
is edited to start with **Ended:** and to say when it began and when it ended.

The backups need a person under the attention page's rules too: the last backup
failed, the folder cannot be read, or the newest copy is more than two days old.
The message says **The backups need a person** and why, and since when. If the
reason changes, say from a stale folder to a failed dump, the message is edited
with the new one. A backup problem ends only when a backup newer than the moment
the problem began exists. A failed attempt is remembered by one running copy of
Hatch alone, so another copy can look at the same folder and judge it healthy;
waiting for a newer backup keeps the message from ending and beginning again as
they disagree. When one exists, the message is edited to **Ended:**, with when it
began and when it ended.

Backups with no `Hatch__BackupPath` set are never posted. If the path is taken
away while a backup problem is standing, the problem is ended and the message is
left as it was, since there is nothing left to say about backups nobody asked for.

A goose that stops again, or backups that fail again, after one ended are a new
message, not an edit of the old one. Only one of each can stand at a time, even
with several copies of Hatch running.

Hatch checks both once every few seconds, as it sends messages. The limit is
plain: if the whole scheduler stops, the sender stops with it, and nothing inside
Hatch can say so. Watch the goose page, or something outside Hatch, for that.

## Runner failure messages

When a runner begins to fail at something, a room with **Problems that belong to
no project** on hears of it, in every workspace. A runner belongs to no project,
so a room with only **Problems** on hears of none. The switch says it also
carries the goose stopping, backups and runner failures.

Six kinds of failure post, each in the words `hatch runners` and the runner's
page use:

- **Cannot reach its forge**: the forge refused the runner's sign-in.
- **Cannot sign its commits**: commits are meant to be signed and git could not
  sign one.
- **Its agent is signed out**: the agent needs a person to sign it back in.
- **Its agent will not start.**
- **Paused by the board**: the board stood the runner down after several
  releases in a row, each after work that ended in error without spending a
  token, whatever outcome the runner sent.
- **Cannot install a dependency**: the runner's page names which one.

Running out of usage and the hourly token cap are not failures, and post nothing.

The message names the runner, says what it cannot do, and says since when. It
links to the runner's page, at `/runners/<name>`; without `HATCH_PUBLIC_URL` it
names the runner with no link:

```
mike-laptop: Cannot reach its forge
Since 2026-01-05 09:30 UTC
```

When a beat finds the failure gone, or the pause ends, the same message is
edited to start with **Ended:** and to say when it began and when it ended:

```
Ended: mike-laptop: Cannot reach its forge
Began 2026-01-05 09:30 UTC
Ended 2026-01-05 11:10 UTC
```

Each failure is one message, from when it begins to when it ends. A failure that
comes back is a new message. A runner that keeps reporting the same failure
changes nothing in the room, even when what the tool said changes.

The room's message leaves out the checkout, and it leaves out what the tool said. The
checkout's path can name a repository, and what `gh` said can name a host or an
account, and everyone in the channel reads what is posted there. The runner's
page shows both to whoever may read that runner. The person whose runner it is
is also told directly, and that message does carry both: see
[Direct messages](#direct-messages).

A runner that goes quiet does not edit its message. Nothing in Hatch ends a
failure for a runner that has stopped reporting, so the message keeps saying the
failure stands until the runner's next beat ends it. Hatch does not yet say that
a runner has gone quiet. A failure that was already open before Hatch could post
these is never posted, and its end is not either.

## Trunk build messages

When the build on the tip of a repository's trunk begins failing, a room that
has **Problems** on and carries any project that binds the repository gets a
message. It names the repository and the trunk, the first seven characters of
the commit, when the failure began, and each failed check as a link to its
build page. A check the forge gave no address for is named without a link. A
room hears of a failure once, however many of its projects bind the repository.

The message is edited in place while the failure changes: a new commit, or a
different set of failed checks, edits it. A trunk that is checked again with the
same commit and the same failures changes nothing. When the trunk passes, the
message is edited to **Trunk build passing again**, with when it began failing
and when it passed. A pass ends the message: a failure after that is a new
message, not an edit of the old one.

A trunk whose build is still running with a check already failed counts as
failing. A trunk that is still running with no check failed leaves the message
as it is, so a re-run does not end it early: the failure stands until the trunk
passes or fails again. A repository that no project binds is not posted
anywhere. A trunk that was already failing when Hatch learned to post these is
posted as a new failure the next time it is checked.

## Changelog messages in a room

A room with the **Changelog** switch on, and a project it carries, hears about
each issue of that project as it ships. The message says the issue's type, key
and title, for example **shipped 📘 story DEMO-12 Tickets in a human voice**, with
the key a link when [links are on](#links-in-messages). It shows the release
note under it when the issue has one.

- Only an issue with no parent is news, as in the changelog. A task or story
  closing under a parent posts nothing. Neither does a screening or a
  shaping, which the changelog leaves out.
- A task Hatch files to bring a changelog file current posts nothing when it
  closes.
- An import posts nothing. Issues that arrive already closed are history.
- An issue posts once. Reopening it and closing it again adds no second post,
  and edits nothing if its words are the same.
- When the release note changes after the post, the message is edited to carry
  it. A note changed on an issue that was never announced posts nothing, so
  writing a note on an old issue does not announce it.
- A room added later hears nothing about issues that closed before it was
  added, and gets no edit to them either.

Every way of closing an issue counts: a move on the board, an edit, a bulk
edit, a merge, a landing on the trunk, and making a column a done column. The
message is queued in the same save as the close, and sent after, as
[the sending section](#when-slack-is-down) describes.

## Links in messages

A message names its ticket. It links to the ticket only when Hatch knows the
address people open it at, which is `HATCH_PUBLIC_URL`. Without it, the Chat
screen says messages name the ticket with no link, and [what to do](#links-are-missing) is above.

## Cards for pasted ticket links

When somebody pastes a link to a ticket into a message, Hatch draws a card
under it, and everyone in the channel sees the ticket's title, type and column.
They see it whether or not they use Hatch.

- **Only a ticket that can be shown.** The ticket's project must be bound to the
  workspace, and its type one the board shows. A link to any other ticket, or to
  one that does not exist, gets no card and nothing is said.
- **A snapshot.** The card shows the ticket as it was when the link was pasted.
  Hatch does not update it afterwards, so a ticket that has since moved to
  another column still shows the old one.
- **The link must be one Hatch can read.** `HATCH_PUBLIC_URL` must name a
  domain, and the link must have its scheme, host and port and be
  `/issues/KEY`, as in `/issues/DEMO-12`. A query (`?tab=1`) or a `#` part is
  fine; a trailing slash or a sub-page such as `/edit` is not. A key in lower
  case is read as upper case. A link to another page, or another host, gets no
  card.
- **Up to 20 cards a message.** Where one message has more ticket links, the
  first 20 get cards.
- **Nothing is said where there is no card.** Hatch posts no message and files
  nothing.
- **Hatch's own messages get no cards.** Slack does not tell an app about links
  in what it posted itself, and the ticket is already named in them.
- **Another app's message too.** Slack sends no link event for a message an app
  posts, so Hatch reads the links in its text, blocks and attachments instead, in
  a channel the app is in, and asks Slack to draw the card under it. Where Slack
  will not attach a card, Hatch replies once in the message's thread instead.
  The reply has a line for each ticket: its type, its key as a link, its title
  and its column. A message gets its cards once, so hearing it twice makes one
  reply. An app that names tickets often gets a reply under each post. Hatch
  never replies to a link a person pasted, and any other refusal, such as a
  missing permission or a throttle, posts nothing. Hatch's own messages and
  edits are not read.

An app made before Hatch asked for `links:write` shows no cards. Add the
permission as [After an upgrade](#after-an-upgrade) says, and install the app
again.

## Your own emoji for the types

A changelog message names the issue's type with a standard emoji and the word,
`shipped 🔧 task`. A workspace can use emoji of its own instead: upload one per
type in Slack, named alike, such as `:issue-ambition:`, `:issue-epic:`,
`:issue-story:`, `:issue-task:`, `:issue-bug:`, `:issue-reflection:`,
`:issue-brainstorm:`, `:issue-screening:`, `:issue-shaping:` and `:issue-work:`. Then,
on the workspace's card on the Chat screen, under **Type emoji** in the **Messages** group,
type the name with `{type}` where the type goes, here `issue-{type}`, and save. The box says
**Not saved** beside it while it differs from what is saved, and **Saved** after **Save**. From then on its
messages read `shipped :issue-task:`, with no word, since hovering the emoji in
Slack shows its name. The reply to [a ticket filed from Slack](#file-a-ticket-from-slack)
uses them too, `created :issue-task:`, and a message that files one may name its
type with one. The same emoji is the reaction on the message that filed it, and a
name Slack does not know there falls back to the standard emoji. It changes when
the type does, from a [press on the reply](#correct-a-ticket-from-the-reply).
Adding one of them to a
message files it as a ticket of that type: see [With an emoji](#with-an-emoji).

The name is lower-case letters, numbers, hyphens and underscores, and colons
around it are taken off. Clear the box and save to go back to the standard emoji.
A type with no emoji uploaded under the name shows as the name in colons, so
upload one for every type. The setting is the workspace's: each workspace Hatch
is connected to chooses its own.

## Questions in a room

Asking a question - from a comment, or from a check that has failed twice in a
row - posts one message to each **Questions** room bound to the issue's
project. It names the ticket, the question itself and what its level means in
words, and links to the ticket and to the Ballot. Its options are buttons, or a
numbered list where the workspace has no app-level token, with the recommended
one marked (a question asked in prose shows no options).

Answering, overturning or changing the level edits that same message rather
than posting a new one. An answered message shows the latest answer alone, not
a history of earlier ones, and who gave it - unless every answer so far is a
key's, in which case it says a program answered rather than naming one. An
answered message carries a ✅ reaction, and one whose answer is overturned has
it taken off. A level change updates the message's level line alone.

The reaction needs the bot scope `reactions:write`, which the manifest on the
Chat screen asks for. An app made from an earlier manifest does not have it:
add it as [After an upgrade](#after-an-upgrade) says and install the app again.
Until then the message is still edited, with no ✅.

A long question is cut to fit Slack's own limit, the same as any message, and
its links are always kept.

### The question's clock

A question on `hold` may [settle by
itself](questions-and-decisions#when-a-question-waits-too-long) once it has
waited long enough. Its message says so in one line:

`Goes ahead on "per-node" at 14:20 UTC. Easy to undo.`

The line ends **Hard to undo.** where the question was graded so. Where the
recommendation needs a person and another option goes on without one, it names
that option:

`Goes ahead on "skip" at 14:20 UTC, since the recommendation needs a person. Easy to undo.`

The time carries its date where it falls on another day than the one the question
was asked. It never says how long is left, so the message is not edited as time
passes.

Where the question never settles, the line says why, in the words the Ballot
uses:

- **A person set its level, so it waits for you.**
- **No wait is set, so it waits for you.**
- **Nothing is recommended, so it waits for you.**
- **The recommendation needs a person, so it waits for you.**
- **The ticket is flagged dangerous, so it waits for you.**
- **Nobody said how hard it is to undo, so it waits for you.**
- **The clock is stopped. It waits for you.**
- **The clock is stopped because the ticket is parked.**

While the question will settle, a **Stop the clock** button follows the option
buttons. Pressing it stops the clock as you, the same as in Hatch, and edits the
message: it then reads that the clock is stopped, and has no such button. A
stopped clock is not started again. With no app-level token there is no button,
and the line stands alone.

[Parking the ticket](questions-and-decisions#while-the-ticket-is-parked) stops the
clock: the message then says so, names no time and has no button. When the ticket
comes back it names the new time.

Once a minute, while the project has a clock, the board reads the line of each open
question again and edits the message where it reads differently. So parking a ticket,
bringing it back, flagging it dangerous or changing the project's waits reaches the
message within a few minutes. A project whose clock is cleared is no longer read, and
its messages keep the line they had.

### Who may press

A button, in a room, in a [stuck ticket's direct message](#a-stuck-ticket) or in
the message [about an away owner](#while-you-are-away),
answers the question as the person who pressed it, so the person needs
two things: a confirmed link between their Slack account and their Hatch
account (see [Link your Slack account](#link-your-slack-account)), and a Hatch
account that can see the issue's project. Anyone else in the room can see the
buttons and press them, and gets a reply saying why it did not work: see
[When a press is refused](#when-a-press-is-refused) for each one.

**Stop the clock** asks the same two things, and the ticket's history names the
person who pressed as the one who stopped it.

One question does more than record the answer. When the board asks whether a
ticket should become human work (see [the board's own
question](questions-and-decisions#the-boards-own-question)), pressing **Make it
human work** sets the ticket's human work, as the person who pressed, and the
press's reply says so. That needs a Hatch account that may set human work. A
press by one that may not still answers the question, sets nothing, and gets a
reply saying so. **Leave it to runners** changes nothing but the hold.

A message sent before its workspace held an app-level token has no buttons.
Setting the token sends nothing again. The message gains its buttons the next
time it is edited, which a change of its question's level does.

Here is a stalled ticket:

```
Resume HA-14, or take it off the board.
It waits for a person.
Holds 2 tickets, about 3 minutes
HA-14 is stalled: The merge conflicts with main.
HA-14
[Try again]  [Make it human work]  [Later]
```

### When a press is refused

A press that answers the question, or stops its clock, gets no reply, and nor
does a second press on a clock already stopped. A press that does neither gets one reply, in words that say why, and only the person who
pressed can see it. It does not change the question's message, and nothing in
the channel shows it. Each reply is below, headed by its title, then what it
means and what to do.

**Stop the clock** shares them: no link, a project you cannot see, a question
[set aside and asked again](questions-and-decisions#where-the-answer-lives-afterwards)
(**Not decided now. Asked again on `AER-40`**), a question already answered, a question the board has already settled (**The work already
went ahead on this question**), and a message Hatch did not send. It picks no
option, so a missing option never refuses it.

A reply is not sent again if it fails. Slack may have refused it, or been out of
reach. Nothing is queued, no finding opens, and the press's answer, if it made
one, stands. If you see no reply, answer from the ticket or the
[Ballot](questions-and-decisions#looking-back) instead.

- **Link your Slack account to answer from here.** Hatch does not know which
  person you are in this workspace, so it will not answer as you. Link your
  account in **Settings**, as in [Link your Slack account](#link-your-slack-account),
  then press the button again. The reply links to Settings where Hatch has a
  public address, and names it where it has none.
- **You may not do this.** **Try again**, **Make it human work** and **File a bug** need the User
  role, and yours has changed since the item was sent.
- **Your Hatch account cannot see this project.** Ask an admin to add you to it,
  then press the button again. The reply names no ticket, project or question,
  because you cannot see them.
- **Not decided now. Asked again on `AER-40`.** The question was
  [set aside](questions-and-decisions#where-the-answer-lives-afterwards), so
  there is nothing to answer here. The reply links to the ticket it is asked on
  now. Where you may not see that ticket, it says **Asked again on another
  ticket** and links to the one you pressed about.
- **This question already has an answer.** It says who answered and with what,
  the same way the question's message does: a program is not named. Nothing is
  needed. To change the answer, use the ticket or the Ballot.
- **The work already went ahead on this question.** The ticket closed, or the
  board settled the question, before anybody answered. An answer now would overturn that
  decision, so the button does not make it. Open the **Ballot** to keep the
  decision or overturn it.
- **This button no longer works.** The message is not one Hatch sent, or the
  option is no longer on the question. Hatch cannot act on it. Answer the
  question from Hatch. The reply links to the ticket where Hatch has found one,
  and to the Ballot where it has not.

## Proposals from the Chief of Staiff

When [the Chief of Staiff](the-chief-of-staiff#what-happens-to-a-proposal) proposes
something to a person, it comes to them as a direct message. It needs a confirmed
[link](#link-your-slack-account) in a workspace the ticket's project is bound to,
with **Stuck tickets** on, and the app-level token that makes buttons work. The
person it is for is the project's only live owner; where a project has none, or
several, a proposal has no person and waits on the Chief of Staiff page alone.

An open proposal reads, in this order:

- The action's sentence, with the ticket's key a link: *Set HA-12, "Title", as human work*.
  A proposal about no ticket has none: a runner's links to the runner's page, a finding's to
  the Goose page, and a project's to nothing, and where buttons cannot go the line points at
  Hatch instead of the ticket.
- Why, in the Chief of Staiff's own words, cut to two sentences.
- Two buttons: the action's own words (for human work, **Set as human work**) and **No**. The
  [other kinds](the-chief-of-staiff#the-kinds) are **Move the card**, **Start the ambition**,
  **Set the project's level**, **Lift the pause** and **File a bug**, and a start's sentence says
  what starting it means.

Where the workspace has no app-level token the buttons are replaced by a line
pointing at the ticket, and the proposal is answered there.

```
Set HA-12, "Rank weighting", as human work
It has waited on a person for a week. Nobody has answered.
[Set as human work]  [No]
```

The three kinds that are not about a ticket read the same way, each with its own button:

- *Pause project AER, "Aer"* with **Set the project's level** and **No**.
- *Lift the board's pause on Alpha, session 12* with **Lift the pause** and **No**.
- *File a bug for "Merge train standing behind AER-9" in AER* with **File a bug** and **No**.

### Where it goes

The first message about a ticket to a person is that ticket's thread, and later news
about the ticket to that person is a reply in it, whichever came first. A proposal, the
report of what the part did alone and a [stuck ticket](#a-stuck-ticket)'s message are each
a reply in the thread of the first message about that ticket to that person, where there
is one. With none, the message is the thread's first. A proposal is never the stuck
ticket's message: a ticket told here is still told there, once, as a reply where a
proposal came first.

What the Chief of Staiff *says* about a ticket is a reply in the same thread: the
ticket's first message to that person. It is told once. With no
thread it goes nowhere but the page, and it never opens a message. A saying not about a
ticket is only on the page.

A proposal for nobody, or for a person with no link to send to, sends nothing. It
waits on the page, and is not sent as a new message later, even once somebody links.
The page lists every open proposal, with the same button and **No**, whoever it was sent to,
and what the part did alone in the last 30 days with **Undo**: see
[What it may do](the-chief-of-staiff#the-page). A press there and a press here are the same
press, and the message is edited to match either.

### What a press does

A press does the thing as **you**, the person who pressed, by your confirmed link in
that workspace. The message is then edited in place to say what came of it, and the
buttons go:

- **Done by Ann at 2026-12-24 12:00 UTC.** You pressed the action's button.
- **Ann said no at 2026-12-24 12:00 UTC.** The same kind is not proposed on the ticket
  while it stays in its column.
- **Ran out after three days with no answer.**
- **Not done: ...** The ticket changed - it moved column, what the kind would change did,
  or it already was as asked - so nothing was done. The sentence says which.

A message ends in one of these however the proposal ended: a press on the page or in the
API edits it too, and so does the three days running out. A message is edited for a week
after, and an edit Slack refuses is not sent as a new message.

If you may not do it (it takes the User role and the ticket's project in your scope, and for a
start into a protected column an owner or approver), a reply only you see says so, and the buttons
stay. Where a rule of the board refuses the change, a reply only you see says which, and the buttons
stay. If Hatch does not know who you are, the reply tells you to
[link your account](#link-your-slack-account). A press on a message that is not this proposal's
own, or by a member it was not sent to, is ignored.

### What it did alone

Where an admin has set a kind to `do-and-report` or `do`, the Chief of Staiff does it
without asking. Only `do-and-report` tells the admin who set the level: in one message,
saying what was done and when, with one button: **Undo**. It is a reply where the admin was
already told about the ticket, and a message of its own where not. At `do` it sends
nothing; what it did is on the part's page, with **Undo**. The level that counts is the one
the part acted at, so changing it later does not tell, or silence, what was already done.

```
Set HA-12, "Rank weighting", as human work
It has waited on a person for a week.
Done on its own at 2026-12-24 12:00 UTC. Undo puts it back.
[Undo]
```

A press of **Undo** puts it back as you, where the ticket is still as the Chief of Staiff left it,
and the message is edited to say **Put back by Ada at ...**. Where it could not be put back,
the message says why - **Not put back: its human work is ... now, not what the part set** - and the
buttons go. Do it from the ticket instead.

## Link your Slack account

Any signed-in person can tell Hatch which Slack member they are, in each
workspace. This is on **Settings**, at `/settings`, in the **Slack accounts**
section after **Home screen**. It is drawn only where a workspace is connected,
and a key never reads or writes it.

Each workspace is one row, with its name, where your link stands, and a button:

- **Not linked** offers **Link**.
- **Waiting** says which Slack member a message went to, and offers **Link**
  again, which sends a new message. A link that was not opened in a day reads
  **ran out** and offers **Link** the same way.
- **Linked as** a name offers **Unlink**. Unlinking asks first, and removes
  only what Hatch holds. Nothing in Slack is touched.

A linked row also carries a **Runner failures** switch, on by default. Turning
it off stops a new direct message for a failure that opens afterwards; a
message already sent still gets edited when that failure ends. See
[Direct messages](#direct-messages). A line under the row says what Slack last
said when it refused to send to this link, and it goes once a send works.

Beside it is a **Stuck tickets** switch, also on by default, for links made
before it existed too. Off, Hatch treats that link as having nowhere to take a
direct message about a stuck ticket, so the ticket goes to the project's
blockers channel instead, by the same rules as for any other project, with you
still tagged there. Each switch saves on its own and leaves the other alone.
Hatch reads it when a ticket is about to be told: turning it off takes back
nothing already sent, which is still edited as its ticket changes, and turning
it on sends nothing about a ticket already told. See [A stuck ticket](#a-stuck-ticket).

A linked row of a person with two or more runners also has a menu, **Runner for
Slack conversations**: **Ask me each time**, or one of your runners by name with
its state (`idle`, `working` or `off`). It is the runner you choose to answer
your conversations with Hatch in this workspace, kept on this link, so two
workspaces are chosen separately. With one runner there is nothing to choose and
no menu is drawn. The choice is stored under the runner's key, so renaming a
runner keeps it; a runner whose key is revoked, or that is no longer yours,
reads as **Ask me each time**. For now the menu only stores the choice: no
Slack conversation follows it yet.

An admin can remove anybody's link on **Manage → Users**, in the **Slack**
column of that person's row. Removing a person removes their links too.
[People, roles and keys](people-roles-and-keys) has the page.

### How a member is offered

**Link** first asks which Slack member has an email you have signed in to Hatch
with. If one does, it is shown by name, with **Link as** that member, or **Pick
someone else**. If none does, or you pick someone else, a list of the
workspace's members opens. It is read once, when the list opens, and typing
filters it as you go, on name and display name, whatever the case. A row shows a
name and display name only, never an email. Where there is no sign-in at all,
Hatch has no email to match, so nobody is offered and the list opens at once.

### What the message says

Choosing a member sends that member one direct message from Hatch, titled
**Link your Slack account to Hatch**. It says who asked to link the account,
tells anyone who did not ask to ignore it, and carries a **Confirm the link**
link back to Settings. The link is good for a day. Open it while signed in to
Hatch, and the page confirms it, says **Linked as** the member above the section,
and takes the secret out of the address, so going back does not use it again.
Open it signed out and Hatch asks you to sign in first, then brings you back to
it.

### When it is refused

- **Hatch has no address to send.** `HATCH_PUBLIC_URL` is not set, so a message
  could not carry a link. The section says so and shows no **Link** button. See
  [Links are missing](#links-are-missing).
- **Five an hour.** Hatch sends at most five of these messages an hour for one
  person. Try again later.
- **Linked already, or held by somebody else.** If you are already linked in
  that workspace, unlink first. If that member is linked to somebody else, an
  admin can remove their link. The sentence on screen says which.
- **Slack refused.** The sentence is Slack's own, for instance that the app may
  not message that member. Nothing is stored, so nothing is left waiting.
- **The link was used, replaced or ran out.** A newer **Link** replaces an older
  message's link, and each works once. Press **Link** again for a new message.
- **The link belongs to somebody else's request.** It was sent for another
  person's request, so it did nothing here and your own link is as it was.
- **That workspace is not one you can see.** Reload the list.

## Direct messages

A direct message goes to one person, through the Slack link they confirmed (see
[Link your Slack account](#link-your-slack-account)). A link still waiting for
its confirmation is sent nothing but its own confirmation message. A link that
is removed, or whose workspace is, takes the messages queued for it with it.
Three things are sent this way: a failing runner, a ticket that has been
stuck, and a question whose owners are all [away](#while-you-are-away). The link
has two switches, **Runner failures** and **Stuck tickets**. A link with the
second one off is not a place a stuck ticket or such a question is sent directly.
While you are [away](#while-you-are-away), Hatch starts no direct message to you
that can wait.

### A failing runner

When a runner begins to fail, the person it belongs to is told in Slack, in
every workspace where they have a confirmed link.

A reply to that message, in its thread, [starts a conversation](#in-a-direct-message)
about it with one of the person's own runners.

- **Who.** While sign-in is on, the person whose key the runner uses. A runner
  with no owner tells nobody. With sign-in off there is no owner to ask, so every
  confirmed link with the switch on is told of every runner's failures.
- **Which failures.** The same five kinds as in a room, in the same words. See
  [Runner failure messages](#runner-failure-messages).
- **A person who is away.** A failure that begins while the person is
  [away](#while-you-are-away) is not sent to them, then or later. With sign-in on
  that means nobody is told directly. The rooms hear it as usual.
- **A person who is gone.** A link whose person Hatch no longer lists is removed
  the next time a failure meets it, with its messages.

Each link has a **runner failures** switch, on by default. Hatch reads it once,
when a failure begins: switched off, that failure is never sent to you; switched
off later, the message already sent still gets its edits, so it is not left
saying the failure stands. A link confirmed after a failure began is told
nothing of it. A link's switch is set with
[`PUT /api/me/chat/links/{id}`](api-reference).

The message is the person's own, so unlike the room's it says where and what
the tool said. It is titled as the room's is, and carries the advice the
runner's page gives, the checkout, the tool's own words when there are any, and
since when, with a link to the runner's page:

```
mike-laptop: Cannot reach its forge
Sign gh in on that machine.
Checkout: /home/mike/work/hatch
The tool said: gh said: token expired
Since 2026-01-05 09:30 UTC
```

The advice for each kind is what the runner's page says: **Cannot reach its
forge**, sign `gh` in on that machine; **Cannot sign its commits**, fix signing
there or allow unsigned commits on the project; **Its agent is signed out**, sign
the agent in; **Its agent will not start**, read what the agent said on the
runner's page; **Paused by the board**, read why on the runner's page, where the
pause can be lifted.

When what the tool said changes, the message is edited to say the new words.
When the failure ends it is edited to start with **Ended:**, drops the advice,
and says when it began and when it ended:

```
Ended: mike-laptop: Cannot reach its forge
Checkout: /home/mike/work/hatch
The tool said: gh said: token expired
Began 2026-01-05 09:30 UTC
Ended 2026-01-05 11:10 UTC
```

### A stuck ticket

When a ticket has been stuck for the goose's bound (an hour, unless
`Hatch__GooseStuckMinutes` says otherwise), it is told once: in a direct message
to the project's only owner, or else in the project's blockers channel. A ticket
in the board's first column is never told, since it is still being written.

- **Direct.** The one person with the role `owner` on the project who is still in
  Hatch, when they have a confirmed link in a workspace the project is bound to
  with the **Stuck tickets** switch on. A link with it off counts as no link
  at all. With two such links, the oldest is used, so one off and one on uses the
  one on. An approver does not count. The channel hears nothing of that ticket.
  An only owner who is [away](#while-you-are-away) is not messaged: the ticket is
  posted in the channel instead.
- **The channel.** Every other ticket is posted in the project's
  [blockers channel](#set-up-a-blockers-channel): a project with several owners,
  none, or one who has not linked Slack or has turned **Stuck tickets** off on
  every link. An owner with the switch off is still tagged in the post, since
  the switch is about direct messages and the channel is how the ticket finds
  them. With no blockers channel, nothing is sent and nothing is remembered.
  An owner who links later is not told
  directly of a ticket the channel has already heard.
- **Who is named.** Every owner still in Hatch. One with a confirmed link in the
  channel's workspace is tagged; any other is named in plain text. An owner who is
  [away](#while-you-are-away) is named with the date, such as *Grace Hopper (away
  until 2026-01-09 09:00 UTC)*, and is never tagged, since a tag notifies them.
  With no owner the line is left out. Approvers are not named. More than ten owners show ten,
  then how many more.
- **Once.** Each ticket is told once, ever, in one of the two places. It is not
  told again when it sticks again, for a second reason, or for a new owner.
  The one message is then edited to stay true.

The direct message is the ticket's one message to that person. It is built from
the ticket's item in the waiting list (`GET /api/waiting`): what to do, every
reason the ticket waits, since when, and how many tickets it holds and frees. A
goose finding on the ticket and an open question on it are both reasons.

```
DEMO-12 The export page will not load
Pick an option for the question on DEMO-12.
Should the export keep the old column order?
1 unanswered question - it is waiting on a person, not on an agent
Since 2026-01-05 09:30 UTC
Holds 3 tickets, frees 2
Answer in Hatch
```

An open question with options shows its buttons under the message, the
recommended one first. A press answers it as the person, on the terms under
[Who may press](#who-may-press). With several such questions, the buttons are the
oldest one's, and the next gets them once that one is answered. Where the
question says more than the reason line does, the message carries it in full. In
a workspace with no app-level token the options are a numbered list instead.

- **It is edited when a reason is added or goes**, within a minute, by the same
  sweep that watches for stuck tickets. An answer given anywhere takes the
  buttons off the same way. A sweep that changes nothing edits nothing, and
  Slack makes no sound for an edit.
- **It says when the wait ends.** When nothing about the ticket waits on a
  person, the reasons and buttons go and one line says how it ended and when:

  ```
  DEMO-12 The export page will not load
  Ended: answered by Sam at 2026-01-05 11:10 UTC.
  ```

  It can also read *moved to Done by Sam*, or *nothing waits on a person now*.
  If the ticket waits again, the same message is edited back.
- **Who it is left alone for.** A person who has left Hatch, or can no longer
  see the project, gets no edit, since an edit carries the ticket's words. A
  message Slack will not let Hatch edit is tried again and then given up on; it
  is never sent as a new one.
- **A ticket the waiting list leaves out**, such as one stuck only for a look
  back, is still told: the message gives the stuck check's reason and since
  when, and the next sweep ends it.

The channel post says the ticket is stuck, the queue's sentence for why, since
when and who owns the project:

```
DEMO-12 is stuck: The export page will not load
1 unanswered question - it is waiting on a person, not on an agent
Since 2026-01-05 09:30 UTC
Owners: @ada, Grace Hopper
```

It keeps those words while the ticket waits, and has no list of reasons and no
buttons. When the wait ends it gains the same *Ended:* line, and loses it if the
ticket waits again.

The key links to the ticket; with no public address set, the message has no
link. In the post, the second line is the sentence the queue gives for the
ticket. For a step no live runner can take, it says that, then why each runner
cannot. *Since* is when the goose first saw the ticket stuck; in the direct
message it is when the wait the list puts first began. A title or a name is sent
as plain text, so `<@U123>`, `<!channel>` and `&` show as typed and ping nobody.

A message sent before Hatch kept these current is left as it was, and its ticket
is not told again. `Hatch__GooseStuckMinutes` at `0` sends nothing and edits
nothing.

### While you are away

A person who has set an [away date](people-roles-and-keys#away) is sent nothing
directly that can wait. A message already in their direct messages is still
edited to stay true, and Slack makes no sound for an edit. A reply to something
they did in Slack still reaches them.

- **A stuck ticket** whose only owner is away is posted once in the blockers
  channel, which names them as away and does not tag them. See
  [A stuck ticket](#a-stuck-ticket). With no blockers channel, nothing is sent,
  and a ticket still stuck when they are back is told to them then.
- **A failing runner** of theirs is sent to nobody. See
  [A failing runner](#a-failing-runner).
- **A question** on a project whose owners are all away goes to somebody else, as
  below.

**The question message.** Once a minute Hatch looks for a question that still
holds on a project whose owners are all away: unanswered, at `hold` or `build`,
on a ticket that is not finished, set aside or paused. It sends each one once, as
a direct message with its buttons, to one approver on the project. That is an
approver who is not away, can see the project, and has a confirmed link with
**Stuck tickets** on in a workspace the project is bound to. With several, the
oldest link wins. A press answers in the name of the person who pressed.

```
❓ DEMO-12 The export page will not load
Should the export keep the old column order?
Grace Hopper is away until 2026-01-09 09:00 UTC, so this comes to you.
⏸️ This ticket is paused until someone answers. · Answer in Hatch
[Keep it (recommended)]  [Change it]
```

The message is edited when the question is answered or moves to another level,
within a minute.

- **A question the clock will settle** is [left to the
  clock](questions-and-decisions#when-a-question-waits-too-long), unless its work
  is at emergency priority.
- **With no approver to send it to**, it waits on the Ballot, and Hatch looks
  again each minute.
- **Emergency work** with no approver to send it to goes to an away owner, once,
  through a link with **Stuck tickets** on. This is the one thing that reaches a
  person who is away:

  ```
  You are away until 2026-01-09 09:00 UTC. This holds emergency work and nobody else can be sent it.
  ```

**What is held.** Hatch records each message it did not send because its person
was away, once for each person and subject.

**On return.** Once a minute Hatch looks for a stretch of being away that has
ended: the time passed, or the person cleared it early. It sends one direct
message to their oldest confirmed link, with three parts, each at most 20
lines and then how many more with a link to the Ballot:

- **Decided without you.** Each question on a project they own that settled by
  the clock, or was answered by a session or by somebody else, while they were
  away. Each line says what it went ahead on and who decided, and links to the
  ticket.
- **Landed.** Each ticket on those projects that reached a terminal column
  through a merge or a landing on the trunk while they were away.
- **Still waits.** Each question still holding, each stuck ticket, and each
  failing runner of theirs that has not ended.

```
While you were away

Decided without you
DEMO-12 The export page will not load - went ahead on "Keep it", the question clock decided.

Landed
DEMO-9 Faster search landed.

Still waits
DEMO-14 Answer the question on DEMO-14.
Fix the runner ada-laptop.

[Keep all]
```

**Keep all** answers every listed decision that is still open to a press - a
look back, not yet overturned - with what it went ahead on, in the person's
own name, the way pressing Keep on one does. A decision somebody else already
answered is listed but not kept; one overturned before the press is left
alone. The message is edited afterward to say how many were kept.

Nothing is sent where nothing happened while they were away, or where the
person has no confirmed link.

### When Slack refuses a direct message

A refusal is the member's, so it is written on the link and nowhere else: the
workspace's and the room's own failing signs are left alone, and no goose finding
opens for it. Hatch tries again on the same back-off as any message, and the
message is dropped after a day. A send clears the refusal. A token Slack no longer
accepts, a throttle and an outage are the workspace's, as for any message.

## A few minutes in Slack

Tell Hatch how long you have, in a direct message to the app, and it gives you
what waits on you one item at a time. You finish each with a button. It uses no
model: code reads your message, and code picks each item.

You need a confirmed link between your Slack account and your Hatch account (see
[Link your Slack account](#link-your-slack-account)). You do not need a runner.
The workspace needs an app-level token, because without one Slack sends Hatch no
button presses: see [With no app-level token](#with-no-app-level-token).

### Starting a run

Send a message that says only how long you have, from 1 to 120 minutes:

- `I have five minutes`
- `10 min`
- `got an hour?`
- `half an hour`, `a quarter of an hour`, `forty-five minutes`, `2 hours`

The whole message has to be the time. A message that says more goes where it
always went, so `I have five minutes of downtime on the login page` files a
ticket as it did before. So does a time outside 1 to 120 minutes, such as `500
minutes`.

The run lives in the thread of your message. Telling Hatch how long you have
again starts a new run and ends the old one, with its last message in its own
thread. Slack sometimes sends one message twice; that starts one run.

### An item

Each item is one message in the thread, and the first one comes at once, with no
summary before it. It says:

- what to do, as the first line;
- why it waits;
- what it holds, such as `Holds 7 tickets, about 1 minute`;
- a link to the ticket;
- what you need to read before you press, and the buttons.

Every item has **Later**, which passes over that item for the rest of the run.
It also passes over the rest of that ticket's items of the same kind.

The next item is the highest in your own list that fits the time left and that a
button can finish. Your own list is what you can clear, in the projects you can
see: the same as the waiting list with `for=me`, kept to your projects.

A run gives out eight kinds of item. Every other kind of waiting is not given out
yet, and is counted in the last message. Human work is given out only once it
is ready - not paused, its own start date not ahead, nothing open it waits on
- and joins the run on the next read once it is.

| What waits | Buttons | What a press does |
| --- | --- | --- |
| A question with options | One for each option, the recommended one first and green | Answers the question |
| A question with no options | None: you reply in the thread | Nothing from a button; a reply is sent as the answer with **Send as my answer** ([Replying in a run](#replying-in-a-run)) |
| A review | **Approve**, and a link button to the pull request | Moves the ticket on from the review column |
| A finished ticket | **Close** | Moves the ticket into the done column to its right |
| Human work, once ready | **Done**, or one **Done** for each ticket where several are done in one sitting | Moves the ticket into the done column, as **Close** does |
| An ambition | **Start it** | Moves the ticket into the implementation column |
| A stalled ticket | **Try again**, and **Make it human work** | **Try again** resumes the ticket, as **Resume now** does on its page. **Make it human work** sets its human work to `human`; the stall mark stays |
| A goose finding | **File a bug** | Files a bug for the finding, in its project, as **File a bug** does on the attention panel |

A button's label is cut to fit, so the options of a question are written out in
full above the buttons. A ticket with a second question gives it as the next item.

A press does what the page does, as you: the answer is on the ticket in your
name, marked as given in Slack, and Hatch checks what the page would check. Then
the item's message is edited to say what was done, and the next item is sent. An
item somebody else cleared first says so, and the next one follows.

**Try again**, **Make it human work** and **File a bug** each run the write the page makes, as you, and need the
role the page needs: User or above. Anybody below it is given none of the three. A stalled ticket somebody
resumed first, or a finding somebody filed a bug for first, is cleared with a line saying so, and the next item
follows. A finding that names no project is not given out, since a button cannot ask which project the bug is for:
file it from the attention panel. A finding with no ticket is given and filed the same way.

A button that moves a ticket runs the same move as dragging the card on the
board, as you, with the same refusals: a column that is full refuses it, and
nothing moves. Nothing is overridden from Slack. A ticket somebody moved since the
item was sent is left where it is, and the item says so.

An item is given only to a person who may make its move. Where the column after
review is protected, that is an owner or approver of the project, so anybody else
is not given the review. A review is also given only where the ticket has a pull
request, so there is something to read; the link button opens it and does nothing
else. If your role changes after the message was sent, the press is refused and
nothing moves.

Here is a review:

```
Review the pull request for HA-12.
It waits for a person.
Holds 3 tickets, about 10 minutes
Moves HA-12 from In Review into Approved.
HA-12
[Approve]  [Pull request]  [Later]
```

### Replying in a run

You can answer in words. Reply in the run's thread about the item it just sent, and
Hatch quotes your words back in one message with the ticket's key and a button,
**Send as my answer**. Where one of your runners can answer, there is a second,
**Ask about it** ([Asking about an item](#asking-about-an-item)). Nothing is written to the
ticket until you press one. A question with no options is given out this way: it has no
buttons of its own, only the line "Reply in this thread with your answer."

The reply is about the last item the run sent that can still be pressed. What the
button does depends on that item:

- **A question**, with options or without: your words are written word for word as
  your answer, on the ticket in your name, marked as given in Slack. The item is
  finished and the next is sent. A question somebody answered first is left as it
  is, and the item says so.
- **Human work**: your words are written as a plain comment on the ticket, in your
  name. The item's own message and its **Done** button are unchanged, and the run
  does not go on. Done stays that button's job.
- **Any other kind** (a review, a finished ticket, an ambition, a stalled ticket, a
  goose finding): the same plain comment, and the item is passed over as **Later**
  passes it. Nothing else on the ticket changes.

The button works once, and only for you: a press from anybody else changes nothing
and says why. Hatch checks you still see the ticket's project when you press.

If you reply twice, the second reply replaces the words in the open offer, so the
button sends what is quoted. Slack sending one reply twice gives one offer. The
offer quotes the first 600 characters; the whole reply is what is sent.

Three cases get a line saying why there is no button, and write nothing: human
work grouped over several tickets, since a reply cannot say which one it is for; an
item that names no ticket; and a reply longer than one comment holds, which is
100,000 characters. Say those on the ticket in Hatch. Hatch asks no model about a
reply: code reads it, and it is yours until you press.

#### Asking about an item

Sometimes the item is not something you can answer yet. **Ask about it** puts the
item to your own runner instead, without leaving the thread. It is there only where
you have a runner that can answer. Where you have none, the offer has **Send as my
answer** alone and a line saying why: the same words as [a direct message with no
runner](#in-a-direct-message).

Pressing it starts one conversation on your runner, in the run's thread. The runner is
given the item's words, then what you typed. The item's own message, its buttons and
its state do not change, and the offer is edited to say who is being asked. Where
several of your runners can answer and none is chosen, Hatch tells you to choose one in
Settings and changes nothing. A run has no runner picker. An item sent before Hatch kept its
words is asked about with your words alone.

The runner's answer comes back in the thread, and a reply in the thread carries on with
the same runner. No second offer appears while it is open. A comment the runner writes on
a ticket reads *Nimbus, for Ada*: the runner, and you.

Say `next` to move on. It passes the item over as **Later** does, ends the conversation's
hold on the thread, and sends the next item, which can be asked about in turn. `next` said
before anyone asked is an ordinary reply, and is offered back as one. A **Done** or
**Later** press, or a reply sent as your answer, also lets the conversation go. A turn still
running goes on writing its comments, stamped as before, but is no longer shown in Slack.

The time your runner takes to answer is not taken from your minutes. It is counted from
when your words are sent to the runner, so a runner that is busy is not your time
either, up to when its answer ends. A turn that fails, is stopped or is cut off counts up
to when it ended. Two turns waiting at once count once. Moving on before the answer
arrives gives back the wait so far and nothing after it. Your own time spent reading and
typing still counts.

```
You:     Which approach, the first or the second?
Hatch:   Send this on HA-12?
         > Which approach, the first or the second?
         [Send as my answer]  [Ask about it]
You:     (presses Ask about it)
Hatch:   Asking Nimbus.
Nimbus:  The first keeps the old name, which three tickets still use...
You:     And what does the second cost?
Nimbus:  About a day, and it renames the field...
You:     next
Hatch:   (the next item)
```

### Ending a run

A run ends when:

- the time is up;
- nothing left fits the time, or no button can finish what is left;
- nothing waits on you;
- you say `stop`, `stop it`, `that's all` or `enough`, in the thread or on its
  own while a run has time left.

The last message says what was done, what that freed, and what still waits:

```
3 done, 11 tickets can move. 6 still wait on you.
That is the time you had.
The Ballot
```

Nothing watches the clock. The time is judged when Hatch would send an item,
which is when you start and when you press. A run you walk away from stays open
until you press, start another or say `stop`. Each item's buttons work for a
day. A press after the run has ended still does the thing, and edits the message,
and sends nothing new.

A run you asked your runner about is judged with that wait added, when you move on. A
`stop` on its own still finds it while the runner is answering, even past the minutes
you first gave.

### A sample thread

```
You:    I have five minutes
Hatch:  Pick an option for the question on HA-12.
        Which weighting should the rank use?
        Holds 1 ticket, about 1 minute
        1. leaf-weighted (recommended)
        2. child-weighted
        [leaf-weighted (recommended)]  [child-weighted]  [Later]

        (you press leaf-weighted, and Hatch edits the message)
Hatch:  ✅ Picked "leaf-weighted" on HA-12.

Hatch:  Pick an option for the question on HA-15.
        Keep the old column?
        Holds 3 tickets, about 1 minute
        1. keep (recommended)
        2. drop
        [keep (recommended)]  [drop]  [Later]

        (you press Later)
Hatch:  ⏭️ Left for later.

You:    stop
Hatch:  1 done, 1 ticket can move. 4 still wait on you.
        Stopped, as you asked.
        The Ballot
```

### When a press is refused

A press that does nothing gets one reply, in words that say why, and only the
person who pressed can see it. Nothing changes.

- **Link your Slack account to do this from here.** Hatch does not know which
  person you are in this workspace. Link your account in **Settings**, then press
  again.
- **This run is not yours.** Only the person who started a run can press its
  buttons. Tell Hatch how long you have to start your own.
- **This one is already done.** The item was finished, or passed over. Two
  presses on one button do the thing once.
- **These buttons have expired.** An item's buttons work for a day.
- **You may not do this.** **Try again**, **Make it human work** and **File a bug** need the User
  role, and yours has changed since the item was sent.
- **Your Hatch account cannot see this project.** You may have lost access
  since the item was sent. Ask an admin to add you to it.

A press on a message that is not one of a run's, or an item that is gone, gets no
reply.

### With no app-level token

Without an app-level token, Slack sends Hatch no presses, so a button would do
nothing. Hatch says so once in the thread, links up to five of the tickets that
wait on you, and ends the run. Set the token as in
[Set app token refuses](#set-app-token-refuses), then tell Hatch how long you
have again.

## The progress report

A room can hold a **schedule** for the progress report. A schedule says how
often the report posts, on which weekday, at what time of day, in which time
zone, and who it is written for. It can be set [from the report
itself](#from-the-report-itself) or [from the room's card](#from-a-rooms-card)
on the Chat screen; both open the same fields.

A schedule holds:

- **How often.** Every 1, 2 or 4 weeks.
- **The weekday and the time.** Friday at 09:00, say, as the clock reads in the
  zone. The time is `HH:mm` on the 24-hour clock.
- **The time zone, by name.** `Europe/Berlin`, not an offset such as `+01:00`.
  An offset is wrong the day the clocks change.
- **Who it is written for.** `client` or `team`.
- **Whether to attach the PDF.** Off unless asked for. See [The PDF](#the-pdf).

A room holds at most one. Two rooms give a client's copy and a team's. Removing
the room removes its schedule.

A schedule posts by itself. Once a minute Hatch looks for schedules whose next
post is due, and for each it queues the message to the room, written for whoever
the schedule says ([what the message holds](#what-the-message-holds)). The
sender delivers it like any other message. Nobody has to press anything. An admin
can also [post one report to a room now](#post-one-now), without waiting for a
schedule.

### From the report itself

A person reading the report need not open the Chat screen to schedule it. In
Report mode on the Ambitions page, **Share** has **Post to Slack on a schedule…**
for an admin. It opens a dialog that lists every room carrying a project in the
tab's scope, with a tick box for each. Tick a room, choose how often, the weekday,
the time and who it is written for, and **Save**. The "Next post" line under the
fields is the server's reckoning, read from the route that previews a schedule
that is not saved. Times are in your own time zone. **Post one now** posts to the
ticked rooms with what their rows show and saves nothing. See
[Report mode](ambitions#report-mode).

### From a room's card

The Chat screen shows each room's schedule on its own card, under the projects
and apart from the four switches. A schedule is not a fifth switch: it has a day
and a time, and it posts whatever the switches say. The line reads **Progress
report: every 2 weeks on Friday at 09:00, written for the client. Next post
Friday 29 January.** Where it attaches the PDF, it reads **…written for the
client, with the PDF. Next post…**. A room with none reads **No progress report is
scheduled.** Where the room has had a scheduled post, the line goes on with
**Last post 15 January, covering 2 – 15 January.**

**Edit**, or **Schedule the report** where there is none, opens the same fields
the report's dialog draws, for this one room: how often, the weekday, the time,
who it is written for and whether to attach [the PDF](#the-pdf), with the same
"Next post" line from the server.
**Save** writes it, **Remove schedule** removes it, and **Cancel** leaves it as
it was. A refused write shows as a sentence on the card, and the fields stay
open.

Times are in your own time zone. Where the schedule was set in another zone, the
line says so: **Set in Europe/Berlin time.** A room that carries no project has
no schedule to show, so its card says a progress report needs a project, and
**Schedule the report** is off. Changing a switch or a project leaves the line
as it was, and saving or removing a schedule leaves the switches and projects as
they were; the card reads the schedule again after each.

### Who may set one

An admin, as a person, sets, changes, removes and previews a schedule. A key
writes nothing: it gets `403` with `key_not_accepted`. A person who is not an
admin gets `403` as well. Anyone who may read the board, a key included, reads
the schedules and when each next posts.

A room is seen through the projects it carries. A room that carries none the
reader may see is not listed for them, and its schedule is a `404`, the same as
a room that does not exist.

Setting or removing a schedule leaves the room's switches and projects as they
were. Changing a switch or a project leaves the schedule as it was.

### How the next post is worked out

The first post is the next time the weekday and the time come round in the zone,
after now. Saved on the Thursday, a Friday 09:00 schedule posts the next day.
Saved an hour after 09:00 on the Friday itself, it posts the Friday after. For
2 and 4 weeks the first post is still the next such weekday; only the posts
after it are further apart.

Each later post is so many weeks after the one before, **at the same time on the
clock in the zone.** A 09:00 post stays at 09:00 when the clocks change. In
Berlin that is 08:00 UTC before the clocks go forward and 07:00 UTC after.
Saving a schedule works out its next post afresh, from now.

Two times need a rule:

- **A time that does not exist.** When the clocks go forward over it, such as
  02:30 on the Sunday the clocks in Berlin skip from 02:00 to 03:00, the report posts at the
  first instant after it: 03:00.
- **A time that comes twice.** When the clocks go back, 02:30 on that Sunday
  happens twice. The report posts at the first.

The weekday is the zone's. A schedule for Friday morning in Auckland posts when
it is still Thursday in UTC.

### What the next post covers

A report covers up to the moment it posts. It starts where the room's last
scheduled post that was **sent** was composed. With none, which is every room
until a report has been sent, it starts at the midnight, in the zone, that begins
the day 6, 13 or 27 days before the post's day: a week, two or four, counting the
post's own day.

A post that was dropped, or is still waiting to be sent, is not the last one. The
next post starts where the last one that arrived ended, so a room that could not be
reached for a day does not lose two weeks of the report. A post sent by hand with
[Post one now](#post-one-now) is not remembered as the last either.

The room's row on `GET /chat/report-schedules` says what the last post sent was:
`lastPost`, with when it was composed and the period it covered, or `null` where
none was sent. Its `nextCovers.from` follows it. The sender records no send
time, so `lastPost.at` is when the post was composed, which is also when its
period ended.

The dialog's "Next post" line comes from the server and from nothing else, so the
line and the post are one reckoning. See
[the API reference](api-reference#chat) for the routes and what each refuses.

### When it posts

A post goes out in the minute after it is due. It reads the room's projects at
that moment and covers the period above, to now. The schedule moves to its next
slot in the same save that queues the message, so one slot is posted once. Two
copies of Hatch cannot both post the same slot.

- **A late post goes out once.** If Hatch was down when a post came due, it posts
  when it is back, once, and the next post is the next slot after now. It does not
  post once for each slot it missed. The one post covers the whole gap, because it
  starts where the last sent post ended.
- **A dropped post is not counted.** If the sender gave up on a post, the next one
  covers its period as well as its own.
- **Nothing to report, nothing posted.** Where no ambition is running in the
  room's projects and none finished in the period, nothing is queued and the
  schedule moves on. The next post covers from the last one sent, so the quiet
  weeks are not lost.
- **A room that carries no project** when its post is due gets nothing, and its
  schedule moves on.
- **A room that is removed** takes its schedule with it, and nothing is posted.

The post covers every project its room carries, however few of them any one
person may see. A failure in one schedule is logged and does not stop the others.

### What the flow message holds

The message is made from the same read as the report page and the PDF, so a
number in the room is the number on the page. It holds no money, in either
wording, and for the client no issue key anywhere. Each part, in the order it
appears:

1. **The title.** The project's name, then "progress report", then the period:
   "Demo progress report · 2 – 15 January". Several projects are listed,
   "Alpha, Beta and Gamma"; with none chosen it reads "Every project". The
   period is the first whole day to the day it ends in, in the schedule's zone.
   One day is that day alone. A year follows an end only where it is not this
   year, and both ends carry one where they differ: "28 December 2026 – 4 January".
   For a report read since each ambition started, the period is those words.
2. **The summary.** The report's first two sentences and nothing more: how many
   ambitions are running, complete and finished, then how many capabilities are
   delivered ("hold", for the team) and how many of those in the period. The
   rest of the report's paragraph is on the page.
3. **One line for each ambition**, in the report's order. It reads: a bar, the
   title, how many capabilities are delivered out of how many, then where it
   stands.
   - **The bar** is ten characters, `▰` for filled and `▱` for empty. Filled is
     delivered over the total, times ten, rounded to the nearest and up at a
     half: 7 of 9 is 8. It shows at least one once one is delivered, and ten only
     when all are, so it never says nothing has happened or that all is done
     when it has not. With no capabilities it is empty.
   - **The likely finish** is a range of days, "25 – 30 Jan", with the year added
     where it is not this year.
   - **How far it moved** is the chip's words in lower case: "12 days sooner",
     "10 days later", "steady" or "first forecast". The reason follows after a
     comma: "10 days later, 2 capabilities were added on 8 January".
   - **With no range yet** it says "too early to say", and what it needs:
     "needs 3 delivered", or "needs 3 to hold" for the team. With nothing
     needed it says only "too early to say".
   - **With every capability in**, "complete". **Closed**, "finished 12 Jan".
   - **For the team** the key follows the title in brackets: "Weave (DEMO-12)".
4. **What landed.** A line, "Landed in these two weeks", then each epic that
   shipped in the period, newest first across every ambition: the epic's title,
   then its ambition's in brackets. Then the stories: "And 13 stories inside them
   and inside epics still in flight." Where no epic landed it reads "13 stories
   landed inside epics still in flight." Where neither did, the section is left
   out.
5. **The note.** "A note from the team: …", for each project that has a note
   written in the period. With several projects in the message each says which:
   "A note from the team on Alpha: …". A note is shown as it was written.
6. **Open the report**, as above.

A report with no ambitions is a title and the link, and nothing else. Posting
one now does not post it: see below.

### The PDF

A schedule and [Post one now](#post-one-now) can attach the report as a PDF, so
the room gets it as a file as well as a message. Ask for it with `attachPdf` on
either [route](api-reference#chat). The fields on the Chat screen and on the
report ask for it with a tick, **Attach the PDF, for people in the room who
cannot sign in to Hatch**, which is off until someone ticks it. Under it a line
says the Slack app needs the `files:write` permission.

- **It is made once, when the message is queued.** It covers the same projects
  and period as the message, for the same reader, with days counted in the same
  time zone. A retry sends the same file. Hatch makes five scheduled PDFs a
  minute; a schedule due past that posts, message and file, a minute or more
  later.
- **The message goes first.** The file follows as its own Slack message in the
  same channel, with no words of its own. It is never posted to a room whose
  message was not sent.
- **It never holds a message back.** Where the PDF cannot be made, the message
  goes without it, and the Chat screen says why. Where Slack refuses the upload,
  only the file waits: it is tried again on the same back-off as a message, and
  no other message or room waits for it. A file still refused a day after its
  message went is dropped.

Uploading needs the bot scope `files:write`, which the manifest on the Chat
screen asks for. An app made from an earlier manifest does not have it: add it as
[After an upgrade](#after-an-upgrade) says and install the app again.
Until then a room gets the message and no file, and the Chat screen says **the
app lacks the files:write permission; add it to the app's manifest in Slack and
install the app again.**

### Post one now

An admin, as a person, can post the progress report to one room at once. Give
it who it is written for (`client` or `team`), how many weeks it covers (1, 2 or
4), the time zone whose days it counts, and whether to attach [the PDF](#the-pdf). The report is queued as one Slack
message to that room and sent like any other: Hatch tries again on the same
back-off if Slack refuses it, and drops it after a day unsent. It counts under
**Waiting** and **Dropped** on the delivery line.

- **It goes to the room asked for, whatever its switches say.** The room need
  not have changelog, questions or problems on.
- **It leaves the schedule alone.** A room's schedule, its next post and what that
  covers are as they were. Posting one now does not count as a scheduled post.
- **It covers every project the room carries,** which is its workspace's bound
  projects when it takes every project, and the ones chosen for it otherwise.
  That is so even where you may see only some of them: the message is the room's,
  not yours, and nothing of the other projects is shown to you in the answer.
  Epics filed in a project the room does not carry stay out.
- **It covers today and the days before it,** from midnight in the zone you
  give: with 1 week, today and the 6 days before; with 2, the 13 days; with 4, the
  27. It ends now, to the second. Where the room has a scheduled post that was
  sent, it starts where that post ended instead, as the next scheduled post would.
- **Each post is its own message.** Two posts a minute apart are two messages. A
  later post never edits an earlier one.
- **Where nothing is running** in the room's projects and none finished in the
  period, nothing is queued and the answer says so, so the room is not sent a
  title and a link.

The room must carry a project. A room that carries none is refused with "This
room carries no project." A room that carries projects, none of which you may
see, is not found. A key writes nothing: it gets `403` with `key_not_accepted`,
and a person who is not an admin gets `403`. See [the API
reference](api-reference#chat) for the route.

#### When it is too long

A Slack block holds 3,000 characters, and the message is held to that, counting
the link. If it would run over, epics drop from the last and the list ends "and 7
more epics". If that is not enough, ambitions drop from the last and it ends "and
4 more ambitions". The title, the summary, the count of stories, the note and the
link are never dropped.

#### What the notification says

A notification shows the text and none of the layout, so every line is in it, and
the bar is followed by its count: "▰▰▰▰▰▰▰▰▱▱ Weave · 7 of 9". Nothing in a
title or a note is read as Slack markup: `<@U1>`, `<!channel>` and `&` show as
written and mention no one.

## The flow report

An admin can post the board's **flow report** to a room at once: how fast work
shipped, and which tickets cannot move without a person, with [its charts](#the-charts)
in one picture under the message. It posts at once, or on [a schedule](#post-a-flow-report-on-a-schedule)
you set on the room's card. It is for the room that wants a look at the board.

### From a room's card

The Chat screen shows each room's flow schedule on its card, under the progress
report's line and apart from the switches. The line reads **Flow report: every 4
hours from 09:00, with the week's chart at 09:00. Next post 13:00 today.** One
hour reads **every hour**. The next post reads **today**, **tomorrow**, or the
weekday and date. A room with none reads **No flow report is scheduled.** A room
that carries no project reads **A flow report needs a project, and this room
carries none.**, and **Schedule the flow report** is off.

**Schedule the flow report**, or **Edit** where there is one, opens **How often**
(1, 2, 3, 4, 6, 8, 12 or 24 hours, and 4 to start) and **From** (09:00 to start),
with the server's **Next post** line under them, read again as you change a
field. **Save** writes it, **Remove schedule** removes it, and **Cancel** leaves it
as it was. A refused write shows as a sentence on the card, and the fields stay
open. Saving or removing leaves the switches, the projects and the progress
report's schedule as they were.

Times are in your own time zone. Where the schedule was set in another zone, the
line says so: **Set in Europe/Berlin time.**, and **From** shows the daily post
on your clock. Saving sends your zone, and a schedule you did not change is not
written, so it keeps the zone it was set in.

**Post one now** queues the flow report at once, with the 7-day chart, and leaves
the schedule alone. It counts the period in the open fields' hours, else the
saved schedule's, else 4. The card says **Queued**, or the reason where nothing
was queued, such as a quiet board. It is shown where the room carries a project.

Where [the charts](#the-charts) could not be drawn, the message goes without them
and the workspace's delivery line says **the charts could not be drawn: …**,
under **Slack said:**, as it does for the PDF. The card carries no sentence of
its own for it.

### What the message holds

```
Flow · Alpha and Beta · 09:00 – 13:00
Increments shipped: 6 in the last 4 hours · 4.2 per 4 hours over the last 7 days
Epics shipped: 1 in the last 4 hours · 0.6 per 4 hours over the last 7 days
Cannot move without a person: 3
• HA-12 The export page will not load · 1 unanswered question - it is waiting on a person, not on an agent · 3h 10m
• HA-9 Retry the upload · No live runner can take it - runner-1: no docker · 1h 5m
• HA-4 Split the importer · The board cannot move it · 1h 1m
Open the cumulative flow
```

- **The title** says "Flow", the room's projects named as the progress report
  names them, then the period on the clock of the zone you gave. A period that
  crosses midnight names the day at each end: "Wed 16 Dec 21:00 – Thu 17 Dec 01:00".
- **The two velocity lines** count what shipped. The first figure is the last
  period's count, and the second is the mean per period over the 7 days that end
  at the post, to one decimal, so they equal `GET /reports/velocity` for the
  same projects, with `bucketMinutes` of the period in minutes. A board younger
  than 7 days is counted from its first ticket, as the report does. A count of
  nothing reads "none". The period reads "hour" for 1, "4 hours" for 4 and "a day"
  for 24.
- **What cannot move** lists the tickets the [goose](the-goose) counts as stuck in
  the room's projects, past its bound, longest stuck first: the key, the title,
  the goose's own sentence for why, and how long. The list is the goose's list, so
  the sentences are the ones its findings and owner messages use. A ticket in a
  project the room does not carry is not listed. At most ten are listed, then "and
  4 more". With none it reads "Nothing is stuck." With `Hatch__GooseStuckMinutes`
  at `0`, the goose is not counting, and it reads "The goose is not counting stuck
  tickets."
- **Open the cumulative flow** goes to the cumulative flow report for the room's
  projects. In a workspace with an [app-level token](#turn-answering-on) it is a
  button under the message. In one without, it is a link on the last line. Where
  Hatch has no address to link to, there is neither.

A Slack block holds 3,000 characters, and the message is held to that. If it
would run over, stuck lines drop from the last and the message ends "and 7 more".
The title, the velocity lines and the count of stuck tickets are never dropped.
Nothing in a title is read as Slack markup: `<@U1>`, `<!channel>` and `&` show as
written and mention no one. A notification shows every line.

### The charts

Under the message goes one picture of the room's cumulative flow: how many
tickets sat in each board column over time.

- **The windows are fixed.** The picture holds a chart for the last 4 hours and
  one for the last 2 days, always. Send `includeWeek: true` to add a third, for
  the last 7 days. Each window ends where the post's period ends, whatever
  `everyHours` says.
- **Each chart is the cumulative flow report's.** The bands equal
  `GET /reports/cumulative-flow` for the room's projects over that window, and the
  axis reads on the clock of the zone you gave.
- **It is drawn once, when the message is queued.** A retry sends the same
  picture. It goes as its own Slack message under the report, as
  [the PDF](#the-pdf) does, and is named `Flow charts` and the day.
- **It never holds the message back.** Where the picture cannot be made, because
  no browser is installed for it, the web bundle is not built or the drawing takes
  too long, the message goes without it and the Chat screen says why: **the charts
  could not be drawn:** and the reason. A Slack app without the `files:write`
  permission gets the message and no picture, with the same sentence as for the
  PDF.

### Post a flow report now

An admin, as a person, posts it with `POST /chat/rooms/{id}/flow-report`. Give it
the period in hours (1, 2, 3, 4, 6, 8, 12 or 24, and 4 where left out), the
time zone whose clock the title reads, and whether to add the 7-day chart with
`includeWeek`. The report is queued as one Slack message
to that room and sent like any other: Hatch tries again on the same back-off if
Slack refuses it, and drops it after a day unsent. It counts under **Waiting** and
**Dropped** on the delivery line.

- **It goes to the room asked for, whatever its switches say.**
- **It covers every project the room carries,** as the progress report does,
  even where you may see only some of them.
- **Each post is its own message.** Two posts a minute apart are two messages.
- **A quiet board posts nothing.** Where no ticket in the room's projects changed
  column in the last 48 hours and none is stuck, nothing is queued and the answer
  says so. With the goose off, only the first half counts.

The room must carry a project. A room that carries none is refused with "This
room carries no project." A room that carries projects, none of which you may
see, is not found. A key gets `403` with `key_not_accepted`, and a person who is
not an admin gets `403`. See [the API reference](api-reference#chat) for the
route.

### Post a flow report on a schedule

An admin, as a person, sets a room's flow schedule with
`PUT /chat/rooms/{id}/flow-schedule`, reads every room's with
`GET /chat/flow-schedules`, removes one with `DELETE`, and previews one that is
not saved with `GET /chat/rooms/{id}/flow-schedule/next`. A key reads nothing
here: it gets `403` with `key_not_accepted`. This saves the schedule and says when
it next posts; a job posts it as it falls due, as the bullets below say.

- **The defaults are every 4 hours from 09:00.** Leave out `everyHours` and it is
  4; leave out `startsAt` and it is 09:00. `timeZone` is needed. A save replaces
  the whole schedule, so a body without `everyHours` goes back to 4.
- **The slots fall every `everyHours` from `startsAt`, round the clock,** on the
  zone's clock. With 09:00 and 4 they are 01:00, 05:00, 09:00, 13:00, 17:00 and
  21:00. Only the one at `startsAt` is the daily post.
- **The clocks changing do not move a post off its time.** A time the clocks skip
  posts when they land, and two slots that land together are one post, the daily
  one if either was. A time that comes twice posts the first time.
- **A room holds one flow schedule and one progress report schedule.** Saving or
  removing one leaves the other as it was, and removing the room removes both.
- **A room you may not see is not found.** A room that carries none of your
  projects is left out of the list and answers `404`, as an unknown room does.
- **A job posts each room's flow report once a minute, as its schedule comes due.**
  When it posts, the daily slot's picture carries the 7-day chart too; the others
  carry only the 4-hour and 2-day ones, whatever the period.
- **A late slot posts once, at the next slot after now.** Hatch down for a run of
  slots posts only the one it was already waiting on when it comes back; the slots
  it missed in between are not posted one by one.
- **A quiet board, or a room with no project left to carry, queues nothing** - the
  schedule still moves on to its next slot.
- **A tick draws at most five pictures.** A due schedule past that waits for the
  next tick; nothing about it is lost in the meantime.
- **The message's subject is one per room and slot**, so two copies of Hatch
  looking at the same due schedule cannot both post it.

## Remove a workspace

**Remove** asks first, and names the workspace. Confirming removes the
workspace and everything Hatch holds for it, bot token and app-level token
included, in one step.
Nothing in Slack itself is touched. To connect it again, paste a token as
above.

## See also

- [People, roles and keys](people-roles-and-keys) says who counts as an admin.
