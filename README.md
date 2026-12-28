# Hatch

A kanban board built to be worked by agents as much as by people: issues with
keys like `AER-12`, operator-editable columns, comments, an audit trail, and an
API an agent session can reach directly. You hatch a plan here, and epics hatch
into stories into shipped work. The design is in [docs/hatch.md](docs/hatch.md);
the one rule every change in this repo has to hold is in
[docs/ethos.md](docs/ethos.md).

This repository is Hatch: the tracker, its API, its runner CLI, and the
[UI Design library](src/Hatch.Web/packages/ui) the board is built on.

## Run it

```
git clone <this-repo-url>
cd hatch
docker compose up -d
```

Open **http://localhost:8080/**. First run takes a few minutes — it
builds the image, migrates the database, and only then starts the API.

Change the port with `HATCH_PORT`:

```
HATCH_PORT=9090 docker compose up -d
```

Someone who is not a developer can be set up by their coding agent from the one
line on the Quick start of this repository's website, linked from the
repository page.

Hatch has a sign-in wall, off by default, with Google as the way in. To put it
up, follow *Putting a front door on it* in
[The wall: off, on and required](src/Hatch.Web/apps/hatch/docs/the-wall-off-on-and-required.md#putting-a-front-door-on-it).

Stop it (`down` keeps your data; `down -v` throws it away):

```
docker compose down
```

The full walkthrough — naming yourself, backup and restore, upgrading,
troubleshooting — is the board's own **Docs**, in the top bar, at
http://localhost:8080/docs/, with the pages' source in
[`src/Hatch.Web/apps/hatch/docs/`](src/Hatch.Web/apps/hatch/docs/).

## Hatch builds itself in a container

This repository has a project image: the generic runner image with what
`make build`, `make test-api` and `make test-web` need on top of it - the .NET
SDK, Node, PowerShell 7, Playwright's browsers and Docker, as
[`.hatch/dependencies.json`](.hatch/dependencies.json) declares them.
[`hatch-runner-image.yml`](.github/workflows/hatch-runner-image.yml) builds it
on every push to the trunk that touches `.hatch/` and publishes it, for amd64
and arm64, at `ghcr.io/<owner>/<repo>/hatch-runner`, tagged `latest` and with
the commit sha. It needs the repository variable `HATCH_RUNNER_BASE_IMAGE` set
to the generic runner image this project builds on, such as
`ghcr.io/<owner>/hatch-runner:latest`.

To start a runner from it, with the checkout mounted and nothing else:

```
HATCH_RUNNER_IMAGE=ghcr.io/<owner>/<repo>/hatch-runner:latest \
HATCH_CHECKOUT=/path/to/your/checkout \
HATCH_GIT_NAME="Your Name" \
HATCH_GIT_EMAIL=you@example.org \
docker compose --profile runner-image up -d
```

The image carries no Postgres server: the build never runs one. `make test-api`
needs no database, and the Postgres-backed lane, `make test-api-db`, starts its
database with `docker compose`. Both take `API_FILTER=<fragment of a test name>`
to run only the tests a change needs; the pull request's checks run the full
suite. `make test-hatch` takes `CLI_FILTER=<fragment>` the same way, and
`make test-web` takes `WEB_APP=<app>` to run one web app. The rest of the variables are in
[the container runner](src/Hatch.Web/apps/hatch/docs/the-container-runner.md#starting-it-from-a-named-image).

## Get an agent working tickets

```
hatch config --origin http://localhost:8080   # writes to a per-user file, once
hatch go-to-work                               # the loop: next issue, one increment, repeat
```

The agent is `claude` unless `HATCH_AGENT` says `codex`, `grok` or `ollama` (set
by bare `hatch config`, `scripts/.env` or the environment), and the CLI it
names must be installed and logged in — see
[The runner](src/Hatch.Web/apps/hatch/docs/the-runner.md).

`hatch` is the CLI in [`src/Hatch.Cli`](src/Hatch.Cli), published as one
binary for macOS, Windows and Linux. Once the board is up, download it from
**Agents → Get the runner** rather than building it yourself. Inside this
checkout, [`scripts/hatch.sh`](scripts/hatch.sh) reaches the same commands and
builds the CLI on demand if you have no binary yet:

```
./scripts/hatch.sh board      # what a session sees first
./scripts/hatch.sh next       # the top of the queue
./scripts/hatch.sh work       # one increment, unattended
```

In PowerShell on Windows, [`scripts\hatch.ps1`](scripts/hatch.ps1) is the same
door, and `.\scripts\hatch.ps1 go-to-work` the same supervisor: it rebuilds and
comes back as the new build when the loop's own source changes.

```
.\scripts\hatch.ps1 board
.\scripts\hatch.ps1 go-to-work
```

Windows client editions refuse scripts by default (execution policy
`Restricted`). Run it once as
`powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\hatch.ps1 go-to-work`,
or allow it for the account with
`Set-ExecutionPolicy -Scope CurrentUser RemoteSigned`. If Group Policy is what
refuses, neither works and the policy is the thing to change.

Or run the runner as a container instead of a local binary — see the
`runner` service in [`compose.yaml`](compose.yaml) and
[The container runner](src/Hatch.Web/apps/hatch/docs/the-container-runner.md):

```
HATCH_CHECKOUT=/path/to/a/checkout \
HATCH_GIT_NAME="Your Name" \
HATCH_GIT_EMAIL=you@example.org \
docker compose --profile runner up -d
```

## The UI Design library

`@hatch/ui` — tokens, day/night theming, and the components Hatch itself is
built from — plus a browsable gallery of them, kept for their standalone
value. The gallery is a page of the board, Design, under Manage; signed in,
open it at `/design`. See
[docs/design-system-architecture.md](docs/design-system-architecture.md) and
[src/Hatch.Web/apps/hatch/docs/the-design-gallery.md](src/Hatch.Web/apps/hatch/docs/the-design-gallery.md).

## Working on this repository

```
make build       # dotnet build
make test        # test-api + test-hatch + test-web
make browsers    # Playwright's browsers, once per machine and again when the package moves
make test-e2e    # build the board bundle and run the browser cases, with `make db` up
make run         # dotnet run, against a `make db` you started separately
make up          # the whole stack in Docker
```

`make run` and `make up` first make a development secret key in
`src/Hatch.Api/.env.json` (git-ignored), at `Hatch:SecretKey`, if there is
none, and never replace one. It is for development on this machine, and it
wins over `HATCH_SECRET_KEY`. An install made any other way sets
`HATCH_SECRET_KEY` itself.

`make browsers` and `make test-e2e` drive the same browser cases
[docs/browser-testing.md](docs/browser-testing.md) walks through by hand, down
to a screenshot of any page.

Layout:

```
src/
  Hatch.Api          the API — Hatch's server half, at api/*
  Hatch.Cli          the `hatch` CLI: work, go-to-work, board, and the rest
  Hatch.Contracts    the wire types both of the above share
  Hatch.Web/
    apps/hatch       the board's own SPA, served at / - holds the design gallery, Design, as a page
    apps/site        the GitHub Pages site, served at the Pages address
    packages/ui      @hatch/ui — the design system
containers/
  hatch-db           Postgres, with Hatch's own init
  hatch-runner       the CLI, packaged as a container (the `runner` profile)
```

Always `make`, never a bare `dotnet` — the npm step needs the shell profile.
Never commit a Hatch API key (`hatch_ak_…`) to this repository; see
[CLAUDE.md](CLAUDE.md) for where it lives instead.

For working *on the loop itself* from inside an agent session — how a ticket is
read, claimed, implemented and handed back — see [CLAUDE.md](CLAUDE.md) and
[docs/hatch.md](docs/hatch.md).
