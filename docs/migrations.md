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
was written before the rule and is left as it is: no existing migration file is
edited. Never move the baseline forward to make a failure go away.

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
Those are on whoever writes the migration and whoever reviews it.
