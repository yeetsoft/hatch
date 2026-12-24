---
title: Kubernetes
section: Deploying and operating
order: 30
summary: What the API expects of a cluster, since no manifests, chart or Helm values ship with Hatch.
---

No manifests, chart or Helm values ship with Hatch. This page is what the
API expects of a cluster, and what an operator writes.

## What the API expects

- **A Postgres with two databases,** reached by `ConnectionStrings__Hatch`
  and `ConnectionStrings__Quartz` ([What the API
  reads](deployment-overview#what-the-api-reads) carries both rows).
  - The migration creates `hatch`'s schema. Nothing in the API creates
    Quartz's tables.
  - So on any Postgres but the `hatch-db` image, create the `quartz`
    database and run the part of `containers/hatch-db/pginit.sql` after its
    `\c quartz` line (line 11).
  - The migration does add any column those tables are missing after an
    upgrade. For that the Job needs `ConnectionStrings__Quartz`, with a role
    that owns the tables. Otherwise it logs a warning and goes on, and you
    run `src/Hatch.Api/Ef/quartz-columns.sql` on the `quartz` database
    yourself ([Upgrading](upgrading#reading-its-log)).
  - For a managed Postgres instead of one you run yourself, see [Backup,
    restore and replication](backup-restore-and-replication).
  - Size it for the pools the API opens: [Sizing
    Postgres](deployment-overview#sizing-postgres).
  - Turn on statement statistics, so you can ask which statements cost the
    database the most. Add `pg_stat_statements` to the server's
    `shared_preload_libraries` and restart it, then run `CREATE EXTENSION IF
    NOT EXISTS pg_stat_statements;` in the `hatch` database. The migration
    does not create it, so a role that may not create extensions still
    migrates. The four queries under [Asking
    Postgres](troubleshooting#asking-postgres) then apply as written.
  - To have Hatch back itself up, mount a volume into the pod and set
    `Hatch__BackupPath` to where it is mounted; or use your own Postgres
    backups and leave it unset ([Backup, restore and
    replication](backup-restore-and-replication)).
- **The migration before every rollout.** The same image with
  `HATCH_MIGRATE=1`, run to completion before any `api` pod starts, on every
  deploy (`Program.cs:272-322`). It migrates, logs, and exits `0`.
  - It needs the same `Auth__*` settings as the pods, because it is where
    the first-admin line is logged.
  - A pod started before the migration finishes does not crash. It stays up,
    answers `503` on `/health/ready` and `200` on `/health/live`, and takes
    no traffic until the Job has applied every migration the build carries
    (see Probes below).
- **Probes.**
  - Liveness is `GET /health/live`. It has no checks, so it is up whenever
    the process is, and it stays up while the pod stops.
  - Readiness is `GET /health/ready`: the `hatch` database is reachable
    (`Common/DatabaseHealthCheck.cs`, with the `ready` tag), and the process
    is not stopping (`Common/ShuttingDownHealthCheck.cs`), and this build's
    EF Core migrations are applied in every context (`Common/MigrationHealthCheck.cs`).
    Quartz's database is not checked.
  - **A copy waits for its migration.** Until the `hatch` database holds every
    migration the build carries, `/health/ready` answers `503` and names what
    is missing. A database ahead of the build is still ready: that is the old
    copy during a rollout. A destructive contract step is not a migration and
    does not hold readiness, since it waits for the old copies to leave and
    holding for it would deadlock the rollout. `/health/live` stays `200`, so
    the pod waits and is not restarted.
  - Both stay open with the wall up (`Services/Auth/AuthGate.cs`).
  - They are split so a database blip takes a pod out of the Service
    without restarting it.
  - The image has no `HEALTHCHECK`.
  - **Starting.** The API listens only after both databases answer and its
    own background services have started, so readiness cannot answer 200
    early. On an empty scratch board the process took 9 to 11 seconds from
    launch to the first `200` (three runs). It waits up to two minutes for a
    database that is not up yet, so size the start-up probe for that, not for
    the 10 seconds. Point it at `/health/live`, not `/health/ready`: readiness
    now also waits for the migrate step, and that wait is unrelated to the
    database wait the probe covers and has no upper bound. A startup probe on readiness would restart a pod
    that is only waiting. Live answers `200` once the process is listening,
    then readiness takes over to gate traffic for as long as migration takes:

    ```yaml
    startupProbe:
      httpGet: { path: /health/live, port: 8080 }
      periodSeconds: 5
      failureThreshold: 30   # 150 s: the two-minute database wait, and the start
    ```

  - **Stopping.** When the pod gets `SIGTERM`, `/health/ready` answers `503`
    at once and `/health/live` keeps answering `200`. The API then stops
    listening in the same step and finishes the requests it already holds,
    for at most **150 seconds** (`Common/ApiShutdown.cs`): the two-minute cap
    on a backup run on demand, plus the 30 seconds a report print is allowed.
    It is a constant, not a setting; the lever is the pod's grace period. The
    chat listener (5 seconds) and Quartz (which does not wait for running
    jobs) stop inside that and do not add to it.
  - **The wait before the stop is yours.** The API cannot wait before it
    stops listening: readiness and the closed port arrive together, and a
    request the Service still sends in between is refused. A `preStop` sleep
    holds the `SIGTERM` back until the Service has stopped sending. Start from
    10 seconds; it has to cover how long your Ingress or Service takes to drop
    an endpoint, which is a figure of your cluster's, not this repository's.
    In a local run, two copies behind a forwarder that polled readiness every
    100 ms, with one copy drained, held for 0.2 seconds, stopped and replaced,
    lost none of 399 requests. The copy took 0.3 seconds to stop when idle.
  - Grace is the sum: `terminationGracePeriodSeconds` = `preStop` + 150 +
    20 seconds of headroom, which is **180** with a 10 second `preStop`. A
    grace shorter than that has the kubelet kill a request the API was still
    finishing.

    ```yaml
    terminationGracePeriodSeconds: 180
    lifecycle:
      preStop:
        sleep: { seconds: 10 }
    ```
- **Port 8080, plain http,** with TLS at the Ingress. See [Behind a reverse
  proxy](the-wall-off-on-and-required#behind-a-reverse-proxy).
- **Configuration through environment.**
  - Every key on [What the API reads](deployment-overview#what-the-api-reads).
  - `DOTNET_ENVIRONMENT` set to anything but `Development`, which writes
    JSON log lines to stdout.
  - The secrets from a Secret, the secret key among them: see
    [The secret key](#the-secret-key).
  - `.env.json` is optional, and a board needs nothing in it.
- **One origin** serving `/`, `/auth/`, `/api/*`,
  `/.well-known/assetlinks.json` and `/health/*`: one Ingress host to one
  Service.
- **One copy in steady state, two for the length of a rollout.** A rolling
  update starts the new copy before the old one leaves, so for a minute two
  copies share one database. Several replicas running at once in steady
  state stay out of scope; this is about that minute's overlap of two, not
  a fleet. What a copy holds and what two copies at once do to it:
  - **Quartz.** Each copy generates its own scheduler instance id at start
    (`Jobs/QuartzInstanceId.cs`), so each has its own row in
    `qrtz_scheduler_state` and a firing runs on one copy, never two. The old
    copy can pick up a job only the new build has, and sets its trigger to
    `ERROR`. Every 30 seconds each copy resets the `ERROR` triggers of the
    jobs it can load (`Jobs/StuckTriggerReset.cs`).
  - **The sign-in rate limiter** (`Program.cs:198-225`) is per process, so a
    client gets up to twice the budget during the overlap. Safe: the budget
    is generous against a single-use, time-limited code, and the Warning
    logged on every refused redemption is the detector, not the limiter.
  - **The board version** behind the sharing of `GET /work/review` and the
    trains, and of the one tree and one load that the board, its health strip,
    the attention panel and the work queue read (`BoardVersion.cs`,
    `ReviewShare.cs`): it keeps two counters, and a write through the other
    copy moves neither, so it is seen within `Hatch__ReviewShareSeconds` (5
    seconds by default; `0` turns the sharing off). A claim is not a write
    either counter sees, on any copy, so the work-in-progress meter and the
    holds a claim puts on its relatives may trail a take by that long; a take
    itself reads fresh.
  - **The Slack listener, the goose sweep, chat send and the secret
    reseal** each take a Postgres advisory lock before doing their work
    (`ChatListenService.cs`, `Modules/Hatch/Goose.cs`, `SecretReseal.cs`):
    the copy that does not hold the lock retries on its own interval, and a
    stopped copy's session frees it.
  - **`SecretKeyWarning`** logs its warning once per copy at start, so two
    lines rather than one.
  - **What a copy keeps in memory for a time** - site settings (30
    seconds), column normals and wait history, the Flux reader (30
    seconds) - lags the other copy's write by that long.
  - **Per-process only, and never meant to be shared:** `BackupStatus` (the
    copy that did not run the backup says none yet until its own next
    look), `RequestTable` and `ProcessPressure` (each copy reports itself),
    and the revision-log throttle (`Common/HatchRevisionMiddleware.cs:74`,
    at most one line per five minutes per copy).
  - **Not used at all:** DataProtection keys, cookies, sessions.

  The database pool defaults are sized for one copy in steady state - a
  rollout's overlap of two divides them: [Sizing
  Postgres](deployment-overview#sizing-postgres).
- **The pod's CPU and memory limits.** The API reports whether it is held
  back by either, and how to tell which: [Sizing the
  API](deployment-overview#sizing-the-api).

## The secret key

Hatch seals the secrets it stores under a key. In a cluster the key comes from a
Secret, like the rest of the configuration.

- **`Hatch__SecretKey`:** base64 of exactly 32 bytes (`openssl rand -base64 32`).
  Put it in the Secret and read it into the environment of the **api
  Deployment**.
- **`Hatch__PreviousSecretKey`, beside it, during a rotation only.** It opens
  what the old key sealed and seals nothing. Take it out once the log says `0
  could not be opened`: [Changing the key](the-secret-key#changing-the-key)
  has the steps.
- **Not the migration Job.** It never opens a secret, so it needs neither key.
- **Left unset,** the API starts, warns once, and cannot save a secret. A
  value that is set and is not such a key stops the pod at start, with a message
  that names the variable and does not print the value. A Secret edited under a
  running pod changes nothing until the pod is rolled.
- **Keep a copy of the key outside the cluster,** apart from the database and
  its backups. See [The secret key](the-secret-key#losing-the-key).

## Reading Flux, optionally

Only a cluster that runs Flux has anything to read here, and the API runs
without it.

- **What it reads.** In a cluster (`KUBERNETES_SERVICE_HOST` set), the API
  lists Flux `GitRepository` (`source.toolkit.fluxcd.io/v1`) and
  `Kustomization` (`kustomize.toolkit.fluxcd.io/v1`) objects in
  `flux-system` (`Services/FluxRevisionReader.cs:41,144-145`).
  - It uses its own service account's token.
  - It reads at most every 30 seconds (`FluxRevisionReader.cs:42`).
- **The shape.** Each GitRepository carries its name, branch and sha. Under
  it sit the Kustomizations that point at it by `spec.sourceRef.name`, each
  with its name, the sha it last applied, and Ready: true, false, or null
  when Flux does not say (`Models/HatchRevision/ClusterRevisions.cs`).
- **Where it goes.** What each object last applied comes back in the
  `cluster` field of `GET /api/hatch-revision`. That field goes to signed-in
  callers, or to everyone with the wall off
  (`Controllers/HatchRevisionController.cs:51-52`).
- **Which pods are serving** is a separate read, `GET /api/serving-builds`, an
  admin's alone. Each pod writes a row as it starts, beats every 30 seconds
  and records a clean stop, so a pod that is killed drops out two minutes
  after its last beat. It does not use the cluster's Flux objects.
- **No screen in the Hatch app draws it today.** The `cluster` field is
  typed `unknown` (`src/Hatch.Web/apps/hatch/src/types.ts:2061-2070`). Read
  it from the API.
- **The RBAC it wants.** A Role in `flux-system` with `get` and `list` on
  `gitrepositories` and `kustomizations`, bound to the API's service
  account. The code only lists; the comment at
  `FluxRevisionReader.cs:30-32` asks for both.
- **Without it,** the field says the cluster's Flux resources could not be
  read, and the API logs a Warning (`FluxRevisionReader.cs:154-155`). Two
  other cases say so in the same field:
  - Outside a cluster it says it is not running in a Kubernetes cluster,
    with no log (`FluxRevisionReader.cs:64-70`).
  - When the client cannot be built from the service-account files, it says
    it could not read the cluster's service-account credentials, with a
    Warning (`FluxRevisionReader.cs:76-79`).

  Nothing else breaks.

## Rolling out with no gap

What to set so a rollout hands traffic from the old copy to the new one with
no failed request, gathered from [What the API expects](#what-the-api-expects)
above - each subsection links back to the bullet that carries the reasoning
rather than repeat it. [Proving it](#proving-it) below is how to check your
own cluster does this, with the same probe this page's figures came from.

### Strategy

A new copy ready before the old one leaves, never the other way round: see
[one copy in steady state, two for a rollout](#what-the-api-expects).

```yaml
strategy:
  type: RollingUpdate
  rollingUpdate:
    maxSurge: 1
    maxUnavailable: 0
```

### Probes

Startup, readiness and liveness, from [What the API
expects](#what-the-api-expects)'s own probes bullet:

```yaml
startupProbe:
  httpGet: { path: /health/live, port: 8080 }
  periodSeconds: 5
  failureThreshold: 30   # 150 s: the two-minute database wait, and the start
readinessProbe:
  httpGet: { path: /health/ready, port: 8080 }
livenessProbe:
  httpGet: { path: /health/live, port: 8080 }
```

9 to 11 seconds to the first `200` on an empty board (three runs); not
measured on a big one.

A new copy waits for its migration. Readiness answers `503` until the
database holds every migration the build carries, so with `maxUnavailable: 0`
the old copies stay until the migrate Job has run, however long that takes.
The startup probe is on `/health/live` so that wait does not restart the pod.

### Stop

The `preStop` sleep and the grace period, from [the wait before the stop is
yours](#what-the-api-expects) and the sum beside it:

```yaml
terminationGracePeriodSeconds: 180
lifecycle:
  preStop:
    sleep: { seconds: 10 }
```

`terminationGracePeriodSeconds` is `preStop` + 150 + 20 seconds of headroom.
The 10 second `preStop` is a starting figure, not one measured on a cluster;
it has to cover how long your own Ingress or Service takes to drop an
endpoint.

### Migrate Job before the rollout

See [the migration before every rollout](#what-the-api-expects). The gate is
the copy's own readiness, not your deploy tool's ordering: a Helm hook or a
Flux `dependsOn` may order the two and still not hold a new copy back. The
trap is an image tag filled in from a ConfigMap, or anything else that is not
carried in the Git source the Kustomization reads. When the tag moves, that
source's revision does not, so the app's `dependsOn` on the migrate
Kustomization is already met, and each applies the new tag on its own interval,
in either order. Readiness catches it: the new copy answers `503` until the
migration has run. Putting the tag in the Git source is the other fix, and each
cluster's call. A destructive contract step - dropping or renaming a column - holds until every
copy still serving carries it, so a `migrate` log that says a step is waiting
during a rollout is the design, not a hang: see [Removing a
column](upgrading#removing-a-column) and [Reading its
log](upgrading#reading-its-log).

### Connection sum for two copies

Two copies for the length of the rollout double the pools: `2 x (30 + 10) =
80` of the `97` [Sizing Postgres](deployment-overview#sizing-postgres) leaves
for one. Size against that figure; do not recompute it differently.

### Proving it

From outside the cluster, against the Ingress host, run
`scripts/rollout-probe.sh` against `https://<your-host>` while a rollout is
running:

```
scripts/rollout-probe.sh https://<your-host>
```

It asks the front page, `/api/hatch-revision` and the board's own JS bundle
once a second and prints every answer that is not `2xx`, with a final count
when you stop it. A clean rollout prints nothing while it runs and ends
`sent N, failed 0`. On a stock board that is all it asks. With the wall up,
`/` answers `401` or `302` to a caller who has not signed in. The probe counts
that as Hatch answering when the refusal carries a `Hatch-Revision` header, as
Hatch's own refusal does, and on `/` only. It cannot read the board's bundle
from `/`, so it reads the bundle from the sign-in shell at `/auth/`, which the
wall lets through, and asks for that. If it finds none it prints one line
saying it skips the asset, and runs. A refused connection, a timeout, a `5xx`,
or a `401` or `302` with no `Hatch-Revision` still fails, and the probe sends
no key.

## The objects you would write

One line each: what it is for, and which part above it carries.

- **A Secret:** the Google client secret, the connection strings and the
  secret key. See [What the API expects](#what-the-api-expects),
  configuration through environment, and [The secret key](#the-secret-key).
- **A ServiceAccount.** The Pod runs as it. Add the Role and RoleBinding
  from [Reading Flux, optionally](#reading-flux-optionally) only if you want
  that read.
- **The migration Job,** or whatever your deploy tool runs before a
  rollout: a Helm pre-upgrade hook, or a Flux Kustomization the app depends
  on. See the migration before every rollout, above.
- **A Deployment:** one replica in steady state, two for the length of a
  rollout, the two probes, and the environment from the Secret. See one
  copy in steady state, two for a rollout, probes and configuration
  through environment, above, and the rollout settings: see [Rolling out
  with no gap](#rolling-out-with-no-gap).
- **A Service** on port 8080. See port 8080, above.
- **An Ingress:** one host, TLS, every path to the one Service. Optionally a
  forward-auth middleware: see [Forward
  auth](the-wall-off-on-and-required#forward-auth). See one origin, above.
- **The Postgres,** or a managed one. See a Postgres with two databases,
  above.

The image is `ghcr.io/<owner>/hatch-api`, pinned by a sha tag. See
[Building it or pulling it](deployment-overview#building-it-or-pulling-it).
