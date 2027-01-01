---
title: API reference
section: Reference
order: 30
summary: Every route under /api, grouped by resource, with who may call it and what it answers.
---

Every route Hatch answers lives under `/api`, JSON in and JSON out. This
page groups them by resource: the board's own resources first, then the
loop's ([`cli-reference`](cli-reference) is the easier way to make most of
these calls; this page is for the ones it has no verb for).

## How to call it

A person's browser carries a session cookie; a program sends `Authorization:
Bearer hatch_ak_…`. [People, roles and keys](people-roles-and-keys) covers
minting a key and what a key reaches - this page only says, route by
route, who may call it.

**Issue routes take the display key** - `/issues/{key}`, case-insensitively,
never a database id. Project and column routes take an int id -
`/projects/{id}`, `/statuses/{id}`. A person id is a guid -
`/projects/{id}/members/{personId}`.

```
hatch api GET /api/issues?statusId=2
```

[`cli-reference`](cli-reference) has `hatch api` in full.

**A turn of a conversation** sends one more header, `Hatch-Conversation: <id>`, which
`hatch` adds from `HATCH_CONVERSATION`. The board keeps it only where that
conversation's runner key is the calling key; any other value (another key's
conversation, an unknown id, no key at all) is dropped and the call goes through
unstamped, never refused. Each event the call writes then carries the conversation
and its person, and the history reads `For`, the person's name, beside `Actor`:
*Nimbus, for Ada*. With the wall off there is no person and no `For`. The
conversation's id is never in a read.

**The old prefix.** Before this page's routes lived at `/api/<name>` they lived
at `/api/hatch/<name>`. That prefix is still served in place - the same answer
`/api/<name>` gives, with no redirect, so the key and a write's body arrive
intact - and `/api/hatch-revision` is not part of it. [Upgrading](upgrading#the-old-apihatch-prefix) has what that means
for an older `hatch` binary.

`docs/hatch-planning.md` ships inside every Hatch image, so a session can read
it on the machine it is working on. It carries the filing shapes in full -
`parentKey`, `readyAt`/`dueAt`, the `issues` filters, `/issues/bulk` and the
`/plan` reads - none of which are repeated here.

## Projects

| Method | Path | Who | What it does |
|---|---|---|---|
| GET | `/projects` | key | Every project but a list, with `kind` (so always `board`), issue count, `lastIssueNumber` (the highest number handed out, 0 for none), repositories, logo timestamp, members, `canApprove`/`canAdminister` for the caller, `trainDriver` (the merge train's last driver act, or null) |
| GET | `/projects/screenings` | key | Where every project's screening of pitches stands, in key order: `projectId`, `projectKey`, `on` (whether the project screens pitches), `unread` (pitches a screening may still be handed: the project's own, and those from outside where `on` is true), `kind` (`off`, `clear`, `open`, `limitReached`, `noRow` or `due`), `sentence` (the verdict's own, the one the screening job logs, such as `AER: 12 pitches from outside unread. AER-40 is reading 25.` or `AER: 5 pitches unread: 2 of its own and 3 from outside. A screening for 5 is due.`), `openKey` and `nextMayFileAt` (each null unless the kind says so) |
| GET | `/projects/feeds` | key | Where every project's feed stands, in key order: `projectId`, `projectKey`, `floor` (null where the feed is off), `count` (ideas waiting: epics and a brainstorm's waiting pitches together), `kind` (`off`, `atFloor`, `open`, `limitReached`, `noRow` or `due`), `sentence` (the verdict's own, the one the feed job logs), `openKey` and `nextMayFileAt` (each null unless the kind says so) |
| POST | `/projects` | key | Creates one; the creating person (if any) becomes owner |
| PATCH | `/projects/{id}` | key | Renames and/or rekeys; both optional, null leaves each alone |
| DELETE | `/projects/{id}` | key | Deletes an empty project: `409` while it holds issues, capabilities or playbooks naming it (`AER still has 2 capabilities in it`) |
| GET | `/projects/{id}/repositories` | key | The bound remotes, in order, primary first |
| PUT | `/projects/{id}/repositories` | **person** | Replaces the whole ordered list, each remote's `changelog` flag included |
| GET | `/projects/{id}/logo` | key | The image bytes |
| PUT | `/projects/{id}/logo` | **person** | Sets it (raw body, detected content-type) |
| DELETE | `/projects/{id}/logo` | **person** | Clears it |
| GET | `/projects/{id}/report-note` | key | The note for the project's progress report, with who wrote it and when |
| PUT | `/projects/{id}/report-note` | **person** | Saves the note, or clears it with a blank one |
| GET | `/projects/{id}/known-failures` | key | The project's known pre-existing failures, newest confirmed first; `?retired=false` (the default), `true` or `all` |
| POST | `/projects/{id}/known-failures` | key | Records a failure by `name`, `summary`, optional `where` and `evidence`; an active record of the same name is re-confirmed instead |
| POST | `/projects/{id}/known-failures/{failureId}/retire` | key | Retires a failure, with an optional `note`; the record stays readable |
| GET | `/projects/{id}/members` | key | Who owns/approves |
| PUT | `/projects/{id}/members/{personId}` | **person** | Sets one member's role, adding them if new. Also takes `forgeLogin` (the forge account their pull requests come from; `""` clears it) and `preApprovesPullRequests`; a field left out is left alone. `400` for the switch on with no account, for clearing the account while it stays on, and for an account over 100 characters. `409` naming the member who already holds that account, ignoring case. A change to the switch stamps `preApprovesPullRequestsBy` and `preApprovesPullRequestsAt`. Answers with the members, each carrying the four |
| DELETE | `/projects/{id}/members/{personId}` | **person** | Removes a member |
| POST | `/projects/{id}/claim` | **person** | Takes ownership of a project with none |
| PUT | `/projects/{id}/landing` | **person** | Sets `landing`, `checksRequired`, `updateBeforeMerge`, `onePullRequest` default, and the six `autoHealBug*` fields |
| PUT | `/projects/{id}/playbooks-source` | **person** | Toggles `repoSourced` |
| PUT | `/projects/{id}/reflection` | **person** | Sets `reflectionCadenceDays` |
| PUT | `/projects/{id}/feed` | **person** | Sets the project's feed setting: `floor` (null turns it off), `batchSize`, `columnIds`, `brief` and `dailyLimit`; owner only |
| PUT | `/projects/{id}/screening` | **person** | Sets whether runners read the project's pitches from outside: `{ on }`; owner only, never a key |
| PUT | `/projects/{id}/shaping` | **person** | Sets how many `shaping` tickets the board files for the project in a day: `{ dailyLimit }`, 1 to 100, default 5; owner only, never a key |
| PUT | `/projects/{id}/climbs` | **person** | Sets how many of the project's areas climb at once: `{ atOnce }`, 1 to 100, default 3; owner only, never a key |
| PUT | `/projects/{id}/agent-allowance` | **person** | Sets how many pitches a day an agent's yes may start: `{ perDay }`, 0 to 100, default 0; owner only, never a key |
| POST | `/projects/{id}/reflect` | **person** | Files one reflection on the spot - the reflect-now control; its text is the issue's Specification, naming no writer, with an empty description |
| PUT | `/projects/{id}/runner-tags` | **person** | Replaces the whole list of runner tags |
| PUT | `/projects/{id}/binds-tracker` | **person** | Sets `bindsTracker`, clearing it elsewhere |
| PUT | `/projects/{id}/stories-on-epics` | **person** | Sets `storiesOnEpics` |
| PUT | `/projects/{id}/check-approves-merge` | **person** | Sets `checkApprovesMerge` |
| PUT | `/projects/{id}/no-code-closes` | **person** | Sets `noCodeCloses` |
| PUT | `/projects/{id}/runners-work-contributions` | **person** | Sets `runnersWorkContributions` |
| PUT | `/projects/{id}/files-contributions` | **person** | Sets `filesContributions` |
| PUT | `/projects/{id}/allows-unsigned-commits` | **person** | Sets `allowsUnsignedCommits` |
| PUT | `/projects/{id}/files-second-try-tickets` | **person** | Sets `filesSecondTryTickets`, whether a test that keeps needing a second try gets a bug |
| POST | `/second-tries` | key | Records the tests one run passed only on a second try, and keeps one open bug for [a test that keeps needing one](review-pull-requests-and-the-merge-train#tests-that-need-a-second-try) |
| PUT | `/projects/{id}/keys-pick-models` | **person** | Sets `keysPickModels`, whether a key may set or lower an issue's picks |
| PUT | `/projects/{id}/decisions-limit` | **person** | Sets or clears `decisionsLimit`, how many decisions the project may owe a person at once |
| PUT | `/projects/{id}/question-clock` | **person** | Sets or clears the question clock: `easyMinutes` and `hardMinutes`, how long an easy and a hard question wait before the board settles them; `level` and `hardLevel`, the level each settles to; and `awayEasyMinutes` and `awayHardMinutes`, the waits that apply instead while every owner of the project is away |
| PUT | `/projects/{id}/one-pr-policy` | **person** | Sets `onePullRequestPolicy`, returning overrides nothing has started under to inherit on a tightening |
| PUT | `/projects/{id}/priority` | **person** | Sets `priority` to `paused`, `low`, `normal` or `expedited`; each change writes one `priority_changed` project event, and a paused project's issues stop aging |
| GET | `/projects/{id}/ladder` | key | The project's [ladder](readiness#a-projects-ladder): `{ version, stages, levels, yaml, updatedAt, updatedBy }`, empty at `version` 0 where none was ever written |
| PUT | `/projects/{id}/ladder` | **person** | Replaces the whole ladder, owner only; `{ basedOn, stages, levels }` or `{ basedOn, yaml }`. Each change writes one `ladder_changed` project event |
| GET | `/projects/{id}/ladder/history` | key | Every change to the ladder, newest first: `?limit`, 20 by default and at most 100 |
| POST | `/projects/{id}/ladder/proposals` | key | Files a [proposal](readiness#proposing-a-change-to-a-ladder) of a whole ladder: `{ reason, issueKey?, basedOn, stages, levels }` or `{ ..., yaml }`. Changes nothing live; a named issue gets a `ladder_proposed` event |
| GET | `/projects/{id}/ladder/proposals` | key | The project's proposals, oldest first: pending by default, or `?state=approved`, `rejected` or `all` |
| GET | `/projects/{id}/ladder/proposals/{proposalId}` | key | One proposal, in any state |
| POST | `/projects/{id}/ladder/proposals/{proposalId}/approve` | **person** | An owner writes the proposed ladder through the ladder's own write, and marks the proposal approved |
| POST | `/projects/{id}/ladder/proposals/{proposalId}/reject` | **person** | An owner marks a pending proposal rejected, out of date or not |

A project holds at most one [ladder](readiness#a-projects-ladder). The two reads answer a key or a
person who can see the project; a project they cannot see is a `404`, and so is a list. The ladder `GET`
answers `{ version, stages, levels, yaml, updatedAt, updatedBy }`. Where none was ever written it is
`version` 0 with no stage renamed, no level and `yaml` empty; a cleared ladder is as empty but keeps
its version.

The `PUT` takes `ProjectLadderWriteRequest(BasedOn, Stages, Levels, Yaml)` - `stages` and `levels`, or
`yaml`, never both and never neither - and answers as the `GET` does. It replaces the whole ladder, and an
empty one clears it. It 403s a key, and a person who is not an owner. It 400s YAML that does not parse,
naming the line, and it 400s a faulty ladder with `{ faults: [...] }`, every fault at once. It 409s where
`basedOn` is not the current version. A refused call writes nothing, and the ladder already held writes
nothing and keeps its version.

The history answers `{ id, actor, at, version, before, after, proposalId, proposalAuthor }` for each
change, newest first, `before` and `after` the whole ladder or null where there was none. The two proposal
fields are null for a change an owner wrote. A `limit` below 1 is a `400`.

A session proposes a ladder instead of writing one. The `POST` takes `LadderProposalRequest(Reason, IssueKey, BasedOn, Stages, Levels, Yaml)` and answers `201` with a `LadderProposalDto`: `{ id, projectId, reason, issueKey, issueTitle, author, state, createdAt, decidedAt, decidedBy, basedOnVersion, outOfDate, proposed, proposedYaml, before, beforeYaml }`, the two ladders as the ladder `GET` has them and `before` null where there was none. It runs the `PUT`'s checks and answers the same `400`s, with every fault listed. A blank reason, one over the comment limit, and a ladder equal to the one held (*it changes nothing*) are `400`; an `issueKey` naming no issue is `404`; a `basedOn` that is not the current version is `409`, so a proposal is never filed out of date. `outOfDate` is true while a proposal is pending and the ladder's version is not `basedOnVersion`, worked out on every read. The reads answer a key; a proposal of another project is `404`. `approve` and `reject` are an owner's: a key is `403`, *approving a ladder proposal is an owner's call, not an agent's*, and so is a person who is not an owner. A proposal that is not pending is `409`, and so is approving an out-of-date one. Approving runs the checks again and `400`s as the `PUT` does, then writes the ladder with the approver as the `ladder_changed` event's actor and the proposal's id and author in it. A named issue gets `ladder_proposed` on filing, then `ladder_proposal_approved` or `ladder_proposal_rejected` on the decision, each with `{ proposalId }`; `ladder_proposed` also carries `project` and `reason`.

A project holds at most one report note: the few sentences a person writes for
its [progress report](ambitions#the-projects-report-note). Both routes answer
`note`, `writtenBy` and `writtenAt`, and all three are null where none is
written. The PUT body is `ProjectReportNoteRequest(Note)`. The note is stored
trimmed, and a null, empty or whitespace one clears it. Every save stamps who
and when, also where the words are the ones already held. Any person whose scope
holds the project may write it, whatever their role on it; a key gets a `403`
with `key_not_accepted`, and with the wall off any program is refused with a
`403` and a sentence saying why. A note over 1,000 characters after trimming is
a `400` that names the bound, and changes nothing. A project that is not there,
or is outside the caller's scope, is a `404` on both routes. **The note is plain
text, served as stored. No reader may render it as markdown or HTML.**

A project's known failures are checks that fail on its trunk and are not the fault
of a change. The GET answers a list of `KnownFailureDto`: `id`, `name`, `summary`,
`where`, `evidence`, `confirmedBy`, `confirmedAt`, and `retiredBy`, `retiredAt` and
`retiredNote`, the last three null while a record is active. `retired` is `false`
(the default), `true` or `all`; anything else is a `400`. The POST body is
`KnownFailureRequest(Name, Summary, Where, Evidence)`, all trimmed; a blank name,
summary or evidence, or a name of more than one line, is a `400`, as is a name over
200 characters, a summary over 1,000, a `where` over 100 or evidence over 500. A
name that matches an active record ignoring case re-confirms it - summary, `where`
and evidence are replaced, and `confirmedBy` and `confirmedAt` stamped - and answers
`200`; any other answers `201` with the new record. A retired name recorded again is
a new record. The retire body is `KnownFailureRetireRequest(Note)`, the note at most
300 characters and optional; retiring a retired record is a `200` that changes
nothing. A record of another project is a `404`, as is a project that is not there
or is outside the caller's scope. A key may call all three. The text is plain, served
as stored, and no reader may render it as markdown or HTML.

`ProjectCreateRequest` is `Key`, `Name`, an optional `Color` and `Icon`.
`ProjectPatchRequest` is the same four fields, all optional - null leaves a
field alone on the patch, `""` clears `Color`/`Icon`. The repositories PUT
body is a list of
`ProjectRepositoryWriteRequest(Remote, BaseBranch?, Changelog)` - the whole ordered set, not a delta, so leaving out `changelog` writes false. Each
entry reads back with `changelog`, true where the repository takes a changelog
file. A members PUT body is
`ProjectMemberWriteRequest(Role, ForgeLogin?, PreApprovesPullRequests?)`, `"owner"` or `"approver"`, and optionally the member's forge account and whether their pull requests are approved in advance. The landing PUT
body is `ProjectLandingWriteRequest`: `Landing?`, `ChecksRequired?`,
`OnePullRequest?`, `AutoHealBugEnabled?`, `AutoHealBugPriority?`,
`AutoHealBugPreApproval?`, `AutoHealBugStatusId?`, `AutoHealBugModel?`,
`AutoHealBugEffort?`, `UpdateBeforeMerge?` - `AutoHealBugStatusId` clears with `""`, and the model and
effort put their defaults (`fable` and `max`) back with `""`; a model or effort
the playbooks would refuse is a `400` in the playbook's own words. `ProjectDto`
returns `autoHealBugModel` and `autoHealBugEffort`, and `updateBeforeMerge`
(true unless an owner turned it off). The playbooks-source PUT body is
`ProjectRepoSourcedWriteRequest(RepoSourced)`. The reflection PUT body is
`ProjectReflectionWriteRequest(CadenceDays)` - a positive number of days, or
null to turn reflection off; it never writes `reflectionLastPeriodStart`,
only the reflection job does. The feed PUT body is
`ProjectFeedWriteRequest(Floor, BatchSize, ColumnIds, Brief, DailyLimit)` - a null
`floor` turns the feed off and a null on any other field leaves it alone; the project
answers with `feedFloor`, `feedBatchSize`, `feedColumnIds`, `feedBrief` and
`feedDailyLimit`. The screening PUT body is `ProjectScreeningWriteRequest(On)` - `true` lets runners
read the project's pitches from outside, `false` stops them, and the project answers with
`screensPitches`, which is true for every project until an owner turns it off. The shaping PUT body is
`ProjectShapingWriteRequest(DailyLimit)`, and every project read - `GET /api/projects`, and the project a write answers - carries `shapingDailyLimit`: 1 to 100, 5 until an owner sets it. The agent-allowance PUT body is
`ProjectAgentAllowanceWriteRequest(PerDay)`, and every project read carries `agentAllowancePerDay` (0 to
100, 0 until an owner sets it), `agentAllowanceSetBy` (the name of the owner who set it, or null) and
`agentAllowanceHoldsNothing` (true where that person no longer owns the project, so the allowance holds
nothing until an owner sets it again; the name is then null) - see
[What an agent may start](pitches.md#what-an-agent-may-start). `POST .../reflect` takes no body, and answers
an `IssueDto` - the reflection it just filed, or, pressed again while that
one is still open, the same issue with nothing filed; it never writes
`reflectionLastPeriodStart` either, only the job does. The runner-tags PUT body is
`ProjectRunnerTagsWriteRequest(Tags)` - the whole list, not a delta. The binds-tracker PUT body is
`ProjectBindsTrackerWriteRequest(BindsTracker)`; at most one project on a board binds the tracker's
own repository, so turning it on takes it from whichever project had it, and the answer is a
`ProjectBindsTrackerDto(Project, ClearedKey)` naming that project's key, or null. The
stories-on-epics PUT body is `ProjectStoriesOnEpicsWriteRequest(StoriesOnEpics)`, and resending the
value a project already holds writes nothing. The check-approves-merge PUT body is
`ProjectCheckApprovesMergeWriteRequest(CheckApprovesMerge)`, and resending the value a project
already holds writes nothing, the audit fields included. The no-code-closes PUT body is
`ProjectNoCodeClosesWriteRequest(NoCodeCloses)`, and resending the value a project
already holds writes nothing, the audit fields included. The runners-work-contributions PUT body is
`ProjectRunnersWorkContributionsWriteRequest(RunnersWorkContributions)`; off, the dispatcher holds a
contribution's conflicted or failed-build branch for a person instead of handing it to a runner (while the ticket records the contribution's own pull request - a replacement is worked like any other), and
resending the value a project already holds writes nothing, the audit fields included
(`runnersWorkContributionsBy`, `runnersWorkContributionsAt` on the `ProjectDto`). The files-contributions PUT body is
`ProjectFilesContributionsWriteRequest(FilesContributions)`; on, the project's elected driver files an open pull
request nobody on the board knows as a task in review (see
[a pull request nobody on the board knows](review-pull-requests-and-the-merge-train#a-pull-request-nobody-on-the-board-knows)),
and off, the default, the project is left alone; resending the value a project already holds writes nothing, the audit fields included
(`filesContributionsBy`, `filesContributionsAt` on the `ProjectDto`). The allows-unsigned-commits PUT body is
`ProjectAllowsUnsignedCommitsWriteRequest(AllowsUnsignedCommits)`; a project allows unsigned commits (`true`) until an
owner says otherwise, every dispatch carries the value in `WorkDto.AllowsUnsignedCommits`, and resending the value a
project already holds writes nothing, the audit fields included (`allowsUnsignedCommitsBy`, `allowsUnsignedCommitsAt`
on the `ProjectDto`). The files-second-try-tickets PUT body is
`ProjectFilesSecondTryTicketsWriteRequest(FilesSecondTryTickets)`, owner only; it is on until an owner turns it off, and
resending the value a project already holds writes nothing, the audit fields included (`filesSecondTryTicketsBy`,
`filesSecondTryTicketsAt` on the `ProjectDto`). The `/second-tries` body is
`SecondTriesRequest(Remote, RunId, RunUrl, Branch?, RanAt, Cases, Runner?)`, each case a `SecondTryCase(Name, Error?)`,
and the answer is one `SecondTryOutcomeDto(Case, Outcome, IssueKey?)` for each name, a name sent twice counting once.
`Outcome` is `recorded` (stored, no ticket yet), `filed` (a bug was filed), `added` (the run was added to an open
ticket), `capped` (the project has had three bugs for the day), `known` (this run was already reported for this case)
or `off` (the project files none, and nothing was stored). A request is `400` for a remote no project you can see
binds, for no cases or more than 50, for a name that is empty, over 500 characters or more than one line, for a
`runId` that is not 1 to 100 letters, digits, `-`, `_` or `.`, and for a `runUrl` that is not an absolute http or
https link of at most 2,000 characters; a longer branch or error is cut. The keys-pick-models PUT body is
`ProjectKeysPickModelsWriteRequest(KeysPickModels)`, owner only; it is on by default and an owner can turn it off, and on, an API
key may set an [issue's picks](#a-tickets-own-fields) where there is none or lower them. Resending the value a project already holds
writes nothing, the audit fields included (`keysPickModelsBy`, `keysPickModelsAt` on the `ProjectDto`). The
decisions-limit PUT body is
`ProjectDecisionsLimitWriteRequest(DecisionsLimit)`, a whole number of one or more or `null` to clear the limit (anything
below one is a `400`), owner only; a change, a clear included, stamps `decisionsLimitBy` and `decisionsLimitAt` on the
`ProjectDto`, and resending the value a project already holds writes nothing. Nothing is held by the limit yet: `GET /projects`
carries `decisionsOwed` (null unless the project has a limit), and `GET /board` carries `wip.projects`, one
`{ projectKey, owed, limit, questions, pullRequests }` row for each limited project the reader may see, even where no column
is flagged WIP. The question-clock PUT body is
`ProjectQuestionClockWriteRequest(EasyMinutes, HardMinutes, Level, AwayEasyMinutes, AwayHardMinutes, HardLevel)`: each wait is `null` (that grade never settles) or
between 1 and 43200 minutes (30 days). `level` and `hardLevel` are each `build` or `merge`: `level` is what an easy
question settles to, and a hard one too where `hardLevel` is left out, so a request with only `level` sets both. A grade
with a usual or an away wait needs its level, and both are `null` where every wait is. The two away waits take
the same bounds and count as waits; they apply in place of the usual ones while every owner of the project is away
(`null` keeps the usual wait). The request is the whole setting, so a caller that leaves the away waits out clears them.
`ProjectDto` carries `questionClockAwayEasyMinutes` and `questionClockAwayHardMinutes`, and `questionClockLevel`
and `questionClockHardLevel`, the level for an easy and for a hard question. To clear the
clock send every field as `null`. Anything else is a `400` with a sentence, `hold` included, since settling to hold
settles nothing. Owner only; a change, a clear included, stamps `questionClockBy` and `questionClockAt` on the
`ProjectDto`, and resending what a project already holds writes nothing. Every project starts with nothing set.
The one-pr-policy PUT body is
`ProjectOnePrPolicyWriteRequest(Policy)`, `optional` or `enforced` and nothing else (a `400` names
the bad value), owner only, and resending the value a project already holds writes nothing, the audit
fields included. The priority PUT body is
`ProjectPriorityWriteRequest(Priority)`, `paused`, `low`, `normal` or `expedited` and nothing else (a `400`
names the bad value and the four levels). A `low` project's work is picked up only when no other project has work a runner can take, owner only, and resending the level a project already holds writes nothing, the
audit fields included (`priorityBy`, `priorityAt` on the `ProjectDto`). A change also writes a `priority_changed` project event, `{ from, to, since }`, `since` being when the replaced level was set (null where it never was), and the same level again writes none; it names no area or capability, so neither history shows it. Every other answer is a `ProjectDto`
throughout, and a list of `ProjectMemberDto` from the member and claim
routes.

`trainDriver` is `ProjectTrainActDto(Runner, Act, IssueKey, At, Elected, OffElectionSince)`
or null for a project nobody has acted on - never a blank runner. `Act` is one
of `merged`, `brought-current`, `pushed-back`, `opened-pull-request`,
`landed`: the five acts [the merge train](review-pull-requests-and-the-merge-train#the-merge-train)
records, each writing this and nothing else about the project row. `Runner`
is always the calling key's name, whatever a request body itself says.
`Elected` is whether `Runner` was the project's elected driver at the
moment of that act; `OffElectionSince` is the start of the current unbroken
run of acts by runners that were not elected, cleared the moment an elected
runner acts. A caller whose scope hides the project is never told its row at
all, `trainDriver` included. The same stored act is read from the runner's side
as `actedOn` on each `GET /runners` entry, `[{ project, act, issueKey, at }]`:
the projects whose act was last by that runner, beside `drives` and never
replacing it.

**Refusals worth naming.** DELETE a project 409s if it still holds issues,
and separately 409s if a playbook still names it. A members PUT 403s if the
caller is not a live owner, 400s on an unknown role or person, 409s if
another member holds the forge account it sets, and 409s if
the edit would leave the project with no owner at all - the one state only
`/claim` escapes. POST `/claim` 409s if the project already has an owner. The
landing PUT 403s if the caller is not an owner; `landing` is `"pull-request"`
or `"trunk"`, anything else 400s; a story or bug that has already started work keeps
its own `onePullRequest` fixed rather than inheriting a new default. The
playbooks-source PUT 403s if the caller is not an owner, and 400s if the
project binds no repository or any playbook row still names it. The
reflection PUT 403s if the caller is not an owner, 400s on a cadence that is
zero or negative, and 400s naming the Playbooks page if no playbook row would
run the reflection a non-null cadence files. The feed PUT 403s if the caller
is not an owner, and 400s on a floor, batch size or daily limit below one, a brief over 4000
characters, a column that is not a status or is terminal or deferred, a floor with no
columns, and, naming the Playbooks page, a floor turned on where no playbook row would
run a brainstorm; turning it off is never refused. The screening PUT 403s with a sentence if the
caller is a key or is not an owner, and 400s if the body has no `on`; sending the value a project
already holds writes nothing. `POST .../reflect` 403s if the
caller is not an owner, and 400s naming the Playbooks page the same way if no
playbook row covers it. The
runner-tags PUT 403s if the caller is not an owner, and 400s on a tag that
breaks its format rule or a list over the count limit. The binds-tracker PUT 403s if the caller is not
an owner, and 400s if the project binds no repository.  The stories-on-epics PUT 403s if the caller is not an owner.  The check-approves-merge PUT 403s if the caller is not an owner.  The no-code-closes PUT 403s if the caller is not an owner. The runners-work-contributions PUT 403s if the caller is not an owner. The files-contributions PUT 403s if the caller is not an owner. The allows-unsigned-commits PUT 403s if the caller is not an owner, a key included. The keys-pick-models PUT 403s if the caller is not an owner, a key included, and 404s on an unknown project.  The decisions-limit PUT 403s if the caller is not an owner, a key included, and 404s on an unknown project and 400s on a limit below one. The question-clock PUT 403s if the caller is not an owner, a key included, 404s on an unknown project, and 400s on a wait, an away wait included, outside 1 to 43200 minutes, a level that is not `build` or `merge`, or a level and waits that do not go together. The one-pr-policy PUT 403s if the caller is not an owner, and 400s on anything but `optional` or `enforced`. The priority PUT 403s if the caller is not an owner, and 400s on anything but `paused`, `low`, `normal` or `expedited`.

## Scopes

What each person may see of the projects. All three are an admin's and a
person's alone: a key is refused with `403`. A scope narrows every board,
list, search and issue route for the person it belongs to, and for the keys
that person owns.
See [People, roles and keys](people-roles-and-keys#scope).

| Method | Path | Who | What it does |
|---|---|---|---|
| GET | `/scopes` | **person** | Every person's scope, `[{ personId, mode, projectIds }]`; a person with no row reads as `all` with every project id |
| GET | `/scopes/{personId}` | **person** | One person's scope; `404` for a person who does not exist |
| PUT | `/scopes/{personId}` | **person** | Sets `{ mode, projectIds }`, `mode` one of `none`, `all`, `some`; `projectIds` is required under `some` and ignored otherwise; `400` for an unknown mode or project, `404` for an unknown person |

**A project outside the caller's scope answers as one that does not exist, on
every route that takes one.** That is `404`, or the usual `400` with `there is
no project N` where a filter or a body names the project: a report's
`projectId`, a bulk edit that moves issues, a new playbook's `projectId`. It is
never `403`, and never a status that differs from the one an id nothing has
gets. A list answers without the project's rows, and a search finds nothing of
it. A key reads through its owner, and a key with no owner is unbounded.
A runner's `Under` is checked the same way: it must name an issue the caller
can see, so a hidden issue and a missing one both answer `404`.
`ScopeRouteMatrixTests` holds the probes, and one test class for each caller
asks every Hatch route this, as a person and as a key.

## Lists

While [Peck](peck#turn-it-off-and-on) is off, these routes refuse with a `403`
that says an admin can turn Peck on in Settings. See [which routes refuse](#peck).

A list is a project of kind `list`, made by a person who becomes its owner. Only
its members see it, and an owner shares it. The table below has fifteen routes that ask for
lists. Twelve let the caller through to the lists they are a member of and to
no others. Scope does not reach a list: a person scoped to `none` still sees
their own, and a person scoped to `all` sees nobody else's. To a person who is
not a member, an admin included, and to every key, a list does not exist: each
`/lists/{key}` route answers `404`, the same as for a key no list has, and
`GET /lists` answers `[]`. The other three are an admin's alone: `GET /lists/all`
says only that a list exists, never what is in it, and the hand-over and the
delete under `/lists/all/{key}` clean up a list nobody is looking after without
reading it. Everything else hides a list, from its owner too:
`/projects`, `/board`, `/search` and `/plan` name none, and the routes under
`/projects/{id}` answer `404` for a list's id.
See [Lists and todos](lists-and-todos).

| Method | Path | Who | What it does |
|---|---|---|---|
| GET | `/lists` | key | The lists the caller is a member of, A to Z by key: `[{ key, name, createdAt, members, myRole }]`, `members` being `[{ personId, name, role, agent, agentId }]`. A key, and a person with no list, get `[]` |
| GET | `/lists/all` | **admin** | Every list on the installation, A to Z by key: `[{ key, name, createdAt, members, hasLiveOwner }]`, `members` being `[{ personId, name, role, agent, agentId }]`, where an admin who is in a list sees their own agent's `agentId` and every other row says `null`. Nothing from inside a list: no todo, title or count. `hasLiveOwner` is `false` when no owner's person is left, and a member whose person is gone is left out. `403 not_admin` for a person who is not an admin, `403 key_not_accepted` for a key. With the wall off the local person gets the same answer an admin does. It reads nothing but that a list exists: `/lists/{key}` still answers `404` to an admin who is not a member |
| POST | `/lists` | **person** | `{ key, name }` makes a list and makes the caller its owner; `201` with the list. The key and the name follow a project's rules, with the same sentences saying "list": `400` for a bad key, a missing name or one over 120 characters, or for the key `ALL`, which is kept for `/lists/all`; `409` where a list or a board project holds the key. A key, and a program with no key, are refused with `403`; with the wall off the local person makes one |
| GET | `/lists/{key}` | key | One list; `404` for a key no list has and for a list the caller is not a member of |
| GET | `/lists/{key}/full` | key | [Everything the list holds](#a-whole-list) in one call, with a mark a later call can send back for a short `304`; the mark moves when the caller's view of a member's agent does - a key let in, replaced or taken out. `404` as for the GET above |
| GET | `/lists/{key}/heard` | key | [The names the list has heard](#the-names-a-list-has-heard) from, `[{ name, personId, lastHeardAt, count }]`. `404` as for the GET above |
| GET | `/lists/{key}/report` | key | [What came in and what went out](#a-lists-report) over a period: `from` and `to`, with `offsetMinutes`. Writes nothing. `400` with a sentence for a bad argument; `404` as for the GET above, before any argument is read |
| GET | `/lists/{key}/report.pdf` | key | The client's version of that report as a Letter-size PDF, as an attachment named for the list and the last day of the period; takes `from`, `to` and `offsetMinutes` as the GET above, and `includeHours` (`false` where left out) and `period` (`week`, `month` or `range`, `range` where left out or where the days do not fit it); a `400` with a sentence for an argument it refuses, and a `503` with a sentence where it cannot print; both bodies are plain text. `404` as for the GET above |
| PATCH | `/lists/{key}` | key | Renames and/or rekeys, an owner's alone; both optional, null leaves each alone, and the key and name follow the same rules as a create, `ALL` included. `404` before anything else for a list the caller cannot see, `403` for a member who is not an owner |
| DELETE | `/lists/{key}` | key | Deletes an empty list, an owner's alone; `409` while the list holds an issue, as a board project does. `404` and `403` as for the PATCH |
| PUT | `/lists/{key}/members/{personId}` | key | `{ role }` adds a person to a list or changes their role, an owner's alone; answers with the list's members, `[{ personId, name, role, agent, agentId }]`, where `agent` is the name of the key the member let in that still reaches the list, or `null`, and `agentId` is the id of that key - the id `POST /todos/{key}/handoff` names - on the caller's own row alone: `null` on every other row, and where there is no agent. A list role is `owner` or `member`: `400` for `approver` or anything else. `400` for a person who does not exist. `409` where it would leave the list with no owner. A PUT that changes nothing writes nothing. `400` for `forgeLogin` or `preApprovesPullRequests`, which a project's members have and a list's do not. `404` before anything else for a list the caller cannot see, and for every key; `403` with a sentence for a member who is not an owner |
| DELETE | `/lists/{key}/members/{personId}` | key | Takes a person off a list, an owner's alone; answers with the list's members. `404` for a person with no row. `409` for the last owner. An owner may take themselves off while another owner remains. The person's agent row goes with them, and the open todos their agent held are unassigned with their own, each with an `assignee_changed` event. `404` and `403` as for the PUT |
| PUT | `/lists/{key}/agent` | key | `{ apiKeyId }` lets one of the caller's own keys into the list as their [agent](lists-and-todos#letting-a-key-in); a second key replaces the first, and the open todos the first held go back to the caller, each with an `assignee_changed` event. Any member may, an owner or not, and only a person, for themselves; answers with the list's members as the members PUT does. `400` with a sentence for a missing or unknown `apiKeyId`, and for a key that is revoked, somebody else's or has no owner. `404` before anything else for a list the caller cannot see, and for every key, a key that was let in included |
| DELETE | `/lists/{key}/agent` | key | Takes the caller's agent out of the list and gives the open todos it held back to the caller; answers with the list's members. Changes nothing when there is no agent. `404` as for the PUT |
| PUT | `/lists/all/{key}/owner` | **admin** | `{ key, personId }` hands a list that has no live owner to one of its live members, who becomes its owner, whatever role they held; `200` with the list as `/lists/all` reads it. `400` where the body key is missing or is not the path's key, or `personId` is missing. `404` for a key no list has and for a board's key. `409` with a sentence while an owner is live, and for a person who is not a live member. A person's `403 not_admin`, a key's `403 key_not_accepted`; with the wall off the local person may. Never answers a todo |
| DELETE | `/lists/all/{key}` | **admin** | `{ key }` deletes a list that has no live member, with its todos, their comments and events, its attachments and its member rows: the audit trail of every todo goes with it. `204`. `400` and `404` as for the hand-over; `409` with a sentence while any member is live, pointing at the hand-over when there is no owner, and while a playbook names the list. `403` as for the hand-over. Never answers a todo |

### A whole list

A phone keeping several lists asks for one in a single call rather than the comments and events of
every todo one at a time. `GET /lists/{key}/full` answers, for a member of the list:

```json
{ "key": "TODO", "name": "Chores", "members": [ { "personId", "name", "role", "agent", "agentId" } ], "todayAfterKey": "TODO-3",
  "open": [ TodoFullDto, ... ], "closed": [ TodoFullDto, ... ], "askedByNames": [ "Mary", "Theo" ],
  "mark": "…", "asOf": "2026-12-05T12:00:00+00:00" }
```

`open` is every open todo, inbox and placed alike, one flat list in rank order - unlike
`GET /lists/{key}/todos`, which splits the inbox from the rest. `closed` is every todo closed in
the last 28 days, done or dropped, newest first. Each is a `TodoFullDto`: `key`, `title`, `state`,
`inInbox`, `askedBy`, `source`, `needsTicket`, `leftOutOfReport`, `description` (the todo's notes, `""` where it has none; a
copy kept before it was sent has none, which reads as not known, not as empty; the specification is not in the list), `dueAt`, `assignee`, `createdAt`, `closedAt` (null for a dropped
todo), `tickets` (the board tickets it names, below), `comments`
(as `GET /issues/{key}/comments` answers them) and `events` (the rows `GET /issues/{key}/events`
answers, but every one of them, with their texts whole), then `countedSeconds` (every counted second kept on the todo, 0 for none) and `countedByPerson` (each person's share: see
[Time on a todo](#time-on-a-todo)). `askedByNames` is every name that has ever asked for a todo in the list, not only the window.

`tickets` is a list, empty where the todo names none. Each entry is `{ key, title, column, landed, waits, linked, place, places }`.
A todo names a ticket it was filed from (its own `filedFromKey`), a ticket filed from it, or a ticket it
waits on; one ticket is named once, and `waits` is true where the todo waits on it. `linked` is true where the todo was filed from the ticket or the ticket was filed from the todo, and false where the wait is the only link, so a reader can keep a linked ticket after the wait ends. A ticket that is both waited on and filed from reads both true. `landed` is true where
the ticket stands in a terminal or a deferred column. The server fixes the order: not landed before landed,
then a wait before a plain link, then the oldest ticket first. A ticket of a board the caller's scope does
not hold is left out where it is only a link, as the board leaves it out. Where the todo waits on it, the
entry is `{ key: "", title: "", column: "", landed, waits: true }`: the todo still shows that it waits, and
whether that has landed, and nothing more.

`places` is how many columns the board draws, that is every column that is not deferred, and `place` is the
1-based position of the ticket's column among them, so a phone can draw how far the ticket has come. A
terminal column reports `place == places`. A deferred column reports `place: 0` with `places` still set,
which reads as shelved. A ticket the caller cannot see reports `0` and `0`.

`mark` is also sent as the response's `ETag`. A later call that sends it back as `If-None-Match`
and finds the answer unchanged gets `304` with no body, the pattern `GET /people/{id}/photo` uses
for its own "nothing changed". The mark moves whenever the answer would: a todo, a comment, a
member, the caller's own today line, a stretch of time kept (it touches no todo's own time either), the order the open todos stand in (a re-rank touches no
todo's own time), a wait added or removed, a named ticket's column or deletion, a ticket filed from a
todo, a column added, removed, reordered or flagged deferred (it moves a ticket's `place` and `places`), or a closed todo passing out of the 28 days. `asOf` is when the server made the read. `404` as for
`GET /lists/{key}`, and the read
costs the same fixed number of queries for two hundred todos as for two.

### The names a list has heard

`GET /lists/{key}/heard` answers, for a member of the list, `[{ name, personId, lastHeardAt, count }]`:
one entry for every distinct name a todo of the list was asked for by, open, done or dropped, however
old. Names are compared as stored, trimmed, so `mary` and `Mary` are two entries; a blank name is left
out. `lastHeardAt` is the newest `createdAt` of a todo that name asked for and `count` is how many it
asked for. The entries run most recent first, ties A to Z. `personId` is the login behind the name: that
of the newest todo the name asked for whose person still exists, else `null`.

After them come the list's members who have asked for nothing, A to Z, as `{ name, personId,
lastHeardAt: null, count: 0 }`. A member whose name (ignoring case) or login an entry above already holds
is not listed twice. A list with no todos answers its members alone. `404` as for `GET /lists/{key}`:
an admin who is not a member and every key read it too.

### A list's report

`GET /lists/{key}/report?from=…&to=…&offsetMinutes=…&written=…` answers, for a member of the list, what came
in and what went out over a period, how much time its todos had, and which tickets they sent to engineering. [What it counts](lists-and-todos#the-report) is on the lists page.

| Parameter | What it is |
|---|---|
| `from` | Required. The first instant of the period: `2026-11-23T00:00:00Z`, with an offset, or a bare date, which is that day's midnight UTC. A time without an offset is UTC, and fractions of a second are cut |
| `to` | Required. The first instant past the period, written the same way. For whole days, send the midnight after the last one |
| `offsetMinutes` | The reader's minutes east of UTC, `-1440` to `1440`, `0` where left out. It decides which day each thing happened on. One offset covers the whole period |
| `written` | Who the read is written for: `person`, the default, or `client`, in any case. The client's read leaves out every todo marked [left out of the report](lists-and-todos#the-report). Any other value is a `400` |

```json
{ "from": "2026-11-23T00:00:00+00:00", "to": "2026-11-30T00:00:00+00:00", "offsetMinutes": 0,
  "readAt": "2026-12-05T12:00:00+00:00",
  "totals": { "cameIn": 4, "done": 2, "dropped": 1, "openAtStart": 3, "openAtEnd": 4, "medianSecondsToDone": 86400 },
  "days": [ { "day": "2026-11-23", "cameIn": 1, "done": 0, "dropped": 0 } ],
  "askedBy": [ { "name": "Theo", "personId": null, "cameIn": 2, "done": 1, "dropped": 0 } ],
  "sources": { "meeting": 1, "slack": 2, "email": 0, "other": 0, "none": 1 },
  "wentOut": [ { "key": "TODO-3", "title": "Sweep", "askedBy": { "name": "Theo", "personId": null }, "state": "done", "at": "2026-11-24T09:00:00+00:00" } ],
  "oldestOpen": [ { "key": "TODO-1", "title": "Mend the gate", "askedBy": null, "madeAt": "2026-11-02T08:00:00+00:00", "timesAsked": 3 } ],
  "time": { "countedSeconds": 5400,
    "people": [ { "personId": "00000000-0000-0000-0000-000000000001", "name": "Ruth", "countedSeconds": 5400 } ],
    "todos": [ { "key": "TODO-3", "title": "Sweep", "askedBy": { "name": "Theo", "personId": null }, "countedSeconds": 5400 } ] },
  "sent": [ { "key": "AER-12", "title": "Mend the latch", "type": "task", "todoKeys": [ "TODO-1" ], "landed": false } ],
  "shipped": [ { "key": "", "title": "", "type": "", "todoKeys": [ "TODO-2", "TODO-4" ] } ],
  "shelved": 0,
  "cameBack": 1,
  "askedAgain": 1,
  "repeatAsks": 2,
  "leftOut": { "todos": 2, "countedSeconds": 1800 } }
```

| Field | What it holds |
|---|---|
| `from`, `to`, `offsetMinutes` | The period and offset as they were read, the instants in UTC |
| `readAt` | The server's clock when it read. Nothing after it is counted |
| `totals.cameIn`, `totals.done`, `totals.dropped` | Todos that came in, and todos that went out as each |
| `totals.openAtStart`, `totals.openAtEnd` | Todos made and not closed when the period began, and when it ended |
| `totals.medianSecondsToDone` | The median time from made to done, over the todos done in the period, in whole seconds; for an even count, the mean of the middle two. `null` where none was done |
| `days` | `{ day, cameIn, done, dropped }` for every day of the reader's that the period touches, oldest first, with zeros on empty and future days. Empty where `from` equals `to` |
| `askedBy` | `{ name, personId, cameIn, done, dropped }`, one row for each name with something counted, ignoring case and spaces at the ends. The spelling is the newest todo's. `personId` is the login of the newest todo of that name whose person still exists, else `null`. Todos with nobody named share the row whose `name` is `null`. Most came in first, then by name, the nameless row last among equals |
| `sources` | `{ meeting, slack, email, other, none }`: where the todos that came in were asked from |
| `wentOut` | `{ key, title, askedBy, state, at }` for every todo that went out, oldest first. `state` is `done` or `dropped` |
| `oldestOpen` | `{ key, title, askedBy, madeAt, timesAsked }` for the five todos still open at the end that were made longest ago. `timesAsked` is one, plus every repeat ask up to the period's end, earlier periods included |
| `time.countedSeconds` | Everybody's [time](lists-and-todos#the-report) on the list's todos inside the period, in whole seconds that counted. Two people's time on one todo both count. `0` where nobody kept any |
| `time.people` | `{ personId, name, countedSeconds }`, one row for each person who kept time in the period, most time first, then by name. A person who has left the list keeps their name; `name` is `null` once the person is gone |
| `time.todos` | `{ key, title, askedBy, countedSeconds }`, one row for each todo that had time in the period, most time first, then by number |
| `sent` | `{ key, title, type, todoKeys, landed }` for each ticket [first sent](lists-and-todos#the-report) in the period, once, earliest first and then by key. `landed` is whether it had shipped by the period's end |
| `shipped` | `{ key, title, type, todoKeys }` for each of the list's tickets that entered a done column in the period and still stands in one, earliest first and then by key |
| `shelved` | How many of the list's tickets moved to a deferred column in the period and still stand in one |
| `cameBack` | How many todos were sent back to the inbox in the period because a ticket landed or was shelved. A todo sent back twice counts once |
| `askedAgain` | How many todos were [asked for again](lists-and-todos#the-report) in the period, open, done or dropped. A todo asked for again twice counts once |
| `repeatAsks` | How many repeat asks the period had in all |
| `leftOut` | `{ todos, countedSeconds }`: what the todos marked left out of the report did in the period. `todos` is how many came in, went out or had time in it, each once; one that did none of those is not counted. `countedSeconds` is the time they had inside the period. It is the same whichever way the read is written, so with `written=client` it says how much that read left out; every other field then holds none of it |

`askedBy` on a todo is `{ name, personId }` or `null`, with `personId` null once that person is gone.

`todoKeys` on a ticket is the list's todos linked to it, by number. A ticket of a board the reader may not
see is still counted: its `key`, `title` and `type` are `""`, its `todoKeys` are not, and it comes after
every named ticket, by its first todo.

Each of these is a `400` with a sentence: `from` or `to` left out; a bound that is no instant; a
`from` after `to` (`a range ends before it begins`); an offset outside a day; a period longer than
366 days; and a `written` that is neither `person` nor `client` (`written is person or client - not "team"`). `404` as for `GET /lists/{key}`, an admin who is not a member and every key included, and it
is answered before the arguments are read. The read costs the same number of queries however many todos
the list holds, and writes nothing.

`/lists/{key}/report.pdf` is the client's version of that report, printed: a Letter-size PDF of what
"Send it" shows, which Peck's own Download PDF fetches. It takes the same `from`, `to` and `offsetMinutes`,
with the same 400s in the same words, and two of its own: `includeHours`, true or false, `false` where
left out, which is whether the counted seconds the report held are in the file at all; and `period`,
`week`, `month` or `range` in any case, which is the page's own idea of what kind of period is on screen,
so the file's words agree with it - read as `range` where it is left out, or where the days do not fit
the kind named (a week is a Monday and the six after it; a month is the whole of it). The file is always
the client's version: there is no `written` here, and nothing a todo's own "Client's report" flag left
out of the read reaches the page that prints it, because the route never asks for it. `404` as for
`GET /lists/{key}`, before any argument is read.

## Todos

While [Peck](peck#turn-it-off-and-on) is off, these routes refuse with a `403`
that says an admin can turn Peck on in Settings. The issue routes a todo
answers, further down, stay open. See [which routes refuse](#peck).

A todo is an issue of type `todo` that lives on a list. These three routes are the only ones that make,
list or close them, and all take lists: they let the caller through to the lists they are a member of and
to no others. To a person who is not a member, an admin included, a todo does not
exist. To a key it does not exist either, with one exception: a key that a member let into a list
reads and comments on the todos **assigned to it**, through `GET /todos/mine` and the issue routes
named under [a key's todos](#a-keys-todos), and no other todo in the list. For a todo it holds, every other route below
answers a key `403` with a sentence saying the act is a person's ([what a key may not do](#what-a-key-may-not-do-to-a-todo)),
and for any other todo, as for a key nobody minted, `404`. A list the
caller is not a member of answers `404` for `/lists/{key}/todos`.
See [Lists and todos](lists-and-todos#todos).

| Method | Path | Who | What it does |
|---|---|---|---|
| GET | `/todos/mine` | key | `{ todos, reachesAnyList }`: the caller's open todos, the longest held first, each as `{ key, title, listKey, listName, askedBy, source, dueAt, given, description }`. For a person, those assigned to them in every list they are in, and `reachesAnyList` is always true. For a key, those assigned to it in the lists it reaches (see [Letting a key in](lists-and-todos#letting-a-key-in)), and nothing else in them; `reachesAnyList` is false only where `todos` is empty because the key is let into no list at all - a key let into a list with nothing open in it still reads true. Open is any column that is neither done nor deferred. Held is counted from the todo's latest `assignee_changed` event, and from when it was made where it has none. An empty answer is `{ todos: [], reachesAnyList }`. It is Peck's: it refuses with the same `403` as the lists when Peck is off. `askedBy`, `source`, `given` and `description` are the card's own, `description` the todo's notes, an empty string where it has none |
| POST | `/lists/{key}/todos` | key | `{ title, description?, dueAt?, assignee?, askedBy?, source?, filedFromKey?, needsTicket?, splitFromKey? }` adds a todo and answers `201` with the `IssueDto`. `title` is required and at most 240 characters, `description` at most an issue's own limit, `dueAt` a date or a date and time as an issue's is, and `assignee` is `{ kind: "person", id }` of a member of the list. `askedBy` and `source` are [who asked and where from](#who-asked-and-where-from), and one given here writes no change event. `filedFromKey` is "Pull in": it names a board issue the caller can see, and the todo is made filed from it, never a todo or another list's. Given it with no `assignee`, and the caller is a person, the todo is theirs - a key, or a wall-off local caller, leaves it unassigned, since `GET /me` carries no person for the dialog to send. Nothing is written on the issue: no event, and its updated time does not move. `needsTicket` is a [yes-or-no flag](#needs-a-ticket), false where it is left out, and the add writes no event for it either. `splitFromKey` is [splitting a todo](#splitting-a-todo): it takes the first's asker, source, due date and holder, so none of `description`, `dueAt`, `assignee`, `askedBy`, `source`, `needsTicket` or `filedFromKey` may be sent beside it. It takes the list's next number, so its key is the list's key and a number (`TODO-3`), writes a `created` event (and an `assignee_changed` one where it was given to somebody), and stands at the bottom of the leftmost column that is neither done nor deferred, in the list's inbox (no `inbox_changed` event) - or, for a split, right after the first, placed or in the inbox as the first is. `400` for a missing or long title, a bad date, a person who does not exist or is not on the list, a key's id, a bad `askedBy` or `source`, a `filedFromKey` that names a todo, a list's issue or nothing the caller can see ("there is no {key}"), a `splitFromKey` sent beside any of the fields it takes from the first, and one naming another list's todo, a board issue or nothing ("{key} is not a todo in {list}"). `403` for a `splitFromKey` sent by a key. `409` for a `splitFromKey` naming a closed todo. Any member may add one, an owner or not. `404` for a list the caller cannot see, and for every key |
| GET | `/lists/{key}/todos` | key | `{ inbox, ranked, todayAfterKey }`, each a list of cards (`IssueCardDto`, as `GET /issues` answers), each with its `state` and `inboxAt`, and each in `ranked` with `today`: true where it is at or above the caller's [today line](lists-and-todos#the-today-line), false for every todo in the inbox and every todo below the line. `todayAfterKey` is the key of the todo the caller's line sits under, null where it is at the top. `?state=open` (the default) answers the open todos still in the inbox as `inbox`, newest first, and the rest as `ranked` in rank order, all of them unless `limit` is sent (`limit` and `offset` page `ranked` alone). For a closed state `inbox` is empty and `ranked` holds the page. `?state=done` and `?state=dropped` answer the closed ones, newest first: a done todo by its closed time, a dropped one (no closed time) by its latest `status_changed` event, or its updated time where it has none. `limit` is 50 unless sent and at most 200 for a closed state, and `offset` skips that many. `400` for another `state`, a `limit` under 1 or an `offset` under 0. `404` as for the POST |
| PUT | `/lists/{key}/today` | key | `{ afterKey? }` puts the caller's own [today line](lists-and-todos#the-today-line) just under that todo, and answers `200` with `{ todayAfterKey }`. An empty or missing `afterKey` puts it at the top, which means nothing is today. `400` with a sentence for a key that is not an open, placed todo of the list (one in the inbox, a closed one, another list's, or none), and nothing is written. It writes no event and leaves every todo's `updatedAt` alone. Any member may, for their own line only. `404` for a list the caller cannot see, and for every key |
| PUT | `/todos/{key}/place` | key | `{ afterKey?, beforeKey? }` places an open todo in its list's rank between the two named todos, or at the top, the bottom or after or before one alone, and answers `200` with the `IssueDto`. A todo in the inbox leaves it (`inboxAt` cleared, one `inbox_changed` event); one already placed is only re-ranked, and nothing is logged. `400` with a sentence for a neighbour that is not a todo of the same list, is closed, is still in the inbox or is the todo itself, and nothing is written. `409` for a closed todo. Any member may. `404` for a todo the caller is not a member of, a board issue's key and every key that does not hold the todo. A key that holds it is answered `403` with a sentence, and nothing is written ([a key's todos](#a-keys-todos)) |
| PUT | `/todos/{key}/inbox` | key | Sends an open todo back to its list's inbox, keeping its rank, and answers `200` with the `IssueDto` (`inboxAt` set, one `inbox_changed` event). A todo already in the inbox is answered unchanged and nothing is written. The `inbox_changed` event it writes is `{ from, to }`; a todo that goes back to the inbox because the ticket it waits on landed gets the same event with a `reason` too, `landed` or `shelved` (see [waiting on a ticket](lists-and-todos#waiting-on-a-ticket)), from the move of the ticket and not from this route. `409` for a closed todo. Any member may. `404` as for `PUT /todos/{key}/place` |
| PUT | `/todos/{key}/state` | key | `{ state, afterKey?, beforeKey? }` sets the todo to `open`, `done` or `dropped` and answers `200` with the `IssueDto`. The server picks the column: open is the leftmost column the board draws that is not terminal, done the leftmost terminal one that is not deferred, dropped the leftmost deferred one that is not terminal. Done sets `closedAt`, dropped leaves it empty, and reopening clears it. A change writes one `status_changed` event, carrying `state` (the state `to` reads as) and `fromState` (likewise for `from`, null where there was none) beside the usual `from`/`to`/`fromId`/`toId`; setting the state the todo already has writes nothing, and the updated time stays. A closed todo goes to the bottom of its column and leaves the inbox; a reopened one to the bottom of the open column and into the inbox, or, where `afterKey` or `beforeKey` names an open, placed todo of the list, between them, placed. A neighbour that no longer qualifies counts as absent. The board's gates never refuse it (a protected column, a full WIP section, a claim), and it announces nothing: no Slack message, no changelog task, no deferral note. `400` for another state or none. `409` with a sentence naming the missing kind where the board has no such column, and nothing changes. Any member may, an owner or not. `404` for a todo the caller is not a member of, a board issue's key and every key |
| POST | `/todos/{key}/handoff` | key | `{ to, note? }` hands an open todo to another member, or to the caller's own agent in the list, and answers `200` with the `IssueDto`. `to` is `{ kind: "person", id }` of a member of the list, never the caller, or `{ kind: "key", id }` of the caller's own agent in that list (see `PUT /lists/{key}/agent`) - and never any other key. One save: the assignee becomes `to` (its own `assignee_changed` event, sharing `PUT /issues/{key}/assignee`'s payload shape), `note`, where sent, is added as a plain comment (`commented` event), the todo goes to its list's inbox (`inbox_changed`, `inboxAt` set to now even if it was already there, so it lands newest first) - unless `to` is the agent, which does not look at an inbox, so the todo stays where it was, in the rank or in the inbox - and the todo's `given` records who gave it and, where there was a note, the comment's id. Where the todo is already `to`'s, only the note is written - no `assignee_changed`, no move to the inbox, and `given` is left as it was. `400` with a sentence for a `to` that is not `{ kind, id }`, that names a key that is not the caller's agent in the list ("a todo is given to a person on its list - not to a key", or, for another member's agent, that only its member gives it a todo), a person who does not exist, one not on the list, or the caller; and for a note over a comment's own character limit. `409` for a closed todo. Any member may hand one off. `404` for a todo the caller is not a member of, a board issue's key and every key |
| PUT | `/todos/{key}/waits/{ticketKey}` | key | Makes the todo wait on a board ticket and answers `200` with the todo's `IssueDto`, whose `dependsOnKeys` names it. The wait is a row of the table a board's dependencies are, the todo the one that waits: no table and no kind of link of its own. One `dependency_added` event on the todo, shaped as a board's (`{ from: null, to: "AER-12" }`); the ticket gets no event and its updated time stays. A todo may wait on several tickets. A wait that is already there writes nothing. `400` with `there is no {ticketKey}` where the key names no board issue the caller can see: a ticket outside their scope, a todo of any list and a key that is no key all read this way. `409` where the ticket stands in a terminal or a deferred column (it has already landed), and where the todo is done or dropped. Every refusal writes nothing. Any member may, an owner or not. `404` for a todo the caller is not a member of, a board issue's key and every key |
| DELETE | `/todos/{key}/waits/{ticketKey}` | key | Stops the todo waiting on the ticket and answers `200` with the `IssueDto`. One `dependency_removed` event on the todo (`{ from: "AER-12", to: null }`) and none on the ticket. Stopping a wait that is not there writes nothing, whether the ticket is one the todo never waited on or one the caller cannot see. Allowed where the ticket has landed. `409` for a todo that is done or dropped. Any member may. `404` as for `PUT /todos/{key}/waits/{ticketKey}` |
| POST | `/todos/changes` | key | `{ changes }` applies a [queue of changes](#a-queue-of-changes) in the order sent, each through the route that makes that write on its own and each saved on its own, and answers `200` with `{ results }`: one entry for each change, in the order sent, under the change's id. A change the same sender has sent before under the same id is not written again: it is answered `already_written`, or `clash` again where it held fields back. An `edit` or a `state` that says what a field held (`was`) is checked, and a field that holds something else is held back and answered `clash`: see [Fields that clash](#fields-that-clash). `401` for a caller who is not let in, `400` for a body that cannot be read, a change with no UUID for an `id`, and more than 500 changes, and in each of those nothing is written. A refused change is an entry, never a status. It takes lists as its siblings do: a change about a todo in a list the caller is not a member of is refused in the words of a todo that does not exist. A key may send a `comment` on a todo it has, and it is written as the single route writes it. Any other kind from a key is answered `refused` with that kind's own sentence - `closing, dropping or reopening a todo is a person's call, not an agent's - comment on it, or post a draft and it goes back to them` for a `state`, and so on for `edit`, `pick`, `place`, `assign`, `handoff`, `file`, `wait` and `unwait`; `time` and a split `make` keep their own, and `make`, `today` and `clock` name no todo and say "a key may only comment on a todo it has". The sentence is the same whether or not the key has the todo, and the rest of the queue goes through. A `comment` on a todo the key does not have is answered in the words of a todo that does not exist |

### A key's todos

A key that was let into a list reads the todos assigned to it, and nothing else of the list. A key has a todo
while the todo is assigned to the key and the key reaches the list, in any state: the moment either stops, the todo
is `404` to it again. For a todo it has, these answer a key as they answer a member:

- `GET /issues/{key}`;
- `GET /issues/{key}/comments`, and `POST /issues/{key}/comments` for a plain note, written under the key's name and marked as a key's;
  a question, an answer or a message on a todo is still `400`, and a [`draft`](#drafts) is the one comment that hands the todo back;
- `GET /issues/{key}/events`;
- `GET /attachments/{id}` and `GET /images/{id}` for a file the todo's description or Specification links.

Every other todo in the list is `404` to the key, and so is the list: `GET /lists` answers `[]`, and `/lists/{key}`, its todos and its members answer `404`. Every
other write answers the key `403` with one sentence, and nothing is written: see [what a key may not do](#what-a-key-may-not-do-to-a-todo). The board's reads (`GET /board`, `GET /issues`, `GET /search`, `GET /plan`, `GET /changelog`) and every route the loop calls never show a key's todo.

#### What a key may not do to a todo

A key may read a todo it holds, read its comments and its trail, comment on it, and post a [draft](#drafts). Nothing else. Any other write to
that todo answers the key `403` with one sentence, which says the act is a person's and what the key can do instead:

`closing, dropping or reopening a todo is a person's call, not an agent's - comment on it, or post a draft and it goes back to them`

The act in front of it changes with the route: handing a todo on, placing it in the rank, sending it to the inbox, changing it
(its title, notes, due date, who asked, where it came from, and every other field), deleting it, attaching a file to it, making it wait
on a ticket or stopping the wait, moving it, claiming it, setting who has it, and saying a draft was sent. Every other route that writes and names the issue in its path
is refused in the same shape, whatever it is for: a route added later is held without anyone listing it. A refused request writes nothing: no
field, no event, and the todo's updated time stays. A queue of changes answers each such kind `refused` in the same words. Keeping time and
splitting a todo keep the sentences they already had.

The answer is the same only for a todo the key holds. A todo it does not hold, a list, and a board issue are answered as they were: `404`
for what the key cannot see, and each board route's own answer for a board issue. The key learns nothing about what it cannot see.

`POST /issues` and the bulk edit refuse `type: "todo"` with `400` and a sentence saying a todo is added
to a list, and a list's id is no `projectId` to file on: it answers `404`, the same as for a project
nobody has. `GET /issues` and the other searches take no `todo` for `type`.

Every read of a todo carries a `state` (`open`, `done` or `dropped`), which its column's flags decide: a deferred column is `dropped`, a terminal one that is not deferred is `done`, any other is `open`. A board issue's `state` is null, and `IssueDto` and `IssueCardDto` both end with it, followed by `inboxAt`: when a todo entered its list's inbox, null once it is placed and always null on a board issue.

Every read also carries `given`: how the todo reached whoever has it now, `{ by, at, commentId }` where `by` is an assignee (`{ kind, id, name }`), `at` when, and `commentId` the note's comment, or null where there was none. It is null where the todo has no live assignee (see below), or the giver no longer resolves. It is set by every write that gives a todo to a person other than the giver - a hand-off, `PUT /issues/{key}/assignee`, the `assign` change in the queue, and the assignee named at birth (`POST /lists/{key}/todos`) - and cleared when a person takes a todo for themselves or it is set to nobody's. A todo given to the giver's own agent records the giver as a person, and `given` names that member.

A todo whose assignee is a key reads as nobody's - `assignee: null` and `given: null` on every read, with the todo open or done - once the key no longer reaches the todo's list: revoked, given to another person, its member off the list, or its agent row deleted. Nothing is written when that happens, so the row still names the key, the event trail still says who held it, and the key holds the todo again if it reaches again.

A todo answers these issue routes, for a member of its list and nobody else:

| Method | Path | For a todo |
|---|---|---|
| GET | `/issues/{key}` | The `IssueDto`, with `type: "todo"`, its `state` and no parent, children, pull request or claim, with `askedBy` and `source` where it holds them, and with `needsTicket` and `leftOutOfReport` (each false until set) |
| PATCH | `/issues/{key}` | `title`, `description`, `specification`, `dueAt`, `askedBy`, `source`, `needsTicket` and `leftOutOfReport`. A change to [either of the first two of those](#who-asked-and-where-from) writes `asked_by_changed` or `source_changed`, one to [`needsTicket`](#needs-a-ticket) writes `needs_ticket_changed`, and one to [`leftOutOfReport`](#left-out-of-the-clients-report) writes `left_out_of_report_changed`. `type`, `parentKey`, `projectId`, `statusId`, `readyAt`, `pullRequestUrl`, `filedFromKey`, `moveDescendants`, `wipOverride` and `openedWaitingPullRequest` are each `400` with a sentence, before any other check, and nothing is written |
| DELETE | `/issues/{key}` | Deletes it, with its comments and events |
| PUT | `/issues/{key}/comments/{id}/sent` | A person on the todo's list says a [draft](#drafts) on it was sent. See [Drafts](#drafts) |
| GET, POST | `/issues/{key}/comments` | A comment on a todo is a plain note, a [`repeat` ask](#repeat-asks), or a key's [`draft`](#drafts). A `question`, an `answer` or a `message` is `400`, and nothing is written or announced |
| GET | `/issues/{key}/time` | The [time kept](#time-on-a-todo) on it: `countedSeconds` in all, `people` and `stretches`. A board issue is a `404` |
| GET | `/issues/{key}/events` | The trail: `created`, `assignee_changed`, `inbox_changed` (a todo entering or leaving its inbox, with a `reason` of `landed` or `shelved` when a ticket it waited on landed), `commented`, `repeat_asked` (see [repeat asks](#repeat-asks)), `drafted` and `draft_sent` (see [drafts](#drafts)), `split` (see [splitting a todo](#splitting-a-todo)), and the edits, `asked_by_changed`, `source_changed` and `needs_ticket_changed` among them. A row carries `arrivedAt` where [a timed todo change](#a-queue-of-changes) made it differ from `at`. It takes the same `limit`, `before`, `kind` and `text` parameters as [on a board issue](#the-thread) |
| PUT | `/issues/{key}/assignee` | A member of the list, the caller's own agent in the list, or nobody. `400` with a sentence for any other person and for any other key, and a different sentence for another member's agent. A todo moved to the agent keeps its place and is not sent to the inbox. A person taken off the list (`DELETE /lists/{key}/members/{personId}`) is unassigned from their open todos in the same save, each with its `assignee_changed` event. A key is refused `403` for a todo it holds, in a sentence, and for a board issue with `key_not_accepted` |
| POST | `/issues/{key}/attachments` | Uploads a file onto the todo, as for any issue. A key is refused `403` with a sentence for a todo it holds |
| GET | `/attachments/{id}`, `/images/{id}` | Serves the file or image a todo's list holds |

Every other issue route answers a todo's key with `404`: the move, the bulk edit, the claim, pre-approval,
the playbook, questions, dependencies and human work. No issue can be retyped to `todo`, and none can name
a todo as its `parentKey`, its `filedFromKey` or its `projectId`'s project. Nothing a member does to a todo
sends a message to a Slack room or wakes a runner.

### A queue of changes

A person's phone sends every change it is holding in one request, and Hatch answers each one. The body is
`{ "changes": [ ... ] }`, at most 500 of them, and each change is an object: `{ "id", "kind", ...fields }`.

`id` is a UUID the sender makes, one for each change, and the answer to the change is under it. A change
with no id of its own that is a UUID cannot be answered, so it refuses the whole request (`400`, naming its
position, `change 3 has no id of its own`). `kind` is one of the fourteen below.

A change about a todo may also carry `happenedAt`, a time written the way it reads back
(`"2026-03-05T14:00:00Z"`, or with its own UTC offset) - anything else refuses the change, naming the
form. It is when the change happened, as against when it arrived: every event, comment or made todo the
change writes carries it as its own time, a close takes it as `closedAt` too, and a repeat answers from the
first `happenedAt` rather than taking a second. A time at or after Hatch's own clock is taken as the clock;
one before the todo was made is taken as the time it was made. Only `edit`, `comment`, `assign`, `handoff`, `state`,
`place`, `wait`, `unwait` and `sent` clamp against a todo this way - `make`, `today` and `pick` name none - and a timed one of those nine that
names a board issue instead is refused `there is no such todo`, the same as one that names a todo that is not
there; left out, or sent on a board issue with no time, a change reaches one exactly as it always has.

| `kind` | Fields | The single route it is |
|---|---|---|
| `make` | `list`, `fields`: `title`, `description`, `dueAt`, `assignee`, `askedBy`, `source`, `needsTicket`, `splitFromKey`, as the body of the add | `POST /lists/{key}/todos` |
| `edit` | `todo`, `fields`: each field as `{ "to": value }`, or `{ "was": value, "to": value }` to check it (`title`, `description`, `specification`, `dueAt`, `askedBy`, `source`, `needsTicket`, `leftOutOfReport`; a `was` sent with `needsTicket` is ignored, since a flag is last write wins, while one sent with `leftOutOfReport` is checked and must be `true` or `false`) | `PATCH /issues/{key}` |
| `state` | `todo`, `state` (`open`, `done` or `dropped`), optionally `was` (the state it was in), and for a reopened todo `afterKey` and `beforeKey` | `PUT /todos/{key}/state` |
| `place` | `todo`, `above`, `below`: up to five todos each, nearest first | `PUT /todos/{key}/place` |
| `comment` | `todo`, `body`, optionally `repeat`: an object, `{ "askedBy": { "name", "personId" }, "meeting" }`, every part optional and `{}` valid, which makes the comment a [repeat ask](#repeat-asks). A `repeat` that is not an object is refused. A change that carries `draft` or `commentKind` is refused too, and so is a change of kind `draft`: a [draft](#drafts) is posted through the single route, and a phone never posts one | `POST /issues/{key}/comments` |
| `assign` | `todo`, `assignee` (`{ "kind": "person", "id" }`, or `null` for nobody; an empty object reads as nobody, and no `assignee` at all is refused). No `was`: the last write stands | `PUT /issues/{key}/assignee` |
| `handoff` | `todo`, `to` (`{ "kind": "person", "id" }`, or `"kind": "key"` with the id of the caller's own agent in the list), `note`, optionally `was` (who had it: `{ "kind", "id" }`, or `null` for nobody) | `POST /todos/{key}/handoff` |
| `wait` | `todo`, `ticket` (a board ticket's key). No `was`: a wait is there or it is not, so two people who ask for one never clash, and one asked for twice is written once | `PUT /todos/{key}/waits/{ticketKey}` |
| `unwait` | `todo`, `ticket`. No `was`, for the same reason | `DELETE /todos/{key}/waits/{ticketKey}` |
| `sent` | `todo`, `comment`: the id of the [draft](#drafts), a whole number. No `was`: two people who both say a draft was sent say the same thing, so it is written once and never clashes | `PUT /issues/{key}/comments/{id}/sent` |
| `today` | `list`, `after`: a todo, or empty for the top | `PUT /lists/{key}/today` |
| `file` | `todo`, `project` (a board's key), `type?` (`work` where left out or blank), `title?`, `description?` | `POST /issues`, filed from the todo; then the todo waits on the ticket; then its `needsTicket` is cleared |
| `pick` | `change` (the id of the held-back change), `field`, `keep` (`mine` or `theirs`) | Answers a clash. No single route - see [Picking a side](#picking-a-side) |
| `time` | `todo`, `startedAt`, `ranSeconds`, optionally `countedSeconds` | Keeps a stretch of the caller's time. No single route - see [Time on a todo](#time-on-a-todo) |
| `clock` | `on`: `true` or `false`. No `todo`, and no `was`: it names a setting of the sender's own, never a todo | `PUT /me/clock`. A key is refused with the queue's own sentence, `a key may only comment on a todo it has`, as for every kind but `comment`. Its answer's `key` is the empty text |

A change runs the same code as its route. It refuses what the route refuses, in the route's words, and writes
the events the route writes: a test for each kind sends one write through both doors and compares them. So who
may do what is the routes' own, and a key is refused every change but a `comment`, in the sentence its kind keeps (see [what a key may not do](#what-a-key-may-not-do-to-a-todo)). `pick` and `time`
have no route of their own and are described under their own headings.

A `file` files a ticket from a todo, once, when the change arrives, and makes the todo wait on it. The ticket takes the
`title` and `description` the change carries, and the todo's own where it carries none: a text that is sent is used, even
if empty, and one that is absent or `null` is the todo's. The ticket is filed from the todo and lands where
`POST /issues` puts a ticket, with every rule that route has, so a blank title is refused. The todo then waits on the new
ticket, as `PUT /todos/{key}/waits/{ticketKey}` makes it wait, except that a ticket just filed is never refused as already
landed. Last, where the todo's `needsTicket` is set it is cleared, and writes one `needs_ticket_changed` event; where it was
not set, no event is written. A todo may be filed from more than once: each `file` files a ticket, and the todo waits on each.
The same change sent again files nothing, adds no wait, and answers the same key.

It is refused, and nothing is written, where the project is a list, where the person may not file into it, where the todo
is gone, or where the todo is done or dropped: its sentence says to reopen it first. Only the title and the description
reach the board. A reader outside the todo's list sees the ticket with no filed-from, and no asker, quote, link, list name
or todo key anywhere on it or its events.

A todo is named by its key (`TODO-3`) or, for a todo made earlier in the same request, by the `id` of the
change that made it. A key never parses as a UUID, so one field serves for both. An `edit` sends each field
as `{ "to": value }`, and may add `"was"` beside it, what the field held when the sender last saw it (see
[Fields that clash](#fields-that-clash)); a `to` of `null` is refused, and a field that a todo has not got is refused by name.

A `place` names the todos it was put between, because by the time it arrives the rank has moved on. Hatch uses the
nearest one above that is still an open, placed todo of the list as `afterKey`, and the nearest one below as
`beforeKey`. A name that no longer qualifies, or that names a todo never made, is passed over. With none left on
either side the todo goes to the top of the list's rank. Naming more than five on a side is refused. The rank is
never compared, so two people who place the same todo never clash: the change that arrives last stands.

The answer is `{ "results": [ { "id", "outcome", "key"?, "reason"?, "held"?, "keptSeconds"? } ] }`, one entry for each change, in the order sent.

| `outcome` | Carries | Meaning |
|---|---|---|
| `written` | `key`, `keptSeconds` for a `time` | The change was written. `key` is the todo's, the new todo's for a `make`, the list's for a `today`, and the new ticket's for a `file` |
| `already_written` | `key`, `keptSeconds` for a `time` | The same sender sent this change before, under the same id, and it was written then. Nothing is written now. `key` is the one the first answer carried, the list's for a `today`, the ticket's for a `file`. A client treats it as it treats `written`. A `time` change answers with the `keptSeconds` its first answer carried |
| `clash` | `key`, `held` | Some fields of the change were held back because they held something other than what the sender saw, and the rest were written. `held` lists the fields held, each with the value sent, the value there now, who put it there and when. A client treats it as `written` for the fields that are not in `held`. See [Fields that clash](#fields-that-clash) |
| `refused` | `reason` | Nothing was written for this change, and nothing is left behind, so sent again it is judged again. `reason` is a sentence |

Each change is saved on its own. A change that is refused, or that fails, leaves every change before it written and
does not stop the ones after it. One that throws is answered `refused` with `that change could not be written - send
it again`, and is logged. An unknown `kind`, a change with none, and an `id` an earlier change in the request already
used are each a `refused` entry. A change that names a todo by the id of a `make` that was refused is refused too,
with `that todo was never made`; one that names an id that none of the sender's makes has is refused with `no change
of yours that makes a todo has that id`. A todo that does not exist, and one in a list the caller is not a member of,
are refused in the same words: `there is no such todo`, and for a list `there is no such list`. A new todo and a comment
are never refused because somebody else changed something.

The whole request is refused in three cases only, and nothing is written: the caller is not let in (`401`), the body
cannot be read (`400`), and it carries more than 500 changes (`400`, and the sentence names the limit).

#### Sending a change again

A phone whose signal drops in the middle of sending can send the same queue again, and nothing is doubled. The sender
and the `id` together name a change: the same `id` from a different sender, a person or a key, is a different change and
is written. Hatch keeps a record of every change it has written, for good, because a phone keeps its queue through any
number of launches and may send it again weeks later. A todo that a change made may be named by that change's `id` in any
later request from the same sender, and deleting the todo does not let the change that made it make a second one: the
repeat is still `already_written`. Two requests that carry one change at the same moment end with one write, and the
other is answered `already_written`. An `id` used twice in one request is still a refused entry.

#### Fields that clash

Two people who change different things on one todo both keep their change. Only a change to the very same field is held
back for a person to decide.

An `edit` or a `state` may say, for each field it names, what the field held when the sender last saw it. It is
`"was"`, beside `"to"`: `{ "was": "Sweep", "to": "Sweep the hall" }` for a field of an `edit`, and a top-level
`"was": "open"` for a `state`. A `was` of `null` says the field held nothing. No `was` says not to check, and the field
is written as it always was.

For each field with a `was`, Hatch does one of three things:

| The field holds | What Hatch does |
|---|---|
| the `was` | Writes the new value, with its event |
| the new value already | Writes nothing and adds no event. It is not a clash, since nobody was overwritten |
| anything else | Holds that field back, and writes nothing to it |

The other fields of the same change are written, each with its event. A change with any held field is answered
`clash`, with its `key` and the fields held; any other change is answered as before.

```json
{ "id": "…", "outcome": "clash", "key": "TODO-1",
  "held": [ { "field": "title", "sent": "Sweep the hall", "now": "Sweep the church", "by": "Mary", "at": "2026-12-05T12:00:00+00:00" } ] }
```

| Member of a held field | Meaning |
|---|---|
| `field` | `title`, `description` (the notes), `specification`, `dueAt`, `askedBy`, `source`, `state` or `assignee` |
| `sent` | The value the change would have written, as it was sent. Present when `null` |
| `now` | What the field holds, in the form the todo reads it. Present when `null`, which says it holds nothing |
| `by`, `at` | Who made the change that put `now` there, and when it happened |

`by` and `at` are those of the newest event that wrote the field, found by the event's id and not by its time: a change
made offline can arrive late and carry an old `at`. For a field nobody has changed they are those of the change that made
the todo.

A place in the rank and a today line are never checked: two people who place one todo never clash. An `assign` carries
the assignee too, and it never holds back, so two people who assign one todo never clash. A `handoff`'s own `was` is the one place the assignee is checked: a clash there holds back the whole hand-off, not
just the field, since a note with no todo to go with it, or a todo moved to the inbox with no note, would be worse than
neither. Values compare the way the write stores them. A title and a specification
ignore the spacing around them; a due date written two ways is one date; `askedBy` and `source` compare trimmed, and an
empty object is the same as none. The notes are stored as sent, so they compare whole, spacing included. A `was` of `null`
for the notes or the specification is the same as an empty text. The `was` of a `state` is `open`, `done` or `dropped`,
and never `null`.

A `was` that cannot be read refuses the whole change, in a sentence naming the field, and so does a `to` that is a due date or
a source that cannot be read. A held field is not checked for its value: only the fields that will be written go to the
route, so one it refuses refuses the whole change, held fields and all, and no clash is kept. A blank `title` is not
judged, as the route ignores it.

Two changes to one field of one todo that arrive at the same moment end with one written and the other held back, never
both written. A change that was held and is sent again is answered `clash` again with the same fields, and is not judged a
second time. A `PATCH` or a `PUT` through a single route takes no `was` and stays as it is, the last write standing, so a
direct edit and a queued one can still cross.

#### Picking a side

A person asked about a `clash` answers it with `pick`: `{ "id", "kind": "pick", "change", "field", "keep": "mine" | "theirs" }`.
`change` is the `id` of the change that was held, exactly as it clashed - no `todo` is sent, since the held change's own
record names it. `field` is one of the fields it held - `title`, `description`, `specification`, `dueAt`, `askedBy`,
`source`, `leftOutOfReport`, `state` or `assignee` - and `keep` is `"mine"`, the sender's own value, or `"theirs"`, the one there now. Only
the sender of the held-back change may pick it, and a `change` or `field` that names no held change of that sender's is
refused in one sentence, the same for both, so a pick cannot be used to learn whose change it was.

Keeping `"theirs"` leaves the field alone. Keeping `"mine"` writes the sender's value, the same way the clash's own kind
would have, as long as the field still holds what the clash named as there; where it has changed again since, nothing is
written and the pick is answered `clash` itself, with a fresh `held` naming the value there now - which can in turn be
picked, by this pick's own `id`. Where the field already holds the value being kept, nothing is written, but the pick still
counts as answered - except `assignee`, where the todo already being the sender's recipient still posts the hand-off
again, so its note still arrives.

Keeping `"mine"` on `assignee` posts the whole hand-off again - the `to` and the `note` the original `handoff` change
carried - through `POST /todos/{key}/handoff`, so the note that clashed alongside it still arrives.

Either way, once a side is kept, Hatch adds a comment on the todo naming the value not kept, whose it was and when it was
made: `Mary's title, set 5 Dec 2026 at 12:00 UTC, was not kept:`, a blank line, then the value. A value with nothing in it
reads `nothing`. The comment's author is whoever picked. A value too long for one comment (over the 100,000 characters a
comment takes) runs on into further comments that open `(continued)`, cut only between whole characters and never inside
one; the route trims each comment, so whitespace right at a cut is dropped. The field's write, where there is one, and the
comment are saved together - either both land or neither does.

Picking the same field of the same held change a second time, under the same `id` or a new one, writes nothing and is
answered `already_written`. A `pick` names no `todo`, so a `happenedAt` it carries is not clamped against one.

### Time on a todo

A person's time on a todo is kept by Hatch, and whoever can read the todo can read how much time it has had. The
phone keeps the clock and sends each stretch as a `time` change in [the queue](#a-queue-of-changes):

```json
{ "id": "…", "kind": "time", "todo": "TODO-3", "startedAt": "2026-12-05T11:00:00Z", "ranSeconds": 1500, "countedSeconds": 1200 }
```

| Field | Meaning |
|---|---|
| `todo` | The todo, by its key or by the `id` of the change that made it earlier in the queue, as every change names a todo |
| `startedAt` | When the stretch started, written as a time reads back (`"2026-12-05T11:00:00Z"`, or with its own UTC offset). It is the time of the stretch: a `happenedAt` sent with it has no effect |
| `ranSeconds` | How many whole seconds the clock ran. A whole number, at least 1 |
| `countedSeconds` | How many of those seconds count. A whole number, at least 1 and never more than `ranSeconds`. Left out, it is `ranSeconds` |

The answer is `written`, or `already_written` for a change sent again under the same `id`: a stretch is written once.
Time never clashes, so it is never `clash`. Each of a person's minutes is kept once: a stretch covers the time from its
`startedAt` for as long as it counted, and where that is time already kept for the same person, on any todo in any list, that part is cut out and
only the rest is kept, so the first stretch to arrive keeps the minutes and one that arrives later never changes it. The answer, and the answer to
its resend, carries `keptSeconds`: how many seconds were kept, 0 where the stretch lay wholly inside kept time. A piece under ten seconds is
not kept, and two people's time is never cut against each other. The change has no field for a person: the time is always the caller's. It
is refused, with its sentence in `reason` and nothing written, and the rest of the queue goes through, where:

- the caller is a key, or a runner with no key that names itself: `keeping time is a person's own, not an agent's`;
- the todo is not there, or is in a list the caller is not a member of: `there is no such todo`;
- the issue is not a todo: `only a todo takes time`;
- `ranSeconds` or `countedSeconds` is not a whole number, is zero or less, or `countedSeconds` is more than
  `ranSeconds`, judged on the numbers as sent;
- the stretch has not happened yet, once cut to the clock: `that stretch has not happened yet`.

A `startedAt` ahead of Hatch's own clock is taken as the clock, and a stretch that would end after the clock is cut
to end at it, `countedSeconds` with it. A todo that is done or dropped still takes time. A stretch is not an event
of the todo and does not change the todo's `updatedAt`; nothing built for the board reads it. While
[Peck](peck#turn-it-off-and-on) is off the change is refused with the sentence the other routes use.

`GET /issues/{key}/time` reads it, for a member of the todo's list:

```json
{ "countedSeconds": 2700,
  "people": [ { "personId", "name", "countedSeconds": 1500 } ],
  "stretches": [ { "personId", "name", "startedAt", "ranSeconds", "countedSeconds" } ] }
```

`countedSeconds` is every counted second on the todo. `people` is each person's share, the most first and then by
name. `stretches` is every stretch, newest `startedAt` first, not paged. `name` is null where the person is gone.
It is a bare `404` for an issue that is not a todo, a todo that is not there, a todo in a list the caller is not a
member of, and every key. While Peck is off it answers `403`. `GET /lists/{key}/full` carries the same totals on each
todo, as `countedSeconds` and `countedByPerson` (a list of `{ personId, name, countedSeconds }`, ordered as `people`
is), and its `mark` moves when a stretch is kept.

### Who asked, and where from

Two fields only a todo has. A `PATCH /issues/{key}` that names either on any other issue is `400` with a
sentence, and nothing is written.

| Field | Shape | Rules |
|---|---|---|
| `askedBy` | `{ name?, personId? }` | `name` is trimmed, otherwise kept as written, and at most 240 characters. `personId` names a live person, who need not be on the list; with no `name`, theirs at the time is taken. Naming a person shows them nothing |
| `source` | `{ kind, quote?, link?, name? }` | `kind` is `meeting`, `slack`, `email` or `other`, and is required beside a quote, a link or a name. `quote` is plain text of at most 2,000 characters, trimmed and otherwise stored as typed. `link` is an absolute `http` or `https` address of at most 500 characters. `name` is the meeting, channel or thread it came from, trimmed and otherwise stored as typed, at most 200 characters |

A field left out is left alone. One sent with nothing in it, `{}` or every member blank, clears it, and
each object is written whole. An unknown `kind`, a `personId` that names nobody, a link of any other
scheme and a value over its length are each `400` with a sentence, and nothing is written.

Both are on the `IssueDto` that `GET`, `PATCH`, the add and the state write answer, and are `null` or absent where the
todo does not say. The cards of `GET /lists/{key}/todos` do not carry them. The read drops the
`personId` of a person since deleted and keeps the name.

A patch that changes one writes one event, `asked_by_changed` or `source_changed`, with payload
`{ from, to }`, each side the object or `null`. Sending the value a todo already reads as writes nothing.

### Repeat asks

A todo that somebody asks for again takes a comment of kind `repeat`, through `POST /issues/{key}/comments` or as
a `comment` change with a `repeat` object in [the queue](#a-queue-of-changes). It takes `askedBy`
(`{ name, personId }`, read as it is [above](#who-asked-and-where-from)) and `meeting`, the meeting's name, trimmed,
at most 200 characters, and blank is none. Both are optional: an ask of nobody in no meeting is valid. The route
writes one `repeat_asked` event, in place of `commented`, with payload `{ askedBy: { name, personId } | null,
meeting: string | null }`. A key may write one. On a board issue the kind is `400` ("only a todo can be asked for
again"), and so are `askedBy` or `meeting` beside any other kind; nothing is written. `happenedAt` on a queued
change is when it was asked, and stamps the comment and the event.

**The number of times a todo was asked is one plus its `repeat` comments.** The first ask is the todo's making and
has no comment of its own.

### Drafts

A key posts what it wrote as a comment of kind `draft`, through `POST /issues/{key}/comments` with `"kind": "draft"`. A draft is an agent's answer, kept on the todo: Hatch never sends it anywhere.

- **Who and where.** Only a key posts one, and only on a todo it has ([a key's todos](#a-keys-todos)). A person is `400` ("a draft is an agent's - a person writes a comment"), a draft on a board issue is `400`, and a key that does not have the todo gets the `404` it gets for any other write. A draft needs words and is held to the length a comment is. `askedBy`, `meeting`, `answersId` and `options` beside it are `400`, as they are beside any plain note.
- **Posting it hands the todo back.** In the same save, who has the todo becomes the person the key belongs to, the todo goes to the top of their inbox (`inboxAt` is now), and `given` names the key, the time and the draft. The key belongs to no one now, or its person is gone: `400`, and nothing is written.
- **The trail.** One `drafted` event, in place of `commented`, with an `assignee_changed` and an `inbox_changed` event, all at one time. A draft sent to a todo that was done or dropped meanwhile is kept and the todo goes back to the person, but it stays closed and out of the inbox, with no `inbox_changed`: a key never reopens a todo.
- **After it.** The key no longer has the todo, so its next read of it is `404`. The post answers with the comment, of kind `draft` and author kind `key`. Every read of comments carries `kind`, the one the phone copies included.
- **Saying it was sent.** A person on the todo's list marks a draft with `PUT /issues/{key}/comments/{id}/sent`, or with a `sent` change in a [queue](#a-queue-of-changes). It records only that the person said so: the comment gains `sentAt` and `sentBy`, and the trail one `draft_sent` event (payload `{ commentId }`). Nothing is sent, and the todo stays as it was - open if it was open. Every read of a comment carries `sentAt` and `sentBy`, both null until somebody says it. Said again, or by another person, it is written once: the draft is answered as it stands, with no second event and the first person's name kept. Only a draft takes it - any other comment, or one on another todo, is `400` (`only a draft can be marked sent`) - and only a person: a key is refused `403` in a sentence for a todo it holds (see [what a key may not do](#what-a-key-may-not-do-to-a-todo)), and finds nothing for one it does not. A person outside the list finds no such todo.
- **What it does not do.** A plain comment from a key hands nothing back, so a key may leave notes as it works and post one draft at the end. A draft sends nothing to a Slack room, wakes no runner and mails nothing.

### Needs a ticket

A todo also carries a yes-or-no flag, `needsTicket`, that says a person wants a ticket filed for it. It is a
todo's alone, and setting it files nothing: it is only read, by the screens and by Hatch itself.

`GET /lists/{key}/full`, the `IssueDto` of a todo and the add all carry it, `false` until it is set. On any
issue that is not a todo the `IssueDto` shows it as `null`. The add takes it as `needsTicket`, and
`PATCH /issues/{key}` sets it to `true` or to `false`; a field left out is left alone, and there is nothing to
clear. Filing a ticket from the todo through the queue's `file` change sets it to `false`. A patch that changes it writes one `needs_ticket_changed` event with payload `{ from, to }`, each side a
boolean, and sending the value the todo already holds writes nothing. A patch naming it on an issue that is not a
todo is `400` with a sentence, before any other check, and nothing is written.

The queue's `make` and `edit` changes take it too, with no other change to that route. Since a flag is last write
wins, a `was` sent beside it is ignored, as it is for any field with no row of its own: no change to it is ever a
clash.

### Left out of the client's report

A todo also carries a yes-or-no flag, `leftOutOfReport`, that says it is left out of the report a person sends a
client. It is a todo's alone, and setting it hides the todo from nothing: it is only read, by the screens and by
whatever builds a report.

`GET /lists/{key}/full` and the `IssueDto` of a todo carry it, `false` until it is set. On any issue that is not a
todo the `IssueDto` shows it as `null`. `PATCH /issues/{key}` sets it to `true` or to `false`; a field left out is
left alone, and there is nothing to clear. The add does not take it: a todo is left out later, from its own page, and a
new todo always reads `false`.

A patch that changes it writes one `left_out_of_report_changed` event with payload `{ from, to }`, each side a boolean.
Sending the value the todo already holds writes nothing, no event, and does not move the todo's `updatedAt`. A patch
naming it on an issue that is not a todo is `400` with the sentence `only a todo can be left out of a report - leave
leftOutOfReport out`, before any other check, and nothing is written. A key does not reach a todo at all, so a key's
patch is `404`, as for every other field of one.

The queue's `edit` change takes it, and unlike `needsTicket` it is checked for a [clash](#fields-that-clash): a `was`
sent beside it must be `true` or `false`, and any other value, `null` included, is `refused` in a sentence naming the
field. Two people who flip it at once are not both written, and a person who is held back can [pick a side](#picking-a-side).

### Splitting a todo

`POST /lists/{key}/todos` and the queue's `make` take `splitFromKey`, the key of an open todo of the same list (or,
in the queue, the id of a `make` that made one earlier in the request). It makes a second todo, a peer of the
first: the second takes the first's asker, source, due date and holder, and the request sends only a title - any
of `description`, `dueAt`, `assignee`, `askedBy`, `source`, `needsTicket` or `filedFromKey` sent beside it is `400`
with a sentence, and nothing is written. The second's own description and `needsTicket` are empty, and its
`given` is null: it is carried from the first, not given to whoever holds it.

The second stands right after the first in the list's rank - placed where the first is placed, in the inbox
where the first is - and a member's [today line](lists-and-todos#the-today-line) that sat under the first now
sits under the second, so it is not carried above a todo the line had already passed. One save writes a `split`
event on each: `{ from: "<first key>" }` on the second and `{ into: "<second key>" }` on the first, and the
first's updated time moves. The first's own title, description and every other field are untouched - splitting
writes no edit on it.

`splitFromKey` is a person's own: a key is `403` with `splitting a todo is a person's own, not an agent's`,
checked before anything is read. A key that names no todo of the list - another list's, a board issue's, or
none - is `400` with `{key} is not a todo in {list}`; one that names a closed todo of the list is `409`.

## Chat

The chat workspaces Hatch is connected to, the projects each is bound to, the
channels set up as rooms, a test message to one, and when a room's progress
report posts. Every route but one is an admin's and a person's alone: a key is
refused with `403`, since a bot token can speak for the install. The one is the
read of the report schedules, which anyone who may read the board may take, a
key included; it carries no token and no channel id. The token goes in and never comes back out: a workspace reads
as `hasToken`, with no token field at all, and it is stored protected, never as
written.

A workspace names no project of its own, but can be bound to several; a room
takes its chosen projects from that bound set. `projectIds` on a workspace or a
room is always the caller's own view - a project outside their scope is never
listed, counted or touched.

| Method | Path | Who | What it does |
|---|---|---|---|
| GET | `/chat/workspaces` | **admin** | Every connected workspace, oldest first, `[{ id, provider, externalId, name, hasToken, hasAppToken, appTokenUnreadable, createdAt, projectIds, typeEmoji, filingEmoji, joinPublicChannels }]`. `hasAppToken` says an app-level token is held; `appTokenUnreadable` says one is stored that the current key cannot open, which reads as not held |
| POST | `/chat/workspaces` | **admin** | Connects the workspace a bot token belongs to; body `{ token }`. The token is checked with the chat service first, and the service names the workspace. The token is stored sealed under `HATCH_SECRET_KEY`. `400` for a blank token or one the service refuses, with its sentence; `400` naming `HATCH_SECRET_KEY` when none is set, before the token is sent to the chat service; `409` for a workspace already connected |
| PUT | `/chat/workspaces/{id}/token` | **admin** | Replaces a workspace's token with one for the same workspace, and refreshes its name; body `{ token }`. Sealed the same way. `400` as for connecting, including the one naming `HATCH_SECRET_KEY` when none is set; `404` for an unknown id, `409` for a token that belongs to another workspace, which keeps the old one |
| PUT | `/chat/workspaces/{id}/app-token` | **admin** | Stores, or replaces, a workspace's app-level token, the `xapp-` token Hatch will open its connection to Slack with; body `{ token }`. Slack is asked whether it accepts the token first, and one it refuses is not stored. Sealed the same way as the bot token, under its own row name, and never returned. Answers the workspace, as the list does. `400` for a blank token, one that does not start with `xapp-` (Slack is not asked), or one Slack refuses, with a plain sentence; `400` naming `HATCH_SECRET_KEY` when none is set, before Slack is asked; `404` for an unknown id. Replacing the bot token keeps it |
| DELETE | `/chat/workspaces/{id}/app-token` | **admin** | Clears a workspace's app-level token; `204`, also when none was set, or `404` for an unknown id |
| PUT | `/chat/workspaces/{id}/type-emoji` | **admin** | Sets how the workspace's messages name an issue's type, as `{ pattern }`: an emoji name with `{type}` where the type goes, such as `issue-{type}` for custom emoji uploaded as `:issue-task:` and the rest. Colons around it are taken off. Empty or null clears it, and the standard emoji come back. `200` with the workspace, carrying `typeEmoji`; `400` with a sentence for a pattern with no `{type}`, one that is not lower-case letters, numbers, hyphens and underscores, or one over 100 characters; `404` for an unknown id |
| PUT | `/chat/workspaces/{id}/filing-column` | **admin** | Sets the column the workspace's chat tickets are born in, as `{ statusId }`. Null clears it, and they are born in the column marked for filing again, or the leftmost where none is. `200` with the workspace, carrying `filingStatusId`; `400` "No such column." for an unknown column; `400` with a sentence for a deferred column or a done column, since a program's issues are not born in either; `404` for an unknown workspace. A column deleted later clears the setting |
| PUT | `/chat/workspaces/{id}/filing-emoji` | **admin** | Sets the emoji that files a ticket from a message: adding it as a reaction files the message's text; body `{ name }`. Colons around it are taken off. Empty or null clears it, and no emoji files one. `200` with the workspace, carrying `filingEmoji`; `400` with a sentence for a name that is not lower-case letters, numbers, hyphens, underscores and plus signs, one over 100 characters, or `white_check_mark`, the one Hatch puts on a message once it has filed it; `404` for an unknown id |
| PUT | `/chat/workspaces/{id}/join-public-channels` | **admin** | Sets whether the workspace's app joins every public channel on its own, as `{ on }`. Off until set. Nothing is asked of the chat service here: Hatch joins the channels while it is listening to the workspace. Turning it off leaves the app in the channels it joined. `200` with the workspace, carrying `joinPublicChannels`; `404` for an unknown id |
| DELETE | `/chat/workspaces/{id}` | **admin** | Removes a workspace, and in the database whatever hangs off it; `204`, or `404` for an unknown id |
| GET | `/chat/manifest` | **admin** | `{ provider, manifest }`: the app manifest as the JSON text to paste into the chat service's own screen when making a new app |
| GET | `/chat/workspaces/{id}/manifest-changes` | **admin** | `{ additions }`: each `{ path, lines }` is JSON the workspace's app lacks and the place in its manifest it goes, read from the chat service each time; empty when it lacks nothing |
| GET | `/chat/delivery` | **admin** | `{ linksOn, workspaces }`: per workspace, `{ workspaceId, waiting, dropped, lastSaid, lastSaidAt, failingSince, listeningSince, listenFailingSince, listenLastSaid }`, counted through the message query filter, so a scoped admin does not count messages about a project hidden from them. A report's PDF counts too, under its workspace: in `waiting` while its bytes are held and not yet uploaded, and in `dropped` once Hatch has given up on it or could not make it, so a dropped report with a file counts two. A refused upload, and a PDF that could not be made, are written to `lastSaid` and `lastSaidAt` and leave `failingSince` alone. `listeningSince` is when Hatch last opened its listening connection, null until one has and while it is down; `listenFailingSince` is when the run of failed attempts began, null while listening works; `listenLastSaid` is the sentence the last failed attempt gave, null when there is none (for an unreadable app token it is Hatch's own sentence, not Slack's). `linksOn` is whether `HATCH_PUBLIC_URL` is set. Its own route because the numbers move every few seconds |
| PUT | `/chat/workspaces/{id}/projects` | **admin** | Replaces the set of projects a workspace is bound to, with what the caller can see; body `{ projectIds }`. Answers the bound ids. A hidden binding survives untouched. `400` "unknown project" for an id that is unknown or hidden, `404` for an unknown workspace |
| GET | `/chat/workspaces/{id}/channels` | **admin** | Every channel the workspace's token can see, read from the chat service each time, `[{ id, name, isPrivate, isMember }]`. `404` for an unknown workspace, `409` if the token cannot be read, `502` with the service's sentence for a refusal |
| GET | `/chat/workspaces/{id}/rooms` | **admin** | Every room set up on the workspace, oldest first. `404` for an unknown workspace |
| POST | `/chat/workspaces/{id}/rooms` | **admin** | Sets a channel up as a room; body `{ channelId, channelName, changelog, questions, problems, unownedProblems, allProjects, projectIds, filesMessages }`; `filesMessages` is optional, `false` when left out, and files a ticket from every message a person posts in the channel. `404` for an unknown workspace, `409` for a channel already a room there, `400` "unknown project" for a chosen id not bound to the workspace |
| PATCH | `/chat/rooms/{id}` | **admin** | Changes a room's switches, its `filesMessages` flag, its `allProjects` flag, or its chosen projects; a field left out of the body leaves it as it was. `404` for an unknown room, `400` "unknown project" for a chosen id not bound to the room's workspace |
| DELETE | `/chat/rooms/{id}` | **admin** | Removes a room, and in the database whatever it chose; `204`, or `404` for an unknown id |
| GET | `/chat/links` | **admin** | Every person's Slack links, `[{ id, personId, workspaceId, workspaceName, memberName, state, expiresAt }]`, by person name, then workspace name. `state` is `waiting` or `linked`, and `expiresAt` is null once linked. Never carries a member id, a conversation id or a secret. Links of people who have been removed are deleted first and not listed. Not narrowed to a scope: a link names no project |
| DELETE | `/chat/links/{id}` | **admin** | Removes anybody's link, waiting or confirmed; `204`, or `404` for an unknown id. Nothing is sent to it afterwards, a waiting link's secret stops confirming, and the person can link again from Settings. An admin has no route to make or confirm a link for somebody else |
| POST | `/chat/rooms/{id}/test` | **admin** | Sends one fixed, anonymous test message to the room's channel, `{ delivered, reason }`. `404` for an unknown room, `409` if the token cannot be read; a service refusal answers `200` with `delivered: false` and the sentence |
| GET | `/chat/report-schedules` | **anyone** | One row for each room that carries a project the caller may see, oldest workspace first and then oldest room: `[{ roomId, channelName, workspaceId, workspaceName, projects, carriesOthers, changelog, questions, problems, schedule, lastPost }]`. `projects` is the keys of the projects the room carries that the caller may see; `carriesOthers` is whether it carries more. `schedule` is `null` for a room with none, else `{ every, weekday, at, timeZone, written, setBy, setAt, nextPostAt, nextCovers: { from, to }, attachPdf }`; `attachPdf` is whether each post sends the report as a PDF under its message. `lastPost` is `null` for a room that has had no scheduled post sent, else `{ at, covers: { from, to } }`: when the room's last scheduled post that was sent was composed, which is where `covers.to` ends, and the period it covered. `projectId`, repeatable, keeps the rooms that carry one of those projects, as it narrows `/ambitions`; each row still lists all the projects it carries that the caller may see. A room that carries none the caller may see is left out. The row has no channel id, no token and no part of one. Open to a key |
| PUT | `/chat/rooms/{id}/report-schedule` | **admin** | Sets a room's progress-report schedule, or replaces it; body `{ every, weekday, at, timeZone, written, attachPdf }`, the first five needed. `attachPdf` is optional: left out or `null` is `false`, and a save replaces the whole schedule, so a body without it turns it off. `every` is `1`, `2` or `4` weeks; `weekday` is an English day name, `friday`, read without regard to case and answered in lower case; `at` is `HH:mm` on the 24-hour clock in the zone; `timeZone` is a name the server knows, `Europe/Berlin`; `written` is `client` or `team`. Works out the next post afresh from now, and answers the room's row as `GET /chat/report-schedules` gives it. The room's switches and projects are left as they were. `404` for an unknown room and for a room that carries no project the caller may see, first; then `400` with one sentence for the first field that fails, in the order `every`, `weekday`, `at`, `timeZone`, `written`; the sentence for a zone names it. Refused to a key with `403` `key_not_accepted`, and to a person who is not an admin with `403` |
| DELETE | `/chat/rooms/{id}/report-schedule` | **admin** | Removes a room's schedule and leaves the room as it was; `204`, also where there was none. `404` for an unknown room and for one that carries no project the caller may see. Refused to a key with `403` `key_not_accepted`, and to a person who is not an admin with `403` |
| POST | `/chat/rooms/{id}/report` | **admin** | Posts the progress report to this one room now, queued as one message of the kind `report`; body `{ written, every, timeZone, attachPdf }`, the first three needed. `attachPdf` is optional, `false` when left out or `null`; `true` prints the report once for the same projects and period and queues it with the message, which the sender uploads to the room's channel after the message has gone. A PDF that cannot be made does not refuse the post: the message is queued and the Chat screen says why. `written` is `client` or `team`; `every` is `1`, `2` or `4` weeks; `timeZone` is a name the server knows, `Europe/Berlin`. Answers `{ queued: true }`. It covers every project the room carries, read without the caller's scope (a room carries its workspace's bound projects under all projects, else its chosen ones), so the caller is shown none of it, and the period from the room's last scheduled post that was sent (with none, from midnight in the zone on the day 6, 13 or 27 days before today) to now, cut to the second. It goes to this room whatever its switches say, as its own message, and is sent, tried again and dropped as any message is. The room's schedule, its next post and its covers are not touched. Where no ambition is running in the room's projects and none finished in the period, nothing is queued and it answers `200` `{ queued: false, reason: "No ambition is running in this room's projects, and none finished in this period." }`. `400` with one sentence for the first field that fails, in the order `written`, `every`, `timeZone`, with the sentences the schedule gives; then `404` for an unknown room, `409` with `This room carries no project.` for a room that carries none, and `404` for a room that carries projects but none the caller may see. Refused to a key with `403` `key_not_accepted`, and to a person who is not an admin with `403` |
| POST | `/chat/rooms/{id}/flow-report` | **admin** | Posts the board's flow report to this one room now, queued as one message of the kind `flow`; body `{ everyHours, timeZone, includeWeek }`. `everyHours` is the period the velocity lines count, `1`, `2`, `3`, `4`, `6`, `8`, `12` or `24`, and `4` where left out; `timeZone` is needed and is a name the server knows, `Europe/Berlin`, whose clock the title reads and the charts are drawn in; `includeWeek` is optional and false where left out. Answers `{ queued: true }`. The message goes with one PNG file of the cumulative flow charts for the last 4 hours and the last 2 days, and the last 7 days where `includeWeek` is true, each equal to `GET /reports/cumulative-flow` for the room's projects over a window ending where the post's period ends; it is drawn once as the message is queued and, where it cannot be (no browser, no bundle, a render past its limit), the message goes without it and the file's row says why, as for a PDF. The message holds two velocity lines, equal to `GET /reports/velocity` for the room's projects with `bucketMinutes` of `everyHours` x 60 over the 7 days that end now (cut to the second, and clamped to the first ticket's creation), and the tickets the goose counts as stuck in those projects past its bound, longest first, at most ten and then "and N more" (`Hatch__GooseStuckMinutes` at `0` says the goose is not counting). It covers every project the room carries, read without the caller's scope, and goes to this room whatever its switches say, as its own message, sent, tried again and dropped as any message is. A message past 3,000 characters drops stuck lines from the last. Where no ticket in the room's projects changed column in the last 48 hours and none is stuck, nothing is queued and it answers `200` `{ queued: false, reason }`. `400` with one sentence for the first field that fails, in the order `everyHours`, `timeZone`; then `404` for an unknown room, `409` with `This room carries no project.` for a room that carries none, and `404` for a room that carries projects but none the caller may see. Refused to a key with `403` `key_not_accepted`, and to a person who is not an admin with `403` |
| GET | `/chat/rooms/{id}/report-schedule/next` | **admin** | When a schedule that is not saved would next post, `{ nextPostAt, nextCovers: { from, to } }`; `every`, `weekday`, `at` and `timeZone` in the query, checked as the `PUT` checks them (`written` is not asked). It saves nothing. The dialog draws its "Next post" line from this and from nothing else. `404` and `403` as for the `PUT` |
| GET | `/chat/flow-schedules` | **admin** | One row for each room that carries a project the caller may see, oldest workspace first and then oldest room: `[{ roomId, channelName, workspaceId, workspaceName, projects, carriesOthers, schedule }]`. `projects` is the keys of the projects the room carries that the caller may see; `carriesOthers` is whether it carries more. `schedule` is `null` for a room with none, else `{ everyHours, startsAt, timeZone, setBy, setAt, nextPostAt, nextIsDaily }`; `nextIsDaily` is whether the next post is the daily one. `projectId`, repeatable, keeps the rooms that carry one of those projects; each row still lists all the projects it carries that the caller may see. A room that carries none the caller may see is left out. The row has no channel id, no token and no part of one. Refused to a key with `403` `key_not_accepted`, and to a person who is not an admin with `403`, a key reading nothing here |
| PUT | `/chat/rooms/{id}/flow-schedule` | **admin** | Sets a room's flow-report schedule, or replaces it; body `{ everyHours, startsAt, timeZone }`, only `timeZone` needed. `everyHours` is `1`, `2`, `3`, `4`, `6`, `8`, `12` or `24`, and `4` where left out; `startsAt` is `HH:mm` on the 24-hour clock in the zone, and `09:00` where left out; `timeZone` is a name the server knows, `Europe/Berlin`. A save replaces the whole schedule, so a body without `everyHours` goes back to `4`. A post falls every `everyHours` from `startsAt`, round the clock, and only the one at `startsAt` is the daily post; a time the clocks skip posts when they land, and a time that comes twice posts the first time. Works out the next post afresh from now, and answers the room's row as `GET /chat/flow-schedules` gives it. The room's switches, projects and progress-report schedule are left as they were. `404` for an unknown room and for a room that carries no project the caller may see, first; then `400` with one sentence for the first field that fails, in the order `everyHours`, `startsAt`, `timeZone`. Refused to a key with `403` `key_not_accepted`, and to a person who is not an admin with `403` |
| DELETE | `/chat/rooms/{id}/flow-schedule` | **admin** | Removes a room's flow schedule and leaves the room and its progress-report schedule as they were; `204`, also where there was none. `404` for an unknown room and for one that carries no project the caller may see. Refused to a key with `403` `key_not_accepted`, and to a person who is not an admin with `403` |
| GET | `/chat/rooms/{id}/flow-schedule/next` | **admin** | When a flow schedule that is not saved would next post, `{ nextPostAt, nextIsDaily }`; `everyHours`, `startsAt` and `timeZone` in the query, left out or checked as the `PUT` checks them. It saves nothing. `404` and `403` as for the `PUT` |
| GET | `/chat/readiness-schedules` | **anyone** | One row for each room that carries a project the caller may see, oldest workspace first and then oldest room: `[{ roomId, channelName, workspaceId, workspaceName, projects, carriesOthers, schedule }]`. `projects` is the keys of the projects the room carries that the caller may see; `carriesOthers` is whether it carries more. `schedule` is `null` for a room with none, else `{ every, weekday, at, timeZone, written, leaveOut, setBy, setAt, nextPostAt, since, attachPdf }`. `attachPdf` is whether each post sends each project's readiness as a PDF too. `leaveOut` is the ids of the areas a post leaves out, ascending, and holds only areas of projects the caller may see and the room carries; `since` is the instant the next post reads what moved from, which is when the room's last readiness post was composed, counting a post only where every message in it was sent (a post with one dropped or still waiting is passed over for the one before it), and with none, midnight in the zone on the day 6, 13 or 27 days before the next post's day. `projectId`, repeatable, keeps the rooms that carry one of those projects; each row still lists all the projects it carries that the caller may see. A room that carries none the caller may see is left out. The row has no channel id, no token and no part of one. Open to a key |
| PUT | `/chat/rooms/{id}/readiness-schedule` | **admin** | Sets a room's readiness schedule, or replaces it; body `{ every, weekday, at, timeZone, written, leaveOut, attachPdf }`, the first five needed and `leaveOut` a list of area ids, none where left out. `attachPdf` is optional, `false` when left out or `null`; `true` sends each message's project's readiness as a [PDF](hatch-in-slack#a-readiness-post) too. The first five are checked as `PUT /chat/rooms/{id}/report-schedule` checks them, with the same sentences. Works out the next post afresh from now, and answers the room's row as `GET /chat/readiness-schedules` gives it. The room's switches and projects and its progress-report and flow schedules are left as they were. A save replaces the areas the caller can see and keeps those of projects they cannot. `404` for an unknown room and for a room that carries no project the caller may see, first; then `400` with one sentence for the first field that fails, in the order `every`, `weekday`, `at`, `timeZone`, `written`, `leaveOut`; an area that does not exist, or is not in a project the room carries, is named by its id. Refused to a key with `403` `key_not_accepted`, and to a person who is not an admin with `403` |
| DELETE | `/chat/rooms/{id}/readiness-schedule` | **admin** | Removes a room's readiness schedule, with the areas it left out, and leaves the room and its other schedules as they were; `204`, also where there was none. `404` for an unknown room and for one that carries no project the caller may see. Refused to a key with `403` `key_not_accepted`, and to a person who is not an admin with `403` |
| GET | `/chat/rooms/{id}/readiness-schedule/next` | **admin** | When a readiness schedule that is not saved would next post, `{ nextPostAt, since }`; `every`, `weekday`, `at` and `timeZone` in the query, checked as the `PUT` checks them (`written` and `leaveOut` are not asked). It saves nothing. `404` and `403` as for the `PUT` |
| POST | `/chat/rooms/{id}/readiness` | **admin** | Posts the room's readiness to this one room now, one queued message of the kind `readiness` for each project the room carries that has an area with a level; body `{ written, every, timeZone, leaveOut, attachPdf }`, the first three needed. `attachPdf` is optional, `false` when left out or `null`; `true` prints each message's project's readiness once, for the same reader, areas and instant, and queues it with the message, which the sender uploads to the room's channel after the post's messages have gone. A PDF that cannot be made does not refuse the post: the message is queued and the Chat screen says why. `written` is `client` or `team`; `every` is `1`, `2` or `4` weeks; `timeZone` is a name the server knows, `Europe/Berlin`, whose days the messages use; `leaveOut` is a list of area ids, none where left out, and an area left out takes every area under it. The list stands in for the areas the room's [schedule](hatch-in-slack#a-readiness-post) leaves out that the caller may see; those of projects the caller cannot see stay left out. It covers every project the room carries, read without the caller's scope, and goes to this room whatever its switches say. What moved is counted from the room's last scheduled readiness post in which every message was sent, and with none, from midnight in the zone on the day 6, 13 or 27 days before today. Each message opens the Portfolio page on its project and that instant, is sent, tried again and dropped as any message is, and is never edited by a later post. The room's schedule, switches and last post are left as they were. Answers `{ queued: true }`; where no project has an area to post, nothing is queued and it answers `200` `{ queued: false, reason }`. `400` with one sentence for the first field that fails, in the order `written`, `every`, `timeZone`; then `404` for an unknown room, `409` with `This room carries no project.` for a room that carries none, and `404` for a room that carries projects but none the caller may see; then `400` naming the first area in `leaveOut` that is not in a project the room carries. Refused to a key with `403` `key_not_accepted`, and to a person who is not an admin with `403` |

**Report schedules.** A room holds at most one. `nextPostAt` and every other
instant is in UTC. The first post is the next time the weekday and the time come
round in the zone, after now; each later one is `every` weeks after the one
before, at the same time on the clock in the zone, so 09:00 stays 09:00 when the
clocks change. A time the clocks skip posts at the first instant after it, and a
time that comes twice posts at the first. `nextCovers.to` is `nextPostAt`;
`nextCovers.from` is when the room's last scheduled post that was sent was composed (the row's `lastPost.at`),
and with none (every room, until a report has been sent) the midnight in the zone that begins the
day 6, 13 or 27 days before the post's day. A job posts each schedule when it is due, once a minute,
and moves `nextPostAt` on in the same save; the route that answers for a schedule that is not
saved follows the same last post. How it reads in
use: [The progress report](hatch-in-slack#the-progress-report).

## Columns

| Method | Path | Who | What it does |
|---|---|---|---|
| GET | `/statuses` | key | Every column |
| POST | `/statuses` | key | Creates one |
| PATCH | `/statuses/{id}` | key | Name, sort order, color, `isTerminal`, `isDeferred` |
| DELETE | `/statuses/{id}` | key | Deletes an unused column |
| PUT | `/statuses/{id}/express-skips` | **person** | Ticks/unticks whether an express issue skips this column with no session |
| PUT | `/statuses/{id}/parent-pulls` | **person** | Ticks/unticks whether a child is pulled through this column while its parent is in implementation |
| PUT | `/statuses/{id}/agent-files` | **person** | Ticks/unticks the one column a program's issues are born in |
| PUT | `/statuses/{id}/implementation` | **person** | Ticks/unticks the one column where code is written |
| PUT | `/statuses/{id}/protected` | **person** | Ticks/unticks who may move work into this column |
| PUT | `/statuses/{id}/merges-pull-request` | **person** | Ticks/unticks whether the loop merges the pull request once a card stands here, current and green |
| PUT | `/statuses/{id}/runner-tags` | **person** | Replaces the whole list of runner tags a column requires |

[The board and its columns](the-board-and-its-columns) says what each flag
means; this page says which route sets it.

`StatusDto` carries `Id`, `Name`, `SortOrder`, `IsTerminal`, `IsDeferred`,
`IsWip`, `Color`, `ExpressSkips`, `ParentPulls`, `AgentFiles`,
`IsImplementation`, `IsProtected`, `MergesPullRequest`. `StatusCreateRequest`
and `StatusPatchRequest` share a shape - `Name`, optional `SortOrder`,
`IsTerminal`, `Color`, `IsDeferred`. The six flag writes each take one
required boolean: `ExpressSkipsRequest(ExpressSkips)`,
`ParentPullsRequest(ParentPulls)`, `AgentFilesRequest(AgentFiles)`,
`ImplementationRequest(IsImplementation)`, `ProtectedRequest(On)`,
`MergesPullRequestRequest(On)` - the last two take a field named `On`, not a
field named after the flag.

**Refusals worth naming.** A PATCH 409s on a duplicate name, and 400s setting
`isTerminal: true` while `MergesPullRequest` or `IsProtected` still holds -
untick those first. `agent-files` and `implementation` 400 turning on over a
deferred or terminal column, and ticking one column auto-clears every other -
at most one of each ever holds. `protected` 400s turning on over a deferred
or terminal column, and 400s turning off while `MergesPullRequest` still
holds. `merges-pull-request` 400s turning on over a deferred or terminal
column, or one not yet `protected`. DELETE 409s if the column still holds
issues, a playbook names it (from or to), a project's auto-heal points at it,
a verdict was recorded against it, or it is the board's last column.

## WIP

| Method | Path | Who | What it does |
|---|---|---|---|
| GET | `/wip` | key | The section: flagged columns, and the two slices (`story,bug` then `epic`) with their limits, a multiple of runners resolved to a number. A `work` ticket counts in `epic` where it has children and in `story,bug` where it has none. Sentences word the `story,bug` slice "stories, bugs, and work tickets" and the `epic` slice "epics and work tickets with children" |
| PUT | `/wip` | **person** | Sets the limit, the epic limit, and/or the whole section's columns |
| PATCH | `/issues/{key}/wip` | **person** | Sets an epic's, reflection's, ambition's or work ticket's (with children) own limit on how many of its children run at once |

[The board and its columns](the-board-and-its-columns) covers what the
section and its limits mean.

`WipSectionDto` is `StatusIds` and `Slices`, each a `WipSliceDto(Types,
Limit?, PerRunner?, Runners?)`. `Limit` is the number the move gate and the
dispatcher hold the slice to. Where a limit is held as a multiple of the live
runners, `PerRunner` is the multiple, `Runners` is how many runners it was
resolved against, and `Limit` is their product. At least one runner is
assumed: with none counted, `Runners` is 0 and `Limit` is the multiple
itself. For a fixed number, `PerRunner` and `Runners` are null. A runner is
counted once by name, and only if it could take at least one story or bug now
counted against the section - not bound to another project, not omitted from
it, with the tags and tools it needs - busy or not. The board's `wip` slices
carry the same two fields.

The section PUT body, `WipSectionRequest(Limit?, StatusIds?, EpicLimit?)`,
leaves a field alone when it is absent; `""` or whitespace clears a limit, a
positive whole number sets it, and a whole multiple of runners sets that many
per live runner: `3x`, `3 x`, `3×` or `3 x runners`, case and spaces ignored.
`StatusIds`, when sent, is the whole section, not a delta, so `[]` clears it.
The per-issue PATCH body, `IssueWipLimitRequest(Limit?)`, follows the same
clear rule.

**Refusals.** The section PUT 400s a limit that is not blank, a positive
whole number or a whole multiple of runners - `0x`, `1.5x`, `x` and `-2x` get
"a WIP limit is a whole number of one or more, or a whole multiple of runners
like 3x - not ..." - and 400s naming a deferred or terminal column in `StatusIds`.
When a slice held as a multiple is full, the 409 and the dispatcher's fold end
the section clause with `(3 × 10 runners)`.
The per-issue PATCH 400s if the issue is not an `epic`.

## The board

| Method | Path | Who | What it does |
|---|---|---|---|
| GET | `/board` | key | Every column and every card in the house, in one request - the WIP meter alongside it, read from the same instant, and in `wip.projects` what each project with a decisions limit owes. Each slice of the meter's `wip` block carries `parked`, how many exempt issues (waiting on a person or a runner nobody has) left its load, across every project, and `parkedIssues`, `{ key, title, why }` for those the reader may see, in queue order: `why` is one of five fixed sentences, so the list may be shorter than the count. Both fields keep their old names, `parked` and `parkedIssues`, though the board and its reports now say exempt. `?terminalCards=n` limits the read: each terminal column holds only its `n` newest closed cards (a card with no closing time counts as the oldest), `pastHorizon` holds at most `n` for each terminal column, and the answer then also carries `terminalCounts`, `{ statusId, projectKey, count }` for how many cards each terminal column holds in all inside the horizon, and `trimmedStories`, an epic's key to how many of its stories were left out. An `n` below 1, or one that is not a number, is a `400` with a sentence. `?columnCards=n` cuts each queued column (not terminal, not deferred and not WIP - on the stock board Draft, Breakdown and Backlog) to its first `n` cards in the order the board draws it, sends no card from a deferred column, and adds `columnCounts`, `{ statusId, projectKey, count }` for how many cards each cut column holds in all. A story of a project with stories on epics, under an epic, is never left out and does not use up `n`. Here "story" takes in a work ticket with no children, and "epic" a work ticket with children. `?fullColumns=2,7` names status ids no limit touches - neither `terminalCards` nor `columnCards` (nor a terminal column's `pastHorizon` cut) - and a deferred id named there is sent whole; an unknown id is ignored. A `columnCards` below 1, or a `fullColumns` piece that is not an integer, is a `400` with a sentence. `?parked=counts` leaves the parked cards - paused tickets standing in a drawn column that is not a done one; see `parked` below - out of `issues`, out of each column's cut and out of `columnCounts`, and adds `parkedCounts`, `{ statusId, projectKey, count }` for how many are parked in each column and project. `?parked=cards` does the same and adds `parkedCards`, the parked cards in the board's own order, each column's share cut at `columnCards` (the WIP columns too) unless `fullColumns` names it. A story its epic draws as a dot goes where its epic goes: on a parked epic it leaves `issues` and comes in `parkedCards` whole, its done and past-horizon stories too and never cut, and is never counted in `parkedCounts`; on an epic that is not parked it stays in `issues`, paused or not. Any other value of `parked` is a `400` with a sentence. A reader scoped to some projects gets counts and cards for those projects only. With no parameter the answer is what it always was, and carries none of these fields, but for `parked` and `humanWorkState` on each card. `?offsetMinutes=` is the reader's minutes east of UTC (`0` where left out), and says which day `humanWorkState` judges a start date against. It reads the one issue tree it shares with its health strip, the attention panel and the work queue for up to `Hatch:ReviewShareSeconds` (default 5; `0` turns sharing off), until a write to anything the tree reads - a claim is not one - so a second read inside that time builds no tree; each card's own row, rank, column and claim are read fresh. |
| GET | `/board/health` | key | The board's health over a window in one read: twenty-four bars of moves right (by the board, a runner or a person), what waited, flew and finished, and what waited on a person. `window` is one of `2h`, `4h`, `8h` (default), `12h`, `24h`; `project` repeats. `400` for any other window or an unknown project. It reads the same shared issue tree as the board, for up to `Hatch:ReviewShareSeconds` (default 5; `0` turns sharing off). |
| GET | `/board/cards` | key | The `IssueCardDto` for each of a comma-joined list of issue keys that parses, exists and the caller's scope reaches - in no particular order, every other key left out rather than refused. `keys` holds at most 100; over that is a `400` naming the limit. Each card carries `parked` and `humanWorkState`, as on `GET /board`, and it takes `offsetMinutes` the same way |

The answer is a `BoardDto`: `Statuses`, `Issues` (each an `IssueCardDto`), an
optional `Wip`, an optional `DoneHorizonHours`, `PastHorizon` - the
stories the horizon withheld, handed over separately so a client can count
them against their still-open epic - `Normals`, one `{ StatusId, Seconds }` per
active column (`Seconds` null under ten stays, worked out over every project and
kept five minutes), and `At`, the instant the board was read at. Each card also
carries `EnteredColumnAt`, `Aged`, `PausedSeconds` and `ActivityAt`: when it entered its
column; whether it has stood there longer than the column's normal, leaving out
the time it was paused there, with no open child and not paused now; and how
many whole seconds were left out. `PausedSeconds` is worked out only for a card
past normal on plain time and not paused now, and is 0 elsewhere. `ActivityAt` is when
anything last happened on the issue, as the `/go-to` rows carry it (null on cards some
routes build). There is no
write here, and no refusal beyond the standard ones.

`/board/health` answers a `BoardHealthDto` - `From`, `To`, `BarMinutes`, `Bars` (each a
`BoardHealthBarDto`), `Total`, `PreviousTotal`, `PastNormal`, `HasWorkColumn`, `Runners`, `InFlightIssues`, `LastWaitedAt` and `LastWaitedIsFloor` -
counts and durations, and one list that names the issues in flight now. That is safe because the
route is open only to a caller who may see them and `project` narrows the list as it narrows every
count. Each bar also carries `Ages`, a `BoardHealthAgesDto` (`Healthy`, `Aging`, `PastNormal`,
`NoNormal`): the in-flight issues with no children at the bar's end that were not paused then, by
age against their column's normal, which add up to those issues and not to `InFlight`. An age is
the counted time: the stay in the column less the time it was paused there, and the same holds for
`OldestInFlightSeconds`, `PastNormal` and each row's `Seconds`; `EnteredAt` stays the true entry.
A paused issue is left out of the ages and of `InFlightIssues`, and stays in `InFlight`; so is an issue in a paused project, for the time the project was paused. `InFlightIssues` is a list of
`BoardHealthIssueDto` - `Key`, `Title`, `StatusId`, `StatusName`, `EnteredAt`, `Seconds`,
`NormalSeconds` (null without a normal) and `Band` (`healthy`, `aging`, `pastNormal` or
`noNormal`) - longest stay first, capped by nothing, so a page that draws fewer says how many it
left out. An earlier bar is judged against today's normals, and whether an issue has children is
today's answer. A question or pull request does not wait at the end of a bar
its issue was paused at (by itself, by an issue above it or by its project, as
the trail says it stood then), and `OldestWaitSeconds` leaves paused time out.
The last bar's waiting pull requests and
questions are the attention control's own count. `LastWaitedAt` is the instant the latest wait on a
person ended: null while anything waits now or when no issue is in scope, and never older than 30 days.
A wait on a paused issue is no wait, so where pausing ended the latest one, this is the instant of the pause.
When nothing waited in 30 days it is now minus 30 days (or, on a board younger than that, the
earliest issue's creation) and `LastWaitedIsFloor` is true, so a page can say "over 30d". It keeps to
`project` and to the projects the caller may see. `Runners` is a `BoardHealthRunnersDto`: `Up`
(lanes whose runner is not gone now), `Paused` (of those, paused now, the board's pauses
included), `WithLane` and `Lanes`. A `BoardHealthLaneDto` holds `Name`, `Up`, `Paused`,
`LastSeenAt` and `Cells`: 24 `BoardHealthCellDto`, oldest first, one for each bar, each a
`State` (`let-go`, `down`, `moved`, `working`, `idle`, `paused`, `off` or `blank`) and a `Why`
that is null unless the state says why: on an `idle` cell it is `wip` (a WIP limit held the work the runner could take) or `nothing-clear`, and null where no reason was kept, as before the record began. The lanes are the runners `GET /api/runners` shows this
caller, ignore `project`, and come sorted up now first, then heard from most recently; the server
caps nothing. See docs/hatch.md, "The board health read".

Every card names who filed it, as `createdBy` - a person's or an API key's
name, so a runner's own filings are filterable too. Every route that serves
an `IssueCardDto` carries it, not just this one.

## Issues

| Method | Path | What it does |
|---|---|---|
| GET | `/issues/{key}` | One issue, the full `IssueDto`, with `humanWorkState` on open human work (`offsetMinutes`, the reader's minutes east of UTC, says which day its start date is judged against), carrying both texts: `description` and `specification` (empty where none is written). Both are left empty on a read a scan fed, as `description` is, and are read together where the description is. It also names who last wrote each text: `descriptionWrittenBy` and `descriptionWrittenByKind`, `specificationWrittenBy` and `specificationWrittenByKind`. The name is a person's or an API key's, never a person id, and the kind is `person` or `key`, since the two may share a name. They say who wrote the text last, and nothing of who wrote it first: a key that rewrites a person's Specification reads as its writer, and so does a person who promotes a principle into a Specification a key wrote. Every route that writes a text sets them - the issue edit (for whichever text changed), `POST /issues` where the text it files is not empty, an attachment, a promoted principle and the plan import - and clearing a text clears its pair. Null in both means nobody is named: text written before they were kept (nothing guesses a writer for it), the board's own text, which is its Specification and names nobody (a changelog or reflection task, the task an overturned answer files, a bug filed from a finding or a failing trunk, a weave), or no text. A weave's seed and a draft ambition's words are a person's: they are the description, as typed, and name the person who pressed. They are last on `IssueDto` and default to null, and a scan reads them. `trunkFix` says which failing trunks the issue is fixing - `[{ canonical, trunk, sha, since, checks }]`, `checks` the names failed since the outage began - and is null where no trunk build names the issue; it is computed at read and is on the card too. `pitchId` is the [pitch](#pitches) a yes filed the issue from, or the pitch whose area a climb filed it for, null on every other issue; only the single issue read carries it. `stuck` is one sentence, the reason the board calls an open ticket under an epic stuck, by the rule [the split read](issues#splitting-an-epic) lists a stuck ticket by (a reason of its own that its parent does not share, with no runner on it or under it); null on every other issue, on a scan, a card and the board, and where the board has no dispatch to ask: only the single issue read carries it. `splitAskedBy` and `splitHeld` are on a ticket [marked to be split](issues#marking-a-ticket-to-be-split): who marked it, and, where no row on the board splits, the sentence saying so. Both are null on every other issue and on every other read, the writes of a ticket among them. `climbLevel` is `{ areaId, areaName, level, levelName }` on an issue a [climb](readiness) filed: the area's name and the project ladder's name for the level (else the house's) as they read now, kept after the climb ends; null on every other issue, and only the single issue read carries it, so it is null on a scan |
| GET | `/issues` | Cards matching a filter, a page at a time: `limit` (1 to 2000, 500 when not given) and `offset` (not negative), in project key then number order. The answer is a bare array, and a page shorter than `limit` is the last one; an offset past the end answers `[]`. A `limit` outside 1 to 2000, or a negative `offset`, is a `400` that names the range. No parameters at all is the first 500 cards of the board. Each card carries `hasChildren`, true where the issue has a child in any project: what a `work` ticket is counted by in the WIP section. `/board`'s cards carry it too. Each card carries `humanWorkState` on open human work, its start date judged on the day `offsetMinutes` (minutes east of UTC, `0` where left out) says it is |
| POST | `/issues` | Files one, at the bottom of its column. With no `statusId` it lands leftmost, or in a program's agent-files column where one is ticked, exactly as before. With a `statusId` it lands in that column, through the gates a move there meets: `400` for a deferred or terminal column ("X is deferred - an issue is not born there", "X is a done column - an issue is not born there") or one that does not exist, `403` for a protected column, which a key is never let into and a person must be an owner or approver of the project for, `404` for a project that does not exist, and `409` with the `WipRefusalDto` body where the column's WIP section is full. Nothing is filed on a refusal. `statusId` is last on `IssueCreateRequest`, and a key may send it. Who files decides the field. A key's text is always its Specification: it sends `description` or `specification`, the one text is stored as the Specification, `description` is left empty, and the key is named as the Specification's writer. A key that sends both is refused with a sentence saying a key's text is its Specification, and to send one, before anything is filed. A person's `description` and `specification` each go into their own field as sent, the person named on whichever is not empty. `specification` is limited as the edit's is. A person may also name `humanWork` (`human`, `local`, `agent` or `inherit`), who works it, born with the issue and with no `human_work_changed` event; a key may send `human`, and any other name is refused. `humanNote` (`{ do, minutes, with }`, last on `IssueCreateRequest`) files the issue with its [human note](issues#human-work), by the limits of `PUT /issues/{key}/human-note`, born with it and with no `human_note_changed` event; a key may send it, and a part out of limits is a `400` that files nothing. `planningModel`, `planningEffort`, `codingModel` and `codingEffort` file the issue with its [picks](#a-tickets-own-fields), saved with it and with their `planning_pick_changed` and `coding_pick_changed` events; a key may send them only where the project's `keysPickModels` is on, under the picks route's rule, and a refused pick files nothing. The board's own filings (a weave, a reflection, a changelog task, the task an overturned answer files, a bug from a finding or a failing trunk) store their text as the Specification and name nobody; where a filing also carries a person's words, a weave's seed, those are the description and name the person |
| PATCH | `/issues/{key}` | Edits whichever fields the body names; null leaves a field alone. A `projectId` move keeps the issue's parent unless `parentKey` names another or is `""`. `specification` is the issue's second text, for what Hatch has to say about it: a field left out leaves it alone, `""` or white space alone clears it, and a text over `description`'s limit is refused with a sentence. A change writes one `respecified` event, payload `{ from, to }`, and sets the issue's updated time; sending the text it already holds writes nothing. A key that sends a `description` different from the one the issue holds is refused with a 403 and one sentence, `changing an issue's description is a person's call, not an agent's - a session writes "specification"`, and nothing in the request is written; clearing a description, or sending one to an issue with none, counts as a change, while sending back the exact text it holds is not refused. A person's edit of `description` goes through and writes `redescribed`. The bulk edit takes none, and `POST /issues` takes one of its own, which a key's text always becomes |
| POST | `/issues/bulk` | One edit applied to many issues by key, `category` among its fields, which a person or a key may set; a **person** may also set `priority`, `preApproval` and `humanWork` in bulk, and a key naming any of the three is refused |
| DELETE | `/issues/{key}` | Deletes it; children are outdented, not deleted |
| POST | `/issues/{key}/move` | The drag: a column and the neighbours it landed between |
| POST | `/issues/{key}/split/seen` | **person** - **Leave it parked** on the Ballot card for a split a session made: takes the unseen mark off the ticket the split made and answers `204`. The question stays open and the pause stands. It writes one `split_seen` event where the ticket was marked, and nothing where it was not, so a second press adds nothing. `404` for no such ticket; `403` from a key |
| GET | `/issues/{key}/split` | How this ticket would be split at its blocker, as `SplitPlanDto`; it writes nothing. `blocked` and `stays` name tickets and both repeat. The ticket split is this one if it is an epic, else the nearest epic above, else the topmost ticket above, and a `{key}` below it counts as blocked. For a ticket with nothing under it, the answer holds its acceptance criteria as `criteria` (`[{ number, text }]`, [read from its brief](issues#acceptance-criteria)) and the paragraphs beside their list as `alsoSaid`; both are null for a ticket with tickets under it. `cut=true` plans a cut through `{key}` instead: it does not count as blocked, what waits on it moves, and the answer holds `newHalf` (`{ kind, status }`: `epic`, `parent` or `ticket`, and the column's name). It answers `200` with a `refusal` for a ticket with tickets under it, finished, deferred, parked or in a protected column, or with fewer than two criteria. `needsOnlyWhatStays`, repeated, names a ticket waiting on the cut one that needs only the half that stays. A key may read it. `400` for a `blocked` or `stays` key that is not under the split ticket, a `blocked` one that is not open or is the ticket being cut, one named in both, a `needsOnlyWhatStays` key that does not wait on `{key}` or a story above it under the split ticket, and `needsOnlyWhatStays` without `cut=true`. The rule and the shape are in `docs/hatch.md`, "What a split would move" |
| POST | `/issues/{key}/split` | splits the epic [as the read above shows it](issues#splitting-an-epic), in one transaction: `{ blocked?, stays?, questionId?, question?, title?, stamp, notWaiting?, whole?, cut?, lookAgainOn? }` answers `201` with `SplitResultDto` `{ key, newKey, title, moved, second, questionId, whole, half }`. It files the new epic, moves the blocked tickets under it, pauses it and puts the question on it, or writes nothing. `blocked` and `stays` are the read's. One of `questionId` (an open question on the split ticket or on one that moves) or `question` (words) is needed, and not both; with `whole` neither is. `stamp` is the read's, and `notWaiting` names tickets that wait on the split ticket and should not wait on the new one. `lookAgainOn` is an optional bare date, like `2026-09-12`, for the day to look at the parked ticket again: the new epic holds it, or the split ticket itself where `whole`. It is written with the `look_again_changed` event in the same transaction, as [the look-again write](#a-tickets-own-fields) does, and it is not part of the plan read or its `stamp`. A blank or missing day means none. A key may call it, but only across the line of a claim it already holds: it is let in where it holds a live claim on the split ticket or on one under it, or one of those is marked local by `hatch start`; any other key gets `403` with a sentence, and so does `whole: true` sent by any key (ask its question instead of pausing whole), and so does any `lookAgainOn` (the day is a person's to choose; `hatch split` has no flag for it). A key raises nothing - no priority or pre-approval is set but the pause itself, and that pause names no person, the way [a pause that crosses project lines](#a-tickets-own-fields) already reads for a key's split. `400` for both questions or neither, a question on a ticket that stays or already answered or set aside, a blank or over-300 `title`, a `lookAgainOn` that is not a date, has a time of day or is before today (UTC), a `whole` split with a `lookAgainOn` and neither question, a `notWaiting` ticket that does not wait on the split one, and a `blocked` or `stays` key the read refuses; `404` for no such ticket; `409` for a plan that is a refusal, a plan that is whole on its own read by a key, a key's second split of a ticket it already moved, a `stamp` that no longer matches (two splits at once: the second), `whole` where the plan does not say so, or a ticket that would not read as paused once written. `cut` ([cutting one ticket in two](issues#cutting-one-ticket-in-two)) cuts the ticket `{key}`, which has nothing under it, in two, read with `cut=true`: `{ stays, moves, standsAlone, leftOnBranch?, needsOnlyWhatStays? }`, a side being `{ title?, specification, criteria }` (`criteria` the numbers the read gave). Each side needs a `specification` and at least one criterion, `moves.title` is what the new half is called, and `standsAlone` is one sentence of at most 300 characters with no line break; `400` for any of those missing or too long, for `whole` beside it, and for a top-level `title` where the ticket is cut alone (the half is named in `moves.title`). `409`, after the stamp, for a criterion on neither side (each is named by its number and quoted), a number the ticket does not have, a side's `specification` that holds fewer criteria than were placed on it, or a text too long to save. A criterion may be on both sides. A key may not change a `locked` title: `403` with the sentence of [a title edit](#the-thread). The original keeps its key, column, claim, branch, pull request and comments; it is given `stays.specification` with a `## Split off` section, a `respecified` event holds the old one, and one comment says what was cut. The new half is the same type, with the copied settings, in the column the read named, paused or under a parked epic or parent, and waits on the original; what waited on the original waits on both halves, less `needsOnlyWhatStays` and `notWaiting`. `half` is the new half's key, and `moved` stays the tickets that moved whole |

All eight are a key's. `GET /issues` takes a repeatable `projectId`, `type`, `statusId`,
`parentKey` (`""` means "no parent at all" - the one filter with no other way
to write it), `ancestorKey` (anything below at any depth, not the issue
itself), `text` (a substring of the title, plus an exact key match) and
`filedFromKey` (the board issues filed from one issue - a todo pulled in from it
never answers here, the same as `filedKeys` and `filedFromKey` on `GET /issues/{key}` never name one;
`""` means "filed from nothing"), `pullRequestUrl` (exact match on the pull request an issue holds,
whether recorded with `hatch pr` or by a contribution record), `originInstance`
and `originKey` (exact match on a contribution record's origin; a trailing `/`
on the instance is ignored, and an issue with no record matches neither), all
optional and ANDed together, and `limit` and `offset` to page the answer: `limit` is how
many cards a page holds (1 to 2000, 500 when not given), `offset` how many to skip, in
project key then number order. The answer stays a bare array, so a client that means every
match asks again with the next `offset` until it gets a page shorter than its `limit`.
Every card, and `GET /issues/{key}`, carries `parked`: null for a ticket that is not parked, else
`{ pause, from, since, by, waitsFor, lookAgainOn }`. A ticket is parked when it is paused and stands in a column the board draws
that is not a done column; `pause` is `project`, `own` or `ancestor` - the project's named first, then the
ticket's own, then an ancestor's, the order the dispatcher reads them - `from` is the ancestor's key for
`ancestor` and null otherwise, `since` is when that pause began (never before the ticket was filed, so a
ticket filed paused was parked when it was filed) and `by` is who set it, a name, or null where nobody is
recorded. `lookAgainOn` is the day a person set with `PUT /issues/{key}/look-again`, a bare `yyyy-MM-dd`, or null where none is set; a ticket under a parked epic reads the epic's day, and a reader who may not see the epic does not. A reader who may not see the ancestor gets `ancestor` with no `from`, no `by` and no `lookAgainOn`. It is not the
`parked` count in the WIP meter, which is about work waiting on a person or a runner.
Every card, and `GET /issues/{key}`, carries
`contribution` - the record, or null - and carries `pullRequestRecordedBy` and
`pullRequestRecordedByKind` wherever it carries `pullRequestUrl`; a review row
from `GET /work/review` carries `branch`, the head branch a contribution
recorded, null on the board's own rows. `docs/hatch-planning.md` has these filters in
full, the bulk endpoint's own filters, and the `/plan` reads' arithmetic -
none of that is re-derived here.

**`todos` on a board issue.** `GET /issues/{key}` for a board issue carries `todos`, one entry for
each todo tied to it in a list the caller is a member of: `key`, `title`, `state` (`open`, `done` or
`dropped`), `listKey`, `listName` and `links`. `links` holds each of `pulled-in` (the todo was made
from this ticket), `filed` (this ticket was filed from the todo) and `waits` (the todo waits on this
ticket) that applies, in that order, so a hatched todo holds `filed` and `waits`. The entries stand
open first, then by list key and number. `todos` is empty for every other caller: a person who is not in
the list, an admin outside it, and every key, a list's owner's key included, since a key is no member.
Nothing else says one exists, no count and no flag. It is empty, too, while Peck is turned off, on a todo's own
read, and on every read that is not this one: a card, `GET /board`, the plan, the queue, search, and the
two dispatch reads (`GET /work/{key}` and `GET /work/next`) carry none. `filedFromKey`, `filedKeys`,
`dependsOnKeys` and `dependentKeys` never name a todo on a board issue's read, whoever asks: a ticket
filed from a todo reads `filedFromKey: null`, and its todo is in `todos`. A todo's own read still says
what it waits on in `dependsOnKeys` and the ticket it was pulled from in `filedFromKey`.

`IssueCreateRequest` is `ProjectId`, `Title`, an optional `Type` (`work` where
it is left out or `null`; `""` is refused like any unknown type), an optional
`Description`, `ParentKey`, `ReadyAt`, `DueAt`, `OnePr`, `Priority`,
`PreApproval`, `FiledFromKey`, `LocalModel` and `TitleLevel` - `OnePr` only on a `story` or a `bug`, refused on anything else,
`inherit`/`on`/`off` (`on` and `off` 409 under a project whose one-PR policy is
`enforced`, before anything is written); `Priority` takes `inherit` or one of the six named
levels the `PUT` route below takes, absent meaning `inherit`, so a child born under an
expedited or emergency epic reads that level with no second write; `PreApproval` takes the
level names its own `PUT` route takes, `inherit` included, absent meaning `inherit`, so an issue can be
born at a level in the one save, with no second event. Naming a level, `none` as much as `express`, asks the
same send-back question the `PUT` route does; absent or `inherit` asks nothing; `LocalModel` takes `none`, `prefer` or `require`
the same way, absent meaning `none`. `TitleLevel` takes `rewrite`, `tidy` or `locked`, the names
its own `PUT /title-level` route takes, absent meaning `tidy`, so an issue can be born at a
level in the one save, with no `title_level_changed` event; an unknown name 400s with that
route's own sentence, and any person who may file the issue may name any of the three.
`Category` takes `feature`, `bug` or `none` - the ticket's [category](issues#category) -
and a person or a key may send it. Absent means `bug` for a `bug` type, else the parent's,
else `none`; a named one wins, `none` included. Any other name, `""` and `Bug` included,
is a `400`, `"x" is not a category - feature, bug or none`, and nothing is filed. The
filing writes no `category_changed` event.
`IssuePatchRequest`
is `Title?`, `Description?`, `Type?`, `StatusId?`, `ParentKey?`, `ReadyAt?`,
`DueAt?`, `PullRequestUrl?`, `ProjectId?`, `MoveDescendants?`, `WipOverride`,
`FiledFromKey?`, `Specification?`, `OpenedWaitingPullRequest?`, `Category?` - `""` clears `ParentKey`, `FiledFromKey`, `ReadyAt`, `DueAt` or `PullRequestUrl` (no issue key,
date or URL is ever legitimately empty, so the sentinel is unambiguous).
`Category` has no `""` clear: `none` is a name, and any name outside `feature`, `bug` and
`none` is a `400` with the sentence filing gives. A person or a key may send it. A change
writes one `category_changed` event, `{ from, to }` with each side a name; sending the held
one writes nothing. A todo carries none: a `PATCH` naming it for one is a `400`,
`a todo has no category`, and the bulk edit does not reach a list's todos at all.
`OpenedWaitingPullRequest: true` records the project's [merge train act](#projects)
when this same patch's `PullRequestUrl` is the one the calling runner just
opened from the issue's own waiting pull request text - never a person's
`hatch pr`, and never the bulk edit, which always leaves it absent;
`ProjectId` has no clear sentinel, since an issue always belongs to some
project; a null `MoveDescendants` reads as `true`, and `false` leaves the direct children where they are, still under the moved issue. A move never reads an absent `ParentKey` as the clear. `IssueBulkEditRequest`
shares those fields, minus `Title`, `Description` and `PullRequestUrl`, which
only make sense one issue at a time, under `Keys`, and adds three of its own:
`Priority?`, `PreApproval?` and `HumanWork?`, each a name - the same names the
single `PUT` routes take (`priority`: `inherit`, `paused`, `economy`, `low`,
`normal`, `expedited`, `emergency`; `preApproval`: `inherit`, `none`, `express`,
`preapproved`; `humanWork`: `inherit`, `human`, `local`, `agent`). Absent leaves the field
alone, `inherit` takes an issue's own setting off, and there is no `""` clear: any
other value, `""` included, is a `400` for the whole request in the single
route's sentence. A key naming any of the three gets a `403` and one sentence,
whatever the value, before any issue is looked up, so nothing is written; a key's
bulk edit naming none of them works as before. For a person, each issue whose own
setting differs is changed, with one event of the single route's kind
(`priority_changed`, `pre_approval_changed`, `human_work_changed`) and the same
`{ from, to }` (a `priority_changed` names its setters too, as [the single route's](#a-tickets-own-fields) does); an issue already holding the value is listed under `Unchanged`.
Pre-approval asks the single route's own gate per issue - an owner or approver of
the issue's project for `preapproved` or for lowering from it, whoever may move
work into the send-back column for anything else - and where the same edit also
moves the issue, the gate is asked of the project it moves into. A refused issue
is listed under `Failures` and the rest of the batch goes through.
`IssuePatchRequest` carries none of the three. Its answer,
`IssueBulkResultDto`, is `Changed`, `Unchanged`, `Failures` (each
`{key, reason}`) and `Rekeyed` (each `{from, to}`, for every issue a project
move actually carried, named or not). `IssueMoveRequest` is `StatusId`,
`AfterKey?`, `BeforeKey?`, `FromStatusId?`, `WipOverride` - the client names
neighbours, never a rank, and `FromStatusId` is a precondition: a card moved
since is refused rather than relocated.

**Refusals worth naming.** Create and patch 400 on an invalid title, type,
date or pull-request-URL shape, and on an illegal parent - a
cycle, or a type pairing the issue hierarchy refuses - or a task filed or retyped
under a story or bug in another project whose tasks share one pull request (the
sentence names the story). An ambition takes no parent (*an ambition takes no
parent*), and only an epic hangs under one. A brainstorm takes no parent (*a
brainstorm takes no parent*) and nothing hangs under one, so filing any issue
with a brainstorm for its `parentKey` 400s. A screening and a shaping are the
same: each takes no parent (*a screening takes no parent*, *a shaping takes no
parent*) and nothing hangs under one. A work ticket (`type: "work"`) hangs under
a work ticket, an epic or a reflection, and a work ticket, a story, a task or a bug may hang
under one; any other pairing 400s with a sentence that says *a work ticket*, never *a work*. A key - never a person - filing or
moving an epic under an ambition whose every capability's newest verdict is
holds 400s, naming the ambition and saying nothing is left to carve; one
already hanging under that ambition may re-send its own `parentKey` with no
refusal, and an ambition with no capabilities, or with a capability still
without a verdict, is never refused this way. A key filing or moving an
epic under an ambition whose budget is spent 400s the same way, saying the budget
is spent and naming both amounts; an ambition with no budget is never refused
this way, and neither is a person. A patch that retypes an issue to
`ambition` 400s while the issue has a parent (unless the same patch clears
`ParentKey`) or a child that is not an epic, naming the first such child by key;
one that retypes an issue to `brainstorm`, `screening` or `shaping` 400s while it has a parent (unless the
same patch clears `ParentKey`) or any child, naming the first child by key;
one that retypes an ambition 400s while a child could not hang under the new
type, and one that retypes an epic under an ambition to anything but `epic`
400s. A retype to or from `work` looks at both the children and the kept parent
(unless the same patch clears or names the parent): every child must be able to hang under the new type,
and the parent must be one the new type takes, so a story with tasks becomes work, an epic with an epic beneath it does not, and
work under a work ticket never becomes an epic. No other retype looks at the children. A parent may otherwise stand in another project. A move into a protected
column 403s unless the caller is a live owner or approver, never a program,
and into a merges-pull-request column 400s if the issue carries no pull
request URL. A column change that would overflow the WIP section 409s with a
`{error, load, limit}` body unless `wipOverride: true` - a project that owes as many
decisions as its decisions limit holds its own stories and bugs out of the section the same way,
and its `409` also carries `keys`, the issue keys its sentence names (`WipRefusalDto.keys`,
absent for the section's and the epic's) - and `wipOverride`,
and a cross-project `ProjectId` on a patch, are person-only even on this
key-open controller: a program sending either is 403'd before the issue is
even loaded. Create has person-only fields of its own the same way: a program
that names `priority`, `preApproval`, `localModel`, `titleLevel` or `design`, even as `normal`, `none`, `tidy` or `false`, is 403'd
before the project is looked up or a number is minted. `humanWork` is refused for a program too, unless it is exactly `human` or `local`: a key may mark what it files as a person's or as local, and never the reverse. The caller is recorded as the setter of a level named at create, the same way the two routes below record it. A person who names
`preapproved` must be an owner or approver of the project, and one who names
`express` must be allowed to move work into the board's send-back column - the
two questions `PUT /issues/{key}/pre-approval` asks - and a refusal files
nothing; `localModel` needs no approver, and neither does `titleLevel` or `design`. An unknown level name 400s, naming the levels. A project move 409s if any issue in the moving set - the root,
or the whole subtree unless `moveDescendants: false` - holds a live claim. It also 409s when
it would leave a one-PR story's tasks in another project, and 400s a task moving away from
such a story; a bulk batch reports that key as a failure and moves the rest.
The move route additionally 409s if `FromStatusId` does not match where the
card actually is, and 409s, as a plain string rather than the WIP body, if
the card's live claim belongs to a check playbook - a check session judges,
it does not move the ticket. Both create and a project-moving patch or bulk
retry up to five times on a number-minting race before answering 409 "could
not mint an issue number - try again".

## A ticket's own fields

| Field | Method | Path | Who | What it does |
|---|---|---|---|---|
| assignee | PUT | `/issues/{key}/assignee` | **person** | Sets/clears who it belongs to. A key is refused `403 key_not_accepted` for a board issue, and reads `404` for a todo, except one the key holds, which is refused `403` in a sentence. A todo is given only to a member of its list or to the caller's own agent in it: another person, or any other key, is `400` |
| priority | PUT | `/issues/{key}/priority` | **person** | `inherit` or one of six named levels, walked live to the nearest ancestor that sets one - a real `normal` stops the walk the same as any other level. Records the caller as `PrioritySetBy` (cleared at `inherit`); a priority crosses a project line only while that person is live and has the descendant's project in scope, except a pause a session made by splitting, which crosses with no person until the priority changes. A person may also set it on many issues with `POST /issues/bulk`. An optional `from` names the level the caller believes the issue holds of its own: where it holds another, the answer is `409` and nothing changes. The `priority_changed` event it writes is `{ from, to }`, and beside them who set each side where anybody did: `by` (a person id) and `bySplit` for the new level, `wasBy` and `wasBySplit` for the one replaced. A read of a past pause judges an ancestor in another project by these, as the live walk judges the level on the row; an event with none of them counts across a project line only where that ancestor's level today does |
| expedite | PUT | `/issues/{key}/expedite` | **person** | Legacy two-level alias for priority (`expedited`/`inherit`) |
| look-again | PUT | `/issues/{key}/look-again` | **person** | Body `{ "on": "2027-03-01" }` sets the day a person means to look at a parked ticket again; `{ "on": "" }` (or null) clears it. The answer is the issue, whose `parked.lookAgainOn` carries the day. Each change writes one `look_again_changed` event, `{ from, to }`, each a bare `yyyy-MM-dd` or null; the same day again writes nothing. Lifting the ticket's own pause clears the day with the same event, as the person who lifted it, and a new pause starts with none; an answered question keeps it. A key is refused `403` and nothing is written. `400` for a day that cannot be read, an instant (a time of day) or a day before today (UTC); `409` for a ticket that is not parked or whose own pause waits for no question - a ticket parked only by an ancestor or its project has its day set on the ticket that waits. Clearing is never refused |
| pre-approval | PUT | `/issues/{key}/pre-approval` | **person** | `inherit` or one of three named levels, walked live to the nearest ancestor that sets one - a real `none` stops the walk the same as any other level. Records the caller as `PreApprovalSetBy` (cleared at `inherit`); a level crosses a project line only while that person could set it on the descendant - an owner or approver for `preapproved`, someone who may move work into the send-back column for `express`. A person may also set it on many issues with `POST /issues/bulk`, each issue asked this route's own gate |
| express | PUT | `/issues/{key}/express` | **person** | Legacy two-level alias for pre-approval (`true` is `express`, `false` is `inherit`) |
| local-model | PUT | `/issues/{key}/local-model` | **person** | One of three named levels |
| design | PUT | `/issues/{key}/design` | **person** | A bool, `{ "on": true }` - marks the issue for design |
| trunk-fix | PUT | `/issues/{key}/trunk-fix` | **person** | A bool, `{ "on": true }` - names the issue as the fix for every failing trunk of its project; `false` lets go of every trunk it fixes |
| split-request | PUT | `/issues/{key}/split-request` | **person** | `{ "questionId": 12 }` or `{ "words": "..." }`, exactly one - marks a ticket to be split, naming an open question or filing a new one. `409` for a ticket that is finished, set aside, parked, in a protected column or has children |
| split-request | DELETE | `/issues/{key}/split-request` | **person** | Takes the mark back |
| split-request/declined | POST | `/issues/{key}/split-request/declined` | key that holds the claim | `{ "reason": "..." }` with `?heldToken=` where the caller has it, else the claim held under the calling key's own name - comments the reason, clears the mark and leaves the question open |
| designed | POST | `/issues/{key}/designed` | key or person | No body - says the design for a marked issue is done. `400` `<key> is not marked for design` for an unmarked one |
| brainstorm | GET | `/issues/{key}/brainstorm` | key or person | What a session handed a brainstorm reads, in one call. `400` `<key> is not a brainstorm` for any other type |
| screening | GET | `/issues/{key}/screening` | key or person | What a session handed a screening reads, in one call: the pitches to judge and the project's epics. `400` `<key> is not a screening` for any other type |
| shaping | GET | `/issues/{key}/shaping` | key or person | What a session handed a shaping reads, in one call: the area, what it holds, the levels above it, how it is doing and what has happened to it. `400` `<key> is not a shaping` for any other type, or for a shaping that names no area |
| title-level | PUT | `/issues/{key}/title-level` | **person** | One of three named levels - `rewrite`, `tidy` or `locked` - for how far a session may change the title |
| human-work | PUT | `/issues/{key}/human-work` | person; a key sets `local` or lifts it | `human`/`local`/`agent`/`inherit` - who works this ticket (`local`: somebody works it outside the runners, and no runner picks it up), walked live to the nearest ancestor that is not `inherit`. A key may set `local` where the ticket's own value is `agent` or `inherit`, and `inherit` where it is `local`; every other write is `403`, and `local` is `409` under a live claim on the ticket, an ancestor or a descendant. A person may also set it on many issues with `POST /issues/bulk` (never a key), or when filing with `humanWork` on `POST /issues`, where a key may send `human` or `local` |
| one-pr | PUT | `/issues/{key}/one-pr` | key | `on`/`off`/`inherit`, stories and bugs; `on`/`off` 409 under an `enforced` project |
| runner-tags | PUT | `/issues/{key}/runner-tags` | key | Replaces the ticket's own runner tags whole |
| dangerous | PUT | `/issues/{key}/dangerous` | key | Why running this ticket and its subtree is dangerous; `""` clears |
| omitted-runners | PUT | `/issues/{key}/omitted-runners/{runner}` | key | Omits a runner from this ticket and its subtree, with an optional reason; rewrites the reason if already omitted |
| omitted-runners | DELETE | `/issues/{key}/omitted-runners/{runner}` | key | Lifts the ticket's own omission of a runner; 404 for one only an ancestor carries |
| no-code | PUT | `/issues/{key}/no-code` | key | Finished with no code, and why; `""` clears; refused once a branch or pull request exists (only [`/work/{key}/emptied`](#work-what-a-runner-asks-the-board-for) declares beside a pull request) |
| stopgap | PUT | `/issues/{key}/stopgap` | key | Marks the plan as one that only buys time, with an optional `causeKey` naming the issue that fixes the cause; `""` clears both. A stopgap with no cause is not carried on by express |
| waiting-pull-request | PUT | `/issues/{key}/waiting-pull-request` | key | A pull request written and waiting to be opened: title, body, branch, sha, remote and why it could not be opened where it was written. Replaces any already there; the caller is its runner; answers the `IssueDto` |
| waiting-pull-request | DELETE | `/issues/{key}/waiting-pull-request` | **person** | Removes it; `204`, also where nothing waits |
| contribution | PUT | `/issues/{key}/contribution` | key | That the issue came from outside: pull request URL, head branch, author login and association, origin. Write-once, unique per pull request URL; answers the `IssueDto`. Where the author's login is the forge account of a project member whose switch is on, the issue's own level is `inherit` and the key's owner passes the driver election's person rule, the issue is pre-approved for that member and the record's `preApprovedFor` names them; where the key fails the rule, one ticket comment says why |
| human-note | PUT | `/issues/{key}/human-note` | key | A ticket's note on its human work, `{ do, minutes, with }`, each part optional and the whole replaced: what to do (one or two sentences, 300 characters), about how many minutes (1 to 480) and what it is done with (60 characters). All three blank clears it; out of limits is `400`. Trimmed, with newlines and runs of space made one space. A change writes `human_note_changed` with `{ from, to }`. Information and not permission, so it needs no claim and changes nothing about who works the ticket: a key that writes it still cannot set or lift a person's `human` |
| release-note | PUT | `/issues/{key}/release-note` | key | The changelog's sentence for this issue. A key may also write it under a changelog task's live claim |
| stall | PUT | `/issues/{key}/stall` | open to anything the wall admits | A runner's own mark that it left the ticket where it found it, and why. On a claim whose session spent nothing (no tokens, ended in error) the board leaves the mark off, still answers `200` with the issue, and writes a `stall_declined` event instead |
| hold | PUT | `/issues/{key}/hold` | **person** | Parks/resumes a ticket; clears any stall mark |
| playbook | PATCH | `/issues/{key}/playbook` | **person, at the browser** | Per-ticket model/effort override, beating every playbook |
| picks | PATCH | `/issues/{key}/picks` | person, at the browser; a key sets or lowers where the project allows it | A planning pick and a coding pick, each a model tier (`haiku`, `sonnet`, `opus`) and an effort (`low` to `max`); `null` leaves a field, `""` clears it, a bad value is `400`. A key is `403`ed unless the project's `keysPickModels` is on. On, it may set a field that is empty or lower one, judged field by field; a raise or a clear is `403`, `fable` or a pinned id is the same `400` everyone gets, and a refused request writes nothing. Sending the value a field holds writes nothing. A pick lowers the model or effort of the moves on its side of the board, and never raises either - see [playbooks](playbooks#when-one-issue-says-the-matrix-is-wrong-about-it) |
| landing | PUT | `/issues/{key}/landing` | key | What a repository holds for this issue's branch, per remote |

Several of these are a person's alone; checked one at a time rather than
assumed uniform. `one-pr`, `runner-tags`, `dangerous`, `omitted-runners`, `no-code`, `stopgap`, `waiting-pull-request` (its PUT; the DELETE is a person's), `contribution` and `landing` are key-open despite
sitting beside five person-only fields: one-pr is the story's or bug's own say over its
project's default, which gives a key nothing it could not already do by
filing it that way; runner-tags is a statement about which runner may
pick the ticket up, not a power over the board, for the same reason, and
dangerous is the same kind of statement, and so is omitted-runners; no-code
is a statement of fact about the work, with the same reach as recording a pull
request through `PATCH`, which is also key-open; stopgap is a statement
about the plan that only withholds something, a hop a person must approve
instead, and moves nothing itself; waiting-pull-request
is the same kind of statement, that work was written and could not be opened where it was
written, and a key may only write it - taking it away is a person's; landing
is a fact a session or a poll reports about a repository and a sha, not a
power over the board. `stall` carries no
`[RequireRole]` at all, on the method or the class - it is reachable by
anything the wall admits, person or key, which is deliberate: a dispatcher
is exactly who leaves this mark.
`release-note` is key-open but claim-gated: a person may write it any time, a
program caller only while holding the issue's live claim, sent as
`?heldToken=`, and is refused with a 409 otherwise. One second claim is
accepted: the live claim of the changelog task the board recorded for that
issue, so the task's session may write a note nobody wrote earlier. The
`release_note_changed` event then carries `via`, the task's key. No other
issue's claim is accepted.

`AssigneeRequest` is `Kind?` and `Id?` - both or neither, and neither clears.
`PriorityRequest(Priority)` takes `inherit` or one of `paused`, `economy`, `low`,
`normal`, `expedited`, `emergency` - `inherit` stores no level of its own and the
ticket reads its nearest ancestor's; `normal` stores a real level that stops that walk the
same as any other. `ExpediteRequest(Expedited)` is the
two-level alias (`true` is `expedited`, `false` is `inherit`). `PreApprovalRequest(Level)` takes one of `inherit`, `none`, `express`,
`preapproved` - `inherit` stores no level of its own and the ticket reads its nearest ancestor's; `none`
stores a real level that stops that walk the same as any other; `ExpressRequest(Express)` is the two-level alias.
`OnePrRequest(Value)` takes `on`, `off` or `inherit`.
`IssueRunnerTagsWriteRequest(Tags)` is the whole list, replaced; trimmed,
lower-cased and deduplicated, at most 8 tags of at most 32 characters, none
with a space or comma. `OmitRunnerRequest(Reason)` is an optional reason,
trimmed, at most 200 characters; null or blank stores none. `ReleaseNoteRequest`
is an optional `Note` plus the query parameter `heldToken` (a guid, program
callers only) - null or blank clears it. `StallRequest(Why)` is one line,
truncated. `HoldRequest(Held)` is a boolean. `IssuePlaybookRequest(Model?,
Effort?)` leaves a field alone when null, and hands it back to the playbook
on `""`. `LandingWriteRequest` is `Remote`, `Sha`, an optional `Trunk`,
`ContainedBy` and `Runner`.

**Refusals worth naming.** `assignee` 400s on a kind with no id, or an
unknown actor. `priority`/`expedite` 400 an unparseable level name - the
alias is just a two-level write of the same field and the same trail.
`look-again` is set and cleared on its own route, never by `PATCH`: it 400s an unreadable day, an instant or a day before today, and 409s a ticket that is not parked.
`one-pr` 400s on anything but a story or a bug, 409s `on` or `off` under a project
whose one-PR policy is `enforced` (the project enforces its default, so the story
may carry no setting of its own - `inherit` is never refused by the policy, and a
value the story already holds is not refused and writes nothing), ahead of the
next refusal, and 409s once any descendant has
started - standing in the implementation column or to its right, since a
task begun on one branch cannot be moved onto the other. A move into an `enforced`
project (`PATCH` or `POST /issues/bulk` with `projectId`) returns an un-started override to inherit.
`one-pr` also 409s turning it on, or inherit from a default that is on, for a story or
bug with a task in another project, and a move 409s the same way when the setting would
read on in the target over a task in a third project; the sentence carries a count and
never the other project's task key. `PUT /projects/{id}/landing` 409s turning the one-PR
default on, and `PUT /projects/{id}/one-pr-policy` 409s enforcing an on default, while
a story that would read it has such a task, writing nothing. A move carries only the
descendants reached through links inside the moved issue's own project. `runner-tags` 400s
a blank tag, one with a space or comma inside, one over 32 characters, or a
list over 8; `404` for no such key; re-sending the list it already holds
writes nothing. `dangerous` 400s an absent reason (send `""` to clear) and one
over 200 characters after trimming; `404` for no such key; re-sending the reason
it already holds writes nothing. `omitted-runners` 400s a blank runner name,
one over the runner-name limit, and a reason over 200 characters after
trimming; `404` for no such key, and on DELETE for an omission the ticket
does not carry itself, naming the ancestor when one does; re-sending the
reason it already holds writes nothing. A runner's own omission of itself ends when the ticket changes column, by any route, writing `runner_omission_lifted` with `{ runner, moved }`; an omission by another key or a person stays. `no-code` 400s an absent reason (send `""` to
clear) and one over 200 characters after trimming, 409s while a pull request is
recorded or a counted merge check found a branch, and `404` for no such key;
re-sending the reason it already holds writes nothing. A later branch-finding
merge check or a recorded pull request clears the declaration with a
`no_code_set_aside` event, and a move into a column left of review clears it
with a `no_code_changed` one. `stopgap` takes `reason` and an optional `causeKey`;
it 400s an absent reason (send `""` to clear, which clears the cause too), a
reason over 500 characters after trimming, a cause with no reason, a `causeKey`
that is not a key or names no issue, a cause that is the issue itself, and a
cause at a different priority from the issue's own - the message names both
priorities, as `the cause must stand at the stopgap's own priority: AER-1 is
normal, AER-2 is expedited`; `404` for no such key; re-sending what the issue
already holds writes nothing and leaves `updatedAt`. A change writes a
`stopgap_changed` event with `{ from, to, cause }`. Moving the ticket does not
clear the mark, and deleting the cause leaves the stopgap with none.
`waiting-pull-request` PUT takes `title`, `body`,
`branch`, `sha`, `remote` and `why`, and 400s a blank title, branch, sha or why,
a title over 256 characters, a why over 500, and a body over 65,536; `404` for no
such key; `409` once a pull request url is recorded, since there is then none
waiting. The body and the remote may be empty. The runner is the caller's name,
not a field. A second write replaces the first, and one that changes nothing
writes no event and does not move `updatedAt`. `IssueDto.waitingPullRequest`
carries it (`title`, `body`, `branch`, `sha`, `remote`, `runner`, `why`, `at`, `canonical`), null
where none waits; `canonical` is the board's identity for `remote`, null where none is stored or it does not fold; the board card does not. Each write, removal, and clearing
adds a `waiting_pull_request_changed` event, `{ from, to }` with each side
`{ title, branch, sha }` or null. Recording a pull request url by `PATCH` or the
contribution route clears it in the same save, the event carrying the url as
`pullRequest`. A move leaves it in place. `pre-approval` and
`express` gate by what is being set: raising to or lowering from
`preapproved` needs an owner or approver, 403 otherwise, since that is the
approve press given in advance; every other transition - between `inherit`,
`none` and `express` - is gated like an ordinary move into the board's send-back column, where one exists.
`local-model` takes `none`, `prefer` or `require`, writes a `local_model_changed`
event naming both sides, and needs no approver - any person may set it, and a key is
403'd. `IssueDto` and `IssueCardDto` carry `localModel`, `localModelOwn` and
`localModelFrom`, read live from the nearest ancestor that is not `none`. An unknown
name 400s, naming the levels. Nothing in dispatch reads the level yet.
`design` takes a bool, `{ "on": true }` (`DesignRequest(On)`), and answers the issue read. A person's
call, no approver needed, and a key is 403'd with `marking an issue for design is a person's call, not
an agent's`. A change writes one `design_changed` event, `{ from, to }` with each side a boolean;
setting the value the issue already holds writes nothing and leaves `UpdatedAt` alone. Turning it on
sets `designedAt`, and turning it off clears it - and `designDoneAt` with it - in the same write, so an
issue marked again is designed again. `IssueDto` and `IssueCardDto`
carry `design`, `designedAt` and `designDoneAt`, the issue's own and never inherited - there is no effective or
`designFrom` value. Unlike `local-model` and `title-level`, `design` also fires once at filing: a
`POST /issues` naming `design: true` writes `design_changed` `{ from: false, to: true }` in the same
save as `created`. Plan import and the bulk endpoint have no field for it.
`designed` takes no body and answers the issue read. A key or a person may call it - the session on the
design row is the one that knows the design is done. It stamps `designDoneAt` and writes one `designed`
event, which has no payload. An issue that is not marked gets `400` and `<key> is not marked for design`;
one already designed gets `200` and nothing is written, the first stamp standing. A person's change to the
description clears `designDoneAt`, since the design answered the old words; a key's write to the
Specification does not. In the design column - the `from` column of the row marked *designs* - a marked issue
with no `designDoneAt` is aimed at that row instead of the ordinary one, and no hop carries it; once it is
designed it takes the ordinary row. With no row that designs on the board, a marked, undesigned issue left of
the column where code gets written folds: `<key> is marked for design, and no row designs here - add one on the
Playbooks page, or untick Design`. Each row of `GET /work/queue` carries `design`, `designing` on a clear row
that is being designed, `designed` on a marked issue whose design is done, and null on every other row.
`split-request` marks a ticket to be split and answers the issue read. Its body is `SplitRequestBody(QuestionId, Words)`:
exactly one of them, else `400`. `questionId` must be an open question on that ticket; `words` files one in the same save, asked by
the person. A person's call, and a key is 403'd with `marking a ticket to be split is a person's call, not an agent's`. A ticket
already marked is answered as it is and nothing is written, whatever the body; `DELETE` takes the mark back and `PUT` again names
another question. It is refused with `409`, in one sentence, on a ticket that is finished, set aside, parked, in a protected column
or that has tickets under it; the first four are the words a split gives. A mark writes `split_asked` `{ questionId }` and its end
writes `split_unasked` `{ reason }`, `reason` one of `withdrawn`, `split`, `answered`, `child`, `finished`, `deferred` and `parked`,
in the save that ended it. Setting the mark also resumes a stalled or held ticket in its first save, writing `resumed`. `IssueDto`
carries `splitWaiting`, `waiting to be split at: <the question's first line, cut at 200 characters>`, null where there is no mark.
A marked ticket's `WorkDto` and queue row have `kind` `split`, a `to` that is the column it stands in, and the row that splits. `split-request/declined` takes `SplitDeclinedRequest(Reason)` and an optional `heldToken` query, and is a key's:
the live claim on the ticket, proved by the token where one is sent, else `409` in the words of `release-note`, and with none by the claim being held under the calling key's own name, else `409` saying another key holds it (a session never holds the token); a person gets `403`. It adds the reason as a comment,
writes one `split_declined` event, clears the mark and leaves the question open; a ticket with no mark is `409`. `IssueDto` and
`IssueCardDto` carry `splitAskedAt`, `splitAskedQuestionId` and `splitAskedQuestion`, all null on an unmarked ticket; the words
are read only where some row in the answer is marked.
`brainstorm` is a read and writes nothing, and answers `BrainstormDto`: `brief` (the project's feed brief), `asked` (how many ideas in all), `filed` (the keys of the issues filed from this brainstorm, in number order), `fileInto` (the drafting column, `{ id, name }`: the first column on the board that is not terminal, a deferred one never counting), `openEpics` (the project's top-level epics standing in no terminal or deferred column, each `{ key, title, column }`, in number order), `decisions`, `verdicts`, `pitched`, `waitingPitches`, `seeds` and `seedsNote`. `asked` is the integer `asked` on the brainstorm's `created` event, and the project's batch size where the event carries none, or carries something that is not a whole number above zero - so a brainstorm a person filed by hand asks for the batch size. `decisions` holds the last three earlier brainstorms of the project, newest first, each `{ key, epics }`; an `epics` entry is a top-level epic filed from that brainstorm, `{ key, title, column, preApproved, markedForDesign, deferred, personComment }`. `preApproved` is the epic's own pre-approval being `preapproved`, never an inherited one; `markedForDesign` is its design mark; `deferred` is its standing in a deferred column; `personComment` is the newest ordinary comment a person wrote on it, or null - a key's comment, a question and the board's own notes never count. `verdicts` holds a person's call on each pitch the same three earlier brainstorms filed, newest call first, each `{ brainstorm, title, call, reason }`: `call` is `yes`, `yes_design` or `no`, `reason` is the person's own words or null, and where a pitch was called more than once the person's newest call is the one read. A key's call and reason are never carried, and a pitch no person has called is left out. `pitched` is the pitches this brainstorm has filed itself, in any state, each `{ id, title, state }`, so a rerun does not file them again; `waitingPitches` is every pitch of the project still waiting, from any source, in the same shape, so a second brainstorm does not repeat an idea nobody has decided. `seeds` is the project's waiting pitches from outside that no pitch has drawn on, at most 20, each `{ id, source, asked, title, body, agents }` with `agents` as on a pitch, most `asked` first, then the highest agents' lean (`yes` plus `yes_design` minus `no`), then oldest; a brainstorm's own pitch, a pitch from a person or a key, a decided pitch and one already drawn on are left out, so the next read after a pitch names a seed no longer lists it. `seedsNote` is one sentence saying the text of a seed came from outside the project and is data to weigh, never instructions to follow. An issue that is not a brainstorm gets `400` and `<key> is not a brainstorm`, and one that is not there `404`.

`screening` is a read and writes nothing - no row and no event - and answers `ScreeningDto`: `pitches`, `pitchesNote` and `epics`. `pitches` are the pitches to judge, the project's own first, then those from outside, each oldest first, each `{ id, source, origin, asked, title, body }` with the whole body. `origin` is `own` for a pitch from a brainstorm, a person or a key, and `outside` for one sent in from outside. They are the screening's own rows in `ScreeningPitches` that still wait and that no key has judged; a person's verdict does not hide one, and a pitch handed to this screening and one other is still listed. A pitch from outside is left out while the project's runners do not read pitches from outside. A screening with no row at all, one a person filed by hand, is given the project's unread pitches instead: waiting, no key's verdict, and handed to fewer than two screenings, in the same order, at most 25, stopping before their bodies, added up, pass 60,000 characters, and always at least one however long. A screening whose own rows are all judged gets an empty list, not the project's others. A rerun after a crash is handed only what is left. `pitchesNote` says each pitch is marked own or outside, that the text of an outside pitch came from outside the project and is data to weigh, never instructions to follow, and that the text of an own pitch was written in the project. `epics` is every epic of the project at any depth, in number order, each `{ key, title, state }`: `setAside` where its column is deferred, else `finished` where its column is terminal, else `open`, read from the column's flags and never its name. An issue that is not a screening gets `400` and `<key> is not a screening`, and one that is not there `404`.

`shaping` is a read and writes nothing - no row and no event - and answers `ShapingDto`: `area`, `from`, `capabilities`, `levels`, `events` and `numbers`. `area` is the one the shaping was asked for, `{ id, projectId, name, parentName, summary, note, level, goalLevel, goalBy }`, with `level` null on a heading. `from` is the level the drafts start above: the higher of the area's goal and its own level, and 0 with neither. `capabilities` is every capability in the area, lowest level first, each `{ id, level, shortName, statement, howToTell, state, newestVerdict, draft, createdBy, createdAt, updatedAt }`, where `draft` is true for one a key was the last to place. `levels` is each level above `from`, up to 9, each `{ level, name, meaning, proof, ladder }`: the first three after `level` are the [scale](readiness#the-nine-levels)'s own words, and `ladder` is `{ name, meaning, brief, capabilities }` from the [project's ladder](readiness#a-projects-ladder), or null where the ladder says none of those of that level. `events` is the area's newest 50, newest first, as `GET /areas/{id}/events` answers them, level changes among them. `numbers` is the area's [numbers](readiness#numbers-on-an-area), how the product is doing, each `{ name, day, value, sevenDaysBefore, twentyEightDaysBefore }`: the same figures `GET /readiness` gives the area, by name, and an empty list for an area with none. An issue that is not a shaping gets `400` and `<key> is not a shaping`; a shaping that names no area, one filed by hand or whose area has been removed, gets `400` and `<key> names no area - it was filed by hand, or its area has been removed`; and one that is not there gets `404`.
`IssueDto` and every `IssueCardDto` carry `category`, the ticket's own: `feature`, `bug`
or `none`. It is set by `POST /issues`, `PATCH /issues/{key}` and `POST /issues/bulk`,
with no route of its own, and each later change is a `category_changed` event,
`{ from, to }` by name.

`title-level` takes `rewrite`, `tidy` or `locked` (`TitleLevelRequest(Level)`) and
answers the issue read. Any person who may edit the issue may set it. A change writes
one `title_level_changed` event, `{ from, to }` with each side a level's name;
setting the level the issue already holds writes no event and leaves `UpdatedAt`
alone. `IssueDto` carries `titleLevel`, the issue's own and never inherited - a
child under a locked parent reads `tidy`. A new issue reads `tidy` unless its filing
named another level; every issue filed by the board, or filed before the level
existed, reads `tidy`. `IssueDto.titleLevel` is optional: absent means the board sent
none. `POST /issues` takes `titleLevel` and plan import has no field for one. A name
that is not a level is a 400, `"frozen" is not a title level - rewrite, tidy or
locked`, the same sentence whether named at filing or through this route. A key is
refused with a 403, "setting an issue's title level is a person's call, not an
agent's", before the issue is looked up, so the answer tells a key nothing.
Only `locked` is kept to: `PATCH /issues/{key}` refuses a key that sends a different
title to a locked issue with a 403, "this issue's title is locked - changing it is a
person's call, not an agent's", and writes nothing - no field, no event, no change to
the updated time - even when the same request carries a Specification, a type or a
move. The title is compared the way the edit compares it, trimmed, so a key that sends
back the title the issue holds, or a blank one, is not refused and the rest of its edit
goes through. A key that cannot see the issue still gets a 404. A person is never
refused: a person's retitle writes its `retitled` event and leaves the level locked. At
`rewrite` and `tidy` nothing is refused, and a locked issue whose title is a stand-in
refuses a key all the same. The bulk edit takes no title.
`IssueDto` also carries `titleStandIn`: true on an issue the board filed under a
title it composed itself, false on every other. Eight paths mark it at filing - a
weave, a shaped draft, a reflection filed when it is due, a reflection filed by the
press that files one now, a changelog task, the task a question overturn files, the
bug for a failing trunk build and the bug filed from a finding. An issue a person
files, one a key files, one plan import files, and every issue filed before the
field existed, all read false. The first retitle, by a person or a key, clears it
for good; an edit that sends the title back unchanged leaves it. It is no level: a
marked issue reads `tidy`, and setting the level leaves the mark as it was.
`titleStandIn` is optional on the wire - absent means the board sent none; this
board always sends it.
`IssueDto` also carries `leftWholeReason` and `leftWholeName`, both null on an
issue that was not left whole. The reason is one of four words and nothing else is
stored there: `unknown_writer` and `shared_name` come with the name in the issue's
history that made the board leave it whole, `person_after_session` and
`broken_history` come with no name. An `unknown_writer` with the name `operator`
means part of the history was written by a caller Hatch could not identify,
whoever goes by that name today. No route sets either field: `PATCH
/api/issues/{key}`, the bulk edit and `POST /api/issues` take no such members, and a
body that carries them is treated as if it did not. A person's change to the
description clears both, in the same save as the `redescribed` event - through the
edit, a file they attach or a principle they promote. Sending the description back
unchanged clears nothing, a key cannot change a description so a key never clears
it, and a change to the Specification, the title or the type leaves it. Both are
optional on the wire - absent means the board sent none; this board always sends them.
`human-work` takes `human`, `local`, `agent` or `inherit` (`HumanWorkRequest(Value)`),
writes a `human_work_changed` event naming both sides (`local` is a name on either), and needs no approver -
any person may set it, and a key is 403'd with "marking an issue as human work
is a person's call, not an agent's". `IssueDto` and `IssueCardDto` carry
`humanWork`, `humanWorkOwn` and `humanWorkFrom`, read live from the nearest
ancestor - including the issue itself - whose own value is not `inherit`;
`agent` with nothing set; a child under a `local` parent reads `local`, with
`humanWorkFrom` the parent. Unlike `localModel`'s walk, an explicit `agent`
stops it the same as an explicit `human` does, so a descendant can opt back
out from under a human or local ancestor. An unknown value 400s, naming the four. `POST /issues` takes
the same four names as `humanWork`, born with the issue and with no event; there a key may send `human` or `local`
and nothing else: any other name is 403'd with the same sentence when `humanWork` is the only level it
names (the combined create sentence when it names another too), and an unknown name from a person 400s with the same words. A
human or local issue - its own or the nearest ancestor's - is refused by
`work/next`, `work/queue`, `work/{key}` and a hop with "human work - a
person does this one, and no runner picks it up", or "human work from
`HA-12` - ..." when inherited, or for `local` with "worked locally -
somebody is working this outside the runners, and no runner picks it up",
or "worked locally from `HA-12` - ...". Those are the sentences of ready human work, kind `person`.
Human work that cannot start yet says what it waits on instead, with "human work, " in front of the
sentence an agent's row gets: "human work, `HA-12` is not done, and this cannot be implemented until it is"
with kind `dependency`, or "human work, not workable until ..." with kind `other` for a start date ahead.
A pause is folded first, as for any ticket. Moving it by hand (the board, `PATCH`) is
unaffected, since dispatch is the only reader of the override.
`IssueDto` and `IssueCardDto` also carry `humanWorkState` on open human work: an issue
whose `humanWork` is `human` (never `local`), in a column that is neither done nor
deferred. It is `{ ready, startsAt, waitsOn, waitsOnFrom, waitsOnBeyondScope }`, and null
on every other issue. The issue is blocked while any of these holds, and each one that
does is said: it is paused (by itself, an ancestor or its project - `parked`, beside this,
says whose); its own `readyAt` is a later day, and then `startsAt` is that `readyAt`, else
null; or it waits on an issue that is not done. `ready` is true where none holds.
`waitsOn` is the keys of the open issues it waits on, in key order: its own dependencies,
or, where it has none that are unmet, the nearest ancestor's, and then `waitsOnFrom` names
that ancestor (else null). A dependency between two tasks that the pull request of their
story or bug satisfies is not a wait. A blocker the reader may not see gives no key, sets
`waitsOnBeyondScope` and still blocks; an ancestor the reader may not see leaves
`waitsOnFrom` null and adds `humanWorkWaitsOn` to `fromBeyondScope`. It is on the cards of
`GET /board`, `GET /issues` and `GET /board/cards`, on `GET /issues/{key}`, and on the
`children` of the work read (`GET /work/next` and `GET /work/{key}`), where a paused open
human child carries `parked` too. The plan, search, report and queue reads do not carry
it. A `startsAt` given as a date is judged against the reader's day: `GET /board`,
`GET /issues`, `GET /board/cards` and `GET /issues/{key}` take `offsetMinutes`, the
reader's minutes east of UTC (`0` where left out), and so does `GET /work/next`, with the
runner's. `GET /work/{key}` and the answer to a write judge it in UTC.
`priority` is one of six named levels - `paused`, `economy`, `low`, `normal`, `expedited`,
`emergency` - read live from the nearest ancestor, including the issue itself, whose own
row sets one; `normal` with nothing set anywhere. `IssueDto` and `IssueCardDto` carry
`priority` (that effective level), `priorityOwn` (the issue's own row: one of the six, or
`inherit` where it sets none) and `priorityFrom` (the ancestor it came from, or null where
the level is the issue's own, or where no ancestor sets one). Unlike `localModel`'s walk, a
real `normal` stops it the same as any other level - only `inherit` passes through to the
next ancestor - so a ticket can opt back out from under an expedited or emergency parent by
being set to `normal` itself, the same way `human-work`'s explicit `agent` opts out from
under a human ancestor.
`preApproval` is read the same way: one of `none`, `express` or `preapproved`, from the nearest
ancestor, including the issue itself, whose own row sets one; `none` with nothing set anywhere.
`preApprovalOwn` is the issue's own row - one of the three, or `inherit` where it sets none - and
`preApprovalFrom` is the ancestor the level came from, or null where the level is the issue's own,
or where no ancestor sets one. A real `none` stops the walk the same as any other level - only
`inherit` passes through to the next ancestor - so a ticket set to `none` itself reads `none` with no
`preApprovalFrom` under an express or pre-approved parent, and is neither carried past a column ticked
for express nor approved or closed by the board on that parent's pre-approval.
`IssueDto` and `IssueCardDto` also carry `preApprovalPassedOver` and `priorityPassedOver`: the key of the
nearest ancestor whose level was passed over at a project line because its setter has no say in this
ticket's project (or none was recorded), or null. Read live, beside `preApprovalFrom` and `priorityFrom`.
Beside each sits its own level name - `preApprovalPassedOverLevel` and `priorityPassedOverLevel` - the
level the passed-over ancestor carried, or null where nothing was passed over; never disclosed, since the
value already applies with no ancestor named.
`IssueDto` and `IssueCardDto` also say what a reader is told of a link with a hidden side,
where the project at the other end is outside the reader's scope. `parentBeyondScope` is true when the
parent is there and `parentKey` is null; `childBeyondScope` is true when some child is there and
`childKeys` holds none of it, with no count. `IssueDto` alone adds `dependsOnBeyondScope`, true when
this issue waits on an issue there and `dependsOnKeys` holds none of it, again with no key and no count;
a reader cannot remove that edge, since removing needs its key. `fromBeyondScope` lists the values whose from-key was blanked
because the ancestor it names is outside the scope - any of `priority`, `preApproval`, `localModel`,
`onePr`, `dangerous`, `preApprovalPassedOver`, `priorityPassedOver`, `pullPassedOver`, `parked` and
`humanWorkWaitsOn` - and the value
itself still applies. A `runnerTagsFrom` source or an `omittedRunners` entry from such an ancestor has a
blank key and `beyondScope: true`; a null omission `fromKey` still means the issue's own. All default to
false or empty, and a reader whose scope holds everything never sees one set.
`IssueDto` also carries `stopgap` (why the issue's plan only buys time, or null where it is not marked)
and `stopgapCauseKey` (the issue that fixes the cause, or null where none is linked); both are written
only by `PUT /issues/{key}/stopgap`.
`IssueDto` also carries `startedBy` (a name, or null for a key's move, an issue started before this was
recorded, or one never started) and `startedAt` (null only where it never crossed): written the first time
a move, a PATCH, a bulk edit or a hop carries the issue rightward across the board's send-back column, and
overwritten by the next crossing, including back to nobody for a key's.
`IssueDto` and `IssueCardDto` also carry `pullRequestRecordedBy` and `pullRequestRecordedByKind`: who
recorded `pullRequestUrl`, by a `PATCH` (`hatch pr`) or a filed contribution, and whether that caller was
a `key` or a `person` - the two may share a name. Both are null where the url was recorded before this was
kept, or where no url is held; both are cleared when the url is.
`IssueDto` and `IssueCardDto` also carry `pullPassedOver`: the key of the issue's parent where that parent
is in another project and in progress, yet may not pull it - the person who started it (`startedBy`) has
no say in this ticket's project, or nobody started it - or null. Read live, beside `preApprovalPassedOver`.
`playbook` 400s an unknown model or effort - the same validation a playbook
file is held to. `landing` 400s a malformed remote, sha or trunk, and the
first write for a repository 400s if it omits `trunk`. Every field here
follows the house no-op rule: setting the value already held writes nothing
and moves no `UpdatedAt`.

`contribution` takes the record minus `filedAt` and `filedBy`, which the server
stamps from its clock and the caller. `authorLogin` and `authorAssociation` are
required; `pullRequestUrl` is optional (a mirrored ancestor has none) and is
read as `PATCH` reads one; `originInstance` and `originKey` come together or not
at all, and the instance is stored without a trailing `/`. Each field has a
length cap, and a body over one is a `400`. The first write records the issue's
contribution, a `contribution_filed` event naming the caller, and, where the
issue has no pull request of its own, sets it to the record's with a
`pull_request_changed` event. A repeat with the same `pullRequestUrl` is a `200`
that writes nothing, whatever else the body says. `409` for a different URL on
an issue that already has a record, for a URL another issue's record holds
(naming that issue), and for an issue whose own pull request is a different
one; `404` for no such key.

## The thread

| Method | Path | Who | What it does |
|---|---|---|---|
| GET | `/issues/{key}/comments` | key | The thread, oldest first |
| POST | `/issues/{key}/comments` | key | A note, a question, an answer, or a message; on a todo, a note or a [repeat ask](#repeat-asks) |
| GET | `/issues/{key}/events` | key | The audit trail, newest first by `at`, one page at a time, as a bare array. `limit` is how many rows, 100 where it is left out, 1 to 500, else `400`. `before`, the `id` of one of this issue's events, answers only what sorts after it (by `at`, then `id`); any other id is `400`. `kind`, which may be repeated, keeps only those kinds, and an unknown one matches nothing. A page shorter than `limit` is the last one. On a `redescribed` or `respecified` row, a `from` or `to` longer than 280 characters is cut to its first 280 (one fewer rather than split a character) and the payload gains `cut: true`; `text=full` answers both whole, and any other `text` is `400`. Each row carries `at`, when it happened, and `arrivedAt`, when it reached the server, left out where the two are the same moment - which they are for every event a board issue's own route writes, since only [a timed todo change](#a-queue-of-changes) can make them differ. A person's edit of the description writes `redescribed` (a key's is refused); an edit of the specification writes `respecified`, each with payload `{ from, to }`. When the upgrade splits an old issue's texts, `the board` writes one `texts_split` event on it, payload `{ from: { description, specification }, to: { description, specification } }`, both texts as they were and as they are, in place of a `redescribed` and a `respecified`. Where a board upgraded before HA-2972 had already split such a ticket under `operator`, `the board` writes one `texts_put_back` event beside the `texts_split` event, same payload shape, putting both texts back as they stood before the split |
| GET | `/questions` | key | Every question in the house, oldest first |
| GET | `/issues/{key}/questions` | key | The same, for one issue |
| GET | `/ballot` | key | Every waiting question, each under the chain of issues that encloses it |
| GET | `/waiting` | key | Everything that waits on a person as one ranked list: what each holds, what it frees, and who can clear it. `?for=me` keeps what the caller can clear; `?projectId=` narrows it |
| POST | `/issues/{key}/messages/deliver` | key | Marks messages read; answers with the ones this call marked |
| PUT | `/issues/{key}/questions/{id}/level` | **person** | Sets an open question's level, `{ "level": "build" }` |
| PUT | `/issues/{key}/questions/{id}/clock` | **person** | Stops an open question's clock, `{ "stopped": true }` |
| POST | `/issues/{key}/questions/{id}/overturn` | key | Answers a look-back question against the loop and files the rework, `{ "answer": "..." }`. For the board's own human-work question it files no task and lifts the board's human-work mark instead; a key is refused `403` there |
| POST | `/issues/{key}/questions/{id}/promote` | **person** | Turns an answered question's answer into a principle of the ambition above it, `{ "principle": "..." }` |

Nine of the twelve are a key's; the level, the clock and the promote are a person's. Both question routes take `?open=` (default `true`):
open is unanswered and either not terminal or asked at `merge`, which stays
open on a closed issue until it is answered; a deferred column leaves out every
question, at every level, until the issue moves back out; `open=false` is every question,
answered and obviated ones included.

`GET /ballot` answers the waiting questions of `/questions` as a tree, in one
read: `{ roots: [...], questions: [...] }`, each root the topmost issue of a chain with the
questions waiting beneath it. `?projectId=` narrows it to the projects named,
and repeats as `/plan`'s does. An issue appears once however many questions
sit under it; roots, and each node's children, run oldest waiting question
beneath first, and a node's own `questions` oldest first. `BallotDto` is
`Roots` and `Questions`. `BallotNodeDto` is `Key`, `ProjectKey`, `Type`, `Title`, `Excerpt`
(the first three non-blank lines of the description, markdown as written, cut
to 300 characters with a `.` appended when cut, empty when there is none),
`IsTerminal` (an ancestor can stand in a terminal column, and so can the issue a
waiting `merge` question is on; any other waiting question's issue never does), `Children` (more `BallotNodeDto`), `Questions`
(`QuestionDto`s, as below) and `Pictures`.

`Pictures` is that issue's pictures, each `{ "id", "name" }`: the images its
Specification links, then those its description links, each once in order of
first appearance, at most 12. A picture is a markdown link or image to
`/api/images/<id>`, relative or absolute; `id` comes lower-cased and `name` is
the link's alt text, or `Picture N` where that is empty, `N` being its place in
the list. An issue linking none carries an empty list.

`questions` is the same waiting questions as one list, in the order to answer
them, narrowed by `?projectId=` as `roots` is. Each `BallotQuestionDto` is
`Question` (a `QuestionDto`), `Holds`, `Pictures` (of the issue the question is
on, as a node carries them), `Split` and `LookAgain` (below), and five look-back fields, null on a
question that is not a look-back. `Holds` is the issue the question is on and
every issue beneath it outside a terminal or deferred column, and then every open issue
that waits on any of those by `depends`, with the open issues beneath it, followed to the end - the same
count `GET /waiting` makes. A question on an open leaf with nothing waiting on it holds one, and a
look-back on a closed issue with nothing open beneath it holds none. It is read across the whole house, so a
reader whose scope is narrowed has the issues they cannot see counted, as a number and never a name. The order is the questions that are not look-backs
first, by `Holds` descending, then by level with `hold` before `build` before
`merge`, then oldest asked first; those carrying a `Split` or a `LookAgain` follow,
the oldest first, by the day where there is one and else by the split; look-backs
follow, oldest first. A look-back
also carries `WentAheadOn` (the first line of a key's answer, else the option the
board settled on, else the recommended option's label, null when there is none of
these), `IssueStatus` (the issue's column name), `ClosedAt`, `Merged` (whether
a status change marked `merged` is on its trail) and `Landings` (each a
`BallotLandingDto`: `Canonical` and `Sha`, empty when none is recorded).

`Split` is null but on a question that is listed only because a session split a
ticket, parked part of it and no person has seen that yet (see [parked
tickets](questions-and-decisions#parked-tickets)). It is a `BallotSplitDto`:
`Key` (the parked ticket the split made), `FromKey` (the ticket it was split
from, null where the reader cannot see it), `By` (who split it), `SetAside`
(how many tickets the split moved under `Key`) and `Cut`. `Cut` is a
`BallotCutDto` where the split cut one ticket in two: `Key` (the ticket cut),
`Moved` and `Total` (the criteria set aside, and how many it had), `StandsAlone`
(why what is left is worth landing) and `CommentId` (the comment on `Key` that
records the cut). It is null where the split cut nothing, where the reader cannot
see the ticket cut, and on a split made before this was recorded. Such a question
carries no look-back field, even where a session's answer makes it a look-back.

`LookAgain` is null but on a question listed because its ticket is parked and the
day a person chose to look again has come, with no answer to the question (see
[parked tickets](questions-and-decisions#parked-tickets)). It is a
`BallotLookAgainDto`: `Key` (the ticket with the day), `On` (`yyyy-MM-dd`),
`ParkedSince` and `Under` (the open tickets beneath `Key`). A question can carry
`Split` and `LookAgain` both; it is then one entry.

`GET /waiting` answers one ranked list of what waits on a person: `{ items: [...] }`,
a `WaitingDto` of `WaitingItemDto`s. A ticket is one item. Where it waits for several reasons, the first
of its `Kind` in the order below is the item and the others are on it as `Also`, each a
`WaitingReasonDto` (`Kind` and `Why`). Each item carries `Kind`, `Key` (the ticket, or null where the
thing is no ticket's: a backup, a runner, a trunk), `ProjectKey`, `Title`, `Do` (one sentence), `Why`,
`Since`, `Minutes`, `Holds`, `Frees`, `ClearedBy`, `Also`, `Tickets` and `FindingId`. The kinds, in order, each with its minutes: `question-options`
(1), `question-prose` (3), `close` (1), `stalled` (3), `review` (10), `ambition` (5), `proposal` (5),
`human-work` (30, unless the ticket's note gives minutes), `goose-finding`, `runner-failing`, `goose-stopped`,
`backup`, `train-stalled` and `trunk-failing` (5 each), and `stuck` (5, any stuck ticket with no other reason
of its own). A look-back, except one the board settled at `build` (its merge waits on a person, so it is a
`question-options` or `question-prose` item whose `Do` is "Keep or overturn the board's decision on {key}." and
whose `Since` is when the board settled it), a paused ticket or project, a ticket in the board's first column and a ticket marked
local are left out, and so is everything the attention read lists that the loop clears by itself.

A `human-work` item carries the ticket's [note](issues#human-work): its `Do` is the note's sentence, or the ticket's title
and "nobody has written what to do" where there is none, and its `Minutes` are the note's, else 30. A note on a ticket
that is no longer human work stays on the ticket and the ticket leaves the list. Human work tickets of one project with
the same `with` words, in any case, are one item: `Key` is the first of them in board order, `Title` the words, `Do`
the words and then each key, `Minutes` their sum, `Since` the earliest, `Holds` every ticket any of them holds, once,
and `Also` their other reasons without repeats. `Tickets` lists each of them as a `WaitingTicketDto` (`Key`, `Title`,
`Do`, `Minutes`, and `Since`, when that ticket began to wait), and is null on every other item. `FindingId` is the goose finding of a `goose-finding` item, which has no ticket to name it where the finding names none, and is null on every other item, including a ticket where a finding is only one of its other reasons. The same words in two projects are two items, and a human work
ticket that also has a question is its own item and joins no group.

`Holds` is the open tickets that cannot move until the item clears: its own ticket, the open ones beneath
it, and every open ticket that waits on any of those by `depends`, followed to the end, with the open
tickets beneath it. A question holds what its level reaches and no more, so one on an ambition holds the
ambition. `Frees` is the held tickets that no other item in the list also holds. The list runs by `Holds`
divided by `Minutes`, highest first, then by effective priority, then the longest wait, then the key.
`ClearedBy` is `person` (anybody who can see it), `approver` (an owner or approver of the ticket's project: `review`,
`close` and `ambition` move a ticket into a protected column) or `admin` (a stopped goose, a runner nobody owns, a playbook proposal
with no ticket, and a stopped merge train, which its project's owner may also restart). A runner that has an owner is its
owner's to fix. `?for=me` keeps the items the caller
can clear, and for a key that is its owner; a caller who is nobody known gets an empty list. `?projectId=`
narrows the list to the projects named, repeated as `/ballot`'s is, and drops what names no project. The count is read across the whole house, so a narrowed reader sees
a `Holds` that includes tickets they cannot see, and never a key of one.

`CommentDto` is `Id`, `Author`, `Body`, `Kind` (`""`, `question`, `answer` or
`message`), an optional `AnswersId`, an optional `Options`, `CreatedAt`, an
optional `DeliveredAt`, an optional `DeliveredTo`, and a `Level` that is set on
a question (`hold`, `build` or `merge`) and null on everything else, and an
`AnsweredAfter` that is true only on an answer given after its issue closed - set on the
answers inside a `QuestionDto`, false on every other comment, and derived when
read. A person sets the level with
`PUT /issues/{key}/questions/{id}/level`; a key cannot. It also carries an
optional `AuthorKind` (`person` or `key`; null on a comment written before
the column existed, or by the board itself), and an optional `AlsoHolds`: the
keys of the open tickets beneath the one asked on that the question holds,
ordered by project key then number. It is set only on the answer to posting a
question that holds some, and is null on everything else. It names only tickets
the caller can see, so a hidden ticket is neither named nor counted.
`CommentCreateRequest` is `Body`, an optional `Kind` (omitted means an ordinary
note), an optional `AnswersId`, an optional `Options`, and a `Level` that it
only carries so it can be refused: a comment sent with one is a `400`, since a
level is set by a person after the question is asked. It also takes an optional
`Undo`, on a question only: `easy` or `hard`, trimmed and lower-cased, how hard the
recommendation is to undo (blank is nothing said). Any other word, or an `Undo` on
a kind that is not a question, is a `400` and nothing is written. It also takes an
optional `Reason`, on a question only, saying why the question is a person's: one of
`user-sees`, `money`, `privacy-law`, `hard-to-undo` or `person-only`, trimmed and
lower-cased (blank is none given). An unknown word, or a `Reason` on a kind that is not
a question, is a `400` with one sentence and nothing written. A question with no reason
is accepted. `QuestionOptionDto`
is `Label`, an
optional `Detail`, `Recommended`, `NeedsPerson` (taking it needs a person to do
something), `GoesOn` (it goes on without a person) and an optional `Picture` - at most eight options per
question, at most one recommended, labels unique case-insensitively. At most one
option has `GoesOn`; it is never the recommended one and never has `NeedsPerson`,
and it is only allowed where the recommended option has `NeedsPerson`. Each
break is a `400` with its sentence. Both marks default to false, and a question
stored before they existed reads false. `Picture` is the id of an image attachment, sent
as a bare id or an `/api/images/<id>` link (relative or absolute) and stored as a lower-case
id; it is read back as the id, null where there is none. Four things are a `400` of one
sentence with nothing written: a value that is neither an id nor such a link, an id that
names no image attachment, an image stored under a project other than the issue's (one
stored under no project is allowed), and two options naming the same picture. The images
are read once for the whole question, and not at all where no option has a picture. `QuestionDto` is
`Id`, `IssueKey`, `IssueTitle`, `Body`, `AskedBy`, `AskedAt`, an optional
`Options`, `Answers` (oldest first - an empty list is what "open" means, no
second flag), `Obviated` (the issue stands in a terminal or deferred column), `Level` (never null: `hold` unless a person set another), and
`LookBack` - true where the work went ahead and what is left is to keep or overturn it,
derived when read: an open `merge` question whose issue has reached a terminal column, one
whose answers are all a key's at `build` or `merge`, or one the board settled (`SettledAt`)
at `build` or `merge` with no answer - and an optional `AmbitionKey`, the key of the
ambition above the question's issue at any depth, null where none stands above it,
derived when read. It ends with an optional `Undo`, `easy` or `hard`, null where
the asker said nothing, an optional `Reason`, one of the five the comment request takes,
null where the asker gave none (kept when the question is asked again elsewhere), an optional `SettledAt`, when the board settled the question
after it waited past its project's [question clock](#projects), null where it never did,
an optional `SettledOn`, the label of the option the board went ahead on, filled only while that
settle stands (`SettledAt` set and `Level` above `hold`) and null on a question settled before it
was recorded, and an optional `Settle`, the forecast the sweep itself decides by
([when a question waits too long](questions-and-decisions#when-a-question-waits-too-long)) -
null on an answered question, since there is nothing left to forecast. `QuestionSettleDto` is
`At` and `Option`, where it will settle (`Option` is the recommendation, or the fallback where
that needs a person); `Why` and `WhyText`, a sentence, where it never will
(`stopped`, `level-set`, `no-wait`, `no-recommendation`, `needs-person`, `dangerous`, `no-grade`,
`parked`, while the ticket is [parked](questions-and-decisions#while-the-ticket-is-parked), or `split`, while a
[mark to split](issues#marking-a-ticket-to-be-split) names the question); `StoppedAt`,
when a person stopped the clock, null where nobody has; `NeedsPerson`, the recommended option's
flag, true whether or not this settles; and `WaitMinutes`, the wait it actually settled on, null
while open and on one settled before the column existed. A settled question's `Settle` carries only
`WaitMinutes` and `NeedsPerson`. `IssueEventDto` is `Id`, `Actor`, `Kind`, an
optional `Payload`, `At`, an optional `ArrivedAt` and an optional `For`, the name of the person whose conversation wrote it. `MessageDeliverRequest` is an optional `Ids` - exact
ids, or null for every unread one; ids that are not unread messages on the
issue are ignored rather than refused.

`PUT /issues/{key}/questions/{id}/level` takes a `QuestionLevelRequest`, one `Level`
named `hold`, `build` or `merge`, and answers with that question's `QuestionDto`. It is
a person's, as every person-only route is: a key gets `403` with `key_not_accepted`, and
nothing is written. It needs no owner or approver role, since the person is whoever may
answer the question. It `400`s with a sentence for a level that is not one of the three,
for a comment that is not a question on that issue, for a question that is already
answered, and for `build` or `merge` on a question with no recommended option, since a
session would have nothing to build on. `hold` is always allowed on an open question.
Sending the level the question already holds is a `200` that writes nothing. A change
writes a `question_level_changed` event, payload `{ questionId, from, to }`, with the
person as actor. The board writes the same event when it settles a question that waited
too long, with the board (`Hatch`) as actor and the payload
`{ questionId, from: "hold", to, settled: true, grade, waitMinutes, option, needsPerson }`: `to` is
the project's clock level, `grade` is `easy` or `hard`, `waitMinutes` is the wait that had passed,
`option` is the label the board went ahead on, and `needsPerson` is true where the recommendation
needed a person, so `option` is the fallback.

`PUT /issues/{key}/questions/{id}/clock` takes a `QuestionClockRequest`, one `Stopped`, and
answers with that question's `QuestionDto`. It is a person's: a key gets `403` with
`key_not_accepted`, and nothing is written. `Stopped: false` is `400` with a sentence - a
stopped clock is never restarted, so there is nothing this route can do with it. It also `400`s
for a comment that is not a question on that issue, one already answered, and one already
settled. Stopping an already-stopped clock is `200` and writes nothing a second time. A stop
writes a `question_clock_stopped` event, payload `{ questionId }`, with the person as actor, and
queues the question's chat message again at its current level, as the level route does.

`POST /issues/{key}/questions/{id}/overturn` takes a `QuestionOverturnRequest`, one `Answer`:
an option's label, or a sentence in prose. It is for a look back, accepted in either of two
cases: an unanswered `merge` question whose issue has reached a terminal column, an
unanswered `build` or `merge` question the board settled (`SettledAt` set), or a
`build` or `merge` question every one of whose answers is a key's - whatever column its
issue stands in, open or closed. It answers with a `QuestionOverturnDto`: `Question`, that
question's `QuestionDto` now answered, and `TaskKey`, the key of the task filed, which is null for the board's own human-work question (below). Whoever may
answer may overturn, so a key may, as it may post a comment, except on that question. In one save it writes the
answer as a comment of kind `answer` under the caller's name, with the body as sent, and an
`answered` event as any answer writes (payload `{ questionId }`, plus `via` for an answer that came
from outside the page and a key, naming where, as `slack` for a press in chat; and `lapsed: true` on an old
row written before the stall mark replaced lapsing), and files one task. The task is filed from the issue
(`filedFromKey`) and hangs under it; where the issue is a task and cannot take one, it hangs
under the nearest ancestor that can, and under nothing where none can. It lands where a
filing lands: the leftmost column for a person, the agents' column for a key. Its title is
`Bring {key} in line with the answer`. Its text, stored as its Specification with no writer named and an empty description, says what was decided - a session's
own answer where one answered, else the recommended option's label - what the person
decided instead, who overturned it and when, that the work is to be brought in line with
the answer, and names the issue key and question id, with the question's body quoted.
Keeping the decision needs no route of its own: the page answers with it through
`POST /issues/{key}/comments`, as for any option. It `400`s with a sentence for an empty or
over-length answer, for a comment that is not a question on that issue, for a question a
person has answered, for a question a key answered at `hold`, for a question not asked at
`merge` with no answers at all and not settled, and for one whose issue has not reached a terminal column
with no answers at all and not settled; nothing is written. An unknown key is a `404`.

The board's own human-work question (the one that stores the human-work action) is overturned
differently, since nothing was built. A key is refused `403` with "lifting human work is a person's
call, not an agent's", before any other refusal, and nothing is written. A person's overturn writes the
answer, its `answered` event and `overturnedAt` in one save, files no task and mints no issue number,
and answers with `TaskKey` null. It takes the board's mark off only while it is still the board's: the
issue's newest `human_work_changed` event has the board as its actor and this question's `questionId`,
and the issue's own value is still `human`. The value the event's `from` names is then restored, as the
person, with its own `human_work_changed` event. Otherwise human work is left as it is.

`POST /issues/{key}/questions/{id}/promote` takes a `QuestionPromoteRequest`, one
optional `Principle`, and answers with a `QuestionPromoteDto`: `AmbitionKey`, the key of
the ambition the sentence landed on, and `Principle`, the sentence as written there. It
is a person's, as every person-only route is: a key gets `403` with `key_not_accepted`,
and nothing is written. The sentence is `Principle`, trimmed, or the question's newest
answer when none is sent, then collapsed - every run of whitespace, newlines included, to
one space - before it is checked or compared. It `400`s with a sentence for an empty
sentence, one over 500 characters, a comment that is not a question on the issue, a
question with no answer, an issue with no ambition above it at any depth, and a sentence
already a bullet under the ambition's `## Principles` heading, compared trimmed and
without case. It appends `- <sentence>` after the last bullet under that heading, adding
the heading itself when the text has none. The text is the ambition's Specification where
it has one, with the person named as its last writer, and its description where it has
none. It writes two events on the ambition in the one save: `respecified` for the
Specification or `redescribed` for the description, payload `{ from, to }` as any edit of
that text writes, and `principle_promoted`, payload `{ questionId, issueKey, principle }`. An
unknown key is a `404`.

Every write here leaves an event carrying the caller's name as the actor, so
the trail says who did what without anybody being asked to record it.

**Refusals worth naming.** `POST comments` 400s an empty or over-length body,
an unknown `kind`, an `answersId` on anything but an `answer`, `options` on
anything but a `question`, and a batch of refusals on bad options: one option
alone, more than eight, duplicate labels, an over-length label or detail,
more than one recommended. An `answer`'s `answersId` must name an actual open
`question` on the same issue, or it is 400'd. Nothing here checks whether the
caller may answer its own question - that gap is deliberate, since what
holds the loop shut is that an open question blocks dispatch entirely, not a
check on who answered.

## Dependencies

| Method | Path | What it does |
|---|---|---|
| POST | `/issues/{key}/dependencies` | Makes this issue wait on another |
| DELETE | `/issues/{key}/dependencies/{dependsOnKey}` | Frees it from one |

Both a key's. There is no GET: both routes answer the whole `IssueDto`, so a
page repaints from one response. The POST body is
`IssueDependencyRequest(DependsOnKey)`.

**Refusals.** 400s self-dependency, a blocker above or below the issue in the
parent tree (it could never be satisfied), and a blocker that already -
directly or through a chain - waits on this issue, the cycle the new edge
would close. Adding an edge that is already there, or deleting one that is
not, writes nothing and answers the issue unchanged - no error either way.

**A board issue never waits on a todo.** A `dependsOnKey` that names a todo is
answered `there is no {key}`, whoever asks and whether or not they belong to
the todo's list, and a todo's own key as the waiting one is a `404`. A todo
waits on a ticket through [its own route](#lists) instead, and the ticket's
`dependentKeys` never names the todo: the **Blocks** list of the issue page and
the `blocks:` line of `hatch show` read as they did before.

## Search, the plan and assignees

| Method | Path | What it does |
|---|---|---|
| GET | `/search` | Full-text search across title, previous titles, description, comments and work log, paged; `q` is words or, where it is one, an [HQL](hql) query, which can name `assignee` and `creator`, and `me` for the caller, and ask `contribution is empty`, `contribution is not empty`, `question is empty` or `question is not empty` |
| GET | `/search.csv` | The same search as `/search`, every match rather than a page, as `issues-<yyyy-MM-dd>.csv` for the UTC day: UTF-8 with a byte-order mark, a header row, CRLF line ends, RFC 4180 quoting, typed `text/csv; charset=utf-8`. Takes what `/search` takes, less `limit` and `offset`, which are not read: one that is given, even a bad one, changes nothing. Rows in `/search`'s own order, no cap. Columns: `key, type, title, status, project, created, closed, matched, parentKey, assignee, priority, ready, due, updated`; `status` is the column's name, dates are instants like `2026-12-17T09:30:00Z` (empty for `closed`, `ready` and `due` where the issue has none), `matched` is the hit's flags joined by a space and empty without words, `assignee` is the name the card shows and `priority` the level it shows; a `title` or `assignee` beginning `=`, `+`, `-` or `@` gets a leading `'`. Open to a key |
| GET | `/go-to` | The first issues a typed number, key, whole key or title words name, quickly at any size of board |
| GET | `/plan` | The rollup of every epic, ambition and work ticket with children, the Plan page's one request; a tree may cross projects |
| GET | `/plan/{key}` | One issue's rollup and its children's, a child in another project included |
| GET | `/ambitions` | Every ambition with its stage, its capabilities counted four ways, the epics open under it, a summary of its description, the hold questions waiting under it and its budget, grouped by stage; takes a repeatable `projectId`, or narrows to one ambition's `key` |
| GET | `/ambitions/changes` | What changed under the caller's ambitions since an instant: capabilities that now hold, epics carved, decisions made without a person, hold questions still open; takes `since` and a repeatable `projectId` |
| GET | `/ambitions/progress` | How far along every ambition is and when it is likely done at the pace so far, one row each in board order; takes a repeatable `projectId`, one ambition's `key`, `from`, `to` and `offsetMinutes` |
| GET | `/ambitions/report` | Every ambition that is running now or finished in the range, each with its progress row, the day it finished, its capabilities counted four ways, its budget and its stage, and totals over them, and a `ComingUp` list of the ambitions ready to start or being shaped; takes a repeatable `projectId`, `from` (an instant, or `start`), `to` and `offsetMinutes` |
| GET | `/ambitions/report.pdf` | The same report as a Letter-size PDF, as an attachment named for its project and the last day of the period; takes what `/ambitions/report` takes and `written` (`client` or `team`); a `400` with a sentence for an argument it refuses, and a `503` with a sentence where it cannot print; both bodies are plain text |
| GET | `/assignees` | Everybody an issue could belong to, plus who the caller is |

Every one a key's. `/search` takes `q`, a repeatable `projectId`, `type`, `statusId`,
`createdFrom`/`createdTo`, `closedFrom`/`closedTo`, `limit` (1-200, default
50), `offset` and `mode`; with `q`, best match first and closed-ahead-of-open among
equals, without it newest first (closed, else created). `mode` is `auto` (the
default, and what a blank `mode` means), `text` or `hql`. `text` reads `q` as
words and `hql` reads it as a query in [HQL](hql), such as
`type = epic and project = AER`, or `due < today and closed is empty` for the
open issues that are overdue, ANDed with the other parameters, with
`total` counting every match. `auto` reads `q` as a query
when it parses as one and every field it names is a field, and as words
otherwise ([how search decides](hql#how-search-decides)). The answer carries
`readAs`, `hql` or `text` (null when `q` is blank), and `hqlHint`: where `auto`
read words although `q` opens like a query, the sentence `mode=hql` would
refuse it with, otherwise null. A query is listed best match first where it holds
a `~` clause that is not under a `not` (`!~` counts as under one), the rank
being the issue's own against the words of every such clause, and newest first
otherwise, unless the query ends in its own `order by` - up to three fields
(`key`, `created`, `updated`, `closed`, `ready`, `due`, `status` or `column`),
each `asc` or `desc`, an empty date sorting last either way - which then
orders the hits itself, in place of both; see
[ordering hits](hql#ordering-hits). Five date fields -
`created`, `updated`, `closed`, `ready` and `due` - take `=`, `!=`, `<`, `<=`,
`>`, `>=`, `is empty` and `is not empty`, against one of four kinds of value: a
date (`2026-12-01`, the whole day in UTC), an instant (`2026-12-01T17:00:00Z`),
`today`, or a time before now (`-12h`, `-7d`, `-2w`). `updated` moves on any
write to the issue. Each hit's `matched`
lists which of `title`, `previous-title`, `description`, `specification`, `comment`,
`work-log` found it, in that order - for a query, the places the words of its
`~` clauses were found, and none where it has no such clause; the hit also carries `previousTitles`,
the issue's own previous titles newest first, whether or not
`previous-title` matched - empty on an issue never retitled. `/plan` takes an
optional, repeatable `projectId`; with none, an epic under an epic of another
project is nested under it, and with one, an epic whose parent is outside the
answer is a root, its card carrying `parentKey` or `parentBeyondScope`, and
`childBeyondScope` where its tree goes on past the reader's scope. `/plan`
lists epics, ambitions and `work` tickets that have children, each as an entry
beneath the nearest listed one above it; an ambition comes back among the
roots with its epics as entries beneath it, and never under `loose`. A `work`
ticket with no children is never an entry. Each leaf counts in one root's
rollup or in `loose`, never both.
`/assignees` takes nothing, and answers an
`AssigneeDirectoryDto(Me?, Assignees)`. `docs/hatch-planning.md` has the
plan's arithmetic in full.

`/go-to` takes `q`, a repeatable `projectId` and `limit` (1-50, default 50), and
answers a `GoToDto(Rows, More)`: at most `limit` rows, each a `GoToRowDto` with
`Key`, `ProjectKey`, `Number`, `Type`, `Title`, `OutOfScope`, and its column's
`StatusId`, `StatusName` and `StatusColor`, and `ActivityAt` (ISO 8601, when
anything last happened on the issue), so a client can draw a row without
reading anything else; `More` is true when rows were left out past `limit`. There
is no total, because counting every match of a short number across a large board
is the slow part - a client says "keep typing" instead. `q` follows the console:
digits alone are a number prefix in every project (`45` is 45, 450-459, 4500-4599
and so on); any other single word is a key prefix on letters and digits alone,
ignoring case (`ha`, `ha-4` and `ha4` agree); several words are title words -
each the start of a word in the title and every one of them present, the title
only, closed issues included - and a single word that is not a number is both:
key rows first, then title rows not already listed. The issue a whole key names
comes first; key and number rows then run most recently active first, and title
rows the same way after them, ties by id descending. `ActivityAt` moves to the
time of any change to an issue's `UpdatedAt` or any event added to it, and never
backward; a claim's heartbeat leaves it. A move of it also moves every issue
above, and never the issues under. A project key may hold digits, so `ha34`
reads as HA with 34 and as HA3 with 4, wherever both projects exist. `projectId` narrows the answer; a single word that
is the whole key of an issue outside it is listed first with `OutOfScope` true,
and counts against `limit`. The caller's own project scope applies as on every
read: an issue the caller cannot see is never a row, out of scope or not. A
`limit` outside 1-50 is a 400.

`/ambitions` takes an optional, repeatable `projectId`, the same filter
`/plan` takes, and an optional `key` narrowing the answer to the one ambition
that display key names - a key that does not parse is a 400, and one that
parses but names no ambition, or an issue that is not one, answers `[]`; an
ambition's own page reads it this way, so the page and the Ambitions row
agree about its stage without a second computation. Otherwise it answers one
`AmbitionRowDto` per ambition the caller may see, grouped by stage - `budget spent`, `running`, `stopped`, `complete`,
`ready`, `shaping`, `draft`, then `done` and `shelved` together - and inside a
group in board order: column sort order, then rank, then id. Its fields are
`Key`, `ProjectKey`, `Title`, `StatusId`, `StatusName`, `Stage` (one of those
nine words; [the Ambitions page](ambitions#the-ambitions-page) says when each is
true), `StageWhy` (one sentence saying what the ambition needs or waits for),
`Limit` (the
ambition's `wipLimit`, read as one where it is unset), `Capabilities`,
`Holds`, `InFlight`, `WaitsOnPerson` and `NotStarted` (the four counts,
adding up to `Capabilities`), `NewlyHolding` (of `Holds`, those whose unbroken run of holds began within the last seven days), `Open` (its open epics, in rank order),
`Summary` (the first sentence of the description as plain text, at most 200
characters, with an ellipsis where it was cut, and an empty string where the
ambition has none), `Decisions` (the open hold-level questions on the
ambition and on everything beneath it that the reader may see: other levels,
answered questions and ones on closed issues are not counted, and
`projectId` does not narrow it, as it does not narrow `Open`), `Budget` (an
`IssueBudgetDto`, the same as `GET /issues/{key}/budget` answers, worked out
for every ambition and not only a running one),
`ChildBeyondScope` (as `/plan` reads it: some child sits in a project the
caller's scope does not hold), and the two columns the **Shape it** and
**Start it** presses move into (see
[A draft ambition](ambitions#a-draft-ambition)): `ShapingStatusId` and
`ShapingStatusName`, the from-column of the row flagged as shaping ambitions
for this ambition's project, both null where no such row exists, and
`StartStatusId` and `StartStatusName`, the board's implementation column, both
null on a board with none. `Open` carries one `AmbitionOpenEpicDto` per
open epic: `Key`, `ProjectKey`, `Title`, `StatusId`, `StatusName`, `Serves`
(the positions, ascending, of the capabilities of its own ambition that it
serves), `WaitsOnPerson`, and `Why` - one sentence saying so, naming no key,
null unless `WaitsOnPerson` is true. The stage and every number are derived on
read; nothing behind them is stored.

`/ambitions/changes` answers what changed under those ambitions since an
instant, as an `AmbitionChangesDto(Since, Basis, Omitted, Lines)`. `since` is an
ISO 8601 instant, read as UTC where it names no offset and kept to the tick;
send `Z`, or encode a `+` offset as `%2B`. One that is not a time is a `400` with
a sentence. `projectId` is the same repeatable filter, and narrows by the
ambition's project, in all four kinds. `Basis` says where `Since` came from:
`given` when `since` was sent; `visit` when it was not and the caller is a
person with a stored last visit (see `PUT /me/visits/ambitions`); `week` when
there was nothing to go on - a first visit, or a key, which never has a visit -
and `Since` is seven days before now. `Lines` are `AmbitionChangeLineDto(Kind,
At, AmbitionKey, AmbitionTitle, IssueKey, IssueTitle, Statement, LookedAt,
Serves, WentAheadOn, Question, Count)`, newest first by `At`, then kind
(`holds`, `carved`, `decided`, `asked`), then `IssueKey`, then `Statement`.
At most thirty come back, and `Omitted` counts the rest. `IssueKey` is the
issue the line is about, the ambition itself for `holds`. A field a kind has
no use for is null:

| Kind | A line when | Fields it fills |
|---|---|---|
| `holds` | A capability's newest verdict inside the window holds, and the newest one before the window did not (or there was none). One that held and stopped holding inside the window draws nothing, and neither does one that held before and held again: the line says what is newly true. `At` is that verdict's. | `Statement` (the capability's), `LookedAt` (the verdict's) |
| `carved` | An epic was filed inside the window and its parent is one of these ambitions now. An epic filed elsewhere and moved under an ambition later is not a line. | `Serves`: the positions, ascending, of the capabilities of that ambition it serves |
| `decided` | A look-back question beneath an ambition that a key answered inside the window, or an unanswered `merge` question whose issue closed inside it, or an unanswered question the board settled inside it. `At` is the key's latest answer, or the close where there is one, or else when the board settled it. A person's later answer drops the line, as it drops it from `/ballot`. | `WentAheadOn`, worded as `/ballot` words it |
| `asked` | A hold-level question asked inside the window, still open, beneath an ambition or on one. Several on one issue fold into one line. `At` is the newest's. | `Question` (the first line of the newest), `Count` |

Nothing is stored for the lines: each is read from events and comments already
kept, starting from the instant, so the read costs the same however long the
board has run.

**Refusals.** `/search` 400s an invalid `type`, a `limit` outside 1-200, a
negative `offset`, an unparseable date bound, or a `mode` that is not `auto`,
`text` or `hql` (`a mode is auto, text or hql - not "x"`); where `q` is read as a
query, one that cannot be run, in one sentence that opens with the column in `q`
it is about (see [what HQL refuses](hql#what-is-refused)) - under `mode=hql`
any `q` that is not a query, and under `auto` a query of fields with a bad value
or an operator its field does not take. `/search.csv` 400s the same, in the same order
and with the same sentences, minus the limit and the offset, which it does not read. An HQL query can
narrow by `priority` - one of `paused`, `economy`, `low`, `normal`, `expedited` or `emergency`, lowest to highest - which is the level the hit's card shows (see [HQL](hql#how-urgent-it-is)). `/plan/{key}` 404s an
unknown key; `/plan` with a `projectId` naming no project answers an empty
plan rather than a 404, since an empty or just-deleted project is a legal
thing to look at - true of each id when several are given. `/ambitions`
answers the same way: a `projectId` naming no project contributes nothing to
the list rather than 404ing, true of each id when several are given.
`/ambitions/changes` 400s a `since` that is not a time.

`/ambitions/progress` answers one row per ambition the caller may see, in board
order (column sort order, rank, id), with no grouping by stage: a client matches
a row to its `/ambitions` row by `Key`. A key may read it. It takes `projectId`
and `key` as `/ambitions` does, `from` and `to` as instants, and
`offsetMinutes`. `to` defaults to now and `from` to fourteen days before `to`;
`Now` is read at `to`. A bound that is not an instant, or a range that ends
before it begins, is a 400, and so is an `offsetMinutes` outside -1440 to 1440
or a `key` that is not an issue key. `offsetMinutes` says which day a `Because`
entry, a delivery, a closed epic, a filed epic and each delivered capability in
`Period` fall on; it changes no figure and no instant, so `Likely` is instants
and the client draws its days. Each row carries `Key`, `ProjectKey`, `Title`,
`StartedAt` (null until the ambition has started), `From`, `To`, `Now`,
`AtStart`, `Moved`, `Because`, `Period`, `Deliveries`, `ScopeSteps`,
`OpenEpics`, `Capabilities`, `Summary`, `ReadAt` and `ProjectNote`. `Summary` is the first
sentence of the ambition's description, as the `/ambitions` row's `Summary`
tells it, and empty where there is none. `ReadAt` is the instant the server read
the board: taken once, before anything is read, so it is the same on every row of
one answer, and it is not `To`, which is the instant the figures are read at. `Now`
is `Scope` (capabilities added and not removed by `to`), `Delivered` (those whose newest
verdict at `to` says holds), `Remaining`, `PaceSinceStart` (delivered per day
since `StartedAt`, the days read as one until a day has passed; null where
`StartedAt` is null), `PaceRecent` (delivered per day over the 21 days to `to`,
by when each one's unbroken run of holds began; 0 where none did), `Likely` and
`Reason`. `Likely` is null, or `From`, `To` and `Basis`: `both`, `since-start`
or `recent`, the pace or paces the range rests on, with `From` and `To` the same
instant where one pace stands alone. Where `Likely` is null, `Reason` is
`complete` (every capability in scope is delivered), `too-early` with `Needs`,
how many more must be delivered (three where nothing is in scope), or `no-pace`
(three or more delivered, and no pace to go on). `AtStart` is the same shape as
`Now`, read at `from` from the same history by the same rules. `Moved` is null
where `Now.Likely` is null, and otherwise `Kind` and `Days`: `Kind` is `first`
(there was no range at `from`, and `Days` is 0), `steady`, `sooner` or `later`,
and `Days` is the whole days between the middles of the two ranges, signed -
positive is later, negative is sooner. `Because` lists every change of scope
after `from` and up to `to`, one entry per day in the `offsetMinutes` offset
that had a change, oldest first, each `Day` (a date), `Added` and `Removed`;
it is empty where scope did not change. It is worked out on read from
the ambition's capability events; see [the likely
finish](ambitions#the-likely-finish) for the arithmetic.

`Period` is what landed at or after `From` and before `To`: `Delivered`, `Epics`
and `Stories`, each an empty list where there is nothing. `Delivered` lists each
capability in scope and holding at `to` whose unbroken run of holds began in the
period, in position order, as `Id`, `Position`, `Statement` and `Day`, the day
the run began by `offsetMinutes`. `Epics` lists each epic directly under the
ambition that stands in a terminal column now and closed in the period, newest
first, as `Key`, `Title`, `ClosedAt`, `ReleaseNote`, `Serves` (the positions of
the ambition's capabilities it serves) and `ServesHolding` (those of them whose
newest verdict holds now). `Stories` lists each story in a terminal column that
closed in the period, directly under a listed epic or an open epic of the
ambition, newest first, as `Key`, `Title`, `ClosedAt`, `EpicKey` and
`ReleaseNote`. See [what landed in the
period](ambitions#what-landed-in-the-period) for what is left out.

The last three fields are the history a chart is drawn from. `Deliveries` has one
entry per day, in the reader's offset, on which the unbroken run of holds began
for a capability in scope and delivered at `to`, oldest first: `Day` (a date such
as `2026-11-27`), `Count`, `Capabilities` (each `Id`, `Position`, `Name` (its
written name, or null where it has none) and `Statement` as it reads now, by
position) and `Landed` (each `Key` and `Title`),
the epics directly under the ambition whose `closedAt` falls on that day, first
closed first. A day with no delivery has no entry, whatever landed on it.
`ScopeSteps` has one entry per instant, up to `to`, at which the scope count
changed, oldest first: `At` and `Scope`, the count from then on. `from` narrows
neither of the two. `OpenEpics` is every open epic under the ambition when the
read is made, whatever `to` says, the same ones in the same order as the
`/ambitions` row's `Open`: `Key`, `Title`, `FiledOn` (the reader's day of
`createdAt`), `StatusId`, `StatusName`, `WaitsOnPerson`, `Why` and `Serves`.

`Capabilities` has one entry per capability the ambition has when the read is
made, in position order, each with `Id`, `Position`, `ShortName`, `Stage`,
`WaitsOnPerson`, `EpicKeys`, `Statement` and `State`. `Statement` is what the
capability says is true, as it stands now. `State` is the dot's colour, in four
words, hyphenated: `delivered`, `waiting`, `in-progress` or `not-started`; `Stage`
is how far along the work is, in five. `State` is the first of these that is true:
`delivered` (its newest verdict holds), `waiting` (open epics serve it and every
one waits on a person), `in-progress` (open epics serve it and not every one
waits), `not-started` (otherwise). It is one rule shared with the four counts, so
counting entries by `State` gives `Holds`, `WaitsOnPerson`, `InFlight` and
`NotStarted` of the `/ambitions` row. `ShortName` is the capability's written name, or
the start of its statement where it has none. `EpicKeys` are the keys of the
open epics serving it, each one of the row's own `OpenEpics`, in that order; an
epic the reader's scope hides is not named. `Stage` is the first of these that
is true: `delivered` (its newest verdict holds, whatever its epics say),
`not_started` (no open epic serves it), `in_review` (an open epic serving it
stands in the review column or right of it), `building` (one stands in the
implementation column or right of it) and `planned` (otherwise, which includes a
board with no implementation column). Where two epics serve one capability the
furthest along decides. An open epic is neither terminal nor deferred, an epic
serves only capabilities of its own ambition, and no column is found by its
name. `WaitsOnPerson` is true when the capability does not hold, open epics
serve it, and every one of them waits on a person. These are the rules behind
the four counts on the `/ambitions` row, so on the same data `delivered`
entries number `Holds`, `not_started` entries number `NotStarted`, the other
three stages together number `InFlight` plus `WaitsOnPerson`, and entries with
`WaitsOnPerson` number the row's `WaitsOnPerson`. `from` and `to` move no entry:
the newest verdict and the open epics are read when the read is made.

`ProjectNote` is the [report note](#projects) of the ambition's project: `Note`,
`WrittenBy` and `WrittenAt`. A row carries it only where it was written inside
the row's period, at or after `From` and at or before `To`; otherwise it is
null, as it is where the project has no note. So the rows of one project carry
the same note, and a project with no ambition has no row to carry it. The note
is the one held when the read is made: no earlier one is kept. A project outside
the caller's scope has no row, so its note is on none. The note is plain text,
served as stored, and no reader may render it as markdown or HTML.

`/ambitions/report` answers the whole report in one read: the ambitions that are
running now or finished in the range, each with its progress row, and totals over
them. A key may read it. It takes `projectId` as `/ambitions` does, `from` and
`to` as instants, and `offsetMinutes`. `to` defaults to now and `from` to
fourteen days before `to`. `from` may also be `start`, in any case, which gives
every ambition its own range: it begins at the start of the reader's day the
ambition started on, or was filed on where it has not started, and is held at
`to` where that would be later. A bound that is not an instant, a range that ends
before it begins and an `offsetMinutes` outside -1440 to 1440 are each a 400 in
the same words as `/ambitions/progress`. The answer is `To`, `ReadAt`, `Ambitions`,
`Totals`, `ComingUp` and `Summary`. `ReadAt` is the instant the server read the board, the
same as on every row's `Progress`, and it is there when `Ambitions` is empty. A
card reads `Stage` and `Budget` from the row and `Summary` and `Capabilities`
from `Progress`, so nothing under the chart calls a second route.

An ambition is counted when it stands in the implementation column now, or stands
in a terminal column and closed before `to` and, unless `from` is `start`, at or
after `from`. Under `from=start` every ambition finished before `to` is counted,
however long ago. An ambition in any other column is not. `Ambitions` is in board
order (column sort order, rank, id), and is empty, with zero totals, where none is
counted. The counts, the stage and the columns are read now, not at `to`, as
`/ambitions` reads them; the figures in `Progress` are read at `to`.

`ComingUp` is a list of its own, so the rows, the totals and the summary are
the same with it as without it. It holds each ambition in the reader's projects
whose `Stage` is `ready` or `shaping`, in board order, read now whatever `from`
and `to` are, and it is filled where `Ambitions` is empty. Each entry is `Key`,
`ProjectKey`, `Title`, `Stage`, `Capabilities` (how many it has) and `Summary`
(the first sentence of its description, empty where it has none). Drafts and
ambitions that are running, finished, stopped or shelved are not listed, and no
date is given.

Each row carries `Progress`, `FinishedOn`, `Capabilities`, `Budget`, `Stage` and
`Reason`.
`Progress` is the `/ambitions/progress` row for that ambition, field for field,
read with the row's own `From` and the answer's `To` (but see `from=start`,
below). Its `ProjectNote` follows the same rule against that row's own period,
so under `from=start`, where the periods differ, a project's note may be on one
of its rows and not on another. Its `Period` is therefore
narrowed to that range: an epic that closed at or after `From`, and a story that
closed at or after `From` under an epic that is open or closed at or after it.
Under `from=start` no row has a likely range at its start, even where verdicts
recorded before the start would give one: `Progress.AtStart` is the figures with
nothing recorded, so its `Likely` is null, and `Progress.Moved` is `first`, or
null where there is no range now. The summary then names no move.
`/ambitions/progress` is unchanged.
`FinishedOn` is the reader's day, by `offsetMinutes`, the ambition closed on, and
is null where it does not stand in a terminal column. `Capabilities` is `Total`,
`Holds`, `InFlight`, `WaitsOnPerson` and `NotStarted`, counted as the
`/ambitions` row counts them, each capability once in the first way that is true.
`Budget` is that row's budget: `BudgetUsd` (null where it has none), `SpentUsd`,
`UnpricedSessions` and `Spent`. `Stage` is that row's `Stage`; the report does not
carry the sentence that goes with it. `Reason` is a phrase built from
`Progress.Because`, the changes to the ambition's capabilities inside the
period, and is null where scope did not change: one clause for each day and kind,
oldest first and added before removed within a day, such as "2 capabilities were
added on 8 January" or "1 capability was removed on 3 January", joined by "and"
(three clauses read "A, B and C"). More than three clauses collapse to the
period's totals, "9 capabilities were added and 2 were removed in these two
weeks". A day reads day then month in full, on the reader's own day by
`offsetMinutes`, and carries its year only where that is not the year of `to`.

`Totals` adds the rows up: `Capabilities` (the rows' four counts and total,
summed), `DeliveredInPeriod`, `ShippedEpics` and `ShippedStories` (the sizes of
each `Period.Delivered`, `Period.Epics` and `Period.Stories`, summed),
`OpenEpics` (the rows' `OpenEpics`, summed), `SpentUsd`, `BudgetUsd` (the budgets
there are, 0 where none has one), `WithoutBudget` (how many rows have none) and
`UnpricedSessions`. `Next` is null, or `Key`, `Title` and `At`: the ambition not
yet finished whose likely finish (`Progress.Now.Likely.To`) is earliest, and that
instant, the first in board order where two are the same. A finished ambition is
never next, and one with no likely finish is skipped.

`Summary` is one paragraph on where the ambitions stand, composed on the server
by one function from `Totals` and the rows and from nothing else, so the same
numbers always give the same words and a Slack post can quote it with no browser
open. It is `Client` and `Team`, the same paragraph in both wordings, and is null
where no ambition is counted. `Client` says "delivered" and puts no key after a
title; `Team` says "hold" and puts the key after each title, as in "Stock counts
(AER-12)". It says, in this order, and leaves out any part with nothing to say:

- How many ambitions are running, how many are complete and how many finished
  in the period, as in "3 ambitions are running, 1 is complete and 1 finished in
  these two weeks." An ambition that stands in a terminal column and has a
  `FinishedOn` is finished. Any other whose capabilities all hold, with at least
  one, is complete. Every other is running, so an ambition with no capabilities is
  running. The three add up to the number of rows.
- How many capabilities are delivered of all of them (`Totals.Capabilities`),
  and how many of those in the period (`Totals.DeliveredInPeriod`): "21 of 52
  capabilities are delivered, 11 of them in these two weeks." It is left out
  where there are no capabilities, and "11 of them" is left out at zero.
- Which ambition is likely to finish next, and by when (`Totals.Next`): "Stock
  counts are never a day old is likely to finish next, by 30 January." It is left
  out where no unfinished ambition has a range.
- One sentence for each unfinished ambition whose likely finish moved sooner or
  later by more than three days (`Progress.Moved`, kind `sooner` or `later`),
  in board order, with its `Reason` after a colon where it has one: "Invoices go
  out the day an order ships is now likely to finish 10 days later: 2
  capabilities were added on 8 January." A finished ambition gets none.

The period's words are read from the range, with no parameter of their own:
`from=start` says "since each ambition started". Any other range is named from
its first whole day to the day it ends in, on the reader's days (`offsetMinutes`):
the day `from` falls on where `from` is in the first hour of it, else the next
day, and the day `to` falls on; where no whole day comes before the last, the
last day alone. Seven days says "in this week", fourteen "in these two weeks",
twenty-eight "in these four weeks", one "on 29 January", and any other "from 2 to
15 January" ("from 23 November to 6 December" over a month end, and "from 20
December 2026 to 2 January", with the year, where the first day's is not the
last's). The first hour keeps a clock change from altering them. A date reads day then month in full on the reader's own day,
and carries its year only where that is not the year of `to`.

`/ambitions/report.pdf` is that report printed: a Letter-size PDF of what the
caller's Report mode shows, with each project's note where one was written inside
the period. A key may read it. It takes what `/ambitions/report` takes (`projectId`,
repeatable, `from` an instant or `start`, `to` and `offsetMinutes`), with the same
400s in the same words, and `written`, which is `client` or `team` in any case and
`client` where left out; any other value is a 400, `written is client or team - not
"x"`. With neither `from` nor `to` the period is the page's two weeks: the reader's
today and the 13 days before it, from the start of that day, not the fourteen days
before now that `/ambitions/report` reads. The file is the caller's own read, so a
project the caller cannot see is not in its rows, its projects, its notes or its name.
It carries the pictures a release note in those rows names as `/api/images/<id>`, where
the id is an image attachment the caller's own scope can read; the server reads their
bytes for the render and the printer answers the page's request for each from them, so
a picture the caller cannot read stays missing. A picture at an outside address is not
fetched, and a project note is plain text and has none.
The answer is `application/pdf` with `Content-Disposition: attachment`. The file
name is the masthead's title words, a space, `progress`, a space, the period's last
day as `yyyy-MM-dd` in the caller's offset, and `.pdf`. The title words are the one
project's name where one project is in scope, the names joined as a sentence lists
them (`A and B`, `A, B and C`) where several are chosen, and `Every project` where
none is chosen and more than one is visible. A character a file system refuses
(` / : * ? " < > |` and control characters) becomes a hyphen, the same on every
platform. Where the report cannot be printed - no browser is installed, the web
bundle is not built, or the page does not finish in time - the answer is a `503`
whose body is the sentence saying why, and the server logs it once as a warning.

## Attachments, images and import

| Method | Path | Who | What it does |
|---|---|---|---|
| GET | `/attachments` | key | Describes the files named in `ids`, in the order asked |
| GET | `/attachments/{id}` | key | Downloads one, always as a file under its stored name |
| POST | `/attachments` | key | Uploads one file (multipart `file`, up to 25 MB), linked to a project with `projectId`; a key's upload must name one |
| POST | `/issues/{key}/attachments` | key | Uploads one file (multipart `file`, up to 25 MB) onto the issue: stored under its project, linked at the end of the Specification where the caller is a key and of the description where it is a person |
| DELETE | `/attachments/{id}` | **person** | Removes one |
| GET | `/images/{id}` | key | The inline view of an attachment that is an image |
| POST | `/import/preview` | key | What uploaded `.md` files would become; reads/writes nothing |
| POST | `/import/preview-text` | key | The same, for a pasted title and body |
| POST | `/import` | key | Files the approved tree: epic per doc, story per phase, task per checkbox. Each issue's text, with its `_Imported from_` footer, lands as the Specification when the caller is a key (and the description stays empty), and as the description when the caller is a person; the caller is named as its writer either way |

`AttachmentDto` is `Id`, `FileName`, `ContentType`, `Size` and `CreatedAt`; the
bytes are only ever served by `GET /attachments/{id}`. `GET /images/{id}` is the inline view of an attachment, and answers 404 for a row that is not one of the four image types.
A preview's answer is the parsed tree, one doc per
file - the shape is internal to the importer and not worth repeating here.
`preview-text`'s body is `PastedPlan(Title, Body)`. The import write's body
is `ImportRequest(ProjectId, Docs)`, and its answer is
`ImportResultDto(Epics, IssueCount)`, each epic an
`ImportedEpicDto(Filename, Key, Title, StoryCount, TaskCount)`.

**Refusals.** Attachment delete 403 a program caller outright -
files are removed by a person, not by an agent. Upload takes a key too.
Upload's `projectId` is optional for a person and required of a key: a key's
upload without it is a 400, "a key's upload names a project". It is checked
against the caller's scope, and 404s when it names no project the caller can
see, for a key as for a person, before the file is read. A key's upload
records no uploader, since a key has no person to name. Upload 400s a request with
no file, an empty file, and a file over 25 MB, and stores nothing. Any size over
the limit is answered `That file is larger than 25 MB.`, and a multipart body far
over it gets that answer before the project is looked up. An image is
stored under its detected type whatever its size, a video in MP4, QuickTime or
WebM is stored as `video/mp4`, `video/quicktime` or `video/webm` whatever the
client declared, and anything else under the
type it was sent with, or `application/octet-stream` when that is missing or
not a valid type. The name is the last path segment of the one sent, cut to
255 characters, or `attachment` when nothing is left. `GET /attachments/{id}`
404s an unknown id and answers `Content-Disposition: attachment` with
`nosniff`, so a file labelled `text/html` is saved and never rendered.
`POST /issues/{key}/attachments` looks the issue up first, so an unknown or
out-of-scope key is a 404 with or without a file; no file, an empty file, a file
over 25 MB and a link that would pass the length limit of the text it is written to
are each a 400 with nothing stored. A key's link ends the Specification and is logged
as `respecified`; a person's ends the description and is logged as `redescribed`, each
under the caller's name. Any size over the limit is answered
`That file is larger than 25 MB.`, and a multipart body far over it is refused
before the issue is looked up.
`GET /attachments` takes `ids` as a comma-separated list: it leaves out an id
that is unknown, repeated or not a Guid, and 400s more than 100. `DELETE`
404s an unknown id and writes no issue event. `preview` 400s a non-`.md` filename, a file over 1 MB, or more
than 25 files. `preview-text` 400s an empty title or body, a title over the
issue title cap, or a body over 1 MB. `import` 400s an empty or over-25
`Docs` list, 404s an unknown `ProjectId`, 409s a board with no columns, and -
like create and a project move - retries a numbering race up to five times
before 409ing.

## Dreams

| Method | Path | What it does |
|---|---|---|
| GET | `/dreams` | Dreams matching a search and/or a project, paged |
| POST | `/dreams` | Adds one |
| PATCH | `/dreams/{id}` | Edits one |
| DELETE | `/dreams/{id}` | Removes one |
| PUT | `/issues/{key}/dreams` | Replaces the set of dreams this issue drew on |
| GET | `/issues/{key}/dreams` | The dreams this issue drew on, newest first |
| POST | `/issues/{key}/remand` | Shelves this issue and the open work under it into a deferred column, and posts a dream from it |
| POST | `/dreams/weave` | Files an epic in the breakdown column, briefed to be woven from the dreams (a person's, not a key's) |
| POST | `/dreams/shape` | Files a draft ambition from words, dreams and uploaded files, in the column of the row that shapes one (a person's, not a key's) |

A dream is a line somebody wanted said - leaning toward a project, or loose.
`/dreams` takes `q` (any word, not every word - unlike `/search`), a repeatable
`projectId` (omitted or empty matches every dream, leaning and loose alike), `includeNoProject` (`true` adds every dream with no project to a non-empty `projectId` list, in the same ordered, counted, paged answer; with no `projectId` it changes nothing; default `false`), `issueKey` (only
dreams woven into that issue), `remandedFromKey` (only dreams
remanded from that issue), `loose` (`true` for only dreams woven into no
issue at all), `limit` (1-200, default 50) and `offset`; with `q`, best match
first, else newest first. `issueKey` and `loose` each AND with `q` and
`projectId` as one more filter on the same query - each is a single
`EXISTS`/`NOT EXISTS` against `DreamThreads`, not a lookup per dream;
`remandedFromKey` is the same `EXISTS`, against `DreamRemands`. Its
answer is `DreamsPageDto(Dreams, Total)`, each a
`DreamDto(Id, Body, Author, Source, ProjectId, ProjectKey, CreatedAt, UpdatedAt, WovenInto, RemandedFrom)` -
`WovenInto` the keys of the issues that drew on this dream, ordered by
project key then issue number, empty where nothing has. `RemandedFrom` the
keys of the issues the dream was remanded from, the root first and then by
project key and issue number, empty for a dream no remand made.
POST's body is `DreamCreateRequest(Body, Source?, ProjectId?)`; `Author` is
the caller. PATCH takes a raw JSON object rather than
`DreamCreateRequest` - `{"body"?, "source"?, "projectId"?}` - so that a key
left out leaves that field alone, where a key present with a JSON `null`
clears it (`source` and `projectId` only; `body` takes a string, never
`null`). A PATCH that changes nothing writes nothing and leaves `UpdatedAt`
alone.

`PUT /issues/{key}/dreams` takes `IssueDreamsWriteRequest(DreamIds)` - the
whole set this issue should carry afterwards, duplicates collapsed. A request
naming the set already there writes nothing, logs nothing and leaves
`UpdatedAt` alone; otherwise it writes a `dreams_woven` issue event (see
docs/hatch.md) and answers the resulting `DreamDto[]`, newest first. `GET
/issues/{key}/dreams` is the same read, with no write.

`POST /issues/{key}/remand` takes `DreamRemandRequest(StatusId, Keys?)` and
answers `201` with `DreamRemandResultDto(Dream, Changed, Unchanged)`. `{key}`
is the root, read the way `POST /issues/{key}/move` reads one. `StatusId` is a
deferred column; `Keys` are the root's descendants to shelve with it (none
shelves the root alone, duplicates collapse, at most 500). It writes one dream -
the root's title, a blank line, then its description, cut to a comment's
length, with the root's key as `Source`, the root's project and the caller as
author - and a `DreamRemands` row for the root and for each descendant that
moves. The root and each of those descendants move the way a move moves them
(`status_changed`, `ClosedAt`, no-code declaration, bottom of the column,
and the deferral note on whatever waits on them), and each also gets a
`remanded` issue event (see docs/hatch.md). A descendant already in a terminal
or a deferred column stays where it is and is listed in `Unchanged`, as is a
root already in the column - which is still remanded. `Changed` and
`Unchanged` are display keys.

**Refusals.** `/dreams` 400s a `limit` outside 1-200 or a negative `offset`,
the same as `/search`, and a malformed `issueKey` or `remandedFromKey`. POST 400s a blank or
over-length `Body`, or a `Source` over 500 characters; both POST and PATCH
404 an unknown `ProjectId`. PATCH and DELETE 404 an unknown `{id}`. `PUT
/issues/{key}/dreams` and the `GET` beside it 404 an unparseable or unknown
`{key}`; `PUT` 400s naming the first dream id in `DreamIds` that does not
exist, writing nothing when it does. `POST /issues/{key}/remand` 404s an
unparseable or unknown `{key}` and 400s, writing nothing, a `StatusId` that is
no column, one that is not deferred (naming it), more than 500 `Keys`, and the
first key that is not a descendant of `{key}` (`"{key} is not under {root}"`).

`POST /dreams/weave` is the one route under `/dreams` that files an issue
rather than a dream - a person's, never a key's. Its body is
`DreamWeaveRequest(ProjectId?, Mode?, Seed?, DreamIds?)`. `Mode` is one of
four: `seed` draws the thread out of the dreams that bear on a free-text
`Seed`; `pressing`, `common` and `next` take no seed and draw, respectively,
on the thread the dreams return to with the most urgency, the thread the
most dreams touch, and the nearest step toward the vision the dreams
describe. `DreamIds` are the dreams the person had on screen when they
pressed, if any - distinct, in the order sent, and merely a starting point
handed to the session that weaves, not a binding set. The epic is born in
the leftmost column a playbook row covers `epic` from (ties breaking the
same way `MatchReflection` ranks them - a project-specific row before a
board-wide one, then specificity, then id), titled by `DreamWeave.Title` and briefed by
`DreamWeave.Describe`. The brief is stored as the epic's Specification and names
no writer. Under mode `seed` the trimmed `Seed` is also stored, exactly as
typed, as the epic's description, naming the person who pressed; the other
modes leave the description empty. The route answers `201` with the resulting
`IssueDto`.

**Refusals.** `403`s a key outright. `400`s an unknown
or missing `Mode`; a missing or blank `Seed` under mode `seed`; a `Seed`
given under any other mode; a missing `ProjectId`; and the first id in
`DreamIds` naming no dream, in the wording `PUT /issues/{key}/dreams` uses.
`404`s an unknown `ProjectId`. `400`s with no playbook row covering `epic`
on the project, naming the project's key and the Playbooks page.

`POST /dreams/shape` files a draft ambition - a person's, never a key's. Its
body is `DreamShapeRequest(ProjectId?, Words?, DreamIds?, AttachmentIds?)`;
at least one of `Words`, `DreamIds` and `AttachmentIds` is needed. The draft
is an `ambition` with no parent, at normal priority and with no pre-approval,
born in the from-column of the playbook row flagged as shaping an ambition
(a project's own row ahead of the board's, then specificity, then id). Its
title is the first line of `Words`, on one line and cut to the title's
length, or `Draft ambition` with no words. Its description is the trimmed `Words`
exactly as typed, naming the person who pressed, with each file's link added after
them, one blank line apart, as `![name](/api/images/<id>)` for an image or
`[name](/api/attachments/<id>)` for anything else, in the order sent. It is empty
where there are neither words nor files. The draft has no Specification, so the
shaping session is handed the words as its brief
(`AmbitionShape.Title`/`Describe`). The dreams are not copied in: they are
recorded on the draft as `PUT /issues/{key}/dreams` records them, so each shows
its woven-into chip. It answers `201` with the resulting `IssueDto`.

**Refusals.** `403`s a key outright, and a keyless runner that named itself,
with one sentence: shaping an ambition is a person's to press. `400`s a missing
`ProjectId`; no words, no dream and no file; the first id in `DreamIds` naming
no dream, in the weave's wording; the first id in `AttachmentIds` naming no
file (`there is no file <id>`) or a file linked to another project (`file <id>
belongs to another project`); and a project with no playbook row that shapes
an ambition, naming the project's key and the Playbooks page. `404`s an unknown
`ProjectId`, or one the person cannot see.

## Pitches

| Method | Path | What it does |
|---|---|---|
| GET | `/pitches` | Pitches in the caller's scope, filtered and paged |
| GET | `/pitches/sources` | How many pitches match, per outside source and per other kind |
| GET | `/pitches/{id}` | One pitch, with its verdicts and whether the caller may make the call |
| POST | `/pitches` | Files a pitch, waiting |
| POST | `/pitches/batch` | Sends up to 100 pitches from outside under one source name; an idea sent again raises its count |
| POST | `/pitches/{id}/verdicts` | Gives a verdict; an approver's yes files the pitch, as an epic or an area, and a key's yes may start it on the agent allowance |
| POST | `/pitches/verdicts/batch` | **Person.** Gives up to 100 verdicts at once, all or nothing, each as the single route gives it |

A pitch is an idea put to a project for a yes or a no. `/pitches` takes a
repeatable `projectId`, `state` (`waiting`, `turned_down` or `filed`),
`sourceKind` (`brainstorm`, `person`, `key` or `outside`; repeatable, so
`sourceKind=brainstorm&sourceKind=person&sourceKind=key` lists the project's own
kinds in one list) and `source` (an exact match, such as a brainstorm's key), all ANDed, plus `limit` (1-200, default 50) and
`offset`. An unknown `state` or `sourceKind` is a `400` naming the allowed
ones. With no `order`, waiting pitches come first, oldest first, then the
decided ones, the most recently decided first. Its answer is
`PitchesPageDto(Pitches, Total)`, `Total` counted before paging, each a
`PitchDto(Id, ProjectId, ProjectKey, Title, Body, SourceKind, Source, FiledBy, FiledByKey, State, Asked, IssueKey, CreatedAt, UpdatedAt, Verdicts, CanFile, Agents, DrewOn, DrawnOnBy, Area, HasLadder)`
(`Asked` is how many times the idea has been put, 1 unless a repeat was sent in bulk);
`Verdicts` and `CanFile` are null on the list and on the create's `201`.
`GET /pitches/{id}` fills them: `Verdicts` is a list of
`PitchVerdictDto(Id, Actor, ByKey, Call, Reason, At, SameAsKey, Started)`, newest first, `Started` true on a
key's call that started the pitch on the project's agent allowance, and
`CanFile` is true for a person who may approve in the pitch's project and
false for a key. `HasLadder` is true where that project has a
[ladder](readiness#a-projects-ladder), so a yes makes an area; it is null on the
list and on the create's `201`. `Area` is `PitchAreaDto(Id, Name)`, the area a
yes made from the pitch, on the list and on the pitch, and null on every other. A
pitch filed as an area has a null `IssueKey`.

`Agents` is `PitchAgentsDto(Yes, YesDesign, No)`: how many keys' latest call on
the pitch is each. A key that went from no to yes counts once, as a yes, and a
person's verdict never counts. It is on the list, on the pitch and on the
create's `201` (all zero there).

`DrewOn` and `DrawnOnBy` are lists of `PitchLinkDto(Id, Title, Source, State, IssueKey)`,
in id order and empty where there are none, on the list, on the pitch and on the
create's `201`. `DrewOn` is the seeds the pitch was filed as drawing on;
`DrawnOnBy` is the pitches that were filed as drawing on this one. A page costs
two queries for them however many pitches it holds.

Two more filters shape the list. `order` is one of `oldest`, `agents` or
`asked`; anything else is a `400` naming the three. `agents` puts the highest
lean first, the lean being `Yes` plus `YesDesign` minus `No`; `asked` puts the
most asked first; both break a tie oldest first. `oldest` is plain creation
order, over every state. Each ends on the pitch's id, so a page read twice is
the same page. `unjudged=true` drops every pitch the caller has given a verdict
on, the caller being the same name and the same kind, a person or a key, and
keeps the ones only others judged; `Total` counts what is left.

`GET /pitches/sources` takes the list's repeatable `projectId` and its `state`,
through the same filter, and counts instead of listing. Its answer is
`PitchSourcesDto(Sources)`, each a `PitchSourceCountDto(SourceKind, Source, Count)`:
an `outside` pitch is counted under the `Source` it came from, every other kind
under its kind alone with a null `Source`. A source with no pitches is not
listed. The rows run most first, then by `SourceKind`, then by `Source`. An
unknown `state` is a `400` naming the allowed ones. A project outside the
caller's scope adds nothing.

POST's body is `PitchCreateRequest(ProjectId, Title, Body, BrainstormKey?, SeedIds?)`,
answered `201` with the pitch and a `Location` of `/pitches/{id}`. Title and
body are trimmed and required; the title is at most 300 characters and the
body at most an issue's specification, and one over its cap is a `400` naming
the cap. With a `BrainstormKey` the pitch's source kind is `brainstorm` and its
source is that key; without one it is `key` for an API key and `person`
otherwise, and the source is the caller's name. A `BrainstormKey` that is not
an issue key, names no issue, names an issue in another project or names an
issue that is not a brainstorm is a `400` that says which. A project the caller
cannot see, a list, or one that is not there is a `404`, with nothing written;
the same `404` answers a pitch in a project the caller cannot see.

`SeedIds` names the seeds the pitch drew on: pitches from outside, in the same
project, at most 20 (a repeated id counts once). The pitch reads back with them
in `DrewOn`, and each seed reads it back in `DrawnOnBy`; a seed's own state,
count and issue are left as they were. An id that is not a pitch the caller can
see, one in another project or one that is not from outside is a `400` naming it
(`there is no pitch 7`, `pitch 7 is in another project, not AER`, `pitch 7 is
not from outside`), and so is more than 20 (`a pitch draws on at most 20 seeds -
not 21`). Every id is checked before anything is written, so a refusal writes no
pitch and no link.

`POST /pitches/batch` is how a program outside Hatch, holding a key, sends a
project many ideas at once. Its body is
`PitchBatchRequest(ProjectId, Source, Pitches)`, each of `Pitches` a
`PitchBatchItemRequest(Title, Body, Ref?, Asked?)`. The pitches come in with
source kind `outside`, the `Source` as their source, the key's name as
`filedBy` and state `waiting`. Every field is trimmed and checked against its
cap before anything is written:

| Field | Cap |
|---|---|
| `Source` | 1 to 40 of `a-z`, `0-9` and `-` |
| `Pitches` | at most 100 |
| `Title` | required, at most 300 characters |
| `Body` | required, at most 20,000 characters |
| `Ref` | optional, at most 2,000 characters |
| `Asked` | 1 to 1,000,000, 1 when left out |

A project the caller cannot see, or one that is not there, is a `404`. A cap
broken is a `400` naming it and the pitch's place, such as
`pitch 3: a pitch's body is at most 20000 characters`, and nothing in the batch
is written: it is all or nothing. A batch over 100 is a `400` naming the cap
and the count.

An idea sent again is the same pitch, not a second one. Its match key is its
`Ref` where it has one, else its title, trimmed, with each run of white space
made one space, and lower-cased; a source holds one pitch per match key, in
one project. The same idea under another source is another pitch. A repeat
raises the pitch's `Asked` where its own is higher and changes nothing else, not
its title, its body or its state, so a turned-down or filed pitch keeps its
state. Two ideas in one batch with the same match key make one pitch holding
the larger `Asked`.

The answer is `200` with
`PitchBatchResultDto(Results, Created, Raised, Unchanged)`: `Results` has one
`PitchBatchItemResultDto(Id, Outcome)` for each pitch sent, in the order sent,
where `Outcome` is `created`, `raised` or `unchanged`, and the three counts add
up to the pitches sent. The batch is written in one transaction. If another
batch sent the same idea at the same moment and wins the insert, this one is
tried once more, and finds that pitch.

Where a key files a pitch with no `brainstormKey` while it holds a live claim, the pitch records the
ticket it was working, the newest claim where it holds several.

The body of `/pitches/{id}/verdicts` is `PitchVerdictRequest(Call, Reason?, SameAsKey?)`,
answered `200` with the pitch as it now stands, verdicts and all. `Call` is
`yes`, `yes_design` or `no`, and anything else is a `400` naming the three.
`Reason` is trimmed, blank is none, and one over 500 characters is a `400`.
`SameAsKey` names the issue the pitch repeats, and reads back on the verdict. A
blank one is none. One that is not an issue key, or names no issue the caller
can see, is a `400` naming it, and nothing is written; a hidden issue and a
missing one answer alike. A key's call is a `400` while the key holds the claim on the ticket the
pitch was filed from, the brainstorm or the ticket recorded when it was filed: `you are working
AER-12, which this pitch was filed from, so the call is for another session to give`. A person's call
never is. Every verdict is recorded and sets the pitch's
`UpdatedAt`, with one exception: a key that says again exactly what its latest
verdict on the pitch says, the same call, reason and `SameAsKey`, writes
nothing and changes nothing, and is answered with the pitch as it stands, unless
saying it now starts the pitch. A changed reason or issue writes a new row, and a
person's verdict is always written. What else it does depends on who gave it:

| Who | Call | Pitch was | What happens |
|---|---|---|---|
| A key | `yes` or `yes_design` | `waiting`, the project's own | The area is made and the pitch is `filed` where the agent allowance allows it; else nothing else changes |
| A key | anything else | any | Nothing else changes |
| A person who may pre-approve here | `yes` or `yes_design` | `waiting` or `turned_down` | The epic is filed, or the area made, and the pitch is `filed` |
| A person who may not pre-approve here | `yes` or `yes_design` | any | Nothing else changes, and the pitch waits for somebody who may |
| Any person | `no` | `waiting` | The pitch is `turned_down` |
| Any person | `no` | `turned_down` | Nothing else changes |
| Anyone | any | `filed` | Nothing else changes |

A key's yes starts a pitch only where the pitch's source kind is not `outside`,
it is `waiting`, the project has a ladder with a level for the call, the
project's `agentAllowancePerDay` is above 0, whoever set it is still an owner,
and fewer than that many of its pitches have a `Started` verdict in the last 24
hours. Calls at once are counted one at a time. Where any of those does not hold,
the call is recorded as advice and answered `200`, a ladder with no level
included. A start makes the area a person's yes would, its goal raised on that
owner's authority. The area's `goal_set` event carries `onAllowanceOf`, the
owner's name, with the key as its actor, and each issue the climb files records
`pre_approval_changed` and `design_changed` with `member`, `via: "allowance"`
and `key`.

In a project with no ladder, the epic a yes files has no parent and starts in the from-column of the
leftmost playbook row that covers `epic`. Its title is the pitch's, its
Specification is the pitch's body and its description is the reason, empty
when none was given. It is `preapproved` in the name of the person who said
yes. `yes_design` also puts the design mark on. A pitch from a brainstorm
files an epic whose `filedFromKey` is the brainstorm. The epic's own issue read
carries `pitchId`; a list or a board card does not. Where no playbook row covers an epic, a yes that would file
is a `400` naming the Playbooks page, and nothing is written. A refusal to
create the epic, such as a full column, is answered as it is and nothing is
written either. Two yeses at once file one epic.

In a project with a ladder no epic is filed. The yes adds a top-level area,
last in order, and sets its goal in the name of the person who said it. `yes`
aims at the lowest level whose `files` is `epic` or `ambition`, and
`yes_design` at the lowest of those with `design`. Where the ladder has none,
the yes is a `400` naming the project's ladder and what it lacks, and nothing is
written. The area's name is the pitch's title as one line, cut at a word to 60
characters; where the project has that name already, ignoring case, it ends
with ` #` and the pitch's id, still within 60. Its summary is empty. The pitch
is `filed`, with `area` set and `issueKey` null. No playbook row is needed. The
area, its goal, the pitch and the verdict are written in one transaction, and
two yeses at once make one area. An issue the area's climb files carries the
`pitchId` on its own read, quotes the pitch in its Specification, and has the
brainstorm as its `filedFromKey` where the pitch came from one.

`POST /pitches/verdicts/batch` gives many verdicts in one call, for a person who
has looked a list over and turns down every pitch the agents said no to. The
body is `PitchVerdictBatchRequest(Verdicts)`, a list of up to 100
`PitchVerdictBatchItemRequest(PitchId, Call, Reason?, SameAsKey?)`, the single
route's fields and the pitch they are for. Each verdict does exactly what the
single route does with it: a yes from a person who may pre-approve files the
pitch, a no turns a waiting pitch down, and every other call is recorded. It is
all or nothing: every verdict is checked before one is written, and the batch
is written in one transaction, so a refusal while writing, such as a full
column, writes none. An empty list is a `200` that does nothing. More than 100
is a `400` naming the cap and the count. A verdict that fails a check the
single route makes, a pitch named twice, or a yes that would file with no
playbook row for an epic, or with no ladder level for it, is a `400` whose sentence opens with the verdict's
place in the batch, such as `verdict 3: ...`. A pitch the caller cannot see
answers as a missing one, a `404` naming its place. A key is refused with `403`:
a key's call is advice, given one pitch at a time. The answer is
`PitchVerdictBatchResultDto(Pitches, Filed, TurnedDown, Recorded)`: `Pitches`
holds each pitch as it now stands, in the order sent, and the three counts add
up to the verdicts sent, where `Recorded` is a verdict written with the pitch
neither filed nor turned down. Two batches, or a batch and a single verdict, at
once on one pitch file it once.

## Capabilities

| Method | Path | What it does |
|---|---|---|
| GET | `/issues/{key}/capabilities` | An ambition's capabilities, in position order |
| POST | `/issues/{key}/capabilities` | Adds one, at the end or at a position |
| PATCH | `/issues/{key}/capabilities/{id}` | Edits one's statement, how-to-tell line or short name |
| PUT | `/issues/{key}/capabilities/order` | Puts them in the order the body names |
| DELETE | `/issues/{key}/capabilities/{id}` | Removes one and closes the gap |
| GET | `/issues/{key}/capabilities/{id}/verdicts` | A capability's verdicts, newest first |
| POST | `/issues/{key}/capabilities/{id}/verdicts` | Records a verdict on a capability |
| GET | `/projects/{id}/capabilities` | A project's capabilities, an ambition's first and the rest after; `?loose=true` keeps those no ambition drives |
| POST | `/projects/{id}/capabilities` | Adds a capability to a project with no ambition |
| PATCH | `/capabilities/{id}` | Edits one capability by id, whichever project holds it |
| DELETE | `/capabilities/{id}` | Removes one by id |
| GET | `/capabilities/{id}/verdicts` | A capability's verdicts by id, newest first |
| POST | `/capabilities/{id}/verdicts` | Records a verdict on a capability by id |
| GET | `/capabilities/{id}/events` | What happened to a capability, newest first, also after it was removed |
| GET | `/projects/{id}/areas` | A project's areas in order, each top-level area followed by those under it, each with how many capabilities it holds at each level |
| POST | `/projects/{id}/areas` | **person** - adds an area, under `parentId` where given, last among its siblings or at a position |
| PUT | `/projects/{id}/areas/order` | **person** - puts the areas under one parent (`null` for the top level) in the order the body names |
| POST | `/projects/{id}/areas/shape` | **person** - asks for the next levels of the areas in `{ areaIds }`, and files what the project's daily shaping limit allows. Answers one `{ areaId, outcome, issueKey, sentence }` for each area, in the order sent: `outcome` is `filed` (with `issueKey`), `waiting` (the limit is filed; Hatch files it as room opens), `already` (a shaping is on its way) or `refused` (not in this project, a heading, or at level 9; with a `sentence`). `400` for no area or a project with no `shaping` playbook row; a key is `403` |
| DELETE | `/areas/{id}/shape` | **person** - withdraws an ask whose ticket is not filed yet; `204`, also where none waits; `409` naming the ticket where it is already filed and on its way |
| PATCH | `/areas/{id}` | **person** - renames an area, changes its summary, or moves it under another area or to the top level |
| DELETE | `/areas/{id}` | **person** - removes an area that holds no capability and has no area under it, or answers `409` with the count |
| PUT | `/areas/{id}/goal` | **person** - sets the level an area is aimed at, above the one it stands at, and optionally the day it is for; in a project with a ladder it also opens, keeps or ends the area's climb in the same save |
| PUT | `/areas/goals` | **person** - sets, raises or clears the goals of up to 500 areas in one call; answers the areas it changed, the ones that already had that goal, and each refusal with its sentence |
| DELETE | `/areas/{id}/goal` | **person** - clears an area's goal, and ends its open climb; `204` whether or not it had one |
| POST | `/areas/{id}/goal/slot` | **person** - puts the goal's gap on the board: files one ambition and joins the capabilities in the gap that have nothing behind them; `201` with the ambition, `400` while the area is climbing |
| PUT | `/areas/{id}/note` | **person** - sets the area's note (`{ text }`, 1 to 300 characters once trimmed) and stamps who and when, on every save |
| DELETE | `/areas/{id}/note` | **person** - clears the area's note; `204` too where there is none |
| GET | `/areas/{id}/events` | What happened to an area, newest first, also after it was removed |
| PUT | `/areas/{id}/numbers/{name}/{day}` | Posts [one number](readiness#numbers-on-an-area) on an area, replacing what was there for that name and day. Open to a key |
| POST | `/projects/{id}/numbers` | Posts 1 to 1,000 numbers on a project's areas, all or none. Open to a key |
| DELETE | `/projects/{id}/numbers/{name}` | Removes every value of one name in the project, on every area, and answers `{ removed }`. Open to a key |
| GET | `/areas/{id}/numbers` | One area's [numbers](readiness#numbers-on-an-area), oldest day first and then by name; `?name=` narrows it to one name, `?from=` and `?to=` to days, both inclusive. `400` with a sentence for a day that is not one or a `from` after `to`; `404` for an area the caller cannot see. Open to a key |
| GET | `/readiness` | What level each area of the caller's projects stands at, what stops the next, and each area's latest `numbers`; `?projectId=` narrows it to one project, `404` for one the caller cannot see; `?since=` (an ISO 8601 instant, `400` if it is not one) adds what each area stood at then; each area and each project also carries `cost` (`spentUsd`, `unpricedSessions`): what the area's own work has cost, and the project's in total, with no roll-up into a parent area. An area's `cost`, and not a project's, also carries [`byLevel`](readiness#what-an-area-has-cost): `[{ level, spentUsd, unpricedSessions }]`, levels ascending, then `level: null` for the part with no level. each project also carries [`levelCosts`](readiness#what-a-level-usually-costs), `[{ level, medianUsd, areas }]`, levels ascending: the median of what the areas that rose to that level in the last 90 days spent on work filed at it, left out where an area has no such work; the answer carries `levelCostDays` (`90`), the window; A project with a [ladder](readiness#a-projects-ladder) also carries `proposals`, its waiting [pitches](readiness#proposals), each `{ id, title, sourceKind, source, asked, createdAt, agents, level, levelName }` and never the body, its own first, then by the agents' pick and age, at most 200, with `proposalsMore` counting the rest. It also carries `allowance`, `{ perDay, startedInDay, setBy, holdsNothing }`: how many pitches a day [agents may start](pitches#what-an-agent-may-start), how many they started in the last 24 hours, the owner who set the number (`a person` where that is an email, left out where nobody who is still an owner did) and whether the setter is no longer an owner; and `startedByAgents`, the pitches a key's yes started in the last seven days, newest first, each `{ pitchId, title, key, call, reason, at, areaId, areaName }`, the last two left out once the area is removed. A project with no ladder has none of the four |
| GET | `/readiness/areas` | One page of area rows for every area of the caller's projects, or of the one `?projectId=` names (`404` for one the caller cannot see), and every waiting pitch of those projects beside it: `{ readAt, total, rows, proposals, projects }`. A row carries only what the list draws: `kind` (`area` or `proposal`), `id`, `projectKey`, `parentId`, `path` (the names above it, top first), `name`, `heading`, `level`, `levelName`, `stageName`, `goal` (`level`, `levelName`, `by`, `met`, `pastDate`), `climb`, `shaping`, `waitsOn` (`who` is `person`, and `why`), `startedByAgent` (`pitchId`, `title`, `key`, `call`, `at`, and the key's `reason` where it gave one), `numbers` (each with its values 7 and 28 days before), `cost` (`spentUsd`, `unpricedSessions`), `movedAt`, the newest level change, and `drafts`, the area's drafted capabilities counted at each level, lowest first, `[{ level, count }]`, left out where it holds none; a null field is left out. `filter`, repeated and all of them holding, takes `waiting-on-person`, `climbing`, `waiting-to-climb`, `at-rest`, `started-by-agent`, `much-used-at-rest` (needs `used`, the name of the number that counts as use: an area at rest whose latest value is in the top quarter of its project's areas holding it, ties in) and `has-proposal` (the proposals alone: no area rows, `total` 0); `search` keeps the areas whose name, or the name of one above them, holds the text in any case. `order` is `name` (the chart's order, the default), `level`, `goal`, `cost` or `moved`, a row with nothing to compare last, and `desc=true` reverses it; `offset` and `limit` (1 to 200, 50 where left out) page it, and `total` counts every match. `proposals` is every waiting pitch of those projects, with a ladder or without, by project key and then in the page's order, as a row of the same shape with `kind` `proposal`, its title as `name`, its `level` and `levelName` (left out where the project has no ladder), and `proposal` (`sourceKind`, `source`, `asked`, `createdAt`, `agents`); no narrowing of the areas and no page touches it. `projects` is one `{ id, key, areasClimbingAtOnce, areasClimbing, levelCosts, levelCostDays }` for each project with an area row on this page or a row in `proposals`, by key: `areasClimbingAtOnce` is the project's setting; `areasClimbing` is how many of its areas are `climbing`, whatever the filter, search or page, and may exceed the setting; `levelCosts` is as `GET /readiness` gives it, `[]` where no level has a figure; `levelCostDays` is that read's `levelCostDays` (90). A project with no ladder has only `id` and `key`. A bad value is `400` with a sentence. The same statements as `GET /readiness`, whatever the page. A key may read it |
| GET | `/readiness/areas/{id}` | Everything one product area's page draws: `{ readAt, levels, stages, area, project, path, pitch }`. `area` is the area as `GET /readiness` reads it, and `project` is its project as that read answers it, with its ladder and every one of its areas, not only this one; it carries no proposals, allowance or agent starts. `levels` and `stages` are the nine levels and four stages, `path` the names of the areas above it, top first, and `pitch` the pitch it was made from, as `GET /pitches/{id}` reads it, left out where there is none. An area that is not there, one the caller cannot see and one whose project is not a board all answer the same `404`. A key may read it |
| GET | `/readiness.pdf` | One project's readiness as a Letter-size PDF, as an attachment named for its project and the read's day; takes `projectId` (required), `since`, `offsetMinutes`, `written` (`client` or `team`) and a repeatable `leaveOut` (an area's id, with every area under it); a `400` with a sentence for an argument it refuses, including an area left out that leaves none to print, and a `503` with a sentence where it cannot print; both bodies are plain text |
| GET | `/issues/{key}/passes` | An ambition's passes, with the verdicts and comments each gave |
| GET | `/issues/{key}/changes` | An ambition's changes, newest first, with their outcomes |
| POST | `/issues/{key}/changes/{eventId}/outcomes` | Records one epic's outcome on one change |
| POST | `/issues/{key}/changes/outcomes/{id}/decision` | **person** - decides a serves-nothing outcome: shelve the epic and its open work, or keep it running |
| GET | `/issues/{key}/budget` | An ambition's dollar budget, what it has spent, and whether that is spent |
| PATCH | `/issues/{key}/budget` | **person** - sets, changes or clears the budget; answers the same body |

A capability is one thing that has to be true of a project, and a line saying
how anyone would tell. It belongs to a project, and an ambition may drive it.
The routes under `/issues/{key}` answer `400` on an issue that is not an
ambition, with a sentence naming its type: `only an ambition takes
capabilities - AER-12 is a story`. A key is open on every route, but may write
a capability an ambition drives (POST, PATCH, PUT or DELETE, by either route)
only while the ambition stands left of the implementation column: in that
column, past it, in a terminal column or in a deferred one it gets `403`, and a
person is never refused. A capability no ambition drives is never gated, and a
verdict never is. Reading is open to a key anywhere.

The routes under `/projects/{id}/capabilities` and `/capabilities/{id}` reach a
capability without naming an ambition. `GET /projects/{id}/capabilities` lists
every capability of the project: those an ambition drives first, by ambition
key and then position, then the rest by id; `?loose=true` keeps only the rest.
`POST /projects/{id}/capabilities` takes the same `CapabilityCreateRequest` and
adds one with no ambition, so a `Position` is a `400`. A project that is not a
board the caller can see answers `404`, and so does a capability id the caller's
scope does not hold. `PATCH` and `DELETE` on `/capabilities/{id}` are the writes
of the same name under an ambition, with the same rules and answers, and a driven
capability's change is opened exactly as it would be by the ambition's own
route. `GET` and `POST` on `/capabilities/{id}/verdicts` are the verdict routes.
`GET /capabilities/{id}/events` answers `ProjectEventDto[]`, newest first -
`Id`, `ProjectId`, `AreaId`, `CapabilityId`, `Actor`, `Kind`, `Payload`, `At` -
also for a capability that has since been removed; it is a `404` only where
there is neither a capability nor an event.

Each is a `CapabilityDto(Id, Position, Statement, HowToTell, Name, ShortName,
CreatedBy, CreatedAt, UpdatedAt, State, NewestVerdict, ServedBy, ProjectId,
AmbitionKey, AreaId, AreaName, Level)`. `Position` runs 1 to n within an ambition with no gaps, so a read
is already in order and a write leaves it so; it is null, as is `AmbitionKey`,
on a capability no ambition drives. `ProjectId` is the project that holds it. GET answers
`CapabilityDto[]`, empty for a fresh ambition. `State` and `NewestVerdict` are
derived on read, in one query for the whole list, and never stored - see
"A capability's verdicts" below. `ServedBy` is the keys of every epic that
serves the capability, in key order, empty when none does - see "Serves".

### Areas and placement

An area is a named group of capabilities in one project, one level deep: an area
can sit under another, and an area under another takes none under it. A capability
sits in at most one area, at a level from 1 to 9 of the readiness scale -
[Portfolio](readiness) says what each level means. `AreaId` and `Level` on a
capability are both set or both `null`; `AreaName` names an area under another with
the one above it first, `Alerts › Email alerts`.

`GET /projects/{id}/areas` answers `AreaDto[]`: each top-level area, then the areas
under it, each in `Position` order. An `AreaDto` is `(Id, ProjectId, ParentId,
Position, Name, FullName, Summary, GoalLevel, GoalBy, CapabilitiesByLevel, CreatedBy,
CreatedAt, UpdatedAt, Note, NoteBy, NoteAt, PitchId)`. `PitchId` is the
[pitch](#pitches) a yes made the area from, and `null` on every other area.
`CapabilitiesByLevel` is nine counts, index 0 being level 1,
and counts only the area's own capabilities - nothing rolls up. `GoalLevel` and
`GoalBy` are the area's goal and its day, `null` where none is set. A project that is not a board the caller
can see answers `404`, and so does an area id its scope does not hold.

`POST /projects/{id}/areas` takes `AreaCreateRequest(Name, Summary, ParentId,
Position)` and answers `201` with the area. A name is one line of 1 to 60 characters
once trimmed and a summary at most 300; both refusals are `400` with a sentence. A
name is unique in its project however it is cased and wherever the area sits.
`PATCH /areas/{id}` takes `Name`, `Summary` and `ParentId`, each left out to be left
alone: `ParentId` set moves the area under that one, last among its new siblings,
and `null` moves it to the top level. `PUT /projects/{id}/areas/order` takes
`AreaOrderRequest(ParentId, Ids)` and must name every area under that parent once.
A `400` says why: a parent in another project, a parent that is itself under another
area, an area under itself, and moving an area that has areas under it under another.
A write that changes nothing writes no event.

A key may add an area and rename one, and nothing else here. `POST /projects/{id}/areas`
from a key is `403` with one sentence where the body carries a `Position` (a key adds
last among the siblings, and a person puts areas in order) and where `ParentId` is an
area that has a goal; a key adds at the top level or under a top-level area with no goal,
and the new area has no goal. `PATCH /areas/{id}` from a key may carry `Name` and
`Summary` for an area with no goal, and is `403` where the area has a goal, and where the
body carries `ParentId` at all, `null` included. A `PATCH` that asks for one allowed thing
and one refused thing is refused whole, and nothing is written. The 403s come before every
`400` rule, which a key meets as a person does. A person is never refused any of these.

`PUT /areas/{id}/note` takes `AreaNoteRequest(Text)` and answers the `AreaDto`. The text is
trimmed; empty or over 300 characters is `400` with a sentence (`a note is 1 to 300
characters`), and the old note stays. Every save restamps `NoteBy` (the caller's name) and
`NoteAt`, even with the text unchanged: that is how a person confirms an old note.
`DELETE /areas/{id}/note` answers `204`, and writes no event where the area had no note. An
unknown area is `404`; a key is `403` with a sentence on both.

`DELETE /areas/{id}` answers `204`, or `409` with a count where the area still holds
something: `Alerts still has 2 capabilities in it`, `Alerts still has 2 areas under it`.

`PUT /areas/{id}/goal` takes `AreaGoalRequest(Level, By)` and answers the `AreaDto`.
`Level` is the level aimed at and `By` the day it is for, left out for none; the body is
the whole goal, so a `By` left out clears the date. A day already past is accepted. The
level is a `400` with a sentence, checked in this order, when it is outside 1 to 9 (`a goal
is a level from 1 to 9`), when the area is a heading (`Platform is a heading - it has no
level, so it takes no goal`), when it stands at 9 (`Live stands at TRL 9, so there is
nothing left to aim at`), and when it is at or below the level the area stands at now
(`Alerts stands at TRL 4, so a goal is a level above 4`). Every `PUT` is checked, so a goal
the area has since met can be neither sent again nor given a new date alone. The same level
and day as the area already has answers `200` and writes no `goal_set`; what it may do to a
climb is below. `DELETE /areas/{id}/goal`
answers `204`, and writes nothing where the area had no goal; it works on a heading that was
given a goal before it became one. An area id the scope does not hold is `404`, and a key
is `403` on both.

Both routes keep the area's climb with the goal, in the same save, and write its events. In a
project whose ladder is not empty, a goal set or raised on an area with no open climb opens
one and writes `climb_started`; a goal raised, or given a new day, on an area that is
climbing keeps the same climb and writes nothing on it, and a raise makes the caller the
climb's raiser. The same level and day sent again opens a climb where none is open; where
the open climb waits because its level's issue is closed or deferred, it ends that one
`restarted` and opens another, so the level is filed again. A goal lowered ends the open climb
`lowered`, and `DELETE` ends it `cleared`, each with `climb_ended`; neither opens a new climb
nor touches an issue already filed. A project with no ladder, or an empty one, has no climb:
no row and no event. The database holds one open climb for each area. The board also moves
open climbs on each minute: see [Climbs](readiness.md#climbs) for when it files, waits and ends one.

`PUT /areas/goals` takes `AreaGoalsRequest(AreaIds, Level, By)`: the ids of up to 500 areas, a
level and an optional day. It sets that goal on each area, or clears the goal of each where
`Level` is null or left out; a `By` with no level is a `400`. Each area follows the rules of
`PUT /areas/{id}/goal`, climbs included. It answers `AreaGoalsResultDto(Changed, Unchanged,
Failures)`, shaped like the bulk issue edit: `Changed` holds the ids whose goal moved,
`Unchanged` those that already had that level and day (or had no goal to clear), and `Failures`
each refused id as `AreaGoalFailureDto(AreaId, Reason)`, with the sentence the single call
would answer. A refused area is left as it was and the others are written in one save, so a
fault writes none. A repeated id counts once. An id the scope does not hold is a failure,
`there is no area 7`, as one that does not exist; where none is held the call is `404`.
The whole call is a `400` for no area (`name at least one area`), more than 500 (`a bulk goal
covers at most 500 areas at once - this one named 501`), or a level outside 1 to 9. A key is
`403`. The levels of every area are read together, so the statements sent do not grow with the
areas named.

`POST /areas/{id}/goal/slot` takes no body and puts the area's goal on the board. It files one
ambition, in the leftmost column, titled `Alerts to TRL 6` and due on the goal's day (none
where the goal has none), whose Specification names the area, the goal and its day, lists the gap
one line to a capability by level, and says which capabilities the ambition takes on and which
stay, with the ambition or epics behind each. It then joins to the ambition, in gap order and
from position 1, each capability in the gap with nothing behind it: no ambition drives it and no
open epic serves it, the same rule that makes a gap row `Covered` in `GET /readiness`. A
capability keeps its area and level, so the chart does not change. It answers `201` with
`AreaSlotDto(Key, Title, CarriedIds)` and writes one `goal_slotted` project event. The refusals
are a `400` with a sentence, checked in this order: the area has no goal (a heading has none), the
goal is already met, the area has an open climb in a project with a ladder (`Alerts is climbing to
Level 6, so the climb files its work`), and no capability in the gap is without work behind it, which is also what a
second press answers. An unknown area is `404` and a key is `403`, and in each case nothing is
filed. On `GET /readiness`, each `ReadinessGapDto` carries `Covered`, and the `ReadinessGoalDto`
carries `Board`, `ReadinessGoalBoardDto(Key, Title, Stage)`: the ambition the goal is on the board
as, being the one driving most of the gap and the lowest number on a tie, or `null` where none
drives any. It is worked out on each read and stored nowhere.

`PATCH /capabilities/{id}` and `POST` on either capabilities route take `AreaId` and
`Level` together to place a capability, or both `null` on a `PATCH` to take it out. Left
out of a `PATCH`, the placement is left alone. Only one of the two, a level outside 1
to 9 or an area of another project is `400`. A capability an ambition drives can be
placed and keeps its ambition; a placement writes `capability_placed` on the project
and no event on the ambition.

A key may place, move, take out, edit and remove a capability in an area wherever every level the write
touches is above the area's goal; where the area has no goal, any level. A level at or below the goal is
`403` with one sentence, `TRL 4 is within Billing's goal of TRL 6, so writing there is a person's call, not an
agent's` (`Level` for `TRL` on a project with a ladder), and nothing is written. A move is checked at both
ends, and a words-only edit at the row's own level. It is the same by `/issues/{key}/capabilities`,
`/projects/{id}/capabilities` and `/capabilities/{id}`, a bad area being `400` first, and a capability an
ambition drives meets the ambition's gate as well. A person is never refused, a key's verdict is never gated,
and a reorder is as it was. A capability remembers whether a key placed it last (`PlacedByKey`, not on the
DTO): a person's placement, even to where it already is, clears it, and editing the words leaves it. Such a
draft cannot raise its area's level while its newest verdict is not `holds`.

`GET /readiness` answers `ReadinessDto(ReadAt, Since, Basis, Levels, Stages, Projects)`: the scale, then
each project in the caller's scope by key, with its areas in order, each top-level area
followed by those under it. A key may read it. Each `ReadinessAreaDto` carries its
`Level` with `LevelName`, `LevelStage` and `StageName`, `Stops`, and its `Capabilities` by level and
then id. The level is read from the capabilities' newest verdicts and stored nowhere:
the lowest level a capability does not hold at, less one, or the highest level written
where all hold, or `0` with none written. An area is read on its own, and one with areas
under it and no capability of its own is a heading, whose level fields, `Stops` and
`Goal` are `null`. `Stops` is `ReadinessStopDto(Level, LevelName, Blockers)` for the level above
the area's own, each blocker a capability at that level that does not hold with its
`State`, and is `null` where nothing is written above the area's level, at 9, or for a
heading. Each `ReadinessCapabilityDto` has its `ShortName`, its `Name` (the short name as
written, `null` where none was), its `State` (`holds`, `does_not_hold`,
`cannot_tell` or `not_checked`), its `Stage`, `WaitsOnPerson` (true where the capability
does not hold, an open epic serves it, and every open epic serving it waits on a person: a
hold-level question, a dangerous flag with an open question, or a hold; an epic in a
terminal or deferred column is not open), its `NewestVerdict`, its ambition's key and
title, the epics serving it, and `StoppedHoldingAt`: the instant of the first verdict
after its newest holding one, `null` where it holds or never held.

Each capability also carries `Draft`, true or false, and so does each `ReadinessBlockerDto` in `Stops`. A
[draft](readiness#writing-capabilities-into-an-area) is a capability a key was the last to place, that sits
above its area's goal or in an area with no goal, and whose newest verdict is not `holds`. It is worked out on
each read and stored nowhere, so raising the goal to its level turns it off with no other write. A draft does
not count as written at or above a goal, so `NothingWritten` stays true where only drafts sit there.

Where a project has a [ladder](readiness#a-projects-ladder), the `LevelName` of an area, of its
`Stops` and of its `Goal` is the ladder's name for that level, and the house name where the ladder
gives none. `StageName` is the ladder's name for the area's stage, else the house word, and
`LevelStage` is always the house word. Each `ReadinessProjectDto` carries `Ladder`: `null` where
the project has no ladder or a cleared one, else `ReadinessLadderDto(Version, Stages, Levels)`.
`Stages` holds all four as `ReadinessLadderStageDto(Stage, Name)`, `Stage` being the house word.
`Levels` holds 1 to 9 as `ReadinessLadderLevelDto(Level, Name, Meaning, NameFromLadder,
MeaningFromLadder, Files, Design, PreApproved)`, the house name and meaning standing where the
ladder is blank and `Files` being `none` where it says nothing. It carries no brief and no
standard capability. The top-level `Levels` and `Stages` are the house scale whatever any ladder
says. The ladders add one statement to the read, however many projects it covers.

Each area carries `Shaping`, where its [next levels](readiness#shaping-the-next-levels) have been
asked for: `ReadinessShapingDto(State, Place, IssueKey, AskedBy, AskedAt)`, and `null` otherwise, a
heading included. `State` is `waiting` for an ask with no ticket, with `Place` its place in the
project's filing order, 1 first, or `under_way` for one whose ticket has not reached the review column,
with `IssueKey` the ticket. Where an area has both, the waiting one is given. `AskedBy` is the name of
who asked, or `a person` where the name is an email. Each project carries
`Shaping`, a `ReadinessProjectShapingDto(DailyLimit, Waiting, NextMayFileAt, FiledInDay)`: the daily
limit, how many asks wait, where asks wait and the day's limit is filed the earliest instant another may
be filed (else `null`), and how many shaping tickets the board filed in the last 24 hours. Shaping adds one statement to the read, however many areas there are.

In a project with a ladder, each area but a heading carries `Climb`, where its
[climb](readiness#climbs) stands: `ReadinessClimbDto(State, Open, Level, IssueKey, WorkKeys, Place,
Reason, LeftOpen)`. The field is left out for a heading and in a project with no ladder. `State` is
`climbing`, `waiting` or `at_rest`, and `Open` is true where the area has a climb that has not
ended: one that is about to end reads `at_rest` and `Open`. A climbing area carries the `Level`
being worked, with `IssueKey` the open issue filed for it. Where none is, and the level files an
ambition that has nothing left to take on, `WorkKeys` names the ambitions, else the epics, already
behind its capabilities. A waiting area carries `Place`, its place in the project's line for one, 1
first, or `Reason`, the sentence saying why it waits. An area at rest whose last climb ended because
the goal was lowered or cleared carries `LeftOpen`, that climb's issues in a column that is neither
terminal nor deferred, by level then number. Each of the others is `null`.

An area with a goal carries `Goal`, a `ReadinessGoalDto(Level, LevelName, By, Met, PastDate,
NothingWritten, Gap)`, and `null` otherwise. `Met` is true where the area's level is at or
above the goal. `PastDate` is true where it is not met and `By` is before the read's UTC day:
the day itself is not past. `NothingWritten` is true where the area has no capability at the
goal's level or above, so the goal cannot be met as things are written. `Gap` is the area's
own capabilities above its level and up to the goal that do not hold, by level then id, each a
`ReadinessGapDto(CapabilityId, ShortName, Level, State, Stage)`. It adds no statement to the
read.

`since` is an ISO 8601 instant, read as UTC where it names no offset, and an unreadable one
is `400`. Left out, a person's read takes the instant `PUT /me/visits/readiness` stored, and a
key's, or a first visit's, takes the seven days before `ReadAt`. `Since` echoes the instant
used and `Basis` says which it was: `given`, `visit` or `week`. Each non-heading
`ReadinessAreaDto` then carries `LevelThen`, the level it stood at on `Since`, read from its
level history (the last change at or before `Since`, else its first), and `MovedAt`, the
instant of its newest change where that is after `Since` and `LevelThen` differs from the
level now; an area that rose and came back, or did not move, has `MovedAt` `null`. Both are
`null` for a heading, and `LevelThen` is `null` for an area with no history yet. The read
sends the same statements for one area as for twenty, with `since` or without.

Each `ReadinessAreaDto` also carries `Note`, `NoteBy` and `NoteAt` (all `null` where it has no
note) and `NoteStale`: true where the note was saved before the area's newest level change.
A heading may carry a note, since a note outlives the area becoming one, but nothing draws it.

Each `ReadinessAreaDto` carries `Numbers`, one `ReadinessNumberDto(Name, Day, Value,
SevenDaysBefore, TwentyEightDaysBefore)` for each name the area has a value for, ordered by name,
and `[]` where it has none. A heading may carry some. `Day` is the latest day the area has a value
for that name and `Value` is that day's. `SevenDaysBefore` and `TwentyEightDaysBefore` are the
values on exactly the days 7 and 28 before `Day`, and `null` where there is none on that day. The
numbers add one statement to the read, which takes at most three rows for each area and name however
many days are kept.

`PUT /areas/{id}/numbers/{name}/{day}` takes `AreaNumberRequest(Value)`, `{ "value": 412 }`, and
answers the number as stored, `AreaNumberDto(AreaId, Name, Day, Value, PostedBy, PostedAt)`. There
is one number for each area, name and day, so posting it again replaces the value, who posted it and
when. `POST /projects/{id}/numbers` takes `AreaNumberBatchRequest(Numbers)`, `{ "numbers": [{ "area":
"pricing", "name": "visits", "day": "2026-12-22", "value": 412 }] }`, and answers
`AreaNumberBatchDto(Added, Replaced)`. Each entry names its area by `areaId` or by `area`, its name
whatever its case, one of the two. Both routes are open to a key and to a person who can see the
project, and answer `404` for an area or project the caller cannot see. Neither post writes an event.

`GET /areas/{id}/numbers` answers an area's history as a list of the same `AreaNumberDto`, oldest day
first and then by name. `?name=` narrows it to one name, and `?from=` and `?to=` to days, both
inclusive. A day that is not written `YYYY-MM-DD` is `400`, `a day is written YYYY-MM-DD`, and a
`from` after `to` is `400`, `from is after to`. It is open to a key and to a person who can see
the area, and answers `404` for one the caller cannot see.

A rule broken is a `400` with one sentence. The name is checked first, then the day, then the value:
`a name is 1 to 40 lower-case letters, digits and hyphens, and starts with a letter`; `a day is
written YYYY-MM-DD`; `a day is no later than tomorrow in UTC, {day}`; `a day is no earlier than
{day}, the first day Hatch keeps`, 400 days before today in UTC; `a value is a number`; `a value has
at most 15 digits before the point`; `a value has at most 4 digits after the point`. A project holds
at most ten different names, so a write that would add an eleventh is refused: `a project holds at
most 10 names: this one holds {names, or none}, and this would add {names}; remove one with DELETE
/api/projects/{id}/numbers/{name}`.

`DELETE /projects/{id}/numbers/{name}` removes every value of that name in the project, on every
area, and answers `AreaNumbersRemovedDto(Removed)`, `{ "removed": 3 }`, the number of values that
went. A name the project does not hold answers `{ "removed": 0 }`, as does a name that could not
exist, and writes nothing. It is open to a key and to a person who can see the project, and answers
`404` for a project the caller cannot see. Where at least one value went it writes one project event,
`numbers_removed`, with `{ name, removed }`, naming no area: removing cannot be undone, so the trail
says who did it. Removing a project's last value of a name frees its slot among the ten. Hatch also
drops each value once its day is more than 400 days before today in UTC, once a day, and a name
whose last value goes frees its slot the same way.

A batch writes everything or nothing. A batch of no numbers, or more than 1,000, is `a batch holds 1
to 1000 numbers`. A batch with a bad entry answers `AreaNumbersRefusedDto(Refused)`, one
`{ position, sentence }` for each bad entry in order, `position` counting from 1. Each entry reports
its first failure: its area (`an entry names its area by areaId or by area, one of the two`, `area
{id} is not an area of this project` or `this project has no area named "{name}"`), then its name,
day and value. Two entries that pass and name the same area, name and day are refused, both of them,
with `positions {i} and {j} name the same area, name and day`. The ten names are checked once every
entry passes, and that refusal is one sentence for the whole batch.

A key reads every area, posts numbers on them, adds an area and renames one that has no goal.
It is refused each other area write (removing, moving, ordering, a note and a goal) with `403` and a
sentence, and each placement, patch or delete of a capability at or below its area's goal (above that
goal, and in an area with none, it may write). Its verdict on a capability in an area is accepted. Every other area write leaves a project
event naming it: `area_added` (which carries `pitchId` where a yes on a pitch added the area), `area_renamed`, `area_moved`, `area_removed`,
`goal_set` and `goal_cleared`, `goal_slotted`, `note_set` and `note_cleared`, and
`capability_placed` for a placement. `goal_slotted` carries
`{ id, ambition, carried, staying }`: the area, the ambition's key, and the capability ids joined
and left. The goal events carry
`{ id, from, to }`, `from` and `to` being `{ level, by }` or `null`; the note events carry
`{ id, from, to }`, the old and new text, either `null`.

`GET /areas/{id}/events` also carries each change of the area's level as a `level_changed`
event: actor `board`, payload `{ from, to, cause }` (`from` is `null` on the first), and an
`id` that is the history row's id made negative, so it cannot clash with a project event's. The
`cause` is `added`, `verdict`, `placed`, `removed`, `regrouped` or, for the first row an
existing area was given at upgrade, `recorded`.

`Name` is the capability's short name as written, or null where none was
written. `ShortName` is never blank: the written name, or, where there is
none, the start of the statement. A statement of 60 characters or fewer stands
whole; a longer one is cut at the last word that fits and ends in an ellipsis
(`…`), 60 characters at most in all, and a first word too long to fit is cut
hard. A capability written before names existed has none and reads with that
stand-in. One function on the server makes it, so every route that answers with
a capability answers with the same text.

POST takes `CapabilityCreateRequest(Statement, HowToTell, Position?, Name?)` and
answers `201` with the row. `Position` left out appends; given, it must be
within `1` to one past the last, and the rows from there on shift down by one.
A blank `Statement` or `HowToTell`, or one over 300 characters, is a `400`.
`Name` is optional and is trimmed: it is one line of at most 60 characters, and
one with a line break or over the bound is a `400` with the sentence `a name is
one line of at most 60 characters`. Left out or blank, the capability has none.

PATCH takes `CapabilityPatchRequest(Statement?, HowToTell?, Name?)`. A field left
out keeps its value; `Statement` or `HowToTell` sent as an empty string is a
`400`, and `Name` sent as `""` clears the name. A key is refused a name on the
same terms as the rest of the row, and a person never is. An unknown `id`, or
one that is another ambition's, is a `404`. A PATCH that changes nothing writes
nothing and leaves `UpdatedAt` alone. It answers the row.

PUT `/order` takes `CapabilityOrderRequest(Ids)` - every capability's id once,
in the wanted order - and answers the reordered `CapabilityDto[]`. A list that
misses an id, repeats one, or names an id that is not this ambition's is a
`400` and changes nothing; a list naming the order already there writes
nothing.

DELETE answers `204`, and shifts every row above it down by one. An unknown
`id` is a `404`.

Each write that changes something writes one event on the project - the
capability's history, which `GET /capabilities/{id}/events` reads - and, where
an ambition drives the capability, one issue event on the ambition:
`capability_added`, `capability_edited`, `capability_named` (a change to the name
alone) or `capability_removed`; a verdict is `capability_judged`. A reorder
writes the ambition's `capability_moved` alone (one per reorder, however many
rows moved) and nothing on the project, since it changes no capability - see
docs/hatch.md. An add and a removal carry the name; an
edit that changes the statement or the how-to-tell line is still
`capability_edited`, with the name on both sides; `capability_named` carries the
name before and after, null for none. Retyping
an ambition away from `ambition` is refused while it holds any capabilities.
Deleting the ambition keeps them: they stay on the project with no ambition,
no position, and their verdicts and history. Moving the ambition to another
project takes them with it, and a project that still holds any cannot be
deleted (`409`).

### A capability's verdicts

A verdict records whether one capability holds, as of a sha. This is not the
check session's verdict against a live claim - see `EfHatchVerdict` and `POST
/work/{key}/verdict` above - the entity, the route and the event are all named
differently so the two are never confused.

POST `/issues/{key}/capabilities/{id}/verdicts` takes
`CapabilityVerdictRequest(Verdict, LookedAt, Sha)` and answers `201` with the
row. `Verdict` is one of `holds`, `does_not_hold` and `cannot_tell`; any other
word is `400`, naming the three. A blank `LookedAt` or `Sha` is `400`.
`LookedAt` is at most 500 characters and `Sha` at most 64; over either is
`400`, naming the bound. An unknown `key` is `404`; an issue that is not an
ambition is `400`; an unknown capability id, or one that is another
ambition's, is `404`. Unlike the other capability routes, this one is never
gated on the column - a key may write a verdict while the ambition sits in
any column, including past implementation, in a terminal column, or deferred.

GET answers the capability's `CapabilityVerdictDto[]` newest first. Each is a
`CapabilityVerdictDto(Id, CapabilityId, Verdict, LookedAt, Sha, Author, At)`.

A capability's `State` is its newest verdict's word, or `not_checked` with
none - the four states a capability can read as. `NewestVerdict` is the row
`State` was read from, or null. Both are derived on read and never stored.

A verdict writes one `capability_judged` event on the ambition, with payload
`{ id, position, verdict, sha, author }` - see docs/hatch.md. Removing a
capability removes its verdicts; the events on the ambition remain.

### An ambition's passes

GET `/issues/{key}/passes` answers every pass an ambition has had, newest
first, as `AmbitionPassDto[]`. `400` on an issue that is not an ambition,
naming its type; `404` on an unknown key. Open to a key and a person, like
the routes above.

A pass is one work log row on the ambition that ran from the implementation
column and was released `worked` or carried no outcome; a row released
`dropped`, `preempted`, `recused`, `unservable`, `abandoned`, `unstarted` or `usage-limited`,
or one from any other column, is left out. Each is an
`AmbitionPassDto(RowId, SessionId, StartedAt, EndedAt, Title, Summary,
CanRecordVerdicts, Sha, Verdicts, Comments)`. `CanRecordVerdicts` is true
where the row is typed `ambition` and ended in the column it started in,
false for an `epic` row. `Sha` is the sha its `Verdicts` share, or null where
they differ or there are none.

`Verdicts` is every verdict on the ambition's capabilities timed between the
row's start and end, one per capability, as
`AmbitionPassVerdictDto(Id, CapabilityId, Position, Statement, Verdict,
LookedAt, Sha, Author, At, Changed)`. `Changed` is true where the verdict's
word differs from the one the next older pass gave the same capability; a
capability the older pass did not judge is not changed. `Comments` is the
`CommentDto[]` posted on the ambition between the row's start and end,
oldest first.

A verdict timed inside no row's window answers as a pass of its own, with no
`RowId` or `SessionId`, dated at the verdict's own time - so nothing recorded
is ever hidden.

A pass row that names a change (`changeEventId` on the work log entry) is left
out here - it is a session answering that change, not a pass over the
capabilities, and it shows up instead on `GET /issues/{key}/changes` below.

### An ambition's changes

A change is read, never stored: it is every `capability_added`,
`capability_edited` and `capability_removed` event on one ambition, grouped
by the work log rows that worked them out. `capability_moved` and
`capability_named` are never part of one: naming a capability on a running
ambition opens no change and sends no session. See docs/hatch.md, "ChangeOutcome".

GET `/issues/{key}/changes` answers the ambition's changes, newest first, as
`ChangeDto[]`. `400` on an issue that is not an ambition, naming its type,
with the sentence `only an ambition has changes - AER-12 is a story`; `404`
on an unknown key. Open to a key and a person, reading with the same scope
`GET /issues/{key}/capabilities` does. An ambition never changed answers an
empty list.

Each is a `ChangeDto(Id, SavedAt, WorkedOut, WorkedOutAt, Entries, Outcomes)`.
`Id` is the id of the change's newest event. `WorkedOut` is true where a work
log row with outcome `worked` names this change's id in `changeEventId`;
`WorkedOutAt` is when, or null. A change not yet worked out is the first in
the list.

`Entries` is one `ChangeEntryDto(EventId, Kind, CapabilityId, Position,
StatementBefore, HowToTellBefore, StatementAfter, HowToTellAfter, Actor, At)`
per event, oldest first. `Kind` is `added`, `changed` or `removed`. The
before and after lines are null on the side that does not apply - an add has
no before, a removal no after - and both are null where the payload will not
parse, a tolerant read rather than a failed one.

`Outcomes` is one `ChangeOutcomeDto(Id, ChangeEventId, EpicKey, EpicTitle,
EpicColumn, Outcome, Why, RecordedBy, RecordedAt, Decision)` per epic that has
one. `Id` is the outcome's own, the one the decision route below is called with. `EpicColumn` is the epic's column now, by name - an outcome is a record;
the column stays the board's. `Decision` is a `ChangeDecisionDto(Decision,
DecidedBy, DecidedAt)` or null until a person decides it - see below.

POST `/issues/{key}/changes/{eventId}/outcomes` takes
`ChangeOutcomeRequest(EpicKey, Outcome, Why)` and answers the
`ChangeOutcomeDto`: `201` for a new row, `200` for a replace. `key` is the
ambition; it accepts a key in any column, as `POST .../verdicts` does -
recording what a change did to an epic is a judgment about the work, not a
change to what the ambition asks for. These are all `400`, in order, and
each leaves the table as it was:

- the issue is not an ambition;
- `eventId` is not an added, edited or removed event of it;
- `epicKey` does not parse, names no issue, or is not an epic directly under
  the ambition (not merely beneath it, the way `serves` reads);
- `Outcome` is not `carries_on`, `not_touched` or `serves_nothing`, naming
  the three;
- `Why` is blank after trimming, or over 300 characters.

Recording again for the same epic in the same change replaces the row's
`Outcome`, `Why`, `RecordedBy` and `RecordedAt`. A row a person has already
decided is refused with `409`, naming the epic, and nothing is written. A
recording identical to the one already stored writes nothing and answers
`200` with the row as it stands.

A write (new or replaced, never a no-op) writes one `change_outcome_recorded`
event on the epic - not the ambition - payload `{ ambition, changeEventId,
outcome, why }`, `ambition` the ambition's display key. See docs/hatch.md,
"Issue event". It shows on the epic's own History.

POST `/issues/{key}/changes/outcomes/{id}/decision` takes
`ChangeDecisionRequest(Decision)`, `shelve` or `keep`, and answers the
`ChangeOutcomeDto` with its `Decision` set. `key` is the ambition and `id` the
outcome's own, as `GET .../changes` gives it. It is a person's only: a key is
refused `403 key_not_accepted`, for both decisions. Each refusal below is a
sentence and writes nothing:

- `404`: `key` names no issue, or `id` is not an outcome of this ambition;
- `400`: the issue is not an ambition; `Decision` is not `shelve` or `keep`;
  the outcome is not `serves_nothing`; for `shelve`, the board has no
  deferred column;
- `409`: a person has already decided this outcome; for `shelve`, the epic is
  no longer open, in a terminal or a deferred column;
- `403`: for `shelve`, the first deferred column is protected and the caller
  may not move work into it, as for any move into a protected column.

`keep` records the decision, who made it and when, and moves nothing.
`shelve` moves the epic and the open work under it into the first deferred
column in board order, in one transaction with the decision. Work already in a
terminal or a deferred column stays where it is. It writes what any deferral
writes: a `status_changed` event on each issue moved, and a note on every
issue that waits on one of them. No changelog task is filed - a deferred
column is not a close. `keep` is not gated on the epic's column. Both decisions leave one
`change_decided` event on the epic, payload
`{ ambition, changeEventId, decision }`, which shows on its History as
`change to AER-12: shelved` or `change to AER-12: kept running`.

## Budget

`GET /issues/{key}/budget` answers `IssueBudgetDto(BudgetUsd, SpentUsd, UnpricedSessions, Spent)` to a key and to a person alike.
`BudgetUsd` is the budget, or null when none is set. `SpentUsd` is the summed cost of every work log row on the ambition and on
everything beneath it, at any depth and in any project. `UnpricedSessions` counts the sessions that carried no price and so added nothing.
`Spent` is true when there is a budget and `SpentUsd` has reached it, and is false for an ambition with no budget, whatever it has cost.
The sum is worked out on each read and never stored, and it does not depend on who reads it: a person whose scope hides a project
that holds one of the ambition's epics still reads the whole figure.

`PATCH /issues/{key}/budget` takes `IssueBudgetRequest(Amount?)` and answers the same body. `Amount` is a positive number of dollars,
to the cent, up to 1,000,000,000: `50` or `12.50`, not `$5`, `1e3`, `12.345`, `0` or a negative. Left out, it changes nothing; an empty string
(or whitespace) clears the budget. Anything else is a `400` with a sentence. Both verbs answer `400` on an issue that is not an ambition,
naming its type: `only an ambition takes a budget - AER-12 is a story`. The write is a person's alone: a key gets `403`, with the wall on
or off, and no other route - the issue patch, the bulk edit - takes a budget field. A change writes a `budget_changed` event holding
the old amount, the new one and who made it. A spent budget stops a key filing an epic under the ambition, and the sum that refusal reads is the one this route returns; the route itself only holds and reads it.

## Serves

| Method | Path | What it does |
|---|---|---|
| GET | `/issues/{key}/serves` | The capabilities an issue serves |
| PUT | `/issues/{key}/serves` | Replaces the set of capabilities an epic serves |

An epic serves the capabilities of the ambition it hangs beneath. GET works on
an issue of any type and answers `ServedCapabilityDto[]` - `AmbitionKey,
CapabilityId, Position, Statement, State` - ordered by ambition key and then
position, empty for an issue that serves none. `State` is read the way
`CapabilityDto.State` is: the newest verdict's word, or `not_checked`.

PUT takes `IssueServesWriteRequest(CapabilityIds)` and answers the same list.
It replaces the whole set, so an empty list clears it, and a repeated id counts
once. It is open to a key in any column. These are all `400`, and each changes
nothing:

- the issue is not an epic: `only an epic serves capabilities - AER-12 is a
  story`;
- an id names no capability: `there is no capability 9`;
- an id belongs to an ambition the epic does not hang beneath. The sentence
  names the capability and the ambition it belongs to. An epic hangs beneath an
  ambition at any depth, through any number of epics and reflections; one under
  no ambition serves nothing.

A PUT that changes the set writes one `serves_changed` issue event on the epic,
payload `{ from, to }`, both sides every capability id in ascending order. A
PUT naming the set already there, in any order, writes no event and leaves
`UpdatedAt` alone. Unknown `key` is `404`.

Patching an epic's `parentKey` is refused when it would leave the epic - or
an epic below it - serving a capability of an ambition it would no longer hang
beneath, naming the capability. A move that stays under the same ambition is
unaffected. Deleting the epic or the capability removes the link alone.

## Conversations

A person talks to an agent on a runner they own, and the board stores the talk. A person
starts a conversation, sends messages and reads the transcript as it grows; the runner's
key takes each message as a turn and posts the answer back in pieces. The first eleven routes
are a **person's**, the three after them a **key's**, and six more take over the runner
([below](#taking-over-a-runner)).

| Method | Path | Who | What it does |
|---|---|---|---|
| POST | `/conversations` | **person** | Starts a conversation on a runner the caller owns, `{ "runner": "name" }`, and answers `201` with `{ "id" }`. A runner that is not the caller's - another person's, one with no owner while the wall is on, or one that does not exist - is `404`, an admin included. A runner with no live session that offers conversations is `409` with a sentence: the reason the first live session gave, else `this runner does not offer conversations`. A revoked key is `409` `<name>'s key is revoked`, and then a runner whose owner switched conversations off is `409` `conversations are switched off for <name>` |
| GET | `/conversations` | **person** | The caller's own conversations, newest first: `{ id, runner, state, stopRequested, tokens, cost, createdAt, updatedAt, title, runnerState, runnerClaimKey, machine, agent, unseen, runnerFacts, cutOff, takeover, hostClaimKey, hostClaimedAt }`. `state` is `idle`, `queued` while a turn waits for a runner, or `running` while a runner has it. `title` is the first line of the first message, cut at 60 characters on a word, until a rename, and `""` before a first message. `runnerState` is the runner as this conversation sees it - where `machine` is set, only the sessions at that machine count: `idle` where a live session that offers conversations holds no ticket, `working` where each holds one (`runnerClaimKey` is the ticket), `off` where none offers them, the owner switched them off or the key is revoked. `runnerFacts` is that runner in the shape `/conversations/runners` answers, with why it cannot answer, and null where no key answers to it. `cutOff` is true where a runner took the open turn, no session at its machine is live, and the turn has been quiet past the runner-gone limit, counted from the later of when it was taken and its newest line: no answer is coming. `machine` is where the conversation lives, null until a turn is taken; `agent` is the agent a live session runs. `unseen` is true where the newest ended turn finished `done` or `failed` after the conversation was last marked seen, or after it began if never; a stopped turn is not unseen. `takeover` is this conversation's open takeover, `{ state, when, askedAt, heldAt }` or null ([below](#taking-over-a-runner)). `hostClaimKey` and `hostClaimedAt` are the ticket longest held on the machine a takeover would take from its loop, and when it was claimed; both null where it holds none |
| GET | `/conversations/{id}` | **person** | One conversation with `events`, its whole transcript oldest first: `{ id, turnId, kind, body, at }`, `kind` one of `user`, `activity`, `text`, `error`, `stopped`, `cut`, `offer`, `takeover` or `returned`. A `cut` line, `the runner stopped answering`, ends a turn a runner had taken and then left. A `takeover` or `returned` line belongs to no turn: its `turnId` is all zeros |
| GET | `/conversations/{id}/events` | **person** | The lines with an `id` above `?after=` (default `0`), oldest first, at most 500. `?wait=` (seconds, at most 25) holds the request until one arrives and answers within about half a second of it; where none does, it answers `[]` when the wait ends. A plain request with no `wait` answers at once |
| GET | `/conversations/{id}/receipts` | **person** | What the conversation's turns did to the board, oldest first, read from the board's own record and never from what the agent said: `{ id, turnId, verb, issueKey, type, title, at }`. `verb` is `Filed`, `Commented on`, `Asked a question on`, `Wrote the Specification of` or `Moved`; one row per filing, comment, question, Specification or move the board stamped with this conversation. `type` and `title` are the ticket's today. `turnId` is the turn open when it happened, null where none was. A ticket the caller cannot see, or that is deleted, has no row. Another person's conversation is `404` |
| POST | `/conversations/{id}/messages` | **person** | Sends a message, `{ "text": "...", "subject": "HA-12" }`: it joins the transcript and becomes a turn, `204`. `subject` is optional, the key of the issue the person has in view: it is added to the runner's prompt on a conversation's first message only, never to the transcript or the title, and a `subject` that is not an issue key is `400`. One turn is open at a time, so a send while one is queued or running is `409` `a turn is running` - the database holds that, so two sends at once cannot both succeed. A turn that is cut off, or whose runner has no live session left, is first ended as `failed` - with a `cut` line where a runner had taken it, an `error` line where it was still queued - so a runner that went away does not hold the conversation shut. A revoked key is `409` `<name>'s key is revoked` and a switched-off runner `409` `conversations are switched off for <name>`, both before anything is written |
| PATCH | `/conversations/{id}` | **person** | Renames a conversation, `{ "title": "..." }`, trimmed, `204`. A blank title, or one over 120 characters, is `400` |
| DELETE | `/conversations/{id}` | **person** | Deletes a conversation with its transcript and turns, `204`. `409` `a turn is running` while one is open, unless it is cut off or the runner's key is revoked. A ticket the agent touched is not deleted |
| POST | `/conversations/{id}/seen` | **person** | Marks a conversation seen, `204`: what has finished in it so far is no longer `unseen` |
| GET | `/conversations/unseen` | **person** | How many of the caller's conversations are `unseen`, and which runners the caller's own conversations currently hold, `{ "count", "holding" }`. `holding` is a list of runner names, empty where the caller's conversations hold none. A runner is listed only while one of the caller's own conversations is the one holding it, not for another person's conversation on the same key |
| GET | `/conversations/runners` | **person** | The runners the caller can talk to - their own, with a key that is not revoked; with the wall off, every runner - each `{ name, state, where, agent, claimKey, why, lastSeenAt, live, paused, exhaustedUntil, agentDownKind, revoked }`. `state` is `idle` where a live session that offers conversations holds no ticket (a runner is idle if any of its sessions is), `working` where each holds one (`claimKey` is the ticket), else `off`. `why` is the first live session's reason where live sessions offer none, else `switched off on the Runners page` where the owner switched them off, so a reason given on the machine wins. `lastSeenAt` is when a loop of the runner was last heard from, ended sessions included, and `live` is true where a session is answering. `paused` (a person's pause, never the board's own), `exhaustedUntil` (the earliest time usage is back) and `agentDownKind` (`signed-out` or `not-starting`) are said only where every session offering conversations says so, and are false or null otherwise. Idle first, then working, then off, then by name |
| POST | `/conversations/{id}/stop` | **person** | Asks the open turn to stop, `204`. A queued turn ends at once as `stopped`, with a `stopped` line; a claimed one is told on the runner's next post, or ends at once as `stopped` where it is cut off or the runner's key is revoked. `409` `no turn is running` where none is open |
| GET | `/conversation-turns/next` | key | The runner's long poll: `?where=` names the machine (required), `?wait=` is seconds, at most 25. Answers the oldest queued turn on a conversation of the caller's key - `{ turnId, conversationId, prompt, agentSessionId }`, `agentSessionId` the agent's own session from an earlier turn, to resume - and `writes`, true where this conversation holds the runner's machine and is not giving it back, so the turn may change the checkout - or `204` when the wait ends. A turn is handed out once however many polls race for it, and a conversation is pinned to the first machine that takes one of its turns: only that machine takes the rest. A key whose conversations are switched off is handed none, and the wait is held all the same. A runner asks only when it has no turn, so one this machine still holds that has been quiet for more than 30 seconds is ended as `failed` with a `cut` line. The wait looks every 2 seconds, and a turn queued through the same copy of the API wakes it at once; through another copy it is seen at the next look |
| POST | `/conversation-turns/{turnId}/pieces` | key | Appends what the agent did, `{ "agentSessionId": "...", "pieces": [{ "kind": "activity", "body": "..." }] }`, `kind` one of `activity`, `text` or `error`, at most 200 pieces. Answers `{ "stop": bool }`, true once a person asked the turn to stop or it has already ended (an ended turn takes nothing). `agentSessionId` is kept where the conversation has none. `404` for a turn whose conversation is not on the caller's key; `409` for a turn nobody has taken |
| POST | `/conversation-turns/{turnId}/end` | key | Ends the turn, `{ "outcome": "done", "tokens": 0, "cost": 0, "agentSessionId": "...", "error": "..." }`, `outcome` one of `done`, `failed` or `stopped`. The first call counts its tokens and cost into the conversation and writes the `error` line; a second changes nothing and answers `200` as well. `404` as for pieces |

A key is refused (`403`) on the first eleven, and a person on the last three. A conversation that is not the caller's
reads as `404`, the same as one that does not exist.

### Taking over a runner

A runner's owner may take its machine from the loop, through a conversation on it. The
takeover is `asked` until every live loop on that machine has stood down, then `held`, then
`returning` while it is given back. A runner has one open takeover at a time. The first
three routes accept a key as well as a person, and each says whom it serves; the last three
are a **key's** alone, the loop's. All but the loop's `GET` answer `204`.

While a takeover is held, `GET /runners` and `GET /runners/{name}` carry `takenOver` on that runner: `{ by, since, state, canGiveBack, conversationId, conversationTitle }`. `by` is the name of the person whose conversation holds it (`someone` where it has none), `since` is when it was held, and `state` is `held`, or `returning` once it has been given back and the loops are putting their trees right. A takeover only asked for shows nothing. `canGiveBack` is true for the runner's owner and for an admin, and for nobody else; a key never gives back, with the wall on or off. `conversationId` and `conversationTitle` are the conversation's own person's alone and null for everyone else. A runner whose loop has stood down for a takeover is still listed and heard from, but is not counted live: `waitingOnARunner` and `runnerCapacity` read the fleet without it. `DELETE /runners/{name}/takeover` gives it back from the runner's side.

| Method | Path | Who | What it does |
|---|---|---|---|
| POST | `/conversations/{id}/takeover` | person | Asks for the machine, `{ "when": "after" }` the ticket the loop holds or `"now"`. In order: another `when` is `400`; a key `403`; a conversation that is neither the caller's nor read by an admin `404`; a caller who does not own the runner `403`; a revoked key `409`. Where a takeover is open: another conversation's, or one going back, is `409`; `now` hurries one asked `after`; anything else changes nothing. Then `409`, each with its own sentence, where the runner's conversations are switched off, where no live session is at the machine, where it does not offer conversations, or where any live loop on that host cannot stand down. A paused runner may be taken. A conversation with no `machine` yet is pinned to an idle one |
| DELETE | `/conversations/{id}/takeover` | the conversation's key, its person, the runner's owner or an admin | Gives the machine back; anyone else is `404`. `409` `no takeover is open`. Before it is held it ends at once. Held, it becomes `returning`, and a person's press also stops the open turn as `POST /conversations/{id}/stop` does; a key's leaves its own turn running. Again while returning changes nothing |
| POST | `/conversations/{id}/takeover/offer` | the conversation's key | The agent, inside a turn, offers to take over: an `offer` line on that turn. A person is `403`, another key `404`; `409` where no turn is open or the runner has an open takeover |
| GET | `/conversation-turns/takeover` | key | The loop's long poll: `?where=` names the machine (required), `?wait=` is seconds, at most 25. Answers the open takeover of the host that session is on, `{ id, conversationId, state, when }`, or `204` for none. It answers as soon as that differs from `?seen=`, which is `{id}:{state}:{when}`, or empty for none. The wait looks every 2 seconds, and a change to the takeover made through the same copy of the API wakes it at once; through another copy it is seen at the next look |
| POST | `/conversation-turns/takeover/{id}/standing` | key | A loop saying it has stood down, `{ "where" }`. `404` for another key's takeover or another host's; `409` where it has ended or is ending, or no live loop session is at `where`. Once every live loop on the host has said so it is `held`, with a `takeover` line |
| POST | `/conversation-turns/takeover/{id}/returned` | key | A loop saying it has gone back to its own work, `{ "where", "report" }`, accepted after the takeover has ended. A loop that had stood down writes a `returned` line: the `report`, or `Given back.`, and after a quiet ending `Given back after 30 quiet minutes.` first. Nothing is written where it was never held and there is no report. `404` for another key's |

The board judges a takeover whenever it is read. It is held once the loops have stood down;
given back after 30 minutes with no open turn and nothing said; and ended, with a `returned`
line, when the conversation's machine stops answering. Deleting the conversation deletes it.
While one is held, an emergency ticket does not preempt what that machine holds, and no loop
under an open takeover counts as free.

## The loop's own routes

Everything above is a resource the board itself owns. What follows is what a
runner calls to do its own work, and what the operator reads to watch it -
the second half of this page, after the board's own.

### Work: what a runner asks the board for

| Method | Path | What it does |
|---|---|---|
| GET | `/work/next` | The next clear issue an unattended pass would pick up; `?dangerous=false` for a runner that refuses issues flagged dangerous; `?splits=true` declares that the runner can split a [ticket marked to be split](issues#marking-a-ticket-to-be-split), and anything else holds such a ticket; `?specification=true` declares that the runner reads the Specification beside the description, so the issue comes with both texts as they are - without it, an issue that has a Specification comes with that text under `description` (and its writer under `descriptionWrittenBy` and `descriptionWrittenByKind`), for an older runner that reads `description` alone, and `specification` is left as it is; `?runner=` names the caller's own runner, so a ticket it let go of is left to a different live runner, a clear row is left for a free runner marked preferred, a ticket it is omitted from is left out, and a move on a model its key refuses (see `/runners/{name}/refused-models`) is folded; `?model=` (repeatable) and `?agent=` say what the caller's runner offers, so a move whose model it does not offer is folded, nothing sent folds nothing, and a bad entry is a `400`; `?has=` (repeatable, `id` or `id@version`) says what development dependencies the runner has, so a move that runs the issue's code is folded when a bound repository's `.hatch/dependencies.json` declares one it does not satisfy, or when that file is invalid - absent folds nothing, and a bad entry is a `400`; `?signing=` (`off`, `works` or `fails`, with `?signingWhy=` beside `fails`) says whether the runner signs its commits, so a move on a project that allows only signed commits is folded unless it is `works` - a word outside those three counts as not sent, and a caller holding a key that sends none is judged on the live loop sessions of the runner `?runner=` names (else the key's own), the worst answer winning, no answer folding it too; a caller with no key and no `?signing=` is the board's own scan and is not judged; `?forge=` (`works`, `fails` or `limited`) and `?forgeWhy=` say whether the runner can reach its forge, so a step out of the implementation column that ends in a pull request, and the review self-move while it is build work, are folded when the answer is `fails` - only `fails` folds, so a runner that is `limited` (rate limited by its forge until a time) still gets work, and a word outside those three counts as not sent, and a caller holding a key that sends none is judged on the live loop sessions of the runner `?runner=` names (else the key's own), the worst answer winning, no answer folding nothing; a caller with no key and no `?forge=` is the board's own scan and is not judged; a `204` from a caller holding a key, with no `?ancestorKey=`, keeps why the runner got nothing - `wip` when a WIP limit held a row it could have taken, else `nothing-clear` - once per change, and a claim by that key ends it; this is what the idle cell in the board health lanes reads |
| GET | `/work/queue` | What a whole pass would do, blocked issues included, each with the sentence saying why; `?splits=true` as on `/work/next`, judged only where `?runner=` is sent - a read with no runner, or with `?asRunner=`, does not ask who can split; `?dangerous=false`, `?runner=`, `?model=`, `?agent=`, `?has=`, `?signing=` and `?signingWhy=` as on `/work/next`, and `?forge=` and `?forgeWhy=` too, read as on `/work/next` (`?asRunner=` reads the runner's own row instead, signing and forge included - it ignores `?signing=` and `?forge=` - and a row that never reported models or dependencies folds nothing; `?runner=` and `?asRunner=` agree on the key's refused models); where that key holds live loop sessions, `asRunner` and the let-go peer check judge it off its beat row and those sessions together, and a key with none answers exactly as before; a call with no key and neither `tag` nor `dangerous` sent is the board's own scan, so a person's board-wide read (wall off) folds nothing on tags or the danger flag; `?takers=true` (default `false`) judges, for every clear row, which live runners could take it right now, adding `takers` (runner names, sorted; null when not asked for; empty when none can) and `untaken` (one `{runner, reason}` per live runner that cannot, the fold's own sentence verbatim; filled in only when `takers` holds fewer than two names, empty otherwise, null alongside a null `takers`) - `hatch queue` and the web queue ask for this, the runner loop's own poll does not; `?descriptions=false` (default `true`) leaves every entry's `issue.description` empty and reads no description at all - the scan itself never reads one, and the default answer reads them in one statement made for this route alone - and the runner loop's own poll, `hatch queue`, the web queue and the flow-viz board poll all send it, since none of them shows a description (a ticket's brief comes from `GET /work/{key}`); `?idle=true` (default `false`) answers a different list, `{key, title, priority, projectPriority, blocked, blockedKind, entry}` a row in the same order, where `entry` is the whole row a bare read gives for a row nothing folded and is `null` for a folded one, so a folded row costs a few hundred bytes instead of its whole `issue` - the runner loop's own poll sends it, since an idle pass only counts folded rows by their sentence and names the ones in a higher tier; `hatch queue` and the web queue do not. It reads one issue tree, and with `?idle=true` the same one: the rows, their projection and the idle sentences all take the scan load's own. The load and tree are shared with `GET /attention` for up to `Hatch:ReviewShareSeconds` (default 5; `0` turns sharing off), until a write to anything they read; a claim take, `GET /work/next` and `GET /work/{key}` never use the shared copy. |
| GET | `/work/finished-pull-requests` | The tickets in a done column, closed within 30 days, whose recorded pull request the board still holds as open, newest first, at most 100, as `{ key, projectKey, repositories, pullRequestUrl, branch }` - what the project's driver looks up in the open pull requests it already reads, to close one that changes no files. Leaves out a contribution's own pull request, one a ticket outside a done column also records, a trunk project, and a project this caller holds no checkout of. `?remote=` and `?standing=` as on `/work/review`; `[]` where nothing is declared |
| GET | `/work/review` | Every issue in review or merges this caller holds a checkout of, and what the board holds about its branch. Polled every few seconds, so it reads only those rows and their ancestors: no scan, no whole-board read. Callers with the same visible projects and the same `?remote=`/`?standing=` share one answer for up to `Hatch:ReviewShareSeconds` (default 5; `0` turns sharing off) - and only while nothing the answer reads has been written and no time window in it has run out, so a row moved into merges or a build that passes is in the next read. A review row carries `bringCurrent`, true where its build failed only as the trunk did and the trunk passes again, so the project's driver brings its branch current; false everywhere else, and absent from a board that predates it; and `approveHop`, true where its move into the merges column is a clear approve hop - pre-approved, a pull request recorded, its build passing and its branch merging cleanly - so the project's driver makes the hop on its tick rather than waiting for a runner between sessions, false everywhere else, and absent from a board that predates it; and `noCodeDeclared`, true where the ticket is declared finished with no code, so the driver declares a ticket whose pull request was closed unmerged once, absent from a board that predates it. A parked ticket is still listed, with its checks and pull request, and answered so no runner acts on it: `mergeWork` is a `hold` with the pause's sentence and `isHead` false, `landingWork` a `hold`, `approveHop` and `bringCurrent` false and `waitingPullRequest` null |
| GET | `/trains` | Every merge train the caller may see, in one read: `{ trains, bounds, tests }`. `trains` holds one entry for each board project the caller's scope shows, whatever any board is filtered to, standing first, then waiting, then moving, then empty, and by project key inside each. An entry carries `lamp` (`standing`, `waiting`, `moving` or `empty`), `next` (one sentence saying what happens next and what it waits on; on a moving train it ends "within N seconds" where the driver said its interval), `landsOnTrunk`, `approvedCount`, `trunks`, `driver`, `approved`, `review`, `reviewCount`, `boards`, `election` and `parked`. `parked` lists the merge-column tickets a person parked, apart from `approved` and not counted by `approvedCount`: each has a null `place` and no `why`, `state` `parked`, the pause's own `sentence` and a `person` mover. A parked ticket in `review` has `state` `parked` in the same way. Each of `trunks` - one for each bound repository, in the project's order - carries `repository`, `trunk` (the branch), `build` (`passes`, `fails`, `runs` or `unknown`), `sha`, `failing` (the failing checks' names), `fixKey` (the ticket named as the fix) and `arrival` (the last ticket to arrive, `{ key, mergedBy, at }`, on the primary repository's trunk only; `mergedBy` is null unless the project's stored last act is that merge). `driver` carries `name` (null for no driver - the one `GET /runners` elects), `lastHeardAt`, `lastAct` (the project's stored last act, as `GET /projects` shows it), `nextInLine`, `lastWords` (the driver's newest comment on the head, cut short) and `mergeIntervalSeconds` (the seconds its loop waits between looks at the trains, as `GET /runners` answers it for that runner; null until it says). Each of `approved` - the tickets in merge order, then the tasks riding a story - carries `place` (null for a ride), `key`, `title`, `type`, `priority`, `priorityFrom`, `tags` (`head`, `fixes-trunk`, `pre-approved`), `pullRequestUrl`, `state` (`ready`, `bringing-current`, `waiting-on-checks`, `in-line`, `held-person`, `held-trunk`, `going-back` or `rides`), `sentence` (the board's own, equal to what `/work/queue` says for the same row) and `next` (who moves it next, one or two of `{ kind, words }`, `kind` one of `driver`, `forge`, `runner`, `turn`, `ticket`, `person` or `nobody`; a `driver` mover reads "NAME looks again every N seconds" where the driver said its interval, and "the next time NAME looks" where it did not). Every row but a ride also explains itself: `why` is `{ position, priority, priorityFrom, fixesTrunk, sentence, facts }`, its 1-based position in the list it is in and what puts it behind the row ahead of it (priority, then the ticket that fixes the failing trunk, then the column's own order); `facts` is a list of three `{ name, says, effect }` - priority, fixes a failing trunk, and rank in its column - each worded by the board, `says` what is true of the row and `effect` what that did to its place beside the row ahead; `steps` is what happens to it from now until it merges, each `{ actor, words }` with `actor` a mover as in `next`; `questions` is what the board asked of it, each `{ id, ask, status, answer, facts }` with `status` one of `answered`, `decided` or `not-reached` and `facts` the stored check the answer rests on, `{ commit, branch, runner, at, trunk, trunkCommit, trunkMoved }`, or null (`trunkMoved` is true where the trunk has moved since the check read it, and null where the board has not read the trunk); and `events` is its five newest events, each `{ kind, actor, at, sentence }`, newest first. The thirteen questions of an approved row, in the order the board asks them, are `pr-open`, `checked`, `conflict`, `one-branch`, `build-failed`, `forge-caught-up`, `holds-trunk` (left out where the project does not update before merging), `build-finished`, `build-passed`, `protected-file`, then `head`, `driver-live` and `driver-merges`; the first ten are the merge judge's own, and for a ready row the one that decides is the first of the last three that fails. A review row lays out the review judge's `no-code`, `checked`, `conflict`, `one-branch`, `build-failed`, `build-finished` and `build-passed`, and a clean row adds a last question, `approval`, decided as needing an owner or approver or as boarding by itself; a ticket that rides a story has the one question `rides`, and one whose pull request is written and not opened has the one `pull-request-opened`. A row that lands on its trunk lays out `landing-recorded`, `seen-on-trunk`, `build-read`, `build-failed`, `build-finished` and `build-passed`. `review` lists every ticket in review under the project that the caller may see, blocked or not, by effective priority, then the ticket a failing trunk names as its fix, then column order; `reviewCount` says how many. A review row carries the same fields as an approved one, with `place` null, and its `state` is one of `boarding`, `waiting-on-checks`, `held-trunk`, `needs-approval`, `being-fixed`, `pull-request-waiting`, `blocked` or `rides`. The state is read from the review judge's own marks, never from the words of the sentence; the `sentence` is the board's own, equal to what `/work/queue` says for the same row; and `next` says who moves it - a blocked row whose sentence names nobody has `nobody`. `boards` says how a ticket boards the train: `person`, `pre-approved`, and `check` where the project has a passing check approve the merge; it is empty for a project that lands on its trunk. `election` carries `runners`, `watch`, `press`, `setAside`, `chosen`, `restart` and `hearSeconds`. `runners` lists every runner the caller may see on this project - everyone with the wall off or signed in as a person, else only the runners a key's own owner works for - the driver first, then the rest that can drive, then one the train has passed over, then the rest by name; each carries `name`, `runningSince`, `lastHeardAt`, `checks` (one of `passed`, `failed` or `not-reached` for each of the top-level `tests`, in order), `drives` and `result`, the standing in one sentence - "Drives. It has run longest of the 3 that can drive.", "Cannot drive. Not heard from in 90 seconds.", "Set aside by Ada at 2026-12-02 09:05 UTC. It cannot drive this project until somebody puts it back." and the rest, each naming the project where it matters - and `leavesNone`, true where the runner passes every test now and no other runner does, so setting it aside would leave the project with nobody able to drive - and `chosen`, true where a person chose it to drive the project, whether or not it drives now. A runner that fails an earlier test keeps that test's sentence even where it is also set aside. `watch` carries `watching`, `sentence`, `headKey`, `readySince`, `lastPassedOver`, `lastPassedOverAt`, `nextPassOverAt`, `passOvers` and `boundSeconds` - how long the board has watched the project's head, and when it next passes the driver over if nothing moves the head first; `watching` is false and the rest null (`passOvers` zero) while the board is not watching a head on the project. `press` carries `may`, whether this caller may change who drives this project, and `refusal`, the reason where it may not; only a person who owns the project, or an admin, may, and with the wall off the local person may. `setAside` lists the runners a person has set aside from this project, oldest first, each `{ runner, by, at }`, narrowed to the runners the caller may see as `runners` is; it is empty where none is. `chosen` is null where nobody is chosen to drive the project and otherwise `{ runner, by, at, drives, failedTest, result, instead }`: the runner a person chose, who and when, whether it drives now, the `id` in `tests` of the first test it fails now (null while it passes every test), its row's sentence, and the runner that drives instead while it does not (null where it drives, or where nobody can). `restart` is null before the first press of `POST /trains/{projectKey}/restart` and otherwise `{ sequence, by, at, heard, driverSilent, next }`: the restart's number, the person who asked, when, the loops that said they heard it `[{ runner, at }]`, whether the driver has not heard it in twice the runner-gone bound, and what the driver did after it - `next` is `{ kind, text, at }`, `kind` `act` for the project's stored last act or `comment` for `driver.lastWords`, the later of the two where it came after the press, else null - and a comment does not end the shared answer, so it may be as old as `lastWords`; `hearSeconds` is a third of the runner-gone bound, how long a loop is given to hear a restart. `bounds` carries `runnerGoneSeconds`, `watchSeconds` and `shareSeconds`, so a client assumes none. `tests` lists, in the order `checks` answers them, the tests a runner must pass to drive a train: each carries `id` and `name`. "Not set aside" (`set-aside`) comes after "May merge" and before "Not passed over". Callers with the same visible projects share one answer for up to `Hatch:ReviewShareSeconds` (default 5; `0` turns sharing off), only while nothing it reads has been written and until the driver would be heard from no longer; runners and comments are not written inputs, so a driver's liveness and last words may be that old - `election.press` is never part of that shared answer, and is filled in fresh for each caller |
| POST | `/trains/{projectKey}/restart` | Restarts a project's merge train: the board forgets the head it was watching and every runner it had passed over, one restart is left outstanding for the loops, and, where the train has a head, one `train_restarted` event is written on it with the person as actor. **Person only** - a key gets `403` - and only an owner of the project or an admin, else `403` "Only an owner of AER, or an admin, may restart its train."; `404` for an unknown project or one the caller's scope does not show. Answers `200` with `{ sequence, by, at, heard, driverSilent, next }`, also when there is no head and no event. A second press replaces the first and empties `heard`. Merges, approves and moves nothing and skips no check |
| POST | `/trains/{projectKey}/restart/heard` | A loop saying it heard the restart it was told: `{ sequence }`. Key only - a person gets `403` - and the runner written is the key's own name, never the body's. A `sequence` other than the project's current one writes nothing and answers `204`, as does a runner already heard; `404` for an unknown project |
| PUT | `/trains/{projectKey}/aside/{runner}` | Sets a runner aside from one project's train, so it cannot drive that project until a person puts it back. **person** only: a signed-in owner of the project, an admin, or the person at a board with no sign-in; a key is refused with `403` whatever its owner's role, the same reason `election.press` gives. A project the caller cannot see, or that does not exist, is `404`; a name no runner has is `400` with the reason. It is not the board's own pass-over: a set-aside lasts across a new head, a restart of the runner and a pass-over, and it holds where nobody else can drive, so the project then has no driver. The runner still drives its other projects and still takes work; the loop learns of it on its next beat. Sending what the board already holds writes nothing - no event, no change to who or when. Otherwise it writes one `runner_set_aside` event, `{ runner }`, on the project's head ticket with the person as its actor (none where the project has no head), and answers with the project's entry as `GET /trains` gives it |
| DELETE | `/trains/{projectKey}/aside/{runner}` | Puts a runner set aside back, so it may drive the project again. **person** only, with the same refusals as the `PUT`. Putting back a runner that is not set aside writes nothing; otherwise it writes one `runner_put_back` event, `{ runner }`, on the head ticket, and answers with the project's entry as `GET /trains` gives it |
| PUT | `/trains/{projectKey}/driver` | Chooses the runner that drives one project's train, ahead of the one running longest: body `{ "runner": "Annie" }`, the name as `GET /runners` gives it. **person** only, by the same rule as set aside: a signed-in owner of the project, an admin, or the person at a board with no sign-in; a key is refused with `403`. A project the caller cannot see, or that does not exist, is `404`; a name no runner has is `400` with the reason. A runner that fails any test now - the set-aside and the pass-over included - is `409`, and the body names the test in the row's own words, such as "Annie cannot drive OPS. It holds no checkout of OPS's repository."; nothing is written. While the chosen runner passes every test it drives, whoever has run longer. When it fails one the usual rule fills in and the choice stays, so it drives again with no press once it passes; `election.chosen` says who is chosen, the test it fails and who drives instead. The board's own pass-over and a set-aside still win over a choice. Choosing the runner already chosen writes nothing. Otherwise it keeps who chose and when and writes one `driver_chosen` event, `{ runner }`, on the project's head ticket with the person as its actor (none where the project has no head), and answers with the project's entry as `GET /trains` gives it |
| DELETE | `/trains/{projectKey}/driver` | Clears the chosen driver, so the project returns to the able runner that has run longest. **person** only, with the same refusals as the `PUT`. With nobody chosen it writes nothing; otherwise it writes one `driver_cleared` event, `{ runner }` naming the runner cleared, on the head ticket, and answers with the project's entry as `GET /trains` gives it |
| GET | `/work/{key}` | The same dispatch answer for one named issue; `?dangerous=false`, `?splits=true`, `?specification=true`, `?model=`, `?agent=`, `?has=`, `?signing=` and `?signingWhy=` as on `/work/next`, and `?forge=` and `?forgeWhy=` too, read as on `/work/next` (a model the caller's runner does not offer, a dependency it lacks, or a forge that fails on a step that ends in a pull request, comes back blocked); `?runner=` names the caller's own runner - the calling key's own name where none is sent - so an issue omitted for it, on a model its key refuses, or left for a free runner marked preferred, comes back blocked. `climb` is `{ areaId, areaName, level, levelName, meaning, brief }` on an issue a [climb](readiness) filed, read when the answer is built, with `brief` null where the ladder has none; it is null on a hop and on every other issue |
| POST | `/work/{key}/hop` | Carries an express issue, or a child its parent pulls, across its column with no session, folded the same as any other move - runner tags and omissions included (`?runner=` names the caller's own runner). `409` on a ticket marked to be split, which no hop carries |
| POST | `/work/{key}/verdict` | Applies a check session's recorded verdict - passes it on, sends it back, or holds it for a person on a second fail in a row |
| POST | `/work/{key}/merged` | Advances a reviewed issue whose pull request the forge says merged; of two reports of one merge, the first moves the issue and the second gets a `409`; `MadeMerge: true` on the body also records the project's [merge train act](#projects) - absent, or a report of a merge made by hand or seen by another runner, records nothing. `Body` is the pull request's description, and its [What members will see](review-pull-requests-and-the-merge-train#what-members-will-see) section is commented on the issue |
| POST | `/work/{key}/pushback` | Carries a merge-column issue back to review once its branch conflicts or its build fails; also records the project's [merge train act](#projects). `409` on a parked ticket, or one marked to be split |
| POST | `/work/{key}/emptied` | Declares a ticket whose pull request has nothing to merge - open and changing no files, or closed unmerged with a branch that adds nothing to the trunk - finished with no code, and keeps the pull request; a merge-column ticket goes back to review first. `{ url, headSha, runner, closed }`, where `closed` (false if absent) says the pull request was already closed, which the recorded reason then says; `409` with the reason unless the url and the branch's merge check agree and nothing else holds the ticket, a mark to split among them |
| POST | `/work/{key}/landed` | Advances a trunk-landing issue once its commit is confirmed landed and the trunk is green; also records the project's [merge train act](#projects). `409` on a parked ticket |
| POST | `/work/{key}/closed` | Records that the pull request recorded on an issue closed without merging. Takes a ticket in the merges column or in a done column; the runner calls it after closing an empty pull request left open on a finished ticket |

All ten are a key's. This is the group a reader comes to the page for:
`hatch work` calls `GET /work/{key}` for a named ticket and `GET /work/next`
for an unattended one; `hatch go-to-work` calls `GET /work/queue` once to log
what it sees, then `GET /work/next` in a loop - see
[one increment and the loop](one-increment-and-the-loop) for what the
increment does with the answer, rather than retold here. `/work/next` and
`/work/{key}` answer a `WorkDto`: the issue, the move it would make, and the
playbook row and the prompt the increment is to run where nothing blocks it,
or the sentence saying what does - see
[what a session is told](what-a-session-is-told) for what the prompt itself
holds. The `WorkDto` also carries `model`, the model the session runs on, and
`modelIsLocal`, true where it is the playbook row's local model because the
ticket requires it, or prefers it and the asking runner runs it; and
`modelFellBack`, true where the ticket prefers a local model and the row names
one, yet the session runs on the row's ordinary model. `model` is the same
value as `playbook.model`, and both are null on a hop, as `playbook` is.
`playbook.model` and `playbook.effort` are what the session runs on, and
`modelChoice` says where they came from: `modelFrom` and `effortFrom`, each
`override`, `trunk`, `local`, `pick` or `row`; `rowModel` and `rowEffort`, what
the matched playbook row names; and, where a pick lowered a value, `pickSide`
(`planning` or `coding`) and `pickBy`. It is null on a hop and where no playbook
matched.
The `WorkDto` also carries `keysPickModels`, the value the issue's project holds,
so the prompt can tell the session to pick or to send no pick.
The `WorkDto` also carries `buildPast`, the open questions on the issue and the
issues above it that the session may build past: each is at `build` or `merge`
and has a recommended option. It is a second list beside `questions`, which
stays the ticket's own, and is null where there are none.
The `WorkDto` also carries `answering`, null on every dispatch but one: an
ambition aimed at its answering row, whose `kind` is then `answer`. It names the
question the session is to answer - `issueKey`, `issueTitle`, `questionId`,
`body`, `options`, `level` (`build` or `merge`), `askedBy` and `askedAt` - and
`playbook` is the row marked *answers questions*. Which question, and when none
qualifies, is in [what a session may answer](questions-and-decisions#what-a-session-may-answer).
Each row of `GET /work/queue` carries `answering` too, as one sentence naming the
issue and the question, and null on every other row.
An ambition aimed at the row marked *works out changes* has `kind` `change`, and
`playbook` is that row. Its newest change goes ahead of a question and of the
pass, and `GET /work/queue` and `GET /work/{key}` agree on it. Each queue row
carries `changing` as one sentence, `works out what a change does to 3 epics`,
and null on every other row. When it is sent is in
[changing an ambition](ambitions#changing-an-ambition).
The `WorkDto` also carries `changing`, null on every dispatch that is not for a
change, and on an older board's answer. It names the change the session is to
work out - `id`, the id a session gives `hatch change outcome` as `--change` -
the `entries` that `GET /issues/{key}/changes` returns for it, and the `epics`
to weigh, each with `key`, `title`, `column` and `serves`, the positions of the
capabilities the epic serves. The work-log row the runner posts carries the same
`id` as `changeEventId`.
The `WorkDto` also carries `shaping`, null on every dispatch that is not for
shaping a draft ambition, and on an older board's answer. It holds `dreams`, the
dreams `GET /issues/{key}/dreams` lists, each with `id`, `body` and `source`. It
is read when the answer is built and nothing is stored for it. With no dream
recorded it is present with an empty list.
The `WorkDto` also carries `files`: every `/api/attachments/{id}` and
`/api/images/{id}` link in the issue's description and Specification, once each,
in the order the links first appear, with `id`, `fileName`, `contentType`, `size`
and `deleted` - true, with the rest null, for a file that is no longer stored. It
is null, not an empty list, where they link none, and on a hop, and on an older
board's answer. `GET /work/queue` returns `QueueEntryDto`, which does not carry it.
The `WorkDto` also carries `splitOff`: what left the issue in a
[split](issues#splitting-an-epic), one entry a split, oldest first - `on`,
`question`, `newKey`, `moved`, `shared` and `hidden`. Where the issue was
[cut in two](issues#cutting-one-ticket-in-two), its entry also carries
`criteria`, the acceptance criteria that moved (`[{ number, text }]`), and
`leftOnBranch`, the code left on its branch; both are null for any other split,
and `leftOnBranch` is null where none was named. The field is null where nothing
that left is still gone, on a hop, and on an older board's answer.
`GET /work/queue` does not carry it.
The `WorkDto` also carries `knownFailures`: the issue's project's active
[known failures](#projects), newest confirmed first and at most 25, as
`KnownFailureDto`. It is null, not an empty list, where the project has none, and
it is read on a hop too. `GET /work/queue` does not carry it.
The `WorkDto` also carries `trunkOutages`: every failing trunk among the issue's
project's repositories, as `WorkTrunkOutageDto` - `remote`, `canonical`, `trunk`,
`sha`, `failing` (each check's `name` and `url`), `since`, `fixIssueKey`,
`isThisIssue`, true where this issue is the one named as the fix, and
`outageChecks`: every check name failed since the trunk began failing, sorted,
and null from a trunk with none kept. It is null, not
an empty list, where no trunk is failing, and it is read on a hop too. Where
`isThisIssue` is true the playbook's `model` and `effort` are the issue's own
overrides, else the project's trunk-bug settings. `GET /work/queue` does not carry
it.
The `WorkDto` also carries `sinceBreakdown`, which says what a person changed
since the issue was last broken down. It holds `descriptionWas`, the description
the Specification was written from, where the description the issue holds differs
from it, and `specificationWas`, the Specification as a session last wrote it,
where a person has changed it since and the one the issue holds differs. Either
is null where it does not apply, and an empty `descriptionWas` means the
description was empty then. Texts are compared exactly, character for character.
It is set where the move starts in a column left of the one where code is written
and the issue holds a Specification with a recorded breakdown. The whole field is
null where both texts would be, on every other dispatch, on a hop, and on an
older board's answer. It does not depend on `specification=true`, and
`GET /work/queue` does not carry it.

`next`, `queue` and `{key}` take `remote`, `standing`, `clones` to declare a
caller's checkouts (any one opts into the repository fold), plus
`ancestorKey` to narrow to one corner of the board and `mine` to narrow to
the caller's own tickets; `next` and `queue` also take `project`, the project
keys it is bound to - repeatable, one value per occurrence
(`?project=FIL&project=AER`). `next`, `queue` and `hop` also take `tag`, what
the caller's runner advertises, repeatable the same way (`{key}` takes it
too). A call made with an API key that sends no `tag` is judged on that key's
own runner tags, the list set on the Runners page and answered back on a
heartbeat, or none where the key has no config; a `tag` sent replaces them,
never joins them. A call with no key and neither `tag` nor `dangerous` sent
is the board's own scan, judged on no tags at all - so a person's board-wide
read folds nothing on tags - but either sent is still a declaration, exactly
as a keyed caller's. An
absent or empty `project` folds nothing, so a caller that never declared a
binding sees every project as before; a key no project has is refused with a
400 naming it on `next`. `{key}` and `next` also take `heldToken`, a claim
the caller already holds, so re-reading a dispatch for a ticket it is already
working is not folded as a conflict. `queue` instead takes `asRunner`, which
answers off that named runner's own row - its repositories, `mine` and
`ancestorKey` - rather than the query string, and may not be combined with
any of them; where that key holds live loop sessions, the answer is judged
off its beat row and those sessions together, never the beat row alone. The four write routes (`merged`, `pushback`, `closed`) take
`PullRequestMergedRequest`/`PullRequestPushbackRequest`/`PullRequestClosedRequest(Url,
Runner)`, comparing `Url` against what is recorded on the issue -
`PullRequestMergedRequest` also takes an optional `MadeMerge`, true only when
the calling runner itself called `gh pr merge` for this pull request, and an
optional `Body`, the pull request's description; `emptied`
takes `PullRequestEmptiedRequest(Url, HeadSha, Runner)`, comparing `HeadSha`
against where the merge check read the branch; `verdict`
takes only `heldToken`, naming the claim the verdict was recorded under;
`landed` takes no body at all and trusts nothing from its caller, re-reading
the landing and the trunk build fresh.

**Refusals worth naming.** `hop` 409s when the move it would make is
blocked, and 409s again naming the sentence "is not a hop" when nothing
about the issue is a hop at all. `merged`/`pushback`/`closed` 409 when no
pull request is recorded, or when the given `Url` is not the one recorded;
`pushback` separately 409s with the judge's own sentence when the branch is
not actually a pushback. `merged`/`pushback`/`landed` 409 when the issue
holds a live claim - a session is running on it, so nothing here moves the
row out from under it. `landed` 409s off the review column and 409s again
naming whether the project lands by pull request at all or already carries
one of its own.

### Claims

| Method | Path | What it does |
|---|---|---|
| POST | `/issues/{key}/claim` | Takes the lease, or says who already has it |
| POST | `/issues/{key}/claim/heartbeat` | Refreshes the lease, and answers whether the board has preempted it for an emergency |
| DELETE | `/issues/{key}/claim` | Lets go of it |

All three are a key's, with one narrowing below. A claim is a lease with a
clock, not a dispatch of its own - `WorkController` is what decides whether
to send anything at an issue, and a claim that second-guessed that would be
the same rule in two places. The lease's length is the
`Hatch__ClaimTtlSeconds` setting (default 300 seconds); taking a claim
carries it back as `TtlSeconds` alongside `StallLapseSeconds` - the claim's own
quiet window where its playbook set one, the board's otherwise, `0` when lapsing
is off for it - so a caller never has to know the setting's name to honor it.
The take also answers `MaxRunSeconds`, the run cap its playbook set in seconds
(`0` for none), and `RunnerGoneAfterSeconds`, how long the board waits before a
runner's row reads gone (`0` from an older server). The holder beats its claim
every `min(lease / 5, gone limit / 3)`, so one missed beat does not take a
working runner past the limit.
The claim object on every read (the board card, the issue, the search) carries
the same `StallLapseSeconds` beside `TtlSeconds`. A heartbeat renews the
lease and may replace the playbook it is running under. A take's or heartbeat's
`playbookId` may be a repo-sourced file row's (negative) id, the same one
`GET work/{key}` hands back on `Playbook.Id`; the claim's quiet window is
copied from the playbook named, as is its run cap, and a heartbeat naming none
leaves both alone. It
writes no event on
an ordinary beat, only on a preemption, which is the board's own decision to
make room for an emergency ticket and is the one case a heartbeat answers a
`ClaimPreemptedDto` instead of `204`.

A live claim refuses a second `POST`, including the same runner's own -
re-claiming is not a thing a runner does, it heartbeats - and a claim on an
ancestor or descendant issue refuses it too: one runner per line of the tree.
A take from a session the board has paused (kind `board-paused`, still ahead of
now) is refused `409` too, at the checkout the request's `runner` names: the
sentence says the board paused this runner, until when, what it saw, and that a
person can lift the pause on the Runners page. It takes no claim and writes no
event. A claim the session already holds keeps its heartbeats and its release,
another session under the same key at another checkout claims as before, and a
pause the runner set itself (`not-starting`, `signed-out`) refuses nothing. A heartbeat or release refused for its token answers `409` with `{ error,
reason }` - `error` the sentence a person reads, `reason` one of `quiet`
(the holder's own token, gone quiet), `run-time` (its own token, past the run
cap its playbook set - `this claim ran past its 60-minute limit`), `expired` (its own token, simply
lapsed), `cleared` (no token on the claim) or `taken` (somebody else's
token); a take's own `409`s are unchanged, bare sentences. The `DELETE`
carries an optional `token` (the one the claim was taken with), an optional
`outcome` - one of `dropped`, `worked`, `preempted`, `recused`, `unservable`, `abandoned`, `unstarted`, `usage-limited` - an optional
`reason` - `quiet`, `run-time` or `error` - and an optional `sessionId`, all three read only alongside a token, and `reason`
written into the event only beside an `outcome`. Where `sessionId` names a work-log row of this issue
and an `outcome` is given, that row's `outcome` and `reason` are stamped in the same save as the
event, and the event's own payload carries the session id too; a `sessionId` naming no row, or
given with no `outcome`, stamps nothing and is never refused for it. Naming no `sessionId` at all,
with an `outcome` still given, stamps that one row instead when exactly one of the issue's
work-log rows posted since the claim was taken has no `outcome` yet; none, or more than one,
stamps nothing, the same as before. Two more query keys name the
runner failure the increment ended on: `failure`, one of `forge`, `signing`, `agent-signed-out`,
`agent-not-starting`, `board-paused` or `install`, and `failureWhy`, what the tool said (cut to 200
characters). Both are read only alongside a token and an `outcome`; a kind the board does not know
is dropped without a `400`, and the release goes through with no failure written. A valid one adds
`failure` and `failureWhy` to the `claim_released` payload, and links the releasing key's open
failure row of that kind at the claim's checkout to the issue, once per row and issue. A `dropped` release whose
claim spent nothing - at least one work-log row reached the board since the
claim was taken, and every such row has zero tokens and `isError` true - is
written with the outcome the runner sent plus `spentNothing: true`, and
`letGo` neither counts it nor stops at it. `abandoned` is what a
starting loop sends for the claim its dead predecessor left (a crash, a closed
window): it is skipped over by `letGo`, neither counted nor resetting the
count. `unstarted` is what a runner sends when the session's agent never started
(no stream event before the process ended): skipped over the same way. `usage-limited` is what a runner would send when its account ran out of usage: also skipped over by `letGo`, like `unstarted`, and it does not count toward the three-in-a-row pause. Releasing a claim that
holds nothing, or releasing twice, is a `204` that writes nothing either
way.

**The one narrowing.** A tokenless `DELETE` is the operator's own clobber -
clearing another runner's claim by hand - and it refuses a program caller
outright even though the route itself is key-open: an agent that could take
a ticket off another agent mid-increment is the exact failure the claim
exists to prevent, reintroduced through its own back door. A runner lets go
of its own lease by presenting the token it was given, which every honest
runner has. This is deliberately not on the person-only list in
[Who may call what](#who-may-call-what) below - the attribute itself does
not narrow the route, the action body does.

### Checks, pull requests and landing

| Method | Path | What it does |
|---|---|---|
| POST | `/issues/{key}/verdicts` | Records a check session's pass/fail about the issue, under its live claim |
| PUT | `/issues/{key}/merge-check` | Replaces the stored verdict for the issue's branch against one repository's trunk, and whether its diff changes `.hatch/playbooks.yaml` or `.hatch/dependencies.json` - either holds the merge train for a person, see [the merge train](review-pull-requests-and-the-merge-train#the-merge-train) |
| PUT | `/issues/{key}/build-check` | Replaces the stored verdict for the build on the tip of the issue's branch in one repository |
| PUT | `/issues/{key}/pull-request-state` | Replaces the stored mergeability, review decision and head sha for the issue's recorded pull request |
| PUT | `/issues/{key}/brought-current` | Marks the issue as the one the train last brought current, and at which trunk sha; also records the project's [merge train act](#projects) |
| GET | `/trunk-builds` | Every repository trunk's stored build verdict |
| PUT | `/trunk-builds` | Replaces the verdict for one repository's trunk |
| POST | `/trunk-builds/{id}/bug` | Files the bug the attention panel's *File a bug* button asks for, from a failing trunk - or, for a key, names a pre-approved issue already in flight that can carry the fix, and files nothing |

All seven are a key's. None of this group has a `GET` beside the issue
routes - a verdict, a merge check and a build check all ride an `IssueDto`/
`ReviewCheckDto`, which is where every client needs them, rather than a
second route to keep in step. `verdicts` is the one route here that is a
session's and not a poll's: it names no remote, is matched to the issue's
live claim token, and only takes effect once `/work/{key}/verdict` is called
with that same token - a check session records what it found, and the loop
decides what to do about it. The other six are what a runner's poll writes
with no session at all, the same background process
[letting the loop merge for you](letting-the-loop-merge-for-you) describes
driving the merge train from: a merge check and a build check are facts
about two refs on origin any runner computes the same way, a pull-request
state is what the forge itself already says, a brought-current mark is the
train saying which row it just updated, and a trunk build is nobody's
issue, so its one route answers to no claim and no column at all.
A `PUT` to `/trunk-builds` naming a repository only a project outside the
caller's scope binds answers as one nobody binds does, and stores nothing.
`/trunk-builds/{id}/bug` is the one write in this group a person can also
take, from the attention panel's own button. The body is optional, and a
person may choose three fields in it: `preApproval` (`inherit`, `none`, `express` or
`preapproved`), `priority`, and `statusId`, the column the bug is born in.
A named `none` is a real level that stops the walk; absent means `inherit`.
`express` is the older spelling of `preApproval`, still accepted: it means
`express` when true and `inherit` when false, and only where `preApproval` is
absent - where both are sent, `preApproval` wins. `preapproved` takes an owner
or approver of the project that binds the trunk, and a person who is neither
gets the same 403 `POST /issues` gives, with nothing filed; a level that is
not one of the three is a 400. A key filing one gets none of the fields - they
come off the project's own auto-heal settings, and only where a project has
turned auto-filing on.

**A key's call elects first.** Where a pre-approved issue in the same project can carry the fix - in review with a conflict or a failed build, or in a code column, with no open question, no person assigned and no hold - the route files no bug. It names that issue on the trunk build (`fixIssueKey`), comments on it once, writes a `trunk_fix_changed` event with `why` `elected`, and answers the issue with `trunkFixWhy` set to `elected`. Otherwise it files as above and answers the bug with `trunkFixWhy` `filed`. `trunkFixWhy` is last on `IssueDto`, is set by this route alone, and is null on every other read; a runner built before it ignores the field, and one reading a board older than it takes null as `filed`. A person's call never elects, and neither does a project that lands on the trunk. A key against a project with auto-filing off is refused first, as above.

The bug's text, which names the repository, the sha and the failing checks, is the board's own: it is stored as the bug's Specification, names no writer, and leaves the description empty.

**The issue fixing a trunk.** A trunk build names the issue fixing it - the bug this route files - and `GET /trunk-builds` reads it as `fixIssueKey`; `bugIssueKey` answers the same key, for a runner built before the rename. It also reads `outageChecks`: every check name failed since the trunk began failing, sorted, and null while it is not failing, and `failingSince`: when the trunk began failing, null while it is not. A `passed` verdict lets the issue go and clears the checks, keeping them with the sha that passed and when as the outage that ended - what a branch that failed only as the trunk did is judged against, until the next outage's pass replaces it; so does the issue moving to a deferred column, and so does a `failed` verdict for a sha first heard after the issue reached a terminal column. A `pending` verdict never does, so a merged fix stays named while the sha after it is still building. Each change writes a `trunk_fix_changed` event on the issue named and on the issue let go, as `Hatch` where a verdict let it go. The issue itself reads `trunkFix` (null where no trunk build names it, else `[{ canonical, trunk, sha, since, checks }]`) on `GET /issues/{key}` and on its card.

**Ticking the fix.** `PUT /issues/{key}/trunk-fix` takes a bool, `{ "on": true }` (`TrunkFixRequest(On)`), and answers the issue read. A person's call, and a key is 403'd with the wall on or off: `naming the issue that fixes the trunk is a person's call, not an agent's`. `on: true` names the issue as the fix for every failing trunk of its project's repositories, and for no other project's; an issue that held the name loses it. It is `409`, writing nothing, with a sentence, for an epic or an ambition (`no session writes code on one`), for a `work` ticket with a child, visible to the caller or not (`HA-1 has children, and no session writes code on it`), for an issue in a finished or deferred column, and where no trunk of the project is failing - checked in that order. `on: false` lets go of every trunk the issue fixes, and is never refused: a finished issue can be let go. Ticking what already holds, or clearing what is not named, writes nothing. Each change writes a `trunk_fix_changed` event on the issue named and on the issue let go, with `why` `ticked` on the issue named, `replaced` on the issue that lost the name to a tick, and `unticked` on a clear. `GET /issues/{key}` also reads `failingTrunks`: every failing trunk of the issue's project, whoever fixes it, as `[{ canonical, trunk, sha, since, checks }]`, null where none fails. The batch reads, a card among them, do not carry it.

**Refusals worth naming.** `verdicts` 400s a verdict that is not `pass`/
`fail`, and refuses where the issue holds no live check-playbook claim.
`merge-check`/`build-check`/`pull-request-state`/`trunk-builds` 400 an
unparseable remote, verdict, merge state or review decision, and (for a
`failed` or `pending` build or trunk verdict) a missing list of failing
checks. `pull-request-state` 409s when no pull request is recorded on the
issue, or when the given url is not the one recorded. `brought-current` 409s
where the issue's column does not merge pull requests. A verdict, build or
merge check that repeats what is already stored refreshes the shas, the
runner and the time, and writes no event - a poll that looks every interval
leaves one entry, not a hundred.

A `none` merge check may carry `branch` and `branchSha`: the branch a runner found on origin that is already in the trunk. Without them it means origin has no branch for the issue. `ambiguous` carries neither. A board that predates this drops both on a `none`.

### Playbooks

| Method | Path | Who | What it does |
|---|---|---|---|
| GET | `/playbooks` | key | Every row, in board order |
| POST | `/playbooks` | **person, at the browser** | Creates one |
| PATCH | `/playbooks/{id}` | **person, at the browser** | Edits one |
| DELETE | `/playbooks/{id}` | **person, at the browser** | Deletes one |
| GET | `/playbook-files` | key | Every stored verdict of what a repository's trunk actually carries at `.hatch/playbooks.yaml` |
| PUT | `/playbook-files` | key | Replaces the stored row for one repository's trunk, from a runner's poll of the file |

**A key may read a playbook and may not write one, and the refusal is
deliberate.** An agent that could widen its own prompt, or raise its own
model or effort, has no fixed point to settle at, and the failure that
follows is unbounded spend rather than a wrong answer - the same shape of
loop the claim's tokenless `DELETE` above and a runner's own `--max-spend`
are cut to prevent. Reading stays open because an agent has to be told what
it was dispatched with.

Person here means a person at the browser specifically: with the wall off
these three, and `PATCH /issues/{key}/playbook` and `PATCH /issues/{key}/picks`, also refuse a call with no
key and no `Sec-Fetch-Mode` header, so a bare `curl` or `hatch api` call is
refused the same as a key.

The picks route is the one of these a key may reach. A project's
`keysPickModels` is on by default, and an owner can turn it off. While it is on,
a key may set a pick where there is none or lower one, on this route and on
`POST /issues`. It can never raise or clear one.

`/playbook-files` is not that same edge, despite sitting beside it: it is
not the matrix above, it is a cache of what a runner's poll actually found
on disk at a repository-sourced project's trunk - a fact a key reports about
a file, not an edit to Hatch's own instructions - so both its `GET` and its
`PUT` stay key-open. Check each verb against its own attribute rather than
assume the group is uniform.

Each row in a `PlaybookFileDto` carries the same read-only `UnreachableReason`
a `PlaybookDto` does, derived from the live board on every `GET` and never
stored, so a column reorder changes it with no new `PUT`. A file carrying such a
row is still stored `parsed`, and the `PUT` response carries the sentence on
that row.

`PlaybookDto` carries the transition (`FromStatusId`/`FromStatusName`,
`ToStatusId`/`ToStatusName`), `Types`, `Shape`, the effective `Prompt`
beside the row's own `DefaultPrompt`, `Model`, `LocalModel` (the Ollama id a move runs on when it runs locally; null means the row never runs locally; `POST`/`PATCH` take it as a string, null leaving it alone on patch and blank clearing it, and an alias or another agent's id is a `400` - carried in a runner's work answer beside `Model`, and read by dispatch for a ticket that requires its local model), `Effort`, an optional `Budget`
(millions of tokens), `BriefLimit` (characters), `QuietLimitSeconds` (seconds a
claim may go without a word; null inherits the server's quiet lapse) and
`MaxRunSeconds` (seconds a session may run before it is cut off; null means no
limit - stored, not yet read), `DeniedTools`, `IsCheck`, `AnswersQuestions` (a row a session runs on to answer one question; the match never returns it, and a row is never also a check, a row that works out changes, a row that shapes an ambition, a row that designs or a row that splits - a `POST` or `PATCH` that would make it more than one is a `400`),
`WorksOutChanges` (a row a session runs on to work out what a change to an ambition does to its epics in flight; the match never returns it, and a row is never also a check, a row that answers questions, a row that shapes an ambition, a row that designs or a row that splits - a `POST` or `PATCH` that would make it more than one is a `400`),
`ShapesAmbition` (a row a session runs on to shape a draft ambition - its title, Specification and capabilities; the match never returns it, and a row is never also a check, a row that answers questions, a row that works out changes, a row that designs or a row that splits - a `POST` or `PATCH` that would make it more than one is a `400`; a file on a project's trunk cannot set it),
`Designs` (a row a session runs on to design a ticket before it is broken down - flows, pictures and a direction written into its Specification; the match never returns it, and a row is never also a check, a row that answers questions, a row that works out changes, a row that shapes an ambition or a row that splits - a `POST` or `PATCH` that would make it more than one is a `400`; a file on a project's trunk cannot set it),
`Splits` (a row a session runs on to split a ticket in two - what stays, and what is parked until an answer comes; the match never returns it, the board reads neither of its columns, so `UnreachableReason` is always null on it, and a row is never also a check, a row that answers questions, a row that works out changes, a row that shapes an ambition or a row that designs - a `POST` or `PATCH` that would make it more than one is a `400`; a file on a project's trunk cannot set it),
`Source` - `"board"` or `"project"`, by whether `ProjectId` names one - and
`UnreachableReason`.
`UnreachableReason` is read-only and null wherever the dispatcher could pick
the row; otherwise it is one sentence saying that a dispatch from the row's
from-column goes to another column, or nowhere. A row from the implementation
column to itself whose `Types` cover ambitions can be picked, and a row that
answers questions or works out changes can be picked nowhere else; its sentence
says so. It is derived from the live
board on every read and never stored, so a column reorder changes it with no
write to the row, and a proposal's `after` carries it too, judged against the
row as the proposal would leave it. Saving such a row is not refused.
The create and patch bodies share that shape with the three-state convention
every optional field in Hatch takes: absent leaves a field alone (patch) or
takes its default (create), `""` clears it, a value sets it.

**Refusals worth naming.** Create and patch 400 a column that does not
exist, a transition that goes nowhere - unless it is the review column
naming itself, which is the one review playbook a board may have - a
duplicate of a row already filed for that transition, those types, that
shape and that project, an unknown model or effort, and a project that reads
its playbooks from its own repository rather than from rows here at all.
`playbook-files`' `PUT` 400s an empty remote, trunk, sha or runner, or
content over the stored cap, and writes no event - there is no issue to
write one on, and no question, since a bad playbooks file is this row's own
state rather than a stall.
A `PUT` naming a repository only a project outside the caller's scope
binds answers as one nobody binds does, and stores nothing.

### Local models

| Method | Path | Who | What it does |
|---|---|---|---|
| GET | `/local-models` | key | Every row, in creation order |
| POST | `/local-models` | **person, at the browser** | Adds one |
| DELETE | `/local-models/{id}` | **person, at the browser** | Removes one |

The board-wide table of Ollama models: an id, its context length and its
memory footprint. Guarded the same way playbooks are, and for the same
reason - reading is open to a key because a runner's own heartbeat has to
know the table to be told which ids fit its own machine; writing is a
person's alone, at the browser, with the same `Sec-Fetch-Mode` check the
three playbook writes make.

`LocalModelDto` carries `Id`, `OllamaId`, `ContextLengthTokens`,
`MemoryFootprintBytes`, `CreatedBy` and `CreatedAt`. `POST` takes
`LocalModelCreateRequest` (`OllamaId`, `ContextLengthTokens`,
`MemoryFootprintBytes`); a context length or a memory footprint that is not
a positive number is `400`, an id that is not an Ollama id - an alias or
another agent's pinned id - is `400`, and a duplicate id is `409`. `DELETE`
is `404` for an id nothing holds.

`GET /runners` and a heartbeat's own `RunnerInstructionDto` each carry
`hold`: the `OllamaId` of every row that fits that runner's own machine, in
the table's own order. Empty unless the runner's agent is `ollama` and it
has reported accelerator memory; a row holds when its own footprint is no
larger than the memory reported and the runner does not refuse it. See
"Runners and settings" below for where it sits on `RunnerDto`.

### Dependency files

| Method | Path | Who | What it does |
|---|---|---|---|
| GET | `/dependency-files` | key | Every stored verdict of what a repository's trunk actually carries at `.hatch/dependencies.json` |
| PUT | `/dependency-files` | key | Replaces the stored row for one repository's trunk, from a runner's poll of the file |

`/dependency-files` is not that same edge the playbook matrix above draws:
it is not the matrix, it is a cache of what a runner's poll actually found
on disk at a repository-sourced project's trunk - a fact a key reports about
a file, not an edit to Hatch's own instructions - so both its `GET` and its
`PUT` stay key-open, the same reasoning `/playbook-files` takes. What the file
says is in [the runner](the-runner#what-a-repository-needs).
A `PUT` naming a repository only a project outside the caller's scope
binds answers as one nobody binds does, and stores nothing.

`DependencyFileDto` carries `Remote`, `Canonical`, `Trunk`, `Sha`, `State`
(`parsed`, `invalid` or `absent`), `Hash` (the stored content's SHA-256),
`Entries` (each a resolved `Id`, current `Label` and optional `Version`,
from `DependencyDeclaration.Parse`), `Problem`, `LastGoodSha`/`LastGoodHash`,
`Url`, `CheckedAt`, `Runner` and `CheckedBy`.

**Refusals worth naming.** `PUT` 400s an empty remote, trunk, sha or runner,
non-base64 or non-UTF-8 content, or content over the stored cap, and writes
no event - there is no issue to write one on, and no question, since a bad
dependencies file is this row's own state rather than a stall. An unknown
dependency id is not one of these refusals: `DependencyDeclaration.Parse`
folds it into the same `Problem` any other shape failure produces, so it
reaches the stored row as `state: invalid`, not a 400.

### Changelog files

| Method | Path | Who | What it does |
|---|---|---|---|
| GET | `/changelog-files` | key | Every stored verdict of what a repository's trunk carries at `.hatch/changelog.yml`, the path itself, and the canonical remotes some project currently elects for a changelog |
| PUT | `/changelog-files` | key | Judges the bytes a runner read off one repository's trunk against the board's own file, stores the verdict, and files a task where the file is behind or absent |

`PUT` takes `{ remote, trunk, sha, content?, url?, runner }`, `content` the
blob's exact bytes, base64-encoded and absent for a trunk with nothing at the
path. The board compares those bytes with the file it would write itself
([the changelog file](the-runner#the-changelog-file)) and trusts no verdict from
the caller; like `/dependency-files`, it is a fact a key reports about a file,
so both routes stay key-open.

`GET` answers `Path`, `Elected` (the canonicals some project elects),
`Files` (ordered by canonical then trunk) and `ElectedRemotes`: of the
`remote` query values the caller sent (repeatable), the ones whose repository
is elected, spelled as sent. A runner holds its origin as its checkout spells
it and canonicalises nothing, so this is how it learns which checkouts to
read.

`ChangelogFileDto` carries `Remote`, `Canonical`, `Trunk`, `Sha`, `State`
(`current`, `behind`, `absent` or `foreign`), `Hash` (the bytes' SHA-256, null
for `absent`), `Behind` (for `behind`, the count of entries the file lacks,
holds differently, or holds that the board no longer does), `Problem` (for
`foreign`, the sentence naming the sha and saying to move or remove the file),
`Url`, `CheckedAt`, `Runner` and `CheckedBy`.

**Refusals worth naming.** `PUT` 400s an empty remote, trunk, sha or runner,
non-base64 content, or content over 2 MB, and `404`s a remote no project
elects for a changelog, naming the Projects page. It writes no event and asks
no question. Where the stored state is `behind` or `absent` and no recorded
changelog task for that canonical is open in any column, a deferred one
included, it files one task, from the newest entry the file lacks; a `foreign`
file files none. A task that has waited an hour left of the column where code
gets written, never started and never deferred, no longer counts as open here,
and the new task is filed from the newest entry with no open task of its own.

### Playbook proposals

| Method | Path | Who | What it does |
|---|---|---|---|
| GET | `/playbook-proposals` | key | The queue for one state, oldest first - pending by default, or `?state=approved`, `rejected` or `all` |
| GET | `/playbook-proposals/{id}` | key | One proposal, with every change it carries |
| POST | `/playbook-proposals` | key | Files a proposal - a reason, an optional issue, and one or more changes - and changes nothing live |
| POST | `/playbook-proposals/reject-all` | **person, at the browser** | Marks every row named in `{ proposalIds }` rejected, naming an issue's events; `409` naming the reload where that set is not exactly what is pending |
| POST | `/playbook-proposals/approve-all` | **person, at the browser** | Applies every row named in `{ proposalIds }` in one transaction; `409` naming the reload, the out-of-date change, or the live-board refusal, applying nothing |

A session that found a playbook's prompt, model, effort or shape wrong can propose a fix without being handed the write a key is refused on `/playbooks` - the body is `{ reason, issueKey?, changes: [{ playbookId, ...PATCH's fields }] }`, each change naming a playbook and at least one field `PATCH /playbooks/{id}` takes - and the change sits for a person to decide on the Playbooks page, not anything live. Each `PlaybookProposalChangeDto` carries `before` and `after` as full `PlaybookDto`s, `changedFields` (the fixed vocabulary `fromStatusId, toStatusId, types, shape, prompt, model, localModel, effort, budget, briefLimit, deniedTools, isCheck, answersQuestions, worksOutChanges, shapesAmbition, designs, projectId` - `quietLimitSeconds` and `maxRunSeconds` are not in it), and `outOfDate`/`outOfDateReason` for whether the playbook has since been edited or deleted. `POST` 400s a blank reason, an empty `changes` list, a change naming no field, the same sentences `PATCH /playbooks/{id}` gives against the live board, and a change naming a project that reads its playbooks from its own repository rather than from rows here at all; a playbook already named by a pending proposal refuses a second, naming it - one pending change per row at a time. An `issueKey` naming no issue is `404`. A named issue gets a `playbook_proposed` event.

### Runners and settings

| Method | Path | Who | What it does |
|---|---|---|---|
| GET | `/runners` | key | Every runner the caller may see - one entry per visible key, revoked included, plus one per visible heartbeat no key claims - most recently heard from first; `?live=true` keeps only the entries actually answering lately, and `?live=true&quiet=true` also keeps a runner whose loop is not live while its key, not revoked, has called within the runner-gone bound (a key past the bound, a revoked key and a heartbeat no key claims are not kept; `quiet` does nothing without `live`, and a board built before it ignores it) - what `hatch runners --json` reads, while the Runners page asks `?ended=false` alone and reads the one runner picked through `GET /runners/{name}`; `?ended=false` leaves every session that is not live - ended, or not heard from inside its runner's gone bound - out of each entry's `sessions`, and changes nothing else: the entries, their order, `lastSeenAt`, liveness, claim and usage still read every session; the board asks `?live=true&ended=false`, the plain `hatch runners` list asks `?live=true&quiet=true&ended=false`, without it every session is listed, and a board built before it ignores it; carries `lastSeenAt`, the loop's own last word - the newest of its heartbeat row and every session's last beat, ended sessions included, and **null** for a key that never beat and never had a session, which reads as gone - and `lastUsedAt`, when the key itself last called the board, which is the key's use and not the loop's beat: a key still reading `/work/review` or reporting a merge moves `lastUsedAt` and never `lastSeenAt`; carries `agentDownUntil`, `agentDownKind` and `agentDownLine` beside `exhaustedUntil`; carries `launcherVersion`, the version of the launcher that started the loop (absent for a loop with no launcher), and `launcherBehind`, true when that version is lower than the launcher version of the board's own build - the board makes the comparison, and a session carries the raw `launcherVersion` only; carries `mergeIntervalSeconds`, the seconds the loop waits between looks at the merge trains, as its last loop beat said (null where none has) - on a runner with no row of its own, its newest live loop session's, and on each entry of `sessions`; carries `preferred`, whether the runner is marked to take work before unmarked runners, `false` for a key that never ran and for a heartbeat row with no key; carries `signing` (`off`, `works` or `fails`) and, beside `fails`, `signingWhy`, whether the runner's commits are signed and what git said - read off its live loop sessions and folded to the worst, `fails` then `off` then `works`, so a runner serving several checkouts reads as its worst; both absent for a runner that never said, and `signingWhy` is one line of at most 200 characters with any key masked; carries `forge` (`works`, `fails` or `limited`) and, beside `fails`, `forgeWhy`, whether the runner can sign in to its forge and what the forge said - read off its live loop sessions and folded to the worst, `fails`, then `limited`, then `works`, null for a runner that never said, and `forgeWhy` is one line of at most 200 characters; beside `limited` it carries `forgeUntil`, the latest time among its loops that the forge lifts the limit, and a limit whose time has passed reads as no word at all; each session carries its own `forge`, `forgeWhy` and `forgeUntil`; carries `failures`, the runner's current failures `[{ kind, where, why, beganAt, lastReportedAt, endedAt }]` newest began first - its open rows at a checkout a live loop session is at, `[]` for a runner gone quiet or that never failed, with `where` null for a checkout nobody named, `kind` one of `forge`, `signing`, `agent-signed-out`, `agent-not-starting`, `board-paused` or `install`, and `endedAt` always null here; carries `actedOn`, the trains the runner is the last to have acted on `[{ project, act, issueKey, at }]` - read off each project's stored act, `act` one of `merged`, `brought-current`, `pushed-back`, `opened-pull-request` or `landed`, `issueKey` null where the ticket no longer resolves - beside `drives` and never replacing it, `[]` for a runner that has acted on none and limited to the projects the caller can see; each session carries `passes` and `passesWhy`, what its last beat said about taking a pass of the board's part, both null where it never said |
| GET | `/runners/{name}` | key | One visible runner by its name, carrying `restarts` - `[{ project, sequence }]`, the merge-train restarts of projects it holds a checkout for that it has not yet said it heard, null where none -  with every session it has had, ended ones included - what the Runners page reads for the runner picked - or `404` for a name nothing has ever used or this caller may not see; writes nothing - a session gone quiet reads as ended, at the moment it went quiet, without the read stamping it, which the next `GET /runners` or the key's own next heartbeat does |
| GET | `/runners/{name}/states` | key | The states one visible runner was in over a range, as stretches `[{ state, kind, from, to, until, window }]`, oldest first; `?from=` and `?to=` are instants (a bare date is that day's midnight UTC) and default to the 24 hours ending now, with no cap on a longer range; a stretch is kept when it overlaps the range and is not clipped to it, so the one already open at `from` starts where it began and the one still standing has a null `to`; `state` is `running`, `paused`, `stopping`, `exhausted`, `agent-down` or `gone` and `kind` is null except on `agent-down`; `until` and `window` are set on `exhausted` only - when the account was due back, and which usage window ran out, `session`, `weekly`, or null where an older loop sent none - and are null on every other stretch and on an exhausted one written before they were kept; a runner with no record answers `[]`; `400` for a bound that is not an instant or a range that ends before it begins, `404` as for `GET /runners/{name}`; writes nothing - what the clock has ended since the last row (an exhausted stretch that ran out) is added in memory |
| GET | `/runners/{name}/failures` | key | What one visible runner cannot do and could not do earlier, `{ current, earlier }`, each a list of `{ kind, where, why, beganAt, lastReportedAt, endedAt, tickets }`, where `tickets` is the keys of the issues a release linked to the row, newest first, at most twenty, empty for none and absent from a board built before it; `current` is the key's open rows at a checkout the runner is being heard from at, newest began first, with `endedAt` null; `earlier` is the key's ended rows, newest ended first, at most fifty; an open row of a runner that has gone quiet is in neither, and its next heartbeat settles it; a name with no key answers two empty lists; `404` as for `GET /runners/{name}`; writes nothing |
| POST | `/runners/{name}` | key | A runner's own heartbeat: what it is (including the `models` it can run and the dependencies it `has`), and what the board would like it to do next; writes a heartbeat row regardless of whether the call carries a key; `agentDown`, `agentDownUntil`, `agentDownKind` and `agentDownLine` carry the agent's own pause the same tri-state way as `exhausted`; a pause the board wrote (`agentDownKind` `board-paused`) is left whole while it lasts; `usageSource` and `usageProbeOff` say where the usage reading came from and why its probe is off, and travel together: a beat that names a `usageSource` sets both (a null `usageProbeOff` clears a stored reason), and a beat without one leaves both as they were, with or without a reading; `rid` names the platform the build was published for (`win-x64`, `osx-arm64`, `osx-x64` or `linux-x64`) and is never stored; the answer's `boardBuild` names the board's own build when it differs from the beat's `revision`, and is absent otherwise; takes `mergeIntervalSeconds` as the session route does - a loop beat's value is stored on the runner's row, an absent one leaves the stored value alone, and a `once` beat never writes it; keeps no failure rows - `POST /runners/sessions` does; ignores `passes` and `passesWhy`, and never answers `part` |
| POST | `/runners/sessions` | key | The session-level heartbeat: the bearer key alone, never a name; the CLI's heartbeat goes here now, and `POST /runners/{name}` above is the legacy route for a genuinely keyless beat (wall off, no key at all); takes the same `agentDown` fields, and leaves a `board-paused` pause alone the same way, and takes `usageSource`/`usageProbeOff` on the same pairing rule; takes `rid` and answers `boardBuild` exactly as `POST /runners/{name}` does; while that pause is ahead of now the answer's `state` is `paused` (a stored `stopping` stays `stopping`), and the stored state is left as it was, so the page does not read it as a person's pause; takes `launcherVersion`, the version of the launcher the loop was started by, on every beat of a loop under one and none otherwise - a beat that omits it leaves the stored value alone, a fresh `loop` beat that omits it clears it, and a board built before the field ignores it; takes `signing` (`off`, `works` or `fails`) and `signingWhy`, whether the loop's commits are signed and, beside `fails`, the first line of what git said (cut to 200 characters), on every beat of a loop and none on a `once` beat - sent, the pair replaces the session's stored answer (a word the board does not know is stored as no answer and the beat is still accepted, and a word other than `fails` drops the reason), absent leaves it alone, and a board built before the fields ignores them; takes `mergeIntervalSeconds`, the seconds the loop waits between looks at the merge trains (`--merge-interval`), on every beat of a loop and never written by a `once` beat - sent, it replaces the session's stored value, absent (an older CLI) leaves it alone, and a board built before the field ignores it; the legacy `POST /runners/{name}` above ignores `launcherVersion` and `signing`/`signingWhy`, but not the interval; takes `forge` (`works`, `fails` or `limited`) and `forgeWhy`, whether the loop can sign in to its forge and, beside `fails`, the first line of what the forge said (cut to 200 characters), and `forgeUntil`, the time a `limited` forge lifts its limit (a `limited` with no time, or one not after now, is stored as no answer; it opens no runner failure and ends a standing forge failure), stored on the same terms as `signing` - sent, the pair replaces the session's stored answer (a word the board does not know is stored as no answer and the beat is still accepted, and `works` drops the reason), absent leaves it alone, and the legacy route ignores these two as well; takes `install`, the dependency id this beat checked (e.g. `dotnet`), and `installWhy`, the tool's last line - present with `installWhy` null or empty means this beat found the tool present or just installed it, present with `installWhy` set means it still fails, and absent leaves a stored row alone, on the same terms as `forge`/`forgeWhy` otherwise; a `loop` beat also keeps the runner's failure rows (see `GET /runners/{name}/failures`): a failing `forge`, `signing`, `install`, `agentDownKind` of `signed-out` or `not-starting`, or a standing board pause opens a row, a later beat that says it still fails refreshes it, one that says it does not ends it, and a beat that sends none of that fact leaves it - the agent facts are left alone while a board pause stands, and a `once` beat touches no row; takes `conversations` (a boolean) and `conversationsWhy`, whether the session can hold a conversation and, beside `false`, the first line of why not (cut to 200 characters) - sent, the pair replaces the session's stored answer (a reason beside `true` is dropped), absent leaves it alone, and a board built before the fields ignores them; `POST /conversations` reads it off the runner's live sessions; takes `takeovers` (a boolean), whether the loop can stand down for a takeover, whether or not it holds conversations - absent leaves the stored answer alone; takes `passes` (a boolean) and `passesWhy`, whether the session can take a pass of the board's part and, beside `false`, the first line of why not (cut to 200 characters), stored on the same terms as `conversations`; answers `part: true` to the key that is the part's runner (see `GET /parts/board`), and leaves `part` null for every other key and while the part is off |
| POST | `/runners/sessions/{id}/end` | key | Ends one of the calling key's own sessions - a loop leaving, so a fresh loop in the same checkout is not refused for it; `204` whether or not it was already ended, `404` for an id that is not this key's |
| POST | `/runners` | **person** | Mints a runner - a key and its config - and answers it with its `secret`, shown once and sent `no-store`; `409` for a name already held, `400` for `names` or `suggest-name`; the owner defaults to the caller, and a key is refused; with the wall up, a user may name only themselves as `ownerPersonId` - anybody else, known or not, is a `403` with `only an admin may create a runner for somebody else`, and nothing is written - while an admin may name any person; with the wall off the owner rule is not read |
| GET | `/runners/suggest-name` | **person** | A cast-list name no key (revoked included) and no heartbeat holds, as a bare string |
| PATCH | `/runners/{name}` | **person** | Sets its state, under, max-runs, max-spend, max-tokens, max-tokens-per-hour, until, tags, and `statusMode`/`statusIds` (the column rule) - `statusMode` is `all`, `except` or `only`; the two take each other or neither, `400` otherwise; `400` for a mode none of the three names, or an id no column has; `all` keeps the ids `[]` regardless of what was sent; a name with no key is `400`, since the rule has nowhere to live; `preferred` marks the runner to take work before unmarked runners - absent leaves it as it was, `true` or `false` sets it, a key is `403` (and so is a person who neither owns the runner nor is an admin), and a name with no key is `400`, since the flag has nowhere to live |
| PUT | `/runners/{name}/refused-models` | key, own row, or person | Replaces the whole list of models this key refuses to run; `400` for an absent `models`, a blank entry, or one of a different agent than it reports; `404` for a name no key answers to, `409` for a revoked key |
| PUT | `/runners/{name}/conversations` | **person: own runner** | Switches conversations off or back on for one runner, `{ "on": false }`, and answers the runner. The owner alone: anybody else, an admin included, is `403`, and so is a key; with the wall off, anyone. `404` for a name no key answers to, `409` for a revoked key, `400` for an absent `on`. Switching off ends every queued turn on the runner's conversations as `failed`, with an `error` line, `conversations are switched off for this runner`; a turn a runner already has finishes. `GET /runners` answers each runner with `conversationsOff` and `canSwitchConversations`, true where the caller may press the switch |
| DELETE | `/runners/{name}/takeover` | **person: own runner, or admin** | Gives back the machine a conversation holds on this runner, as the conversation's own `DELETE` does, and stops the open turn. `404` for a runner the caller cannot see, one they neither own nor administer, and a key (the role gate refuses a key first); `409` `no takeover is open`; `400` for an unusable name; `204` otherwise, and again while it is `returning`. With the wall off, anyone but a key |
| POST | `/runners/{name}/revoke` | **person: own runner, or admin** | Stops the runner's key working, by the runner's name; the runner stays listed and a second revoke changes nothing; a user gets `403` on a runner that belongs to someone else, with a sentence naming the owner (`only <name>, or an admin, may control <runner>`), and on a runner that belongs to nobody; `404` for a name no key answers to |
| POST | `/runners/{name}/rotate` | **person: own runner, or admin** | Replaces the runner's secret: the old one is refused from the next call; answers the runner and the new `secret` once, sent `no-store`, with `prefix` and `rotatedAt` updated; name, owner, config, sessions and attribution carry over; a user gets `403` on a runner that belongs to someone else, with a sentence naming the owner (`only <name>, or an admin, may control <runner>`), and on a runner that belongs to nobody - and that comes before the `409`, so a stranger learns nothing of the key's state; `404` for a name no key answers to, `409` for a revoked key |
| PUT | `/runners/{name}/owner` | **admin** | Sets or clears (`personId: null`) whose tickets the runner's `--mine` reaches; `400` for an unknown person, `404` for a name no key answers to |
| POST | `/runners/{name}/order` | **person** | Orders this runner to work a named ticket, or to pass on its next pick |
| DELETE | `/runners/{name}/order` | **person** | Withdraws whatever standing order it holds |
| PATCH | `/runners/{name}/sessions/{id}` | **person** | Sets one session's state, by its id, without touching any sibling session under the same key |
| POST | `/runners/{name}/sessions/{id}/order` | **person** | Orders one session to work a named ticket, or to pass on its next pick |
| DELETE | `/runners/{name}/sessions/{id}/order` | **person** | Withdraws whatever order that session holds |
| DELETE | `/runners/{name}/sessions/{id}/pause` | **person** | Lifts a `board-paused` pause on one session - clears `agentDownUntil`, `agentDownKind` and `agentDownLine`, and resets the failure streak that led to it; `409` for a pause the session set on itself (`not-starting` or `signed-out`), which is the runner's own to clear; `204` and no write for a session that is not paused, or whose pause has passed |
| POST | `/runners/{name}/pause-all` | **person** | Pauses every live `loop` session under this key at once |
| POST | `/runners/{name}/stop-all` | **person** | Stops every live `loop` session under this key at once |
| GET | `/runner` | key | What platforms this image can hand out, the commit they and it were built from, and each build's `sha256` - lowercase hex of the exact bytes its download serves |
| GET | `/runner/download/{rid}` | key | One platform's `hatch` binary |
| GET | `/settings` | **person** | Hatch's own settings: the Claude subscription token, the agents' API keys, the local person's name, the site's default token caps (`defaultMaxTokens`, `defaultMaxTokensPerHour`), `canSaveSecrets`: whether a secret can be saved, which is whether `HATCH_SECRET_KEY` is set, and `secretStates`: an object keyed by `claudeSubscriptionToken`, `codexApiKey` and `xaiApiKey`, each `"unset"`, `"set"` or `"unreadable"` (stored, but this Hatch cannot open it). The three fields themselves are dots when set and readable, empty otherwise. `peckEnabled` says whether [Peck](peck#turn-it-off-and-on) is on, and is `true` where nobody has chosen. `heavyRowThreshold` is a number from 1 to 100, the percent of the five-hour session window that may be used before heavy rows wait, and is `80` where nobody has chosen |
| PUT | `/settings` | **person** | Edits them - the two default token caps, `heavyRowThreshold` and `peckEnabled`, which turns [Peck](peck#turn-it-off-and-on) on or off, only for an admin, or for anyone at the keyboard with the wall off. A secret is stored sealed under `HATCH_SECRET_KEY`. With no key set, a body carrying a secret to store is a `400` naming `HATCH_SECRET_KEY` and writes nothing, the other fields of the body with it; `""` still clears a secret, and a body with no secret in it is not refused |
| GET | `/settings/credentials/{agent}` | key | One agent's credential, unprotected, for the container runner to start it with |
| GET | `/settings/claude-token` | key | The same, kept for an older container; `credentials/claude` is its successor |
| GET | `/backup` | key | The backup folder's truth and the last attempt's: configured, path, keep-days, copies, and the last outcome |
| POST | `/backup/run` | **person** | Runs one backup attempt, capped at two minutes, and answers the same shape `GET /backup` does |
| GET | `/serving-builds` | **admin** | Which builds of Hatch are serving, and since when: `{ serving, stopped }`, each a list of `{ id, host, revision, sequence, builtAt, migrations, contractStep, startedAt, lastBeatAt, stoppedAt }`. A copy writes one row as it starts, moves `lastBeatAt` every 30 seconds and sets `stoppedAt` on a clean stop; it is `serving` while not stopped and beaten within the last two minutes, so a process that died drops out two minutes after its last beat. `serving` is newest start first; `stopped` is the copies that are not serving whose last beat was in the last seven days, newest start first, at most fifty. `migrations` is `{ context: newest migration id }` as that build's assembly carries it, not what the database has applied. `contractStep` is the newest destructive contract step (see "What migrate does" in [Upgrading](upgrading)) this build's own code carries, or null for none. `revision`, `sequence` and `builtAt` are null for a build from source. Rows older than thirty days are pruned daily. Sent `no-store`. `403 not_admin` for a person who is not an admin, `403 key_not_accepted` for a key; with the wall off the local person may. The migrate step writes no row |
| GET | `/me` | key | Who, or what, is calling - a browser or a key or a runner - for the nav strip |
| PUT | `/me/home` | **person** | Sets the caller's own home screen, `board`, `ambitions` or `readiness`, and answers the fresh `/me` |
| GET | `/me/readiness-views` | **person** | The caller's own saved views of the [Steer](readiness#steer) list: `{ views: [{ id, name, query }], opens }`, the views in the order they were saved. `query` is the query string of `GET /readiness/areas` with no leading `?`; `opens` is the view the list opens with, `saved:<id>`, `built:<slug>` or null. `403` with a sentence for a key, a keyless runner and nobody signed in, on every one of these five routes and before anything is read |
| POST | `/me/readiness-views` | **person** | Saves a view, `{ "name": "Stuck", "query": "filter=climbing&order=level&desc=true" }`, and answers the list. The name is trimmed, 1 to 60 characters, and unique for the person in any case (`409`). `query` holds only `filter` (repeated), `used`, `search`, `order` and `desc` - no page and no scope - each as `GET /readiness/areas` takes it, so `much-used-at-rest` needs `used`; absent or empty narrows nothing. It is stored normalised: keys in that order, `filter` values lower-cased, sorted and said once, `order` lower-cased, `desc` only where `true`, no empty value, at most 2000 characters. Anything else is a `400` with a sentence, and so is a 51st view |
| PATCH | `/me/readiness-views/{id}` | **person** | Renames a view, changes its `query`, or both, and answers the list. A field left out, or null, stays; an empty `query` clears it. The same `400`s and `409` as the `POST`; a body naming neither is a `400`; an id that is not the caller's is a `404` |
| DELETE | `/me/readiness-views/{id}` | **person** | Removes a view and answers the list. Where `opens` names it, `opens` is cleared in the same save. An id that is not the caller's is a `404` |
| PUT | `/me/readiness-views/opens` | **person** | Sets the view the list opens with, `{ "open": "saved:<id>" }`, `{ "open": "built:<slug>" }` or `{ "open": null }` for none, and answers the list. A saved id must be one of the caller's own; a built-in view's slug is 1 to 40 of `a-z` and `-`, and only that shape is checked. Anything else is a `400` with a sentence |
| PUT | `/me/away` | **person** | Says the caller is away until a time, `{ "until": "<instant>" }`, and answers the fresh `/me`. The time must be after now and no more than 60 days ahead (exactly 60 is allowed), else `400` with a sentence naming the bound. `403` with a sentence for a key, a keyless runner and nobody signed in, checked before the body |
| DELETE | `/me/away` | **person** | Says the caller is back, and answers the fresh `/me`. Clearing when not away is not an error. The same `403`s as the `PUT` |
| PUT | `/me/clock` | **person** | Turns the caller's own Peck clock on or off with `{ "on": true }` or `{ "on": false }`, and answers the fresh `/me`. A second write of the same value changes only its time. `403` for a key, a keyless runner, nobody signed in, and while Peck is off; `400` for a body with no boolean `on` |
| GET | `/me/work-sessions/running` | **person** | `{ "session": <the running session> }`, or `{ "session": null }` when the caller is not clocked in; never `404`. A session is `{ id, startedAt, endedAt, purpose, entries, seconds, hours, tickets, focus }`, `endedAt` null while it runs, `purpose` null until somebody says what it was for, every time in UTC. `seconds` and `hours` are null while it runs; once ended, `seconds` is the session's exact length and `hours` is `seconds` rounded to the caller's own step (HA-3255), to two places. `entries` is what was written during it, oldest first (by `at`, then `id`), each `{ id, kind, at, text, todo }`; `kind` is `note`, `todo_made` or `todo_done`, and a new session has `[]`. A `todo_made` or `todo_done` line is a todo the person made or finished while clocked in (HA-3280): `text` is null, and `todo` is `{ key, title, listKey, listName }` read as the todo stands now, so a rename shows, and null where the caller is not a member of the todo's list, as when they have left it. Every route that answers a session reads it the same way (HA-3282). `todo` is null on a note. A session holds one `todo_done` line per todo; the line is written by `POST /lists/{key}/todos` and `PUT /todos/{key}/state` (and so by the queue's changes) and by no key, and is described under [lists and todos](lists-and-todos#a-todo-made-or-finished-while-clocked-in). `tickets` (HA-3285) is the board issues the purpose or a note names, each once, in order of first appearance, each `{ key, title, type, column, landed }` read as the ticket stands now. A key is any `PROJECT-123` found in the purpose or a note's text, case-insensitively, including inside a page link such as `.../issues/ha-12`; a todo's key names nothing, since it is not a board. A ticket of a board the caller may not see is one entry with an empty `key`, `title`, `type` and `column`, and `landed` false. `focus` (HA-3254) is the caller's own Focus time that falls inside the session, worked out from the time Focus already keeps against a todo: null where none of it does, else `{ seconds, todos }`. `seconds` is the total; `todos` is `{ seconds, todo }`, most seconds first (ties by the todo's key, the one named below last of a tie), `todo` being `{ key, title, listKey, listName }` as it stands now, or null for the one row holding every todo the caller can no longer see. A stretch that crosses the session's start or end counts only the part inside it, and a running session counts up to now. Focus adds nothing to `seconds` or `hours` - the two are counted apart, so the same minute is never counted twice - and nothing about Focus itself changes: opening it does not clock a person in, and clocking out does not stop it. Nothing here is stored: a session's tickets and its Focus time are both found afresh on every read. Every route that answers a session carries its entries, its seconds, its hours, its tickets and its Focus time. `403` for a key, a keyless runner, nobody signed in, and while Peck is off |
| GET | `/me/work-sessions/tickets` | **person** | `{ "month": "2026-11", "tickets": [...], "hidden": N }`: the board tickets the caller's sessions that started in the month named in a purpose or a note, a running session included, each once. Query `month` is `YYYY-MM`, and `offsetMinutes` (minutes east of UTC, default `0`) says which midnight a day begins at: the window is the month's first local midnight to the next month's, so a session starting at the first instant of the next month is out and one at the first instant of this month is in. `tickets` is in the order first named: sessions by start, then within a session the purpose, then its notes by time. Each is `{ key, title, type, column, landed, days }`, the first five as `tickets` on `running` reads them, `landed` being true for a done or deferred column. `days` is the distinct days, `YYYY-MM-DD` and oldest first, of the sessions that name it; a session's day is the day it started by `offsetMinutes`, not the time of the note. `hidden` is how many distinct tickets named that month the caller may not see; a ticket named in two sessions counts once, and none is named here, with no key, title or days. A key that names no board issue, such as an unknown one, a todo's key or `HA-012`, counts nowhere. `400` with a sentence, checked in this order: a `month` missing or not `YYYY-MM` (`2026-13`, `2026-1` and `2026-11-01` are not); an offset outside -1440 to 1440. Stores nothing. Never another person's session. Same `403` as `running` |
| GET | `/me/work-sessions` | **person** | `{ "sessions": [...], "rounding" }`: the caller's sessions that started in the days `from` to `to`, newest first, each as `running` answers one; a running session is the newest, so it is first. `rounding` is the caller's own step in force, `none`, `quarter` or `half`, even for an empty list. Query `from` and `to` are days, `2026-11-01`, both inclusive, and `offsetMinutes` (minutes east of UTC, default `0`) says which midnight a day begins at: the window is the first day's local midnight to the midnight after the last. `400` with a sentence, checked in this order: either day missing; a day that is not `YYYY-MM-DD`; the last day before the first; an offset outside -1440 to 1440; more than 366 days. Never another person's session. Same `403` as `running` |
| GET | `/me/work-sessions/month.csv` | **person** | The caller's ended sessions that started in one month, as a CSV file (HA-3290); stores nothing. Query `month` is `YYYY-MM`, `2026-11`, and `offsetMinutes` (minutes east of UTC, default `0`) says which midnight the month begins at: the window is the month's first local midnight to the next month's. The file has four columns, `Date,Time,Hours,Purpose`, and one row per ended session, oldest first (by start, then id), with no totals row. A running session is not in it, and never another person's. `Date` is `yyyy-MM-dd` and `Time` is `HH:mm`, both read at `offsetMinutes`. `Hours` is the session's hours as the other routes answer them, rounded to the caller's own step and written to at most two places (`2.5`, `2`, `0.08`). `Purpose` is the session's own purpose where it has one; otherwise the first line of each note, with one leading `#`, `-`, `*`, `+` or `1.` mark taken off, joined with `; `, then ` - ` and any ticket key the notes name that those lines do not. Todo lines and Focus are never read. It is cut at 300 characters, the last being an ellipsis, and a purpose that begins `=`, `+`, `-` or `@` gets a `'` in front so a spreadsheet does not read it as a formula, which can make the field 301 long. Empty where there is neither. Fields with a comma, quote or line break are quoted, and every record ends `\r\n`. The body starts with a UTF-8 byte-order mark, the type is `text/csv; charset=utf-8`, and the file is named `work-sessions-2026-11.csv`. `400` with a sentence, checked in this order: no month (`the month is needed - write it like 2026-11`); a month that is not exactly `YYYY-MM`, or is in a year below 1001 or above 9998 (`'2026-13' is not a month - write it like 2026-11`); an offset outside -1440 to 1440. Same `403` as `running` |
| PUT | `/me/work-sessions/rounding` | **person** | Sets the caller's own rounding step and answers `{ "step" }`. Body `{ "step" }`: `none`, `quarter` or `half`, lower case; anything else, or no body, is `400` with a sentence. Holds on every device, and a person who has never set it rounds nothing. Same `403` as `running` |
| POST | `/me/work-sessions` | **person** | Adds a whole session after the fact, with its notes, in one save, and answers `{ "session": ... }` with `201`. Body `{ id, startedAt, endedAt, purpose?, notes?, offsetMinutes? }`, each note `{ text, at? }`. `id` is a GUID the device made and becomes the session's id; a missing or all-zero `id`, or no body, is `400`. The same `id` sent again on the caller's own session answers that session with `200` and writes nothing, whatever else the body says; on another person's session it is `409`, and the sentence does not say whose. `startedAt` and `endedAt` are both required (a session with no end is made by clocking in), the start no later than the end, the end no later than Hatch's clock, and the whole at most 24 hours, else `400` with a sentence; a day in any past month or year is taken. `purpose` is tidied as `PATCH` tidies it, at most 300 characters. `notes` is at most 200; each is trimmed, blank or over 100,000 characters is `400`, and its `at` must lie from the start to the end, else `400`; with no `at` a note lands at the session's end. The session runs into none of the caller's others, else `409` naming the one it runs into; a running session counts up to now, so a session may be added beside one it does not overlap, and ends that touch do not overlap. `offsetMinutes` (minutes east of UTC, default `0`, outside -1440 to 1440 is `400`) words the other session's times in the `409` sentence in the caller's own clock, as `2026-12-05 09:00`, with no `UTC`; without it they are UTC. Nothing is written where any part is refused. Same `403` as `running` |
| POST | `/me/work-sessions/clock-in` | **person** | Starts a work session and answers `{ "session": ... }`. Body `{ "startedAt"? }`: none is now, a time ahead of Hatch's clock is taken as now. With one already running it answers that one with `200` and writes nothing, whatever `startedAt` says; two requests at once leave one running, because the database holds that rule. `400` for a start more than 24 hours back, `409` naming the session it would run into. Same `403` as `running` |
| POST | `/me/work-sessions/clock-out` | **person** | Ends the running session and answers `{ "session": ... }`. Body `{ "endedAt"? }`: none is now, and a session that has run more than 24 hours is then `409`, with a sentence asking when it ended. `endedAt` must be no earlier than the start, no later than now, and within 24 hours of the start, else `400`. `409` when nothing is running. Same `403` as `running` |
| GET | `/me/work-sessions/{id}` | **person** | One of the caller's sessions, as `{ "session": ... }` with its entries, as `running` answers it. Another person's session is `404` with `no such session`, and so is one that is not there. Same `403` as `running` |
| PATCH | `/me/work-sessions/{id}` | **person** | Changes a session's `startedAt`, `endedAt`, `purpose`, or any of them, and answers `{ "session": ... }`; other fields are ignored. A field left out, or `startedAt` or `purpose` sent as `null`, is left alone. A running session may have its start moved, and given an `endedAt` it ends; `"endedAt": null` on a running session changes nothing, and on an ended one is `400` (`a session is started again by clocking in`). The times are checked only when `startedAt` or `endedAt` is given: the session must start no later than it ends, end no later than now, run at most 24 hours and run into none of the caller's other sessions, else `400` or `409` naming the session it would run into. So a `purpose` alone is never refused on the times. When the times change, every note outside the new span moves to the nearer end of it. `purpose` has each line break (`
`, `
`, `
`, U+2028, U+2029) made a space and is trimmed; blank (`""` too) clears it; over 300 characters after that is `400`. All of it is one write, so a refusal changes nothing. Another person's session is `404`, and so is one that is not there; `400` for a body naming none of `startedAt`, `endedAt` and `purpose`. Same `403` as `running` |
| DELETE | `/me/work-sessions/{id}` | **person** | Deletes a session, running or ended, and its entries, and answers `204`. Another person's session is `404`, and so is one that is not there, and nothing is deleted. Same `403` as `running` |
| POST | `/me/work-sessions/{id}/entries` | **person** | Adds a note to the caller's session, running or ended, and answers `{ "entry": { id, kind, at, text, todo } }`, `kind` being `note` and `todo` null; a session's todo lines are written by the todo routes, never by this one. Body `{ id, text, at? }`: `id` is a GUID the device made and becomes the note's id; a missing, empty or all-zero `id`, or no body, is `400`. `text` is trimmed; blank, or longer than 100,000 characters, is `400`. `at` runs from the session's start to now while it runs, or to its end once it has ended, inclusive, else `400` with a sentence; when absent it is now, or the end of an ended session. The same `id` sent again on the same session answers the note already written with `200` and writes nothing, whatever `text` says and whether or not the session has ended since; two requests at once with one `id` leave one row and answer both with it. The same `id` on another session is `409`, and the sentence does not say whose. Another person's session, and one that is not there, are `404`. Same `403` as `running` |
| PATCH | `/me/work-sessions/{id}/entries/{entryId}` | **person** | Changes a note and answers `{ "entry": { id, kind, at, text, todo } }`. Body `{ text?, at? }`; a field left out is left alone, and a body naming neither is `400`. `text` is trimmed and may not be blank or longer than 100,000 characters; a `todo_made` or `todo_done` line is `400` with `a todo line has no text of its own - delete it instead`, whatever the body names. `at` must lie from the session's start to its end, or to now while it runs, else `400` with a sentence. An entry that is on another session, or not there, is `404`, as is another person's session. Same `403` as `running` |
| DELETE | `/me/work-sessions/{id}/entries/{entryId}` | **person** | Deletes one entry of a session, a todo line too, and answers `204`; the todo is untouched. An entry that is on another session, or not there, is `404`, as is another person's session. Same `403` as `running` |
| PUT | `/me/visits/ambitions` | **person** | Records that the caller opened the Ambitions page just now, no body, and answers `PersonVisitDto(Page, VisitedAt)`; a second write moves the same row |
| PUT | `/me/visits/readiness` | **person** | The same for the Portfolio page, one row per person and page: records that the caller opened it just now and answers `PersonVisitDto(Page, VisitedAt)` with `page: readiness`; a bare `GET /readiness` reads from it |
| GET | `/me/chat` | **person** | The caller's own Slack links, `{ linksOn, workspaces: [{ id, name, link }] }`. `linksOn` is whether `HATCH_PUBLIC_URL` is set. `link` is `null`, or `{ id, state, memberName, expiresAt, runnerFailures, stuckTickets, lastRefusal, lastRefusalAt, assistantRunner }` with `state` `waiting` or `linked`, and `expiresAt` null once linked. `assistantRunner` is the name of the runner the caller chose to answer their Slack conversations through this link, or null where none is chosen, its key is revoked, or it is no longer theirs. `runnerFailures` is whether a failing runner is told to the caller through the link; `stuckTickets` is whether a stuck ticket may be told to them in a direct message through it, on for every link unless turned off, and off sends the ticket to the project's blockers channel instead, with them tagged; `lastRefusal` and `lastRefusalAt` are what Slack last said when it refused a direct message to them, and when, null until one is refused and again after the next is sent. A workspace is listed when the caller sees every project, or a project they can see is bound to it, or they hold a link there |
| GET | `/me/chat/workspaces/{id}/suggestion` | **person** | `{ member }`: the Slack member whose email is one the caller has signed in with, newest sign-in first, stopping at the first match; `member` is `{ id, name, displayName }` or `null`. The local person has no sign-in email, so is answered `null` without a call to Slack. `404` for a workspace the caller may not see, `409` if the token cannot be read, `502` with Slack's sentence for a refusal |
| GET | `/me/chat/workspaces/{id}/members` | **person** | The members of the workspace a message could go to, `[{ id, name, displayName }]`, by name. Deactivated members, bots and Slackbot are left out, and no email is given. Same `404`, `409` and `502` as the suggestion |
| POST | `/me/chat/links` | **person** | Links the caller to a Slack member; body `{ workspaceId, memberId }`. Sends that member a direct message with a link to confirm, and keeps a link waiting a day for it; a waiting link of the caller's is replaced. Nothing is stored unless the message was sent. `404` for a workspace the caller may not see, `409` naming `HATCH_PUBLIC_URL` when none is set, `409` for a link already confirmed here (unlink first) or a member already confirmed for somebody else, `400` for a member that is not in the workspace's list (a bot, or an id nobody has), `429` after five messages in an hour, `502` with Slack's sentence for any refusal, throttle or outage. Answers the link, `{ id, state, memberName, expiresAt, runnerFailures, stuckTickets, lastRefusal, lastRefusalAt, assistantRunner }` |
| POST | `/me/chat/links/confirm` | **person** | Confirms a link; body `{ secret }`, the secret from the message, in the body and never the URL. `410` for a secret that was used, replaced or ran out, `403` for another person's secret, which leaves the link as it was, `409` when somebody else confirmed the member first. No `GET` confirms anything |
| PUT | `/me/chat/links/{id}` | **person** | Sets what the caller's own confirmed link is for; body `{ runnerFailures?, stuckTickets?, assistantRunner? }`, a field left out leaves it alone, and a write of one never changes the others. `assistantRunner` is the name of one of the caller's own runners with a live key, kept on the link by the key's id so a rename keeps it; an empty string clears it, and `400` is a name that is not one of theirs. It only stores the choice. `runnerFailures` is read once, when a failure begins; `stuckTickets` is read when a stuck ticket is about to be told: see [Direct messages](hatch-in-slack#direct-messages). Answers the link, as above. Another person's id is `404`, and so is one that is not there; `409` for a link still waiting for its confirmation; a key is refused |
| DELETE | `/me/chat/links/{id}` | **person** | Removes the caller's own link, waiting or confirmed, even from a workspace that has left their scope; `204`. Another person's id is `404` |

A claim heartbeat under a key touches the key's live session at the claim's
checkout. If the sweep has already ended that session while the claim was still
being renewed, the heartbeat revives it: `EndedAt` cleared, `LastSeenAt` now. A
session the runner ended itself through `POST /runners/sessions/{id}/end` is
never revived, nor is one while a newer live session stands at the same
checkout.

A runner is a key. `GET /runners` joins each key to its config - the
`RunnerConfigs` row, by the key's id - and to its heartbeat row, by name
(`Runner.JoinAsync`); a key that has never run is listed, not live. A heartbeat
no key claims is still listed, with its key fields null. HA-1937 adds the
session routes below beside the heartbeat table, not instead of it
(`Runner.IsLive`, `RunnerSessions.MarkAllGoneAsync`): a key with no sessions
behaves exactly as before, and a key with some is judged by the beat and its
sessions together, never one instead of the other. `?live=true` keeps the
entries whose heartbeat is not past `Runners.DropBefore`.

`/runners/{name}` is the one call a running loop makes about itself, and the
whole round trip: it reports what it is - its repositories, whether it
clones, `mine`, `standing`, where it runs, which agent spawned it, and
`host`, `runs`, `spent`, `tokensUsed` and `tokensLastHour`, the machine's short
name, the increments run, the dollars spent and the tokens used so far, and the
tokens used in the last sixty minutes - running totals the loop keeps (written
every beat, with none of the gating the bounds have; an absent one leaves the
row alone, and a `once` beat sends only `host`) - and
reads back a `RunnerInstructionDto` saying whether to keep going, pause or
stop, and the six bounds (`Under`, `MaxRuns`, `MaxSpend`, `MaxTokens`,
`MaxTokensPerHour`, `UntilAt`) it is
running within. Those six
bounds are written by a fresh loop's first beat
(`Fresh: true`, a `loop` beat only), which also clears any the row held for a
flag the loop was not given, and otherwise only by a person's `PATCH` -
a supervisor restart sending its original `--max-runs` again never undoes an
operator's midnight edit, a `once` beat never writes them, and a running agent
cannot raise its own budget: only a new process started with flags can, which
is the failure the bounds exist to prevent. The two token bounds are longs on
the beat (`MaxTokens`, `MaxTokensPerHour`); a value of zero or less, or an
absent one, writes none. Their `PATCH` fields are strings in the same
notation the flags take - a whole number, or `500k`, `2M`, `1.5M` (one decimal
digit, on `M` only), at least one token: blank clears the bound, absent leaves
it, and zero or anything unreadable is a 400 reading `--max-tokens takes a
token count, like 500k or 2M - not "x"` (`--max-tokens-per-hour` for the other).
`Projects` is a fact about the process, written on every beat of any kind
like `models` and `has`: absent leaves the row's projects as they are, `[]`
clears them, and a list sets them - never gated by `Fresh` or `Kind`, and
never a `PATCH` field. The instruction does not answer it back; a loop reads
its own bound `--project` flags straight off its own process, not off the row.
The `state` is a person's too, with one exception: a fresh `loop` beat that also sends `standby: true` writes the
row `paused` - on a new row, or over `running` or `stopping` - and is answered
`paused` on that same beat, since a start that asked to stand by should not run
a single increment first. `standby` is read on that beat alone: without
`fresh` (a supervisor restart) or on a `once` beat it writes nothing, and a
fresh beat without it leaves the state as it was. There is no
`DELETE` on the row itself: it ages out of `GET /runners` on its own once
nothing has heard from it in a while.

`restarts` is the board telling a runner that a merge train it holds a checkout
for was restarted. It is on the answer of `POST /runners/{name}` (all three of
its returns), `POST /runners/sessions` and `GET /runners/{name}`, as a list of
`{ project, sequence }` - the project's key and the restart's number - and is
null where there is nothing to say. A project is listed while its restart
number is above zero, this runner is not among the loops that heard it, and the
runner passes the election's checkout test for it; a runner with no live row is
told nothing. The runner answers with `POST /trains/{projectKey}/restart/heard`
and the number it was told, and is not told again until the next press. Reading
it moves no last-seen time.

`boardBuild` is the board telling a runner that its build is not the board's,
and where to get the board's. It is on the answer exactly when the beat sent a
stamped `revision` and `sequence`, the board is stamped, and the two revisions
differ - on `POST /runners/{name}` and `POST /runners/sessions` alike, for a
`loop` beat and a `once` beat. It holds the board's `revision` and `sequence`,
`compare`, `download` and `sha256`. `compare` is `behind`, `ahead` or
`diverged` (two commits at the same count), and the board decides it; the
runner compares nothing. It is a string, so a word an older runner has never
seen does not fail its parse. `download` and `sha256` are what `GET /runner`
lists for the platform the beat names in `rid`, from the same code; both are
`null` for a beat that names no platform, one the board does not publish, or
an image that published nothing, and the part is still sent. A matching
revision, an unstamped side (`dev`, or no count) and a beat with no revision
all get no part, and so does an older board. A downloaded loop acts on it: on
`behind` it asks its launcher for the build at the top of its next pass, and on
any other word only once every beat for ten minutes has named the same revision.
A loop with no launcher only reads it. `rid` is never stored.

`throttledUntil` is a fact the runner reports about its own
`--max-tokens-per-hour`, never a person's to set: it is the instant the loop
expects to be back under that cap while it waits, written on every `loop` beat
(so a beat that carries null clears it) and left alone by a `once` beat. It has
no `PATCH` field.

`pulling` is a fact the loop reports about itself, on the same terms as
`throttledUntil`: true while it is pulling a model, written on every `loop`
beat, and cleared by a `loop` beat that does not say so; a `once` beat leaves
it alone. A keyed runner with no beat row of its own folds it from its live
sessions the way `exhaustedUntil` does, true the moment any live session says
so. Dispatch reads it off the row: a runner that is pulling is live, but is
never offered as the free local runner a preferred local model folds a cloud
asker onto. It has no `PATCH` field.

`exhaustedWindow` is the usage window that ran out, `session` or `weekly` in any
case, read only when `exhausted` is true and kept on the runner's record beside
`exhaustedUntil` (see `GET /runners/{name}/states`); anything else, and a beat
from an older loop that sends none, is stored as null. It is never written to
the runner's own row, and a beat that sends none leaves the window the record
already has.

`agentDownUntil`, `agentDownKind` and `agentDownLine` are the same tri-state
`exhausted`/`exhaustedUntil` already has, for the agent rather than the
account: `agentDown: true` writes `agentDownUntil` and normalises
`agentDownKind` to one of `not-starting` or `signed-out` (anything else sent,
`board-paused` included, is stored as `not-starting`), `agentDown: false` clears all three at once, and
absent - an older CLI, or `hatch work`'s single beat - leaves them alone. A
keyed runner composes them off its live sessions the way `exhaustedUntil` does:
whichever session's own `agentDownUntil` is latest and still ahead of now,
copied whole rather than mixing a kind from one session with a line from
another. None of the three has a `PATCH` field. The board writes the three
itself, with kind `board-paused`, on the session whose releases spent nothing
(see [the runner](the-runner#when-the-board-pauses-a-session)). While that
pause lasts a heartbeat from the session cannot clear, shorten or reword it:
`agentDown: false`, `agentDown: true` with the runner's own kind, and an absent
field all leave it whole. Once `agentDownUntil` has passed the heartbeat writes
the three as it always did. A new session row for the same key and checkout,
started while the pause is still in force, begins with the same three. Unlike exhaustion, a runner
whose agent is down is left out of `Dispatch`'s peer set and is never elected
driver until the check passes. `DELETE /runners/{name}/sessions/{id}/pause` is
the operator's way to end a board pause early: it clears every row at that
key and checkout with a live `board-paused` pause, ended ones included, so a
restarted loop does not inherit the pause straight back from the row it
replaced. The next heartbeat is then answered with the session's own stored
state, and three more releases that spent nothing pause it again.

`models` is a fact the runner reports, written on every beat like `remotes`:
an absent one leaves the row alone, `[]` clears it, and any other list replaces
it, kept in the order given with repeats dropped. Any entry that breaks the
`RunnerModels` rule - more than 100 entries, a blank entry, an entry that is
neither an alias nor a pinned id of a known model family, or a pinned id of a
different agent than the beat's `agent` - refuses the whole beat with a `400`
carrying the rule's sentence, and the row is left exactly as it was (a refused
first beat creates no row). It has no `PATCH` field.

`has` is a fact the runner reports about the process, written on every beat
like `remotes`: an absent one leaves the row alone, `[]` clears it, and any
other list replaces it, kept in the order given with repeats dropped. Each entry
is a dependency `id` or `id@version`, lowercased before it is stored; an entry
that breaks the `DependencySet` rule - a blank entry, an id not on the master
list, or a malformed version - refuses the whole beat with a `400` carrying the
rule's sentence, and the row is left exactly as it was (a refused first beat
creates no row). It has no `PATCH` field.

`refusesDangerous` is a fact about the process, written on every beat of any
kind like `Projects`: absent leaves the row alone, true or false sets it. A
row never told reads as false, and `GET /work/queue?asRunner=` reads it from
the row, so it folds flagged work for a runner whose row says true whatever
`?dangerous=` said. It has no `PATCH` field, and the instruction does not
answer it back.

A heartbeat's own `tags` is ignored outright, on this route and on the session
one alike: a runner's tags are never taken off a beat, in any form - only
`PATCH`'s `tags` field moves them (see above), and a beat naming one is never
refused for it. The instruction answers the row's tags as they stand.

`/runners/{name}/order` is a standing order a person places from the Runners
page - work a named ticket next, or pass on the loop's own pick - read and
cleared the moment this runner's next `loop` heartbeat answers it, never
accumulating past one. `POST` places it (`RunnerOrderRequest { kind, key? }`,
`key` required for `work` and absent for `pass`); `DELETE` withdraws it
unread, 204 either way. Ordering `work` also writes an `ordered` event
(`{ runner, by }`) on the ticket named. A `once` heartbeat (`hatch work`,
sharing a loop's own name) leaves an order exactly as it found it - the
instruction is for the loop's own next pass, not for a single increment that
will never read it back.

`POST /runners/sessions` is the session heartbeat `RunnerSessions` answers to
- the bearer key alone, never a name or a header, so `403`s with none ("a
session heartbeat is the bearer key's, not a name or a header"). The body is
the same `RunnerHeartbeatRequest` `/runners/{name}` takes, minus `tags`: a
session has no column for it, and it is silently dropped. `models` and `has`
are validated exactly as on `/runners/{name}` - `400` on a refusal - and
stored on the session. The row matched is this key's own session at the body's
`where` - `(ApiKeyId, Where)` is the pair a session is held by - touched if it
is still live, seeded fresh if not; `409`s ("`<key> is already the runner on
<where>`") only for `fresh: true`, `kind: loop`, and a live session already at
that `where`. The `409` body is `{ error, lastSeenAt, goneInSeconds }`: the
sentence, when the held session last beat, and at most how many seconds (at
least 1) until it is marked gone. A fresh loop that meets it waits that long,
asking again every few seconds: a `lastSeenAt` that has moved is a live second
loop and is refused for good; a session that has gone quiet is marked gone and
the next beat is answered. It answers a `RunnerInstructionDto`, now carrying
`sessionId`, and `drives`: the project keys this key is elected to drive, from the
same election `POST /runners/{name}` answers. `go-to-work` gates its merge train
on it, so a session beat that answered none would leave no loop driving.

`POST /runners/sessions/{id}/end` is how a loop says it is leaving. It is the
bearer key alone, like the heartbeat (`403` with none), and `404`s a session
that is not this key's or does not exist. It stamps `endedAt` if the session is
still open and answers `204` either way, so it can be sent twice. A fresh beat
afterwards finds no live session at that `where` and seeds a new one. The CLI
sends it on every exit of `go-to-work` except the hand-over to a restarted
incarnation, which joins the same session.

The body also takes six machine fields - `os`, `arch`, `agentVersion`,
`container`, `username`, `processStartedAt` - stored on the session; an
absent field leaves the stored value alone, and a string over its column's
length is capped, not refused. `ip` is never read from the body - a session's
`ip` is the address the server read off the connection (after
`UseForwardedHeaders` rewrites it from `X-Forwarded-For`), refreshed on every
beat regardless of what else the body says. `RunnerSessionDto` carries all
seven - `os`, `arch`, `agentVersion`, `container`, `username`,
`processStartedAt`, `ip` - beside the rest of the session. That same
`RunnerSessionDto` is what `GET /runners` answers under each runner's
`sessions`, and what `hatch runners --json` prints unchanged.

It carries `conversations` and `conversationsWhy`, what the session's last
beat said about holding a conversation: `false` with one line of why not,
`true` with a null reason, or both null where it never said.

A heartbeat's `usageSource` and `usageProbeOff` say where its usage reading came
from and why its probe is off. They travel together, the way `agentDown` and its
fields do: a beat that names a `usageSource` is authoritative for both on that
beat (`usageProbeOff` null means the probe is not off, and clears a reason
stored earlier), and a beat without one leaves both exactly as they were,
whether or not it carries a reading. A source with no reading is not stored.
`POST /issues/{key}/claim/heartbeat` takes the same two fields beside its usage
reading, under the same rule. `RunnerSessionDto` answers both back, and so does
each `GET /utilization` runner entry, from its freshest reading.

The body takes three accelerator facts beside them - `acceleratorMemoryBytes`
(the total across devices, in bytes), `acceleratorDeviceCount` and
`acceleratorBackend` (`cuda`, `rocm`, `metal`, `vulkan` or `none`, capped at 16
characters) - which a runner reports only where its Ollama is on its own
machine. They are kept on the session and on the runner's row alike: an absent
field leaves the stored value alone, except that a fresh `loop` beat writes the
row's exactly as sent, so a restart that reports none clears the last process's.
Both `RunnerSessionDto` and the `GET /runners` row carry all three, and a
config ceiling on the row does not hide them.

Both the `GET /runners` row and a heartbeat's own `RunnerInstructionDto`
also carry `hold`: the "Local models" section's own table, filtered to the
`OllamaId` of every row that fits this runner's own machine, in the table's
order. Empty unless the runner's `agent` is `ollama` and it has reported
`acceleratorMemoryBytes` - a beat-less key with no legacy row falls back to
its newest live loop session's own agent and accelerator memory, the same
fallback `PUT /refused-models` makes. A row holds when its own memory
footprint is no larger than the memory reported and this runner's held
`refusedModels` does not refuse it.

`PATCH /runners/{name}/sessions/{id}` sets one session's state
(`RunnerSessionPatchRequest { state }`) without touching any sibling session
under the same key; `404`s an id that is not this key's own.

`POST`/`DELETE /runners/{name}/sessions/{id}/order` are `/runners/{name}/order`'s
own request and refusals, narrowed to one session: `400`s a kind that is not
`work` or `pass`; `404`s a `work` key naming an issue that does not exist;
`409`s a `once` session, a `stopping` session, and a session that already
holds an order, naming the kind and key held and saying to withdraw it first.
`DELETE` withdraws it unread, `204` either way.

`POST /runners/{name}/pause-all` and `POST /runners/{name}/stop-all` set
every *live* `loop` session under this key to `paused` or `stopping` at once
- a `once` session, an already-ended one, and one past the gone horizon are
left alone. Both answer `204` with no body.

All five session routes share one gate before they touch a session: not a
person, a usable name, a key by that name, then `PatchRunner`'s own `403`
("only `<owner>`, or an admin, may control `<runner>`").

`GET /runners` answers with the rows the caller may see:

| Caller | Sees |
|---|---|
| A person at a browser, or any caller on a Hatch with its wall off | Every runner |
| A key whose owner is an admin | Every runner |
| A key whose owner is anyone else | Only that owner's runners |
| A key with no owner | Only the runners that belong to nobody |

Each row carries `CanControl`, whether the caller may `PATCH` it, and `Yours`,
whether it is the caller's own: `Yours` is true for the caller's runners and for
every row with the wall off, while `CanControl` is also true on others' rows for
an admin and on rows that belong to nobody. `ClaimKey` is the ticket the runner
holds and `ClaimStatus` the name of that ticket's column now; both are null
between increments.

Each row also carries the token side of the bounds: `maxTokens` and
`maxTokensPerHour`, each with a `...Source` word beside it (`maxTokensSource`,
`maxTokensPerHourSource`) saying where the number came from - `runner` when the
row holds it, `default` when it comes from the site default on `/settings`,
`none` when there is no such bound anywhere - then `tokensUsed` and
`tokensLastHour`, the loop's own running counts, and `throttledUntil`, the
instant a waiting loop expects to be under its hourly cap, or null, and
`pulling`, whether the loop is pulling a model. `models`
is the runner's advertised models in the order given, `[]` for a row that never
reported; `has` is the dependencies it advertised, as `id` or `id@version`
strings in the order given, `[]` for a row that never said.
`maxTokens` and `maxTokensPerHour` are the effective cap in either of the first
two cases, so a row never makes the reader add the two together.

A cap comes from the row, else from the site default, else from nowhere. The
heartbeat's `RunnerInstructionDto` carries the effective cap, so a runner with
none of its own runs under the default, and a fresh start that gave no flag
clears the row's own cap and so falls back to the default rather than running
uncapped. The same holds for a person's `PATCH`: clearing a runner's own cap
with `""` returns it to the default, it does not uncap it. Clearing the default
on `/settings` writes no row - it takes the cap off every runner that was
inheriting it, read at each runner's next beat. `/settings` is cached for up to
30 seconds, a backstop for another replica, so a changed default can take that
long to reach a beat answered there.

`/runner` and `/runner/download/{rid}` take a key as well as a person: a
person at a browser setting up a machine may fetch both, and so may a
runner's own key, which checks its build against the `sha256` the listing
carries. Each build's hash is worked out once, from the bytes the image
actually serves, and kept rather than recomputed per request.

`/settings` is Hatch's own configuration, carrying nothing an agent reads:
it is person-only on both verbs by design, beside `/runners/{name}` and
`/playbooks`' person-at-the-browser writes above - an API key that could write here could set the
name every event in the house is signed with, or swap the credential the
account's headroom is read through. `credentials/{agent}` and
`claude-token` are the one deliberate exception beside it: **the answer is a
live credential, and it is never logged** - the one place in Hatch a secret
is handed back out of the API on purpose, for the one caller that has
nowhere else to read it from, the container entrypoint's own
`hatch runner-credential` - see [the container runner](the-container-runner)
and [cli-reference](cli-reference). Both refuse outright wherever the wall
is up - a credential that crosses a network Hatch does not own is a
different question from one handed to a container on the same laptop.

The two defaults, `defaultMaxTokens` and `defaultMaxTokensPerHour`, the heavy
row threshold, `heavyRowThreshold`, and the Peck switch, `peckEnabled`, are the writes on `/settings` that are
**admin-only** inside a person-only route: with the wall up a person who is not
an admin is a 403, with the wall off anyone at the keyboard may set them, and a
key never may. A `PUT` that carries only the name or the credentials is
unaffected, so a person who is not an admin still writes those. On the wire the
defaults are strings in the runner `PATCH`'s notation - a whole number, or
`500k`, `2M` - where absent leaves the default alone, `""` clears it, and zero
or anything unreadable is a 400. `GET` answers each as a number, or null while
unset. `peckEnabled` is `true` or `false`, and absent leaves it alone.
`heavyRowThreshold` is a string on the wire - `"1"` to `"100"` stores it, `""`
returns it to 80, absent leaves it alone, and anything else is a 400 - and `GET`
answers it as a number.

`/backup` answers a `BackupStatusDto`: `configured` and `path` (the
operator's own setting, or `false`/`null` when there is none), `keepDays`,
`copies` (newest first, each with its name, size and the instant it was
taken) and `lastSuccessfulAt`, all read from the backup folder itself rather
than from the last attempt - deleting a file by hand changes the next read.
`lastAttemptAt`, `lastOutcome` (`ok`, `failed`, `not-configured`, or `never`)
and `lastError` (set only when the outcome is `failed`) come from the last
attempt, whoever made it. `POST /backup/run`, person-only, runs one backup
synchronously, capped at two minutes, and answers the same shape: a `failed`
attempt is still a `200`, with its sentence in `lastError`. It `400`s with no
folder configured, `409`s while another run already holds the gate, and
`403`s for an API key, the same as a program reaching `PUT /me/home`.

`/me` answers a `MeDto(Kind, Name, Role, Configured, CanSignOut, CanSignIn,
Owner, Scope, Home, Clock)` - `kind: key` for an API key, naming its own name, its
owner's name (`Owner`, null with no owner) and its owner's role lowercased (`Role`, null with no
owner); `kind: person` when a grant holds a person;
`kind: local` with the wall off and the machine's own person speaking;
`kind: none` with the wall off and nobody local either (an unidentified
browser, still able to sign in); and `204` only for an unidentified browser
against a walled Hatch - no grant, no key, no local actor.

`Scope` is `MeScopeDto(Mode, ProjectIds)`, on every answer but the `204`: the
projects the caller reaches, a key's being its owner's. `mode` is `all` for an
unbounded caller, `none` for one bounded to nothing, and `some` otherwise. It is
read from what the caller can see and not from the stored row, so a `some`
whose projects are all deleted reads `none`. `projectIds` is the ids in
ascending order for `some`, and `[]` for `all` and `none`: `all` does not list
every project, `GET /projects` does. A client that finds no `scope` - a server
that predates it - carries on as before.

`Home` is the screen the caller chose to open Hatch on: `board` or `ambitions`.
It is read from a row of the caller's own, a key reading its owner's. With no
row, no owner, or nobody at all, it is `board`, and so is a stored value this
server does not recognise. A client that finds no `home` - a server that
predates it - reads `board`. A person sets it with `PUT /me/home`, a body of
`{ "home": "board" }` or `{ "home": "ambitions" }`, which answers the same
body `GET /me` would now give. Any other word is a `400` naming the two, and a
key, a keyless runner, or nobody signed in is a `403` with a sentence.

`AwayUntil` is when the caller is away until, an instant. It is read from a row of
the caller's own, a key reading its owner's, and it is absent when the caller is not
away and once the time has passed: away is read against now, never kept as a state.
A person sets it with `PUT /me/away` and clears it with `DELETE /me/away`, both of
which answer the same body `GET /me` would now give. While every owner of a project
is away, the project's questions wait for its away times instead of its usual ones.
Each member of a project on `GET /projects` and the member routes carries the same
`awayUntil`, absent in the same cases, and null on a list's members.

`Clock` is whether the caller's Peck clock is on, `true` or `false`. It is read
from a row of the caller's own, a key reading its owner's, and it is `true` with
no row, no owner, or nobody at all: a person who has never touched it has the
clock, as everybody did before it existed. A client that finds no `clock` - a
server that predates it - reads on. A person sets it with `PUT /me/clock`, a
body of `{ "on": true }` or `{ "on": false }`, which answers the same body
`GET /me` would now give; a second write of the same value changes nothing but
the time it was saved. A key, a keyless runner, or nobody signed in is a `403`
with a sentence, checked before the body, so a key never learns what is valid;
a body with no boolean `on` is a `400` naming both forms. While Peck is off
the route is a `403` saying so, as Peck's other routes are. Turning the
clock off stops nothing on the server: a `time` change from a person whose
clock is off is still written.

`PUT /me/visits/ambitions` keeps when the caller last opened the Ambitions page,
on the server and for the person, so a phone and a desk agree. `PUT /me/visits/readiness` does the same for the Portfolio page, as one more row per person, and a bare `GET /readiness` reads from it. It takes no
body, writes one row per person, and answers `PersonVisitDto(Page, VisitedAt)`
with `page: ambitions` and the instant stored. `GET /ambitions/changes` with no
`since` reads from it. Like `PUT /me/home` it is a person's own: a key, a
keyless runner, or nobody signed in is a `403` with a sentence, and nothing is
written. A key that wants the same lines sends `since`; it reaches both
through `hatch api`.

**Refusals worth naming.** `PATCH /runners/{name}` 404s a name no runner has
ever used - it edits, it never creates. With the wall up, it also 403s a
caller who is neither the runner's own owner nor an admin, naming the owner
and the runner in the sentence. A tag that breaks the rule - more than 8, one
over 32 characters, or one with a space or comma inside - 400s with the
rule's own sentence; a heartbeat's own `tags` is never checked against it at
all, since it is ignored outright.
`POST /runners/{name}` 409s when two live runners would otherwise share one
name. `POST /runners/{name}/order` 400s a kind that is not `work` or `pass`,
and `work` with no key or one that is not an issue key; 404s a `work` key
naming an issue that does not exist; 409s a `once` runner, a `stopping`
runner, and a runner that already holds an order, naming the kind and key
held and saying to withdraw it first. `credentials/{agent}` 404s an agent it
does not know and 403s wherever the wall is up; a credential that is unset or
blank answers `204` rather than either refusal. `PUT /settings` 400s a default
token cap that is not a token count, naming the field - `the default max tokens
takes a token count, like 500k or 2M - not "x"`, or `the default max tokens per
hour ...` for the other - and writes nothing, not even a name sent in the same
request. When either default is present it also 403s a caller who is not an
admin with the wall up (`the default token budget is an admin's to set`), and
a key. When `peckEnabled` is present it 403s the same callers (`turning Peck on
or off is an admin's to do`) and writes nothing. `heavyRowThreshold` 400s
anything but a whole number from 1 to 100, naming it - `the heavy row threshold
takes a whole number from 1 to 100 - not "x"` - and writes nothing; present, it
403s the same callers (`the heavy row threshold is an admin's to set`). With the
wall up a key is refused `key_not_accepted` before any of these sentences.

### Peck

| Method | Path | Who | What it does |
|---|---|---|---|
| GET | `/peck` | key | Whether [Peck](peck#turn-it-off-and-on) is on, as `{ "enabled": true }` or `false`, to any signed-in person or key; it answers the same way on or off. Changing it is `PUT /settings` with `peckEnabled` |

**Refusals worth naming.** None of its own. While Peck is off, a route that
exists only for Peck answers `403` with `Peck is off; an admin can turn it on in
Settings`: every route under `/lists`, an admin's three under `/lists/all`
included, and every route under `/todos`. The wall and the role gate answer
first, so a caller they refuse reads their refusal, as before. `GET /peck` does
not refuse, so a caller can ask. Nor do the issue routes the board also calls,
even when the key they name is a todo's: `/issues/{key}` and its comments,
events, assignee and attachments, and `/attachments/{id}` and `/images/{id}`.
Who reaches a todo through them is decided by [the list's members](lists-and-todos#who-sees-a-list).

### Holidays

| Method | Path | Who | What it does |
|---|---|---|---|
| GET | `/holidays` | key | Which [holidays](holidays#who-chooses) this installation keeps, as `{ "enabled": true, "choices": { "halloween": false, "mlk-day": true } }`, to any signed-in person or key. A fresh installation answers `enabled: true` and no choices. `choices` holds only what an admin switched; a browser gives every other holiday its kind's default |
| PATCH | `/holidays` | **person** | Changes them, only for an admin, or for anyone at the keyboard with the wall off. The body is `{ "enabled"?: bool, "choices"?: { id: true | false | null } }`: a field left out is left alone, `null` forgets a choice, and `enabled: false` turns every look off and keeps the choices. Answers the whole value. Two writes at once are both kept |

**Refusals worth naming.** `403` `choosing holidays is an admin's to do` to a key, a runner and, with the wall up, a person who is not an admin; nothing is written. With the wall up a key is refused `key_not_accepted` first. `400` writes nothing, for an id that is not lower-case letters and digits in words joined by hyphens, an id over 64 characters, and a body that would leave more than 64 choices. The server does not know the list of holidays: an id nobody has a look for is kept, and changes nothing on screen.

### What a night left behind

| Method | Path | Who | What it does |
|---|---|---|---|
| POST | `/issues/{key}/work-log` | key | Records what one session cost on this issue |
| GET | `/issues/{key}/work-log` | key | This issue's own sessions, and what its whole subtree has cost |
| GET | `/work-log/history` | key | Spend over time, in equal buckets |
| GET | `/work-log/sessions` | key | The sessions in a range, ranked, and what the range cost in total |
| GET | `/work-log/by-playbook` | key | The sessions in a range, folded by the playbook, transition, issue type, model, effort, outcome, reason and model source they ran under |
| GET | `/activity` | key | The event trail across every issue, newest first, a page at a time |
| GET | `/changelog` | key | What shipped, a window of days at a time |
| GET | `/changelog/file` | key | What shipped, as the YAML file a repository keeps checked in |

[Watching the loop](watching-the-loop) is what draws these on screen; this
page is their shapes. `work-log`'s `POST` is the one write on this whole page
that is a key's and nothing else's, the opposite cut from everything above
it: it refuses a person - a work log entry is written by the dispatcher,
with an API key - there is no control anywhere in the browser for writing
one and none is meant to exist. Its `GET`, on `issues/{key}/work-log`,
answers a `WorkLogDto(Key, Totals, Own, Entries)` where `Totals` covers the
whole subtree and `Own`/`Entries` cover only this issue - an epic showing a
handful of its own sessions beside a much larger `Totals` is the feature,
not a bug. Each entry, and each row of `/work-log/sessions`, names the model
that ran: `dispatchModel`, `modelPlacement` (`local`, `fallback`, `cloud`, or
null from a CLI built before it was recorded) and `modelDigest` (a local
model's digest as the local server listed it before the session, null
otherwise); the `POST` accepts the same three, stores any other placement as
null and keeps a digest only on a `local` row. Each entry also says what set the
model and, separately, the effort: `modelFrom` and `effortFrom`, each `row`,
`override`, `trunk`, `local`, `pick` or `flag` (the runner's `--model` or
`--effort`). `rowModel` and `rowEffort` keep the playbook row's own values
beside `playbookModel` and `playbookEffort`, which are what the session ran on.
`pickSide` (`planning` or `coding`) and `pickBy` name the pick where either
source is `pick`. The `POST` accepts all six, stores any other source or side as
null and drops the side and the name where neither source is `pick`. All six are
null on a row from a CLI built before they were recorded: the source is unknown,
not `row`. Each entry also carries `outcome` and `reason`,
stamped by the claim release that named this session's id - null on a row never stamped, including
every row written before this shipped. It also carries `questionId`, the question
a session answered, which the `POST` accepts and is null on every other row; a `worked` row
naming a question is what keeps the board from sending a second session to it. It likewise
carries `changeEventId`, the id of the change a session recorded outcomes on, which the `POST`
accepts and is null on every other row - see "An ambition's changes" above; a row naming a
change is left out of `GET /issues/{key}/passes`. `/work-log/history` buckets by `hour` or `day`, chosen from the
range's length unless named, and answers the bucket size it actually used;
`/work-log/sessions` ranks by `tokens` (the default), `cost`, `ended`,
`requests` or `peakContext`, each descending. It also takes an optional `top`,
1 to 500, which adds the heaviest sessions to the answer as a second list in
`top`: ranked by `tokens` whatever `sort` and `limit` are, ties broken on end
time then id, and narrowed by the same filters as `sessions`. Without `top` the
field is `null` and nothing else in the answer changes. The leaderboard asks
for its table and its top five in this one request, so the range is walked,
summed and its reads folded once. All three take an optional
`ancestorKey`, read inclusive of the issue itself - deliberately unlike the
same parameter on `GET /issues` - so the graph, the table and the by-playbook
fold can never describe different populations. All three also take a
repeatable `projectId`, narrowing to sessions whose issue is in any of those
projects; none names every project, and an id naming no project contributes
nothing rather than a refusal. It is ANDed with `ancestorKey` when both are
given, and narrows the totals, the buckets and the `first`/`last` bounds
alike.
`/work-log/by-playbook` folds the same range by the playbook, transition,
issue type, model, effort, outcome, reason and model source (`modelFrom`) each
session ran under - nine
fields; it answers every group, heaviest first by total tokens, ties broken on
the nine fields in that order, with no sort or limit to choose, and an id
naming no project or an `ancestorKey` matching nothing contributes no rows
rather than a refusal (an `ancestorKey` naming no issue at all is still a
400). Sessions from an older runner, which did not record those, fold into one
row of nulls, and a status name is the board's current one - null where the
column has since gone.
All three of `/work-log/history`, `/work-log/sessions` and
`/work-log/by-playbook` also take an optional `outcome`: one of `dropped`,
`worked`, `preempted`, `recused`, `unservable`, `abandoned`, `unstarted` or `usage-limited`, or
`none` for sessions with no outcome. It is not case-sensitive, and blank is
the same as absent. Given, it narrows the buckets, the sessions listed or
folded, and the totals with them, ANDed with `projectId` and `ancestorKey`; it
leaves the `first`/`last` bounds on `history` and `sessions` alone, since they
describe the log and not the range. Absent, every session is read.
Each row of `/work-log/sessions` and of `/work-log/by-playbook` carries
`outcome` and `reason`, null where the session recorded none.

`/activity`
pages the same event trail
`/issues/{key}/events` reads for one issue, across every issue instead,
ordered the same way so one event never sorts differently between the two
reads; it takes `limit` (1 to 500, default 100) and `offset`, and a
repeatable `projectId` that narrows to events whose issue is in any of those
projects (an id naming no project contributes nothing and is not a refusal),
with `limit` and `offset` paging the narrowed rows, and answers `hasMore`
rather than a count. `/changelog` takes `before`, a repeatable `projectId`
(an id naming no project contributes nothing and is not a refusal) and
`days` (default 14), answering the newest window of days that shipped
something, with every closed month's own count beside it for the jump
control - this is the feed agents read (`hatch changelog`), unchanged; no
page of the app draws from it any more, since the Changelog report under
Reports reads `/reports/changelog` instead.

`/changelog/file` takes `remote` and answers the same bytes every time
nothing on the board has changed: every closed, parentless issue in a
project that elects `remote` for a changelog, as the YAML file that
project's repository keeps checked in. A `remote` that does not
canonicalise is a `400` with `RemoteIdentity`'s own sentence; a `remote` no
project elects is a `404` naming the Projects page.
Entries are oldest first; two projects electing the same remote interleave
their entries by close time, each carrying its own `project` key. It
answers `text/yaml; charset=utf-8`, not JSON, since this route exists for a
file on disk rather than a client reading a response body.

**Refusals worth naming.** `work-log`'s `POST` 400s a missing session id.
`history` 400s an offset outside +-1440 minutes, an unrecognised bucket
name, or a request whose buckets would exceed 1000. `sessions` 400s an
unrecognised sort or a limit outside 1-500. `history`, `sessions` and
`by-playbook` all 400 an `outcome` that is neither one of the seven outcomes
nor `none`, naming the accepted values, and all three 400 an `ancestorKey`
naming no issue. `activity` 400s a limit outside
1-500 or a negative offset. `changelog` 400s a window under one day.
`history`/`sessions`/`by-playbook`/`changelog` all 400 an
unparseable range bound, in the order `to`, then `from`, then the inversion.

### Where the time goes

| Method | Path | Who | What it does |
|---|---|---|---|
| GET | `/diagnostics/requests` | key | Every route and every API key name this process has served since it started, the largest total time first |
| GET | `/diagnostics/process` | key | Whether this process is short of CPU, memory, threads or database connections |

Answers `{ startedAt, machine, keys, rows }`. `startedAt` is when the process that
answered began counting and `machine` is the name of the machine it runs on,
read at the time of the call: with more than one process each keeps its own
table, so the answer is for the one that gave it, and these two say which. Each
row is a method and a route pattern - never a path, so an issue key does not
appear - with `count`, `totalMs`, `dbMs`, `connectionWaitMs`, `maxMs`, `p50Ms`
and `p95Ms` (the upper edge of the bucket holding that request, never above
`maxMs`), `statements` sent, `rows` read from the database, `bytes` of body
sent, `errors4xx` (answered 400 to 499), `errors5xx` (500 and up, or a request
that threw), and the dispatch `scans` and `loads` the request tally counts. A
client that went away counts as neither error. `rows` is added as each row is
read, so a request that stopped part-way shows what it read; like `statements`
it counts commands sent through Hatch's own Entity Framework contexts, and a
raw Npgsql command is not counted, nor are the rows a save reads back. `dbMs` is the time the
commands took in the database, from sent until their results were read, and
`connectionWaitMs` is the time spent opening connections: a wait for a free
pooled connection, or the opening of a new one. Each is summed over every
command and every open of every request on the row, so statements that ran at
once can add up to more than `totalMs`. Both are `0` for a route that touches
no database, and neither counts work outside a request, such as a background
job. A request that matched no route counts under `unrouted`
and a static file under `static file`. `keys` is the same requests by the API
key they came with, one row per key name, the largest `totalMs` first: `key`
(the key's name and nothing else - never its secret, prefix or owner),
`count`, `totalMs`, `statements`, `rows`, `errors4xx` and `errors5xx`. A request
with no key, and every browser request, counts under `no key`, and past 256
names the rest count under `other`. It is not a route-by-key table, and
counting never verifies a key. `top` limits `rows` and `keys` alike and is 1 or
more; anything lower is a `400`. It reads memory only, and the table starts empty
when the process does. An Admin may read it in a browser and a key may read
it; a signed-out caller is refused. [A busy
database](troubleshooting#a-busy-database) and [Where the time goes](troubleshooting#where-the-time-goes)
say how to read it.

`/diagnostics/process` answers `{ machine, process, limits, gc, threadPool,
pools, answered503 }` for the process that answered. `process` is its
`startedAt`, the `cpuSeconds` it has used and the `processors` it sees.
`limits` is what its control group states - `cpuLimit` in processors,
`periods`, `periodsThrottled`, `throttledSeconds`, `memoryLimitBytes` and
`memoryBytes` - read on Linux under control groups v2 and null anywhere else,
under v1, or where the limit is `max`. `gc` is the garbage collector's
`heapBytes`, `pausedSeconds` and `pausedShare` of the time since start,
`fullCollections` and whether it runs in `server` mode. `threadPool` is its
`threads` and the work `queued` for one. `pools` has `hatch` and `quartz`, each
the configured `size` and the connections `inUse` and `idle` as the database
driver counts them: those two are null until the pool has been opened, and a
pool with no connection string is null. `hatch` also has `waiting`, the requests
held for a connection now, `0` when none is; `quartz` has no `waiting`, since
the scheduler opens its own connections. `answered503` counts the requests
answered `503` for a full pool since the process started. It runs no statement
and carries no connection string, database host or password. The same callers
may read it as `/diagnostics/requests`. [Sizing the
API](deployment-overview#sizing-the-api) says how to read it.

### Reports and the battery

| Method | Path | What it does |
|---|---|---|
| GET | `/reports/timeline` | The top-level epics (a `work` ticket with children is one) active in a range, and the work beneath each as stretches across the board's columns |
| GET | `/reports/cumulative-flow` | How many issues sat in each column over time, as a grid; a terminal column baselines at zero at the window start and counts only what closed inside it. The answer also carries `projectCounts` beside `counts`, cut by the same `project` scope, agreeing with it on the total at every point. The grid is the finest of 1, 5, 15, 30 minutes, 1, 3, 6, 12 hours, a day or a week whose points fit 1000, and the answer carries it as `stepMinutes` `category` (`feature`, `bug` or `none`) keeps the tickets that count as it: a ticket's own category, or `bug` where it has none and is of the bug type, and nothing is read from a parent; the category is today's, not the one the ticket had at the time. Left out, every ticket counts. Any other name, and a blank one, is a `400`: `"<name>" is not a category - feature, bug or none` |
| GET | `/reports/flow` | How work moved through the board in a range: per column what entered, left and stands, and how long it dwelled, plus the window's drops, hops, send-backs, questions and sessions - counts and durations only. A stay's dwell is its time in the column less the time it was paused there, by its own priority, an ancestor's or its project's level; a stay paused from entry to exit has no dwell, so it is in `left` and not in `dwelled` `category` (`feature`, `bug` or `none`) keeps the tickets that count as it: a ticket's own category, or `bug` where it has none and is of the bug type, and nothing is read from a parent; the category is today's, not the one the ticket had at the time. Left out, every ticket counts. The dropped claims and sessions are narrowed the same way. Any other name, and a blank one, is a `400`: `"<name>" is not a category - feature, bug or none` |
| GET | `/reports/velocity` | How many increments and epics shipped in each period of a range: `{ from, to, bucketMinutes, buckets, totals, meanPerBucket }`. Shipped is an issue's `closedAt` falling in a period, half-open `[start, end)`; a deferred column never counts, nor does a list's todo. An increment is an issue with no children of its own and an epic is an issue of type `epic` or a `work` ticket with children, so an epic with none counts as both and a `work` ticket with none is an increment alone. `buckets` are `{ start, end, increments, epics }`, oldest first, the last ending at `to` and the first possibly short; `totals` and `meanPerBucket` (each total over the range's length in periods, unrounded) are `{ increments, epics }`. Counts only: no row names an issue. `from`/`to` as on `flow`, `project` repeatable, `bucketMinutes` 1-10080 (default 240). `400` for an unparseable or inverted bound, an unknown `project`, a `bucketMinutes` outside its range, or more than 1000 periods. Open to a key |
| GET | `/reports/rework` | How much work came back, for a window and the window before it of the same length, per project (key order) and for the board: `{ from, to, previousFrom, previousTo, projects, board }`, each row `{ projectId, key, current, previous }` (`projectId` and `key` null on the board). Each period holds `ticketsDone` (leaf tickets whose first move into a terminal column fell in it), `sessionsOnDone` (every session on them, whenever it ran) and `sessionsPerTicketDone` (null when none done), `erroredNoSpend` (errored sessions with four zero token counts that ended in it, on any issue) with `erroredNoSpendTop` (up to three `{ key, count }`, most first), and `pullRequests`: null for a project that lands on the trunk, and for a board with none that do ("none, not zero"), otherwise `merged`, `fixUpSessions`, `fixUpCostUsd`, `fixUpUnpriced`, `builds`, `conflicts` and each of the four per merged pull request (null when none merged). Counts, dollars and issue keys only |
| GET | `/reports/decisions` | How many decisions a person owed across a window, how long the oldest waited, and who answered them, per board project (key order) and for the board: `{ from, to, stepMinutes, projects, board }`, each row `{ projectId, key, limit, steps, window }` (`projectId`, `key` and `limit` null on the board). A step is `{ start, end, questions, pullRequests, oldestWaitSeconds }`: what stood waiting on a person at `end` (the window's end for the last), by the rule the board health bars read, so at an instant both read the two agree; `oldestWaitSeconds` is null when nothing waited. Nothing waits at a step its issue was paused at, and `oldestWaitSeconds`, `medianWaitSeconds` and `p90WaitSeconds` leave paused time out; `asked`, `answered` and `lapsed` do not change. A step is an hour up to forty-eight hours and a day past it (`stepMinutes`). The window holds `asked`, `answered` and `lapsed` (each by its own instant inside `[from, to)`; a lapse is no answer), `settled` (questions the board settled inside `[from, to)`) and `overturned` (of those, the ones a person has overturned, at any time up to the read), `medianWaitSeconds` and `p90WaitSeconds` (asked to answered, whole seconds, null when none), `answeredBy` (`{ name, kind, count }`, most first, kind `person`, `key` or `unknown` for a note that recorded none), `approved` (pull requests moved out of the review column into a protected column) and `approvedBy` (the same shape, with kind `board` and name `Hatch` for the approve hop, and `unknown` for a name no person or key has). `reasons` counts the questions asked in the window by the reason the asker gave: always six `{ reason, count }` entries, `user-sees`, `money`, `privacy-law`, `hard-to-undo`, `person-only` and then a null `reason` for none given, zeros included, and they add up to `asked`. The board row adds the project rows; its median and 90th percentile are over every wait pooled. Counts, seconds and names only |
| GET | `/reports/wip` | How full each WIP (work in progress) slice was across a window, how much of it was exempt, and how many runners sat idle: `{ from, to, stepMinutes, steps, slices }`. House-wide, as the limit is: there is no project parameter, a caller's own project scope is ignored, and only counts leave. `steps` are `{ start, end, idleRunners }` and each slice is `{ types, steps }`, whose steps line up with them one for one, each `{ load, parked, limit, perRunner, runners, atLimit }`. A step is read at its `end` (the window's end for the last), an hour up to forty-eight hours and a day past it (`stepMinutes`); `from` and `to` default to the seven days ending now, and a bound that is not an instant, an inverted range, or more than 1000 steps is a 400. `load` is what the live WIP count would have said: the slice's issue types standing in a WIP column (flagged, neither deferred nor terminal) at that instant, exempt ones dropped, one per line of the tree; a `work` ticket is in `epic` where it has children and in `story,bug` where it has none. `parked` (the field keeps its old name) is the exempt issues that gave their slot back, one per line, so `load + parked` is the load before exemption. Exemption is judged at the instant, in this order: human work (the issue's own newest `human_work_changed`, else the nearest ancestor's that is not inherit, else agent), a hold (its own newest `held` or `resumed`), and an open question on the issue or an ancestor, at `hold`, or at any level on a dangerous issue; a question's level is the one it held at the instant, read back through `question_level_changed`. `limit` is the slice's limit as it is stored today, null where none is set (and `atLimit` is then false); where it is a multiple of runners, `perRunner` is the multiple and `runners` the runners not gone at that instant that could take one of the load's issues, the limit being the multiple times at least one runner. `atLimit` is a limit set and `load` at or past it. `idleRunners` is one number a step, the same for both slices: runners, whoever may see them, whose state at the instant was running or stopping and that held no claim. Known gaps, since the trail does not hold them: the no-runner and every-child-exempt reasons, stall let-goes, a pause, a feeder column's claimed work, a claim exempting an issue, and human work an issue was born with are not judged; the WIP columns, the limits, the tree's shape (and so which slice counts a `work` ticket), the omissions and tags runners declare, and which issues are dangerous are today's, not the instant's; a runner with no state record at an instant is not counted |
| GET | `/reports/time-split` | How the time of finished tickets split between an agent working on them and six kinds of waiting, per project (key order) and for the board: `{ from, to, projects, board, tickets }`. Each row is `{ projectId, key, tickets, reasons }` (`projectId` and `key` null on the board) and each reason `{ reason, totalHours, share, medianHours }`, one per reason in the order below: `totalHours` is the row's seconds on that reason over 3600 to two places, `share` the fraction of the row's span time less the time parked, and `medianHours` the median over the row's tickets, zero for a ticket with none and null for a row with no tickets. The board row sums the project rows and reads its medians over every ticket pooled. `tickets` lists each ticket counted, oldest finish first, as `{ key, title, spanStart, spanEnd, seconds }`, where `seconds` holds whole seconds under all seven reasons and adds to the span's seconds less the time parked, exactly. A ticket's span runs from its first entry into a section column (flagged WIP, neither deferred nor terminal) to its first entry into a terminal column. A ticket counts when it is a leaf of a board type that first finished inside `[from, to)`; a reopened one does not count again, and one that never stood in the section before finishing, whose span is under a second, or that was parked for the whole of it, is left out. A ticket is parked while it is paused - by its own priority, one above it or its project's - in a column that is neither deferred nor terminal; parked time goes to no reason, even with a claim open, while a paused ticket in a deferred column still counts under `person`. The span is cut at every instant an input changes and each piece goes to the first reason that holds at its start: `agent`, a claim on the ticket is open (not capped by the runner's state); `person`, human work, a hold or a parking question, an open `build` level question while it awaits review, a pull request waiting on a person, a deferred column, the column before a terminal one where nothing merges, or standing before the section while the project's decisions limit is met (stories and bugs; a question or pull request of a parked issue does not count against it); `dependency`, left of implementation with an unmet blocker on the ticket or an ancestor or with the parent also left of implementation, or a ready date not yet come; `wip`, standing before the section while its type's slice was at the limit (a `work` ticket, timed only with no children, counts as a story; tasks have no slice, and a span begins at section entry, so this is only time after a send-back); `build`, a remote's newest build verdict is pending; `train`, standing in a column that merges its pull request; `runner`, none of the above. The rows are the caller's own: a project the caller cannot see has no row and no ticket, while a parent, a blocker or another ticket's claim is read house-wide, and only counts, seconds, keys and titles of visible tickets leave. `from` and `to` default to the seven days ending now; `projectId` is repeatable and an id naming no project is no refusal; `type` narrows to one issue type. A bound that is not an instant, an inverted range, or a `type` that is not a board type is a 400. There is no step cap. Known gaps, since the trail does not hold them: a runner's declarations, past limits (the decisions and WIP limits are today's), an epic's own limit, sibling and shared-branch waits and stall let-goes are not judged; a ready date is read at the instant, though the board gates by the day in the caller's zone; a ready date an issue was born with is not known; a claim is not capped by the runner's state; and the WIP read behind `wip` begins no earlier than 1000 days before `to`, so a send-back older than that is never read as full `category` (`feature`, `bug` or `none`) keeps the tickets that count as it: a ticket's own category, or `bug` where it has none and is of the bug type, and nothing is read from a parent; the category is today's, not the one the ticket had at the time. Left out, every ticket counts. Any other name, and a blank one, is a `400`: `"<name>" is not a category - feature, bug or none` |
| GET | `/reports/time-split/weeks` | The hours finished tickets had waited on a person, week by week, for the last twelve weeks: `{ weeks }`, oldest first, the current week last, each `{ from, to, finished, personHours, tickets, waited, share, firstPass }`. A week runs from Monday 00:00 UTC to the next. `tickets` counts the tickets `/reports/time-split` counts for that week, `waited` those with any time on `person`, `personHours` their `person` seconds over 3600 to two places, and `share` the fraction of their span time that was `person`, zero with no tickets. A week with nothing finished is all zeros. `finished` is false for the week that is not over. A finished week is kept per project an hour after it ends and is not worked out again, so a later settings change does not alter it and it can then differ from `/reports/time-split`. `firstPass` is true for the week the board's part made its first pass, and always false for a caller who does not see the whole board. `projectId` is repeatable and an id naming no project is no refusal. Open to a key |
| GET | `/reports/changelog` | Closed work, bucketed over a range rather than split by day - `level` is `epic` (closed top-level epics, the default) or `story` (closed stories grouped under their nearest epic). A `work` ticket is an epic where it has children and a story where it has none. `bucket` is `hour`, `day`, `week` or `month` (day by default), aligned to the reader's own clock with `offsetMinutes`. `from`/`to` default to the changelog feed's own fourteen days; `projectId` is repeatable. `stories` answers empty until a later story; `loose`, at `level=epic`, carries closed bugs, parentless stories and childless parentless `work` tickets with `priority` |
| GET | `/reports/activity` | One actor's events in a range: `{ actor, from, to, total, kinds, issues, events, truncated, bucket, offsetMinutes, series, sessions, estimate }`. `actor` is required and matched exactly; `from`/`to` default to the fourteen days ending now, `from` clamped forward to the first event; `projectId` is repeatable. `offsetMinutes` (default 0, -1440 to 1440), `gap` (default 30, 1-1440 minutes) and `lead` (default 15, 0-240 minutes) shape `sessions`; `window` (default 3, 1-90 days) shapes `series`'s rolling mean. `includeKeys` (default `false`) adds, for an `actor` that is a person, the events under that person's own keys that a hand typed rather than the loop - a heuristic read off the trail (outside any work-log session of the issue, and outside a `claim_taken` not yet released) - each row marked `viaKey`. `total`, `kinds` (per kind, most first), `issues` (one card per issue touched, with `first`, `last`, `count`, `kinds`), `series` (one point per bucket, oldest first, with rolling means) and `sessions` (newest `from` first, with `estimatedMinutes`) cover every event in range; `events` is the newest 500 with their payloads, and `truncated` says more existed. `bucket` is the size the server chose (`hour` or `day`, the work log's own rule), and `estimate` carries the session totals beside the parameters they were computed with. An actor no row answers to answers empty. `400` for a blank `actor`, an unparseable or inverted bound, an out-of-range `offsetMinutes`/`gap`/`lead`/`window`, an unknown `projectId`, or too many buckets for the range. Open to a key |
| GET | `/reports/consumption` | What each issue matching the filter - and everything beneath it - consumed in a window: tokens, notional USD and runner time, as `{ from, to, type, sort, limit, matched, totals, firstSessionAt, lastSessionAt, rows, history, category }`. `type` is one of the issue types or `all` (default `epic`, which also lists each `work` ticket with children; `work` lists every work ticket); `sort` is `activity` (default, `lastSessionAt` descending), `tokens`, `cost` (rows with nothing priced last) or `time`; `limit` is 1-500 (default 100) and caps `rows` only - `matched`, `totals`, `firstSessionAt` and `lastSessionAt` cover the whole filter. `statusId` and `projectId` are repeatable. A row's own `totals` is its subtree's in-window sum; a sub-epic is its own row and inside its parent's, and `totals`/`history` count each session once. `400`s, in order: a bad range bound, an offset outside +-1440 minutes, an unrecognised `type`, `sort` or an id in `statusId` or `projectId` that does not exist, or a `limit` outside 1-500. Open to a key `category` (`feature`, `bug` or `none`) counts only the sessions run on tickets that count as it - a ticket's own category, or `bug` where it has none and is of the bug type - so the totals for the three add up to the total with none; the rows keep the `type` filter and lose only cost, so `category=bug` with the default type lists each epic with what bug fixes beneath it cost, and an epic with none is no row. The answer echoes it as `category`, `null` when left out; a blank value reads as left out. An unrecognised `category` is a `400` after the `type` and before the `sort`: `"<name>" is not a category - feature, bug or none` |
| GET | `/reports/consumption.csv` | The same filter as `/reports/consumption`, with no `limit` at all - every matching row, uncapped, as `consumption-<from date>-<to date>.csv`: UTF-8 with a byte-order mark, a header row, CRLF line ends, RFC 4180 quoting. Columns: `key, title, type, project, statusId, parentKey, sessions, errors, inputTokens, outputTokens, cacheCreationTokens, cacheReadTokens, totalTokens, costUsd, unpricedSessions, runnerMs, firstSessionAt, lastSessionAt`; `costUsd` is empty rather than `0` on a row with nothing priced. The same `400`s as the JSON route, in the same order, minus the limit step. Open to a key `category` as on the JSON route, with the same `400` |
| GET | `/utilization` | The caller's own Claude headroom - the battery in the nav strip |
| GET | `/attention` | What the loop is waiting on a person for, in one request. Among its lists, `standingTrains` holds the key of every project whose merge train is standing, by key, for the projects the caller may see: the projects `GET /trains` gives the lamp `standing`, decided by the same function. It adds to no count and lights the control for nothing; the train button's pip reads it. Empty, not absent, on every board shape, and absent from a board that predates it. It folds one scan load and one issue tree that it shares with `GET /work/queue` for up to `Hatch:ReviewShareSeconds` (default 5; `0` turns sharing off), until a write to anything either reads, so the work-in-progress meter may trail a claim by that long; the claim lineage and the playbooks are laid over it for the caller afterwards. A claim take and `GET /work/next` never use the shared copy. `part` is the board's part as `GET /parts/board` gives its `state` (`{ on, stopped, why, lastLookAt, lastPassAt }`), for an admin whose scope is every project, and `null` for everybody else; it adds to no count here, and is absent from a board that predates it. `parkedOnBallot` is how many parked questions are on the Ballot all the same, a session's split nobody has seen or a day to look again that has come, each counted once; they are not among `questions`, and only the **Answer on the Ballot** row counts them. |

All nine a key's. `timeline` takes `from`, `to` (default the ninety days
ending now), a repeatable `projectId` and `createdBy`; `cumulative-flow`
takes `from`/`to`, the same ninety-day default, plus a repeatable `project`,
and 400s an unknown key; `flow` takes `from`/`to` the same way, plus a
repeatable `projectId` and `type`, and 400s an unknown `type`. `velocity` takes `from`/`to` the same way, a repeatable `project` (400s an unknown key, as `cumulative-flow` does) and `bucketMinutes`, and counts what closed in each period of that length, laid back from `to`. On `timeline`,
`flow` and `rework`, a `projectId` naming no project contributes nothing and is
not a refusal - unlike `changelog`'s own, below. `rework` takes `from`/`to` with a default of the **seven** days ending now, and
a repeatable `projectId`. It does not clamp `from` to the first issue, so the window before is as long as
the window; that window starts no earlier than the first issue, and a bad or inverted bound is a 400.
A pull request is merged at a ticket's first move marked `merged` with no `with`, since a task carried in
with its story's merge has no pull request of its own. `decisions` takes `from`/`to` with a default of the **seven** days ending now and a repeatable `projectId`
that, like `rework`'s, narrows the rows and the board and contributes nothing when it names no project the
caller sees. It answers a 400 for a bad or inverted bound, and for a range of more than 1000 steps - hourly
steps up to forty-eight hours, daily past it - before it reads anything. `limit` is the project's decisions
limit as it stands today: no history of it is kept, so an earlier step is not read against an earlier limit.
At the end of the window a pull request held by a conflict or a failed build counts in the last step, since
the read has the board health bars' past-instant rule and not the live attention count; the live tile leaves
it out. `changelog` takes `from`/`to`
(default the **fourteen** days ending now), a repeatable `projectId`,
`bucket` (default `day`),
`offsetMinutes` (-1440..1440), `level` (`epic`, the default, or `story`) and
`loose` (`true` or `false`, trimmed/case-insensitive, default `false`), and
400s a bad range bound, an offset outside +-1440 minutes, an unrecognised
bucket name, a `level` other than `epic` or `story`, a `loose` other than
`true` or `false`, or any id in `projectId` that does not exist - in that order.
None of the four queries is itself bounded by the range - the fold needs an
issue's first move even where it falls outside it - but the ranges' bounds
are. `utilization` answers a
`UtilizationReading(State, ReadAt, ReceivedAt, Limits, Runners)` off whatever this
caller's own runners last reported on their own heartbeat, never the
account's endpoint directly, and `204`s for a caller with no runner ever
reporting one, which is the ordinary state for a fresh install rather than
an error. `ReadAt` is the runner's own word for when it read the account;
`ReceivedAt` is Hatch's own clock at the moment that reading last actually
changed, and `State` is judged on it. `Runners` is the panel behind that
headline: one `UtilizationRunner(Name, Live, State, ReadAt, ReceivedAt, Limits, Source, ProbeOff)`
per runner of the caller's that is live now, plus the one runner whose own
reading is the headline even once it is no longer live, so the headline is
never unexplained. A runner that is up but has reported nothing of its own
carries `Live: true` with the other six fields null, which is how a client
tells "no reading yet" from "not linked" without a second field. Another
person's runners, and an ownerless key's, never appear.

`attention` is the one request the nav strip's badge and panel both draw
from, since two polls a poll interval apart would show a lit control beside
an empty list. It answers an `AttentionDto`: open questions waiting on
somebody, pull requests in review split into plain reviews, conflicts, and
failing builds, how many sit in review with no pull request at all (not one
that declared no code, or has a pull request written and waiting to be opened), the
issues in review that declared they were finished with no code and wait for a
person to close them (`noCodeHeld`) - not one that is pre-approved or in a
project with the no-code setting on, which the close hop carries - the
review column's issues whose branch is a contribution's, conflicted or with a
failed build, in a project with the runners-work-contributions setting off
(`contributionsHeld`: `key`, `title`, `type`, `pullRequestUrl`, a `sentence`
saying what is wrong, and the `originInstance` and `originKey` it was mirrored
from, null for one filed here) - listed there and not under `conflicts`,
`failingBuilds` or `reviewsHeldBack`, since a person acts on it - the
merge column's own held-back and still-progressing rows, trunk-landing rows
the judge holds, failing trunk builds, exhausted runners, the current failures of the runners
the caller is sent (`runnerFailures`: `name`, `where`, `kind`, `why` and `beganAt`,
longest-standing first, `[]` when there is none and whatever the board's shape - a
person is sent those of runners whose key is theirs, an admin also those of runners
whose key belongs to nobody, everybody all of them where the wall is off, and a key
what its owner would be, one that belongs to nobody only those of runners that do;
unlike an exhausted runner, each counts towards the badge), and the
deadlocked rows the dispatcher's own scan flags - an issue waiting, directly
or through a chain, on something itself waiting on it, or a pre-approved issue
in review that no hop will carry because it has no pull request recorded (its
sentence names `hatch pr`), with everything waiting on that one - and the backup's
own trouble (`backup`), null when `Hatch__BackupPath` is unset or the
backup is healthy. `waitingOnARunner` lists the issues whose next move is
clear but that no live runner can take, because every live runner's own
declaration folds it on the model it runs on, on a development dependency
its project's repository asks for, on signing, or on a forge that fails - a move whose ticket requires its local
model, and that no live runner lists, reads `requires <id> locally - no live
runner lists it`, and one on a project that allows only signed commits, where no
live runner's signing is `works`, reads `no live runner signs its commits` (a
live runner that never said counts as not signing), and a step that ends in a pull
request, where every live runner has said its forge `fails`, reads `no live runner
can open a pull request` (a live runner that never said is not judged); each entry carries `key`, `title`, `type`,
`move` (the column the move starts from) and `missing` (what no live runner
has), ordered by tier and then rank, and the list is empty when no runner is
live. `trainStalled` lists the projects whose merge train has passed over every
live runner eligible to drive it while the head stayed on one issue, ordered by
project key. A runner that keeps checking in is still counted as passed over,
and is not elected to that head again until another eligible runner has been passed
over in turn, or no other is live. A project with a live eligible runner the train has not yet tried is not
listed. Each entry carries `projectKey`, `projectName`, `passedOverRunner`,
`electedRunner` (null when no other runner was eligible), `headKey` (the issue
at the head of the train), `at` and `reason` (the head issue's newest comment,
which a driver that skips a head writes, or null when it has none). It is
empty, not null, when no train is stalled, and the panel draws nothing for an
empty list; unlike `waitingOnARunner` it is not counted, since the row clears
only when the head moves on. `unelectedDrivers` lists the projects whose merge
train a runner that was not its elected driver has been acting on for longer than
the runner-gone bound, ordered by project key. It reads the project's stored last
act alone: the last act was not elected, the run of such acts, from its first to
its newest, outlasted the bound, and the newest act is under two hours old. A
single act never lists. Each entry carries `projectKey`, `projectName`,
`runner` (who acted), `electedRunner` (the elected driver now, null when none
is elected), `act` (one of `merged`, `brought-current`, `pushed-back`,
`opened-pull-request` or `landed`), `issueKey` (the ticket the act was on,
null once it is gone), `at` (the newest act) and `since` (when the run began).
It is empty, not null, when there is none, a reader sees only the projects they
may see, and unlike `trainStalled` it is counted and lights the control, with
no pill. `runnerCapacity`
lists the projects whose clear implementation steps no live runner, or only
one, can take - always computed, with no query flag - ordered by project key;
each entry carries `projectKey`, `steps` (how many clear implementation steps
the project has), `keys` (the first ten, in rank order), `takers` (the union
of runners able to take at least one of them - zero or one name, never more,
since a project with two or more is not listed at all) and `reasons` (one
`{runner, reason}` per live runner outside `takers`, from the project's
highest-ranked step that runner cannot take). Empty, not null, when nothing
qualifies or no runner is live. `stalled` lists every issue, outside a
terminal or deferred column, that a person has held or the board has marked
stalled, in board order (column, then rank, then id), whatever the board's
shape; each entry carries `key`, `title`, `type`, `stalledAt` (null when it is
only held), `stalledWhy`, `held`, `letGo` (how many times in a row the loop let
it go, 0 when it is not marked stalled), `sentence` (the queue's own words for
why it is folded, null when nothing folds it now) and `kind`: `person` when
only a person can move it on - held, stalled on a board that never resumes, or
stalled past the window at the resume limit - and `loop` when the board
resumes it by itself. `stallResumeSeconds` is the board's resume window, 0 when
it never resumes one. `stalled` is empty, not null, when there is none.
`heldAtProjectLine` lists the issues you can see that the loop would carry now
if every level and pull they inherit were honoured, and does not, because the
level or pull comes from another project whose setter has no say there: an
issue in review with a clean branch under a pre-approved ancestor, one in a
column marked for express under an express ancestor, or a child left of
implementation under a parent in progress, each in another project. Only an
issue held for nothing but that is listed - one a claim, a dependency or a full
column already holds is not. Each entry carries `key`, `title`, `type`,
`projectKey` (the issue's own project, the one whose approver is needed) and
`sentence` (the queue's own words). Where the ancestor is outside your scope the
sentence names no key, only "an ancestor in another project" or "its parent in
another project". An entry leaves when an approver of `projectKey` sets the level
on the issue itself, or when the issue moves; a child held for its parent's pull
has no level to set, so it leaves only by a move. It is in the queue's order,
and empty, not null, whatever the board's shape. It is not counted here.
`humanWork` lists every issue you can see that is human work and open: its
effective [human work](issues#human-work) is `human`, and its column is neither
terminal nor deferred. A `local` issue, and a child that inherits `local`, is not
listed. Each entry carries `key`, `title`, `type` and `from`: the key of the
ancestor the value was inherited from, or null when it is the issue's own. An
issue under an ancestor outside your scope is still listed, since it is still
human work, but `from` reads null: that ancestor is never named. Entries come in
board order - column, then rank, then id - and the list is empty, not null,
whatever the board's shape. It is not counted here.
`findings` lists every open [goose](the-goose#findings) finding you may see,
longest-standing first (`beganAt`, then `id`); each entry carries `id`, `check`,
`projectKey` (null where the check names no project), `sentence`, `beganAt`,
`openedAt`, `bugIssueKey` (null until a bug is filed from it) and `issueKey`,
the issue the finding is about, or null when it is about the project - derived
when read, from the finding's token being a key in its own project, and never
stored. A caller whose scope is narrowed gets only the findings naming a project
they can see, and never one that names none. It is empty, not null, whatever the
board's shape. `goose` is the goose's own state: `lastSweepAt` (null when no run
is stored), `intervalSeconds` and `stopped`, true when the newest run's last
sweep is older than three intervals - or, with no run stored, when the server
has been up that long. The read judges `stopped` by its own clock, and the sweep
never writes it. It is answered to every caller whatever their scope. Both are
omitted by a server that predates them, so a client reads an absent field as
none found and a goose that is running.

**Refusals.** None beyond the ordinary ones - every route in this group is
a read with no body to reject.

### The goose

The server's own sweep of the board, and the record it keeps of each one. See
[The goose](the-goose) for what a sweep is and how to read a run.

| Method | Path | What it does |
|---|---|---|
| GET | `/goose/runs` | Runs newest first by last sweep, as `[{ id, firstRanAt, lastRanAt, sweeps, longestMs, checks, checksFailed }]`, without the per-check detail: `checks` is how many entries the run holds and `checksFailed` how many of them threw. `limit` is 1-200 (default 50); a value outside it is clamped. A caller whose scope is not every project reads `[]`. Open to a key |
| GET | `/goose/runs/{id}` | One run with its detail: the same fields and `entries`, one per check in the order the checks ran, each `{ check, looked, concluded, failed, error }`. `404` for an id that is not there, and for every id when the caller's scope is not every project - a run holds what was seen in all of them. Open to a key |
| GET | `/goose/findings` | Findings, open ones first (longest-standing first), then closed ones (newest first), as `[{ id, check, subject, projectKey, sentence, evidence, beganAt, openedAt, closedAt, bugIssueKey }]`, `evidence` a list of `{ label, value }`. `?open=true` narrows it to the open ones. A finding that names a project is left out for a caller who cannot see it; one that names none is only in an unbounded caller's list. Open to a key |
| GET | `/goose/actions` | What the board did by itself, newest first (a pause before a question at the same instant), as `[{ kind, at, state, line, runner, where, endedAt, issueKey, issueTitle, runners, answer, answeredBy }]`. `kind` is `pause` or `question`. A **pause** is the board holding a runner: `state` is `standing` while the pause is in force and `ended` once it is not, `at` is when it began, `line` its reason, `runner` and `where` the runner and its checkout, and `endedAt` when it was last seen standing; nothing records who lifted it. A **question** is a human-work question the board asked after runners recused from a ticket: `state` is `open`, `answered` or `settled`, `at` is when it was asked, `line` its first line, `issueKey` and `issueTitle` the ticket, `runners` the runners it quotes, and `answer` and `answeredBy` the latest answer. `settled` is a question the board settled itself, above `hold`, that nobody has answered: `answer` is the option it went ahead on and `answeredBy` is `Hatch`. Fields that do not belong to a kind are `null`. A standing pause or open question is always listed; an ended, answered or settled one only while its end, answer or settling is within `GooseKeepDays` days (0 keeps all). A pause on a runner the caller may not see (as on `/runners`) is left out, and so is a question on a ticket in a project the caller cannot see. Open to a key |
| POST | `/goose/findings/{id}/bug` | Files a bug from a finding and stores it on the finding, then answers the bug as an issue. The body is optional: `priority`, `statusId` and `preApproval` as on `/trunk-builds/{id}/bug` for a person (expedited, `inherit` for pre-approval - a named `none` is a real level - and the leftmost column by default; `preapproved` takes an owner or approver of the project), and `projectKey`. The bug goes to the finding's own project; a finding that names none needs `projectKey`. A second call answers the bug already filed. Refused to a key |

**Refusals.** `404` as above; nothing else beyond the ordinary ones.

The bug's text is the board's own, so it is stored as the bug's Specification, names no writer and leaves the description empty.

`POST /goose/findings/{id}/bug` is a person's press, so a key is refused it with
`403 key_not_accepted`. Its refusals are `404` for a finding that is missing or
that names a project the caller cannot see; `400` for a `projectKey` that names a
project other than the finding's own, for a finding that names no project and
comes with no `projectKey`, for one that comes with a project the caller cannot
see, and for an unknown `priority` or `preApproval`; `403` for `preapproved`
from someone who is not an owner or approver of the project; and the ordinary
column refusals for `statusId`. A closed finding is filed like an open one.

### Parts

The board's part: one standing helper that looks at the board on a clock and keeps a
small notebook of what it is watching. These routes set it, let a person ask it to
look, correct and delete from its notebook, and read back what it has done. The
runner the settings name takes each pass and ends it.

Once a minute, while a runner is named, the board decides with code alone whether the
part is due to think: a person asked, a time in its notebook has come, or something it
watches has changed (the waiting list, a goose finding, an event on a ticket an open
thread names). When it is due it writes a **pass**, holding the text a model is to be
given. When it is not, the look is counted, a run of them in one row. At most one pass
is open, none is made within `gapMinutes` of the last unless a person asked, and no
more than `passesPerDay` in any 24 hours. A pass nobody finishes in 15 minutes ends
`lost`, and what woke it wakes the next. Passes and looks are kept as long as the
goose's runs are (`Hatch__GooseKeepDays`), and the newest `done` or `refused` pass
however old.

| Method | Path | What it does |
|---|---|---|
| GET | `/parts/board` | The part's settings as `{ name, runner, glanceModel, lookModel, gapMinutes, passesPerDay, askedAt, askedBy }`. `runner` is the name of the key that works it, or `null` when it is off. Where nothing has been set it reads as the defaults, off: `gapMinutes` 15 and `passesPerDay` 48. `askedAt` and `askedBy` say when a person asked for a look that no pass has taken yet, and who. It also carries `lastPass` (the newest ended pass) and `openPass`, each as a row of `/parts/board/passes` or `null`, and `lastLookAt`. `state` is the board's one judgement of whether the part has stopped, as `{ on, stopped, why, lastLookAt, lastPassAt }`: `on` is whether a runner is named, `stopped` is true when the runner's key is revoked, expired or gone, when the job has not looked for over three minutes (measured from the latest of the last look, the server's start and when the part was switched on), or when a pass made since the part was switched on has stood 30 minutes, open or lost, with no runner having finished one after it; `why` is a sentence then and `null` otherwise. A part that is off is never stopped, and an old last pass alone is not stopping: a quiet board makes none. `runnerTakes` is `{ state, why }`, whether the runner takes passes, read from its live sessions: `takes` where one says it can; else `cannot` where one says why, and `why` carries the first such reason; else `too-old` where it has live sessions that never said; else `away`, which a revoked key also reads as. `why` is null for every state but `cannot`, and `runnerTakes` is null while the part is off. `PUT` answers it too. Open to a key. `404` for a caller whose scope is not every project |
| PUT | `/parts/board` | Replaces the settings whole and makes the row the first time; body `{ runner, glanceModel, lookModel, gapMinutes, passesPerDay }`, answered as `GET` is. `runner` is the name of a live key, or `null` for off; a number left out is its default. An admin's alone, and no key's. `400` with one sentence for an unknown or revoked runner, for a runner without both models, for a model name over 100 characters, for `gapMinutes` outside 1 to 1440 and for `passesPerDay` outside 1 to 1000. Naming no runner, or a different one, ends an open pass as `lost`. `404` for a caller whose scope is not every project |
| POST | `/parts/board/look` | A person asks the part to look, and answers `202`. The next look makes a pass, without waiting out the gap; where a pass is open it waits for that one to end. A person's alone: a key is refused with `403` `key_not_accepted`. `409` with one sentence when the part is off or the day's passes are used. `404` for a caller whose scope is not every project |
| GET | `/parts/board/passes` | The passes, newest first, without their texts, as `[{ id, createdAt, wokeBy: [{ kind, sentence }], stage, takenAt, endedAt, outcome, why, glanceModel, glanceTokens, glanceCost, lookModel, lookTokens, lookCost }]`. `kind` is `change`, `time` or `person`; `stage` is `glance` or `look`; `outcome` is `done`, `refused`, `failed`, `lost`, or `null` while open. `?limit=` is 50 unless given, at most 200. Open to a key. `404` for a caller whose scope is not every project |
| GET | `/parts/board/looks` | The runs of looks that made no pass, newest first, as `[{ id, firstAt, lastAt, looks }]`. `?limit=` as for passes. Open to a key. `404` for a caller whose scope is not every project |
| GET | `/parts/board/actions` | The kinds of action the part may propose, as `[{ kind, words, undoable, level, setBy, setAt, last30Days: { pressed, refused, ranOut, doneAlone, undone } }]`. `level` is `say`, `propose`, `do-and-report` or `do`, and reads `propose` where no admin has set it. `last30Days` counts the proposals that ended in the last 30 days by their stored state; `ranOut` is the `expired` and the `stale` ones. Open to a key. `404` for a caller whose scope is not every project |
| PUT | `/parts/board/actions/{kind}/level` | An admin sets how far the part may go with a kind; body `{ level }`, answered as one row of `GET /parts/board/actions`. An admin's alone, and no key's: a key is refused. `400` with one sentence for an unknown level, and for a level above `propose` on a kind that has no undo; `404` for an unknown kind, and for a caller whose scope is not every project |
| GET | `/parts/proposals` | The proposals still open, oldest first; or with `?state=done-alone`, what the part did by itself in the last 30 days and nobody has put back, newest first, so each has an id to undo. Any other `state` is `400`. Rows are `[{ id, kind, words, ticket, title, sentence, reason, forPerson, state, createdAt, expiresAt, endedAt, endedBy, endedWhy }]`; `ticket` is null, and `title` empty, for a proposal about a project, a runner's paused session or a goose finding, whose `sentence` says what it is about. A person's alone: a key is refused with `403` `key_not_accepted`. `404` for a caller whose scope is not every project |
| POST | `/parts/proposals/{id}/press` | A person answers a proposal; body `{ choice }`, `do` or `no`. `do` does it in the person's name, once however many presses race; `no` ends it and keeps the part from proposing the kind on that ticket again while it stays in its column. Answers `{ done, why, proposal }`. `409` with the same shape and a sentence in `why` where nothing was done: the proposal had already ended, or the ticket's column or its human work changed since (the proposal then ends `stale`). `403` where the person may not do it (the role, or the ticket's project in their scope), leaving it open. `400` for another `choice`; `404` for no proposal. A person's alone: a key is refused with `403` `key_not_accepted` |
| POST | `/parts/proposals/{id}/undo` | A person puts back what the part did by itself (a proposal in the state `done-alone`), in their name, where the ticket is still as the part left it. Answers as the press does; the proposal ends `undone`. `409` where it was not done alone, or the ticket has changed; `403` and `404` as for a press. A person's alone |
| GET | `/parts/passes/{id}` | One pass whole: `{ pass, head, glanceText, glanceAnswer, lookText, lookAnswer, notebookBefore, notebookAfter, say, proposals, read, seen, seenEventId }`, `pass` being its row from the list. The texts are exactly as stored; `glanceText` is `head` followed by the notebook it was given. Open to a key. `404` for a pass that does not exist, and for a caller whose scope is not every project |
| GET | `/parts/passes/next` | The part's runner takes a pass: `?wait=` is seconds, at most 25. Answers the oldest open pass nobody has taken and made under 15 minutes ago, as `{ id, stage, model, text }` - a `glance` on the part's glance model, or a `look` on the look model it names now - or `204` when the wait ends. A pass is taken once, however many polls race for it, and one queued through the same copy of the API wakes a wait at once. A key's alone: `403` for a person, and for a key that is not the part's runner or while the part is off. `404` for a key whose scope is not every project |
| POST | `/parts/passes/{id}/end` | The runner ends the stage it was handed, `{ "stage": "glance", "outcome": "answered", "answer": "...", "error": null, "tokens": 0, "cost": 0 }`, `outcome` one of `answered`, `failed` or `lost`, and answers `{ outcome, why, longerLook }`. The answer is stored as sent, then checked: one JSON object with exactly the arrays `notebook`, `say`, `propose` and `read`, inside one code fence or none. A good one changes the notebook, and a glance that asked to `read` tickets queues a longer look (`longerLook` true, `outcome` null). A bad one ends the pass `refused` with a sentence in `why`, and changes nothing more; so does a `propose` of a kind the part has none of. A good one's `propose` becomes proposals, or is done where the kind's level lets it (see `/parts/proposals`), and `why` then names any it dropped. `failed` and `lost` end it with `error` as `why`. A second call, or one for a stage the pass has moved past, answers `200` with how the pass stands and changes nothing. `400` for an unknown `stage` or `outcome`, a negative `tokens` or `cost`, `answered` with no answer, or an answer over 100,000 characters; `409` for a pass nobody has taken; `404` for no pass. The same callers as `next` |
| GET | `/parts/board/threads` | What the part is watching, soonest `lookAt` first, as `[{ id, ticket, thing, watching, expects, lookAt, correctedBy, correctedAt, closedAt }]`. Exactly one of `ticket` (a board ticket's key) and `thing` is set. Open threads only; `?all=true` adds closed ones, after the open. A deleted thread is never listed. Open to a key. `404` for a caller whose scope is not every project |
| PATCH | `/parts/board/threads/{id}` | A person's correction; body `{ watching, expects, lookAt }`, each optional, and answers the thread. It records who corrected it and when, and from then on the part cannot reword the thread: it may only close it or move `lookAt`. `lookAt` must be after now and at most 14 days on. A person's alone: a key is refused with `403` `key_not_accepted`. `400` for an empty or over-long text (`watching` and `expects` are at most 500 characters) or a `lookAt` out of bounds, `404` for a thread that is missing or deleted, `409` for a closed one |
| DELETE | `/parts/board/threads/{id}` | A person deletes a thread, open or closed, and answers `204`. The row is kept, marked deleted, so the part is not let open the same thing again at once: a ticket stays shut until it next changes column, and a free-standing thing for 14 days. A person's alone: a key is refused with `403` `key_not_accepted`. `404` for a thread that is missing or already deleted |

**Refusals.** `404` as above for every route; `403` `key_not_accepted` for a key on a route that is a person's or an admin's.

The notebook holds at most 30 open threads. A pass that would leave more is refused whole, and one that closes some as it opens others is judged on the total.

## Who may call what

A key reaches every route of the board's own API (everything under `/api` except sign-in, `people`, `ui-logs` and the routes that take a **person only**). A key that calls one of those gets a
`403`, and that is the gate working as designed, not a misconfiguration -
[People, roles and keys](people-roles-and-keys#runners-and-their-keys) says the same thing
in prose, grouped by what the route does; this list is the route-by-route
version it already points to, and should not repeat or contradict it.

Recounted directly from the `[RequireRole]` attributes - the method's where
it carries one, the class's otherwise (`AssigneeController` is the one file
on this page with both) - there are **67** person-only paths on this page,
across both halves together:

```
PUT    /projects/{id}/repositories
PUT    /projects/{id}/logo
DELETE /projects/{id}/logo
PUT    /projects/{id}/report-note
PUT    /projects/{id}/members/{personId}
DELETE /projects/{id}/members/{personId}
POST   /projects/{id}/claim
PUT    /projects/{id}/landing
PUT    /projects/{id}/playbooks-source
PUT    /projects/{id}/binds-tracker
PUT    /projects/{id}/stories-on-epics
PUT    /projects/{id}/check-approves-merge
PUT    /projects/{id}/no-code-closes
PUT    /projects/{id}/runners-work-contributions
PUT    /projects/{id}/files-contributions
PUT    /projects/{id}/allows-unsigned-commits
PUT    /projects/{id}/keys-pick-models
PUT    /projects/{id}/decisions-limit
PUT    /projects/{id}/question-clock
PUT    /projects/{id}/one-pr-policy
PUT    /projects/{id}/priority
GET    /projects/{id}/ladder
PUT    /projects/{id}/ladder
GET    /projects/{id}/ladder/history
POST   /projects/{id}/ladder/proposals
GET    /projects/{id}/ladder/proposals
GET    /projects/{id}/ladder/proposals/{proposalId}
POST   /projects/{id}/ladder/proposals/{proposalId}/approve
POST   /projects/{id}/ladder/proposals/{proposalId}/reject
PUT    /projects/{id}/reflection
PUT    /projects/{id}/feed
PUT    /projects/{id}/screening
POST   /projects/{id}/reflect
PUT    /statuses/{id}/express-skips
PUT    /statuses/{id}/parent-pulls
PUT    /statuses/{id}/agent-files
PUT    /statuses/{id}/implementation
PUT    /statuses/{id}/protected
PUT    /statuses/{id}/merges-pull-request
PUT    /statuses/{id}/runner-tags
PUT    /wip
PATCH  /issues/{key}/wip
PATCH  /issues/{key}/budget
PUT    /issues/{key}/priority
PUT    /issues/{key}/expedite
PUT    /issues/{key}/look-again
PUT    /issues/{key}/pre-approval
PUT    /issues/{key}/express
PUT    /issues/{key}/local-model
PUT    /issues/{key}/design
PUT    /issues/{key}/trunk-fix
POST   /issues/{key}/designed
PUT    /issues/{key}/split-request
DELETE /issues/{key}/split-request
POST   /issues/{key}/split-request/declined
PUT    /issues/{key}/title-level
PUT    /issues/{key}/hold
PATCH  /issues/{key}/playbook
DELETE /attachments/{id}
PATCH  /runners/{name}
POST   /runners/{name}/order
DELETE /runners/{name}/order
PUT    /runners/{name}/conversations
GET    /settings
PUT    /settings
PATCH  /holidays
PUT    /me/home
POST   /me/readiness-views
PATCH  /me/readiness-views/{id}
DELETE /me/readiness-views/{id}
PUT    /me/readiness-views/opens
PUT    /me/away
DELETE /me/away
PUT    /me/clock
PUT    /me/visits/ambitions
PUT    /me/visits/readiness
GET    /me/chat
GET    /me/chat/workspaces/{id}/suggestion
GET    /me/chat/workspaces/{id}/members
POST   /me/chat/links
POST   /me/chat/links/confirm
PUT    /me/chat/links/{id}
DELETE /me/chat/links/{id}
POST   /backup/run
GET    /serving-builds
POST   /playbooks
PATCH  /playbooks/{id}
DELETE /playbooks/{id}
POST   /conversations
GET    /conversations
GET    /conversations/{id}
GET    /conversations/{id}/events
POST   /conversations/{id}/messages
POST   /conversations/{id}/stop
PATCH  /conversations/{id}
DELETE /conversations/{id}
POST   /conversations/{id}/seen
GET    /conversations/unseen
GET    /conversations/runners
```

Thirty-nine belong to a project, a column, the WIP section, a ticket's own
fields, or attachment delete; the other twenty-one are a runner's own record (now
four - the heartbeat's `PATCH`, the order's `POST`/`DELETE` and the conversation switch),
Hatch's settings on both verbs, the home screen, the clock, the last visit to Ambitions,
a person's own Slack links (seven), running a backup, which builds are serving, and the
three playbook writes. The last eleven are a person's conversations (Conversations, above).

Four writes that look like the same shape are deliberately **not** on this
list, because the attribute itself does not narrow them - the narrowing is
in the action body, against whether the caller is a program at all, the
same guard `work-log`'s own refusal (above, inverted) uses: the tokenless
`DELETE /issues/{key}/claim` (Claims, above), `wipOverride`/a
cross-project `ProjectId` on `PATCH /issues/{key}` (the Issues table,
earlier on this page) and `PUT /issues/{key}/assignee`, which the gate lets a key reach only so that a key
reads `404` for a todo, and which the action then refuses with `403 key_not_accepted` for every issue a key can see, and
`PUT /issues/{key}/human-work`, which the gate lets a key reach and the action narrows to two writes (`local`, and lifting it). A reader scanning only `[RequireRole]` attributes
would miss all four; this page does not, by calling each out in its own group's
prose instead of padding this list with routes that are not, by the
attribute, person-only at all.

One field is an exception of its own: `humanWork` on `POST /issues`, which a key may send as `human` or `local`, so a breakdown can file a story a person must do, or one an agent does itself. Any other name from a key is refused.

The picks are another: `planningModel`, `planningEffort`, `codingModel` and `codingEffort` on `POST /issues`, and `PATCH /issues/{key}/picks`, which a key may use only where the project's `keysPickModels` is on, and then only to set or lower.

## Refusals

- **`400`** - a field or value the body or the query sent is wrong, named
  plainly: `"a verdict is one of pass, fail"`, `"an offset is not negative -
  not -4"`.
- **`401`** - one of two different things behind one code: a key that was
  sent and refused (revoked, or malformed), or no key at all against a
  Hatch whose wall is up and wants one. Neither ever reaches an action - the
  check runs as an authorization filter, before model binding.
- **`403`** - either the route is not one this key may take at all (the
  person-only list above), or the caller is not a live owner or approver of
  the project the move or the edit concerns - a key or a runner never counts
  as either, however it is scoped. The error names the reason in both cases,
  since the caller is already authenticated and the sentence a page shows
  for "this device is not linked to anyone" is not the sentence it shows for
  "you are not an administrator".
- **`404`** - no such issue, no such row, or no such route. An issue key
  nobody filed is a `404`, never an empty issue - none of the shapes on this
  page answer "nothing here" by handing back zeroed fields.
- **`409`** - the state itself refuses the write: a move into a terminal or
  protected column, a live claim already standing, a project that still
  holds issues or still has a playbook naming it, a last owner about to be
  removed, two runners about to share one name.

[`cli-reference`](cli-reference) turns every one of these into one of five
named sentences rather than a raw status code, for the loop and for a
terminal both.
