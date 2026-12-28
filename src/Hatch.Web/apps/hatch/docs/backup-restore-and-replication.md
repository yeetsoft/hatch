---
title: Backup, restore and replication
section: Deploying and operating
order: 50
summary: Where a Hatch keeps its data, how to dump it every night and restore it, and what replication means for it.
---

Everything Hatch knows is in Postgres. Hatch takes a dump of it itself, once
when it starts and once a day after; restoring it, and replication, both stay
what they already were.

## Where the data is

Everything Hatch knows — every issue, comment, event and playbook — is in
Postgres, inside a named volume called `hatch-local_pgdata`. Nothing lives in
the images and nothing lives in a file on your desktop, which is the whole
reason `down` is safe and `down -v` is not.

There are two databases in that volume. **`hatch`** holds the data: issues,
comments, events, playbooks, people and keys. **`quartz`** is the scheduler's
store. The db image creates it (`containers/hatch-db/pginit.sql`) and the API
re-registers every job at each start (`Jobs/_Init.cs`, `WireUpJobs`), so it is
rebuilt rather than backed up, and a backup that leaves it out has left out
nothing you would miss.

The container runner's `workspace` volume is not data and is not part of this:
it is clones of public history, reproducible from the remotes the board
already names, and losing it costs a re-clone rather than anything a backup
needs to answer for.

## How Hatch backs it up

The api runs the dump itself: once when it starts, and again every 24 hours
after, with no fixed hour of the day. Each run writes a file named
`hatch-<UTC timestamp>.sql` — `hatch-20270115T030000Z.sql`, say — into the
folder named by [`HATCH_BACKUP_DIR`](environment-variables).

It is a `pg_dump` and not a copy of the volume, because a file-level copy of a
database directory that is being written to has no consistency guarantee, so
what you would be keeping is a file that restores *sometimes*. Ask Postgres for
the dump instead: the stack stays up, and what comes back is a text file you
can read. It is a board's worth of history in well under a megabyte.

Hatch keeps roughly the last two weeks. A copy goes only once it is older than
`Hatch__BackupKeepDays` (14 by default) *and* that many newer copies remain, so
a long outage still ends with that many copies, not one. Nothing but Hatch's
own exactly-named files in that folder is ever touched, so the folder can hold
other things.

The [Settings](/settings) page's Backups card shows the last
successful backup, the copies kept and a *Back up now* button, and the
attention panel raises a hand on a backup that failed or has gone stale.

Unset `HATCH_BACKUP_DIR` and Hatch takes no backups: nothing is written
anywhere. A copy somewhere other than this machine is yours to arrange.

## The key and the backups

Hatch seals the secrets it stores under [the secret key](the-secret-key), and
the dump holds them as they are stored. Three things follow.

