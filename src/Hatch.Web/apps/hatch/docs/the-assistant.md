---
title: The Assistant page
section: Running agents
order: 58
summary: Talk to your own runner in the browser, and come back to a conversation by its address.
---

The Assistant page, at `/assistant`, is where you talk to your own runner. You
ask about the board or the code, and the answer is written back as the agent
works.

**Assistant** is the last entry in the top bar, and on a phone the first row of
the menu. While a reply has ended that you have not seen, it carries a mark: a
white one in the top bar and on the phone's gear, and a coloured dot in the
phone menu. Opening that conversation clears it.

On a window 1,060px (66.25rem) or wider, pressing **Assistant** docks a 420px
panel beside the page instead of going to `/assistant`. Narrower than that,
down to the phone layout, it goes to the page exactly as it does today; on
`/assistant` and every address under it the entry opens no panel at all,
since the page already shows the same conversation full width. The browser
remembers whether the panel was open, which conversation it showed and what
was typed and not yet sent, and brings all of that back on a reload or a
change of page. Escape closes the panel and returns focus to the entry. It
stays open under a dialog - a peeked card, New issue or the console - and is
left out of a printed page.

## Conversations

A conversation is one chat with one runner. `/assistant` lists yours, newest
first, each with its runner and what that runner is doing now, and has a box
that starts a new one. Each conversation has its own address,
`/assistant/<id>`.

- The first message names the conversation. Press the title to rename it.
- Where you have several runners, pick one before the first message. An idle one
  is picked for you. After that the conversation stays on its runner.
- Enter sends. Shift+Enter starts a new line.
- **Stop** ends a running turn. What was written stays.
- The commands a turn ran fold into one line when it ends. Press it to see them.
- Delete removes the conversation and its transcript. The tickets it touched
  stay, with their history. A conversation with a turn running cannot be
  deleted.

The board keeps the transcript, so a conversation reads even when its runner is
off. Carrying on needs the runner, because the agent's own memory of the
conversation lives on that machine.

A conversation is yours alone. To anybody else, its address reads like one that
names nothing.

## What it may write

A conversation runs beside the loop. The agent may read the board and the
checkout, and writes the board in five ways only: it files a ticket, writes a
Specification, comments, asks and moves. It changes nothing in the checkout.
Each event a turn writes is stamped with the conversation, so a ticket's
history reads *Nimbus, for Ada*: the runner, and the person who asked. See
[Conversations](the-runner.md#conversations) on the runner's page for how a
runner takes a turn and how to switch conversations off on a machine.

If you have no runner yet, the page says so and links to
[Get the runner](/runner). A conversation runs on a runner you own, on your own
account, so the tokens it spends are yours.

## When it cannot answer

When the runner a conversation is on cannot answer, a notice at the foot of the
log says why and what to do. The runner's glyph beside its name says it too.

- **Cut off.** The runner stopped answering in the middle of a turn. The notice
  says how long ago and offers **Try again**, which sends the same message
  again.
- **Out of usage.** The runner's account has none left until the time the
  notice gives. Send is off until then. **Carry on with** another runner opens a
  new conversation on it, with your last message in the box and not yet sent.
- **Signed out, or will not start.** The runner's agent is down. The notice says
  what to do and links to the runner's page. You can still type.
- **Paused.** One quiet line. A paused runner still answers.
- **Key revoked.** The box is off. **New conversation on** another runner starts
  fresh; this conversation stays as it is.
- **Off.** The runner offers no conversations, with its own reason. The box is
  off, and the runner cannot be picked for a new conversation.
- **None running.** None of your runners has been heard from lately. The notice
  lists each with when it was last seen, and the command to start one:
  `hatch go-to-work`.

Where the runner is the owner's to switch off, its page on the Runners page has
the switch. See [Conversations](the-runner.md#conversations).

## With the wall off

With the wall off, whoever can reach this board's address can talk to any
runner. See [the wall](the-wall-off-on-and-required.md).
