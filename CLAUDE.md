# Working on Hatch

Notes for Claude. Read [`README.md`](README.md) for what Hatch is,
[`docs/ethos.md`](docs/ethos.md) for the one rule that constrains every commit
(*nothing in this repo may be true of exactly one installation*), and
[`docs/hatch.md`](docs/hatch.md#section-index) for the tracker every ticket
below comes off. The file is larger than a context window, so find the
section you need in the index at its top, or by searching the file with
`grep -n`, and read that section alone, from its heading to the next heading
of the same level — never the whole file.

## Hatch: the ticket is the unit of work

[Hatch](docs/hatch.md#summary) is the house project tracker, at `hatch.${DOMAIN}`. It is
where work is described, and it is reachable programmatically — so a link to a
ticket is a complete instruction, and the ticket is where the answer goes back.

`hatch` is the calls a working session actually makes — `board`, `next`,
`queue`, `changelog`, `runners`, `show`, `comments`, `todos`, `start`, `move`, `comment`, `pr`, `landed`,
`depends`, `split`, `area`, `readiness`, `capability`, `serves`, `attachment`, `one-pr`, `dangerous`, `stopgap`, `pick`, `omit`, `recuse`, `dream`, `known-failure`, `trunk`, `ask`, `questions`, `answer`, `config`, `work`,
`go-to-work`, `do-my-work`, and `api` for everything else. It finds a column
by name rather than by id, on the letters and digits alone, so `todo` reaches
the column the board calls `To Do`.
Prefer it to raw `curl`; the raw calls below are what it is doing. `hatch
--help` lists the surface, and every subcommand takes `-h` for its own.

`--mine` on `work`, `go-to-work` and `queue` narrows to the caller's own
tickets — assigned to the person the calling key belongs to, or to the key
itself — never to a person's tickets generally: plain `go-to-work` still skips
every person's own, exactly as it always has. `hatch do-my-work` is exactly
`go-to-work --mine`, for a friend on a smaller budget who wants to spend it on
their own tickets and nobody else's. Whose tickets a key's `--mine` reaches is
set by an admin on the Runners page, never by the key itself.

It is one program — [`src/Hatch.Cli`](src/Hatch.Cli), published as a single
binary for macOS, Windows and Linux — because an operator who clones Hatch has
no copy of this repository's scripts on their `PATH`. Only `work`,
`go-to-work` and `do-my-work` need to be run inside a git checkout.

**In this checkout, [`scripts/hatch.sh`](scripts/hatch.sh) reaches every one of
those commands**, finding or building the binary and handing over. Use it where
`hatch` is not installed; the two are the same commands and the same arguments,
and this file writes `./scripts/hatch.sh` below for exactly that reason. In
Windows PowerShell or PowerShell 7 it is [`scripts\hatch.ps1`](scripts/hatch.ps1),
the same door and the same supervisor; where the execution policy refuses
scripts (the Windows client default), run
`powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\hatch.ps1 <command>`,
or allow the account once with `Set-ExecutionPolicy -Scope CurrentUser RemoteSigned`.
A session on Windows runs its commands in Git Bash, where `hatch.sh` runs the
built `hatch.exe`.

Access is an API key — `Authorization: Bearer hatch_ak_…` — read from three
layers, highest first: an exported `HATCH_BASE`/`HATCH_KEY`, then
`scripts/.env` in this checkout (ignored by git), then the per-user file
`hatch config` writes. **The key lives outside the artifact**: never a tracked
file, never a value in a commit, never pasted into a plan or an issue. Hatch is
headed for release to other operators, and a credential in the artifact is one
operator's credential inherited by everyone who clones it. The key reaches
only the `/api/*` routes that accept a key, so a `403` means the key is working and the
route is not one a key may take — ask the operator.

A loop needs a key, wall on or off: a runner's name is its key's. Keyless calls
against a Hatch with its wall off read as the local person, never a program. So a
`401` says which of two things happened: a key that was sent and refused, or no
key against a Hatch that wants one.

### If the loop spawned you

**This is most likely how you got here.** `go-to-work` (or `do-my-work`, the
same loop narrowed to one person's own tickets) runs increments back to
back — the next actionable issue, one increment, ask again — so assume nobody
is reading the terminal, and that the next increment starts the moment yours
ends. Most of what used to be said here travels in the prompt itself now,
since an operator who clones Hatch has no copy of this file — what is left
below is what the prompt does not carry.

- **The tree's state is the prompt's `## The branch` section**, not this
  one — it overrides any branching instruction in the playbook, including
  cutting a branch it did not name. It is also where a trunk-landing
  increment learns it has no pull request to open: the section says the
  project lands on the trunk and to cut nothing, and the prompt's `## Landing
  on the trunk` then stands in for `## Opening a pull request`.
- **A hop may have carried the ticket here unread** — express, a sub-epic or
  child whose epic is already running (`docs/hatch.md#the-hop`). A top-level
  epic is never carried this way.
- **What you leave is put right, but never pushed, for you.** The loop aborts
  a half-done merge and stashes the rest, recoverably. A tree it cannot
  reset ends the night, so clear a conflict before you stop.
- **The merge train runs beside you.** An approved pull request - yours or
  another ticket's - can merge with no increment and no session the moment
  its branch is current and its build is green: see
  [the merge train](docs/hatch.md#the-merge-train). A ticket you are
  working may already be merged under you by the time you next look at it,
  and that is not a race to fix - it is the design.
- **A ticket that does not move is a stall.** The first in a row is let go
  quietly, with a comment saying why; the second is marked stalled and sits
  fifteen minutes before the board resumes it on its own, until it has
  stalled enough times in a row to hold for a person instead. Filing issues
  under it counts as progress either way.
- **Say what has to land in order**, which column order does not:

  ```
  ./scripts/hatch.sh depends AER-13 AER-12   # AER-13 waits on AER-12
  ```

  Gates the one move into the column where code gets written; everything
  left of that still files and still lands in the backlog.
- **`./scripts/hatch.sh queue`** prints every issue a pass would look at and
  why, or that it is clear. A column with no playbook looks finished from
  outside and may not be.

A playbook edit is refused by the API on purpose — propose it instead with
`hatch api POST /api/playbook-proposals`, and say so on the ticket.
Work on the loop itself (`src/Hatch.Cli`, `scripts/hatch.sh`,
`scripts/hatch.ps1`, `src/Hatch.Contracts`) restarts the loop rather than
waiting for the next night.
[`docs/hatch.md`](docs/hatch.md#what-makes-an-issue-actionable) has what
makes an issue actionable at all.

### When a decision is not yours to make

The prompt's `## When you cannot decide` section carries this in full —
name the choices, one call per question, then stop. Nothing here repeats
it; `./scripts/hatch.sh ask AER-12 "..." --reason <why>` is the call it describes.

### Given a ticket

A `hatch.${DOMAIN}/issues/AER-12` link, or a bare `AER-12`:

```
GET  ${HATCH_BASE}/api/issues/AER-12          # title, description, specification, status, parent, children
GET  ${HATCH_BASE}/api/issues/AER-12/comments
GET  ${HATCH_BASE}/api/issues/AER-12/questions?open=false   # decisions asked for, and given
GET  ${HATCH_BASE}/api/issues/AER-12/events   # what has happened to it, newest first
```

Read it, then get to work. The brief is the Specification where the ticket has one and the
description where it has none. The description is the person's: a session writes the
Specification and never the description.

### Filing work: see `docs/hatch-planning.md`

An increment that **files or reshapes work** — an epic into stories, a story
into tasks, dating something that cannot start yet, or moving a batch — reads
[`docs/hatch-planning.md`](docs/hatch-planning.md) first: `POST
/api/issues` with a `parentKey`, the `readyAt`/`dueAt` dates, the
`issues` filters, the bulk endpoint, and the `/api/plan` reads that say
how far along a project is.

A separate file, since an implementation increment never needs it and this
one loads on every increment. Two rules from it matter enough to repeat:

- **New work is a work ticket** (`"type":"work"`); one too big to build in one go
  takes smaller work tickets beneath it, at any depth. An epic still takes
  stories, and a story tasks. Plan on the ticket, not in a chat log — acceptance
  criteria go in the Specification, in a form somebody else could check.
- **Filing stories in order is not saying they are ordered.** Work that must
  land in sequence says so with `./scripts/hatch.sh depends`, one call per edge.

### Implementing a ticket

- Move it to **in progress** before starting — that is the board's whole job.
  Use `./scripts/hatch.sh start AER-12`: it moves the ticket and, outside the
  loop, marks it local so no runner takes it. A session the loop spawned only
  moves it.
- A plan or a note a session adds to the ticket goes in the Specification, never
  the description: the description is the person's, and they may always edit it.
- `POST /api/issues/AER-12/comments` with the commit sha and branch —
  the ticket is where somebody looks in six months.
- Record a pull request with `./scripts/hatch.sh pr AER-12 <url>`, named the
  way the prompt's `## Opening a pull request` section says.
  In a project that lands on the trunk there is no pull request to record:
  `./scripts/hatch.sh landed AER-12 [<sha>]` records the sha AER-12's work
  reached the trunk at, per repository (in this checkout's own origin remote
  unless `--repo` names another), and the prompt's `## Landing on the trunk`
  says when to run it.
- **Write the ticket the way a person would read it.** A title is a handful of
  words: "Tickets in a human voice", not "Weave: more human voice". A story
  opens with one sentence saying who gets what; an epic opens with a short
  summary. Sentences are short and name no coined things. A comment leads with
  the outcome, then the sha and branch. The rules are in
  `src/Hatch.Web/apps/hatch/docs/issues.md`, under "How a ticket reads".
- **Never move a ticket to a terminal or deferred status** — only the
  operator does, or the board itself, carrying a pre-approved parent
  through with no session (the close hop); a deferred status stays the
  operator's alone, with no exception. The prompt's "Where this increment
  ends" section names where this one stops.
- **Never move a ticket into a protected column** — only an owner or
  approver does, or the board itself, carrying a pre-approved issue through
  with no session (the approve hop), since a pre-approval is that owner's
  or approver's own permission given in advance. A `403` there is the gate
  working, the same as a `key_not_accepted` refusal (see "The key").
- **End by saying what you did**, in the `work-log` block the prompt's
  closing section describes — `hatch` lifts it into the work log row.

Every one of those calls writes an event carrying the key's name as the actor,
so the trail says who did what without anybody being asked to record it.

## House rules

- Build with `make` (`make build`, `make test-api`, `make test-web`), never a
  bare `dotnet` — the npm step needs the shell profile. **Run the build, lint
  and only the tests the change needs**, not whole suites: name them with
  `API_FILTER` (`make test-api API_FILTER=PartProposalsTests`, and the same for
  `make test-api-db`), or `E2E_FILTER` for a screen's browser cases. `CLI_FILTER`
  narrows `make test-hatch` the same way, and `WEB_APP=<app>` runs `make test-web`
  for one app. The pull
  request's checks run the full API suite; a plan names the tests its change needs.
  `.hatch/dependencies.json` is the machine-readable form of what a build needs;
  a build that starts needing something new updates it in the same change.
  **It is also the gate that decides which runners may work this repository**:
  an id no live runner advertises (`hatch runners`) locks every runner out,
  including from the ticket that would undo it. Never add an id or raise a
  version in an increment — propose it on the ticket and stop for the
  operator. **`postgres` is not a dependency of this repository**: the database
  comes from `docker compose`, which `docker` covers. A ticket that says
  otherwise is stale; ask, don't follow it. An entry missing from the file was
  removed on purpose until `git log` says otherwise.
- A migration only adds; read `docs/migrations.md` before writing one.
- Never commit unless asked.
- No hardcoded domains, addresses, hostnames, or people, anywhere — including
  in plans and comments. See [`docs/ethos.md`](docs/ethos.md).
- Lint, build and tests green are the floor. A change under `src/Hatch.Web` is
  also rendered in the driver ([`docs/browser-testing.md`](docs/browser-testing.md)),
  and the ticket gets the page, the profile and what was seen. The operator's
  own look is still the last word: never claim a screen works from the build
  alone.
- The docs are part of done. A change to a primary-nav page, a `hatch` command
  or flag, a `HATCH_*` variable, a column flag or an `/api` route updates
  the docs page naming it (`src/Hatch.Web/apps/hatch/docs/`) in the same pull
  request. The `docsCoverage.*.test.ts` files beside
  `src/Hatch.Web/apps/hatch/src/lib/docs.ts`, `CliReferenceDocsTests` and
  `ApiReferenceDocsTests` refuse the omission, and their failure says which
  page and which word.
