---
title: Upgrading
section: Deploying and operating
order: 40
summary: Pulling new source or new images, what the migration does on the way up, how to tell from its log that it worked, and how to roll back.
---

An upgrade is new images plus a migration. The images are replaced; the data
stays where it was, in its volume, because a volume is not part of an image.
Take a backup first — [backup, restore and replication](backup-restore-and-replication)
has the line — since the one thing an upgrade can do that a restart cannot is
change the shape of the data.

## Building from source

```
git pull
docker compose up -d
```

`git pull` brings the source up to date, and `up -d` rebuilds the images from
it: `db`, `migrate`, `api` and `runner` each say `pull_policy: build` in
`compose.yaml`, so `up` never reuses an image built from older source. With
nothing changed the rebuild is all cache and takes seconds. A `down` between
the two is not needed and does no harm.

If you run [the container runner](the-container-runner), add `--profile runner`
to the second line. Why, and what it does and does not restart, is under
[Upgrading it](the-container-runner#upgrading-it).

## From the published images

With the `compose.override.yaml` from
[Building it or pulling it](deployment-overview#building-it-or-pulling-it),
fetch the new images and start them:

```
docker compose pull
docker compose up -d
```

A sha tag is a version you chose: it names one build and stays that build.
`latest` is whatever the trunk last built, so it moves under you each time you
`pull`.

## What migrate does

`migrate` is the `hatch-api` image started with `HATCH_MIGRATE=1`. Instead of
serving, it does the following on every start (`Program.cs`), in this order:

1. Applies the core schema's migrations.
2. Adds any column the scheduler's tables are missing, in the `quartz`
   database, logging `Quartz columns added.` A database that has them all is
   left alone.
3. Applies the module context's migrations (Hatch's own, in the `hatch`
   schema), logging `Migrating module context {Context}`.
4. Applies any pending destructive contract step - a drop or a rename a
   migration alone cannot wait on. A step is written apart from the
   migrations above it, with an id that sorts by time and a sentence saying
   what it removes. It applies only once every copy still serving carries
   it, in id order, each in its own transaction; a step the fleet is not
   ready for yet is left for the next deploy, and nothing after it in the
   same run is attempted either. With every copy stopped, nothing is
   serving, so every pending step applies at once - there is no override
   flag, because stopping every copy already is one. See [Removing a
   column](#removing-a-column).
5. Says what the wall needs: whether an Administrator has to be made, and how.

Then it exits. `api` is gated on it: `compose.yaml` makes `api` depend on
`migrate` with `condition: service_completed_successfully`, so `api` starts
only after `migrate` exits 0. With nothing to apply, `migrate` changes nothing
and says the same things.

### The gap while Compose updates

Compose has one copy of `api`, and no proxy reading readiness, so an update
that changes the image leaves a gap. `docker compose up -d` does these in
order:

1. Stops the old `api`. Compose stops it first because `migrate`, which it
   waits on, has a new image too.
2. Starts `migrate` and waits for it to exit.
3. Starts the new `api`.

The old `api` is not serving while `migrate` runs. `migrate` never shares the
server with a serving `api` on this stack.

Measured on an empty board, with a request to `/health/live` once a second,
from the moment `up -d` began: the old `api` stopped by about 5 seconds,
`migrate` ran from about 6 to 21 seconds, and the new `api` answered readiness
at about 37 seconds. The first failed request was at 4.7 seconds and the last
at 36.2 seconds, so the board was unreachable for about 32 seconds, every
failure a refused connection. A board with a migration to apply waits longer,
by as long as that migration takes.

Two things to know about the stop:

- Docker waits 10 seconds for a container to stop before it kills it, and the
  API itself will wait up to 150 seconds for the requests it holds
  ([Kubernetes](kubernetes) has the sum). A request that takes longer than
  10 seconds, such as a backup run on demand with `Hatch__BackupPath` set, is cut
  off by an update. To give it the time, put `stop_grace_period: 180s` on `api` in
  your `compose.override.yaml`. An idle `api` stopped in under a second, so the
  longer grace costs nothing on a quiet board.
- A runner's call or a browser that arrives in the gap gets a refused
  connection, and has to try again.

`scripts/rollout-probe.sh` measures this gap directly: start it against
`http://localhost:8080` before `docker compose up -d --build` and stop it once
the new `api` answers, and its output is the same gap, every failure
`refused`, over about the same 32 seconds.

Two callers ride that gap with nothing to restart. The runner (`--profile
runner`) calls Hatch over `HATCH_BASE`, and keeps retrying a refused
connection for up to `HATCH_RETRY_SECONDS` seconds - 90 by default
([every variable](environment-variables#every-variable) has it) - comfortably
past the roughly 32 seconds above, so its call outlasts the gap rather than
failing and waiting for its next pass. A board tab left open rides a read the
same way: it is asked once more half a second later (see [A board left open
across an upgrade](#a-board-left-open-across-an-upgrade)), so the gap shows
there as a single retry, not an error, unless the gap runs past that one.

For a cluster instead of Compose, see [Rolling out with no
gap](kubernetes#rolling-out-with-no-gap).

### Migrations that build an index

Some migrations build an index on a large table, such as the event trail
(`IssueEvents`) or the work log (`WorkLogEntries`). Entity Framework runs a
migration in one transaction, so the index is a plain `CREATE INDEX`, which
holds a share lock on the table until it is built: reads go on, but writes to
that table wait. On a table of 130,000 events the two indexes added for the
scan's reads (an index of claim releases in `IssueEvents`, and one of an
ambition's worked passes in `WorkLogEntries`) built in well under a second, and
a writer committing every ten milliseconds waited about as long as the build
took.

The migration `ReportRangeReadIndexes` adds six more, for the reads behind the
reports and the health poll. They are plain `CREATE INDEX` statements too, so
the same lock applies. At 130,000 events, 9,000 work-log entries and 20,000
comments the six built in about a fifth of a second together: the two on
`IssueEvents` took about 100 ms each and the four on `WorkLogEntries` and
`Comments` under 10 ms each. A write to one of those tables during a build
waited for it; reads did not.

- `IssueEvents`: (`Kind`, `At`), and (`IssueId`, `Kind`, `At`).
- `WorkLogEntries`: (`EndedAt`), and (`CreatedAt`) for failed sessions only.
- `Comments`: (`CreatedAt`) for questions only, and (`CreatedAt`) for answers only.

On the shipped stack nothing waits: `migrate` finishes before `api` starts. If
you run the migration while the API is still up, expect the writes that touch
the table - claims, comments, moves - to stall for as long as the build takes,
and longer on a larger table. Stop `api` first (`docker compose stop api`), then
run `migrate`, then start `api` again.

The migration `AddIssueSpecificationToSearchVector` is the other kind: it
changes a stored, generated column rather than adding an index alone.
Postgres cannot alter such a column in place, so the migration drops
`Issues.SearchVector`, adds it back with the Specification in its expression,
which rewrites every issue row, and builds `IX_Issues_SearchVector` again. The
rewrite is where the time goes. On 130,000 issues (about 200 MB, each with a
description of about 1.5 KB and a Specification of about 1.2 KB) the drop took
about half a second, the rewrite about 38 seconds, and the index about 0.7 of a
second, so the whole migration took about 39 seconds. That text repeats a small
vocabulary, which makes the index build quicker than it will be on real prose,
so read the index figure as a floor. For those 39 seconds the table is locked
against writes and reads: an issue search, or any read of `Issues`, waits too,
because the column is gone for part of it. Time grows with the size of the
issue texts, not only with the number of issues. The same advice holds: stop
`api` first, run `migrate`, then start `api` again.

### Removing a column

Dropping or renaming a column is a destructive contract step (step 4 above),
not a plain migration: a migration alone cannot wait for an older copy, still
serving, that still reads the column. The release that stops using a column
makes it nullable in the same release, so an old build and a new one can both
write a row to the table. A later release - the next one, or one much
further on, for an operator who upgrades rarely - ships the step that drops
it, with no change needed on top: `migrate` applies it on its own once every
copy serving is a build that carries it. See [Reading its log](#reading-its-log)
for what a step waiting on an older copy looks like.

A migration that drops, renames or narrows anything an older copy reads fails
the build; the repository's `docs/migrations.md` has the rule and each case written
the safe way.

## Reading its log

```
docker compose logs migrate
```

These lines mean it worked:

- `Migrating module context …`, once.
- `Quartz columns added.`, only on a run that had columns to add.
- `Quartz columns not added: {reason} Run
  src/Hatch.Api/Ef/quartz-columns.sql against the quartz database. …`, a
  warning. The deploy goes on and the scheduler runs without the columns, as
  it did before. Run that script from your checkout as a role that owns the
  tables, or fix what the reason names and run `migrate` again. With the
  bundled Postgres:

  ```
  docker compose exec -T db psql -U user -d quartz < src/Hatch.Api/Ef/quartz-columns.sql
  ```

- `Contract step {id} applied: {what it removes}.`, once per contract step
  this run applied - normal to see none, since most deploys have no pending
  step.
- `Contract step {id} waits: {what it removes}. {host} ({revision}) is still
  serving without it.`, a warning, if a destructive step is waiting on an
  older copy still serving. **This is normal, not a failure**: it means the
  step above the warning, and everything after it, is left for a later
  deploy, once every copy has rolled to a build that carries it. The same
  warning, worded `No copy has ever checked in` in place of a host, means
  the board is upgrading from a build before the serving-builds table
  existed, and waits one deploy for the first copy to check in.
- One line about the wall, and which one depends on how the wall is set:
  - Wall off: `Auth is disabled, so there is no wall to get through and no Administrator is needed.`
  - Wall on and nobody is an Administrator yet, a warning: `No Administrator exists yet. The next person to sign in with Google becomes the Administrator.`
    If Google sign-in is not configured it goes on: ` Google sign-in is not configured: set Auth__Google__ClientId and Auth__Google__ClientSecret.`
  - Wall on and an Administrator already exists: **no line at all.** That
    silence is the all-clear, not a failure.

Migrations themselves are applied silently. Entity Framework's own log is set
to `Warning` in `appsettings.json` and the Docker environment does not lower
it, so there is no line for each migration applied, and a page of output with
none in it is normal. The `Migrating module context` lines and the exit code
are the evidence.

Healthy means `docker compose ps -a` shows `migrate` as exited with 0. That
`migrate` is exited at all is correct — see
[the board does not come up](troubleshooting#the-board-does-not-come-up).

Anything else, an exception in the log or a non-zero exit, means `api` never
starts. It does not restart in a loop; it sits in `Created`, because it is
waiting for a `migrate` that never completed. Fix what the log names and run
`docker compose up -d` again. The [troubleshooting](troubleshooting) page has the
failures worth knowing by name.

## Rolling back

Images roll back; data does not.

To roll the images back, pin the previous sha tag in the override (published
images) or `git checkout` the previous commit (source), then:

```
docker compose up -d
```

`migrate` only ever applies migrations; it never reverses one. So the older API
meets the newer schema. That is usually fine when the upgrade added a column
the older code never reads, and not fine when it renamed or dropped one the
older code still does.

If the older API fails against the newer schema, put the data back too:
restore the backup taken before the upgrade, as described under
[Restoring](backup-restore-and-replication#restoring).

**Sealed secrets do not roll back.** An older build does not know the sealed
form. It reads a sealed value as not set, so a runner that needs it says it has
no credential. The way back is to enter the
secrets again on the older build, or to restore the backup taken before the
upgrade, which still holds them as the older build wrote them. See [Secrets are
sealed from this version](#secrets-are-sealed-from-this-version).

## What an upgrade drops

Hatch no longer carries the Gather, Photos, Quill and Storage apps, or the
house-automation half it started as. The migrations that remove them drop,
with everything in them:

- the four Postgres schemas `gather`, `photos`, `quill` and `storage`;
- the `ImmichBaseUrl` and `ImmichApiKey` rows in the site settings, which only
  Photos read;
- 21 tables: devices, their channels and camera connections (`Devices`,
  `DeviceChannels`, `CameraConnections`); zones (`Zones`, `ZoneConfigs`);
  readings and state history (`EnvironmentReadings`, `Measurements`,
  `StateChanges`); routines (`Routines`, `RoutineActions`); panels (`Panels`,
  `PanelItems`, `PanelControlBindings`); the family calendar (
  `CalendarAccounts`, `Calendars`, `CalendarEvents`); weather and air quality
  (`WeatherAlerts`, `AirQualitySamples`); and the command ledger (`Commands`,
  `ControlDecisions`, `ControlOverrides`);
- the site settings only those tables' features ever read: `Latitude`,
  `Longitude`, `WeatherEntity`, `ComfortToleranceF`, `DefaultComfortLowF`,
  `DefaultComfortHighF`, `OverrideBackoffMinutes`, `HomeAssistantHost`,
  `HomeAssistantPort`, `HomeAssistantToken`, `MediaLibraryBaseUrl`,
  `KioskWifiSsid`, `KioskWifiPassword`, `KioskWifiSecurityType`,
  `CalendarAgendaDays`, `WeatherAlertProvider`, `AirQualityProvider`,
  `WeatherAlertContact`, `AirQualityAlertThresholdAqi` and
  `HazardMaxSeverityAgeHours`.

An install that never ran those apps, or never used the home-automation half, has none
of this, and the migrations find nothing to drop. One that did loses their
data the moment `migrate` runs, and rolling the images back does not bring it
back: the older migration history is still there, but the tables are not. If
anything in them is worth keeping, dump it first with
[the by-hand `pg_dump`](backup-restore-and-replication#doing-it-by-hand-instead),
before you pull.

## Secrets are sealed from this version

Hatch seals the secrets it stores, under a key you set: `HATCH_SECRET_KEY`. An
install that already holds a Claude token, a Codex API key or a Grok Build API
key meets this on the way up. [The secret key](the-secret-key) is the page about
the key itself.

1. **Take the backup first.** It is the one copy that still holds your secrets
   as the older build wrote them, which is what [Rolling
   back](#rolling-back) needs.
2. **Upgrade as usual.** With no key set, nothing breaks. The stored secrets
   keep opening, a runner keeps getting its credential, and the API warns once
   at start: `HATCH_SECRET_KEY is not set, so secrets cannot be saved until one
   is set.`
3. **Saving a new secret is refused until a key is set.** The Settings page says
   *Secrets cannot be saved until HATCH_SECRET_KEY is set.* Making a key and
   where it goes is [Set the secret key](getting-started#set-the-secret-key).
4. **The first start with a key seals everything already stored.** Set the key
   and run `docker compose up -d`, then read the api's log:

   ```
   docker compose logs api
   ```

   It says, once:

   ```
   Resealed 2 stored secrets under key <id>; 0 could not be opened.
   ```

   `<id>` names the key and is not the key. A secret it could not open is left
   as it is, and has a line of its own naming its row. That is
   [a secret that cannot be opened](troubleshooting#the-settings-page-says-a-secret-cannot-be-opened),
   not a failed upgrade.

The reseal runs in the api when it serves, never in `migrate`, and runs on every
start: with everything already sealed it has nothing to do. If it fails, the
failure is logged, the API still starts, and the next start tries again.

**Take a backup after that start,** too. A dump taken before it holds the
secrets in their older form, which anyone with the file can read.

## Settings renamed from `Apps__*`

The install's public address and its Android asset links are Hatch's own
settings now. The `HATCH_PUBLIC_URL`, `HATCH_ANDROID_PACKAGE` and
`HATCH_ANDROID_CERT_FINGERPRINT` variables are unchanged, and `compose.yaml`
passes them on to the new names. If you set the settings by hand rather than
through those variables, rename them:

| Was | Is |
| --- | --- |
| `Apps__PublicBaseUrl` | `Hatch__PublicBaseUrl` |
| `Apps__AssetLinks__<n>__PackageName` | `Hatch__AssetLinks__<n>__PackageName` |
| `Apps__AssetLinks__<n>__Sha256CertFingerprints__<m>` | `Hatch__AssetLinks__<n>__Sha256CertFingerprints__<m>` |

The old names are read by nothing, so a value left under one is ignored.

The kiosk-era `/api/app-version` and `/api/apps/config` routes are gone; a
board never called either.

## The stock rows write the Specification

From this version, a stock [playbook](playbooks) row that writes a ticket's text
writes it in the [Specification](issues#description-and-specification) and leaves
the description as the person wrote it. A row that only reads that text calls it
the brief. The migration `RewordStockRowsForTheSpecification` changes the
prescribed text of each such row that still read as Hatch shipped it.

A row you edited keeps your own wording, which is what its sessions go on being
told. So does a row in a repository's `.hatch/playbooks.yaml`. To bring one on
the board up to date, open it on the Playbooks page, which shows your wording beside the prescribed text with the differences marked, and change
each "description" in yours:

- Where it says where a session writes (to write, open, lead, rewrite or trim
  it), say the Specification, and say the description stays as the person wrote
  it.
- Where it names what a session reads and works from, say the brief.

A verification row you gave a clause of your own, for ambitions added by hand
for instance, is one to check. The migration does not reword it.

A second migration, `RewordReflectionRowToReadTheSpecification`, rewords two
lines of the reflection row that the first one left. The row now reads an earlier
hypothesis from the issue's Specification, and files each hypothesis block as the
issue's text, which a key files as its Specification. A reflection row you edited
needs the same two lines changed:

- "read every one whose description carries a "## Hypothesis" block" becomes
  "whose Specification carries".
- "this in its description:", before the block a session files, becomes "this as
  the issue's text, which a key files as its Specification:".

A third, `RewordCloseoutRowToReadTheBrief`, rewords one line of the closeout row,
which now reads "each child - its brief". A closeout row you edited needs "its
description" changed to "its brief" on that one line.

## A key that changes a description is refused

From this version the API refuses a key that sends a changed `description` on an
issue edit. It answers 403 with one sentence, `changing an issue's description is a
person's call, not an agent's - a session writes "specification"`, and writes
nothing from that request. A person's edit goes through as it always has, and so
does a key's `specification`. The [issues page](issues#description-and-specification)
has the whole rule.

What you see is a session refused with that sentence, in the ticket's comments or
the run log, that then writes the Specification and carries on. It happens when a
row you edited, or a row in a repository's `.hatch/playbooks.yaml`, still tells a
session to write the description. The stock rows already say the Specification,
as the section above describes. To stop the refusal in a row of your own, change
each place where it says a session writes the "description" to say the
Specification, the same change the section above lists.

## Statement statistics

From this version `db` starts with `pg_stat_statements` loaded, so Postgres
keeps the numbers behind [Asking Postgres](troubleshooting#asking-postgres). A
new volume gets the extension on its own. A volume made before this version
needs it created once, after the `up -d` that starts the new `db`:

```
docker compose exec db psql -U user -d hatch -c "CREATE EXTENSION IF NOT EXISTS pg_stat_statements;"
```

In a checkout, `make db-shell` opens the same shell. The line is safe to run
twice. The migration does not run it, so a Postgres where Hatch's role may not
create extensions still migrates.

## The runner after an upgrade

Download the runner again from **Agents → Get the runner**. That page prints
`Built from` and the revision, which tells you whether the one on your `PATH` is
the one this board expects.

A loop running under Hatch's own supervisor restarts itself as a newer build
when its source changes ([Restarts](one-increment-and-the-loop#restarts)). The
container runner never does; a new build reaches it only through the commands
above.

A downloaded runner follows its board by itself. When the board is deployed on
a new build, the runner hears it on its next heartbeat, fetches that build from
the board, checks it, and comes back as it at the top of a pass, never while it
holds a ticket. The **Behind** badge goes with the old process. A runner that
was downloaded before this existed cannot do that yet: it needs one last manual
download, after which it keeps up on its own. A launcher at version 3 or more
also keeps its own file current, from the builds it keeps
([Getting it](the-runner#getting-it)), so the one on your `PATH` is not downloaded
again; a launcher at version 2 or less needs one last download to get that. A runner started with
`--no-restart` or `--once`, or one run from a checkout by `scripts/hatch.sh` or
`scripts\hatch.ps1`, never changes build this way.

A runner older than the build that hands a session the Specification reads the
`description` and nothing else, and works from it. The board hands that runner
the brief under `description` wherever a ticket has a Specification, so it
works from the Specification rather than the person's words. A runner on the new
build says so with `specification=true` on its work reads and is handed both
texts as they are. The older runner's prompt still says nothing of the
Specification, and it does not know to look for the person's description beside
it. A key that files now files its text as the Specification, so what an older
runner is handed is what Hatch wrote.

## A board left open across an upgrade

A tab opened before an upgrade keeps working. A read that lands while the old
copy is stopping - a refused connection, or a `502`, `503` or `504` - is asked
once more half a second later, so the page shows no error for a gap that short.
A write is never asked twice: one that was answered `503` may already have
landed.

Two files load only when they are first needed, the editor behind every markdown
box and the diagram drawer. A tab opened before the upgrade asks for the files it
was built with, and the new copy no longer has them. The tab then reloads itself,
once, and lands on the new copy. It does not reload where a box holds text you
have typed and not saved: it says "A newer Hatch is running" and leaves the
reload to you. It never reloads twice within a minute, so a rollout where a tab
meets both copies cannot loop it. A page that is merely behind the server is not
reloaded; the gear menu says so, and the choice is yours.

## Links an older `hatch` wrote

A pull request, a preemption comment or a `hatch work` read-out names an issue
as `<origin>/issues/AER-12`, with no `/apps/hatch` in front. A `hatch` binary
built before that change keeps writing the old `<origin>/apps/hatch/issues/AER-12`
form until its operator upgrades it. Nothing breaks meanwhile: the root answers
the old path with a permanent redirect to the same path at the root, and a pull
request whose first line still carries the old form is read the same way as the
new one, for the same key and instance.

## The old `/api/hatch` prefix

Every route moved from `/api/hatch/<name>` to `/api/<name>`. The old prefix
is still served, in place: a call to `/api/hatch/<name>` is answered exactly as
`/api/<name>` would answer it - same method, body, headers and query string, and
no redirect in between, so an API key travels with it. An API key, a script, or
a `hatch` binary built before the change keeps working through it; upgrade the
binary when convenient, and call `/api/<name>` from anything new.

The other direction does not work: a **new** `hatch` against a server that has
not been upgraded asks for `/api/<name>` and gets a `404`. Upgrade the server
first, then the binaries. A proxy that routes by the `/api/hatch` prefix needs
the same move.
