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

### What the panel offers first

On an issue's page, or on the board with a card peeked or focused with the
keyboard, the panel's empty box offers **Ask about <KEY>**. Pressing it sends
that as the first message. On the board it also offers **What is waiting on
me?** and **Why is nothing moving?**, pressed the same way. Anywhere else, or
with nothing in view, the box offers nothing and keeps its usual wording. What
is offered never touches what you have typed.

The console's **Ask the Assistant**, offered wherever it offers **Status**,
does the same from the keyboard: it closes an open peek and opens the panel on
a new conversation about that issue, without leaving the page.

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
[Get the runner](/runner).

## With the wall off

With the wall off, whoever can reach this board's address can talk to any
runner. See [the wall](the-wall-off-on-and-required.md).
