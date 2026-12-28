---
title: The Assistant page
section: Running agents
order: 58
summary: Talk to your own runner in the browser, and come back to a conversation by its address.
---

The Assistant page, at `/assistant`, is where you talk to your own runner. You
ask about the board or the code, and the answer is written back as the agent
works.

**Assistant** is the colourful mark before the Search glass in the top bar, and, where the
bar is short of room, the first row behind the **Menu** button. While a reply has ended that you have
not seen, it carries a mark: a white one in the top bar, or on the
**Menu** button while the Assistant is behind it, and a coloured dot in that menu. Opening that conversation clears it. So does reading the reply in
the docked panel; a closed panel leaves the mark. While one of your own
conversations holds a runner, the mark is amber instead, and names the runner;
it wins over the white one whenever both would otherwise show.

On a window 1,060px (66.25rem) or wider, pressing **Assistant** docks a 420px
panel beside the page instead of going to `/assistant`. Narrower than that,
down to the phone layout, it goes to the page exactly as it does today; on
`/assistant` and every address under it the entry opens no panel at all,
since the page already shows the same conversation full width. The browser
remembers whether the panel was open, which conversation it showed and what
was typed and not yet sent, and brings all of that back on a reload or a
change of page. A message the board refuses is put back in the box. Pressing
**Assistant**, or **Ask the Assistant** below, puts the cursor in the box; a
reload or a change of page takes no focus. The head shows the conversation's
title, or "New conversation", and three icon buttons: **New conversation**,
**Open as a page** and **Close**. Escape and **Close** return focus to the
entry, even after the top bar has redrawn it. The panel stays open under a dialog - a peeked card, New issue or the console - and is
left out of a printed page.

Narrowing the window below 1,060px closes the panel for good, and so does
loading Hatch in a window that narrow. Widening it again does not bring the
panel back: press **Assistant** to open it. The conversation and anything you
typed and had not sent are kept.

### What the panel offers first

On an issue's page, or on the board with a card peeked or focused with the
keyboard, the panel's empty box offers **Ask about DEMO-12**. Pressing it sends
that as the first message. A first message you type yourself with an issue in
view reaches the runner with that issue's key after your words, so "why is
this stuck?" is about the issue you are looking at; the transcript, the title
and the draft keep only what you typed, and a later message adds nothing. On
the board it also offers **What is waiting on
me?** and **Why is nothing moving?**, pressed the same way, whether or not a
card is in view. Off the board, with nothing in view, the box offers nothing
and keeps its usual wording. What is offered never touches what you have
typed.

The console's **Ask the Assistant**, offered wherever it offers **Status**,
does the same from the keyboard: it closes an open peek and opens the panel on
a new conversation about that issue, without leaving the page. In a window
narrower than 1,060px, where there is no panel, it goes to `/assistant`
instead, and that page offers **Ask about <KEY>** above its box, pressed the
same way.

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

A conversation can also start in Slack: a direct message to the app from a
person who has a runner opens one, answered in the message's thread, and a reply
in that thread carries on. It is listed here like any other. See
[In a direct message](hatch-in-slack.md#in-a-direct-message) for how the runner
is chosen and what the thread says where none can answer.

## What it may write

A conversation runs beside the loop. The agent may read the board and the
checkout, and writes the board in five ways only: it files a ticket, writes a
Specification, comments, asks and moves. It changes nothing in the checkout,
unless the conversation has [taken the runner over](#taking-over-a-runner).
Each event a turn writes is stamped with the conversation, so a ticket's
history reads *Nimbus, for Ada*: the runner, and the person who asked. A conversation
started from a run's thread, with **Ask about it** in Slack, is stamped the same as an
ordinary one. See
[Conversations](the-runner.md#conversations) on the runner's page for how a
runner takes a turn and how to switch conversations off on a machine.

If you have no runner yet, the page says so and links to
[Get the runner](/runner). A conversation runs on a runner you own, on your own
account, so the tokens it spends are yours.

## Taking over a runner

Where a fix needs code, you can hand your runner to the conversation. Its loop
stops taking tickets, and the conversation can change code in every repository
the runner serves. Only the runner's owner may do it.

There are three ways to ask: **Take over** under the box, **Take over** *runner*
in the right column, or the card the assistant draws when it offers to do the
fix. On a phone there is no right column, so the link under the box is the way
in.

Where the runner is on a ticket, the card names it and says how long it has been
on it:

- **After** the ticket waits for the loop to finish it.
- **Now** sets it aside: its work is pushed to its branch and the ticket goes
  back to the queue.

Until the loop has stood down the conversation says what it is waiting for.
**Take over now** stops waiting for the ticket, and **Cancel** withdraws the
ask.

Once the runner is yours, a band across the top of the conversation says so, and
the conversation's row in the list reads **holds** *runner*. **Give back**
returns the machine to its loop. The board also gives it back by itself after 30
minutes with no turn running and nothing said, and ends the takeover if the
runner stops answering. The conversation records when the machine was taken and
given back, with anything that was set aside and where it is. A conversation that holds the
machine is told, as a work session is, to end a hung process by its id and never
every process with a program's name.

Where the board refuses, for a runner that is offline or too old to stand down,
say, its reason is shown under the button you pressed. The routes are in
[Taking over a runner](api-reference.md#taking-over-a-runner).

In a conversation that has a Slack thread, the same offer and the same takeover
are a message with buttons there, edited as the takeover moves, and a takeover
started on either side shows on the other. See
[Taking over a runner](hatch-in-slack.md#taking-over-a-runner) in the Slack page
for the buttons and who may press them.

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

## Receipts

Each change a turn makes to the board is drawn in the conversation as a
receipt, after that turn's text: *Filed*, *Commented on*, *Asked a question on*,
*Wrote the Specification of* or *Moved*, then the ticket's type, its key as a
link and its title. A question draws one receipt, whatever else the agent
says about it.

A receipt is drawn from the board's own record of the change, never from what
the agent wrote. If the agent says it filed a ticket and the board has no such
record, no receipt appears. The type and title are the ticket's today, so a
ticket retitled since shows its new title. A ticket you cannot see, or one that
has been deleted, draws no receipt.

On the full page, the right column lists **Tickets it touched**: one row for
each ticket, newest first, with the last thing done to it. It is not drawn on a
phone, where the runner card is not either, nor while nothing has been touched.

## When the press is yours

Some controls are a person's to press, and a runner's key is refused them.
Asked for one, the assistant calls nothing. It says which control it is and
links it, so the press is yours:

| Asked for | The control | Link |
| --- | --- | --- |
| A ticket's priority | Priority, in the ticket's status bar | `/issues/KEY#priority` |
| A ticket's pre-approval | Pre-approval, in the ticket's status bar | `/issues/KEY#preapproval` |
| A ticket's assignee | Assignee, in the ticket's fields | `/issues/KEY#assignee` |
| A move into a protected column | The board | `/` |
| A playbook | The Playbooks page | `/playbooks` |
| A runner's controls | The Runners page | `/runners` |

A link with a `#` opens the ticket and scrolls the page to that control. The
assignee control is drawn only while the Details card is being edited, so
`#assignee` opens the card in edit mode first.

The runner tells the agent this at the start of every turn. What you typed is
kept in the transcript as you typed it.

## With the wall off

With the wall off, whoever can reach this board's address can talk to any
runner, and take over any runner, which lets them change code on its machine.
See [the wall](the-wall-off-on-and-required.md).