- **A dump holds only sealed values once the reseal has run.** The reseal is the
  first start with a key set: it rewrites every stored secret as `v2:<key id>.…`,
  which is unreadable without the key. A dump taken **before** that start holds
  the older form, which is only obfuscated, and anyone with the file can read
  it. After the first start with a key, take a fresh dump, and delete the older
  ones you do not need. [Upgrading](upgrading#secrets-are-sealed-from-this-version)
  has that start.
- **Restoring onto another install needs the same key.** Set `HATCH_SECRET_KEY`
  to the key the dump was taken under before the restored Hatch starts. Without
  it the board still opens and every issue is there, but each secret says *This
  is saved, but it cannot be opened* until you enter it again. A dump taken
  before a rotation, and not since, needs the older key as
  `HATCH_PREVIOUS_SECRET_KEY` as well: see [changing the
  key](the-secret-key#changing-the-key).
- **Back the key up apart from the dumps.** Not in the folder `HATCH_BACKUP_DIR`
  names, not in the place the dumps are copied to, and not in the database. A
  key kept beside the dump it opens is no protection, and a dump without its key
  restores everything but the secrets.

## Restoring

Restoring is the same in reverse, with the API stopped for the length of it —
the dump drops every table before it recreates them, and an API holding
connections to those tables is an API answering a page out of a schema that is
being replaced underneath it.

macOS / Linux:

```
docker compose stop api
docker compose exec -T db psql -U user -d hatch -v ON_ERROR_STOP=1 < hatch-backup.sql
docker compose start api
```

PowerShell, which has no `<` input redirection at all:

```
docker compose stop api
Get-Content hatch-backup.sql | docker compose exec -T db psql -U user -d hatch -v ON_ERROR_STOP=1
docker compose start api
```

`ON_ERROR_STOP=1` is what turns a half-restore into a refusal. Without it
`psql` reports each failure and carries on to the next statement, and you find
out which half arrived by using the board.

The backup line's `>` works in either shell, as long as the PowerShell is 7 or
newer — 5.1 writes UTF-16 there, which `psql` will not read back.

Onto an install other than the one the dump came from, set the secret key
first. See [the key and the backups](#the-key-and-the-backups).

## Doing it by hand instead

If the api cannot reach a folder on the host, you can still take the dump
yourself. It is one command, run from the directory that holds `compose.yaml`,
and the stack stays up:

```
docker compose exec -T db pg_dump -U user --clean --if-exists hatch > hatch-backup.sql
```

To have it taken every night, schedule that same line, writing a file named for
the day. These keep the files in `hatch-backups` in your home directory,
outside the checkout, so no commit can pick them up; create that directory
first.

macOS / Linux — `crontab -e`, and add this line, with the path to your checkout
in place of `<the checkout>`. Cron treats a bare `%` as a newline, which is why
the date format escapes it:

```
0 3 * * * cd <the checkout> && docker compose exec -T db pg_dump -U user --clean --if-exists hatch > $HOME/hatch-backups/hatch-$(date +\%F).sql
```

Windows — from a PowerShell 7 prompt, register a task that runs `pwsh` in the
checkout. It has to be 7, for the reason given under [Restoring](#restoring):
the task's own `pwsh` is the one that writes the file. The single quotes keep
the date from being worked out now, when the task is registered, instead of
each night:

```
$run = '-NoProfile -Command "docker compose exec -T db pg_dump -U user --clean --if-exists hatch > $HOME\hatch-backups\hatch-$(Get-Date -Format yyyy-MM-dd).sql"'
$action = New-ScheduledTaskAction -Execute pwsh -Argument $run -WorkingDirectory '<the checkout>'
Register-ScheduledTask -TaskName 'Hatch backup' -Action $action -Trigger (New-ScheduledTaskTrigger -Daily -At 3am)
```

Run each line once by hand before you trust it — the `docker compose` line on
its own from the checkout, then the task itself (`Start-ScheduledTask -TaskName
'Hatch backup'` on Windows) — and look for the file. A schedule that has never
run has not been shown to work.

## Replication

A **streaming replica** is a second Postgres that follows the first. It is a
failover target, not a backup: a delete replicates as faithfully as everything
else, so the night a bad query empties a table is the night both copies are
empty. Keep the dump either way.

A **managed Postgres with point-in-time recovery** covers what the dump cannot:
rewinding to a minute before the mistake rather than to last night. Which
provider, and how it is billed, is not something Hatch has a view on.

Hatch need not know it is replicated. To point it at either, set
`ConnectionStrings__Hatch` and `ConnectionStrings__Quartz` on **both** `migrate`
and `api` — in a `compose.override.yaml` `environment:` block, or from a cluster
Secret ([what the API reads](deployment-overview#what-the-api-reads) has the
variables, and [Kubernetes](kubernetes), the cluster side):

```
services:
  migrate:
    environment:
      ConnectionStrings__Hatch: <connection string for the hatch database>
      ConnectionStrings__Quartz: <connection string for the quartz database>
  api:
    environment:
      ConnectionStrings__Hatch: <connection string for the hatch database>
      ConnectionStrings__Quartz: <connection string for the quartz database>
```

Create the `quartz` database and its tables there first: the db image does it
for the bundled Postgres, and nothing does it for yours. The part of
`pginit.sql` after `\c quartz` is the script, and it is safe to run twice. On a
database made by an older copy of it, `migrate` adds the columns that are
missing, given a role that owns the tables; where it cannot, it says so, and
`src/Hatch.Api/Ef/quartz-columns.sql` adds them by hand. The
compose `db` service still starts, because `migrate` waits on it, but holds
nothing you care about once the connection strings point elsewhere.

## A restore drill

A dump you have never restored is a hope. Restore it into a scratch database in
the same db container, count the same table in both, and throw the scratch one
away. The live `hatch` database is not touched.

macOS / Linux:

```
docker compose exec db createdb -U user hatch_drill
docker compose exec -T db psql -U user -d hatch_drill -v ON_ERROR_STOP=1 < hatch-backup.sql
docker compose exec db psql -U user -d hatch_drill -c 'SELECT count(*) FROM "hatch"."Issues"'
docker compose exec db psql -U user -d hatch -c 'SELECT count(*) FROM "hatch"."Issues"'
docker compose exec db dropdb -U user hatch_drill
```

PowerShell, where the restore needs `Get-Content` and the query goes in on
standard input, so no shell has to pass its double quotes through to a native
command:

```
docker compose exec db createdb -U user hatch_drill
Get-Content hatch-backup.sql | docker compose exec -T db psql -U user -d hatch_drill -v ON_ERROR_STOP=1
'SELECT count(*) FROM "hatch"."Issues"' | docker compose exec -T db psql -U user -d hatch_drill
'SELECT count(*) FROM "hatch"."Issues"' | docker compose exec -T db psql -U user -d hatch
docker compose exec db dropdb -U user hatch_drill
```

The table is quoted because the schema and the table are both case-sensitive
names: `"hatch"."Issues"`. The two counts should match, give or take whatever was
written since the dump. Run the drill once the nightly line is set up, and
again after any change to the stack.

**A count proves the dump restores, not that its secrets will open.** Those open
only under the key they were sealed with, so check that too, before you run the
`dropdb` line. Each stored secret begins `v2:` and the key's id, and the
api's log names the id of the key it is running with.

macOS / Linux:

```
docker compose exec db psql -U user -d hatch_drill -c 'SELECT "Key", split_part("Value", $$.$$, 1) FROM "SiteSettings" WHERE "Value" LIKE $$v2:%$$'
docker compose logs api
```

PowerShell:

```
'SELECT "Key", split_part("Value", $$.$$, 1) FROM "SiteSettings" WHERE "Value" LIKE $$v2:%$$' | docker compose exec -T db psql -U user -d hatch_drill
docker compose logs api
```

The first prints rows such as `ClaudeSubscriptionToken | v2:a1b2c3d4`. In the
log, find `Resealed … stored secrets under key a1b2c3d4`. If the id after `v2:`
is the id in the log, the key you hold is the one these were sealed under. If it
is not, the key is wrong, and a Hatch restored from this dump would show each
secret as unable to be opened, and log `It names key <id>` for it: that id is the
one to look for in your copies. The last proof is to start a Hatch on the restored
database with the key and read its Settings page, which says each secret is set.
