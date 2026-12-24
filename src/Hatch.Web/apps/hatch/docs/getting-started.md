---
title: Getting started
section: Start here
order: 20
summary: From a clean machine to a first `hatch work`, in the order you do it.
---

**The two sentences to send a friend:** *Clone this repository, install Docker
Desktop, then run `docker compose up -d` from the repository root and open
http://localhost:8080/. That is a project board of your own, with a
page inside it that hands you the runner that works your tickets for you.*

The rest of this page is those two sentences, in order.

## Prerequisites

- **A checkout of this repository**, and **Docker Desktop**, running. `docker
  compose` builds the board's own image from source, so there is nothing else
  to install to bring it up.
- **On Windows, either PowerShell** — 5.1, the blue one that ships with the OS,
  or 7 (`pwsh`). Where the two shells differ, the line is shown for each.
  Backing up needs 7: see
  [restoring](backup-restore-and-replication#restoring).
- **git**, and a **coding agent's CLI, logged in** (`claude` by default;
  [which agent it spawns](the-runner#which-agent-it-spawns) lists how to
  install and sign in to each). Neither is needed to run the board; both are
  needed by the runner, which branches, commits and pushes from a checkout and
  spends each increment inside an agent session. The Runner page inside Hatch
  links all three.
- **`gh`, signed in — optional** ([cli.github.com](https://cli.github.com/);
  `gh auth login`, or `HATCH_GH_TOKEN` for the container runner). It turns on
  build checks, noticing merged pull requests, and merging approved pull
  requests. It also reads the build on the trunk's tip, which landing on the
  trunk needs: a repository with no CI reads as *no checks*, which a project
  with *Checks are required* unticked lands on after a settle window. Without
  it the runner still works tickets; it just never reads a build, never notices
  a merge and never merges a pull request. A ticket that lands on the trunk is
  still recorded and confirmed in the trunk, but waits as pending, since no
  build is ever read for it.

## The one line

From the repository root:

```
docker compose up -d
```

Then open **http://localhost:8080/**. Compose says nothing about the
address once it has gone to the background, so that part is on this page rather
than in your terminal. The line is the same in both PowerShells and in a macOS
terminal, character for character.

The first run takes a few minutes — it builds the image, runs the migration to
completion, and only then starts the API.

Port 8080 is only the default. If something on your machine already has it,
`HATCH_PORT` moves it:

macOS / Linux:

```
HATCH_PORT=9090 docker compose up -d
```

PowerShell:

```
$env:HATCH_PORT=9090; docker compose up -d
```

Wherever this page writes `<your-hatch-origin>`, it means whatever that address
turned out to be — `http://localhost:8080` unless you moved it.

## Set the secret key

The board runs without one, and everything above works. A key is needed for
one thing: **saving a credential**, such as the Claude token the container
runner uses. Hatch seals each stored secret under `HATCH_SECRET_KEY`, and
refuses to save one until a key is set. Set it before you save the first.

Make one. macOS and Linux:

```
openssl rand -base64 32
```

PowerShell, 5.1 or 7:

```
$b = New-Object byte[] 32; [Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($b); [Convert]::ToBase64String($b)
```

Either prints one line. Put it in a file named `.env`, beside `compose.yaml`
(git ignores it), as one line:

```
HATCH_SECRET_KEY=<your-secret-key>
```

Then apply it:

```
docker compose up -d
```

**Keep a copy of the key somewhere that is not the database or its backups**,
a password manager for instance. A key kept only beside the data it protects
protects nothing, and a lost key cannot be made again. What the key does, how
to change it, and what losing it costs are on [the secret key](the-secret-key).

## Opening the board and naming yourself

Open that address. That is the board, and it is empty in a particular way: the
seven columns are there — Draft through Done, the ones every Hatch ships with —
and there is no project yet, so there is nothing for an issue key to be made of.
(On a phone it opens differently: [Hatch on your phone](hatch-on-your-phone).)

A card that reaches Done does not sit there forever: by default it leaves the
board two days after it closes, so the column's count stays a true read of what
just shipped rather than a growing pile of everything that ever has. The card is
not gone — it can still be found by searching: press `/` on the board and take
the trailing **Search everything** row, or follow the column's own `last 2 days`
note, which opens Search already filtered to what closed there. In a tab scoped
to projects, Search's own Project filter is scoped the same way: see
[Scoping a tab to projects](the-board-and-its-columns#scoping-a-tab-to-projects).

Search's own box takes more than words: type `type = epic and project = AER`
and it lists that project's epics, in the Hatch Query Language. See
[the Search page](hql#the-search-page).

Unless you put up the wall ([the wall, off, on and
required](the-wall-off-on-and-required)), there is no sign-in. A Hatch started this way does not ask who you are and has
nowhere to look it up, so it signs what you do with whatever your shell already
called you (`USER` on macOS and Linux, `USERNAME` on Windows), and calls you
`friend` when neither is set. The nav bar says which it used.

**Settings → Your name** changes it, and is worth doing before you file
anything. Every comment, every move and every event on this board is signed with
that name forever afterwards, and a board where half the trail says `friend` is
a board that cannot answer "who did this." The field appears only on a Hatch
with its wall off.

## The top bar

The bar never draws one control over another. As the window narrows it folds
them away in this order, and only as far as it must:

1. The project level pills go. The project control and its list still show
   each level.
2. Track, Agents and Manage fold into the **Menu** button.
3. New issue drops its word and keeps its plus.
4. The usage battery shrinks to a square of its colour, with no percentage.
5. The attention control shrinks to the robot, with one dot while anything
   waits.
6. [Peck](peck) and the clocked-in time, the Assistant and Search join the head
   of the **Menu** button's list.
7. The project control turns compact: **All**, or the first project's key and
   a **+N** for the rest.
8. The battery moves under the gear.
9. The attention control moves under the gear.

As the window widens they come back. It is the bar that is measured, not the
window, so a long list of attention counts, a battery, Peck or a clock-in can
fold it sooner. A phone follows the same order: what fits stays in the bar.
[Hatch on your phone](hatch-on-your-phone) says what each folded control
becomes.

## Your first project

Open **Manage → Projects** ([`/projects`](/projects)). The
**New project** card asks for two things:

- **Key** — two to six characters, e.g. `HOME`. It is what every issue number is
  made of: `HOME-1`, `HOME-2`, and so on.
- **Name** — what the project is called to a person.

Press **Add project**. A project is a key namespace, not a container: one board
holds every project, and a project only says which numbers its tickets carry.

Then find the project's row and press **Edit**. The dialog's **Repositories**
part is where you bind it to a git repository: add a remote and, if you want
one, a base branch; use the arrows to reorder them (the first is the primary);
tick **Writes a changelog** beside a remote to say its repository takes a
changelog file (only an owner sees the box), and the dialog then says whether a
runner has found that file current, behind, missing or not Hatch's own;
**Remove** takes one off.
Nothing is stored until **Save**. Binding is how the
board knows which repository a project's tickets are about.

The row's **Known failures** column shows how many failures the project already
has that no change caused, and its button opens them. The dialog lists each with
its name, where it happens, a summary, the evidence, and who last confirmed it
and how long ago. A record nobody has confirmed for 90 days is marked
**Possibly stale**, so an old record is seen and can be retired. **Retire** opens
a box for an optional note; **Show retired** adds the retired records, with who
retired each and why. **Record a failure** at the foot files a new one, and
recording a name that is already active confirms that record again instead of
adding a second. The count is one small read per project once the page loads,
since a project carries no count of its own; a dash stands where a read is
pending or failed.

The dialog also has **Reflects every N day(s)**: a cadence at which the project
reflects on its own recent work, filing hypotheses as it goes. Leave it blank
and it never does. While a cadence is set and **A no-code declaration closes the
ticket** is off, a line under the box says that each reflection, and each
hypothesis it files, will wait in review for a person. They end in a no-code
declaration, and that setting (or a pre-approval) is the only thing that closes
such a ticket without one. Tick it and the line goes; nothing is refused either
way, and the line follows the dialog as you edit, before you save.

An owner also sets the project's feed, after the reflection controls. **Keeps at
least N ideas waiting** is the floor: blank means no feed. The other four
controls wait for a floor and are greyed out while it is blank: **Asks for N
ideas at a time**, a tick box for every column that is neither done nor shelved
(the columns the feed counts), a box for the brief, up to 4000 characters, and
**At most N brainstorms a day**. With a floor typed and no column ticked, the
dialog names the columns the board's shape suggests - those right of the first
column and left of the first column where work is done - and **Tick them** ticks
them for you. The feed needs a brainstorm playbook row and at least one ticked
column, or Save is refused in the dialog's error line. While a floor is set and
**A no-code declaration closes the ticket** is off, a line says each brainstorm
will wait in review for a person to close. Anyone else reads one sentence: the
floor, or that the project keeps no feed of ideas. Where the feed is on, a second
line under the feed controls, for an owner and a reader alike, says where it
stands: the ideas waiting against the floor, how many of them are pitches waiting on
[the Pitches page](pitches), and what the feed will do next -
the same sentence `hatch queue` prints. Save sends the feed only when
something about it changed.

The dialog's **Level** part is three buttons: an up arrow, a down arrow and a
pause. An owner presses the up arrow to expedite the project, so its tickets are
worked first; the down arrow to make it low, so its tickets are worked only when
no other project has work; or the pause to set it aside, so none are worked.
Pressing the same one again returns it to normal. A glyph is outlined away from its level, filled at it,
and half-filled while you hover or focus it. A press changes the dialog only:
**Save** writes the level and **Cancel** drops it. This is the one place to set
a level on an install with a single project, where the topbar's scope control is
not drawn. Anyone who is not an owner reads it as a sentence, *Expedited.*,
*Low priority.* or *Paused.*, and sees nothing at all for a normal project.

The dialog's **Ladder** part, after Level and before Members, holds the project's
[ladder](readiness#a-projects-ladder): what each readiness level means for it. It is
drawn for a board and never for a list. An owner edits it as YAML in one box and
**Save** writes it with the rest of the dialog; anyone else reads it. Under the box
are the changes sessions have proposed, each with **Approve** and **Reject** for an
owner. [A project's ladder](readiness#a-projects-ladder) says what each does.

## Your first epic

Press **New issue** in the top bar. The dialog's title bar reads *New story in*
and the project, so you can see where it will land before you type. Under it,
a band in the project's own colour holds **Project**: set it to the one you just
made. **Type** is the first field below the band: it opens on *story*, so pick
*epic*, and the title bar says *New epic in*. Then give it a **Title** and press **File it**, or **File and open** to land on the new epic, or **File and open in new tab** to land on it in a second tab while staying here. It starts in the column the dialog's **Starts in** shows, **Draft** by default, and it crosses three
columns before anything is chosen to be built:

- **Draft** is yours, and nothing reads it. Write what you want in the
  description, then drag the epic to **Breakdown**.
- **Breakdown** is a session's. The stock *breakdown (epic)* playbook writes
  the epic's overview in its Specification, leaving your description as you wrote
  it, files stories under it and moves it on to **Backlog**. That session is the
  first `hatch work`, in the next part.
- **Backlog** is yours again, and it is the gate: specified work waiting to be
  chosen. The stories a session files are born here too.

That is where this page stops. Choosing what to start — Backlog to the column
after it — is the first decision that is yours;
[the board and its columns](the-board-and-its-columns) and
[the lifecycle of a ticket](the-lifecycle-of-a-ticket) take it from there.

## Getting the runner

The board is a board; the **runner** is what works the tickets. It is one
binary, and it runs on your machine.

**Agents → Get the runner** ([`/runner`](/runner)) detects
your platform, offers the matching download, and prints the revision it was
built from. Put the file on your `PATH` as `hatch` (`hatch.exe` on Windows). On
macOS and Linux it needs marking executable first:

```
chmod +x hatch
```

Then point it at the board, and ask it for work. These two lines are the same in
every shell:

```
hatch config --origin <your-hatch-origin>
hatch work
```

`hatch config --show` says what is set, and which layer it came from. A Hatch
with its wall off needs no key, and `hatch config` takes a blank when it asks.
With the wall up, the runner needs an API key — a signed-in person mints one (an admin for
anyone, a user for themselves), and
[putting a front door on it](the-wall-off-on-and-required#putting-a-front-door-on-it) (step 5) has the line
that hands it over.

`hatch work` is one increment: it claims the next actionable ticket, runs one
session on it, and exits. Exit code 2 means there was nothing to do. Run it
inside a checkout of the repository the project is about. To see what it would
do first, `hatch work --dry-run` prints the prompt and claims and spawns
nothing.

The rest is in [one increment and the loop](one-increment-and-the-loop):
[one increment, `hatch work`](one-increment-and-the-loop#one-increment-hatch-work),
and [the loop, `hatch go-to-work`](one-increment-and-the-loop#the-loop-hatch-go-to-work),
which runs increments back to back. How the binary gets onto a machine and finds
its board is in [the runner](the-runner).

A second loop on the same machine is walked through in [several runners on one
machine](the-runner#several-runners-on-one-machine).

**This repository has a project image.** A runner that works Hatch's own
tickets does not need .NET, Node, PowerShell or Playwright's browsers
installed on your machine: Hatch's repository publishes an image
that carries them, at `ghcr.io/<owner>/<repo>/hatch-runner`, built from
`.hatch/dependencies.json` on the trunk. Start a container from it with
`HATCH_RUNNER_IMAGE=ghcr.io/<owner>/<repo>/hatch-runner:latest docker compose
--profile runner-image up -d`, with the checkout mounted, as
[starting it from a named image](the-container-runner#starting-it-from-a-named-image)
describes. `<owner>` is whoever publishes the image you pull.
[Project runner images](project-runner-images) has the whole chain, from the
declaration to keeping the image current.

## What to read next

- [Welcome](welcome), for what Hatch is and the one rule behind it, if you want that first.
- [The lifecycle of a ticket](the-lifecycle-of-a-ticket), for a ticket's path across the board, end to end.
- [The board and its columns](the-board-and-its-columns), for what happens in each column and who moves work out of it.
- [One increment and the loop](one-increment-and-the-loop), for what `hatch work` and `hatch go-to-work` do, every flag they take, and how a night ends.
- [The wall, off, on and required](the-wall-off-on-and-required), for signing in and running this somewhere more than one person reaches.
- [Letting the loop merge for you](letting-the-loop-merge-for-you), for what has to be true before an approved pull request merges with nobody watching.
- [Hatch on your phone](hatch-on-your-phone), for installing it as an app, and what it can and cannot do there.
- [Hatch in Slack](hatch-in-slack), for connecting a Slack workspace and setting channels up as rooms, from no app to a test message.
- [The agent block](the-claudemd-block), for the block to paste into this repository's own `CLAUDE.md` or `AGENTS.md` so an agent can reach the board.
