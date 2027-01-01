---
title: CLI reference
section: Reference
order: 20
summary: Every hatch command, what it takes, what it prints, and what it leaves on the board.
---

This is the whole surface of one binary, `hatch`, published for macOS, Windows
and Linux. `hatch --help` lists it, and every command takes `-h` for its own
usage block. `-h` and `--help` count only as the first argument: four commands
take prose, so a comment that reads `--help` is a body, not a request for help.
A usage mistake is different from a failed call (see [When a call
fails](#when-a-call-fails)): it prints `hatch: ` and what was wrong, a blank
line, then that command's usage block, all on standard error, and exits `1`.
Which origin it talks to, and which key it calls with, come
from four layers of settings, highest first: [the runner](the-runner) has how
to get the binary and what those layers are, and [`environment-variables`](environment-variables) has
every variable.

`--profile <name>` is taken out of the arguments of any command, wherever it
appears, and uses that profile for the one call; it also pins the run, so
`hatch use` never moves it. Given twice, the last wins; given with no name it
is refused with `hatch: --profile takes a name`; a name with no profile file
behind it is refused with `no such profile`. `HATCH_PROFILE` does the same
without the flag.

## Every command

| Command | Needs a checkout | Writes to the board |
|---|---|---|
| `config` | No | No: it writes local files only |
| `use` | No | No: it writes local files only |
| `image` | Yes | No |
| `install` | No | No: it writes the toolchain folder on this machine only |
| `version` | No | No |
| `standby` | Yes | No: it registers or forgets a login item on this machine |
| `board` | No | No |
| `next` | No | No |
| `queue` | No | No |
| `changelog` | Only with `--file`, unless `--repo` names the remote | No: `--file` writes one local file only |
| `readme` | Only with `--file` | No: `--file` writes one local file only |
| `render` | No | No: it writes only the picture, never into the checkout |
| `runners` | No | Only with `refuse` and a model, or `--lift` |
| `show` | No | No |
| `comments` | No | No |
| `todos` | No | No |
| `start` | No | Yes: marks the ticket local, then moves it |
| `local` | No | Yes: marks the ticket local, or lifts the mark |
| `move` | No | Yes: moves the ticket |
| `comment` | No | Yes: adds a comment |
| `pr` | Only with `--title` | Only with a `<url>`, `--clear`, `--none "reason"` or `--title` |
| `landed` | No: reads git where it stands, or where `--repo` says | Yes: records a sha |
| `designed` | No | Yes: says the design is done |
| `verdict` | No | Yes: records a verdict |
| `depends` | No | Only with a second key |
| `split` | No | Yes, unless `--plan` |
| `readiness` | No | No |
| `ladder` | No | Only `propose`, which files a proposal and changes nothing live |
| `numbers` | No | Only `post` and `remove`, which store and remove numbers on a project's areas |
| `waiting` | No | No |
| `capability` | Only `judge` with no `--sha`: it reads the head of the checkout it stands in | Only with `add`, `edit`, `place`, `move`, `remove` or `judge` |
| `serves` | No | Only with ids or `--none` |
| `attachment` | No | Only `add`, which uploads a file onto an issue or into a project |
| `change` | No | Only with `outcome` |
| `one-pr` | No | Only with `on`, `off` or `inherit` |
| `dangerous` | No | Only with a reason or `--clear` |
| `stopgap` | No | Only with a reason, `--cause` or `--clear` |
| `human-note` | No | Only with `--do`, `--minutes`, `--with` or `--clear` |
| `pick` | No | Only with `--planning` or `--coding` |
| `omit` | No | Only with a runner and reason, or `--lift` |
| `recuse` | No | Yes: omits this runner's own name |
| `dream` | No | Yes: adds a dream |
| `known-failure` | No | Only with `add` or `retire` |
| `trunk` | No | No |
| `ask` | No | Yes: adds a question |
| `questions` | No | No |
| `answer` | No | Yes: answers a question |
| `takeover` | No | Yes: offers a takeover, or gives one back |
| `api` | No | Whatever the route does |
| `work` | Yes | Yes |
| `go-to-work` | Yes | Yes |
| `do-my-work` | Yes | Yes |

The order is the order the binary knows them in, and `hatch --help` prints the
same list. Two more commands exist and are left off the table because nobody
types them: one is called by the container runner's entrypoint, and one by a
session's hooks. They are in `--help`, in their own groups.

`work`, `go-to-work` and `do-my-work` need a key, and a checkout or a workspace
to clone into, and `standby` needs the checkout it registers a login item for.
Everything else is one request and a sentence about the answer, so
it runs from anywhere. Every write carries the key's name as its actor, so the
ticket's history says who did what without anybody being asked to record it.

## The commands

### config

```
hatch config [--show | --origin <origin> | --key <key>
              | --repo <path>... | --workspace <dir> | --models <model>...
              | --has <entry>... | --runner-base-image <image>
              | --log on|<dir>|off | --dangerous on|off | --install on|off]
             [--here | --profile <name>]
```

Asks for the origin and the key, and writes them to a per-user file where they
follow you between checkouts, so you do it once. A runner's name is its key's,
so there is no name to give. Left blank, the key is probed with no key: against
a Hatch with its wall off, `hatch config` offers `Create a runner on this
board? [Y/n]`, asks `Runner name [<suggestion>]`, creates the runner, writes
its secret as the key and prints `created runner <name>`; a taken name is
refused and nothing is written, and the runner has no owner until an admin sets
one. Against a Hatch with its wall on, it says there is no key, and you
create the runner on the Runners page; then `hatch config --key <key>`. A loop
needs a key either way. Never put it in a repository.

- `--show` says what is set and which layer each value came from, including an
  `identity:` line naming who `/api/me` says the caller is - printed as
  `<unreachable>` rather than failing when the origin is unset or does not
  answer - and `has:`/`missing:`, plus an `<id> via:` line for each tool the
  shell or `PATH` answered, detected quietly and merged with `HATCH_HAS`.
  What it prints is in [the runner](the-runner#what---show-prints).
- `--origin <origin>` writes the origin alone, asking nothing, and leaves the
  key and everything else as they were.
- `--key <key>` writes the key alone, and needs an origin already set. A key on
  a command line stays in shell history; the prompt does not, so prefer the
  prompt on a machine other people can read.
- `--repo <path>` also serves that checkout, for a loop with no checkout of its
  own. It is repeatable, each path must exist and carry a `.git`, and bare
  `--repo` clears them.
- `--workspace <dir>` names the directory where the runner clones what the
  board binds and it has no checkout of. `--workspace off` never clones.
- `--log on|<dir>|off` writes `HATCH_LOG`, where this runner's log goes: `on` is
  the `logs` folder beside the per-user file, a directory is made if it is not
  there (and refused, with nothing written, if it cannot be), and `off` keeps
  none. The setting is only recorded here.
- `--dangerous on|off` writes `HATCH_DANGEROUS`: `off` makes this runner refuse
  work flagged dangerous, and `on` (the default) takes it. Written on the
  runner's row on every beat ([the runner](the-runner#what-a-runner-refuses)).
  Any other value is refused, with nothing written.
- `--install on|off` writes `HATCH_INSTALL`: `off` makes [`hatch
  install`](#install) refuse on this machine, and `on` (the default) lets it
  put toolchains in the folder Hatch owns. Machine-bound. Any other value is
  refused, with nothing written.
- `--models <model>...` writes `HATCH_MODELS`, the models this runner
  advertises. Give each its own `--models` (`--models haiku --models sonnet`);
  a bare `--models` clears them and the agent's default stands. Each is an alias
  (`haiku`, `sonnet`, `opus`) or a pinned id of `HATCH_AGENT`'s agent, at most
  100, trimmed and deduplicated. One that is neither, one of another agent, or a
  comma inside one (`--models haiku,sonnet`) is refused, naming it, with nothing
  written ([the runner](the-runner#models)).
- `--has <entry>...` writes `HATCH_HAS`, what this machine has that detection
  cannot see. Give each its own `--has` (`--has dotnet@10 --has node`); a bare
  `--has` clears them. Each is an `id` or `id@version` the master list knows,
  trimmed, lowercased and deduplicated. One it does not know, or a comma inside
  one (`--has dotnet,node`), is refused, naming it, with nothing written
  ([the runner](the-runner#has)).
- `--runner-base-image <image>` writes `HATCH_RUNNER_BASE_IMAGE`, the image
  [`hatch image dockerfile`](#image) starts from when `--base` is not given.
  Written alone, everything else as it was. An image with a space or line break
  in it is refused with nothing written.
- `--here` writes this checkout's `scripts/.env` instead of the per-user file,
  for every write above. The checkout's git must already ignore the file.
  Refused outside a checkout or combined with `--show`.
- `--profile <name>` writes that profile's own file instead of the per-user
  file, for every write above. The file need not exist yet. Refused combined
  with `--here` (two different places to write) or an invalid name. `--show
  --profile <name>` reads the named profile as if it were active, without
  switching to it.

It touches no ticket and no column, so it writes nothing to the board.

### use

```
hatch use [<name> | --none]
```

Switches, shows or clears the active profile: the one-line pointer file that
names which profile file is layered in. It reads and writes local files only,
so it works with nothing configured.

- `hatch use` alone prints the active profile's name, or `<none>`.
- `hatch use <name>` makes `<name>` the active profile and prints it. It is
  refused, naming the profiles directory, unless a profile file by that name
  already exists there.
- `hatch use --none` clears the active profile.

It touches no ticket and no column, so it writes nothing to the board.

A running `go-to-work` that follows the active profile restarts, or stops
saying why, when this moves the pointer; see
[Restarts](one-increment-and-the-loop#restarts).

### image

[Project runner images](project-runner-images) follows the chain this command
is one link of, end to end.

```
hatch image dockerfile [--base <image>] [--repo <path>]... [--all]
hatch image build [--base <image>] [--image <name>] [--platform <list>] [--push]
                   [--repo <path>]... [--all]
hatch image workflow
```

`dockerfile` prints the Dockerfile this checkout's `.hatch/dependencies.json`
renders to. It reads the checkout and the machine-bound settings and makes no
board call, so it works with nothing configured; it needs no Docker either.
[`build`](#build) builds that text; [`workflow`](#workflow) hands out a CI
that renders and builds it in a repository's own GitHub Actions.

With neither `--repo` nor `--all`, both render for the standing checkout
alone, exactly as below. Given several repositories, both render one
Dockerfile carrying the **union** of their declared sets - a set union, not
a composition of images - and a runner built from it advertises the union.

- `--repo <path>` is repeatable: given, the build renders for exactly the
  named checkouts, in the order given, deduplicated. Each needs only a
  `.git` - no `origin` is required, unlike a named checkout `hatch queue`
  serves. The standing checkout is not added automatically; name it too if
  it belongs among the several.
- `--all` renders for every checkout this runner serves: the standing one,
  every `HATCH_REPOS` entry, and the workspace's clones - the same set
  [`hatch queue`](#queue) would serve. A stray under the workspace prints the
  same line every other command prints for one.
- `--repo` and `--all` together are refused: `image build/dockerfile takes
  --repo or --all, not both`.

Resolving to more than one repository:

- Each repository's own declaration is read and validated on its own first,
  so an unknown id, a bad version, or a dependency with no install recipe
  refuses the whole build exactly as it would alone, naming that repository
  too: `hatch: <repository> - <the same sentence>`.
- A dependency pinned to two different versions across repositories refuses
  in one sentence naming the dependency and both repositories: `` hatch:
  `<id>` is declared at <v1> by <repoA> and at <v2> by <repoB> - a recipe
  installs one version ``.
- The union renders in the same canonical id order a single declaration
  renders in.
- No repository's own `.hatch/runner.Dockerfile` is read - there is no
  single owner to take it from once there is more than one repository.
- `build` past one resolved repository requires `--image`: `hatch: more than
  one repository - pass --image <name>, there is no single repository to
  derive an image name from`. `dockerfile` takes no `--image` either way.
- The tool's working directory and build context (`.`) is the first resolved
  repository.

The text, in order:

1. `FROM <base>`.
2. Each declared dependency's install recipe, in id order. What a recipe requires
   is installed too, so `playwright-browsers` brings `node` in bare.
3. `.hatch/runner.Dockerfile`, byte for byte, only when the repository has one. A
   file with no final newline is followed by one `\n`, which is not part of it.
4. The resolved set, in the declaration's own shape (an id string, or an object
   with `id` and `version`), written to `/etc/hatch/dependencies.json` and
   carried as the image label `hatch.dependencies`.
5. `ARG HATCH_IMAGE`, `ENV HATCH_IMAGE=${HATCH_IMAGE}` and `LABEL
   hatch.image="${HATCH_IMAGE}"` - a build arg rather than a literal, since the
   name is not known until [`build`](#build) resolves one, and empty from a
   plain `docker build` of this text, which is how a runner tells a built
   image from the generic one ([the runner](the-runner#image)).

The same declaration renders the same bytes, however its entries are ordered.

- `--base <image>` is the image to start from. It wins over
  `HATCH_RUNNER_BASE_IMAGE`, which `hatch config --runner-base-image <image>`
  writes; with neither, the command says so, naming both. An image is one word.

The baked block runs after `runner.Dockerfile` and writes under `/etc`, so a
`runner.Dockerfile` must leave the user as root. The heredoc needs BuildKit.

It refuses, in one sentence, when the checkout has no `.hatch/dependencies.json`
(naming the path), when the file is not a valid declaration, and when a declared
dependency ships no install recipe - that repository stays on host runners.

It touches no ticket and no column, so it writes nothing to the board.

#### build

Builds and tags the image the Dockerfile above describes. It takes `--base` and
refuses exactly as `dockerfile` does, because it renders the same text in the
same process, and gives the tool exactly those bytes on standard input:
`build -f - --platform <platforms> -t <image> --build-arg HATCH_IMAGE=<image>
.`, run from the resolved repository's root (the first, past one), so
`.hatch/runner.Dockerfile`'s own `COPY` lines resolve against the checkout as
they would for `docker build` by hand - moot past one repository, since no
repository's fragment is read there.
The tool's own output is shown as it comes. Nothing is pushed unless `--push`
says so. `HATCH_IMAGE` carries `:latest` appended where `<image>`'s own last
path segment names no tag - a registry's port is not one - since that is the
tag a plain `docker build -t <image>` leaves it under.

- It runs `docker`, or `podman` where there is no `docker`. With neither on
  `PATH` it says so in one sentence naming both.
- `--image <name>` is the name to tag, one word. Resolving to more than one
  repository, it is required - see `--repo` and `--all` above. With one,
  without it the name comes from the checkout's `origin` remote,
  whichever of `https://`, `ssh://` or `git@host:` form it is written in
  (credentials in the URL are ignored): a `github.com` origin gives
  `ghcr.io/<owner>/<repo>/hatch-runner`, lowercased, because a registry
  refuses uppercase. Any other host has no registry Hatch can name, and so
  does no `origin` at all; both are refused, naming `--image`.
- `--platform <list>` is a comma list of `os/arch`, such as `linux/arm64`.
  Without it the platforms are read off the base image itself - never a fixed
  pair, since `--base` can point anywhere. The registry's manifest list is
  read first (`docker buildx imagetools inspect`, then `docker manifest
  inspect`; podman's `manifest inspect`), skipping the attestation entries; a
  base only this machine holds, such as one built a step earlier, has no
  registry manifest, so its own platform is read from the local image instead.
  Where none of that reads, the build is refused, naming `--platform`.
- `--push` pushes the image once it is built, a bare switch given once. The
  name the build resolved is pushed first and, on success, the command says
  `hatch: pushed <name>`. Registries differ on whether a name nests three
  segments deep: Docker Hub takes two only, GHCR and most OCI registries take
  more. When the push is rejected in words that name the repository name itself
  (`invalid reference format`, `invalid repository name`, `repository name must
  be`, `name invalid`, `NAME_INVALID`, `repository name not valid`), the image
  is tried once more as `<registry>/<owner>/<repo>-hatch-runner` - tagged with
  the flat name, not rebuilt - and the line says which name it reached: `hatch:
  pushed <flat> (the registry rejected <nested>)`. A rejection that reads as the
  login or the network (`unauthorized`, `denied`, `authentication required`,
  `forbidden`, `no such host`, a timeout, a refused connection) never retries,
  even when the same output also names the repository, and neither does any
  failure that is neither; the exit code is 1 after the tool's own output and a
  line naming the step that failed, such as `hatch: docker push failed`. The
  retry rebuilds under the flat name rather than tagging the image already
  built - the recipe layers are cached, so it costs little - which is how the
  baked `HATCH_IMAGE` ends up carrying the name actually pushed rather than
  the one the registry rejected. A flat name that is rejected too stops there:
  two attempts at most. A `--image` that does not end in `/hatch-runner` has no
  flat name, and its rejection is reported as it came.

A list of more than one platform cannot be loaded into a classic local image
store (Docker's containerd store can). Where the tool refuses one, it says so
itself and the build fails; the line after it names `--platform` as the way round
it, or `--push`, which builds and pushes in one step and so never loads the
list: `docker buildx build --push`, or for podman a manifest built, then
`manifest push --all`. The exit code is 1. `--push` needs a registry login this
command never asks for, so run `docker login` (or `podman login`) first.

It touches no ticket and no column, so it writes nothing to the board.

#### workflow

Prints a GitHub Actions workflow that builds and pushes a repository's own
runner image from its own CI, so it reaches a moved base image or recipe
without anyone remembering to run `build` by hand. It takes no flags, reads
nothing and writes nothing: no checkout, no board call, no file. Committing
the text it prints as `.github/workflows/hatch-runner-image.yml` is a change
made by a ticket in that repository, the same way the agent block and
`.hatch/playbooks.yaml` are - Hatch has no write path into a project
repository and does not grow one.

The workflow runs on a push to the trunk touching `.hatch/**` or the workflow
file itself, on `workflow_dispatch`, and on a weekly schedule. It needs
`contents: read` and `packages: write`, and logs into the registry with the
run's own `GITHUB_TOKEN` - no secret of the repository's own to manage.

- `HATCH_RUNNER_BASE_IMAGE` is that repository's own GitHub Actions repository
  or organization variable (Settings > Secrets and variables > Actions >
  Variables) - a different thing from the `hatch` setting of the same name
  `--base` and `hatch config --runner-base-image` read, which this workflow
  never consults. Unset, the first step fails naming it and where to set it.
- `HATCH_RUNNER_IMAGE_NAME` is the same kind of variable, for the image name.
  Unset, the name is derived the way `--image` derives it for `build`.

It renders by running `hatch image dockerfile` *inside* the base image, with
the checkout mounted - the base image carries `hatch`, so the run downloads
nothing from the board and needs no network path to it - and then builds and
pushes the rendered Dockerfile with `docker/build-push-action`, for
`linux/amd64,linux/arm64`, tagged `latest` and the commit sha.
The build also passes `--build-arg HATCH_IMAGE=<name>:<sha>`, baked into the pushed
image the same way [`build`](#build) bakes it for its own `--build-arg`, so a
runner started from the pushed image reports one on [`runners`](#runners)'s
`image` field.

[`build --push`](#build) is the other way to build and push the same image:
anyone with Docker runs it, from a laptop, a runner host, or a CI that is not
GitHub's.

It touches no ticket and no column, so it writes nothing to the board.

### install

```
hatch install <id>[@<version>]...
```

Puts a dependency on this machine with no administrator: `hatch install
dotnet@10.0.100` runs Microsoft's installer into the toolchain folder, `toolchains`
beside the per-user file `hatch config` writes, in a subfolder named for the id.
On macOS and Linux that is `dotnet-install.sh`; on Windows it is
`dotnet-install.ps1`, run through the Windows PowerShell every Windows has with
`-NoProfile -ExecutionPolicy Bypass`. The script is downloaded fresh each time
from `dot.net`, the address the image recipe uses. It reads the machine-bound
settings and makes no board call, so it works with nothing configured.

- A version of one or two components (`dotnet@10`, `dotnet@10.0`) installs
  that channel's latest SDK; three components is that exact SDK, the same rule
  as the image recipe. A bare `dotnet` is refused with a sentence asking for a
  version. An exact SDK the folder already holds is not downloaded again: the
  command says so and exits 0.
- `pwsh` installs PowerShell 7 with no installer at all: the archive for this
  platform and architecture (Windows, macOS and Linux, x64 and arm64), chosen
  from PowerShell's own GitHub release feed, its sha256 checked against the hash
  the release publishes before anything is unpacked, then unpacked in-process
  into `toolchains/pwsh`. The old folder is replaced only once the new one
  has run `pwsh --version`, and is put back if the swap fails. On macOS the
  quarantine mark is cleared. Alpine (musl) and architectures other than x64 and
  arm64 are refused in one sentence. The version follows the same
  component rule: `pwsh@7` is the latest stable 7.x, `pwsh@7.6` the latest
  7.6.x, `pwsh@7.6.2` exactly that release, and a bare `pwsh` the latest stable
  release, saying which it chose. Prereleases and drafts are never chosen. An
  exact version the folder already holds is not downloaded again; a channel
  reads the feed and skips only the archive when its latest is already there.
- `docker`, `postgres` and `make` are refused with one sentence each saying how
  to install them by hand. An id the master list does not know is refused with
  the list's own sentence.
- `node` has a recipe too, and brings `npm` and `npx` with it. `node@22` installs
  the latest 22.x release, `node@22.1` the latest 22.1.x and `node@22.1.0` exactly
  that; a bare `node` installs the latest long-term-support release and says so.
  The release is chosen from `nodejs.org`'s own release index, never a
  prerelease, comparing numbers (22.10 is above 22.9). The archive for this
  platform and architecture is checked against the vendor's SHA-256 list before
  it is unpacked, and a mismatch installs nothing. It is unpacked into the single
  folder `toolchains/node`, replacing what was there only once it has fully
  unpacked, so `node@20` replaces `node@22`. A release the folder already holds
  is not downloaded again: the command says so and exits 0.
- `playwright-browsers` runs inside a checkout rather than from a vendor
  archive: `npm ci` where it holds a `package-lock.json`, then `npx playwright
  install`, so the browsers landed match whatever version that checkout's own
  lockfile pins. It takes no version - there is nothing to choose, the
  checkout already has. `node` installs first, through its own recipe above,
  when this host has none. Run outside a checkout it is refused, saying it
  needs one. On Linux, where the browsers need system libraries only an
  administrator can install, a failure ends with Playwright's own last line
  and says `npx playwright install-deps` needs one.
- Several ids may be given. Each prints one line - `hatch: installed dotnet
  10.0.100 to <dir>`, or `hatch: could not install dotnet 10.0.100 - <the
  tool's last line>` - and the exit code is non-zero if any failed.
- A download or unpack that fails leaves nothing new on `PATH`: the installer
  works in a staging folder, and only a finished result is merged into the
  toolchain folder.
- It is refused where `HATCH_INSTALL` is `off` (`hatch config --install off`),
  and inside a container image, which is built from its declaration instead -
  see [`image`](#image).

Every `hatch` command puts the toolchain folder's tools first on its own `PATH`
and sets `DOTNET_ROOT` for the .NET one, for itself and for everything it starts, so `hatch
queue` advertises what was just installed with no restart. See [the
runner](the-runner#the-toolchain-directory).

It touches no ticket and no column, so it writes nothing to the board.

### version

```
hatch version
```

Prints one line of JSON: `{"revision":"<sha or dev>","sequence":N,"launcher":N}`
- this build's git revision and commit sequence, and the launcher protocol
version it speaks. It reads no settings, makes no board call and needs no
checkout, so it answers on a bare machine - what a launcher checking a
downloaded build runs before anything else about that build is known.

It touches no ticket and no column, so it writes nothing to the board.

### standby

```
hatch standby [install | show | remove]
```

Registers, shows or forgets the login item that starts this checkout's loop
(`hatch go-to-work --standby`) whenever its operator signs in. It makes no
board call, but it needs a checkout: the item is registered for the one you
are standing in, and under the profile you name with `--profile`, if any.

- `hatch standby install` registers the item and prints the checkout, the
  command it runs and the log it writes. In a downloaded `hatch` the command
  is the launcher, never a build under `versions/`; run from a kept build with
  no launcher above it, it refuses. It starts at the next sign-in;
  `hatch go-to-work --standby` starts it now. Run again, it says it is already
  installed and changes nothing.
- `hatch standby show`, or `hatch standby` alone, prints whether the item is
  installed, the command and the log, and then the loop lock: the pid of the
  loop holding this checkout right now, or that no loop does. A lock left by a
  process that has died counts as no loop.
- `hatch standby remove` forgets the login item. A loop that is already
  running is not stopped by this - only the login item goes away. With nothing
  installed it says so.

`show`, a repeated `install` and a `remove` with nothing installed exit 0. A
refusal by the platform's own tool, no checkout, or a hatch that cannot be
started from a login item (the bare `dotnet` host) exits 1 with one sentence on
standard error.

### board

```
hatch board
```

Prints the columns and how many cards each holds, then how full each WIP slice
is, where a limit is set, then what each project at its decisions limit owes.
Takes nothing and writes nothing.

Each column is one line, `<Name>: <count>`, with ` (terminal)` or ` (deferred)`
after the name on a column that is one. Past the count it marks the cards that
are not ordinary, and only the marks that have any: `(n emergency)`,
`(n expedited)`, `(n low)`, `(n economy)` and `(n paused)` for priority, then `(n in expedited projects)`,
`(n in low projects)` and `(n in paused projects)` for cards whose project carries that level, then
`(n express)` and `(n pre-approved)` for a card that carries its approval in
advance. A stock board has none of these, so its lines are a name and a number.
The project counts come from the project list; a Hatch that cannot give it
prints the line without them.

A live column (neither terminal nor deferred) counts its cards without the
parked ones, and its other marks count the same cards. A card is parked when it
is paused by its own level, by an ancestor's, or by its project's; one paused
twice counts once. One line follows the columns, in board order, naming only the
columns that have any: `Parking Lot: 6 parked - Draft 2, Breakdown 1, Backlog 2, To Do 1`.
With nothing parked there is no such line. A done column and a deferred column
keep their paused cards, so `(n paused)` and `(n in paused projects)` stay on them.

A WIP slice with a limit is one line, `WIP: <load> of <limit> <types> across <columns>`.
Where the limit is a multiple of runners, or some of the load is claimed and
only on the way in, a parenthetical follows the types, multiple first -
`WIP: 24 of 30 stories, bugs, and work tickets (3 × 10 runners, 2 claimed on the way in) across ...`
- and a plain number prints exactly as before. ` - full` or ` - over the limit` comes
after the columns where that is so. Once any work is
exempt, the line ends in ` · <n> exempt`, and one indented line follows for each
exempt issue, with its key and why it is exempt. The list can be shorter than the
count, where a project is out of the key's sight. A slice with no limit prints
nothing, exempt or not.

A project at or over its decisions limit gets one more line after the WIP lines,
`DECISIONS: <KEY> owes <owed> of <limit> - answer <issue keys>; approve <issue keys>`:
the issues with a question waiting, then the issues whose pull request waits on an
approver. A project under its limit prints nothing, and so does a board where no
project has one.

Under a key whose scope reaches no project, it prints one sentence on the error
stream and exits `0`, and reads nothing else: `hatch: no project is in this
key's scope - an admin sets it on Manage → Users`
([People, roles and keys](people-roles-and-keys#scope)). The same goes for
`next`, `queue`, `go-to-work` and `do-my-work`.

### next

```
hatch next [<column>]
```

Prints the top workable card of a column, `todo` by default. The column is
found by its letters and digits alone, so `todo` reaches `To Do`. Cards whose
ready date has not arrived are folded past, the way the board folds them.
A card of a paused project is folded past too, as a paused card is, and a card
of an expedited project ends with `  (project expedited)`, and one of a low
project ends with `  (project low)`.

### queue

```
hatch queue [--mine] [<ancestor key>]
```

Every issue a dispatch pass would look at, in the order it looks, each with the
reason it would be folded past or the transition it is clear for. It is the
dry run for the loop and the answer to "why did it not pick up the ticket I
meant". It spawns nothing and writes nothing, and a board with nothing to look
at says so in a sentence. Runner tags are judged on the calling key's own tags
from the Runners page, the same ones its loop carries, so a tagged project is
not reported as "advertises none" to a key that has them.
It reads as this checkout's runner, so a row can say a ticket is left for another
runner, or for a [preferred runner](the-runner) that is free.

- `<ancestor key>` narrows it to one epic's tree.
- `--mine` shows what a `--mine` pass would take and folds past everything
  else, naming whose it is. *Mine* means the caller's own: tickets assigned to
  the person the calling key belongs to, or to the key itself. Whose tickets a
  key's `--mine` reaches is set by an admin on the Runners page, never by the
  key ([People, roles and keys](people-roles-and-keys)).

An ambition that would be sent to answer a question shows it as
`answers the question on HA-12: <first line of the question>`, naming the issue
the question is on, in place of the usual arrow
([what a session may answer](questions-and-decisions#what-a-session-may-answer)).

An ambition that would be sent to work out a change shows it as `works out what
a change does to 3 epics`, with the count of epics it will weigh, in place of the
usual arrow. A change goes ahead of a question
([changing an ambition](ambitions#changing-an-ambition)).

A marked ticket that is still to be designed shows as `designs it first, then
stays in "<column>"`, naming the column it stands in, in place of the usual
arrow: the session designs it and does not move it. Once it is designed it shows
its ordinary move with `(designed)` after it
([designing a ticket](issues#design)).

A row's marker says where the pass puts it:

- `!!` is emergency and `! ` is expedited. Every emergency row is considered
  before every expedited row, before anything else, whatever column each sits
  in.
- `- ` is low, considered after every normal row, and `~ ` is economy,
  considered last of all.
- `||` is paused. A person set it aside, and nothing picks it up until they
  set it back.
- `!p` is a row in an expedited project, taken before other projects' rows
  at the same level, and `|p` is a row in a paused project, which nothing picks
  up whatever its own level. `|p` is shown ahead of `!!`, since the pass sets a
  paused project aside before it looks at a row's level.
- `-p` is a row in a low project, considered after every normal project's row.
  It stands where `!p` does, after `|p`, `!!` and `||` and ahead of the
  ticket's own level. The marker column shows when any row has a level, or a
  project, off normal.
- A runner bound to projects folds past an issue in any other project, in a
  sentence such as `AER-12 is in project AER - this runner is bound to FIL and
  HA`. Hops are folded too: a runner does not carry a ticket on in a project it
  does not drive.
- A child whose parent is in another project and in progress, but was started by
  someone with no say in the child's project (or by nobody), is folded in a sentence
  such as `OPS-1 is in progress, but the person who started it has no say in AER, so a
  person moves it`. Inside one project nothing is held this way.
- A note such as `(express, no session)`, `(parent pulled, no session)`,
  `(epic, no session)`, `(under <epic>, no session)` or `(pre-approved, no
  session)` marks a hop: the loop carries the ticket on itself, with no session,
  rather than spawning one.

Before those rows, `queue` opens with one line per distinct thing no live
runner currently offers or has, read from the same `waitingOnARunner` list
the attention panel draws, so the terminal and the panel cannot disagree. It
leads rather than trails so that a project no runner can build for is read
first, and it is printed over an empty queue too. Narrowed to `--mine` or an
ancestor key, the lines count only the issues the rows below show, and over
an empty queue say nothing; unnarrowed, they match the panel. For example: `3 issues
wait for a runner that offers fable`, `1 issue waits for a runner that has
pwsh 7 or newer and playwright-browsers`, or, for a ticket that requires its
local model, `1 issue waits: requires <id> locally - no live runner lists it`, or,
for a project that allows only signed commits, `1 issue waits for a runner that
signs its commits`. `queue` and `next` first ask git in each checkout they run
in whether it can sign, and send the answer with the read
([signing commits](the-runner#signing-commits)). A server too old to send the
list prints nothing extra.
With neither `--mine` nor an ancestor key, one line per project whose feed is on
follows the waiting lines and leads the rows, and is printed over an empty queue
too: the feed's own sentence, such as `HA: 4 ideas waiting against a floor of 6, 3 of
them under Proposals. HA-3600 is brainstorming.` An idea is an epic or a
brainstorm's pitch still waiting; the second clause appears where a pitch waits. A project with its feed off prints none, and a server
too old to answer, or a read that fails, prints nothing extra.
The same run then prints one line per project with pitches unread, its own
or from outside, after the feed lines and before the rows, and over an empty queue
too: the screening job's own sentence, such as `AER: 12 pitches from outside
unread. AER-40 is reading 25.` A project with nothing unread prints none, and a server too old to answer, or a read that fails,
prints nothing extra.
Run inside a checkout of a bound repository, with neither `--mine` nor an
ancestor key, `queue` then lists each open pull request there that no issue
records and that the project's driver would pass over rather than file as an
issue in review, one line each, and why: `pull request #50 (<url>) is not
filed - it is a draft`. The reasons are too young (under ten minutes), a draft,
a fork, a branch named for an issue of any project on the board, a base other
than the bound one, and an author who is not a member, owner or collaborator
([the merge train](review-pull-requests-and-the-merge-train#the-merge-train)
has the filing itself). Run inside a checkout of a repository whose project
does not file (`filesContributions` off), `queue` instead prints one line
saying so and reads no pull request from the forge. They print after the
empty-board sentence too. It is best effort and files nothing: a board or a
forge that will not say prints nothing extra, and it reads the author's
relationship to the repository only for a pull request that passes every
other check.

`queue` asks the board which live runners could take each clear row right
now - `next` and `work` do not - so a row's own line can end with a second
clause in parentheses: `only host:/a can take this` when just one runner
can, or `no live runner can take this: host:/a: busy; host:/b: omitted` when
none can, naming every live runner ruled out and the fold's own reason for
each. Silent when two or more runners can take it, or when the board did not
judge.

### changelog

```
hatch changelog [--days <n>] [--before <date>] [--project <KEY>] [--json]
hatch changelog --file [<path>] [--repo <remote>]
```

What shipped, as markdown (a screening ships nothing, so it is never listed): a heading per day, a bullet per feature carrying how
much shipped beneath it, and an *Also* list of that day's fixes. A window with
nothing in it prints one sentence saying so. Without `--file` it writes
nothing. This is the agent-facing feed, unchanged; the web view is the
Changelog report under Reports.

- `--days <n>` is the newest *n* days that shipped something, not the last *n*
  calendar days. Seven by default.
- `--before <date>` moves the window back to end before that date.
- `--project <KEY>` narrows it to one project, and refuses a key nobody has.
- `--json` prints the endpoint's own answer and nothing else.
- `--file [<path>]` writes the repository's changelog file instead of the feed:
  the bytes the server serves, unchanged, to `.hatch/changelog.yml` under the
  checkout's root, or to `<path>` where one is given, creating any missing
  directory. It asks about the checkout's own `origin`. It prints one line,
  `written .hatch/changelog.yml` or `unchanged .hatch/changelog.yml`, and exits
  0 either way. Where nobody elects a changelog for that remote, it exits
  non-zero and prints the server's own sentence. Outside a checkout, without
  `--repo`, it refuses in a sentence and writes nothing. It does not mix with
  `--days`, `--before`, `--project` or `--json`.
- `--repo <remote>` goes with `--file` and names the remote to ask about in
  place of the checkout's origin, so it needs no checkout. The file then goes
  under the working directory unless `<path>` says otherwise.

### readme

```
hatch readme [--file]
```

The short readme Hatch ships for an agent that has never heard of it: what
Hatch is, how to reach it, how to file an issue, how to work a ticket yourself
and how a ticket should read.
It is sixty lines at most and names no host, project or person, so the same
bytes go into every repository. The text is embedded in the binary. It needs
no key and no checkout, like `version`.

- With no flag it prints the text.
- `--file` writes it to `.hatch/README.md` at the root of the checkout it is run
  in, creating `.hatch`. It prints `written .hatch/README.md` or `unchanged
  .hatch/README.md` and exits 0 either way. Outside a checkout it refuses in a
  sentence and writes nothing.

The first line of the text is a comment saying Hatch wrote it, with a whole
number, its version. That number goes up by one whenever the text changes, and
it decides whether a copy is replaced:

- No file: it is written.
- A file Hatch wrote, with a lower version: it is replaced.
- A file Hatch wrote, with the same or a higher version: it is left. A newer
  `hatch` wrote the higher one.
- A file whose first line is not Hatch's: it is left. The command says in one
  sentence on standard error that it is not a file Hatch wrote, and to move or
  remove it, prints nothing on standard output, and exits 1.

### activity

```
hatch activity [--actor <name>] [--days <n>] [--before <instant>] [--project <KEY>] [--include-keys] [--json]
```

One actor's rundown, as markdown, for pasting into a check-in somewhere else:
a heading with the window, a headline of what they did in words (the total and
the top three kinds, the rest as *and N others*), an estimate of the hours it
came to, then a heading per issue they touched with a bullet per kind of thing
done and when they first and last did it, in the local clock. A window with
nothing in it prints one sentence saying so. It writes nothing. The web view is
the Activity report under Reports; this draws neither its rate of work nor its
sessions.

- `--actor <name>` is whose activity to read, as the trail spells it. Without
  it, the owner of the key this runs as; a key with no owner (or no key at all)
  is refused, and asked for one.
- `--days <n>` is the window's length, ending at `--before`. Fourteen by default.
- `--before <instant>` moves the window back to end at that instant, such as
  `2026-09-12T17:00:00Z`; one that is not an instant is refused. Now by default.
- `--project <KEY>` narrows it to one project, and refuses a key nobody has.
- `--include-keys` also counts what a hand typed under the keys the actor owns,
  when the actor is a person. It is a heuristic: an event under the key counts
  unless a work-log session of that issue spans it or the key holds an unreleased
  claim on it, in which case it is taken as the loop's.
- `--json` prints the endpoint's own answer and nothing else.

### runners

```
hatch runners [--json]
hatch runners refuse [<model>...]
hatch runners refuse --lift <model>...
```

One line per runner that has spoken to this Hatch lately, most recently
heard from first: its name, what it is doing, the ticket it holds (or
*none*), and how long ago it last heartbeat. A caller with nothing to see
prints one sentence saying so. It writes nothing.

A runner's line also says which build it is on, `  build 6d2f2f0 #8264 behind the board`, read from its live loops as the one furthest behind. It says `current` or `ahead of the board` where that is so, only the revision where the board cannot compare, and nothing for a runner that has reported no build. `--json` carries `revision`, `sequence`, `builtAt`, `boardDrift` and `sourceDrift` on the runner's own entry too, not only on its sessions.

The `heard` column is the loop's own last word - its heartbeat or its sessions' last beat - and never the key's last use, so a key that still calls the board after its loop stopped beating reads `loop not beating` (below), and one that has not called either reads `gone`. A runner that never beat and never had a session, and whose key has not called within the bound, reads `gone` and `never heard from`. `--json` carries both: `lastSeenAt` (null for such a runner) is the loop's, and `lastUsedAt` is the key's.

A runner a conversation holds reads `taken over` in the state column, and its last cell says who and how long, `by Ada, 12m ago`, or `by Ada, 12m ago, giving it back` once it has been given back and its loops are putting their trees right. A runner whose loop is not beating reads `loop not beating` instead. `--json` carries the same as `takenOver` on the runner's entry. It is read from `GET /api/runners`; giving it back is `DELETE /api/runners/{name}/takeover`, which the CLI does not call.

The list also holds a runner whose key still calls the board though its loop is not beating: the key is not revoked and has called within the runner's own gone bound. That row reads `loop not beating` in the state column, and its heard column says when the loop last beat and when the key last called, `loop last beat 3h ago, key last called 2m ago`, or `loop never beat, key last called 2m ago` where it never beat. A key that has not called within the bound is left out, and a revoked key is never listed this way. The plain list asks `GET /api/runners?live=true&quiet=true&ended=false`, since it prints live sessions alone, and `--json` asks `GET /api/runners?live=true&quiet=true`, the endpoint's whole answer with ended sessions included. Both name the same runners. A board built before `quiet` ignores it and lists the live runners alone, and one built before `ended` sends every session, which the plain list leaves out itself.

A runner whose own agent is not starting, or is signed out, reads `agent not
starting` or `needs signing in` in place of its ordinary state - ranked under
`gone` and over `out of usage`, the same order the Runners page draws it in -
and closes its line with `  agent said: <what it told the loop>` where it has
one. A session beneath it reads the same word on its own line.

A session the board itself stood down, after it released three tickets in a row,
each after work that spent no tokens and ended in error, reads `paused by the board` in the same place, on the
runner's line and on the session's, and ranks the same. Its line closes with
`  board said: <the board's line>`, not `agent said:`, since the agent said
nothing. A pause whose time has passed is not printed, and the row reads as it
would without it. An older `hatch` does not know the kind and prints `agent not
starting` for it; that is accepted, and updating `hatch` fixes it.

- `--json` prints the endpoint's own answer and nothing else.

A runner's row is followed by one indented line per session of its own that is
still live: `  where  agent  OS  state`, two spaces between columns, aligned over
that runner's own live sessions alone. The OS is what the session itself
reported (for example `Darwin 23.6.0`), not something the CLI looks up. A
session missing its `where`, agent or OS prints `-` in its place. A runner with
no live session - a gone runner included - prints no line beneath it.

`--json` carries more than this plain-text line shows: the full set the
endpoint answers under each session - `os`, `arch`, `agentVersion`,
`container`, `username`, `processStartedAt`, `image`, and `ip` (the server's
own reading of the connection, never sent by the CLI) - where the table above
prints only `os`.

A runner's row is also followed, after its session lines, by one `failing` line
for each failure the board lists for it now, in the order the board sent them
(newest began first): `  failing  <what>  <where>  <how long ago>`, aligned the
same way. `<what>` is `cannot reach its forge`, `cannot sign its commits`,
`agent is signed out`, `agent will not start`, `paused by the board` or
`cannot install <id>` (the dependency, such as `dotnet`); a kind this `hatch`
does not know prints as it came. `<where>` is the checkout, or `-`
where none was named. Where the tool said why, one more line follows:
`  gh said: <why>`, `git said:`, `agent said:`, `board said:` or, for an install,
`<id> said:` by kind, or a bare `  said:` for an unknown kind. A runner with no failure prints no line, and an
older board, which sends none, leaves the output as it was. `--json` carries
`failures` on every row.

A runner that has reported its own process adds `  on HOST`, `N runs` and
`$X.XX` (the machine, the increments run and the dollars spent), then the
tokens, before any projects, each only where it has said so. The tokens read
`2.4M tokens (180k last hour)`: the total, and the last hour in brackets only
where the runner reported one. A runner that reported only an hour prints no
tokens at all.

A runner from an image `hatch image build` built adds `  image <ref>` right
after `on HOST` - the reference baked into the image at build time
([the runner](the-runner#image)). One from the generic image, or outside one,
prints nothing extra.

A runner that reports an accelerator adds `  accelerator cuda 24GB x2` after
`has` and before any projects: the backend, the memory total across its devices
in binary gigabytes (1024^3 bytes, one decimal, `.0` dropped, so `36GB` or
`1.5GB`), and `xN` only where it has more than one device. A backend that
reports no memory prints the backend alone (`  accelerator rocm`). A runner
that never reported one, or reported `none`, prints nothing extra
([the runner](the-runner#what-a-runner-advertises)).

A runner that reports whether it signs its commits adds `  signs its commits`,
`  does not sign its commits` or `  signing fails: <what git said>` after the
accelerator and before any projects. A runner serving several checkouts reads as
its worst: fails, then does not sign, then signs. One that never said, or said a
word this `hatch` does not know, prints nothing extra
([the runner](the-runner#signing-commits)).

A runner that reports whether it is signed in to its forge adds
`  signed in to its forge` or `  forge sign-in fails: <what gh said>` after the
signing words and before any projects. A runner waiting out GitHub's rate limit
adds `  forge limited until 21:15 UTC` (the time is the board's, in UTC; with none
it prints `  forge limited`). A runner serving several checkouts reads as its worst:
fails, then limited, then signed in. One that never said, or said a word this
`hatch` does not know, prints nothing extra
([the runner](the-runner#forge-sign-in)).

A runner that reports dependencies closes that part of its line with
`  has dotnet 10.0.100, node 22.11.0, pwsh`, comma-separated, before any
projects; one with none prints nothing extra.

A runner bound to some projects (`go-to-work --project FIL --project AER`)
closes its line with `  projects FIL AER`,
the keys space-separated. A runner bound to none ends its line as it always did.
The Runners page shows the same list comma-separated, `projects HA, AER`,
read-only, drawn from the runner's own flags.

A runner elected to drive projects (the same list `--json` carries as `drives`)
adds `  drives HA AER` after its projects, the keys space-separated; one that
drives nothing prints nothing extra. An older board sends no `drives`, and the
row reads as it did.

A runner that advertises models closes its line with them after any projects,
`  models haiku sonnet opus fable`, the ids space-separated; one that advertises
none prints nothing extra ([the runner](the-runner#models)).

A runner that refuses some models closes its line after the models it
advertises with `  refuses haiku, fable`, comma-separated; one that refuses
none prints nothing extra.

A runner with a column rule closes its line after that with `  only Breakdown,
In Review` or `  skips In Progress, Testing`, the columns named in board order.
`all` adds nothing, the same as a rule naming none of the board's current
columns. See [the runner](the-runner#refused-columns).

A runner an admin has marked preferred closes its line with `  preferred`, last,
after the column rule. One that is not marked adds nothing. `--json` carries
`preferred` on every row, `true` or `false`. See
[the runner](the-runner#preferred).

`hatch runners refuse` reads, sets and lifts the calling key's own refused
models - the runner is always the calling key's own name, never a flag, and a
call with no key is refused: `hatch: a refusal is a key's - run \`hatch
config\` to create one.` With no argument it prints the held models one per
line, or `This runner refuses no model.` where it holds none. With one or more
models it reads the held list, adds each, and sends the whole list with `PUT
/api/runners/{name}/refused-models`; `--lift <model>...` does the same
but takes each off instead. Both print the list as it now stands once
written. Each model is its own argument - a comma inside one is refused the
way `config --models` refuses it - and a model the shared normaliser refuses
is refused before anything is sent, with the normaliser's own sentence.
Lifting a model that is not on the list says so, naming it, and writes
nothing. See [the runner](the-runner#refused-models).

### show

```
hatch show AER-12
hatch show AER-12 --brief
```

The brief, its edges and where it is, followed by every comment on it. An epic,
a reflection or an ambition prints `stories at once: 3` (or `no limit`), and a
work ticket with children prints `children at once: 2` (or `no limit`); a work
ticket with none prints no such line. A ticket
that was filed from another says so on a `filed from:` line, and one with
tickets filed from it lists them on a `filed:` line; both are provenance only,
and absent where they do not apply. A ticket a [climb](readiness) filed names what
it is for on a `filed for:` line: `filed for: <area name>, TRL <n> (<level name>)`. A ticket with todos tied to it in the lists
you are in lists them on a `todos:` line, each key with how it is tied in
brackets (`todos:    LLL-3 (pulled in), LLL-4 (filed, waits)`); a todo's own
read never prints one, and neither does a ticket none of your lists reach. The
description is markdown and goes to the terminal as it was written. A ticket
that is expedited, emergency, low, economy, paused, express or pre-approved
says so, and a level it holds only because an ancestor carries it names that
ancestor. A ticket at a local-model level of `prefer` or `require` prints a
`local model:` line, naming the ancestor when the level is inherited, and a
ticket at `none` prints nothing. A ticket with a [pick](#pick) prints a `planning pick:` or a `coding pick:` line, each with who set it - `coding pick:    sonnet, low effort (set by Ada)` - and nothing for a side nobody picked. Every ticket the board sent a title level for
prints a `title level:` line on its own, `tidy` included, with a few words on what
the level allows: `title level:  locked - a session may not change it`. It is the
ticket's own level, so no ancestor is named, and against a board that sends no
level there is no such line. A `category:` line follows it, with the ticket's
[category](issues#category), `none` included: `category:     feature`. A board
that sends none gets no line. A ticket whose title the board made up itself, and
which nobody has retitled, prints a `stand-in:` line beside it - `stand-in:     the
title is one the board made up - a session may replace it` - and a ticket the board
marks false, or sends no mark for, prints nothing. A ticket the board left whole
prints a `left whole:` line under it, with the reason in words - `left whole:   the
name "NAME" in its history is no person's and no key's today`, `part of its history
was written under "operator", the name Hatch gives a caller it cannot identify`
(where the name is `operator`), `the name "NAME" in its history is both a person's
and a key's`, `a person edited the description after a session rewrote it` or `its
history does not join up` - and against a board that sends no reason it prints no
line. A ticket in an expedited, low or paused project also gets a
`priority:  project <KEY> expedited`, `low` or `paused` line after its own, and a
normal project prints nothing. A ticket whose parent is in a project outside your scope prints `parent:   in a project outside your scope`
instead of a key, and one with a child there adds `children: some are in a project outside your scope`;
one that waits on an issue there adds `depends:  some are in a project outside your scope`;
none names the hidden ticket. A ticket that is fixing a failing trunk prints a `trunk fix:` line for each trunk, with the sha cut to seven characters and the checks that have failed in it - `trunk fix:    main at 3f2a1b9 - failing: api, CI` - and nothing where no trunk names it. A ticket that requires a runner tag says so too, naming the project or
the ancestor issue each tag beyond its own came from. A ticket with omitted runners lists each one with its reason, who omitted it and how long ago, in the shape `hatch omit AER-12` reads, with `(from AER-3)` on one an ancestor carries, and says nothing of them when there are none. None of those can be set from here: the key is a key, and each is a
person's write. A ticket a live runner holds says so on a `runner:` line - who
holds it, since when, and how long ago it was last heard from, with what it
is doing - drawn from the ticket itself, so it shows for any holder and is
absent once the lease has lapsed. A ticket that came from outside prints a
`contribution:` line - where it originated (the instance and key) when it has
one, the author and their association, the head branch, and when and by which
runner it was filed - leaving out each clause the record holds nothing for.
A story or bug of a project that enforces its
one-PR default gets the `one-pr:` line too, as `hatch one-pr` reads it. Reads only. `--brief`, which may come before or after the key,
prints the header alone - everything above the blank line that precedes the
description - and leaves out the description and every comment, with no
request made for the comments at all.

A ticket that holds a Specification beside its description prints the two
texts apart, the description first under `description:` and the Specification
after it under `specification:`, then the comments. Each heading says who wrote
the text. The description's reads `description (written by a person):` where a
person wrote it, and plain `description:` otherwise. The Specification's reads
`specification (written by Hatch):` where a key wrote it, `specification
(edited by a person):` where a person wrote it last, and plain
`specification:` where the read names no writer. A ticket with a Specification
and no description prints one line, `description: (none)`, with no writer named
even where a person once wrote it, then the Specification. A ticket with no Specification prints its description with no heading, as
it always has.

An ambition also prints a `capabilities:` block after its `children:` line, one
line each in the shape `  <position>  #<id>  <state>  <statement>`. Under each
line, indented and on a line of its own, comes `name:` where one was written
and then `how to tell:`. The verdict and served-by lines stay with
`hatch capability list`. An epic
prints a `serves:` line such as `serves:   AER-1 #7 (holds), AER-1 #9
(not_checked)`; a capability no ambition drives is named by its project
instead, as `HA #41 (holds)`. Neither prints when there is nothing to say, and a Hatch that
does not have the routes shows the ticket without them.

A todo is read as a todo, not as board work: `state:` in place of a column
(`open`, `done` or `dropped`), `asked by:` where somebody asked for it,
`source:` for where it came from (kind, then a name in parentheses, a quote and
a link, each left out where the todo holds nothing for it), `due:` as any
ticket's is, `has it:` naming who holds it or `nobody`, and `given:` naming who
handed it over and when, where it was handed over at all. None of a runner, a
pre-approval, a priority, a pull request, a parent, children, depends or a
local model prints, since a todo carries none of them. Then `notes:` and the
todo's description (or `(none)`), then its comments, with a draft among them
marked `(draft)`. `--brief` stops before the notes and the comments, as it does
for board work. A read the server refuses - the comments, say - is one line on
standard error and nothing else withheld: `show` prints what it could read.

### comments

```
hatch comments AER-12
```

The thread alone, with no header, status or description. A session that
already has the brief in its prompt reads the thread with this rather than
reading the ticket again. Reads only.

### todos

```
hatch todos
```

The open todos the calling key has, one line each: the key, the title, the
list in parentheses, who gave it and when where it was given, and the first
line of its notes where it has any. In every list the key was let into, and
nothing else. With no key, against a Hatch whose wall is off, it is the local
person's own todos instead - every list they are a member of.

With nothing to do it prints one line, `hatch: nothing to do`, and exits `0`.
A key let into no list at all is told so instead, in one line naming where a
key is let in - a list's "The list's people" screen, in Peck - and also exits
`0`: that is not an error, only nothing to read. Against a Hatch with no such
route, or with Peck turned off, it prints the server's own sentence and exits
as any refused call does. It needs no checkout, and runs from anywhere. Reads
only.

### start

```
hatch start AER-12
```

Works a ticket yourself: it marks the ticket [local](issues#human-work), so no runner
takes it, then moves it into the board's implementation column, the one the
board marks as where code gets written. A board with no such column gets one
sentence saying so and exit `1`. The column is found by that flag, not by its
name. The terminal, deferred and protected refusals are `move`'s.

The mark is a write the key may make, and it is made only when the ticket's own
value is not already `human` or `local`: a ticket a person set to `human` is
only moved. If a runner holds the ticket, the server refuses the mark with the
holder's sentence; `start` prints it on standard error, moves nothing and exits
`1`.

Inside a loop session, which is a process with `HATCH_SESSION_ISSUE` set (see
[the environment variables](environment-variables)), `start` only moves: the
runner already holds the ticket, so a mark would be refused anyway. A person's
own shell never has that variable. Hand the ticket back to the runners with
`hatch local AER-12 --clear`.

### local

```
hatch local AER-12 [--clear]
```

Marks the ticket local: human work, done at your own machine, that no runner
takes. `--clear`, in any position, lifts the mark so the ticket follows its
parent again. Each prints one line. A key may lift only a mark it could set,
never a person's `human`. A refusal, such as `409` while a runner holds the
ticket or `403`, prints the server's sentence on standard error and exits `1`.

### move

```
hatch move AER-12 <column> [--contribution]
```

Moves the ticket to any column that is neither terminal nor protected. The
column is found by its name on the letters and digits alone, so `todo` reaches
`To Do`. A terminal column refuses, because only the operator decides that
something shipped; a deferred column refuses for the same reason; and a
protected column refuses, because only its approvers move work there, in the
browser. [The board and its columns](the-board-and-its-columns) has which is
which. A move is an event under the key's name.

A [contribution](issues#contribution), an issue with a record that it came from
outside, is refused a column that merges pull requests, in one line, because
merging it merges someone else's branch. `--contribution`, in any position, says
that is meant and moves it. It changes nothing else: a protected column is
refused exactly as above, flag or not, and an issue with no record needs no flag.

Run from a person's shell (no `HATCH_SESSION_ISSUE`), a move into the
implementation column of a ticket whose effective value is not `human` or
`local` still moves, then prints one more line: runners will take it, and
`hatch start AER-12` is how to work it yourself. The line is not printed inside
a loop session, for any other column, or for a human or local ticket.

### comment

```
hatch comment AER-12 "the body"
hatch comment AER-12 - [--draft]
hatch comment AER-12 "the body" --draft
```

Writes a comment on the ticket, under the key's name as its author. The ticket
is where somebody looks in six months, and a comment naming a commit and a
branch is what makes that search short. The body may be `-`, read from
standard input to its end, with or without `--draft`.

`--draft`, in any position, is a todo's own answer: an agent's draft, handed
back to the person who gave the todo. It is refused on anything that is not a
todo the calling key has. On success it prints `commented on AER-12 as <name> -
it went back to its person` in place of the plain line, so a session knows the
todo has left its list.

### pr

```
hatch pr AER-12 [<url>|--clear|--none "reason"]
hatch pr AER-12 --title "AER-12 Area: what changed" --body-file <path|-> [--repo <path>]
```

With one argument it reads: it prints the URL where the ticket is being
reviewed, and nothing else, so `open "$(hatch pr AER-12)"` is the whole of
"show me the review". A ticket that declared it finished with no code prints
that declaration instead. With two it writes.

- `<url>` records where the review is, having opened one. It then writes the
  ticket's chain, from the ticket up to its root, into the pull request's body
  on the forge as an envelope, replacing one already there and leaving the rest
  of the body as it was, so a board that receives the pull request can mirror
  the epic it came from. The read, `--clear` and `--none` do not touch the
  forge. Where it cannot be done (no `gh`, not signed in, no write access)
  that is one line on standard error, `hatch: AER-12 - its pull request's body
  was not updated with the envelope - <why>`, with exit `0` and the URL still
  recorded.
- `--title` and `--body-file` open the pull request, and record it as a url
  does. The title starts with the key and a space, then the subject, and is at
  most 256 characters. The body is read from the file, or from standard input
  for `-`, and has `[AER-12](<origin>/issues/AER-12)` and a blank line put in
  front of it when its first line is not already that line. `--repo` is the
  checkout, where the working directory is not; the pull request is opened from
  the branch checked out there, and the envelope is written through that
  checkout's forge. The branch must be pushed: after one fetch, origin must hold
  it at the commit checked out, or it is refused with `push <branch> first`. It
  is also refused, with exit `1` and nothing sent, for a trunk or a detached
  head, a ticket that already points at a pull request (`hatch pr AER-12
  --clear` first), a project that lands on the trunk, a task on its story's
  shared branch, a title that is not the key and a subject, and a title or body
  over the limit. It does not mix with a url, `--clear` or `--none`, and takes
  both `--title` and `--body-file`.

  Where the forge cannot open it (no `gh`, not signed in, no write access) the
  pull request is written onto the ticket instead, with the branch, the commit,
  the checkout's origin and the forge's first line as the reason, and the
  command prints `AER-12: the pull request is written and waits for a runner
  that can open it (<why>)` and exits `0`: the session carries on either way.
  Where the host's rate limit is used up, no `gh` runs and the reason names when it
  comes back (`GitHub's rate limit for this account is used up until 20:30 UTC`);
  a refusal for the limit holds the host for every `hatch` command and loop on
  this machine.
  A pull request already open on the branch is recorded, not duplicated, and
  leaves none waiting. A `409` from the board, a url recorded meanwhile, is the
  ordinary error exit.
- `--clear` takes it off the one it has.
- `--none "reason"` declares the ticket finished with no code, and prints
  `AER-12: finished with no code - reason`. The reason is required and at
  most 200 characters; `hatch show` prints it as `no code:`.

A declaration is for work that produced nothing to review, such as an
investigation. It is refused, with the server's sentence and exit `1`, once the
ticket has a pull request recorded or a branch on origin. A branch that later
appears on origin sets the declaration aside, and so does moving the ticket
left of review. A ticket that declared no code closes with no person reading
anything when it is pre-approved, or when its project's *A no-code declaration
closes the ticket* setting is on; otherwise it waits in review for a person.

### landed

```
hatch landed AER-12 [<sha>] [--repo <path>]
```

For a project that lands on the trunk, where there is no pull request to
record: records that the ticket's work reached the trunk, in this checkout's
origin remote, at `<sha>` or `HEAD`. It is the one command beside the three
that spawn an agent that reads git, and it needs no checkout to run.

- `<sha>` is the commit, or `HEAD`, which is the default.
- `--repo <path>` reads git where the path says instead of in the working
  directory.

Four things are refused before anything is sent, each as one `hatch: ` line:
the checkout has no `origin` remote, so a project's binding could never match
it; no branch can be named as the trunk there, which `HATCH_BASE_BRANCH`
settles; the sha does not resolve to a commit; or it resolves and is not on the
trunk, in which case land it first. The write is an event under the key's name.

### designed

```
hatch designed AER-12
```

Says the design of a marked ticket is done, and prints `AER-12: designed`. It is
how a design session ends: the design is on the ticket, in its Specification or
as an attachment, and no question about it is open. The ticket stays in its
column, and the next pass reads it as designed and takes its ordinary row. It
needs no checkout and reads no git.

It calls `POST /api/issues/{key}/designed`, which a key may call. A second call
prints the same line and the board writes nothing. A ticket that is not marked
for design is refused: the command prints the board's own sentence, `AER-12 is not
marked for design`, and exits 1. More or fewer than one key is refused before
anything is sent. The write is an event under the key's name.

### verdict

```
hatch verdict AER-12 pass|fail ["findings"]
```

A check session's own verdict, with its findings as the optional third
argument. A person rarely types it. Anything but `pass` or `fail` is refused
before a request is made.

It is recorded against the issue's live claim, one verdict to a claim, so a
second call replaces the first. Nothing moves when it is recorded: the runner
applies it after the session ends. Findings over 100,000 characters are
refused, and so is a verdict on a claim that is not under a check playbook,
with `a verdict needs a check playbook covering <key> where it stands, and none
does`. A key may call it, and so may a person.

### depends

```
hatch depends AER-12 [<key>|--remove <key>]
```

With one key it reads: what the ticket waits on, and what waits on it, both
printed even when empty. With two it writes an edge, and the answer is the
ticket's edges again.

- `<key>` says the ticket waits on that one. `hatch depends AER-12 AER-11`
  means AER-12 waits on AER-11.
- `--remove <key>` says it waits on it no longer.

An edge gates one move: the one into the column where the code gets written. It
clears when the issue it names reaches a terminal column. Filing stories in
order is not the same as saying they are ordered; this is how to say it.

Saying an edge that already stands is not an error and writes nothing. Four
edges are refused, each by name: an issue on itself, on one of its ancestors,
on one of its descendants (both of those "could never be satisfied", since a
parent is not done until its work is), and one that would close a cycle, which
the refusal puts as the other issue "is already waiting on this issue".

### split

```
hatch split AER-12 (--waits-for "question" | --question <id>) [--title "..."]
                   [--also <key>]... [--stays <key>]... [--plan]
hatch split AER-12 (--waits-for "question" | --question <id>)
                   --keep 1,2,3 --keep-file keep.md
                   --park 4,5 --park-file park.md --park-title "..."
                   --alone "..." [--keep-title "..."] [--left-on-branch "..."]
                   [--needs-kept <key>]...
hatch split AER-12 --not-alone "why"
```

Splits an epic at its blocker, as the board's **Split** dialog does: the stuck
tickets move under a new paused epic that waits on a question, and the rest
stays and can finish. [Splitting an epic](issues#splitting-an-epic) has what
that does. The command prints the new epic, what moved, any story cut in two,
what stayed with the count of what is done, when the original can close, who
elsewhere waits, and how many tickets the reader cannot see.

- `--waits-for "question"` asks a new question, which the new epic waits on.
- `--question <id>` waits on a question already open. Give one of these two,
  not both.
- `--title "..."` names the new epic. Without it the board's suggested title is
  used.
- `--also <key>` is another blocked ticket under the epic. It repeats.
- `--stays <key>` keeps a ticket where it is. It repeats.
- `--plan` prints the same and writes nothing. It needs no question. On a ticket
  with no tickets under it, it prints the cut instead (below).

Every ticket that waits on the epic waits for both halves; the dialog's ticks
that leave one out have no flag here.

A key may split only where it holds a live claim on the epic or a ticket under
it, or one of them is marked local by `hatch start`. A key never parks an epic
whole: where nothing would stay, the plan says to ask the question with
`hatch ask` instead. Nothing is written where the board refuses the plan, or
where nothing would move - the command then lists the stuck tickets and why, so
`--also` can name one. The board's refusals are printed as it words them.

In a loop, the increment that split reads `split, 2 set aside in AER-40`. It is
work: the claim is released `worked`, and the ticket is neither stalled nor let
go, whether or not it moved.

#### Declining a marked ticket

```
hatch split AER-12 --not-alone "why"
```

A person can [mark a ticket to be split](issues#splitting-an-epic), and the
board sends it to a session on the row that splits. Where that session finds
the ticket is one change, or what would stay is not worth landing alone, it
says so with `--not-alone "why"` instead of splitting.

- `--not-alone "why"` writes the reason on the ticket as a comment, takes the
  mark off and leaves the question open. It needs a reason and takes no other
  flag. The key needs no token: the board knows its claim by the key's name.
- Where the key holds no live claim on the ticket, or another key does, or the
  ticket is not marked, nothing is written and the board's own sentence is
  printed.

In a loop, a session that declines reads `declined to split it` and one that
splits a marked ticket reads `split it, 2 set aside in AER-40`. Either is work:
the claim is released `worked`. A session sent to split that does neither is a
stall. The runner asks for marked tickets by sending `splits=true` on the
next-work read, the named-issue read and the queue read, so `hatch queue` shows
them too.

#### Cutting one ticket in two

A ticket with nothing under it is [cut in two](issues#cutting-one-ticket-in-two):
it keeps some acceptance criteria and a new parked half takes the rest.

```
hatch split AER-40 --plan
hatch split AER-40 --waits-for "Which provider's terms do we accept?" \
    --keep 1,2,3 --keep-file keep.md \
    --park 4,5   --park-file park.md --park-title "Quotes, live terms" \
    --alone "the page works with sample quotes"
```

`--plan` prints the ticket's criteria with their numbers, where the new half
would go and what would move with it. It writes nothing.

- `--keep` and `--park` take the numbers of the criteria for each side, such as
  `1-3,5`. Give both. Every criterion goes on a side, and one may go on both.
- `--keep-file` and `--park-file` hold that side's whole Specification, with its
  criteria under `## Acceptance criteria`. One of the two may be `-` for
  standard input.
- `--park-title "..."` names the parked half.
- `--keep-title "..."` changes this ticket's title. Without it the title stays.
- `--alone "..."` is one sentence on why what stays is worth landing on its own.
- `--left-on-branch "..."` says which code already on the branch belongs to the
  parked half.
- `--needs-kept <key>` names a ticket that needs only the half that stays. It
  repeats. Any other ticket that waited on this one waits on both halves.
- `--waits-for`, `--question`, `--also`, `--stays` and `--title` work as above.
  `--title` names a new parked epic or parent, and the board refuses it where
  the half stands alone.

The command reads the plan first and sends its stamp. Where the ticket changed in
between, nothing is written and it says to read the plan again; it never sends
the same texts twice. Any refusal prints the board's sentence and ends with a
code that is not 0. Against a Hatch that cannot cut, nothing is sent.

After a cut it prints the comment left on the ticket, then the ticket's new
Specification in full. The claim, the branch and the tree are untouched, so the
session carries on with the half that stayed. In a loop the increment reads
`split, 2 criteria set aside in AER-52`.

### capability

```
hatch capability list <ambition>
hatch capability list --project <key> [--loose]
hatch capability add <ambition> "<statement>" --how "<how to tell>" [--name "<short name>"] [--at <position>]
hatch capability add --project <key> "<statement>" --how "<how to tell>" [--name "<short name>"] [--area <id> --level <n>]
hatch capability edit <ambition> <id> [--statement "..."] [--how "..."] [--name "..."]
hatch capability edit <id> [--statement "..."] [--how "..."] [--name "..."]
hatch capability place <id> --area <id> --level <n>
hatch capability place <id> --out
hatch capability move <ambition> <id> <position>
hatch capability remove <ambition> <id>
hatch capability remove <id>
hatch capability judge <ambition> <id> holds|does_not_hold|cannot_tell --looked-at "..." [--sha <sha>]
hatch capability judge <id> holds|does_not_hold|cannot_tell --looked-at "..." [--sha <sha>]
```

What has to be true of an ambition, and whether it is. A capability is named
by its own id, which `list` prints after the `#`, and never by its position:
a position moves whenever a neighbour comes or goes. A word that is not a
number, a position under 1, or a missing required flag is refused before
anything is sent.

- `list` prints each capability on one line, `<position>  #<id>  <state>
  <statement>`, and under it, indented, `name:` where one was written,
  `area:` and the level where it is placed in one (`area: Alerts › Email alerts,
  level 5`; a capability in none prints no such line), `how to tell:`, the newest verdict
  (`verdict: holds at <sha> by <who>, <date> - <what was looked at>`, or
  `verdict: none yet`) and `served by:` with the epics that serve it, or `no
  epic`. An ambition with none says `<key> has no capabilities`. A state is the
  newest verdict's word, or `not_checked`.
- `add` takes the statement and, in `--how`, the line saying how anyone would
  tell; both are required. `--name` gives it a short name, 60 characters at
  most, which the server refuses beyond and the refusal prints as it came.
  `--at <position>` puts it at a position, 1 to one past the last, and left
  out it goes at the end. It prints the new line.
- `edit` changes `--statement`, `--how`, `--name` or any of them, and sends
  only what it is given. At least one is required. It prints the line. A name
  is cleared on the ambition's page or with `hatch api PATCH`, since the CLI
  refuses a blank value.
- `move` puts a capability at a position and the others close up around it. The
  server has no move of its own, so this reads the list, takes the id out,
  puts it back and sends the whole order. An id the ambition does not have, or
  a position past the count, is refused before that is sent.
- `remove` takes a capability off the ambition.
- `place` puts a capability, by its own id, in an area at a level (`--area` is the area's id, `--level` 1 to 9, both or neither), or moves it, or with `--out` takes it out of its area. `--out` is refused with the other two. `add` takes the same `--area` and `--level`. A key's placement is a draft: it never lifts the area's level until a verdict says it holds. A key is refused at or below the area's goal, and the server's sentence is printed as it came (*TRL 4 is within Billing's goal of TRL 6, so writing there is a person's call, not an agent's*), exit code 1. A move is checked at both ends. Where the area has no goal, any level is allowed.
- `judge` records whether it holds, as of a commit: one of `holds`,
  `does_not_hold` or `cannot_tell`. `--looked-at` says what was read or run and
  is required. `--sha` names the commit and is sent as typed, and needs no git.
  Without it, `judge` reads the head of the checkout it stands in and sends
  the full sha, and outside a checkout it says so and sends nothing.

- `--project <key>` on `list` and `add` names a project instead of an
  ambition, the key in any case. It is refused with an ambition, and an
  unknown key says `there is no project <key>` before any capability call.
  `list --project` prints every capability of the project, the ones under an
  ambition first, and under such a line `ambition: <key>` comes before
  `name:`. `--loose` shows only the capabilities with no ambition, and is
  refused without `--project` or said twice. With none it says `<key> has no
  capabilities`, or `<key> has no capabilities outside an ambition`.
  `add --project` writes a loose capability: it has no ambition, so no
  position and no key gate, and the line it prints is `#<id>  <state>
  <statement>`, with no position. `--at` with `--project` is refused, since
  the server answers 400 to a position on a loose capability.
- By id: a bare number where `edit`, `remove` or `judge` take an ambition is a
  capability's own id, and the call goes to the capability, not to an
  ambition. They print as the ambition forms do, without the `<key>: ` lead:
  `removed capability 41`, `capability 41 judged holds at <sha>`. `move`
  still takes an ambition.

A key is refused by `add`, `edit`, `move` and `remove` once the ambition has
reached the column where code is written, and the refusal is printed as it
came, with exit code 1. `judge` is never refused that way. `hatch verdict` is
a different thing: a check session's pass or fail on the ticket it is looking
at.

### serves

```
hatch serves <epic>
hatch serves <epic> <id> [<id>...]
hatch serves <epic> --none
```

The capabilities an epic serves. With one key it reads. With ids it replaces
the whole set, so name every capability the epic should serve; `--none` clears
it, and ids with `--none` are refused. The ids are the ones `hatch capability
list` prints after the `#`. It prints `<epic> serves nothing`, or `<epic> serves
2 capabilities:` and then `  <ambition> #<id>  <state>  <statement>` for each.
An epic may serve a capability of the ambition above it and any capability of
its own project that no ambition drives; a loose one is printed with its project
key where the ambition would be (`  HA #41  holds  ...`). A capability of
another project is refused with a sentence saying so. A key is never refused
this.

### area

```
hatch area list [--project HA]
hatch area add "<name>" [--project HA] [--under <id>] [--summary "..."]
hatch area edit <id> [--name "..."] [--summary "..."]
```

A project's areas. `list` prints `<key> areas`, then each area as
`<name>  #<id>`, with `  (no capabilities)` after it where it holds none of its
own. Under an area, indented two spaces, goes each capability placed in it,
by level and then id: `level <n>  #<id>  <state>  <short name>`. An area under
another is indented two spaces beneath the one above it. A project with no
area says `<key> has no areas`.

`--project` names the project by key. Without it the command uses the only
project the key can see, and where there are several it refuses and says to pass
`--project`.

`add` makes an area, last among its siblings and with no goal, and prints
`<key>: added area <full name>  #<id>`. `--under` takes the id `list` prints, of a
top-level area; the server refuses a position, so the command has no flag for one.
`edit` renames an area, sets its summary, or both, and prints
`edited area <full name>  #<id>`; `--summary ""` clears the summary, and an edit
with neither flag is refused. `edit` never sends a parent, so it cannot move an area.

A key may add an area and rename one. It is refused, with a sentence from the server,
adding under an area that has a goal and renaming one that has a goal. Removing, moving,
ordering, notes and goals are a person's, in the browser, and `remove`, `move`,
`order` and `rename` are not verbs of this command.

### readiness

```
hatch readiness [--project HA] [--since <date>]
```

Each area's [TRL](readiness), and what stops the next level, read only. It
prints every project the key can see, or the one `--project` names by key, in
any case. `--since` takes a date or a time (`2026-12-01`, `2026-12-01T09:00:00Z`,
read as UTC where it names no offset) and beside an area whose level moved after
it adds the level it stood at then, as `from 4`; a time that does not parse is
refused before anything is read. Areas come in the order the board keeps them:

```
HA Alerts  TRL 4  Works in the lab
  next TRL 5  Works in a relevant setting: #12 does_not_hold Page the on-call; #14 not_checked Quiet hours
  cost $12.4: TRL 3 $4.1, TRL 4 $8.1, no level $0.2, 1 unpriced
  HA Email alerts  TRL 9  Proven in operation
    at TRL 9
Operations
  HA Stations  TRL 2  Concept
    nothing is written above TRL 2
HA cost $310.55, 1 unpriced, each issue once
HA a level usually costs: TRL 3 $4.1 over 5 areas, TRL 4 $9.8 over 1 area, in the last 90 days
```

An area is a line of `<key> <name>  TRL <n>  <level name>`. The line under it
names the next level and each capability that stops it, as
`#<id> <state> <short name>`. Where nothing stops it, the line says the area is
`at TRL 9` or that `nothing is written above TRL <n>`. An area under another is
indented two spaces beneath the one above it. A heading prints its name alone. An area with a
note prints it last, as `<who>, <day>: <note>` (`ada, 13 Dec 2026: Invite-only for now.`), the
day read in UTC so a read prints the same on every machine; a heading's note, if it kept one,
is not printed.
A project with a [ladder](readiness#a-projects-ladder) shows its own level names, and says `Level`
where the lines above say `TRL`, as in `PYC Pages  Level 3  Shipped`.
A project with no area says `<key> has no areas`, and a key that can see none
says `this key can see no project`.

An area with [drafts](readiness#writing-capabilities-into-an-area), capabilities a key placed above the goal or where
there is none, that do not hold, lists them on a line of their own under the next level, by level and then id,
as `drafts: TRL 8 #31 Page the on-call; TRL 9 #32 Quiet hours`. An area with none prints no such line.

A project with a ladder whose pitches wait ends with one line of [proposals](readiness#proposals): how many wait, how many at each level,
and the first five titles, as `PYC proposals  9: 4 at Level 2 Sketched, 5 at Level 1 Idea  - Quiet hours; Weekly digest; Export; Dark mode; Search`.
Where more wait than the 200 the read lists, the line adds how many were not listed and the level counts are of those listed. A project with none has no such line.

After that, a project with a ladder says how much of its [agent allowance](pitches#what-an-agent-may-start) the last 24 hours used,
as `PYC allowance  2 of 5 a day used in the last 24 hours`, ending `; holds nothing until an owner sets it again` where whoever set
it no longer owns the project. The line is left out where the allowance is 0 and nothing was started in the day. Then one line
for each pitch a key started in the last seven days, newest first: the title, the key and the key's reason, as
`PYC started  Quiet hours  - ci: asked for twice`, or `PYC started  Quiet hours  - ci` where it gave none.

With `--since`, an area that moved after that instant ends its line with the level it
stood at then, as `HA Alerts  TRL 5  Works in a relevant setting  from 4`. An area
that did not move, or went up and came back, and a heading, add nothing.

An area with a goal, which a person sets in the browser, prints it under the next level.
The goal line is `goal TRL <n>  <level name>`, then `by <day>` where the goal has a day,
then `met` where the area has reached it, or `past its date` where it has not and the day is
before today in UTC. Under it, one line for each capability between the area and the goal that
does not hold, as `TRL <level>  #<id> <state> <stage>  <short name>`. Where nothing is written
at the goal's level or above, a last line says so. The lines sit two spaces deeper than the
area's own:

```
HA Alerts  TRL 4  Works in the lab
  next TRL 5  Works in a relevant setting: #12 does_not_hold Page the on-call
  goal TRL 7  Shown in operation  by 2027-06-30  past its date
    TRL 5  #12 does_not_hold building  Page the on-call
    nothing is written at TRL 7 or above, so the goal cannot be met
```

In a project with a ladder, one line after the goal says what the area's [climb](readiness#climbs)
is doing, as one of:

```
  climb  Level 3  AER-9
  climb  Level 3  work already on the board: AER-4, AER-7
  climb  Level 3  not filed yet
  climb  waiting, second in line
  climb  waiting  Level 3 needs shaping first: write a capability there.
  climb  at rest  still open: AER-3, AER-5
```

The last is for an area whose goal was lowered or cleared while issues of its climb were open, and
it prints with a goal or without. The place is in words to tenth and in figures after. An area at
rest with nothing left open prints no such line.

An area asked for its [next levels](readiness#shaping-the-next-levels) says where that stands, after
its goal and before its note, and a heading says it under its name. A waiting ask gives its place in
the project's filing order, and one under way gives its ticket. Both end with who asked and the day in
UTC. The place is in words to tenth and in figures after (`11th`). Where an ask waits, or the project's
daily limit is not five, its block starts with a line for the limit and the count, and where the day's
limit is filed, with when the next may be filed:

```
HA shaping  limit 5 a day  3 waiting  next may be filed after 2026-12-25 12:00 UTC
HA Alerts  TRL 4  Works in the lab
  nothing is written above TRL 4
  shaping  waiting, third  asked by ada 13 Dec 2026
  HA Email alerts  TRL 9  Proven in operation
    at TRL 9
    shaping  under way  HA-41  asked by a person 12 Dec 2026
```

An area with anything counted prints one cost line, after its shaping and before its note, and a
heading prints it under its name. It is [what an area has cost](readiness#what-an-area-has-cost):
the total, then each level's part as `TRL <n> $<spent>` (`Level` in a project with a ladder), then the
part with no level, then `<k> unpriced` where sessions have no price. Money prints as the other commands
print it, with no trailing zero (`$12.4`, `$310.55`). An area nothing has cost prints no such line.

After a project's areas, `<key> cost $<spent>` is the project's total with each issue counted once, so
an issue two areas share is not doubled. It adds `<k> unpriced` where sessions have no price and is left
out where the project has no cost. The next line, `<key> a level usually costs`, is
[what a level usually costs](readiness#what-a-level-usually-costs): each level's median and how many
areas it was taken over, as `TRL 3 $4.1 over 5 areas`. The window is the last 90 days, whatever
`--since` says. It is left out where no level has a median. Both come before the proposals line, which
still ends the block.

### ladder

```
hatch ladder [--project PYC]
hatch ladder propose [--project PYC] --reason "..." [--issue PYC-2590] <file | ->
hatch ladder proposals [--project PYC] [--state pending|approved|rejected|all]
```

A project's [ladder](readiness#a-projects-ladder), and a session's proposal to change it.
`--project` names the project by key, in any case. Where the key sees one project it is
the default; where it sees several, `--project` is needed.

The bare form prints the ladder as the YAML the server answers. One line giving the
project, the version and who last changed it, the day read in UTC, goes to standard error, so `hatch ladder > ladder.yaml` holds the YAML alone:

```
PYC ladder, version 3, last changed by ada on 13 Dec 2026   (standard error)
stages:
  concept: Idea
```

A project with none, never written or cleared, says `PYC has no ladder, and reads the house scale` on standard error and prints no YAML.

`propose` reads a YAML ladder from the file, or from standard input with `-`, as UTF-8 on every
machine, so a curly quote or a dash arrives as written. It reads the ladder's current version and
files the YAML with `--reason` and, where there is one, the ticket named by `--issue`. It prints the
proposal's id and says an owner decides it in the project dialog. Filing changes nothing live. A
refusal prints each fault on its own line and exits non-zero. If the ladder changed while the
proposal was being made, it says so, and to read the ladder again before proposing again.

`proposals` lists the project's proposals, oldest first, one to a line: the id, the state,
`out of date` where the ladder has moved on from the version it was based on, the author, the
day, the ticket (`-` where there is none) and the reason. `--state` is `pending` unless it says
`approved`, `rejected` or `all`; any other word is refused before anything is read.

```
#12  pending  out of date  ada  2026-12-23  PYC-2590  Name the stages
```

There is no command that writes a ladder or decides a proposal. An owner does both in the
project dialog, in the browser.

### numbers

```
hatch numbers [--project PYC]
hatch numbers history <area> [--name <name>] [--from <day>] [--to <day>] [--project PYC]
hatch numbers post <area> <name> <value> [--day <day>] [--project PYC]
hatch numbers post --file <path | -> [--project PYC]
hatch numbers remove <name> [--project PYC]
```

The [numbers on an area](readiness#numbers-on-an-area): read them, post them one at a time or from a
file, and remove a name. An area is named as `hatch area list` prints it, in any case. `--project`
names the project by key; where the key sees one project it is the default, and where it sees several,
`--project` is needed. A person or a key may post. `hatch readiness` prints no numbers.

The bare form prints one line for each area and name, areas in the board's order and names by name:
the latest value, its day, and the values 7 and 28 days before that day where there are any. An area
with no numbers prints nothing, and a project with none says so in one line.

```
Pricing  visits  412 on 2026-12-22  7 days before: 380  28 days before: 301
PYC has no numbers
```

`history` prints every value of one area, oldest first, one to a line, with who posted it. `--name`,
`--from` and `--to` narrow it; the days are `YYYY-MM-DD` and both ends are included.

```
2026-12-22  visits  412  by nightly
Pricing has no numbers
Pricing has no numbers that match
```

`post` stores one value. The day is today on this machine's clock unless `--day` says otherwise.
The value is sent as typed, so a negative one is `-3.5` and the API says what is wrong with a value
that is not a number. A value posted again for the same area, name and day replaces the first.

```
posted visits 412 on Pricing for 2026-12-22
```

`post --file` stores a CSV file, or standard input with `-`, in one call that writes all of it or
none. The header names `name`, `day`, `value` and one of `area` or `areaId`, in any case and any
order. Fields may be quoted, a blank line is skipped, and every field is trimmed.

```
area,name,day,value
Pricing,visits,2026-12-22,412
Pricing,visits,2026-12-21,"380"
```

```
posted 12 numbers on PYC: 10 added, 2 replaced
```

A file of more than 1,000 rows is refused before anything is sent, and says to split it. So is a file
with no rows, a wrong header, a row with the wrong number of fields, an `areaId` that is not a whole
number and a quote that is never closed, each naming its line. Where the API refuses entries, each is
printed with its line and its position in the file, and the command says nothing was written:

```
hatch: line 3 (position 2): a day is written YYYY-MM-DD
hatch: nothing was written
```

`remove` takes a name off every area of the project and says how many values went. It cannot be undone.
A name that is blank, `.` or `..` is refused before anything is sent.

```
removed 3 values of visits from PYC
```

A refusal is printed in the API's words and the command exits `1`.

### waiting

```
hatch waiting [--mine] [--project PYC] [--json]
```

Everything that waits on a person, one line for each item, in the order `GET /api/waiting` sends them:
the most work freed for the least time of a person's first. It reads and changes nothing.

A line holds these, two spaces apart: the rank, the ticket, the kind of waiting, how many tickets it
holds and frees, the minutes it takes a person, how long it has waited, and what to do.

```
1  PYC-2590  question-options  Holds 7 tickets, frees 5  1m  3d  Answer the question on PYC-2590.
2  PYC-2601 +2 more  review  Holds 1 ticket, frees 1  10m  5h  Review the pull request for PYC-2601 and approve it, or send it back.
3  backup  Holds 0 tickets, frees 0  5m  12m  Check the backup.
```

A group of human work tickets done in one sitting is one line named by all its keys, joined by `+`:
`3  PYC-2610+PYC-2611  human-work  Holds 2 tickets, frees 2  40m  1d  Letters asking for written leave: PYC-2610, PYC-2611.`
A `human-work` line appears only once the ticket is ready - not paused, its own
start date not ahead, nothing open it waits on - and joins the list once it is.

`+2 more` is two further reasons the same ticket waits. An item that is about no ticket shows its kind
where the ticket would be. `Holds` and `frees` are the route's own numbers and are not worked out again.
The time waited is in the largest whole unit, `d`, `h` or `m`, by this machine's clock. An empty list
prints:

```
nothing waits on anyone
```

`--mine` keeps what you can clear, and for a key, what its owner can. `--project` names one project by
key; without it every project is listed. `--json` prints the route's own answer and nothing else.

### attachment

```
hatch attachment add <file> (--issue <KEY> | --project <KEY>)
hatch attachment get <id> [--out <path>]
```

Sends a file to the board and fetches one from it, so a session needs no other
tool for either.

`add` uploads the file and prints one line to paste into a comment or a
description: `![name](/api/images/<id>)` for a PNG, JPEG, GIF or WebP, and
`[name](/api/attachments/<id>)` for anything else. The board decides the type
from the bytes, not from the name. `--issue` takes an issue key, uploads the
file onto that issue and links it at the end of the issue's description, so one
command leaves the file on the ticket. `--project` takes a project key and files
the upload under that project without linking it. `--issue` with `--project` is
refused before anything is sent. A key with neither is refused before anything
is sent, with a sentence naming `--issue`; a person with no key, against a Hatch
with its wall off, may give neither. An issue that does not exist, or that the
key cannot reach, prints `hatch: no such issue <KEY>`; any other refusal prints
the board's own sentence. A project the key cannot reach and a path that is not a
file are refused, with exit code 1. So is a file over 25 MB, before anything is
sent, with the line `hatch: That file is larger than 25 MB.`

`get` saves the file under the name it was stored with, in the system temporary
directory, in a folder of its own id so two files called `image.png` never
overwrite each other. It never writes into the checkout. It prints the path, the
content type and the size, one to a line. `--out <path>` saves to that path
instead; a directory that already exists there means inside it, under the stored
name. A stored name is only ever used as a file name: a path in it is cut down to
its last part. An id that is not an attachment id, or that names nothing, is
refused with exit code 1.

### render

```
hatch render <file.html | url> [--out <png>] [--width <px>] [--height <px>] [--full-page]
```

Renders a page to a PNG with the Chromium in the Playwright browsers cache, so a
design session can look at the mockup it wrote. It needs no key and no board, and
runs from any folder. It prints the path of the picture on one line and nothing
else on standard output.

The source is a file on this machine, or an address beginning `http://`,
`https://` or `file:`, which is used as given. A path that is not a file is refused
with `hatch: <path> is not a file`. `--out <png>` saves the picture there; a
directory that already exists means inside it, named for the page file (`page`
for an address). Without `--out` the picture goes under the system temporary
directory, in a folder of its own, never in the checkout. `--width` and
`--height` are whole numbers of pixels from 1 to 16384, and the picture is 1280 by
800 without them. `--full-page` makes the picture as tall as the page, up to
16384 pixels, and drives the browser over its DevTools socket to do it.

It looks for the browser where `playwright-browsers` is detected, the headless
shell first and the full Chromium after, the highest build first. Where none is
found it says `no Chromium found in the Playwright browsers cache` and names
`hatch install playwright-browsers`, exits with code 1 and writes nothing. A
render that takes the browser more than 60 seconds is stopped. A file the browser
leaves that is not a PNG is deleted and refused. Every refusal exits with code 1.

### change
```
hatch change list <ambition>
hatch change outcome <ambition> <epic> carries_on|not_touched|serves_nothing "<why>" --change <id>
```

An ambition's latest change to its capabilities - what was added, changed or
removed since the one before - and the outcome each epic beneath it records
against one.

- `list` prints the newest change: its id, when it was saved, and whether it
  has been worked out; what each entry added, changed or removed, with a
  `how to tell:` line where that changed too; and the outcomes recorded so
  far, one per epic, or `no outcomes yet`. An ambition with no change says
  `<key> has not been changed`.
- `outcome` records one epic's outcome - one of `carries_on`, `not_touched`
  or `serves_nothing` - and why, in prose. `--change <id>` names the change,
  the id `list` prints after "change", and is required: a default of the
  newest change could record against one that has since moved on. A word
  that is not one of the three, a blank why, a missing `--change`, or an id
  that is not a positive number is refused before anything is sent.

### one-pr

```
hatch one-pr AER-5 [on|off|inherit]
```

Whether a story's or a bug's tasks share its branch and one pull request. With
only the key it reads. With a second argument it writes:

- `on` shares them, whatever the project's default is.
- `off` does not, whatever the project's default is.
- `inherit` follows the project's default.

A story or a bug only, and it is locked once any task under it has started:
set it when it is filed, before its tasks are worked. Under a project that
enforces its one-PR default, `on` and `off` are refused with a `409`; `inherit`
is still accepted. The read under such a project says `(the project's default,
enforced)`, or `(set on this story before the project enforced it; locked)` for
a story or bug that carries an override from before.

### dangerous

```
hatch dangerous AER-5 ["reason" | --clear]
```

Whether running an issue's work could destabilise the machine that runs it:
security testing, performance or load testing, or crashing or hanging
processes on purpose. With only the key it reads. With a second argument it
writes:

- a reason flags the issue, for the operator of a runner to read.
- `--clear` clears the issue's own flag.

The reason is at most 200 characters, measured after trimming. A blank reason
is refused and calls nothing, so clearing is always said as `--clear`. Open to
a key. A task inherits the flag of the story or epic above it, and `hatch show`
prints the reason with `(from AER-5)` after it when it is not the issue's own;
it prints nothing for an issue that is not flagged.

### stopgap

```
hatch stopgap AER-5 ["what it is" [--cause AER-6] | --cause AER-6 | --clear]
```

Whether an issue's plan only buys time, and the issue that fixes the cause.
With only the key it reads. With more it writes:

- a text marks the plan as a stopgap, with no cause yet.
- `--cause AER-6` links the issue that fixes the cause. Beside a text it sets
  both; on its own it keeps the text the issue already carries, and is refused
  where the issue is not marked.
- `--clear` removes the mark and the cause. It stands alone.

The text is at most 500 characters, measured after trimming. A blank text is
refused and calls nothing, so clearing is always said as `--clear`. The cause
must exist, must not be the issue itself, and must stand at the stopgap's own
priority; the board refuses it with a `400` naming both priorities otherwise.
Open to a key. A stopgap with no cause is not carried on by express: `hatch
queue` says "a stopgap with no cause issue - a person approves the plan", and a
person's own move of the ticket is untouched. `hatch show` prints a `stopgap:`
line, with `(cause AER-6)` or `(no cause issue)` after the text, and nothing
for an issue that is not marked.

### human-note

```
hatch human-note AER-5 [--do "..."] [--minutes N] [--with "..."] | --clear
```

What a person will do on a human work ticket: the note beside it, read, set and cleared. With only the key it
reads. With more it writes:

- `--do` is what to do, one or two sentences, at most 300 characters.
- `--minutes` is about how long it takes, a whole number from 1 to 480.
- `--with` is at most 60 characters. Tickets of one project with the same words, in any case, are one item on the
  waiting list, done in one sitting.
- `--clear` removes the whole note. It stands alone.

The route replaces the whole note, so the command lays the parts you name over the note the ticket holds and sends
the whole: a part you leave out is kept, and a part given as `""` is emptied. Out of limits is refused by the board
with a `400`, and nothing is written. Open to a key: the note is information and not permission, and a key that
writes it still cannot set or lift a person's `human`. It prints the note after a write as after a read.

### pick

```
hatch pick AER-5 [--planning <model>[:<effort>]] [--coding <model>[:<effort>]]
```

The model and effort picked for an issue's planning moves and for its coding
moves. With only the key it reads, and prints `none` for a side nobody picked:

```
planning pick:  sonnet, low effort (set by Ada)
coding pick:    none
```

- `--planning sonnet` sets the model and leaves the effort alone.
- `--coding sonnet:low` sets both.
- `--coding :low` sets the effort alone.

A model is `haiku`, `sonnet` or `opus`; an effort is `low`, `medium`, `high`,
`xhigh` or `max`. The board judges the values. An empty value, or nothing after
the colon, is refused and calls nothing.

A project's [keys may set picks](people-roles-and-keys#owners-and-approvers) is on
by default, and an owner can turn it off. While it is on, a key may only set a
pick where there is none or lower one. There is no clear, since a key cannot; a
person clears a pick at the browser.

### omit

```
hatch omit AER-12 [<runner> "reason" | --lift <runner>]
```

The runners kept off an issue's work. With only the key it reads: each
runner omitted, its reason, who omitted it and how long ago, or
`omitted runners: none`. With more it writes:

- `<runner> "reason"` omits that runner from the issue.
- `--lift <runner>` lifts the issue's own omission of that runner.

The reason is required, and is at most 200 characters, measured after
trimming; a missing or blank one is refused and calls nothing. A task inherits
the omissions of the story or epic above it, and the read names each one with
`(from AER-3)` after it. An inherited omission is lifted on the ticket that
carries it: asked of the task, `--lift` prints the refusal naming that ticket.
Open to a key.

### recuse

```
hatch recuse AER-12 "reason"
```

What a session calls on its way out: `omit` for this runner's own name, which
is its key's. It makes the same write `omit`
does, and says what it recorded: `recused <runner> from AER-12: <reason>`.

The reason is required, and is at most 200 characters, measured after
trimming; a missing, blank or overlong one is refused and calls nothing, and
so is a call with no key (`recuse needs a key - a runner's name is its key's`).
The dispatcher does not hand the issue to
this runner again while the issue stays in its column, and neither does it hand
it any task below the issue. **A recusal ends when the issue changes column**,
by any route and in either direction: the runner is offered the ticket again
in the next column, review included. An omission made by another key or by a
person stays until somebody lifts it, and a task's inherited recusal ends when
the story it came from moves, not when the task does. Lift one sooner with
`hatch omit AER-12 --lift <runner>`. Open to a key.

### dream

```
hatch dream "<words>" [--source <ref>] [--project AER]
```

Puts a half-thought on the Dream Board, the one a ticket is not yet the right
shape for. The words are markdown, quoted as one argument, and are posted
exactly as written after trimming. `--source` is free text saying where the
dream came from: a session id, a URL. `--project` is a lean, not a home: the
project key the dream points toward. A key nobody has is refused before any
call is made, naming the key it could not find.

The author is the key's name, set by the server and not by the command. It
says what it posted: `posted dream <id> as <author>`. The dream appears on the
Dreams screen at once, with its source beside it. A missing or blank set of
words, a second bare argument and a flag `dream` does not take are refused and
call nothing; the server's own refusal, a length cap for one, reaches the
terminal as it is. Open to a key.

### known-failure

```
hatch known-failure [--project AER] [--all]
hatch known-failure add "<name>" --summary "..." --evidence "..." [--where "..."] [--project AER]
hatch known-failure retire <id> ["note"] [--project AER]
```

A project's known failures: checks that already fail on the trunk and are not
the fault of any change. With no subcommand it lists the active ones, and
`--all` adds the retired ones, marked `[retired]`. Each is one block: `#<id>`,
the name and, in brackets, where it applies; the summary; who confirmed it and
on what UTC date; the evidence. A project with none prints `no known failures
on <KEY>`.

`add` records one and prints `recorded known failure #<id>`. The name is one
quoted line. `--summary` (what it looks like and why no change caused it) and
`--evidence` (how it was confirmed) are required; `--where` names the platform
or environment, where it is not everywhere. Adding a name that is already
active re-confirms that record. `retire` takes the id, which must be a whole
number, and an optional quoted note, and prints `retired known failure #<id>`.

`--project` names the project by key. Without it the command uses the only
project the key can see, and where there are several it refuses and says to pass
`--project`. A ticket key is not taken: the prompt shows the project key.
Every field is trimmed first, and a name over 200 characters, a summary over
1000, a where over 100, evidence over 500 or a note over 300 is refused before
any call, saying the limit and the length. A flag the command does not take, a
multi-line name and a second bare argument are refused too. Open to a key.

### trunk

```
hatch trunk [--project AER] [--json]
```

The project's trunk builds, and who is fixing a failing one. One line per
build of a trunk in the project's repositories, ordered by repository then
trunk: `<trunk> on <repository>  <first seven of the sha>  <verdict>`. A failing
build - `failed`, or `pending` with a check already failed - adds the check
names (every one failed since the outage began, else the ones failing now),
`since <UTC time>` where the board kept it, and `fixed by <KEY>` or `nobody is
fixing it`. A `pending` build with nothing failed reads `still running`. With
no trunk failing the last line is `no trunk is failing` and the exit is zero; a
project with no builds prints only that line.

`--project` names the project by key. Without it the command uses the only
project the key can see, and where there are several it refuses and says to pass
`--project`. Builds are kept by the project's repositories, not by the project
key on the build, because a repository two projects share is bound to only one.
`--json` prints the same builds as the board serves them from `GET
/trunk-builds`, as a JSON array, and nothing else. A flag the command does not
take is refused. It sets nothing, and is open to a key: naming the issue that
fixes a trunk is a person's or the board's.

A session that finds the trunk failing under its own work runs it before fixing a
failure its change did not cause. Where it names an issue, that failure is the
issue's to fix; see [*The trunk is failing*](what-a-session-is-told#the-trunk-is-failing).

### ask

```
hatch ask AER-12 "the question" [--option "Label: what it means"]...
                                [--recommend "Label: what it means"]
                                --reason <why> [--undo easy|hard] [--chore]
                                [--fallback "Label: what it means"]
                                [--picture <image id or link>]
```

Asks for a decision that is not yours to make. A question is a comment on the
ticket with options attached, so it is written under the key's name exactly as
`comment` is, and the two share one endpoint. One question a call, so each can
be answered on its own; then stop, because an open question blocks the ticket
from being dispatched at all, and the open tickets beneath it with it (a question
on an ambition holds only what beneath it is flagged dangerous).

- `--option "Label: what it means"` is a choice, and the flag is repeatable.
  Each one becomes something the operator presses, in the web UI and in
  `answer`. The label before the colon is short enough to press, and becomes
  the answer's own text.
- `--recommend "Label: what it means"` is the one you would take, in the same
  form. There may be one of these.
- `--reason <why>` says why the decision is a person's, and every ask needs one.
  It is one of five: `user-sees` (a user sees it or agrees to it), `money` (it
  costs money), `privacy-law` (it touches privacy or the law), `hard-to-undo` (it
  is hard to undo once merged) or `person-only` (only a person can do it, such as
  a device check, a secret, or shelving a ticket). The word is trimmed and
  lower-cased. With none, or any other word, the command is refused with the five
  and this sentence: if none fits, the decision is yours, so take the option you
  would recommend and say which and why in your comment. Nothing is sent. The
  command does not judge whether the reason is true.
- `--undo easy|hard` says how hard the recommendation is to undo. `easy` is one
  a person could reverse in one change, with nothing outside the repository
  touched; `hard` is anything else. Any other word is refused.
- `--chore` says taking the recommendation needs a person to do something: run a
  command by hand, make a secret, name the phones, sign in somewhere. It needs a
  `--recommend`.
- `--fallback "Label: what it means"` is the one option that goes on without a
  person, in the same form. It needs `--chore`, there may be one of these, and
  it is not the recommended option. The server refuses the same rules with a
  `400`, so a direct call to the comment route is held to them too.
- `--picture <image id or link>` ties an image to the option it follows: say it
  straight after the `--option`, `--recommend` or `--fallback` it belongs to.
  The value is the id of an image attachment, or an `/api/images/<id>` link,
  relative or with the board's address. An option takes one picture, and no two
  options share one. A `--picture` with no option before it, a second one for
  the same option, or none after it is refused with the usage, and nothing is
  sent. The server checks the picture itself: see [the comment
  route](api-reference#the-thread).

`--reason` is the exception: it is always needed. Of the other three, each is optional. A question asked without them is accepted and
reads as nothing said, which the board treats as never settling on its own.
Each refusal is one sentence with the usage, and nothing is sent.

Name the choices wherever you can: a menu is answered in a press, and a
paragraph has to be read twice and replied to. With no options the question is
open-ended and is answered in prose. [Questions and
decisions](questions-and-decisions) has what happens to the ticket from there.

It prints `asked question #<n> on <key> as <author>`, then says the ticket will
not be dispatched again until it is answered, with the `hatch answer` line to
do it and the ticket's URL, then the question's level. `ask` takes no level of
its own, so it reads `level: hold`, with a sentence saying nothing is dispatched
on the ticket until a person answers. When the question also holds open tickets
beneath the one asked on, one more line follows the level:

```
it also holds 2 open tickets beneath AER-12: AER-13, AER-14
```

It says "1 open ticket" for one, and past ten it names the first ten and ends
"and N more". Open means in neither a done nor a deferred column. It names only
tickets the asker may see, and a hidden ticket adds nothing to the count. Where
nothing open is beneath, or an older board sends no list, the line is left out.

### questions

```
hatch questions [AER-12]
```

Everything waiting on an answer, or just that ticket's. Each question shows its
level beside who asked it: `asked by <name>, <time> - level hold`. Where the asker
gave them, it also shows `easy to undo` or `hard to undo` under the question, and
`needs a person` or `goes on without a person` beside the option, after
`(recommended)`. An option with a picture has `picture: <board address>/api/images/<id>`
on its own line under it, so a terminal reader sees which picture goes with
which choice. Reads only.

### answer

```
hatch answer [AER-12]
hatch answer AER-12 <id> "<text>"
```

Walks every open question, or one ticket's, one at a time on this terminal. A
number takes that option, Enter alone leaves the question open, a trailing `\`
keeps typing, and `^D` stops. It is one at a time on purpose: six printed at
once get answered in aggregate, which is how a wrong assumption gets in. Each
answer is written under the key's name. Each question is shown as `questions`
shows it, with the same undo line, the same marks beside its options and the same
`picture:` line under an option that has one.

It ends with `answered <n> of <total>` and, if any were answered, a `hatch work`
line for the tickets that are now clear, since answering is only half of it.
With nothing open it prints `hatch: nothing is waiting on an answer` instead.

With an issue key, a question id and the text, it records that one answer and
needs no terminal, which is how a session sent to answer a question does it. The
first line of the text is the decision, and the lines after it say where it was
found. It prints one line, `answered question #<id> on AER-12: <first line>`.
A missing or non-numeric id, an id of zero, empty text, or more than three
arguments is refused with the usage, and nothing is sent.

A look-back question - one asked at `merge` on an issue that has since closed -
is walked here like any other, and the option you pick is recorded the same
way. It never files the rework a disagreement would need: overturning is only
on [the Ballot](questions-and-decisions#looking-back). A look back on an issue a
person moved to Done is not walked at all.

### takeover

```
hatch takeover offer
hatch takeover give-back
```

What the agent in a [conversation](the-runner#conversations) says about its
runner's machine. Both need `HATCH_CONVERSATION`, which a runner sets on every
turn it runs and a shell does not have, so anywhere else they are refused and
send nothing.

- `offer` tells the person, in the conversation, that what they asked needs
  code changed, and offers them the machine. It changes nothing: taking over is
  the person's own press, never the agent's, and there is no `start` verb. Only
  a turn that reads is told to say it, and only one with a turn open may.
- `give-back` hands the machine back to the runner's loop, which puts every
  checkout on the trunk, stashes what was left uncommitted and goes on. The
  agent runs it only when the person says so. The loop does the same when the
  conversation ends, is cancelled or is gone, and when the loop itself is
  stopped.

Both print one line, `offered to take over` or `given back`. A refusal from the
board, such as a takeover that is not open, is printed as it was said and exits
1.

While a conversation holds the machine, `start` behaves differently: it only
moves the ticket, marks nothing local, refuses a ticket another runner's live
claim holds, and tells the loop the key, which takes the claim that keeps every
other runner off it until the machine is given back.

### api

```
hatch api <METHOD> <path> [<json body> | -]
```

The escape hatch: any route under `/api/`, for what no other command
reaches. It takes the method, the path and an optional JSON body, and prints the
answer as it arrives.

```
hatch api GET /api/issues?statusId=2
hatch api PATCH /api/issues/AER-12 '{"dueAt":"2026-10-01"}'
```

- The method is upper-cased, and a path missing its leading `/` has one added.
  A path Git Bash on Windows has rewritten to a drive path
  (`C:/…/Git/api/board`) is read back as `/api/board`, query string kept.
- The body is sent exactly as typed, so quote it for your shell.
- A body of `-` is read from standard input instead:
  `echo '{"dueAt":"2026-10-01"}' | hatch api PATCH /api/issues/AER-12 -`. A pipe
  keeps its double quotes in Windows PowerShell 5.1, which strips them from an
  argument, so one line works in Git Bash, PowerShell and a POSIX shell. With
  nothing piped it says so and sends nothing.
- A 2xx prints the body untouched, so it pipes to `jq`. A non-2xx exits 1 and
  prints the refusal, since here the refusal is the answer someone asked for.
  A 403 prints the API's own reason - a role-gate code, or a plain sentence -
  except `key_not_accepted`, where it means the key is
  working and the route is not one a key may take.

What a call writes is whatever the route does, and the actor is the key's name
as always. [`api-reference`](api-reference) has the routes.

## The three that spawn an agent

`work`, `go-to-work` and `do-my-work` are the only commands that start an agent
session, and so the only ones that need a checkout, or a workspace to clone
into. Outside one they refuse and exit 1:

```
hatch: this is not a git repository, and a ticket is about a codebase.
hatch:   run it inside a checkout, name one with --repo, set HATCH_REPOS, or give a --workspace to clone into.
```

### work

```
hatch work [<issue key>] [--mine] [--under <epic key>] [-i] [--quiet]
           [--project <key>]...
           [--model <model>] [--effort <effort>] [--agent <id>] [--dry-run]
           [--no-keys] [--abort-merge] [--repo <path>]... [--workspace <dir>]
```

One increment: claims a ticket, spawns one headless agent session with the
prompt, model and effort its column and type call for, and exits when that
session ends. With no key it takes the next actionable issue; a key names one
outright. [One increment: `hatch work`](one-increment-and-the-loop#one-increment-hatch-work)
has what it prints and every exit code.

- `--mine` picks only the caller's own tickets, as `do-my-work` would. It is
  refused together with a key, since one names the ticket and the other narrows
  which ticket is picked:
  ```
  hatch: work takes a key or --mine, not both - one names the ticket, the other narrows which ticket is picked
  ```
- `--under <epic key>` looks only inside that epic's subtree. Not with a key
  either: one says which ticket, the other says where to look for one.
- `--project <key>` looks only in that project (`AER`, say). It is repeatable,
  and the whole list is for this run. It narrows the scan, so it does nothing
  with a key, and it never touches the runner's row: a one-off `work` does not
  change what the board says this runner is bound to. A value that is not the
  shape of a project key is refused with the usage block.
- `-i` runs a session you sit in, rather than a headless one.
- `--quiet` says nothing until the increment is finished.
- `--model <model>` beats the playbook's model, for this run only.
- `--effort <effort>` does the same for the effort.
- `--agent <id>` beats `HATCH_AGENT`, for this run only.
- `--dry-run` prints the prompt and exits: it claims nothing, spawns nothing,
  and clones nothing even where a workspace is configured.
- `--no-keys` reads no keys from this terminal. Ctrl-C and `--stop-file` still
  work.
- `--abort-merge` clears any merge in progress in a served checkout before the
  reset refuses for it - the loop's own interrupted one or somebody else's -
  discarding whatever was uncommitted in it, and carries on. Without it, at an
  interactive terminal, a merge in the way prints an orange banner naming it
  and waits 30 seconds for `a` to abort it and carry on the same way; with keys
  off (a pipe, `--no-keys`, `TERM=dumb`, or redirected output) it refuses the
  run at once, as it always has.
- `--repo <path>` also serves that checkout. It is repeatable, and the whole
  list is for this run; `HATCH_REPOS` is not consulted when it is given.
- `--workspace <dir>` clones into `<dir>` every repository the board binds that
  this runner has no checkout of. `HATCH_WORKSPACE` is not consulted when it is
  given, and `--workspace off` never clones. A workspace is refused where it
  contains or sits inside a checkout that is not one of its clones; a checkout
  at `<dir>/<host>/<owner>/<repo>` is one, so a session standing in a clone
  under the workspace is not refused.

### go-to-work

```
hatch go-to-work [--mine] [--under <epic key>] [--project <key>]... [--once] [--standby] [--quiet]
                 [--interval <seconds>] [--merge-interval <seconds>]
                 [--agent <id>] [--max-runs <n>] [--max-spend <dollars>]
                 [--max-tokens <count>] [--until <HH:MM>] [--stop-file <path>] [--no-keys]
                 [--max-tokens-per-hour <count>]
                 [--restart-after <minutes> | --no-restart] [--abort-merge]
                 [--no-conversations]
                 [--repo <path>]... [--workspace <dir>] [--runners <n>]
```

`work` in a circle: the next actionable issue, one increment, ask again, until
nothing on the board is an agent's to move, and then wait and ask again. It
takes no ticket key. [The loop: `hatch go-to-work`](one-increment-and-the-loop#the-loop-hatch-go-to-work)
has the pass in order, the bounds and the restarts.

While heavy rows wait on the session window, the idle line reads
`saving usage: ...` in place of the nothing-to-move line, and the reminder
repeats that sentence in place of `still nothing an agent may move`.

With `HATCH_LOG` set, the run keeps a plain-text copy of what it says in a file
under that folder, and its first line names it (`hatch: logging to <path>`). A
restart appends to the same file and the next night starts a new one.

- `--mine` takes only the caller's own tickets. Plain `go-to-work` skips every
  person's tickets, including yours.

A key whose owner's scope reaches no project prints the one sentence
`hatch: no project is in this key's scope - an admin sets it on Manage → Users`
and exits `0`, before it takes the agent, a checkout or a ticket. The scope is
read once, as the loop starts; one changed while it runs is seen on the next
start. `--project` is not checked against the scope here: a project outside it
is simply never on the board this key reads.
- `--under <epic key>` stays inside one epic's subtree.
- `--project <key>` takes only that project's tickets. It is repeatable, and
  the whole list is for this run: sent on every beat, and the loop never
  takes it back. With none given the loop works every project, as it always has.
- `--once` makes one pass, and out.
- `--standby` starts the runner paused: it says so once, reports in, and takes
  nothing until the board's Go to Work sets it running. A restarted incarnation
  ignores it, and it is refused with `--once`.
- `--quiet` prints no per-increment stream, only what each one ended as.
- `--interval <seconds>` is how long to wait when there was nothing to do.
  The default is 60. It also paces the merge train's read of a pending build
  on a ticket in review, which happens during a session.
- `--merge-interval <seconds>` is the merge train's own clock, separate from
  `--interval`: approved pull requests merge on it without waiting for an idle
  pass. The default is 5, and at least 30 while the board has told the loop it
  drives no project, so a loop with no train to drive looks about three times a
  minute rather than twelve; a project named for it ends that wait at once. Its read of the review column is answered from one
  shared answer where several loops ask the same thing within
  `Hatch:ReviewShareSeconds` (5 by default) and nothing it reads has changed, so
  the clock is the same and a move or a passing build is still seen at the next tick.
- `--agent <id>` beats `HATCH_AGENT`. It is resolved once before the loop starts
  and carried the whole night, unlike `--model` and `--effort`, which `work`
  reads fresh each run.
- `--no-keys` reads no keys from this terminal. Ctrl-C and `--stop-file` still
  work.
- `--repo <path>` also serves that checkout, and is repeatable.
- `--workspace <dir>` is where to clone the repositories this runner has no
  checkout of.
- `--runners <n>` starts `n` runners on this machine, from 1 to 16; the default
  is 1. The first is this one as it runs today, and the others clone into
  `<workspace>.n`. Output is prefixed `[n]` and no footer or keys are drawn.
  Ctrl-C, `--stop-file` and a restart apply to all of them, and each finishes
  its increment first. It needs a workspace, so `--workspace off` is refused. A
  pinned `--profile` is handed to every member.
- `--max-runs <n>` stops after that many increments. With `--runners` it bounds
  the set's combined total, and every runner stops once they have made that many
  between them.
- `--max-spend <dollars>` stops once the run has cost that much. With
  `--runners` it is the set's combined spend, and a restart of the set carries it
  forward.
- `--max-tokens <count>` stops once the increments have reported that many
  tokens - `500k`, `2M`, `1.5M`. It counts reported tokens only: an increment
  that reported none is not in the total. With `--runners` it is the set's
  combined total, and a restart carries it forward. A value that is not a token
  count is refused at startup, before any lock is taken.
- `--max-tokens-per-hour <count>` waits, rather than stops, while the tokens
  reported by increments that ended in the last sixty minutes are at or over
  that count - `500k`, `2M`. The
  loop takes no ticket, spawns nothing and keeps heartbeating, and says so once
  (`hatch: this runner is over 200k tokens/hour - taking no tickets until 3:40am`,
  then `hatch: still over 200k tokens/hour` as a reminder). The beat's line and
  the runner row read `over 200k tokens/hour until 3:40am`, and the beat carries
  `throttledUntil`, the instant the window is expected to be under the count.
  The hour's own entries age out oldest first, so the loop resumes by itself the
  moment the total is under, saying `hatch: back under 200k tokens/hour - taking
  tickets again`. The wait records nothing: no increment, no failure and no
  token is counted, so it never moves the three-failures stop or any other
  bound. An order from the Runners page during the wait is spent with
  `order spent - over 200k tokens/hour until 3:40am`, and nothing is claimed.
  Usage limits win when both hold, a paused runner stays paused, and
  `--max-tokens` and `--until` still end the night. With `--runners` the window
  is the set's combined last hour, and a restart carries it forward. One
  increment bigger than the count puts the loop over on its own, until that
  increment is an hour old, so size the count above the biggest increment; the
  closing tally's `hatch: peak hour 340k tokens` line is the number to size it
  from. A value that is not a token count, `0` included, is refused at startup,
  before any lock is taken.
- `--until <HH:MM>` stops at that wall-clock hour, tomorrow's if it has gone by.
- `--stop-file <path>` stops once that path exists, so `touch` it from anywhere.
- `--restart-after <minutes>` comes back as a newer build at least that often.
  `0` means only when the loop's own source actually changed. It is for a
  checkout's loop under `scripts/hatch.sh` or `scripts/hatch.ps1`; under a
  downloaded build's launcher it is accepted and does nothing.
- `--no-restart` never comes back, as a newer build or for `hatch use`.
- `--abort-merge` is as for `work`: it clears any merge in progress in a
  served checkout before the reset ends the night for it, discarding whatever
  was uncommitted in it, and carries on - with no banner and no wait, since a
  runner nobody is watching is told the answer in advance. Without it, the
  same banner and 30-second wait on `a` that `work` prints applies here too.
  The two front scripts, `scripts/hatch.sh` and `scripts\hatch.ps1`, hand every
  argument through to `go-to-work` whole and again on each restart, so neither
  needed a change to carry it the whole night.
- `--no-conversations` never holds a conversation on this machine - the loop
  opens no read against the board for one. Its heartbeat carries
  `conversations: false` and says why (`switched off on this machine
  (--no-conversations)`); the same fields read the same way when the agent
  itself cannot converse, with its own reason. [Conversations](the-runner#conversations).

**Pulling held models.** An Ollama runner pulls the models the board asks it to
hold ([Hold](the-runner#hold)). It does so at the top of a pass, after the
board's stop and pause, the usage wait, the token wait and the agent check,
and before the pass picks a ticket - never under `--once`, and never from a
session. For each held id its server lacks, one at a time, the line reads
`pulling <id>`, the beat carries `pulling: true`, and the loop beats again every
`--interval` seconds until that pull ends. A pull that fails is said on the
runner's line with the server's reason (`pulling <id> failed: <reason> - trying
again after 14:05`) and on the terminal, and the id is not asked for again for
an hour, a restart included. After a pull the adapter's list is read again and a
beat with `pulling` cleared carries what it now holds.

**Refusing a model that did not fit.** After a session on a local model, the
loop asks the server what it has loaded. A model that spilled off the
accelerator is added to the runner's own refused models and said on its line
(`<id> did not fit on the accelerator - refused`); one that fit, or is no longer
loaded, writes nothing ([Refused models](the-runner#refused-models)).

None of the bounds, `--project` included, is set by default. Each is read
between increments, so the increment in flight always finishes. The two restart flags do nothing in a
`hatch` started by hand, which has nothing standing over it to run it again. A downloaded
`hatch` is its own launcher and restarts when `hatch use` moves the profile it
follows, but it has no source to rebuild, so `--restart-after` does nothing there either
([restarts](one-increment-and-the-loop#restarts)).

### do-my-work

```
hatch do-my-work [every go-to-work flag]
```

Exactly `go-to-work --mine`, every flag included, and `hatch do-my-work -h`
prints `go-to-work`'s own usage block, so it takes `--runners` and
`--abort-merge` too. It exists for a smaller budget spent on
one person's own tickets: on a board shared with other people, plain
`go-to-work` works the shared pool and skips every person's own, so one loop
never has to work both. Run `go-to-work` for the pool and `do-my-work`
separately for yours. [Sharing a board](one-increment-and-the-loop#sharing-a-board)
has the rest, including what happens to a key that belongs to nobody.

## Exit codes

| Code | Meaning |
|---|---|
| `0` | It worked, or usage was asked for with `-h`, `--help` or `help`. For `work`, an increment ran, whatever its session exited with. For `go-to-work` and `do-my-work`, the night ended: a bound was reached, a pass found nothing to do, three increments in a row failed, or it was interrupted. |
| `1` | A refusal: bad arguments, an unknown command, `hatch` run bare, settings that are not configured, a directory that is not a repository, a bad `HATCH_REPOS`, a bad `HATCH_MODELS`, a bad `HATCH_HAS`, or an HTTP fault from the board. `work --mine` exits `1` for a key that belongs to nobody. `go-to-work` and `do-my-work` exit `1` when their runner name is already the live runner somewhere else, when the workspace could not be reset, and when the board refused a pass (a `--mine` key that belongs to nobody); the night's tally still prints and the ticket is still given back. |
| `2` | Nothing to do, as an answer and not a fault. `next` found nothing workable, `pr` was read with no URL set, and `work` found the board idle, the ticket blocked, or another runner holding it. `runner-credential` also exits `2` while no credential has been saved yet, which is the ordinary state between starting the container runner and pasting one in. |
| `75` | `go-to-work` or `do-my-work` is asking whatever stands over it to run it again: a wrapper script, which rebuilds first, or a downloaded build's launcher. It never happens in a loop started by hand, nor under `--no-restart` or `--once`. |
| `78` | `go-to-work` or `do-my-work` found git here cannot sign a commit while no project it serves allows an unsigned one, so it could never work a ticket: at the start, or at the first ticket it had to let go for that reason. `work AER-12` exits `78` for the same refusal. A wrapper script and a launcher pass `78` through and do not run the loop again; a runner set's host exits `78` only when every member did. See [signing commits](the-runner#signing-commits). |
| `130` | Interrupted, for `work` and every command except `go-to-work` and `do-my-work`. The first signal prints that it is letting go of the ticket and releases the claim; a second is immediate. |

`go-to-work` and `do-my-work` never exit `130`. They catch their own
interrupt, print the night's tally with `interrupted` as the stop reason, and
exit `0`. A workspace that cannot be reset, and a `--mine` key that belongs to
nobody, end their night with `1`, the way `work` and `work --mine` refuse.
[One increment and the
loop](one-increment-and-the-loop#exit-codes) has `work`'s codes and the loop's
own in prose; this table is the whole binary's.

`work -i` exits with the attached session's own exit code.

## When a call fails

A refused call is one line on standard error, starting `hatch: `, and exits
`1` ([above](#exit-codes)). A handful of the refusals have a sentence of
their own:

```
hatch: could not reach <origin> - <detail>
hatch: 401 - no key was sent and this Hatch has its wall on. Run `hatch config`.
hatch: 401 - the key was not accepted. Minted, not revoked, copied whole?
hatch: 403 - the key is good and this route is not one it may take (CLAUDE.md).
hatch: 403 - no key was sent, and this route is refused anyway (CLAUDE.md).
hatch: 404 - no such issue or route: <path>
```

A `403` prints the API's own reason where it has one - a role-gate code such
as `hatch: 403 - not_admin`, or a plain sentence such as `hatch: 403 - only an
owner or approver of AER may move work into "approved"`. The fixed sentence
above is kept for the one code that really is a key refusal,
`key_not_accepted` (a key on a route that takes no key), where it replaces the code outright,
and for a `403` with an empty body, where there is no reason in the answer to
print - worded by whether a key was sent at all.

The first has a second shape once a retry happened: `hatch: could not reach
<origin> for <n>s - <detail>`. A call Hatch has not answered is tried again
until `HATCH_RETRY_SECONDS` runs out, ninety by default and `0` for a single
try, and `for 90s` is the only visible sign that any retrying happened at all.
Without it, the call was refused on the spot.

Retrying is about a Hatch that cannot be reached; a Hatch that answers too
slowly is a different case. Every call gives up after two minutes, whatever
`HATCH_RETRY_SECONDS` says.

The two `401`s tell apart a key that was sent and refused from no key sent at
all to a Hatch that wants one: the first sends you to check the key, the second
to `hatch config`. A `403` is the gate and not a fault - it names its own
cause, which is the API's own reason. [401 and
403](people-roles-and-keys#401-and-403) has both from the other side, and
[People, roles and keys](people-roles-and-keys) has what a key may and may not do.
Anything else is `hatch: <code> - <body>`, with the body's own sentence where
it has one.

Normal output goes to standard output and complaints to standard error, and
both take one lock, so a session's stream and the runner's own lines never
interleave.

## The two nobody types

Two of the commands are not a person's. `runner-credential <agent>` is the
container entrypoint's own plumbing: it asks for the credential of `claude`,
`codex` or `grok` in a retry loop, waiting while it exits `2` ([the container
runner](the-container-runner) has the rest). `inbox` is what a session's hooks
call to be handed a message, and it marks that message read ([the
inbox](what-a-session-is-told#the-inbox)). Both are real commands in the
binary and not hidden verbs, and both are left out of what a session is told on
purpose: the first prints a credential, for no work a session could do with it,
and a session that knew of the second could mark its operator's messages read
without reading them.
