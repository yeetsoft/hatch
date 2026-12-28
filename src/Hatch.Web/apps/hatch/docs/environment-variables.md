---
title: Environment variables
section: Reference
order: 40
summary: Every variable Hatch reads - the stack's, the runner's and the container's - with its default and what reads it.
---

Three programs read the variables here, and they do not read the same ones: the
API and its migration (through `compose.yaml`), the `hatch` binary, and the
container runner's entrypoint. So look at the **Read by** column first.

Nothing here is secret-bearing by default: every default below is empty, a
public value or a plain setting. The few variables that carry a secret are
named as such, and the value belongs in your shell or a `.env` beside
`compose.yaml`, never in a file you commit. The configuration keys these
variables land on inside the API (`Auth__*`, `Hatch__*` and
`ConnectionStrings__*`) belong to [Deployment overview](deployment-overview),
not to this page.

## Every variable

One table, grouped by the bold label in the first column. "Settings file" says
whether the `hatch` binary will take the variable from `scripts/.env` in the
checkout (which `hatch config --here` writes directly) or from the per-user
file `hatch config` writes otherwise, as well as from the environment; those
four layers are explained in [the runner](the-runner#four-layers). A file
line naming a variable that says **no** is skipped, with a line on stderr
saying so; those are read from the environment alone.

| Variable | Read by | Default | What it does |
|---|---|---|---|
| **The stack's, which you set** | | | |
| `HATCH_PORT` | `compose.yaml`, for the `api` service | `8080` | The port on this machine the API is published at. |
| `HATCH_AUTH` | `compose.yaml`, for `migrate` and `api` (as `Auth__Enabled`) | `false` | Whether the wall is up. Turning it on is [putting a front door on it](the-wall-off-on-and-required#putting-a-front-door-on-it). |
| `HATCH_GOOGLE_CLIENT_ID` | `compose.yaml`, for `migrate` and `api` | empty | The Google sign-in client's id, for a Hatch with its wall up. |
| `HATCH_GOOGLE_CLIENT_SECRET` | `compose.yaml`, for `migrate` and `api` | empty | **A secret.** The Google sign-in client's secret. |
| `HATCH_GOOGLE_REDIRECT_URI` | `compose.yaml`, for `migrate` and `api` | empty: derived from the request | Where Google sends a person back to. Set it behind a TLS proxy, where the scheme and host the API sees are not the ones Google has registered. |
| `HATCH_PUBLIC_URL` | `compose.yaml`, for `api` (as `Hatch__PublicBaseUrl`) | empty: the address the runner itself reaches Hatch at | The address a browser opens this Hatch at, so a pull request's link back to its ticket is one a reviewer can open. Messages Hatch posts in Slack link back through it too; without it they name the ticket with no link ([Hatch in Slack](hatch-in-slack#links-are-missing)). Where its host is a domain, the Slack app manifest registers it for link cards ([What the app asks for](hatch-in-slack#what-the-app-asks-for)), and a ticket link pasted in Slack gets a card only if it has this address's scheme, host and port ([Cards for pasted ticket links](hatch-in-slack#cards-for-pasted-ticket-links)). |
| `HATCH_ANDROID_PACKAGE` | `compose.yaml`, for `api` | empty: no statements are served | The package name of one phone's installed app, read off the phone ([Hatch on your phone](hatch-on-your-phone)). |
| `HATCH_ANDROID_CERT_FINGERPRINT` | `compose.yaml`, for `api` | empty: no statements are served | The signing certificate's fingerprint for that same app. |
| `HATCH_BACKUP_DIR` | `compose.yaml`, for `api` (as `Hatch__BackupPath`) | empty: no backups | A folder on the host Hatch writes its nightly database copies into. Written with forward slashes, even on Windows ([Backup, restore and replication](backup-restore-and-replication)). |
| `HATCH_SECRET_KEY` | `compose.yaml`, for `api` (as `Hatch__SecretKey`) | empty: the API starts, warns once, and cannot save a secret | **A secret.** The key Hatch seals secrets under: base64 of exactly 32 bytes. Make one with `openssl rand -base64 32` and keep it in your shell or the `.env` beside `compose.yaml`. A value that is set and not such a key stops the API at start; the message names this variable and never prints the value. [The secret key](the-secret-key) has the rest. |
| `HATCH_PREVIOUS_SECRET_KEY` | `compose.yaml`, for `api` (as `Hatch__PreviousSecretKey`) | empty: no earlier key | **A secret.** The key before the current one, kept while a change of key is under way. It opens what it sealed and seals nothing. Same form as `HATCH_SECRET_KEY`: `openssl rand -base64 32`, in your shell or the `.env` beside `compose.yaml`. [Changing the key](the-secret-key#changing-the-key) has the steps. |
| `HATCH_DB_POOL_SIZE` | `compose.yaml`, for `api` (as `Database__HatchPoolSize`) | empty: `30` | The most connections one `api` process opens to `hatch`. [Sizing Postgres](deployment-overview#sizing-postgres) has the arithmetic. |
| `HATCH_DB_QUARTZ_POOL_SIZE` | `compose.yaml`, for `api` (as `Database__QuartzPoolSize`) | empty: `10` | The same, for the `quartz` string. |
| `HATCH_DB_COMMAND_TIMEOUT` | `compose.yaml`, for `api` (as `Database__CommandTimeoutSeconds`) | empty: `30`; `0` (none) in migrate mode | Seconds before Npgsql cancels a statement on the server. |
| `HATCH_DB_POOL_WAIT` | `compose.yaml`, for `api` (as `Database__PoolWaitSeconds`) | empty: `5` | Seconds a request waits for a pooled connection before it is answered `503`. |
| `HATCH_OTLP_ENDPOINT` | `compose.yaml`, for `api` (as `OTEL_EXPORTER_OTLP_ENDPOINT`) | empty: no metrics are sent | The address of an OpenTelemetry collector, with its scheme, such as `http://<collector>:4317`. Set, the API pushes its request time by route, the database pool, the .NET heap and garbage collector, and the dispatch scans to it. [Read the meter](troubleshooting#a-busy-database) has what is sent and what a metrics stack needs. |
| **The stack's own, which nobody changes** | | | |
| `HATCH_MIGRATE` | the API (`migrate` sets it to `1`) | unset | Runs the API image as the migration, which exits when it is done, instead of serving. |
| **The runner service in the stack, from your shell or `.env`** | | | |
| `HATCH_CHECKOUT` | `compose.yaml`, for `runner` | `.`: the directory `compose.yaml` was reached from | The repository mounted at `/checkout`. Right by default only inside Hatch's own checkout. |
| `HATCH_GIT_NAME` | `compose.yaml`, for `runner` (becomes `GIT_AUTHOR_NAME`) | empty; the container refuses to start without it | The name on the commits it makes. |
| `HATCH_GIT_EMAIL` | `compose.yaml`, for `runner` (becomes `GIT_AUTHOR_EMAIL`) | empty; the container refuses to start without it | The email on the commits it makes. |
| `HATCH_GIT_TOKEN` | `compose.yaml`, for `runner`; then the entrypoint | empty | **A secret.** An HTTPS token, answered to `git` through `GIT_ASKPASS`. |
| `HATCH_GH_TOKEN` | `compose.yaml`, for `runner` (becomes `GH_TOKEN`) | empty: build checks and merges are off | **A secret.** The token `gh` reads to check builds and merge pull requests. |
| `HATCH_RUNNER_IMAGE` | `compose.yaml`, for `runner-image`; then the entrypoint | empty: the `runner-image` profile refuses to start; unused under `runner` | The image `--profile runner-image` starts instead of building one, such as `ghcr.io/<owner>/<project>-runner:latest` ([the container runner](the-container-runner#starting-it-from-a-named-image), [project runner images](project-runner-images)). |
| `HATCH_RUNNER_PULL_POLICY` | `compose.yaml`, for `runner-image` | `missing` | `missing` pulls only an image this machine lacks, `always` pulls on every `up`, `never` pulls nothing. See [project runner images](project-runner-images#starting-a-runner-from-it). |
| **Set for the container by `compose.yaml` or the image** | | | |
| `HATCH_BASE` | `compose.yaml`, for `runner`; then `hatch` | `http://api:8080` | The API over Compose's own network. Nothing about this crosses the machine. |
| `HATCH_ROOT` | the image; `compose.yaml`; then `hatch` and the entrypoint | `/checkout` | Where the checkout is mounted. The entrypoint unsets it when nothing is there and a workspace is. |
| `HATCH_WORKSPACE` | the image; `compose.yaml`; then `hatch` and the entrypoint | `/workspace` | Where the container clones what the board binds that it has no checkout of. |
| **The `hatch` binary** | | | |
| `HATCH_BASE` | `hatch` | none; `hatch` refuses to run without it | The origin of your Hatch, as `<your-hatch-origin>`. A trailing `/` is trimmed. Settings file: yes, exported into every spawned session. |
| `HATCH_KEY` | `hatch` | empty: read commands work as the local person, but a loop needs one, wall on or off | **A secret.** The API key, shaped `hatch_ak_...`; the runner's name is read from it. Read only from the layer `HATCH_BASE` came from; a key in another layer is ignored, with a line saying which (left out when that layer names the same origin). Settings file: yes, exported into every spawned session. |
| `HATCH_AGENT` | `hatch`; the container's entrypoint | `claude`; blank also means `claude` | Which agent a session spawns: `claude`, `codex`, `grok` or `ollama`. An unknown id is refused. Settings file: yes. |
| `HATCH_SESSION_ISSUE` | `hatch` | unset | The key of the issue a loop session was spawned for. The loop sets it on every session it spawns, headless or attached, and removes it from a spawn that has no issue (the agent health check). `hatch start` and `hatch move` read it to tell a loop session from a person's shell. A person never sets it. Read from the environment alone, never a settings file. |
| `HATCH_CONVERSATION` | `hatch` | unset | The id of the conversation an agent turn was spawned for. Set on every conversation turn, whichever agent runs it (`ClaudeAdapter` and `CodexAdapter` build them), in place of `HATCH_SESSION_ISSUE`, which it removes. `hatch` sends it to the board as a `Hatch-Conversation` header on every call, so each event a turn writes is stamped with the conversation; a value that is not a GUID is not sent. A person never sets it. Read from the environment alone, never a settings file. |
| `HATCH_CLAUDE_BIN` | `hatch` | unset: found on `PATH` | The `claude` CLI, if it is not on `PATH`. Settings file: yes. |
| `HATCH_CLAUDE_TOOLS` | `hatch` | unset: `Bash,Read,Edit,Write,Grep,Glob,Monitor,TaskStop` | The tools an unattended `claude` session is spawned with, as a comma-separated list that replaces the default; the word `default` passes no `--tools` and gives Claude Code's full set. The default is the set loop sessions actually call, because the rest are tool definitions every request re-reads from cache. Widen it when a playbook's work needs a tool outside it, `WebFetch` or `WebSearch` for example: `Bash,Read,Edit,Write,Grep,Glob,Monitor,TaskStop,WebFetch`. Per runner. Settings file: yes, by editing it (no `hatch config` flag; a rewrite keeps the line). An attended session is never narrowed. Whenever it passes `--tools`, Hatch also sets `ENABLE_CLAUDEAI_MCP_SERVERS=false` in the session, so the connectors signed in on the runner's Claude account are off: without `ToolSearch` Claude Code loads every connector definition in full, and they finish connecting after the first request, which rewrites the prompt cache on turn 2. Export `ENABLE_CLAUDEAI_MCP_SERVERS=true` to bring them back (a value you exported is left as it is), or set this to `default`, which sets nothing. |
| `HATCH_CODEX_BIN` | `hatch` | unset: found on `PATH` | The `codex` CLI, if it is not on `PATH`. Settings file: yes. |
| `HATCH_GROK_BIN` | `hatch` | unset: found on `PATH` | The `grok` CLI, if it is not on `PATH`. Settings file: yes. |
| `HATCH_OLLAMA_HOST` | `hatch`, through `OllamaHost.Resolve` | unset: falls back to Ollama's own `OLLAMA_HOST`, then `http://127.0.0.1:11434` | Hatch's own override for where an `ollama` agent's server is. `CanSpawn` asks it once for `GET /api/tags`, and names it in the refusal when the host is not answering. Settings file: yes (`OLLAMA_HOST` itself is read only from the process environment, never from a settings file). |
| `HATCH_OLLAMA_TIERS` | `hatch`, through `OllamaAdapter.ParseTiers` | empty | Which model id each alias (`haiku`, `sonnet`, `opus`, `fable`) means to an `ollama` agent, as comma-separated `alias=id` entries. An entry that is not `alias=id`, names an unknown alias or repeats one, or whose id is not an Ollama model id refuses every command. It has no `hatch config` flag. Settings file: yes. |
| `HATCH_BASE_BRANCH` | `hatch` | unset: the branch origin calls its default | The trunk `go-to-work` resets to between increments. It has no `hatch config` flag. Settings file: yes. |
| `HATCH_PROFILE` | `hatch`, through `Settings.TryResolveProfile` | unset: falls back to the one line in the active-profile pointer file, then to no profile at all | Which named profile file to layer in between the checkout's `scripts/.env` and the per-user file. A name that resolves (from here, or from the pointer file) and has no file behind it refuses. Settings file: **no** - it names a profile file rather than being a value a profile file itself carries. Exporting it also pins the run (`Settings.Pinned`: a non-empty `--profile` or `HATCH_PROFILE` pins it whatever the pointer file says), and `hatch use` never moves a pinned loop - see [Restarts](one-increment-and-the-loop#restarts). |
| `HATCH_REPOS` | `hatch` | empty | The checkouts a loop with no checkout of its own serves, joined on the platform's path separator (`:` on Unix, `;` on Windows). Blanks are dropped. Settings file: yes. |
| `HATCH_WORKSPACE` | `hatch` | unset: a per-user `hatch/workspace` under the OS application-data directory, created only when a clone needs it - or, under any resolved profile (from `--profile`, `HATCH_PROFILE` or the pointer file), that profile's own `hatch/workspaces/<profile>` | A directory the runner owns entirely, where it clones what the board binds that it has no checkout of. `off`, in any case, means never clone. Board-bound: under a profile the per-user file is not consulted for it, so each profile's runner clones into its own directory. Settings file: yes. |
| `HATCH_LOG` | `hatch` | unset: no log | Where this runner's log goes: `on` for the `logs` folder beside the per-user file, a directory, or `off` (in any case) for none. A `work`, `go-to-work` or `do-my-work` run (never `work -i`) keeps a plain-text, stamped copy of its output there and names the file on its first line. Machine-bound: a profile still reads it from the per-user file. Settings file: yes. |
| `HATCH_DANGEROUS` | `hatch` | unset: takes dangerous work | `off` (in any case) makes this runner refuse work flagged dangerous; `on` or unset takes it. Any other value refuses every command. Machine-bound: a profile still reads it from the per-user file. The CLI's own setting - sent on every heartbeat like `remotes`/`models`, drawn on the Runners page, never a `PATCH` field and never read back ([the runner](the-runner#what-a-runner-refuses)). Settings file: yes. |
| `HATCH_INSTALL` | `hatch` | unset: installing is on | `off` (in any case) makes `hatch install` refuse on this machine ("installing is off on this machine (HATCH_INSTALL=off)"); `on` or unset lets it put toolchains in the `toolchains` folder beside the per-user file ([the runner](the-runner#the-toolchain-directory)). Any other value refuses every command. Machine-bound: a profile still reads it from the per-user file. Written by `hatch config --install on|off`. Settings file: yes. |
| `HATCH_MODELS` | `hatch` | unset: the agent's default | The models this runner advertises, comma-separated: aliases (`haiku`, `sonnet`, `opus`, lowercased) or pinned ids, trimmed and deduplicated, at most 100. A model that is neither, or that belongs to a different agent than `HATCH_AGENT` (blank is `claude`), refuses every command. Machine-bound: a profile still reads it from the per-user file. Settings file: yes. |
| `HATCH_HAS` | `hatch` | unset: nothing declared | What this machine has that detection cannot see, comma-separated: each an `id` or `id@version` (`dotnet@10`, `node`), trimmed, lowercased and deduplicated. It adds to what detection finds and never removes. An id the master list does not know, or a bad version, refuses every command. Machine-bound: a profile still reads it from the per-user file. Settings file: yes. |
| `HATCH_RUNNER_BASE_IMAGE` | `hatch` | unset: `hatch image dockerfile` asks for `--base` | The image `hatch image dockerfile` renders its `FROM` line from when `--base` is not given. One word, like `debian:bookworm`. Machine-bound: a profile still reads it from the per-user file. Settings file: yes (`hatch config --runner-base-image`). See [project runner images](project-runner-images#building-it). |
| `HATCH_IMAGE` | `hatch` | unset: no image advertised | The image this process was started from, trimmed - baked in as `ENV HATCH_IMAGE=${HATCH_IMAGE}` by [`hatch image build`](cli-reference#build), not something an operator sets by hand. Read once at start, the same as the other six machine facts ([the runner](the-runner#image)). Settings file: **no**. |
| `HATCH_HEARTBEAT` | `hatch` | `20` | Seconds of silence before the readout says what it is waiting on. `0` turns the pulse off; a value that is not a whole number, or is negative, falls back to `20`. Settings file: **no**. |
| `HATCH_RETRY_SECONDS` | `hatch` | `90` | Seconds a call keeps retrying Hatch. `0` means exactly one attempt; a value that is not a whole number, or is negative, falls back to `90`. Settings file: **no**. |
| `HATCH_ROOT` | `hatch` | unset: the nearest ancestor of the working directory that has a `.git` | The checkout to work in. Set to a directory that does not exist, there is no fallback: `hatch` has no checkout. Settings file: **no**. |
| `HATCH_NIGHT_STATE` | `hatch` | unset | Where a night's totals are handed to the loop that restarts into. Set only by `scripts/hatch.sh` and `scripts/hatch.ps1`, and by the launcher of a downloaded build, which is how a hand-started `hatch` knows nothing will restart it; a person never sets it. A loop that starts with it already set never becomes a launcher. Settings file: **no**. |
| `HATCH_LAUNCHER_VERSION` | `hatch` | unset | Which version of the launcher started this loop: one whole number, 3 so far. Set only by the launcher of a downloaded build, and a person never does. A child reads it before it relies on anything newer than version 1, and carries on without it, saying so in one line, where the launcher is too old. Unset, blank or not a number means no launcher, as under `scripts/hatch.sh`. The child sends it on every beat as `launcherVersion`, and the board answers whether it is behind. Settings file: **no**. |
| `HATCH_LAUNCHER_PATH` | `hatch` | unset | The launcher's own file, which the child can start again. Set only by the launcher of a downloaded build, and a person never does. Settings file: **no**. |
| `HATCH_BUILD_HOLD` | `hatch` | unset | The builds a launcher will not move to, so a child does not ask for what it would drop: `<sha>=<unix seconds>` pairs, comma separated, each until that time, or `<sha>=never`. Set only by the launcher of a downloaded build, and only while it holds something; a person never does. A value that cannot be read is an empty hold. Settings file: **no**. |
| `HATCH_LAUNCHER_HANDOFF` | `hatch` | unset | Set to `1` by a launcher on the process it starts, or becomes in its own place, after replacing its own file with a newer build, so that process does not look for a newer build again and there is never a chain. Read once and removed from the environment, so a child never inherits it. Set only by the launcher, and a person never does. Settings file: **no**. |
| `HATCH_LAUNCHER_RESUME` | `hatch` | unset | The directory holding a night's state, set by a launcher that has just become a newer build in its own place in the middle of a night on macOS or Linux, so the process that takes over goes on with the same night: the build on trial, the holds and the state to fall back to. A missing or unreadable record is a fresh start. Read once and removed from the environment. Set only by the launcher, and a person never does. Settings file: **no**. |
| `HATCH_BUILD_NOTE` | `hatch` | unset | One line the launcher of a downloaded build hands its child to say at the start, so what the launcher decided about a build reaches the log: which build it could not move to, and why. Set only by the launcher, and a person never does. Settings file: **no**. |
| `HATCH_SET_SLOT` | `hatch` | unset | Which member of a runner set this process is, 1-based - set only by the set host, never by hand. Settings file: **no**. |
| `HATCH_SET_DIR` | `hatch` | unset | The set host's own temp directory, where `stop`/`restart` files pass a signal to every member between increments - set only by the set host, never by hand. Settings file: **no**. |
| `HATCH_RTK` | `hatch` | unset | `off`, in any case, keeps RTK's Bash hook out of a session. Anything else uses it when `rtk` is on `PATH`. Settings file: **no**. |
| **The wrapper scripts** | | | |
| `HATCH_RUNNER_BIN` | `scripts/hatch.sh`, `scripts/hatch.ps1` | unset: the script finds or builds the binary | The path of a `hatch` binary you already have, for a machine with no SDK. It must be an executable file. With it set there is nothing to rebuild. |
| **The container's entrypoint** | | | |
| `HATCH_ROOT` | the entrypoint | `/checkout`, from the image | If it holds a `.git`, it is added to git's `safe.directory`. If not, and `HATCH_WORKSPACE` is set, `HATCH_ROOT` is unset and the loop clones into the workspace. If neither, the entrypoint exits 1. |
| `HATCH_WORKSPACE` | the entrypoint | `/workspace`, from the image | The fallback above. |
| `HATCH_GIT_TOKEN` | the entrypoint | empty | When set, the entrypoint exports `GIT_ASKPASS`. |
| `HATCH_AGENT` | the entrypoint | `claude` | Exits 1 for anything but `claude`, `codex`, `grok` or `ollama`. |
| `HATCH_GIT_NAME` | the entrypoint, in its refusal only | | It reads `GIT_AUTHOR_NAME`, which `compose.yaml` fills from this; its message names this variable. |
| `HATCH_GIT_EMAIL` | the entrypoint, in its refusal only | | The same, for `GIT_AUTHOR_EMAIL`. |
| `HATCH_GH_TOKEN` | the entrypoint, in its message only | | It checks whether `gh` is signed in, and names this variable when it is not. `gh` reads `GH_TOKEN`. |
| `HATCH_CHECKOUT` | the entrypoint, in its refusal only | | It names this variable when there is no checkout to work in. |

The container's variables, with their defaults and what to put in them, are
[the container runner](the-container-runner#the-variables)'s table; the rows
above are here so that every name has one home.

### What the container sets from them

When you are debugging a container you will look for these, and they come from
three different places.

| Variable | Set by | Value |
|---|---|---|
| `GIT_AUTHOR_NAME`, `GIT_AUTHOR_EMAIL` | `compose.yaml` | From `HATCH_GIT_NAME` and `HATCH_GIT_EMAIL`. |
| `GH_TOKEN` | `compose.yaml` | From `HATCH_GH_TOKEN`. |
| `GIT_COMMITTER_NAME`, `GIT_COMMITTER_EMAIL` | the entrypoint | Copies of the author's. |
| `GIT_ASKPASS` | the entrypoint | `/usr/local/bin/git-askpass.sh`, only when `HATCH_GIT_TOKEN` is set. |
| `GIT_SSH_COMMAND` | the entrypoint | `ssh -o StrictHostKeyChecking=accept-new`, only when neither it nor `~/.ssh/known_hosts` already exists. |
| `IS_SANDBOX` | the image | `1`, because the `claude` CLI refuses to bypass permission prompts as root unless it is told it is in a sandbox. |

The agent's own credential is not a variable you set. The entrypoint fetches it
from your Hatch with `hatch runner-credential` and exports it before the loop
starts ([the container runner](the-container-runner#its-credential)).

`HATCH_REVISION` is a build argument in `containers/hatch-runner/Dockerfile`,
not a runtime variable: it stamps the revision into the binary when the image
is built, and nothing reads it once the image exists.

## Not Hatch's own

The `hatch` binary reads these and does not own them.

| Variable | What the binary does with it |
|---|---|
| `NO_COLOR` | Set to anything, even empty, it turns the readout's colour off. |
| `TERM` | `dumb` turns the readout off. |
| `PATH` | Where the agent CLIs and `rtk` are found when their `HATCH_*_BIN` variable is not set. |
| `CLAUDE_CODE_PROMPT_CACHE_TTL` | An unattended `claude` session is spawned with it set to `5m`, so its prompt cache is written at the five-minute rate rather than the hour's, which costs more and only pays when a session waits over five minutes between turns. Hatch sets nothing when this, `FORCE_PROMPT_CACHING_5M` or `ENABLE_PROMPT_CACHING_1H` is already exported: export `CLAUDE_CODE_PROMPT_CACHE_TTL=1h` to bring the hour back. A repository's `.claude/settings.json` `env` overrides it for that repository. An attended session is never changed. Needs Claude Code 2.1.242 or later; an older one ignores it. |
| `CODEX_HOME` | Read to find the operator's Codex home. A `codex` session is spawned with its own overlay of it. |
