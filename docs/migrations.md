# Migrations

How a database change reaches a running Hatch without breaking the build that
is still serving it. This page holds the checks a pull request goes through
for that; each is a section below.

## The old build on the new schema

A deploy migrates the database, then replaces the pods one at a time, so for a
while the build that was serving is reading and writing a schema it was not
written for. A pull request whose migrations break that build fails its own
build, even when no single operation looks unsafe.

The `old-code` job in `.github/workflows/ci.yml` does it on every pull request
and on every push to the trunk. It is one of the `ci` job's `needs`, so a red
`old-code` is a red `CI`. `make old-code` runs the same script on a developer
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
