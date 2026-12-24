---
description: Take a ticket off the board, branch, implement it, push, and report back on the ticket
argument-hint: "[AER-12]  (omit for the top of todo)"
allowed-tools: Bash(./scripts/hatch.sh:*), Bash(git:*), Bash(make:*), Read, Edit, Write, Grep, Glob
---

Work one Hatch ticket end to end. `scripts/hatch.sh` is the client; read its
header if a call is not obvious.

(From a terminal, `./scripts/hatch.sh work` does this and chooses its own model
and effort from the ticket's playbook. This command is the hands-on version:
same flow, this session, no spawn.)

## Which ticket

$ARGUMENTS

If an issue key was given above, that is the ticket. If nothing was given, take
the top of the todo column:

```
./scripts/hatch.sh next
```

If that says nothing is workable, stop and say so — do not go hunting in other
columns.

## Then, in order

1. **Read the brief.** `./scripts/hatch.sh show <KEY>`. The description is the
   brief and its acceptance criteria are the definition of done. If it has
   children, read them too (`./scripts/hatch.sh api GET
   /api/issues?parentKey=<KEY>`) — a story's tasks are the actual work.

2. **Say what you are doing, before doing it.** Move the ticket so the board is
   honest about what is being worked on right now:

   ```
   ./scripts/hatch.sh start <KEY>
   ```

3. **Be on the ticket's branch.** `hatch work` has already put the tree on it:
   the one branch on origin named for the key (`<key-lowercased>` or
   `<key-lowercased>-…`), at origin's tip, with the trunk merged in — and its
   prompt's `## The branch` section says which. Run by hand without `hatch work`,
   do the same yourself:

   ```
   git fetch origin
   git branch -r --list 'origin/<key-lowercased>*'
   ```

   If there is one, `git switch` to it and merge `origin/main` into it; if there
   is none, cut `<key-lowercased>-<short-slug>` from `origin/main`, never from
   local main — another session may share this tree, and a branch cut from a
   local main carries their unpushed commits into your push. If there are two,
   ask which rather than choosing. A branch already merged is finished: cut a
   new one.

4. **Implement it.** House rules apply and are not negotiable for this run:
   build with `make` (`make build`, `make test-api`, `make test-web`) and never
   a bare `dotnet`; run the build, lint and only the tests the change needs,
   named with `API_FILTER` (or `E2E_FILTER` for a screen), `CLI_FILTER` for
   `make test-hatch` and `WEB_APP=<app>` for `make test-web` - the pull request's
   checks run the full API suite; no hardcoded domains, addresses, hostnames or people
   anywhere, including in comments; read the pattern file a plan names before
   writing the thing it patterns; the docs page naming what you changed is
   updated in the same pull request (the House rules in `CLAUDE.md` name the
   tests that refuse an omission).

5. **Green before pushed.** Lint, build and tests green is the floor. If you
   changed anything under `src/Hatch.Web`, render it in the driver as
   `docs/browser-testing.md` describes, then comment the page, the profile and
   what you saw on the ticket. The operator's look still has the last word, so
   say a screen renders only as far as you saw it, never from the build alone.
   Work that is not green still leaves this machine: a branch nobody else can
   see is work the next runner starts again from nothing.

   - If the checks cannot run here at all (a toolchain this machine lacks), go
     on to step 6, push, open the pull request as usual, and say on the ticket
     which check was not run and why. The pull request's own checks are the
     gate.
   - If something is red and you cannot fix it, commit what you have and push
     it in step 6, then comment what is red, what you tried and where you would
     look next, and stop, leaving the ticket where it is. Never put a branch
     you know is red up for review.

6. **Commit and push.** This command is the standing ask for both — the usual
   "never commit unless asked" is satisfied by the invocation, and it covers
   this ticket's work only:

   ```
   git push -u origin <branch>
   ```

   Commit subject in house style: `Area: what changed, as a sentence`.

   If you open a pull request, its title is `<KEY> ` and then that same
   subject (`AER-12 Auth: the first Admin` — no brackets, no second colon), and
   the first line of its description is `[<KEY>](<HATCH_BASE>/issues/<KEY>)`
   and nothing else, then a blank line and the summary. Read `HATCH_BASE` from
   `./scripts/hatch.sh config` when it is not exported. Where the install sets
   a public address different from the one you reach Hatch at, take the line
   `./scripts/hatch.sh work <KEY> --dry-run` prints instead. Never write a
   relative link. Record the pull
   request afterwards with `./scripts/hatch.sh pr <KEY> <url>`.

7. **Report back on the ticket, not in the chat.** The ticket is where somebody
   looks in six months:

   ```
   ./scripts/hatch.sh comment <KEY> "<branch>, <sha> — what landed, and what did not"
   ```

8. **Leave it in progress.** Never move a ticket to a terminal column; only the
   operator decides that something shipped. `hatch.sh` will refuse anyway.

## If you cannot decide

A product call, a name that will be lived with, a tradeoff with no technically
correct side — not yours to choose, and not to be guessed at either. You are in
a session with somebody in it, so ask them. Put it on the ticket as well:

```
./scripts/hatch.sh ask <KEY> "the question, in one sentence" \
    --recommend "The one you would take: what it means, and what it costs" \
    --option    "The alternative: what it means, and what it costs"
# ...ask me the same thing here, then record what I say
./scripts/hatch.sh answer <KEY>
```

Name the choices with `--option` wherever the decision is a choice between
things you can already name — they become pressable in the web UI and numbered
at a terminal, and the label becomes the answer text. Prose is for the
genuinely open-ended.

Recording it is not ceremony. An unanswered question blocks the ticket from
being dispatched at all, so a question filed and left unanswered strands it —
and a decision made only in this chat is a decision the next session, headless
and six weeks from now, will make differently.

Anything the repository can settle, settle by reading the repository first.

Finish by telling me the key, the branch, the sha, and anything you left
undone.
