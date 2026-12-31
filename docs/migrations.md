# Writing a migration

## Summary

A migration runs while the previous build is still serving. So **one release
only adds**.

- A migration may add a table, add a nullable column (or one with a default), widen
  a column, and build an index the safe way.
- A migration may not drop, rename or narrow anything the old build reads. That
  goes in a [contract step](../src/Hatch.Api/Modules/IModuleContractStep.cs),
  which runs later, once no copy still serving needs what it removes.
- Data a migration writes must be data the old build can read, and safe to
  write while the old build writes too.

`UnsafeMigrationTests`
([`src/Hatch.Api.Tests/Hatch/UnsafeMigrationTests.cs`](../src/Hatch.Api.Tests/Hatch/UnsafeMigrationTests.cs))
fails the build when a migration breaks the rule. It reads every migration's
`UpOperations` by reflection, so it needs no database. Its message names the
migration, the operation and this file.

## The baseline

Only migrations newer than `Baseline` in that test file are checked, by the
timestamp at the front of the id, compared ordinally. One value covers both
contexts (`AppDbContext` and `HatchContext`). Every migration at or before it
was written before the rule and is left as it is: no existing migration is
edited. That means the migration and not its
[Designer file](#the-designer-file-holds-no-model). Never move the baseline
forward to make a failure go away.

## The Designer file holds no model

`dotnet ef migrations add` writes two files for a migration and rewrites the
context's model snapshot. The second file, `<id>.Designer.cs`, would normally
hold a full copy of the model as it stood. Here it holds one line:

```csharp
modelBuilder.HasAnnotation("ProductVersion", "10.0.2");
```

Those copies were most of the source `Hatch.Api` compiled.
[`MigrationDesignTimeServices`](../src/Hatch.Api/Ef/MigrationDesignTimeServices.cs)
makes a new one short, so there is nothing to do by hand. The snapshot is still
written whole, and new migrations are compared with it. Keep the version line:
without it EF writes a needless type change into an `ALTER COLUMN`.

Entity Framework fills in from the model what an operation does not say. With no
model, a new migration says these two things itself:

- **Rows it writes name their column types.** `InsertData` takes `columnTypes:`,
  `UpdateData` takes `keyColumnTypes:` and `columnTypes:`, and `DeleteData`
  takes `keyColumnTypes:`. Without them EF cannot write the SQL.
- **A computed column whose SQL changes gets its indexes back by hand.** The
  provider drops the column and adds it again, and its indexes go with it. Write
  `CreateIndex` for each after the `AlterColumn`, marked
  [concurrent](#an-index-on-a-table-that-holds-rows). Without it the index is
  lost and nothing says so.

`MigrationDesignerTests`
([`src/Hatch.Api.Tests/Modules/MigrationDesignerTests.cs`](../src/Hatch.Api.Tests/Modules/MigrationDesignerTests.cs))
fails the build on a Designer file that holds a model or has lost its version,
and on either change above written without what it needs. Eight old migrations
keep their whole model, because they, or the rollback of the one after them,
read it. The test lists each with why. The list never grows.

### Undoing a migration that has not merged

`dotnet ef migrations remove` refuses here: it rebuilds the snapshot from the
Designer file before, so it would empty it. Instead, delete the migration's two
files and restore the context's snapshot:

```sh
git checkout -- <the context's *ModelSnapshot.cs>
```

If you have committed the migration, name the commit before it:
`git checkout <commit> -- <snapshot>`. The snapshot goes back to that point, so
add again any later migration it no longer knows about.

Rolling back an old migration (`dotnet ef database update <older id>`) writes
the same SQL it always did.

## Worked examples

Each is the wrong way, why it breaks, and the right way. "Old build" means the
copy still serving while `migrate` runs.

### Add a column

- **Wrong:** none. A nullable column is safe: the old build's inserts leave it
  null.
- **Right:** `AddColumn<string>(..., nullable: true)`.

### Add a column that must not be null

- **Wrong:** `AddColumn<string>(..., nullable: false)` with no default. The old
  build does not know the column, so every insert it makes fails.
- **Right:** give it a default, so the old build's inserts fill it in. EF writes
  `defaultValue: ""` for a required column; keep it, or use `defaultValueSql`.
  Or add it nullable now and make it required in a later release, once no old
  build is serving.

### Drop a column

- **Wrong:** `DropColumn`. The old build still selects it and fails on every
  query that touches the table.
- **Right, in two releases:**
  1. Release one stops using the column: it comes out of the entity, and the
     migration makes it nullable (`AlterColumn(..., nullable: true)`), so the old
     build and the new can both write rows.
  2. Release two (the next, or much later) ships an `IModuleContractStep`
     whose `Sql` drops it with `IF EXISTS`. `migrate` applies it once every
     copy serving carries it. See
     [Removing a column](../src/Hatch.Web/apps/hatch/docs/upgrading.md#removing-a-column).

### Rename a column

- **Wrong:** `RenameColumn`. The old build asks for the old name.
- **Right:** add the new column (nullable or with a default). In the same
  release the code writes both columns and reads the new one. Backfill the new
  one from the old in the migration, as a batched `UPDATE` that does not hold
  a lock on the whole table. A later release ships a contract step that drops
  the old column, the same as above.

### Drop or rename a table

- **Wrong:** `DropTable`, `RenameTable`, or moving it to another schema.
- **Right:** stop using the table in one release. A contract step drops it in a
  later one. To rename, create the new table, copy, switch the code over, and
  drop the old by a contract step.

### Change a column's type

- **Wrong:** `AlterColumn` to a different type. The old build reads and writes
  the old one. Only a widening is allowed: `varchar(n)` to `varchar(m)` with
  `m >= n` or to `text`, `smallint` to `integer` or `bigint`, `integer` to
  `bigint`.
- **Right:** add a new column of the new type, copy into it, write both, switch
  reads to the new one, and drop the old by a contract step.

### A new value in a column an older build parses

The test cannot see this. If a migration writes a new value into a column
(an enum name, a status string, a JSON shape) that an older build parses, the
old build throws on the row. Ship the code that reads the new value in one
release; write it in the next.

### An index on a table that holds rows

- **Wrong:** `CreateIndex` on an existing table. It blocks writes while it
  builds; `upgrading.md` records 39 seconds on `Issues`.
- **Right:** mark it concurrent, in the migration, with
  `.Annotation("Npgsql:CreatedConcurrently", true)` (or `IsCreatedConcurrently()`
  in the model). Npgsql 10.0.0 emits `CREATE INDEX CONCURRENTLY` for it, and
  `UnsafeMigrationTests` checks that spelling against the provider. An index on
  a table the same migration creates is fine.

Raw SQL (`migrationBuilder.Sql`) is read too, with comments and string literals
ignored. It refuses `DROP TABLE|COLUMN|SCHEMA`, `ALTER TABLE ... DROP` of
anything but a constraint or a `NOT NULL`, `RENAME` of anything but a
constraint or an index, `SET NOT NULL`, `ALTER COLUMN ... TYPE`,
`ADD COLUMN ... NOT NULL` with no `DEFAULT`, and `CREATE INDEX` without
`CONCURRENTLY`. `DROP INDEX|TRIGGER|FUNCTION|VIEW` pass.

## The escape hatch

A change the test cannot see is safe goes through `[SafeForOldBuilds("reason")]`
(`src/Hatch.Api/Modules/SafeForOldBuildsAttribute.cs`), on the migration's own
`partial class` in the file you edit, not the Designer file. A blank reason is
itself a failure. The test prints every use as `id: reason`.

The reason must show that the old build keeps working across the change, not
that the change is small. Good reasons: "the table was created in the
previous migration of this release and no build has read it", "no build before
this one has a column of that name". "Quick fix" and "tested locally" are not.

## What the test does not refuse

On purpose: adding a check constraint, a foreign key or a unique index to rows
that already exist (an old build can write a row that violates it), and dropping
constraints. It cannot tell a data change that breaks the old build (an
`UPDATE` or `INSERT` writing a value it cannot parse) from one that does not.
Those are on whoever writes the migration and whoever reviews it. The
[migration-safety job](#the-old-build-on-the-new-schema) below catches some of them by
running the old build against the migrated database.

## The old build on the new schema

A deploy migrates the database, then replaces the pods one at a time, so for a
while the build that was serving is reading and writing a schema it was not
written for. A pull request whose migrations break that build fails its own
build, even when no single operation looks unsafe.

The `migration-safety` job in `.github/workflows/ci.yml` does it on every push to
the trunk, and on a pull request that changes a migration, a contract step, the
check itself or CI (`.github/ci-scope.sh` says which). Code can also start saving
a value the old build cannot read with no migration at all; that is caught on the
trunk, after the merge, so run `make old-code` yourself for such a change. The
job is one of the `ci` job's `needs`, so a red `migration-safety` is a red
`CI`, and a skip the scope called for still passes. `make old-code` runs the same script on a developer
machine: [`scripts/old-code-check.cs`](../scripts/old-code-check.cs).

What it catches that an operation check cannot: a new value an older reader
cannot parse, a default that means something else to old code, a column the old
code still selects, a backfill that cannot cope with a row the old build wrote.

### What it does, and in which order

1. **Finds the old build.** The merge base of the branch and `origin/main`. On
   a push to the trunk the merge base is the commit itself, so it uses the
   previous trunk tip (the first parent of the merge commit): a green trunk
   then means the merge was safe, not that the trunk agrees with itself.
   `--base <rev>` names another.
2. **Builds both.** The old build in a throwaway `git worktree`, the new build
   from the working tree, uncommitted edits included. Both are published with
   the bundle builds skipped, so neither needs node.
3. **Makes two scratch databases**, a `hatch` and a `quartz`, named off the
   database in `HATCH_TEST_DATABASE_URL` with the process id, and drops them
   when it is done. Nothing else on that server is touched.
4. **Runs, in this order:**
   1. the old build migrates the empty database;
   2. the old build's API files a project, an issue and a comment;
   3. the new build migrates that database, so its backfills run over real rows
      rather than an empty schema;
   4. the old build's API runs a person's session on the new schema: it reads
      the board, the issue, its comments and a search, then comments, files a
      second issue and moves it;
   5. the new build's API reads what the old build filed, and the issue and
      comment must come back with the title and body that were filed.

   The order is the point. Starting the old build on a schema nobody has
   written to proves little, and migrating before there are any rows would let
   a backfill pass by having nothing to fill.
5. **Reports.** Every request that failed, then exit 1.

Only a **5xx, a timeout or a dropped connection** fails. A 4xx is a refusal
the build chose to make, and a gate refusing the move of a fresh issue is not
the schema's doing; the script logs it and carries on. If the old build cannot
start on the new schema at all, that is a failure too, with the last lines of
its log.

If the old build itself cannot migrate or file its first rows, the script says
"the trunk's own build is broken" and stops: the branch was not tried, and the
trunk's own checks say what is wrong.

### Running it

```
make db
make old-code
```

`make db` starts the compose Postgres; `make old-code` points the script at it
with the same `HATCH_TEST_DATABASE_URL` as `make test-api-db`. The first run
builds two copies of the API and takes a few minutes. Git history back to the
merge base must be present: `git fetch origin` first in a shallow clone. To run
the script by hand against a Postgres of your own:

```
HATCH_TEST_DATABASE_URL="Host=...;Database=...;Username=...;Password=..." dotnet run ./scripts/old-code-check.cs
```

### What a failure prints

```
FAILED: 1 request(s) the old build could not serve on the new schema, or the new build could not read back:
  old build: GET /api/issues/OLDCK-1 -> 500: {"title":"An unhandled exception ..."}

The old build's last log lines:
  ...
```

Each line names the build (`old build` or `new build`), the method, the path,
the status (or `timeout` / `dropped`) and the first 300 characters of the body.
Then the old build's last 20 log lines, where the exception names the column or
value it could not read. The fix is the usual one for a deploy that must be
safe in both directions: split the change, so the new schema keeps what the old
build reads until a later pull request, after the old build is gone, removes it.

### Notes

- The job's Postgres is the `api` job's: `postgres:18`, pulled anonymously, so
  the Docker Hub rate limit (known failure #30) can fail it before any check
  runs. Re-run the job.
- It adds nothing to `.hatch/dependencies.json`: the script is a single-file C#
  app, and Npgsql is a package the build already restores.
