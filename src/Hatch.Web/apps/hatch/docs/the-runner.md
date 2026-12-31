---
title: The runner
section: Running agents
order: 10
summary: Getting the runner onto your machine, pointing it at a board, where its settings and its name live, and the commands that read and drive the board by hand.
---

The board is a board; the **runner** is what works the tickets. It is one
binary, `hatch`, it runs on your machine, and it talks to this Hatch over HTTP.
It works tickets, one increment or a loop of them ([one increment and the
loop](one-increment-and-the-loop)), and it reads and drives the board from a
terminal. The same runner as a container is *The container runner*.

## Getting it

**Agents → Get the runner** ([`/runner`](/runner)) offers
this platform's download first, with the others underneath for the machine you
are not sitting at, and prints the revision it was built from. That is the same
build as the page serving it, so the two are never a version apart. Four
platforms are built: `win-x64`, `osx-arm64`, `osx-x64` and `linux-x64`.

On a Hatch with the wall up, a signed-in person makes the runner's key from **Agents →
Runners → Create runner** - a user for themselves, an admin for anyone. The secret is shown once, with the `hatch config
--origin` and `hatch config --key` commands that take it (see [Runners and their
keys](people-roles-and-keys#runners-and-their-keys)). That key can also fetch
its own platform's build straight from `/api/runner/download/<rid>`, and check
it against the `sha256` `/api/runner` lists beside it.

Put the file on your `PATH` as `hatch` (`hatch.exe` on Windows). On macOS and
Linux it needs marking executable first:

```
chmod +x hatch
```

The binary is self-contained: nothing else needs installing to run it, not
.NET, not Node, not `jq`. It needs `git`, and the agent CLI it spawns, logged
in: `claude` by default, or `codex`, `grok` or `ollama` when `HATCH_AGENT` or
`--agent` says so. In a checkout of Hatch itself, `scripts/hatch.sh` (`scripts\hatch.ps1`
in PowerShell) finds or builds the binary and hands over, so nothing needs
installing first — the wrapper itself needs the .NET SDK, and bash 3.2+ or
PowerShell 5.1+. `make build-hatch` builds the binary once so every command
after is fast, and `make publish-hatch` produces the four platform binaries
the Runner page serves.

A runner downloads once. A downloaded `hatch` running a loop can be moved to a
newer build of the board it works for: it fetches the build with the runner's
own key, checks it, and runs the loop's next restart from it, and on any failure
carries on with the build it had. Builds are kept at `versions/<sha>/`, and each
board's record of its current and previous build is in `boards/`, both in the
per-user folder (the one `hatch config` writes to). Deleting `versions/` by
hand is safe: the next start runs the downloaded file itself, and the board is
asked again.

A machine keeps only the builds it can still need. After a change of build
succeeds, and at each start, the launcher removes from `versions/` every build
that is not the current or previous build of a board this machine has run a loop
against in the last thirty days, and that nothing is running. "Running" covers
another loop on the same machine, each member of a `--runners` set, a session's
`hatch` calls and its hooks, and a plain command in flight. A download that was
never finished is removed once it is a day old. Nothing outside `versions/` is
ever removed, and the launcher's own file never is. A build that cannot be removed
is left, tried again at the next change of build and the next start, and costs the
night nothing; the launcher says so in one line, once.

A plain command runs on that build too. `hatch board`, `hatch show`, `hatch
work` and every other command except the loop's own, typed outside a loop, is
handed on to the build recorded as current for the board the call is aimed at
(the profile, then an exported variable, then `scripts/.env`, then the per-user
file, as for any call), with the same arguments, and the downloaded file waits
for it. Where no build is recorded for that board, or the call names no board,
it runs the newest build kept: the one whose file was written last. It never
reaches the network to decide, never downloads and never changes which build a
board is on. Where nothing is kept, or the build chosen is the downloaded
file itself, the downloaded file answers the command. A recorded build that is
gone, or will not start, does not stop the command: the downloaded file answers
it and says so in one line on standard error. A build that starts and then
fails has given the command's own result, and is not retried.

The exit code, the three streams and the terminal pass through untouched, so
`hatch answer`, the prompts of `hatch config` and `hatch work -i` work as they
always did, and a pipe into or out of `hatch` still works. A signal is passed on
once and then waited for. The one thing that does not pass through exactly is a
child a signal ended on Linux or macOS: the downloaded file answers its exit
code, 128 plus the signal, and does not die of the signal itself. The cost is
one more process start. `go-to-work`, `do-my-work`, `version`, `inbox` and
`hatch --help` are not handed on; nor is a checkout through `scripts/hatch.sh`
or `scripts/hatch.ps1`, a build nobody stamped, or the container image's build.
A build that was handed a command never hands it on again.

The `hatch` on your `PATH` also keeps itself current, so the download is for good.
When the loop starts as a launcher, before anything else, it looks at the builds
kept under `versions/` that a board's record names as current. If one has a higher
sequence than the launcher, the launcher makes the file at its own path that build
and carries on as it, and says one line: `hatch: updated itself to build <sha>`.
It reads the sequence by running the kept build's `version`. After a change of
build in the middle of a night it does the same for the build it has just kept.
Newer means a higher sequence and nothing else: a board that rolls back moves the
loop's build and leaves the launcher alone, and with two boards on different
builds the launcher becomes the newer.

The new file is written beside the old one, run once from there and asked for its
revision, and only then put in place, so a copy that will not run replaces
nothing. On macOS and Linux a change of build in the middle of a night replaces
the process itself in its own place: the process id, the terminal, the arguments
and the night's state are the same on the far side, and the next loop starts as
it would have. On Windows a running file cannot be overwritten, only renamed, so
the launcher renames its own file aside (as `hatch.exe.old-<n>`), puts the new
build at the path and carries on as it was; the next start runs the new file. At
a start it starts the new file once and waits for it, passing its exit code on,
and there is never more than that one extra process. The file left aside is
removed at a later start. A copy or rename that fails, such as a folder on `PATH`
you cannot write to, never ends a night or stops a command: the launcher says one
line why, once per start, and carries on with the build it has.

If the `hatch` on your `PATH` is a link, the launcher follows it: the file the
link points at is replaced, and the link is left as it was. A build nobody
stamped, a checkout through `scripts/hatch.sh` or `scripts/hatch.ps1`, a file
named by `HATCH_RUNNER_BIN` and the container image's build never replace
themselves. A launcher older than version 3 cannot do any of this; the board
shows it as behind, and it needs one last download.

**Which build a runner is on.** Every loop's heartbeat carries the revision and
commit count it was built from. A runner's row reads them from its live loops
and shows the one furthest behind, so a runner with one loop on an old build
reads as behind however current its other loops are. `hatch runners` closes the
runner's own information with `  build 6d2f2f0 #8264 behind the board`, and says
`current` or `ahead of the board` where that is so, and only the revision where
the board cannot say. A runner with no live loop keeps the build its last row
held. `hatch runners --json` carries the same as `revision`, `sequence`,
`builtAt`, `boardDrift` and `sourceDrift`.

**How often a loop looks at the merge trains.** Every loop's heartbeat also
carries its `--merge-interval`, the seconds it waits between looks, so the board
knows the real number rather than guessing one. A loop the board has told it
drives no project waits at least 30 seconds between looks, whatever it was
started with, since there is no train for it to drive; a project named for it
ends that wait at once. A runner older than the field
sends none, and the board keeps what it last heard.

A loop leaves a parked ticket alone: the board answers it as held, so no merge, update, move or pull request is made for it, on an older `hatch` too. A merge made by hand on the forge is still reported. See [the merge train](review-pull-requests-and-the-merge-train#the-merge-train).

**Finished test runs.** On the same ticks the driver of a project also reads
the finished CI runs of its repositories, for the tests that passed only on a
second try, and reports them to the board. It looks at each checkout every
5 minutes, reads the checks of at most 10 runs a look, takes none older than 7
days, and leaves out runs from forks. See
[tests that need a second try](review-pull-requests-and-the-merge-train#tests-that-need-a-second-try).

That page carries a command reference beneath the download, so a person who
has just downloaded `hatch` has it in front of them. The whole reference is
the [CLI reference](cli-reference).

## Which agent it spawns

Install and sign in to the one the runner will spawn, then name it with
`HATCH_AGENT` or `--agent`. Vendor install lines move; the vendor's page wins
over the line here.

| id | install | signing in | needs |
| --- | --- | --- | --- |
| `claude` | [Claude Code setup](https://code.claude.com/docs/en/setup) | `claude auth login` | A Claude Pro, Max, Team or Enterprise plan, or a Console account; the free claude.ai plan has no Claude Code |
| `codex` | [Codex CLI](https://learn.chatgpt.com/docs/codex/cli) | The first run of `codex` offers *Sign in with ChatGPT*, or set `CODEX_API_KEY` | See the vendor's page for which plans include it |
| `grok` | [Grok Build](https://docs.x.ai/build/overview) | Run `grok` once for the browser sign-in, or set `XAI_API_KEY` | No plan is named here: see the vendor's page |
| `ollama` | Runs through the `codex` CLI: install `codex` | None: there is no account | An Ollama server reachable at `HATCH_OLLAMA_HOST` ([Reaching an Ollama](the-container-runner#reaching-an-ollama-outside-the-container)) |

The install lines, as the vendors print them today:

```
curl -fsSL https://claude.ai/install.sh | bash          # claude
irm https://claude.ai/install.ps1 | iex                 # claude, Windows
curl -fsSL https://chatgpt.com/codex/install.sh | sh    # codex
curl -fsSL https://x.ai/cli/install.sh | bash           # grok
irm https://x.ai/cli/install.ps1 | iex                  # grok, Windows
```

An unattended `claude` session writes its prompt cache at the five-minute rate,
which costs less than the hour's unless a session waits over five minutes
between turns. Export `CLAUDE_CODE_PROMPT_CACHE_TTL=1h` on the runner to ask for
the hour instead; Hatch sets nothing when that variable,
`FORCE_PROMPT_CACHING_5M` or `ENABLE_PROMPT_CACHING_1H` is already exported. See
[the environment variables](environment-variables#not-hatchs-own).

## Pointing it at a board

Bare `hatch config` asks, in order, for the origin, the key (read without
echo), the agent, and the path of that agent's CLI. Enter keeps what is shown
in brackets. It writes the answers to a per-user file, so it follows you
between checkouts and you do it once. The asking needs a terminal: redirected
or scripted, bare `hatch config` refuses and exits 1 rather than hang on a
prompt nobody can answer.

An empty origin is refused, and so is one without `http(s)://` in front of it.
Leaving the key blank probes that origin with no key. Against a wall-off
board it offers `Create a runner on this board? [Y/n]`, then a suggested
`Runner name`, and mints a fresh key under that name - written here as this
checkout's key, with no owner until an admin sets one; a name already taken
refuses and writes nothing. Against a wall that is on, the probe is refused
outright and `hatch config` says there is no key - a signed-in person creates the
runner on the Runners page, then `hatch config --key <key>` picks it up. A
key that does not start `hatch_ak_` prints a warning but is carried on
anyway, since the call that follows is the one that actually knows whether
the board accepts it.

Each flag writes one thing and asks nothing:

- `--origin <origin>` writes the origin alone, leaving the key and everything
  else as it was. It is what the Runner page's first line pastes.
- `--key <key>` writes the key alone, and needs an origin already set. A key on
  a command line stays in shell history; the prompt does not, so prefer the
  prompt on a machine other people can read.
- `--repo <path>` also serves that checkout, for a loop with no checkout of its
  own. It is repeatable; each path must exist and carry a `.git`, or nothing is
  written. Bare `--repo` clears them.
- `--workspace <dir>` names a directory this runner owns entirely, where it
  clones every repository the board binds that it has no checkout of.
  `--workspace off` never clones. A workspace may not sit inside a named
  checkout, nor a named checkout inside it: a clone under a tree being reset is
  two owners of one path. A checkout at the depth a clone sits at
  (`<workspace>/<host>/<owner>/<repo>`) is one of the workspace's own clones,
  not a second owner, so a session the loop starts in a clone can run `hatch`
  with the workspace set.
- `--here` writes this checkout's `scripts/.env` instead of the per-user file,
  for every write above. The checkout's git must already ignore the file.
  Refused outside a checkout, or combined with `--show`.

An origin or key write is then tried against the board. If that call does not
go through, the file is still written, so there is something to fix, and the
command exits 1. With the wall off, the key may be blank; with the wall up,
the runner needs one (*People, roles and keys*). A call that goes through
prints `reached <origin> - columns: …`, naming the board's own columns, so the
address and the key are both known good before anything is claimed.

## Four layers

Every setting is read from four places, highest first:

1. an exported variable;
2. `scripts/.env` in the checkout you are standing in;
3. the named profile file, when one resolved (`--profile`, `HATCH_PROFILE`, or the active-profile pointer file), at `<per-user config>/profiles/<name>`;
4. the per-user file `hatch config` writes.

`hatch config --here` writes the second layer directly - every other write
mode writes the fourth ([`config`](cli-reference#config)).

`hatch config --show` prints where that file is, so no path is written here.
It is mode 600 wherever the platform has modes; on Windows it inherits the
directory's ACL. A blank value is the same as unset. A flag beats every layer
for its run: `--repo` on `work` or `go-to-work` replaces `HATCH_REPOS` rather
than adding to it.

**Where the profile layer lives.** A profile is the file
`<per-user config>/profiles/<profile-a>`; its name is letters, digits and
hyphens, nothing else. The active profile is the one-line file
`<per-user config>/profile`, and that pointer is what `hatch use` moves
([`use`](cli-reference#use)). `--profile <profile-a>` or an exported
`HATCH_PROFILE` pins one run to a profile instead, and a pinned run ignores the
pointer. A name that resolves to no file refuses the run
(`no such profile "<profile-a>" - looked in <per-user config>/profiles`); a name
given nowhere is not a refusal, it is the no-profile fold of the other three
layers.

**The pairing rule.** `HATCH_KEY` answers only from the layer `HATCH_BASE` came
from. A key in any other layer is ignored, with a line saying which file held
it:

```
hatch: HATCH_KEY in <checkout-a>/scripts/.env is ignored - HATCH_BASE comes from <per-user config>/profiles/<profile-a>, and a key goes with its origin. Set both in <checkout-a>/scripts/.env, or neither.
```

The line is printed only when the ignored key's layer has no `HATCH_BASE` of its
own, names a different one, or names one that cannot be compared with the
winning origin (a value that is not a URL). A layer that names the same origin
is silent, since that key could only ever go to the same board; the origins
match when scheme, host, port and path agree, ignoring case and a trailing
slash. `hatch config --show` still marks every ignored key.

An exported key gets `Export both, or neither.` in the same place. So a layer
that names an origin and no key is keyless on purpose, and `hatch config --here
--origin <origin>` alone leaves that checkout keyless - give it a key in the
same call, or none. *Several runners on one machine* has this in a recipe.

**Board-bound names.** While a profile is active, the per-user file is not
consulted for `HATCH_BASE`, `HATCH_KEY`, `HATCH_WORKSPACE` and `HATCH_REPOS`:
they belong to one board, so the profile answers for them or nothing does,
and `--show` marks each of them
`(profile active: the per-user file was not consulted)`. The machine-bound
names - `HATCH_AGENT`, the three CLI paths, `HATCH_OLLAMA_*` and
`HATCH_BASE_BRANCH` - still fall through to the per-user file, since they
describe the machine rather than the board.

Both files are parsed, not sourced: a `KEY=value` line, blanks and `#`
comments skipped, one layer of matching quotes stripped off the value. An
empty value never wins over a layer beneath it that is set, and a name not on
the allowed list is ignored with a line saying so, rather than silently.

Eight settings are read from the environment only: `HATCH_HEARTBEAT`,
`HATCH_RETRY_SECONDS`, `HATCH_ROOT`, `HATCH_NIGHT_STATE`, `HATCH_LAUNCHER_VERSION`,
`HATCH_LAUNCHER_PATH`, `HATCH_RTK` and `HATCH_PROFILE`. A file line naming one of
them is ignored, with a warning that says so. `HATCH_NIGHT_STATE` and the two
launcher variables are set by whatever stands over a loop (`scripts/hatch.sh`,
`scripts/hatch.ps1`, or a downloaded build's launcher) and never by a person.
`HATCH_BASE_BRANCH` has no `config` flag: export it, or put it in
`scripts/.env`.

A profile with no `HATCH_WORKSPACE` of its own does not share the no-profile
default: it gets its own `hatch/workspaces/<profile>` directory, beside -
never inside - the no-profile `hatch/workspace`, so a clone in the one can
never collide with a profile subdirectory in the other.

These are the settings `hatch --help` lists, with their defaults:

```
HATCH_BASE           the origin of your Hatch
HATCH_KEY            hatch_ak_...; optional against a Hatch with its wall off
HATCH_CLAUDE_BIN     the claude CLI, if it is not on PATH
HATCH_CLAUDE_TOOLS   the tools an unattended claude session starts with (default: Bash,Read,
                     Edit,Write,Grep,Glob,Monitor,TaskStop; `default` is claude's full set).
                     With a list, account connectors are off for the session
                     (ENABLE_CLAUDEAI_MCP_SERVERS=false); export it as true to restore them
HATCH_CODEX_BIN      the codex CLI, if it is not on PATH
HATCH_GROK_BIN       the grok CLI, if it is not on PATH
HATCH_AGENT          claude, codex, grok or ollama (default: claude)
HATCH_BASE_BRANCH    the trunk go-to-work resets to between increments
HATCH_ROOT           the checkout to work in (default: upwards from here)
HATCH_REPOS          checkouts a loop with no checkout of its own serves,
                     joined on : (Unix) or ; (Windows)
HATCH_WORKSPACE      where it clones what the board binds (unset: a per-user
                     default; off: never clone)
HATCH_LOG            where its log goes (on: the logs folder beside the
                     per-user file; a directory; unset or off: no log). A
                     work or go-to-work run keeps one file there, named on
                     its first line
HATCH_DANGEROUS      off: refuse work flagged dangerous (on or unset: take it)
HATCH_MODELS         the models this runner advertises, comma-separated
                     (default: the agent's)
HATCH_HAS            what this machine has that detection cannot see,
                     comma-separated (default: nothing)
HATCH_HEARTBEAT      seconds of silence before the renderer says what it is
                     waiting on (default: 20)
HATCH_RETRY_SECONDS  seconds a call keeps retrying Hatch (default: 90; 0 for
                     one try)
HATCH_NIGHT_STATE    where a night's totals are handed to the loop that
                     restarts into; set by the wrapper scripts and by a
                     download's launcher, never by a person
HATCH_LAUNCHER_VERSION  which version of the launcher started this loop; the
                     launcher sets it, and a person never does
HATCH_LAUNCHER_PATH  the launcher's own file; the launcher sets it, and a person
                     never does
HATCH_BUILD_HOLD     builds the launcher will not move to, sha=unix seconds or
                     sha=never; the launcher sets it
HATCH_BUILD_NOTE     one line the launcher has the child say at start; the
                     launcher sets it
HATCH_LAUNCHER_HANDOFF  1 on the process a launcher started in its own place, so
                     it does not look for a newer build again; the launcher
                     sets it
HATCH_LAUNCHER_RESUME  the night's directory, for a launcher that took over from
                     another at a change of build; the launcher sets it
HATCH_RTK            off keeps RTK's Bash hook out of a session where rtk is
                     on PATH
```

[Environment variables](environment-variables) has the full table.

## What --show prints

`hatch config --show` is the way to see all of that at once. It prints:

- the per-user file's path, and whether it exists yet, and the path of this
  checkout's `scripts/.env`;
- the active profile, and where it came from - an explicit `--profile`, the
  resolved active one, or `<none>`; the `runner:` line below and an unset
  `HATCH_WORKSPACE:` line name it in turn;
- the runner's name, from the key (`<none - no key>` with no key,
  `<unreachable>` when `/api/me` cannot be reached);
- who `/api/me` says the caller is - the key and its owner - or
  `<unreachable>` when there is no origin to ask or the call fails;
- `HATCH_RETRY_SECONDS`, with its layer;
- each setting that can live in a file, with the layer it came from: exported,
  the `.env` path, the profile file `<per-user config>/profiles/<profile-a>`,
  or the per-user file;
- the key masked, never in full;
- `HATCH_REPOS` as a path a line;
- for an unset `HATCH_WORKSPACE`, the directory clones would go to;
- `HATCH_LOG:` as `<unset - no log>`, `off - no log`, or the folder the log
  goes to (the `logs` folder beside the per-user file, for `on`);
- `HATCH_DANGEROUS:` as `<unset - takes dangerous work>`, `on - takes dangerous work`,
  `off - this runner refuses dangerous work`, or a bad value with the sentence that refuses it;
- `HATCH_MODELS:` as a comma-separated list, `<unset - the agent's default>`, or a bad
  value with the sentence that refuses it;
- `has:` - what detection found merged with what `HATCH_HAS` declares, `id` or
  `id version`, comma-separated, or `none`;
- `missing:` - everything neither detection nor `HATCH_HAS` found, comma-separated,
  or `none`. Detected here quietly: an absent id prints no line on stderr the
  way it does for a beat;
- `<id> via:` - one line for each detected id that was asked of the shell or
  fell back to `PATH`: the shell's own invocation, as `zsh -l -i +m`, or
  `PATH - <why>` with the reason the shell did not answer. An id that was not
  found gets none, since `missing:` has it. No line at all on Windows, or with
  no usable `SHELL`;
- a note after the line it explains, when a value was passed over or never
  looked for. `<layer>` is `exported`, a file path, or the profile path:

  ```
  HATCH_KEY: …  (ignored: <layer> holds a key, but HATCH_BASE comes from <layer> - set both there, or neither)
  ```

  That is the pairing rule.

## What a runner advertises

A runner tells the board three facts, each owned differently. *Tags* are a
person's decision: set only on the Runners page, by a `PATCH` on the row,
never by the CLI - the row is where they live. *Models* -
what its agent can spawn - and *has* - what its machine has - are
detections instead: every beat overwrites the row, and no page or `PATCH`
edits them, so a value can never say a machine has a tool it does not. Each
of the three is judged on every dispatch read (`hatch queue`, `next`, `work
KEY`, the loop's own pass) and never on a hop, and each is opt-in on the
wire: a caller sending no `model=`/`agent=` or `has=` is folded by nothing for
it, which is why an older CLI and the issue page are unaffected. Tags are the
exception: a caller sending no `tag=` is judged on the tags of the API key it
called with, so `hatch queue` and `hatch work` run by hand see what a loop
under the same key sees (a `tag=` sent replaces them, never joins them; a key
with none set still advertises none). A call with no key and neither `tag=`
nor `dangerous=` sent is the board's own scan and is judged on no tags at
all, so a person's board-wide read folds nothing on tags.
[Models](#models) and [Has](#has) below have each detection in full. The
accelerator is a third detection on the same terms: read once per process, every
beat carries it (the backend, the device count and the memory total across
devices), and it is never a person's to set. A runner reports it only where its
Ollama is on its own machine, and `hatch runners` prints it beside `has`. A
container `hatch image build` built advertises two more facts with no
detection of its own, read once at start the same way the six [machine
facts](#what---show-prints) are: the dependency set it was baked with, which
[Has](#has) below says joins `HATCH_HAS`, and the image reference itself -
[Image](#image) below.

A tag is a word a project's, a ticket's, or one of its ancestors' runner tags
require. A project that requires `gpu` is only worked by a runner that carries
`gpu`, and a ticket or an ancestor that requires a tag of its own adds to the
project's, never away from it - a runner must carry the whole union. A column
may require tags of its own too, union'd in the same way, and gating every
move out of it. The union gates every move a runner is handed, in every
column and on every hop - a tag says which runner may work a ticket, not only
which may write its code. **Tags are set only on the Runners page** - a
`PATCH` on the row, never the CLI - and that is where they live. The loop
reads them back on every heartbeat and adopts them, saying so once
(`hatch: the board set --tag ...`).

A runner carries at most 8 tags. Each is at most 32 characters, with no space
or comma inside, and is trimmed and lowercased. A tag that breaks the rule
is refused by the Runners page with the rule's sentence.

A runner that falls short of what a project requires is not refused outright:
`hatch queue` folds the row and says what is missing, by name — *"AER-12 is
worked only by a runner advertising macos and xcode - this runner
advertises linux"* (*"... advertises none"* for a runner with no tags at
all; a call with no key and no `tag=`/`dangerous=` folds nothing here at
all, rather than reading as advertising none).

### Models

A runner can say which models it offers. `HATCH_MODELS` is a comma-separated
list - aliases (`haiku`, `sonnet`, `opus`, lowercased) or pinned ids - trimmed
and deduplicated, at most 100. It is read from the same four layers as any
other setting, and unset means the agent's default.

```
HATCH_MODELS=haiku,sonnet
hatch config --models haiku --models sonnet
```

`--models` is repeatable, and bare `--models` clears them. A comma inside one
value is refused (`--models haiku,sonnet` is one unknown id, not two), with
nothing written. So is a pinned id of a different agent than `HATCH_AGENT`
(blank is `claude`): `"qwen3-coder:30b" is an ollama model - this runner's
agent is claude`. A bad `HATCH_MODELS` in a file or the environment refuses
every command with the same sentence, after `hatch: HATCH_MODELS -`. It is
machine-bound, so a profile still reads it from the per-user file.

**What the default is.** Unset, a runner advertises what its agent can spawn:
for claude, codex and grok the four aliases, `haiku sonnet opus fable`; for
ollama the ids its aliases are mapped to (`HATCH_OLLAMA_TIERS`), in alias order, then
the models its server has pulled, sorted, up to 100. An ollama runner with
nothing mapped and nothing pulled advertises none. The loop reads the server's
list again before each beat, so a model pulled or removed during the run shows
on the next beat with no restart; a read that fails keeps the last list and
says so once on the terminal, until a read succeeds again. A pulled name that
is not a valid Ollama id (`name:tag`) is left out rather than refusing the beat.

**A pinned id reaches only a runner that lists it.** Where a runner's list names
pinned ids of its own agent - an ollama runner's pulled models - a row pinned to
another id of that agent is folded from it in `hatch queue`, and the ticket
waits with *no live runner offers* that id when every such runner leaves it
out. A list with no pinned ids (empty, or aliases only, as claude, codex and
grok advertise) is judged by agent alone. A beat carries at most 100 ids, so a
runner with more pulled models is folded for one beyond the cut.

**`HATCH_MODELS` overrides the default only for its own agent.** It was
checked against `HATCH_AGENT`, so a run whose `--agent` flag chose another
agent advertises that agent's default instead of a list that would be refused.

**The loop pulls what the board asks it to hold.** An ollama runner's loop
pulls each model in the beat's `hold` ([Hold](#hold)) that its server lacks,
one at a time, at the top of a pass and ahead of any ticket. While it does, the
runner's line reads `pulling <id>` and the beat carries `pulling: true`; the
loop beats again every `--interval` seconds until the pull ends, and the
server's list is read again after it. A pull that fails is said on the line with
the server's reason and not tried again for an hour. A session never pulls, and
neither does a `--once` run - see [go-to-work](cli-reference#go-to-work).

**A runner can stop offering a model for a while.** Until a time, or for the
rest of the run, a narrowed model is left off the list the beat sends, whatever
`HATCH_MODELS` or the agent's default says, and it is back once the time
passes. A per-model weekly window the `/usage` probe finds spent narrows that
model until the window resets, and the terminal says so once - see [When it
will not run](#when-it-will-not-run). A supervisor restart keeps what is
narrowed; a fresh start forgets it.
Where every model is narrowed the beat sends an empty list, which clears the
row's models, rather than none, which would leave the last list standing.

**Every heartbeat writes the list.** Unlike tags, the board does not own it:
the row carries whatever the last beat said, so changing `HATCH_MODELS` or
pulling a model on an ollama server shows on the next heartbeat: the loop reads
the server's list before every beat, not once at the start. A runner that
has nothing to advertise sends none and leaves the row's list as it was.

**The models and the agent ride on every dispatch read too.** `hatch queue`,
`hatch next`, `hatch work KEY` and the loop's own pass send one `model=` per
model the runner offers - less any narrowed, read afresh each time - and
`agent=` for its agent; a hop sends neither. A move whose model the runner
does not offer is folded for it. The model judged is the one the session would
spawn on: a [pick that lowered it](playbooks#when-one-issue-says-the-matrix-is-wrong-about-it),
or the trunk-bug model for the issue fixing a failing trunk. The fold reads in
the board's own sentence: *"HA-12 in
Breakdown runs on fable - this runner's claude does not offer it"*. So a runner
never claims a ticket only to refuse it. A playbook or an issue pinned to a
model id rather than an alias is choosing an agent, not a list ([model and
effort](playbooks#model-and-effort)); a move pinned to another agent's id is
folded the same way, with the board's own clause after the ticket key, as
`queue` shows it: *"pinned to gpt-6-luna, a codex model - this runner's
agent is claude"*. A runner that offers no list, or has narrowed every
model, sends no `model=` and the board judges the agent alone.
`hatch runners` closes a row with `  models haiku sonnet` and then `  has
dotnet 10.0.100, node 22.11.0`. The Runners page draws the dependencies a
runner has the same way, as `has dotnet 10.0.100, node 22.11.0`, under the
repositories line in a row's details.

A key can also **refuse** a model outright, whatever the runner offers: the
list `PUT /api/runners/{name}/refused-models` holds. A move whose model
it names is folded for that runner, from every dispatch read and a named
ticket alike - *"HA-12 in Breakdown runs on fable - build-box refuses it"* -
so the runner never claims a ticket only to refuse it. An alias refused covers
a pinned id that names it (`opus` refuses `claude-opus-5-5`); a pinned id
refused covers itself only. `hatch work KEY` sends no runner name, so it is
judged on the calling key's own list. A runner that refuses the model is not
counted as offering it: the board's list of moves no live runner can take
says `no live runner offers fable` once every live runner refuses it or
lacks it.

**A preferred local model.** A ticket whose [local model](issues#local-model)
level is `prefer` runs a move whose row names a local model on that model when
a runner is free to run it. An ollama runner that is idle - running, holding no
ticket - and lists the model takes the move on it. A cloud runner asking while
such a runner is free is told the ticket is left for it, *"HA-12 in To Do is left
for gpu-box, which is free to run it on qwen3-coder:30b"*, and `hatch queue`
prints the same line; with none free, it takes the move on the row's ordinary
model and the work answer says `modelFellBack`. A runner that is working,
paused or omitted on the ticket is not free. See [the local
model](playbooks#the-local-model).

**A preferred runner.** A runner an admin marks preferred on the Runners page
is given work first. A runner that is not marked, asking while a marked one is
live, idle and able to take a clear row, is told the row is left for it, *"HA-12
in In Progress is left for build-box, which is preferred and free"*, and
`hatch queue` prints the same line. Idle means no live claim and no model being
pulled; able means the marked runner's own tags, omissions, refused models and
column rule let the row through. A marked runner is never told this, a move that
needs no session is never held back by it, and with no marked runner free the
row is clear as it always was. The local-model level of the same name is a
different rule.

### Has

A machine can declare what it has that detection cannot see. `HATCH_HAS` is a
comma-separated list of dependencies - each an `id` or `id@version` from the
master list - trimmed, lowercased and deduplicated. It adds to what detection
finds and never removes. It is read from the same four layers as any other
setting, and unset means nothing declared. A machine that would rather not
install a toolchain at all can run a project image instead ([project runner
images](project-runner-images)).

```
HATCH_HAS=dotnet@10.0.100,pwsh
hatch config --has dotnet@10.0.100 --has pwsh
```

`--has` is repeatable, and bare `--has` clears them. A comma inside one value
is refused (`--has dotnet,pwsh` is one unknown id, not two), with nothing
written. So is an id the master list does not know: `` `cobol` is not a
dependency Hatch knows - the list is docker, dotnet, make, node,
playwright-browsers, postgres, pwsh ``. A bad `HATCH_HAS` in a file or the
environment refuses every command with the same sentence, after `hatch: HATCH_HAS -`. It is
machine-bound, so a profile still reads it from the per-user file.

**Detection runs once**, at the start of `go-to-work`, `do-my-work`, `work`
and `queue`, concurrently across all seven dependencies: `make`, `dotnet`,
`node`, `pwsh` and `docker` (and which version each answers), whether a
Playwright browsers cache exists, and whether Postgres answers. `docker` is
present only when `docker info` answers, so the daemon is running, and
`docker compose version` succeeds; its version is the client's. `postgres` is
present when a `postgres`, `pg_ctl` or `pg_isready` binary on `PATH` answers
`--version`; a Docker daemon no longer counts for it. The five tools are asked
of `$SHELL` first, run as `-l -i +m -c` so a version manager loaded from
the profile is seen (`+m` turns job control off), with a 10 second limit, and
of `PATH` (5 seconds) only if the shell fails to answer. That is macOS and
Linux: Windows, or no usable `SHELL`, reads `PATH` alone. So `make`, `dotnet`,
`node` and `pwsh` can take 15 seconds (10 and 5), `docker` up to 20 (10, then 5
for `docker info` and 5 for `docker compose version`), and Postgres up to 15,
since it tries three binaries at 5 seconds each. Because detection runs once,
a Docker daemon that was not running at start is absent until Docker is
started and the loop restarted; stderr says so as
`hatch: docker not detected - the Docker daemon did not answer ...`. An
operator who set `HATCH_HAS=postgres` to cover a machine that only had Docker
needs `HATCH_HAS=docker` now. What
detection finds is merged with what `HATCH_HAS` declares - a declared entry
adds only what detection missed, never removing what detection found - and
the merged set is what a beat advertises: the same one `hatch runners` and the
Runners page draw, above. A supervisor restart is a new process, so it
detects again with no code of its own; an id neither detection nor `HATCH_HAS`
covers says why once on stderr, as `hatch: <id> not detected - <why>`, and an
id read from `PATH` after the shell failed says so once, as `hatch: <id> read
from PATH, not the shell - <why>`.

**Detection runs again after an install.** A runner installs what a repository
declares and it lacks, before the board's fold applies - see [What a repository
needs](#what-a-repository-needs). When an install finishes, detection runs once
more, the merged set is rebuilt from what it finds and what `HATCH_HAS`
declares, and the next beat advertises it. `hatch runners` and the Runners page
show the new set with no restart.

**A container `hatch image build` built declares a set of its own too** -
baked to `/etc/hatch/dependencies.json` at build time ([`hatch
image`](cli-reference#image) says how). It joins
`HATCH_HAS` as a second declared source, on the same terms: detection still
runs and still wins, so an id the image was built with but the base no longer
carries is not silently believed. Neither declares anything for a runner from
the generic image, or outside one.

The merged set is also sent on every dispatch read - `queue`, `work <key>`
and the loop's own pass - one `has=` per entry, and never on a hop. A move
whose project needs a dependency this runner's set does not satisfy is folded
for it with the board's own sentence, printed unchanged: `AER-1 needs dotnet
10 or newer (acme/repo's .hatch/dependencies.json) - this runner has dotnet
8`. So a runner never claims a ticket only to find its machine cannot run it.
[What a repository needs](#what-a-repository-needs) says where that need is
written.

### Image

A container `hatch image build` built advertises the image it was started
from, with no detection of its own: `HATCH_IMAGE` is baked into the image at
build time and read once at start, the same way the six [machine
facts](#what---show-prints) are. A runner from the generic image, or run
outside one, sends and shows none.

It rides on every heartbeat beside the six machine facts, never on a dispatch
read - a column or a project cannot require one, the way a tag or a
dependency can. `hatch runners` closes a row with `image <ref>` right after
`on <host>`, and the Runners page names it beside the host and the build, in
the row and in its detail. A fresh `loop` beat that names none clears
whatever an older incarnation advertised - a restart onto the generic image
must not keep looking like the one that was built - while any other beat
naming none leaves the row's own value alone, the way `Os` and the other five
machine facts do.

### The toolchain directory

`hatch install` puts what it installs in `toolchains`, a folder beside the
per-user file `hatch config` writes, one subfolder per id: the .NET SDK is
`toolchains/dotnet`, Node.js is `toolchains/node`, whose tools are in its
`bin` folder (the folder itself on Windows), and PowerShell 7 is
`toolchains/pwsh`. It is the operator's own and needs no administrator, and
`hatch config --show` prints the per-user file whose folder it sits in.

Every `hatch` command, on start, puts each tool folder that exists first on its
own `PATH` and sets `DOTNET_ROOT` to the .NET subfolder, then hands both to
everything it starts: the agent, git and the detection probes. That is why `hatch
queue` advertises `dotnet 10` straight after `hatch install dotnet@10`, with no
restart - and why a login shell's profile that puts another `dotnet` first
cannot hide it: the probe puts the folder first again after the profile ran.
The `pwsh` folder goes on `PATH` after `dotnet` and sets no `DOTNET_ROOT`,
since PowerShell carries its own runtime; `hatch queue` advertises its version
the same way. With no folder, or nothing installed in it, nothing changes.

`hatch install` is on by default. `HATCH_INSTALL=off` (`hatch config --install
off`) makes it refuse, and it refuses inside a container image whatever the
setting, since that image is built from its declaration
([Image](#image)). Several SDKs share one folder, so an install runs in a
staging folder beside it and is merged in only when it finished: a failed
download leaves the folder and `PATH` as they were.

### Hold

A person adds an Ollama model to a board-wide table ([API
reference](api-reference#local-models)): an id, its context length and how
much accelerator memory a copy takes. Every heartbeat answers with
`hold` - the ids of that table this runner's own machine fits - beside the
accelerator facts above: empty unless this runner's agent is `ollama` and it
has reported accelerator memory, and then every row whose memory footprint
is no larger than the memory reported, minus any this runner refuses
([Refused models](#refused-models)). `hatch runners --json` carries it
unchanged. A running ollama loop reads it and pulls what its server lacks,
between increments ([Models](#models)).
### The readme file

`hatch readme --file` writes `.hatch/README.md` at the root of a checkout, beside
`.hatch/dependencies.json`, `.hatch/playbooks.yaml` and `.hatch/changelog.yml`.
It is a short readme for an agent that has never heard of Hatch, and the binary
carries its text, so the runner reads nothing from the board for it. A copy Hatch
wrote at a lower version is replaced; a newer one, and a file Hatch did not
write, are left. [`hatch readme`](cli-reference#readme) has the rule.

### Keeping it current

A repository's copy is also kept current without anybody filing a ticket for
it: when a session's increment moves the issue's branch, the end of that
increment writes or replaces `.hatch/README.md` there too, when this build's
text is newer than both the branch's own copy and the trunk's — the trunk
already ahead of the branch is left to the ordinary merge forward, not a
second write that would only conflict with it. That costs one more build on
the pull request, once per repository for each version of the text plus
whatever else is open at the time — accepted, since the text changes rarely.
**The merge train still holds a pull request for only two paths**,
`.hatch/dependencies.json` and `.hatch/playbooks.yaml` (above); a branch
whose only change is the readme merges on its own pre-approval like any
other. The one known gap: two runners on two open branches, each starting
from a different build, can each push a different version of the text -
whichever merges first makes the other's pull request conflict on this one
file, sent to a session as ordinary conflict work.

## What a repository needs

**The file.** A repository says what a build of it needs in
`.hatch/dependencies.json` on the trunk of each repository a project binds. The
shape is `{"dependencies": [ ... ]}`, and an entry is an id string or
`{"id": ..., "version": ...}`. The ids are the master list - `make`, `dotnet`,
`node`, `playwright-browsers`, `postgres`, `pwsh`, `docker` - each declared once. A
version is one to three dotted whole numbers, and it is a minimum, met by that
version and anything newer: `22` is met by `22.0.1` and `24.22.0` and not by
`21.9.9`; `10.0.100` is met by `10.0.302` and not by `10.0.99`; `22.1` is not
met by a bare `22`. A need the list lacks is a runner tag instead ([What a
runner advertises](#what-a-runner-advertises)).

**Where it is read.** The runner's poll reads the blob off the trunk through
git, beside `.hatch/playbooks.yaml`, and reports it to `PUT
/api/dependency-files` ([API reference](api-reference#dependency-files));
the board parses the bytes itself. A project's need is the union over every
repository it binds.

**What it gates.** Development steps only: out of the implementation column, and
the review self-move while it is conflict or build work. Never a hop, never the
move into the implementation column, and never breakdown or analysis, which read
a repository and do not build it. A runner that falls short is folded with the
sentence quoted under [Has](#has).

**What a runner does about it first.** A runner installs what it can before the
fold applies. At the start of `go-to-work`, `do-my-work` and `work`, it reads the
board's dependency files, keeps the parsed ones for the repositories it serves,
and installs each entry its set lacks that this host has a recipe for - the .NET
SDK, Node.js, PowerShell and Playwright's browsers so far, at the declared
version, with whatever a recipe needs put first: `playwright-browsers` needs
`node`, so an unmet set installs that before it. The poll does the same
whenever it reports a declaration, so one that changes mid-night is met with
no restart. Detection then runs again, and the next beat advertises the new
set ([Has](#has)). Each id and version is tried once per process, and every
line is said once.

- An id with no host recipe is not attempted. The runner says `hatch: <id> not
  detected - <why>; install it by hand: <how>`, the same advice `hatch install`
  gives.
- An install that fails says so once, with the tool's last line, and the runner
  carries on. The fold still keeps it off the step, exactly as before.
- With `HATCH_INSTALL=off` it installs nothing and says so once, naming the
  variable. `hatch config --install on` turns it back on.
- A runner from a container image installs nothing: its image is built from the
  declaration instead ([Image](#image)).

**What a `global.json` pins.** The declaration above is a minimum, but a
`global.json` at the root of a checkout can name an exact SDK band, and the .NET
muxer refuses a build when that band is missing, whatever its roll-forward rule
says. The pin is the muxer's to judge, so the runner asks it: before a
development session starts, from `go-to-work`, `do-my-work` or `work`, it runs
`dotnet --version` in each checkout whose `global.json` names an `sdk.version`.
A non-zero answer means the pin is unmet, and the runner installs `dotnet@<that
version>` the way [`hatch install`](#the-toolchain-directory) does, then asks
again. A pin it met is one comment on the ticket, *Installed .NET SDK 10.0.100 to
`<dir>`, which this repository's global.json pins*. A pin still unmet is one
comment, `hatch: could not install dotnet 10.0.100 - <the tool's last line>`, and
the session starts anyway, so it can recuse as it does today. A `global.json`
with no `sdk.version` is left alone, and one that is not JSON is reported once
on stderr and left alone. Breakdown, analysis and the merge train do none of
this. With `HATCH_INSTALL=off`, or in a container image, the check still runs
and only reports on stderr; nothing is installed.

**What a failed install tells the board.** An install that fails - this check, or
one the declaration asked for - is sent on the runner's heartbeat, so
[`hatch runners`](cli-reference#runners) lists `cannot install <id>`. The runner keeps
saying so until that same dependency is later found or installed, whatever
happens to others. A pin that would not install is also named on the ticket's
release, and the increment's closing lines say `Installed dotnet 10.0.100` or
`Could not install dotnet 10.0.100`.

**What a branch's own edit holds.** The merge check a runner takes on a
branch also reports whether that branch's diff touches `.hatch/dependencies.json`
on the repository, the same way it reports a change to `.hatch/playbooks.yaml`
— and the train never merges either kind of pull request, whatever its
pre-approval: [the merge train](review-pull-requests-and-the-merge-train#the-merge-train)
holds it for a person to read and merge on the forge. Unlike the gate above,
this is not about the trunk's own declaration or what a runner offers — a
branch that only raises a version, or asks for an id no live runner
advertises yet, holds the same as one that drops a dependency outright. The
**Approved, not merging** row for one of these names the path, and, when the
live fleet lacks what the branch's edit asks for, says so on the end of its
own sentence.

**When no live runner meets it.** The fold stays: a declaration nobody can meet
is held, not lifted, so a runner that lacks a tool is never handed a build it
cannot run. What changes is who is told. The project's rows are listed under
**Waiting on a runner** in the [attention list](watching-the-loop#what-is-waiting-on-you),
naming the ids (*no live runner has postgres 18 or newer*), printed first by
`hatch queue`, and shown above the list on the Runners page. That stays until a
runner that has them is live, or the file is fixed on the trunk. With one live
runner that meets the declaration there is nothing to raise: that runner is
offered the steps and the others are folded as above. A fleet with no live
runner at all raises nothing, since that is the *no runner* condition and not
this one.

**An invalid file.** An invalid file folds the project's development steps with
*"acme/repo's .hatch/dependencies.json is invalid at `<sha>` (`<problem>`) - fix it
on the trunk"*. An absent file, or one no runner has read yet, folds nothing, so
a repository that has not opted in is exactly as it was.

**On the Projects page.** In Manage, Projects, editing a project shows what the
board knows beside each bound repository: *needs dotnet 10 or newer, node 22
or newer, ...*, *declares no dependencies*, or *no runner has read its
declaration yet*. An invalid file shows its problem and *last good sha* with
the short sha where one parsed, and a **File** chip to the blob.

**This repository's own file** is the worked example:

```json
{
  "dependencies": [
    "make",
    { "id": "dotnet", "version": "10" },
    { "id": "node", "version": "22" },
    { "id": "pwsh", "version": "7" },
    "playwright-browsers",
    "docker"
  ]
}
```

The Makefile's header comment points at it, so the two move together.

The same file is what a project's runner image is built from: [project runner
images](project-runner-images) follows it from here to a running container.

## Conversations

A `go-to-work` loop holds one read open to the board for as long as it is
alive - running or paused - and answers a message sent to one of its owner's
conversations with one turn: the agent may read the board and the code, may
write the board only by filing, specifying, commenting, asking and moving, and
may not write the code unless the conversation has [taken the machine
over](#taking-the-machine-over), the same agent as every increment, pinned
to whichever model and effort the loop decides for it. It takes the message
within about two seconds of it being sent, posts the pieces of its answer as
they arrive, and ends the turn with its tokens and price. One turn at a
time, and a conversation is pinned to the first machine that takes one of its
turns - a second never competes for it. A turn in flight is never abandoned
mid-way for a restart: the loop waits for it to end before coming back as a
newer build, the same as it waits out an increment.

`--no-conversations` switches this off on one machine: the loop opens no read
at all, and its heartbeat carries `conversations: false` with why
(`switched off on this machine (--no-conversations)`). The same fields read
false with the agent's own reason where the agent itself cannot hold a
conversation. The Runners page shows that reason on the session, as
`no conversations: <why>`.

The Runners page also says whether the board's part can use a runner. On the
session of the runner the part is named for, it shows `no passes: <why>` where
the session cannot take a pass, and `named for the part, but too old to take a
pass` where the session never said. It shows nothing where the session takes
passes, or where the part names another runner. The Chief of Staiff page says
the same, beside the runner it names.

The runner's owner can also switch conversations off from the board, for every
machine the runner runs on (`PUT /runners/{name}/conversations`, see the
[API reference](api-reference#conversations)). The board then hands the runner
no turn and takes no new message for it; a turn already under way finishes.
The machine's flag wins: switching them on at the board does not restore them
to a loop started with `--no-conversations`. On the Runners page, the runner's
own page has an *Answer conversations* box under its settings: the owner's alone
(an admin sees the state and no box), saved when it is ticked or cleared.

A turn whose loop goes away is ended as cut off: when the loop comes back and
asks for work, or when its person next sends a message or stops it.

### Which agents converse

Reading only is held from the spawn, by the agent's own CLI, and never by the
prompt. An agent that cannot be held to it offers no conversation.

| Agent | Converses | What holds a turn to reading, or why it cannot |
|---|---|---|
| `claude` | Yes, where the CLI lists `--tools` | A permission mode that refuses whatever its short allow-list does not name, with no settings file and no connector loaded |
| `codex` | On macOS and Linux | A Codex permission profile: the disk is readable and nothing is writable, and the network proxy lets the board's own host through and nothing else |
| `ollama` | On macOS and Linux | The same as `codex`, whose CLI it runs |
| `grok` | No | It cannot leave out the `allow` rules in this machine's settings files, so a turn cannot be held to reading |

A `codex` or `ollama` runner checks its sandbox before it offers a
conversation, by running one command inside it. It offers none on Windows, or
where the command does not run, writes a file, or is not put behind the
network proxy.

A Codex or Ollama turn is also refused the files that hold secrets: your
Hatch settings folder, the Codex sign-in (`auth.json`) and each checkout's
`.env` and `scripts/.env`. It runs `hatch` with the runner's key, so it can
write to the board (comment, file, move) as that key may. It cannot change a
tree, commit or push.

Two limits follow from letting the board's host through. A forge on that same
host could still take a push. Where the board is on this machine or a private
network, the sandbox also opens this machine's own local ports to the turn.

Codex reports no price, so a Codex or Ollama turn counts its tokens and no
cost, as its increments do. Codex counts a thread's tokens as a running total,
so the runner keeps the last total in a temporary folder and takes it off. If
that folder is cleared, the next turn is counted with the whole thread's
total.

### Taking the machine over

A fix that needs code is more than a turn that reads may do. The agent says so
and runs `hatch takeover offer`, which puts an offer in the conversation. Only
the runner's owner can press it, on the conversation's own page, and a press is
the person's alone: no key can take a machine over, and there is no `start`
verb. They choose *after*, which lets the loop finish the ticket it holds, or
*now*, which does not.

While the takeover is open the loop **stands down**:

1. It finishes its ticket for *after*. For *now* it puts the ticket down
   instead: the session is stopped, the work committed and pushed, one comment
   written saying a conversation took the runner, and the claim released.
2. It puts every checkout on the trunk, and, where it has a workspace, clones
   each repository its projects bind that it has no checkout of.
3. It tells the board it has stood down, and prints that it did. The takeover is
   held once every live loop on the machine has.

A loop that stood down claims no ticket, takes no order and restarts for
nothing, however long that is, paused or not: it only beats, and waits. An order
the board hands it meanwhile is spent, as any order is the beat that reads it. A
loop that holds no conversations (`--no-conversations`) stands down all the
same, since its heartbeat says `takeovers: true` on every beat, which means "can
stand down". A loop too old to say it blocks the press, and the page says to
update it. A loop restarted while a takeover is held stands down again before it
claims anything.

A turn in a held conversation **may write**; any other turn still may not. The
agent runs as an increment does, with the same permission mode, the
repository's own settings loaded so each `CLAUDE.md` or `AGENTS.md` is read, and
the checkouts' paths named. It is told each project's landing rule (a pull
request or the trunk), to read each checkout's own instructions, to run `hatch
start KEY` before it works a ticket, to push, to open the pull request or record
the landing, to move the ticket to review, never to skip signing, and to ask
*Give it back?* when it is done.

- **`hatch start KEY` in a conversation** moves the ticket and nothing else:
  it marks nothing local, and refuses a ticket another runner holds. It tells
  the loop the key, and the loop takes the claim, so no other runner picks it
  up; the claim's line moves with what the turn does, so the board's quiet
  window moves too. Each held ticket is let go as worked when the machine is
  given back.
- **The work log** gets one row for the last ticket started, kept current after
  each turn: the agent's session, the running totals and the model's tokens
  by kind, titled *Worked from a conversation*.
- **Claude** keeps the refusals a reading turn has for `.env`, `scripts/.env`
  and your Hatch settings folder.
- **Codex and Ollama** run with `--approve-for-me` and no permission profile,
  and name each checkout as a directory. Codex has no way to refuse a file under
  that flag, so **those turns can read the checkouts' `.env` files** and the
  Codex sign-in. The person pressing *take over* is the consent to that. A
  runner offers a takeover only where it offers conversations.

**Giving back** happens when the agent runs `hatch takeover give-back` after the
person says so, when the person gives it back or cancels, when the board no
longer has the takeover (its conversation is gone), and when the loop itself is
stopped (Ctrl-C or the board's stop). A board that cannot be reached is not
read as any of these: the loop stays stood down until it hears. The loop waits for the open turn to end, and stops one that does
not within two minutes. Then, for each checkout, it aborts a merge, rebase or
cherry-pick left half done; stashes whatever is uncommitted as `hatch: takeover
left uncommitted at <time>`; pushes the branch the tree was on where that
names a ticket (a person's own branch is left alone); moves local trunk commits
to a `takeover-rescued-<sha>` branch; and checks out the trunk. Nothing is lost,
and nothing is forced: a push origin refuses stays a note. It lets go of each
claim, tells the board what it left and where, which the conversation shows, and
goes back to its own work. [`hatch takeover`](cli-reference#takeover) has the
commands.

## Passes

A `go-to-work` loop the board has named for the part (see `GET /parts/board`)
also takes its passes, beside its own work. A pass is a short text the part
hands the runner to glance at or look at closer, with nothing of its own: no
tools, no key, no settings file, no connector, started in an empty folder that
is removed when the pass ends. Only Claude can be started this bare, so only a
`claude` runner ever takes one; every other agent says why it cannot.

Each beat carries `passes` (a boolean) and, beside `false`, `passesWhy` -
whether this session can take a pass, the same shape `conversations` and
`conversationsWhy` carry for a conversation turn. The board answers `part:
true` to the one runner it has named, on every beat, for as long as it is
named; a loop that reads it holds one read open for the next pass and runs
it, the same way it holds one open for a conversation turn. It stops asking
once an answered beat says otherwise, finishing whatever pass is already
open rather than cutting it short.

A pass and a conversation turn never run at once: the one machine is theirs
to share, and a turn always wins it when both want it, so a pass waiting on a
turn in flight gives up after five minutes and ends itself that way. A pass
is capped at ten minutes; one that runs longer is stopped and ends failed the
same way an overrun turn does.

A restart waits for the open pass and takes no other: whatever the reason for
it, a new build or a changed source file, the loop lets the pass finish and
only then comes back. A stop does not wait: it ends a pass that has not
finished as lost, with the reason "the loop stopped".

`--no-conversations` leaves passes alone - it switches off a machine's own
conversation turns and nothing else. `--once` never takes a pass: that run
shares the loop's own row and is gone before one could ever be taken.

## What a runner refuses

A ticket can be flagged dangerous: security testing, load testing, anything
that destabilises a process or a machine. **A runner takes dangerous work by
default.** A runner that should not - a shared machine, a laptop somebody is
using - says so:

```
hatch config --dangerous off
HATCH_DANGEROUS=off
```

With `off`, every dispatch read the runner makes (`next`, `queue`, and the read
for a named ticket) carries `dangerous=false`, so the board hands it nothing
flagged, and its heartbeat says it refuses. `on`, or nothing written, takes
dangerous work. Any other value refuses every command with a sentence.
`--here` and `--profile` write the setting where they write anything else, and
it is machine-bound: a profile still reads it from the per-user file.

**The setting is the CLI's own.** It rides every heartbeat the way `remotes`
and `models` do, re-sent afresh each beat rather than seeded once, and the
Runners page draws it from there - it is never a `PATCH` field, and it is
never answered back. The loop's own flag is the only thing that sets it, for
the whole run: `hatch config --dangerous` takes effect on the next start of
the runner it was written for, and there is no row for a running loop to
adopt it from.

A runner can also refuse one ticket rather than every dangerous one: a session
that decides the work is not one this runner can do runs `hatch recuse AER-12
"reason"` and stops there. The board stops handing that runner this ticket for
as long as it stays in its column - the recusal ends when the ticket changes
column, so the runner is offered it again in the next one, review included - and
the increment ends with `hatch: AER-12 - <runner> recused itself
(<reason>), going on to the next` - no stall comment, no mark, no question.
`hatch omit AER-12 --lift <runner>` undoes it.

A recusal keeps only that one runner off, so a ticket that needs a person can cost
every runner a session in turn. When three runners have recused from one ticket
in one column, the board asks a person whether it should become human work, and
no runner is sent to it until they answer. See [the board's own
question](questions-and-decisions#the-boards-own-question).

A runner also steps off a ticket by itself in one case. When a session that ran
on the ticket's local model under `prefer` stalls, the runner writes its own
omission, naming the model, and the stall comment says the attempt ran locally
and that the runner has stepped off. The next attempt finds no free local runner
and runs on the ordinary model. A second runner that holds the same model may
try it locally once more, and steps off after its own stall. Under `require` the
runner stays on the ticket, since nothing else may run it. The omission ends the
way a recusal does, when the ticket changes column, so that runner may try the
local model once more in the next one; `hatch omit AER-12 --lift <runner>` ends it
sooner.

### Refused models

A key can also refuse models rather than tickets: a list of models its runner
is never to be told to run, narrower than what it advertises
([Models](#models)). It lives on the board, on the key's own config row -
not `hatch config` and not a `HATCH_*` variable, since a setting here would
be a second store for the same fact.

Two doors reach it. From a terminal, `hatch runners refuse` reads, adds to
and lifts from the calling key's own list -
[CLI reference](cli-reference#runners) has the forms. The Runners page has
its own control over the same row.

The board folds a refused model out of the dispatch read itself, so a loop
never advertises one it has refused and never has to subtract it from its own
`model=` list. A running loop reads the list back on every heartbeat the way
it reads tags, and says once when the board has changed it: `hatch: the board
set refuses fable` (or `refuses none` when the list is cleared). A Hatch too
old to answer with the list leaves the loop's own alone.

A runner also refuses a model it found did not fit. After a session on a local
model, the loop asks the server what it has loaded (`GET /api/ps`) while the
model is still resident. Where less of the model sits in video memory than it
takes, the model spilled off the accelerator, and the loop adds its id to its
own list with the same `PUT /api/runners/{name}/refused-models`, merged with
what it holds. It says so once on the terminal (`hatch: <id> did not fit on the
accelerator - refusing it from now on`) and its line leads with `<id> did not
fit on the accelerator - refused` for as long as the loop runs. From then the
board hands this runner no move on the model and does not ask it to hold it. A
model the server no longer has loaded, or does not answer for, is not judged
and nothing is written. The board's own entry for the model is never edited -
that stays a person's - and `hatch runners refuse --lift <id>` takes the
refusal off.

### Refused columns

A key can also say which columns its runner works. The rule is one of three
words: **all** (the whole board, and what a key with no rule works under),
**except** the columns listed, or **only** the columns listed. It is set on
the Runners page alone - not `hatch config` and not a `HATCH_*` variable - and
it lives on the key's config row beside the refused models.

The board reads it on every dispatch read, so a change binds on the runner's
next dispatch with no restart. A runner is never handed a move *out of* a
column it does not work, and `hatch queue` says why in one sentence: *HA-12 in
In Progress is not worked by build-box - it works only Breakdown, In Review*,
or *it works every column except In Progress, Testing*. The columns are named
in board order, an `only` rule with nothing listed reads *it works no column*,
and an id that names no column is ignored. The Runners page's **Columns**
section sets it ([What it may work](watching-the-loop#the-detail)).

The rule leaves hops alone: a hop spawns no session, so a runner that does not
work a column can still carry a ticket across it. It also leaves an idle review
self-move to the review judge's own sentence. A runner that is wrong on both
the tags and the columns hears about the tags first.

## Signing commits

A machine may be set to sign every commit, with a key that is locked, a program
that is not there, or an agent that is not running. A session on it would find
that out at its first commit, with nobody there to say what to do. So the loop
asks git first, in each checkout it serves, and acts on the answer.

**The check.** It asks git itself, so it reads the machine's own key, program
and format. The answer is one of three:

- `off` - git is not set to sign commits here. Nothing more is done.
- `works` - git is set to sign, and signed a test object.
- `fails` - git is set to sign, and signing failed or did not answer within
  twenty seconds. It carries the first line of what git complained of.

The test object is one commit made with `git commit-tree -S` and left
unreachable. It moves no ref and touches neither the index nor the working
tree. It cannot prompt, since its input is closed, and it ends the signing
program, and everything that program started, when the time is up. It sets no
identity of its own, because git's default signing key comes from the one the
checkout already has.

**At the start.** `go-to-work`, `do-my-work` and `work` run the check in each
checkout they serve. For one that answers `fails` they print one line: what git
said, and that commits will be unsigned where a project allows it. `off` and
`works` print nothing.

**Before each increment.** The loop runs it again in the checkout the session
will run in - after the workspace reset, before the issue's branch is prepared,
since the merge of the trunk into that branch is the first commit. A checkout
that answered `fails` is not asked again for thirty minutes.

**What the project allows.** The dispatch says whether the project allows
unsigned commits (`AllowsUnsignedCommits`, true when the board does not say). An owner
sets it in the project dialog.

- **Signing fails, and unsigned commits are allowed.** For that increment the
  loop sets `commit.gpgsign` and `tag.gpgsign` to false through
  `GIT_CONFIG_COUNT`, `GIT_CONFIG_KEY_<n>` and `GIT_CONFIG_VALUE_<n>`, after
  any pairs the environment already holds. It does so for every git call of its
  own - the merge of the trunk into the branch, the commit that saves work when
  an account runs out of usage - and for the session it spawns, whichever agent
  it is and attached or not. Nothing is written to a git settings file, and the
  next increment starts without the override. Git older than 2.31 does not read
  those variables: there the loop passes `-c commit.gpgsign=false` on its own
  calls, and the prompt tells the session to do the same.
- **The machine cannot sign (`off` or `fails`), and only signed commits are
  allowed.** The board does not hand such a runner a move on that project: the
  ticket reads as blocked for it, with a sentence saying the project allows
  only signed commits and that this runner does not sign, or has not said
  whether it does. If one reaches the loop anyway, the loop does not turn
  signing off and spawns nothing. It lets the
  ticket go with one comment saying this runner cannot sign, and what git said.
  The next one in a row is flagged and waits, as any ticket that keeps coming
  back does. It is not an increment run, so it never counts toward the three
  failures in a row that end a night. `hatch work AER-12` refuses the same way
  and exits `78`.
- **The machine cannot sign, and no project it serves allows unsigned commits.**
  Every ticket would be let go again, so the loop says so and exits `78`
  (`EX_CONFIG`) at the start, before its first heartbeat and with nothing
  claimed. It reads the projects it was started for - its `--project` list, or
  every project its key reaches - and the complaint names the first five of
  them, what git said in each checkout where signing fails (or that git is not
  set to sign), and the two ways out: fix signing on this machine, or have an
  owner allow unsigned commits in the project's settings. It carries on as
  usual where any checkout can sign or any of those projects allows unsigned
  commits, and it fails open: a board that does not answer, or one too old to
  list the setting, reads as "carry on", so it never exits `78` against an older
  board. A machine that could sign at the start and cannot at a later ticket
  gets the same answer there: the ticket is let go as above, the closing tally
  prints, and the loop exits `78` holding no claim. A wrapper script, a
  downloaded build's launcher and a runner set's host do not
  run it again on `78`, since nothing a restart does changes what git says.
  A set's host exits `78` only when every member did.
- **Signing works.** Nothing is changed. The prompt says what to do if a commit
  still cannot be signed - see [the branch](what-a-session-is-told#the-branch).

**What the board is told.** The loop says what it found on every heartbeat, as
`signing` (`off`, `works` or `fails`) and, beside `fails`, `signingWhy`: the
first line of what git said, with any key in it masked and at most 200
characters. A runner serves several checkouts and the board keeps one answer for
it, the worst of them: `fails`, then `off`, then `works`. The answer is the
latest one for each checkout, so it moves when a later check changes it - the
start-up line, or the check before an increment - and a checkout not yet asked
says nothing. A `hatch work` run sends none, since it shares the loop's own row.
A runner that has said nothing, and an older one, shows nothing.

The **Runners** page reads it on the runner's own page as *Signs its commits*,
*Does not sign its commits* or *Signing fails* with what git said, and marks a
runner whose signing fails with a **failing** badge in the list. `hatch
runners` prints the same on the runner's line
([`runners`](cli-reference#runners)).

The board also acts on it. Where a project allows only signed commits, a runner
whose signing is `off` or `fails`, or that has said nothing, is not handed a
move on it: `hatch queue` shows the ticket blocked with the reason, and the
loop passes over it in silence. Only `works` clears it. A project that allows
unsigned commits is not affected, for any runner. The **Waiting on a runner** list
names a ticket no live runner can take for this, as *no live runner signs its
commits*.

**What the CLI sends on a read.** A beat is not the only way the board hears. The
CLI also puts its answer on every read a dispatch is judged on - `work/next`,
`work/queue`, `work/KEY`, and a hop - as `signing=off`, `signing=works` or
`signing=fails`, with `signingWhy=` beside `fails`, escaped. It is the same
worst-of-the-checkouts answer a beat carries. Each of those commands asks git in
its checkouts before its first read, so the answer is never missing for want of
a beat: `go-to-work` and `do-my-work` at the start, `hatch work AER-12` (with or
without `--dry-run`) before it reads the ticket, and `hatch queue` and `hatch
next` in each checkout they run in. Where git is not set to sign that costs
nothing; where it is, it costs one test signature per checkout. A machine with no
checkout to ask sends no parameter, and the board reads that as having said
nothing. So a ticket in a project that allows only signed commits is left for a
runner that signs, a runner that cannot sign is not held up waiting for its own
beat, and `hatch queue` shows what the board would hand this machine.

## Forge sign-in

A runner reads builds and pull requests, and merges them, as the account its own
`gh` is signed in as. A machine where `gh` is signed out, holds a token the forge
has refused, or is not installed reads none of that, and nothing says so until a
read fails. So the loop asks `gh` first, in each checkout it serves, and tells
the board what it found. The loop decides nothing from the answer itself; what the
board does with it is said below.

**The check.** It runs `gh auth status --active` in the checkout, handed the
board's own identity for the repository as `GH_REPO` and its host as `--hostname`
where the project binds one, and never with `--show-token`. The answer is one of:

- `works` - `gh` is signed in to that host.
- `fails` - `gh` is not installed, or exited with a reason other than the host
  being out of reach. It carries the first line of what `gh` said that says
  something: the host on a line by itself is skipped, and a leading `X ` or `- `
  is dropped. A key in it is masked, and it is cut to 200 characters.
- no answer - the host could not be reached, or the check did not finish within
  fifteen seconds. When the network is what failed, `gh` still prints `The token
  in ... is invalid`, which would be wrong to repeat, so the check reads the
  `Error:` line first and takes a connection fault there (no such host, a
  refused or reset connection, a timeout, TLS, `EOF`, an `HTTP 5xx`, a proxy) as
  no answer. The old answer stands: a `works` stays `works` and a `fails` stays
  `fails` until the forge says otherwise. A repository that is a local path has
  no forge and is never asked.

It cannot prompt, since its input is closed, and it ends `gh` and anything it
started when the time is up.

**Git has a credential of its own.** `gh auth status` reads `gh`'s token, and git
does not use it: git asks the credential manager, or an SSH key. A token can be
fine while git's credential has lapsed. So when `gh` says it is signed in, the
check also runs `git ls-remote --exit-code origin HEAD` in the checkout, inside
the same fifteen seconds. If the remote refuses git for want of credentials - a
`401` or `403`, `Authentication failed`, `could not read Username`, `terminal
prompts disabled`, `Permission denied (publickey)` - the answer is `fails`, and
the reason is the line git printed. Any other way that call can fail, or run out
of time, is no news about the sign-in and leaves `works` standing. The next
section says what a lapse does and how to mend it.

**At the start.** `go-to-work`, `do-my-work` and `work` run the check in each
checkout they serve, all at once. For one that answers `fails` they print one
line: what `gh` said, and that builds and pull requests will not be read or
merged there. `works`, and no answer, print nothing. The board is read once,
quietly, for each repository's identity, and only when some checkout is due; a
board that does not answer leaves `gh` to find the repository from the
checkout's remotes.

**Asked again.** The check runs again:

- before each increment, in the checkout the session will run in, after the
  signing check;
- when a call to the forge comes back with a reason - a build that could not be
  read, a pull request, a merge, an edit, an update, a re-run. A merge that took,
  an update that found a conflict, and the reads of a log and of a file's link
  carry no sign-in reason and do not ask;
- at the top of each pass, before the heartbeat, in every checkout: a `fails`
  every pass, and a `works` once it is thirty minutes old.

A checkout is never asked twice in a minute, whoever asks: inside that minute
the answer already held is the answer. A question that came back with no answer
counts as asked, so a host that is down is not tried again on every beat.

**What the board is told.** The loop says what it found on every heartbeat, as
`forge` (`works`, `fails` or `limited`) and, beside `fails`, `forgeWhy`. A runner
serves several checkouts and the board keeps one answer for it, the worst of
them: `fails`, then `limited`, then `works`. The answer is the latest one for
each checkout, including any clone made under the workspace since the start, and
a checkout not yet answered says nothing.

`limited` is not a sign-in answer. It says that a host one of the checkouts uses
is [held for a used-up rate limit](#githubs-rate-limit), and beside it the beat sends
`forgeUntil`, the latest hold among those hosts. A checkout whose sign-in `fails`
still wins over it. A hold ends by the clock: the first beat after the reset
sends the sign-in answer the runner kept through the hold, with no new `gh` call.

A `hatch work` run sends none on a beat, since it shares the loop's own row. The
CLI also puts the answer on every read a dispatch is judged on - `work/next`,
`work/queue`, `work/KEY`, and a hop - as `forge=works`, `forge=fails` or
`forge=limited`, with `forgeWhy=` beside `fails`, escaped. A read never carries
`forgeUntil`: the time is the beat's. `hatch queue` and `hatch next` ask each
checkout once, at once, before their read. A machine with nothing answered sends
no parameter. The board stores the beat's answer and reads it on a dispatch, as
the next section says.

**What the board does with the answer.** A runner whose forge `fails` is not
handed a move that ends in a pull request, so it stops finishing work nobody can
review. The board folds, for that runner alone:

- a step out of the implementation column into another column, in a project that
  lands by pull request, for a ticket that opens its own pull request. A task
  that rides its story's one pull request opens none and is not folded; the
  story whose own step opens that pull request is.
- the review self-move while it is build work, since the runner reads the
  failing check's log through `gh` before it spawns anything.

The queue says which: *"HA-12 ends in a pull request - build-box cannot reach
its forge (gh said: ...)"* or *"HA-12's failing build cannot be read by
build-box - it cannot reach its forge (gh said: ...)"*, and the loop passes over
the row in silence. Conflict work needs only git, so it is still handed over,
and so are breakdown, analysis and a project that lands on its trunk: a runner
whose forge fails keeps running.

Only `fails` folds. A runner that has said nothing, which is every runner older
than this check, is not judged and works as it always did. A runner that signs
in again clears the fold within a pass: the next check says `works`, and the
next beat carries it. The attention panel lists a step in *Waiting on a
runner* as *no live runner can open a pull request* only when every live runner
has said `fails`.

The **Runners** page reads it on the runner's own page as *Signed in to its
forge* or *Forge sign-in fails* with what `gh` said, and marks a runner whose
forge sign-in fails with a **failing** badge in the list. `hatch
runners` prints the same on the runner's line, and `forge limited until 21:15
UTC` for a runner that is waiting out a rate limit
([`runners`](cli-reference#runners)). A runner that said nothing shows nothing.
A runner waiting out GitHub's rate limit reads *Forge limited until 9:15pm* in the
viewer's own time, as a note and not a failure: no red, no **failing** badge. The line
goes once that time has passed.

A signing or forge failure also shows on the runner's page under **Failing**,
as *Cannot sign its commits since 7:40pm - git said: …* or *Cannot reach its
forge since 7:40pm - gh said: …*. It stays there until a beat finds it working
again, and then it moves to **Earlier**, as *began 7:40pm, ended 8:10pm*. The
same two lists carry a signed-out or non-starting agent and a pause by the
board. A list with nothing in it draws no heading, and a runner with neither
draws nothing. A failure can also post to a Slack room, and say when it ends:
see [Runner failure messages](hatch-in-slack#runner-failure-messages).

Each failure also lists the tickets it cost an increment, by key, each a link to
the issue, after its words in both lists: *Its agent is signed out since 7:40pm
- cost HA-12, HA-15*. A failure that cost none draws as before. The issue page's
History draws the other side of it
([One increment and the loop](one-increment-and-the-loop)).

### When git's sign-in lapses

Every git the runner starts runs with its prompts off: `GCM_INTERACTIVE=never`
and `GIT_TERMINAL_PROMPT=0` are set, its input is closed, and it opens no window.
Git Credential Manager used to answer a lapsed credential by opening a sign-in
window on the desktop and waiting for somebody to use it. The loop is one thread
and sat on that window with its heartbeat still saying `works`, so the merge
train stayed with a runner that could not move it. Now git fails with an error
instead.

A fetch, `ls-remote` or push also has a time limit of two minutes. One that runs
past it is ended with everything it started, and counts as a failed call with
`git did not answer within 120s`: the loop tries again at the next pass. A clone
and git's local reads have no limit.

When git is refused for want of credentials, in any call:

- the runner records that checkout's forge sign-in as `fails`, with git's line,
  masked and cut to 200 characters, as the reason;
- the next heartbeat carries `forge=fails`, and the board leaves the runner out of
  the merge train election, as it does for any failing forge;
- the runner's page shows the same **Failing** entry as for `gh`, *Cannot reach
  its forge since 7:40pm*, with git's line as the reason;
- no window opens, and the loop keeps going with whatever else it can do.

A refusal is not asked about once and forgotten. A `fails` is checked every pass,
at most once a minute, so the runner comes back on its own about a minute after
the credential is mended, with no restart.

**To mend it,** on the runner's machine, in the checkout the runner shows as
failing, run `git ls-remote origin` from a terminal. If it asks you to sign in,
do so through the credential manager, or run `gh auth setup-git` to have git use
`gh`'s own token. When that command prints a commit and no error, the next check
says `works` and the runner is elected again.

A prompt this cannot turn off - an SSH key's passphrase asked on the terminal, a
credential helper that ignores both settings - is what the time limit is for: the
call is ended and tried again, and the sign-in check still finds the refusal when
git reports one.

## GitHub's rate limit

GitHub gives each account an hourly allowance of calls, and every runner signed in
to that account spends from the same one. Three runners on one account, each
polling builds and pull requests, run it out three times as fast as one would.
One GitHub account per machine keeps a runner's calls its own.

When a call comes back saying the allowance is used up (`API rate limit
exceeded`, `API rate limit already exceeded`, `secondary rate limit` or `HTTP
429`), the runner stops calling that host until it resets, instead of asking again
every few seconds:

1. It runs `gh api rate_limit` once. That call costs nothing against the limit.
2. It holds the host until the latest `reset` among the resources with none left.
   Where none is at zero, as for a secondary limit, it holds for one minute. Where
   `rate_limit` cannot be read, it holds for five.
3. While the host is held, a call to it runs no `gh` at all and answers at once
   with `GitHub's rate limit for this account is used up until 21:15 UTC`. The
   first call after that time runs `gh` again.

The loop says so once in its terminal when a hold starts: `hatch: <host> - GitHub's
rate limit for this account is used up; no call goes there until 21:15 UTC`.

The hold is kept in `forge-limits.json` in the per-user folder (the one `hatch
config` writes to), host to time. So every loop and every `hatch` command this user
runs on this machine sees it, and a command run by hand does not spend what the
loop is waiting for. An entry past its time is ignored, and a file that cannot be
read is no hold. Runners on other machines, or other users, do not see it: each
finds the limit for itself, once, and holds.

A held host is not a lost sign-in. The sign-in check starts nothing for it, and the
runner's sign-in answer stays what it was. The runner's page says it is waiting, and
until when: *Forge limited until 9:15pm*, gone once that time has passed.

## Preferred

A key can also be marked **preferred**, which says its runner takes work before
the others. While a marked runner is live and idle, the board leaves a clear row
for it: a runner that is not marked, asking for that row, is told it is left for
the marked one. It is set on the Runners page alone - not `hatch config` and not
a `HATCH_*` variable - and it lives on the key's config row beside the refused
models.

The board reads it on every dispatch read, so a change binds on the runner's
next dispatch with no restart. `hatch queue`, run as another runner, says why in
one sentence: *HA-12 in In Progress is left for build-box, which is preferred and
free*. A marked runner is never told this. The mark is not a refusal and takes
nothing away from anyone: with no marked runner free, the row is clear as it
always was.

Only a beating loop is free. A marked runner whose loop has stopped beating - its sessions swept, its row retired or silent past the gone horizon - is gone, and holds no work back, however often its key still calls the board to read the review queue or report a merge. A claim it renews at one checkout does not make its row at another checkout live.

`hatch runners` closes a marked runner's row with `  preferred`, after the
column rule, and `--json` carries `preferred` on every row
([`hatch runners`](cli-reference#runners)).

## The runner's name

A runner's name is its key's. The board reads it from `GET /api/me`
and shows it under **Agents → Runners** (*Watching the loop*); `hatch config
--show` marks its own `runner:` line `(from the key)`. Nothing on this side
chooses, records or sends another name - a key and a profile each carry one
name, so two profiles are two runners, and a checkout with no key has none.

A loop with no key refuses before it takes a lock, a claim or makes a request
([`work`, `go-to-work`, `do-my-work`](cli-reference)); a read command still
works, keyless, as the local person.

A loop that starts, or restarts, while the board does not answer - no
connection, or a 502, 503 or 504 - says so once and asks again every 10
seconds, with no limit, until the board answers. Then it carries on with the
night's totals and run log. Ctrl-C ends the wait at once. A key the board
refuses (401) ends the start at once, with a line saying the key was not
accepted, so a revoked key still ends the night. `queue`, `recuse` and
`standby` read the name once and do not wait.

## What the key reaches

The key claims, hops, reviews, merges and lands only inside its owner's scope.
Which projects that is, an admin sets on the person
([people, roles and keys](people-roles-and-keys#runners-and-their-keys)); the
runner has nothing to configure. An issue outside it is a `404`, a key whose
owner sees no projects finds nothing and gets no work, and a key with no
owner sees every project. The merge train follows the same rule, so a
runner scoped out of a project is never the one that drives it.

## Where the key never goes

The key stays out of the artifact: never a tracked file, a commit, a plan, an
issue or a paste. `scripts/.env` is git-ignored for that reason, and the
`hatch_ak_` prefix exists so that one which does leak is recognisable on
sight. The per-user file sits outside every repository. The
[agent block](the-claudemd-block) tells an agent the same.

## Reading the board, spending nothing

Only `work`, `go-to-work` and `do-my-work` need a checkout or a workspace to
clone into. Everything here is one request and a sentence about the answer, so
`hatch board` from anywhere is the ordinary case.

```
hatch board                       the columns, and how many cards in each
hatch queue                       every card a pass would look at, in the order it looks
hatch queue AER-1                 ...under one epic
hatch queue --mine                ...only your own
hatch next                        top workable card of "todo"
hatch next "in progress"          ...or of any column
hatch show AER-12                 the brief, plus its comments
hatch comments AER-12             the comments, without the brief
hatch questions                   everything waiting on an answer
hatch questions AER-12            ...or just this ticket's
hatch changelog                   what shipped, as markdown
hatch changelog --days 30 --before 2026-09-01 --project AER --json
hatch changelog --file            write .hatch/changelog.yml, and say whether it changed
```

`hatch queue` is the dry run for the loop, and the answer to "why did it not
pick up the ticket I meant": each line is a key, a type, a column, and either
the reason the pass would fold past it or the transition it is clear for. It
spawns nothing and writes nothing. With `--mine` it shows what a `--mine` pass
would take, and folds past everything else, naming whose it is. An empty board
says so in a sentence rather than printing a blank line: "there is nothing" and
"something went wrong and printed nothing" look identical otherwise.

`hatch changelog` prints a heading per day and a bullet per feature, with an
*Also* list of that day's fixes. `--days <n>` is the newest *n* days that
shipped something, not the last *n* calendar days; seven by default. `--before`
moves the window back to end before a date, `--project` narrows it to one key
and refuses a key nobody has, and `--json` prints the endpoint's own answer and
nothing else. A window with nothing in it prints one sentence saying so.
`hatch changelog --file` writes the repository's changelog file, exactly as the
server serves it, to `.hatch/changelog.yml` under the checkout's root, and
prints `written` or `unchanged` and the path. It does not mix with the flags
above.

### The changelog file

The runner's poll reads the file for you. For every checkout whose repository
some project elects for a changelog (the **Writes a changelog** box on the
Projects page), it reads `.hatch/changelog.yml` off the trunk and puts the
exact bytes to the board, once per sha and again when the trunk moves. A
repository nobody elects is not read. A refusal from the board is one line on
the runner's terminal and is asked again next poll.

The board compares the bytes with the file it would write and the Projects
page says which of four things it found, beside the remote:

- *changelog current at* a sha: the trunk holds exactly the board's bytes.
- *changelog behind by N entries*: the file is Hatch's, but N entries are
  missing, differ, or are ones the board no longer lists (an issue reopened).
  Bytes that differ only in order or spacing read *behind by 1 entry*.
- *no changelog on trunk yet*: nothing is at the path.
- A sentence naming the sha: the bytes are not a file Hatch wrote, because
  the header is another's or the body is not the shape Hatch writes. Move or
  remove the file before Hatch will write there. Hatch files nothing for it.

Where a repository is behind or has no file, and no changelog task for it is
open in any column (a deferred one included, so a task somebody parked is not
filed again every poll), the board files one, from the newest entry the file
lacks. A task cancelled with no commit heals at the next trunk move, since
the runner puts once per sha. So does one that has waited an hour without being
started: it stops holding the poll, and the next task is filed from the newest
entry that has no open task of its own. Each entry carries an address built from the
board's `PublicBaseUrl`, or from the address the request came in by where none
is set; a Hatch with none set, reached by a runner at a different address than
the session that wrote the file, reads *behind* until `PublicBaseUrl` is set.

Columns are found by name rather than by id, on the letters and digits alone,
so `todo` reaches the column the board calls `To Do`. `hatch next` takes the
same.

## Driving a ticket by hand

```
hatch start AER-12                move it to "in progress"
hatch move AER-12 todo            ...or to any non-terminal column
hatch comment AER-12 "sha abc123 on branch aer-12-thing"
hatch pr AER-12                   where it is being reviewed
hatch pr AER-12 https://...       ...or say where, having opened one
hatch pr AER-12 --clear           ...or take it off the one it has
hatch landed AER-12 [<sha>] [--repo <path>]    on a project that lands on the trunk, the sha it reached
hatch depends AER-12              what it waits on, and what waits on it
hatch depends AER-13 AER-12       AER-13 waits on AER-12
hatch depends AER-13 --remove AER-12        ...no longer
hatch one-pr AER-5                whether the story's tasks share its branch and one PR
hatch one-pr AER-5 on             ...turn it on for this story (or off, or inherit)
hatch dangerous AER-12 "why"      flag it: running its work could destabilise a machine
hatch dangerous AER-12 --clear    ...clear the flag
hatch ask AER-12 "how should retries be scoped?" --reason user-sees     --recommend "Per-node: one budget per node, so a slow node cannot starve"     --option "Global: one budget for the drain, simpler to reason about"
hatch verdict AER-12 pass|fail ["findings"]
hatch answer                      answer the open questions, one at a time, here
hatch api GET /api/issues?statusId=2
hatch api PATCH /api/issues/AER-12 '{"dueAt":"2026-10-01"}'
```

`hatch api` is the escape hatch for a route with no dedicated verb; see
[`api-reference`](api-reference) for the full table.

`hatch ask` is for a choice between things you can name: each `--option`
becomes something the operator presses, and `--recommend` is the one you would
take. `--reason` says why the decision is a person's, one of `user-sees`, `money`,
`privacy-law`, `hard-to-undo` or `person-only`, and the command refuses to ask without
one. One question a call, so each can be answered on its own, and then stop:
an open question blocks the ticket from being dispatched at all, and the open
tickets beneath it with it, bar an ambition's, which holds only what beneath it
is flagged dangerous (see [questions and decisions](questions-and-decisions)).

`hatch verdict` records a check session's own verdict, and a person rarely
types it. Anything but `pass` or `fail` is refused before a request is made.

`hatch landed` is for a project that lands on the trunk, where there is no pull
request to record. It records the sha the work reached the trunk at, in this
checkout's origin remote, at `<sha>` or `HEAD`; a sha not on the trunk is
refused before anything is sent.

`hatch depends` with one key reads: what that issue waits on, and what waits on
it. With two it writes an edge, and an edge gates one move, the one into the
column where the code gets written. It clears when the issue it names is
merged. Filing stories in order is not the same as saying they are ordered.

`hatch answer` walks the open questions serially on purpose: six printed at once
get answered in aggregate, which is how a wrong assumption gets in.

Every command takes `-h` for what it accepts, and [CLI
reference](cli-reference) has each one in full.

## Several runners on one machine

One machine, more than one loop - `<checkout-a>` and `<checkout-b>` below
stand for whatever paths you actually clone to, and `<profile-a>` and
`<profile-b>` for whatever you name your profiles. Nothing here needs a second
machine or a second person, though a second Hatch is covered too.

### The shapes

Four ways to arrange it, and which one you want decides the rest:

- **Shape a: two checkouts, one board.** Two clones of the one repository a project
  binds, a `go-to-work` loop standing in each, both reading the same board and
  split by tag (*Splitting the work by column*, below).
- **Shape b: one checkout, two boards, one at a time.** One clone and two
  profiles; `hatch use` moves the loop from one board to the other.
- **Shape c: two checkouts, two boards at once.** Each checkout pinned to a
  profile of its own, each loop reading its own board.
- **Shape d: a set of runners from one command.** `hatch go-to-work --runners <n>`
  (*A set*, below).

**One checkout runs one loop at a time, whatever its profile.** The loop lock
keys on the checkout alone, so shape b is a switch and not concurrency: a
second `go-to-work` in a checkout that already has one running is refused,
under the same profile or another. Running two boards together takes two
checkouts, which is shape c.

### Profiles

A profile is a named file holding the settings that belong to one board - its
origin, its key, its workspace. [Four layers](#four-layers) says
where it sits among the other layers, and what falls through to the per-user
file while one is active; [What --show prints](#what---show-prints) says how
`--show` marks each of those lines. This section is only the commands.

Create one. The file need not exist yet, and `--profile` is refused combined
with `--here`:

```
hatch config --profile <profile-a> --origin <origin>
hatch config --profile <profile-a> --key <key>
```

Origin and key go in the same file, since a key answers only to the origin it
was written beside. Read one back without switching to it:

```
hatch config --show --profile <profile-a>
```

Switch the active profile - the one-line pointer file every unpinned command
reads:

```
hatch use <profile-a>
hatch use
hatch use --none
```

Bare `hatch use` prints the active name, or `<none>`; `--none` clears the
pointer, which puts the loop back on the per-user file alone. `use` is refused
for a name with no profile file.

Pin one terminal to a profile without touching the pointer: put
`--profile <profile-b>` anywhere after the command name, or export
`HATCH_PROFILE`:

```
hatch go-to-work --profile <profile-b>
```

A pinned run ignores the pointer, and so is not moved by a later `hatch use`.

### Per checkout, per board

#### What is already per checkout

One thing already belongs to one checkout and no other, with nothing to set:

- **The loop lock.** One `go-to-work` or `work` at a time per checkout; a
  second naming the same checkout is refused, with the pid of the one already
  holding it ([one loop per served checkout](one-increment-and-the-loop#one-loop-per-served-checkout)).

The runner's name is not one of these - it is the key's, wherever that key is
read from ([the runner's name](#the-runners-name)), so `<checkout-a>` and
`<checkout-b>` on the same key are the same runner.

What is **not** per checkout is everything else. The per-user file - its
directory is the OS application-data folder, `%APPDATA%\hatch` on Windows,
`~/Library/Application Support/hatch` on macOS and `$XDG_CONFIG_HOME/hatch`
(default `~/.config/hatch`) on Linux; `hatch config --show` prints the exact
path, and is the one answer that is always right - holds the origin, the key, the agent and the workspace for
every checkout on the machine, until a profile or a checkout's own
`scripts/.env` overrides a line of it. Two checkouts left on the one `hatch
config` are the same runner wearing two names: same board, same key, same
workspace - rarely the point of running two.

#### Setting up the second checkout

In `<checkout-b>`:

```
hatch config --here --workspace <dir>
```

The light runner's tags are set on the Runners page, not here - `breakdown`
for the light runner, `build` for the primary - and the loop adopts them on
its next beat.

`<dir>` is a directory of its own, outside both checkouts - a workspace may
not sit inside a named checkout, nor a named checkout inside it. `--here`
writes this checkout's `scripts/.env` instead of the per-user file, and only
the lines the flag given it names: it never copies a per-user value down,
and it is refused outside a checkout, refused combined with `--show`, and
refused unless this checkout's git already ignores `scripts/.env`.

For a second Hatch - `<checkout-b>` pointed at a board of its own rather than
sharing `<checkout-a>`'s - add the origin and the key the same way:

```
hatch config --here --origin <origin>
hatch config --here --key <key>
```

Or give the board a profile, as in *Profiles* above, and pin `<checkout-b>`
to it: the better home when the board is one you will want to switch to
later.

A key on a command line stays in shell history; the bare `hatch config
--here` prompt asks for each in turn without echoing the key, and Enter on
any prompt keeps only what this checkout's own file already carries - never a
value read in from the per-user file or an export, even though the bracket
shown is whatever is actually active.

**Warn:** a key is read only from the file that carries the origin it pairs
with, so `--here --origin` alone leaves `<checkout-b>` keyless - the per-user
key is ignored, with a line saying which file held it - until `--here --key`
gives this checkout a key of its own. A checkout, profile or export that names
an origin and no key is keyless on purpose, whatever the per-user file
carries.

#### What --show prints in each checkout

Run from `<checkout-a>`, which carries no overrides of its own and follows
the per-user file:

```
file:             <per-user config>/config
checkout:         <checkout-a>/scripts/.env  (written by --here)
profile:          <none>
runner:           <name>  (from the key)
identity:         key "<name>", owned by <owner>
HATCH_RETRY_SECONDS:  90  (default)
HATCH_BASE:        <origin>  (<per-user config>/config)
HATCH_KEY:         hatch_ak_xxx...xxxx  (<per-user config>/config)
HATCH_CLAUDE_BIN:  <unset>
HATCH_CLAUDE_TOOLS:  <unset>
HATCH_CODEX_BIN:   <unset>
HATCH_GROK_BIN:    <unset>
HATCH_OLLAMA_HOST: <unset>
HATCH_OLLAMA_TIERS:  <unset>
HATCH_AGENT:       claude  (<per-user config>/config)
HATCH_BASE_BRANCH: <unset>
HATCH_REPOS:       <unset>
HATCH_WORKSPACE:   <unset - clones go to <per-user config>/workspace>  (profile: <none>)
```

Run from `<checkout-b>`, pinned to `<profile-b>` - shape c - which was
created with `hatch config --profile <profile-b> --origin <origin>`, then
`--key <key>`. Every board-bound line now answers from
the profile or from nothing, and says so; `HATCH_AGENT` describes the machine,
so it still folds through from the per-user file:

```
file:             <per-user config>/config
checkout:         <checkout-b>/scripts/.env  (written by --here)
profile:          <profile-b>  (<per-user config>/profiles/<profile-b>)
runner:           <name>  (from the key)
identity:         key "<name>", owned by <owner>
HATCH_RETRY_SECONDS:  90  (default)
HATCH_BASE:        <origin>  (<per-user config>/profiles/<profile-b>)  (profile active: the per-user file was not consulted)
HATCH_KEY:         hatch_ak_xxx...xxxx  (<per-user config>/profiles/<profile-b>)  (profile active: the per-user file was not consulted)
HATCH_CLAUDE_BIN:  <unset>
HATCH_CLAUDE_TOOLS:  <unset>
HATCH_CODEX_BIN:   <unset>
HATCH_GROK_BIN:    <unset>
HATCH_OLLAMA_HOST: <unset>
HATCH_OLLAMA_TIERS:  <unset>
HATCH_AGENT:       claude  (<per-user config>/config)
HATCH_BASE_BRANCH: <unset>
HATCH_REPOS:       <unset>  (profile active: the per-user file was not consulted)
HATCH_WORKSPACE:   <unset - clones go to <per-user config>/workspaces/<profile-b>>  (profile: <profile-b>)  (profile active: the per-user file was not consulted)
```

A profile with no workspace of its own gets one beside the no-profile default,
never inside it, so the two loops here do not meet in the workspace lock
below. A line written with `--here` instead would show
`<checkout-b>/scripts/.env` as its layer, and keep the note.

Each setting line is the name padded out, the value, then two spaces and the
layer it came from in brackets: `exported`, the checkout's `scripts/.env`
path, the profile file's path, or the per-user file's path. An unset line
carries no layer. The key prints as its first twelve and last four
characters, or `(set)` when it is short, never in full.

The `identity:` line calls `/api/me` with whatever origin and key are
folded above, and names the key and its owner. It prints `<unreachable>`
without calling out at all when no origin is set, and the same when the call
itself fails, so `--show` keeps working fully offline.

#### The workspace lock

Two loops serving the same board but sharing a workspace would reset each
other's clones, so a workspace is held like a checkout is. Naming one that is
already held refuses the run outright, before it claims anything:

```
hatch: the workspace <dir> is already served by pid <n>, from <checkout>.
hatch: two loops would reset the same clones - give this checkout a workspace of its own with  hatch config --here --workspace <dir>
```

Leaving the default workspace to the other loop is not a fault - it means
this run serves only the checkouts it already has, and the other loop does
whatever cloning either needs:

```
hatch: another run holds the default workspace <dir> - pid <n>, from <checkout>; this run will not clone
```

`go-to-work` holds whichever workspace it uses for the night; `work` holds it
for the one increment. [When it will not run](#when-it-will-not-run) has both
sentences in the context the renderer prints them in, and [one loop per
served checkout](one-increment-and-the-loop#one-loop-per-served-checkout) has
the lock's detail.

#### Splitting the work by column

The one-step road is the **Columns** rule on the Runners page: name the
columns a runner works, or the ones it does not, and the board stops handing
it the rest ([Refused columns](#refused-columns)). Tags remain for the finer
cut - the union of project, ancestor, issue and column - which a column rule
cannot say.

A tagged column gates every move *out of* it, hops included, for a runner
that does not advertise the union of the project's, its ancestors', the
issue's and that column's own tags. A column's own tags never reach the
column ahead of it. That cuts the other way too: a *project* tag the light
runner lacks blocks it from every column - a tagged Breakdown column, an
untagged one and the implementation column alike - so a project's own tags
cannot be used to keep implementation off a runner that only does breakdown,
and a runner that lacks one is not handed a ticket of that project at all.

The working recipe:

1. On the Statuses page - a person only, a key never - give the Breakdown
   column the runner tag `breakdown`.
2. Give the implementation column (In Progress, on a stock board) the runner
   tag `build`.
3. The light runner in `<checkout-b>` advertises `breakdown` alone; the
   primary runner in `<checkout-a>` advertises `build` alone.

Tags reserve columns; they do not partition the board. An untagged column (To
Do, In Review on a stock board) is open to both runners, as long as the
project, the ticket and its ancestors require nothing the runner lacks - a
hop is gated exactly as any other move is - and a runner advertising a
superset of what a column requires qualifies same as one advertising exactly
that. **Tags are set on the Runners page**, and the loop adopts them on its
next beat (see [what a runner
advertises](#what-a-runner-advertises)). `hatch queue`, run in either
checkout, names the missing tag by name when it passes a card over for want
of one. See also [Runner tags](the-board-and-its-columns) for the column-side
flag this recipe sets.

### A set

One terminal per checkout, each left running its own loop:

```
hatch go-to-work
```

with `hatch` on `PATH`; in a checkout of Hatch itself, `scripts/hatch.sh
go-to-work` on macOS and Linux, `scripts\hatch.ps1 go-to-work` on Windows (or,
where the execution policy refuses scripts, `powershell -NoProfile
-ExecutionPolicy Bypass -File .\scripts\hatch.ps1 go-to-work`). Each session a
loop spawns reaches that loop's own origin and key, from its standing checkout
or a clone in its own workspace. **Agents → Runners** shows what each loop
reports. Loops that report under two names are two rows; two checkouts that
report under one name are one row with a quieter line beneath it for each
checkout, giving where it is working from, its agent and OS, and what it is
doing - the same list `hatch runners` indents under a runner.

One terminal, several runners: `--runners <n>` (1 to 16) starts `n` of them
from the one command, instead of a checkout and a terminal for each:

```
hatch go-to-work --runners 3
```

Runner 1 is this checkout, served as a lone `go-to-work` would. Each of the
others gets:

- **No name of its own.** It calls `/api/me` with the same key as
  runner 1, so it reports under the same name (see [the runner's
  name](#the-runners-name)); **Agents → Runners** tells the members of a set
  apart by workspace, not by name.
- **A workspace of its own.** That is `<workspace>.n` - a sibling of the one
  being served, never a directory inside it - where it clones the repositories
  the project binds.
- **A lock of its own.** It holds that workspace like any loop does (see [the
  workspace lock](#the-workspace-lock)).

Ctrl-C and `--stop-file` stop all of them, each after the increment it is in,
and the output of each line is prefixed `[n]`. `--max-runs`, `--max-spend`
and `--max-tokens` bound the set's combined total, not each runner's own: each
runner checks the sum of what the set has done, between its increments, and a
restart of the set carries that sum forward. `--max-tokens-per-hour` is a wait
and not a stop, and it judges the set's combined last hour: each runner reads
the others' entries from the set's ledger and waits on its own. A second
`--runners` set started over the same workspaces is refused: runner 1 meets the checkout lock (`a
go-to-work is already running in <path>`) and the others meet the workspace
lock, the same refusals as in [the workspace lock](#the-workspace-lock) above.
`--runners` needs a workspace, so `--workspace off` is refused, and
`do-my-work` takes it too; [cli-reference](cli-reference#go-to-work) has the
flag.

With `HATCH_LOG` set, the host writes the set's one log
(`go-to-work-set-<yyyyMMdd-HHmmss>.log`), each member's lines prefixed `[n]` as
on screen, and the members write none. A restart of the set appends to the same
file.

### Switching the set

`hatch use <profile-b>` moves a running set to another board. Every member
that follows the active profile - one started without `--profile` or
`HATCH_PROFILE` - looks at the pointer between increments and never inside
one. The first to see it change exits `75` (`RestartExitCode`), and the set
host writes the set's restart file, so every other member finishes the
increment it is in and stops; then the whole set comes back on the new
profile's board, with the night's totals carried forward. A member pinned with
`--profile` or `HATCH_PROFILE` never looks.

Unsupervised, or run with `--no-restart`, there is nothing to bring the set
back, so it stops instead and says why. A downloaded `hatch` is its own
supervisor: its launcher starts the set's host again, and the set restarts
together ([Restarts](one-increment-and-the-loop#restarts)). [Restarts](one-increment-and-the-loop#restarts)
has the rule in full, including a pointer that names a profile with no file.

## Starting it at login

`hatch standby install` registers a login item that starts this checkout's
loop at every sign-in, with no terminal and no signed-in session required:

- **Windows** - a Task Scheduler logon task, registered with `schtasks
  /Create /XML` under the signed-in user (no elevation needed), run through
  `conhost.exe --headless` so no window opens.
- **macOS** - a launchd agent (`~/Library/LaunchAgents/<id>.plist`) with
  `RunAtLoad`; nothing ever calls `launchctl`.
- **Linux** - a systemd user unit, `enable`d but never started with `--now`,
  where `systemctl --user show-environment` succeeds; otherwise an XDG
  autostart entry (`~/.config/autostart/<id>.desktop`), for a login that
  never starts the user session systemd would run the unit under.

In a downloaded `hatch` the item names the launcher, the file you downloaded,
and never a build kept under `versions/`, so removing an old build cannot break
the loop that starts at sign-in. Run from a kept build with no launcher above it,
`hatch standby install` refuses in one sentence. An item an older build wrote is
still found by `hatch standby show`.

It starts the loop **paused**: the loop heartbeats but takes no ticket until
something sets it running - the Runners page's **Resume**, or a `go-to-work
--standby` run by hand reaching the same row. Everything the loop prints
lands in its log, at the per-user hatch folder's
`logs/standby-<fingerprint>.log` (`%APPDATA%\hatch\logs\...` on Windows),
which a crash leaves readable.

`hatch standby remove` forgets the login item alone - a loop already running
keeps running. `hatch standby show` (or bare `hatch standby`) names whether
the item is installed, the command and log it uses, and the pid of the loop
holding this checkout's lock right now, if any.

A login item sees no export from your shell profile, so the prompt cache
variable above never reaches a loop started at login that way. Put it in `env`
in `~/.claude/settings.json` instead, which Claude Code reads for every session
it starts: `{ "env": { "CLAUDE_CODE_PROMPT_CACHE_TTL": "1h" } }`. That route
has not been checked against a session that returned an hour-long cache write.

In Hatch's own checkout - where `scripts/hatch.sh` and `src/Hatch.Cli` both
exist - the registered command runs the supervisor (`hatch.ps1` on Windows,
`hatch.sh` elsewhere) rather than the installed binary directly, so a
`src/Hatch.Cli` change landed on the trunk restarts the standby loop as the
new build, the same as any other supervised run.

Running `scripts/hatch.ps1` at all needs the execution policy to allow it:
`Set-ExecutionPolicy -Scope CurrentUser RemoteSigned`, or run it through
`powershell -NoProfile -ExecutionPolicy Bypass -File`.

## What states it was in

The board keeps a record of every change in a runner's state, so a script or a
page can ask what a runner was doing an hour ago, or last night. It keeps six
states: `running`, `paused`, `stopping`, `exhausted` (out of Claude usage),
`agent-down` (with its kind) and `gone`. Working and idle are not kept. They
change with every ticket, and the board does not keep a record of that. A
runner held back by its hourly token cap reads as `running`, since the cap only
makes it wait.

Ask for it with the states route, which answers the stretches that overlap a
range, oldest first:

```
hatch api GET "/api/runners/<name>/states?from=2026-09-08T00:00:00Z&to=2026-09-09T00:00:00Z"
```

With no range it is the last 24 hours. A stretch that began before the range
starts where it began, and the one still standing has no end. The read writes
nothing: a stretch that ran out since the runner last spoke is worked out as it
is read. See `GET /runners/{name}/states` in the API reference.

## When the board pauses a session

The board stands a session down for an hour for one of two reasons:

- **Three releases in a row spent nothing.** The count is per session, not per
  ticket: three tickets, one each, pause it the same as one ticket three times.
- **One ticket claimed again and again.** The same key at the same checkout
  claimed one ticket twenty times in the last hour, and the ticket did not
  move.

Both write the same pause, with the same line, failure and *Lift pause* button.
The first bullet below is the second reason; the rest describe the pause and
how the first reason counts.

- **One ticket claimed again and again.** When a claim comes in, the board
  counts the claims of that ticket by the same holder - the same key at the
  same checkout - over the last hour. The count is the goose's streak, read
  the same way: it stops at a column change, a new head commit on the ticket's
  pull request, a new commit on its build verdict, or a claim by another
  holder, and two sessions taking turns on one ticket are each counted on
  their own. The claim that makes the count reach `Hatch__RunnerPauseClaims`
  (twenty) is refused `409`, and the session is paused in the same save. No
  claim is taken and no claim event is written. The line names the ticket and
  the count, for example *20 claims on AER-12 in the last hour, and it has not
  moved*. A refused claim leaves no event, so the count starts again after the
  pause: a lifted pause, or one that ran out, is met by a count of one. The
  goose's [`claim-repeating`](the-goose#claim-repeating) finding reports the
  same streak earlier, at five, and changes nothing.

- **What counts.** Every release the runner makes with its claim token, with
  any outcome or none, except `preempted`, which the board ordered itself. The
  board reads the work-log rows posted since the claim. Rows that spent no
  tokens and ended in error add one. Rows that spent tokens set the count back
  to zero. No row since the claim leaves it alone. The board trusts the work
  log over the runner's word, because an older build sends no outcome at all.
  The `spentNothing` mark on the release, and the let-go count that reads it,
  are unchanged and still follow `dropped` releases only.
- **What the board writes.** On that session alone, `agentDownUntil` an hour
  ahead, `agentDownKind` `board-paused`, and `agentDownLine` saying how many
  sessions ended in error and the last ticket's key. Another session under the
  same key is untouched. The count goes back to zero.
- **How it ends.** When `agentDownUntil` passes, or an operator lifts it early
  on the Runners page - see below. Nothing else sweeps it. Until then
  a heartbeat from the session cannot clear or reword it, and a session
  restarted into the same checkout starts with the same pause. A paused
  session is left out of the peer set and the driver election, as any session
  with an agent down is.
- **Where you see it.** The Runners page reads `Paused by the board until
  3:40pm`, with the board's line after a dash, on the session's line and on the
  runner's row. `hatch runners` prints `paused by the board` and `board said:`.
- **What it stops.** While the pause lasts, the session's heartbeat is
  answered `paused`, so the loop takes nothing, and a claim from that
  checkout is refused `409` with a sentence naming the pause. A claim the
  session already holds is left alone. The stored state is not changed.
- **Lifting it.** A person, never a key or a keyless runner, can end the pause
  without waiting out the hour: the Runners page draws a *Lift pause* button
  on a session the board paused, and nowhere else. It clears
  `agentDownUntil`, `agentDownKind` and `agentDownLine` on that session and on
  any ended row at the same key and checkout, so a restarted loop does not
  inherit the pause back from the row it replaced, and resets the failure
  streak to zero. The next heartbeat is answered with the session's own
  stored state, and its next claim is taken as normal - but three more
  releases after rows that spend nothing pause it again, and so does a
  fresh run of repeated claims. It does not touch a pause the
  session set on itself (`not-starting` or `signed-out`); those are the
  runner's own to clear. See [watching the loop](watching-the-loop) for the
  button, and [troubleshooting](troubleshooting#a-session-keeps-getting-paused-by-the-board)
  for what to fix before lifting it.
- **Setting it.** `Hatch__RunnerPauseAfter` (default `3`, `0` turns it off),
  `Hatch__RunnerPauseClaims` (default `20`, `0` turns it off) and
  `Hatch__RunnerPauseMinutes` (default `60`); see
  [deployment overview](deployment-overview).

## When it will not run

- **`hatch: no claude CLI on PATH.`** The runner looks on `PATH` only — never
  an editor extension's bundled copy, which moves with that extension's own
  updates and would break on somebody else's release schedule. Install the
  CLI, or name it in `HATCH_CLAUDE_BIN`, which must point at a file that
  exists. Under another agent the message names that agent's CLI instead
  (`hatch: no codex CLI on PATH.`) and the setting is `HATCH_CODEX_BIN` or
  `HATCH_GROK_BIN`; `ollama` runs through the `codex` CLI, so it is
  `HATCH_CODEX_BIN` there too.
- **`hatch: cannot tell which branch is the trunk here`.** `origin/HEAD` is
  not set in this clone. `git remote set-head origin -a` fixes it, or name
  the branch in `HATCH_BASE_BRANCH`.
- **`hatch: the tree has changes in it that would not stash`.** A merge in
  progress, or a conflicted file. Clear it by hand, or run with
  `--abort-merge` to clear any merge in progress automatically and carry on -
  it discards whatever was uncommitted in that merge, so use it only when the
  conflict is nobody's to keep. At an interactive terminal with nothing
  having answered that question in advance, a merge in the way prints an
  orange banner naming it instead and waits 30 seconds for `a` to abort it
  and carry on; a runner with keys off (a pipe, `--no-keys`, `TERM=dumb`, or
  redirected output) refuses at once rather than waiting on a person who is
  not there.
- **`hatch: a go-to-work is already running in <path>, pid <n>`.** One loop
  per checkout. Join that one, stop it, or use another checkout.
- **`hatch: the workspace <dir> is already served by pid <n>, from
  <checkout>.`** Two loops would reset the same clones. Give this checkout a
  workspace of its own with `hatch config --here --workspace <dir>`, or stop
  the other loop. `go-to-work` holds the workspace for the night and `work`
  for the one increment.
- **`hatch: another run holds the default workspace <dir> - ...; this run will
  not clone`.** Nothing is wrong: another loop holds the default workspace, so
  this run serves its own checkouts and the other loop does the cloning.
- **It claims nothing after running out of usage.** That is the wait working.
  A session that ended on a usage limit sets the wait to the reset it
  reported, and a probe reading room in the session window does not end it
  early - the limit may bind only a model the check does not run on. A reset
  given as a clock time, such as `resets 2:00am`, is read as its next
  occurrence in the runner's own zone, never an instant already past. The
  wait ends when that time passes, or at the window's own length, five hours
  for a session and seven days for a weekly limit, whichever comes first. One
  cheap check session then runs before the first claim.
- **A runner out of usage reads `gone` for a while.** It should not: from the
  release of its ticket to the reset, its record reads `exhausted`, then
  `running`. A loop beats at least every thirty seconds all through the wait,
  whatever the usage probe is doing. The probe runs after a beat and never
  holds one back, since one that fails can take half a minute and the board
  reads a runner as gone after ninety seconds without a beat. A `--once` run
  beats on the same row but says nothing about the account, and cannot clear
  a loop's wait.
- **It picked up nothing.** `hatch queue` says why, per card: no playbook
  leads out of that column for that type, an open question, a person's name
  on it, a ready date not yet arrived, another runner's claim, or a project
  bound to repositories this runner has no checkout of.
- **`hatch: could not reach <origin> for 90s - ...`** See [when a call
  fails](cli-reference#when-a-call-fails).
- **The agent never started** (the CLI wrote something and ended before its
  first stream event):
  - the increment ends released `unstarted`, which the board's let-go count
    steps over;
  - the terminal's tally lists it as
    `hatch:   unstarted  HA-12  the agent never started - the CLI said "..."`
    (the quoted last line is left off where the CLI wrote nothing);
  - the ticket gets one comment, *"An unattended increment could not start its
    agent on this runner and left HA-12 untouched."*, then what the CLI wrote in
    a fenced block and *"It exited N."*;
  - it is **not a stall**: no let-go comment, no mark, no question, and not
    one of the three failed increments - it neither resets nor advances them.
    A `--quiet` run is never read this way.
- **The agent is signed out** (an expired OAuth session, a rejected key, a
  prompt to log in again, however far the session got): one increment is
  enough - the ticket goes back with one comment saying the agent needs
  signing in again, and the runner pauses itself at once rather than waiting
  for a second run to say the same thing twice. See
  [troubleshooting](troubleshooting#the-runner-says-its-agent-needs-signing-in).
- **`hatch: {model} is off this runner's list until {clock}`** (or `for the
  rest of this run`):
  - the increment ends released `unservable` - the model is one the account
    cannot spawn, learned from the one refusal;
  - the terminal's tally lists it as
    `hatch:   unservable  HA-12  fable is not one this runner can spawn`
    (three spaces after `hatch:`, two after `unservable` and the key, as
    `GoToWork.cs:420` writes it);
  - the ticket gets one comment, *"This runner's Claude no longer offers
    fable, until 3:40am."* (or *"..., for the rest of this run."*), then the
    branch, sha and resume command (`Lifecycle.cs:340`; `Claude` is the
    adapter's display name);
  - it is **not a stall**: no let-go comment, no mark, no question, not one
    of the three failed increments - the next pass does not take that
    ticket, because the beat drops the model and the board folds it with
    the model sentence in `### Models`;
  - a restart keeps the narrowing, a fresh start forgets it
    ([one increment and the loop](one-increment-and-the-loop#stalls)).
