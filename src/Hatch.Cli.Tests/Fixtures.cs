using System.Text.Json;
using System.Text.Json.Serialization;

namespace Hatch.Cli.Tests;

/// <summary>
/// The wire records the runner reads, built as records rather than as strings of
/// JSON.
/// </summary>
/// <remarks>
/// This is the whole payoff of a shared contract: a fixture that goes stale
/// against the server does not silently deserialise into a dispatch with empty
/// fields, it stops compiling.
/// </remarks>
public static class Fixtures
{
    /// <summary>
    /// How the stub wire writes what it answers with.
    /// </summary>
    /// <remarks>
    /// Reflective, and deliberately not <see cref="HatchClient.Json"/>. That one
    /// resolves through a source-generated table because the shipped binary is
    /// trimmed and reflection is switched off in it (<c>HatchJson</c>) - a
    /// constraint on the client. <see cref="Wire"/> is standing in for the
    /// server, which serialises reflectively, and holding the fixtures to the
    /// client's table would mean registering an array shape in production code
    /// because a test happened to write one.
    /// </remarks>
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public static StatusDto Status(int id, string name, bool terminal = false, bool deferred = false, bool wip = false) =>
        new(id, name, id, terminal, deferred, wip, "#888888");

    public static IssueDto Issue(
        string key, string type = "task", string title = "A ticket", string description = "The brief.",
        string? modelOverride = null, string? effortOverride = null, string? parentKey = null,
        bool expedited = false, string? pullRequestUrl = null, bool express = false, string? priority = null,
        int? wipLimit = null, string? stalledWhy = null, int statusId = 3,
        string? preApproval = null, string? preApprovalFrom = null,
        string? localModel = null, string? localModelFrom = null,
        IReadOnlyList<LandingDto>? landings = null,
        string specification = "", string? specificationWrittenBy = null, string? specificationWrittenByKind = null) =>
        new(
            Key: key, ProjectId: 1, ProjectKey: "AER", Type: type, Title: title, Description: description,
            StatusId: statusId, Rank: 1000, ParentKey: parentKey, ChildKeys: [], DependsOnKeys: [], DependentKeys: [],
            ReadyAt: null, DueAt: null, PullRequestUrl: pullRequestUrl,
            ModelOverride: modelOverride, EffortOverride: effortOverride, Assignee: null,
            CreatedBy: "somebody", CreatedAt: DateTimeOffset.UnixEpoch, UpdatedAt: DateTimeOffset.UnixEpoch,
            Expedited: expedited, Express: express,
            Priority: priority ?? (expedited ? PriorityLevels.ExpeditedName : PriorityLevels.NormalName),
            PreApproval: preApproval ?? (express ? PreApprovalLevels.ExpressName : PreApprovalLevels.NoneName),
            PreApprovalFrom: preApprovalFrom,
            LocalModel: localModel ?? LocalModelLevels.NoneName,
            LocalModelFrom: localModelFrom,
            WipLimit: wipLimit, StalledWhy: stalledWhy, Landings: landings,
            Specification: specification, SpecificationWrittenBy: specificationWrittenBy,
            SpecificationWrittenByKind: specificationWrittenByKind);

    public static IssueCardDto Card(string key, string type = "task", string title = "A child", int statusId = 3) =>
        new(key, "AER", type, title, statusId, 1000, null, null, null);

    public static PlaybookDto Playbook(
        string model = "opus", string effort = "high", int? budget = null, int? briefLimit = null,
        IReadOnlyList<string>? deniedTools = null, bool isCheck = false,
        int? projectId = null, string? projectKey = null, string? projectName = null, int? quietLimitSeconds = null,
        int? maxRunSeconds = null) =>
        new(1, 3, "In Progress", 4, "In Review", [], "any", "Do the thing.", null, model, effort, budget, briefLimit, deniedTools ?? [], isCheck, DateTimeOffset.UnixEpoch, projectId, projectKey, projectName, Source: "board", QuietLimitSeconds: quietLimitSeconds, MaxRunSeconds: maxRunSeconds);

    public static WorkDto Work(
        string key,
        string from = "In Progress",
        string? to = "In Review",
        string? blocked = null,
        IReadOnlyList<QuestionDto>? questions = null,
        IReadOnlyList<IssueCardDto>? children = null,
        IReadOnlyList<WorkRepositoryDto>? repositories = null,
        IssueDto? issue = null,
        string? issueUrl = null,
        bool noLink = false,
        string kind = WorkKinds.Advance,
        IReadOnlyList<CommentDto>? messages = null,
        bool hop = false,
        string? hopKind = null,
        string? hopUnder = null,
        int letGo = 0,
        bool inReview = false,
        SentBackDto? sentBack = null,
        IReadOnlyList<StatusDto>? statuses = null,
        bool isCheck = false,
        string? lastCheckFindings = null,
        string? failStatusName = null,
        string? landing = null,
        PlaybookFileReferenceDto? playbookFile = null,
        bool asksReleaseNote = false,
        int? nextBriefLimit = null,
        int? quietLimitSeconds = null,
        int? maxRunSeconds = null,
        bool? offersNoCode = null,
        string? releaseNoteFor = null,
        string? model = null,
        bool modelIsLocal = false,
        string? localModel = null,
        IReadOnlyList<QuestionDto>? buildPast = null,
        WorkAmbitionDto? ambition = null,
        WorkQuestionDto? answering = null,
        bool allowsUnsignedCommits = true,
        WorkChangeDto? changing = null,
        WorkShapingDto? shaping = null,
        WorkSinceBreakdownDto? sinceBreakdown = null,
        IReadOnlyList<WorkFileDto>? files = null,
        WorkModelChoiceDto? modelChoice = null,
        WorkChatOriginDto? chatOrigin = null,
        bool? keysPickModels = null,
        WorkClimbLevelDto? climb = null,
        IReadOnlyList<WorkSplitOffDto>? splitOff = null,
        WorkWhileParkedDto? whileParked = null) =>
        new(
            Issue: issue ?? Issue(key, localModel: localModel),
            FromStatus: Status(3, from),
            ToStatus: to is null ? null : Status(kind is WorkKinds.Conflicts or WorkKinds.Build ? 3 : 4, to),
            Playbook: hop ? null : Playbook(model: model ?? "opus", isCheck: isCheck, quietLimitSeconds: quietLimitSeconds, maxRunSeconds: maxRunSeconds),
            Children: children ?? [],
            Repositories: repositories ?? [],
            Questions: questions ?? [],
            Blocked: blocked,
            IssueUrl: noLink ? null : issueUrl ?? $"https://hatch.example.test/issues/{key}",
            Kind: kind,
            Messages: messages,
            Hop: hop,
            HopKind: hop ? hopKind ?? HopKinds.Express : null,
            HopUnder: hop ? hopUnder : null,
            LetGo: letGo,
            InReview: inReview,
            SentBack: sentBack,
            Statuses: statuses ?? [Status(2, "To Do"), Status(3, "In Progress"), Status(4, "In Review")],
            LastCheckFindings: lastCheckFindings,
            FailStatusName: failStatusName,
            Landing: landing,
            PlaybookFile: playbookFile,
            AsksReleaseNote: asksReleaseNote,
            NextBriefLimit: nextBriefLimit,
            OffersNoCode: offersNoCode,
            ReleaseNoteFor: releaseNoteFor,
            Model: hop ? null : model,
            ModelIsLocal: modelIsLocal,
            BuildPast: buildPast,
            Ambition: ambition,
            Answering: answering,
            AllowsUnsignedCommits: allowsUnsignedCommits,
            Changing: changing,
            Shaping: shaping,
            SinceBreakdown: sinceBreakdown,
            Files: files,
            ModelChoice: modelChoice,
            ChatOrigin: chatOrigin,
            KeysPickModels: keysPickModels,
            Climb: climb,
            SplitOff: splitOff,
            WhileParked: whileParked);

    /// <summary>The dispatch of an issue in review whose branch conflicts: review to itself, with the board's verdict on it.</summary>
    public static WorkDto ConflictWork(
        string key, string trunk = "main", IReadOnlyList<MergeCheckDto>? checks = null,
        IReadOnlyList<WorkRepositoryDto>? repositories = null, int letGo = 0) =>
        Work(
            key, from: "In Review", to: "In Review", repositories: repositories,
            issue: Issue(key) with { MergeChecks = checks ?? [MergeCheck(MergeVerdicts.Conflicted, trunk, files: "a.txt")] },
            kind: WorkKinds.Conflicts, letGo: letGo);

    /// <summary>The dispatch of an issue in review whose build failed: review to itself, with the board's build verdict on it.</summary>
    public static WorkDto BuildWork(
        string key, IReadOnlyList<BuildCheckDto>? builds = null, IReadOnlyList<WorkRepositoryDto>? repositories = null,
        int letGo = 0) =>
        Work(
            key, from: "In Review", to: "In Review", repositories: repositories,
            issue: Issue(key) with { BuildChecks = builds ?? [Build(BuildVerdicts.Failed, "example.test/repo", failing: ["api", "CI"])] },
            kind: WorkKinds.Build, letGo: letGo);

    /// <summary>An issue in review whose build failed, and the queue row that says to fix it.</summary>
    public static QueueEntryDto BuildRow(string key, params string[] failing) =>
        new(
            Issue(key) with { BuildChecks = [Build(BuildVerdicts.Failed, "example.test/repo", failing: failing)] },
            Status(4, "In Review"), Status(4, "In Review"), null, WorkKinds.Build);

    public static WorkRepositoryDto Repository(
        string remote, string? canonical = null, string? baseBranch = null, bool primary = false,
        string? matchedRemote = null) =>
        new(remote, canonical ?? remote, baseBranch, primary, matchedRemote);

    public static QueueEntryDto Row(
        string key, string? blocked = null, bool expedited = false, bool hop = false, string? priority = null,
        string? hopKind = null, string? hopUnder = null, string? model = null,
        IReadOnlyList<string>? deniedTools = null, IReadOnlyList<string>? takers = null,
        IReadOnlyList<RunnerReasonDto>? untaken = null, string? trainNote = null, string? projectPriority = null,
        bool selfMove = false, string? blockedKind = null) =>
        new(
            Issue(key, expedited: expedited, express: hop, priority: priority), Status(3, "In Progress"),
            selfMove ? Status(3, "In Progress") : Status(4, "In Review"), blocked, Hop: hop, HopKind: hop ? hopKind ?? HopKinds.Express : null,
            HopUnder: hop ? hopUnder : null, Model: model, DeniedTools: deniedTools, Takers: takers,
            Untaken: untaken, TrainNote: trainNote, ProjectPriority: projectPriority, BlockedKind: blockedKind);

    /// <summary>A verdict as a runner would have put it, conflicted unless said otherwise.</summary>
    public static MergeCheckDto MergeCheck(
        string verdict = MergeVerdicts.Conflicted, string trunk = "main", string canonical = "example.com/o/r",
        bool? holdsTrunk = null, params string[] files) =>
        new(
            $"https://{canonical}.git", canonical, trunk, new string('a', 40), verdict,
            verdict is MergeVerdicts.Clean or MergeVerdicts.Conflicted ? "aer-1-a-thing" : null,
            verdict is MergeVerdicts.Clean or MergeVerdicts.Conflicted ? new string('b', 40) : null,
            files, holdsTrunk, DateTimeOffset.UnixEpoch, "runner", "hatch");

    /// <summary>A landing as the board would answer a write with.</summary>
    public static LandingDto Landing(
        string trunk = "main", string canonical = "example.com/o/r", string? sha = null, string? containedBy = null) =>
        new($"https://{canonical}.git", canonical, trunk, sha ?? new string('a', 40), containedBy, DateTimeOffset.UnixEpoch, containedBy is null ? null : DateTimeOffset.UnixEpoch);

    /// <summary>A build verdict as a runner would have put it, failed unless said otherwise. A failed one names <c>api</c> unless it is told what failed.</summary>
    public static BuildCheckDto Build(
        string verdict = BuildVerdicts.Failed, string canonical = "example.com/o/r", string? sha = null,
        DateTimeOffset? shaSince = null, bool pushedByIncrement = false, params string[] failing) =>
        new(
            $"https://{canonical}.git", canonical, "aer-1-a-thing", sha ?? new string('b', 40),
            shaSince ?? DateTimeOffset.UnixEpoch, verdict,
            verdict == BuildVerdicts.Failed
                ? (failing.Length == 0 ? ["api"] : failing).Select(n => new FailingCheckDto(n, $"https://{canonical}/checks/{n}")).ToList()
                : [],
            pushedByIncrement, DateTimeOffset.UnixEpoch, "runner", "hatch");

    /// <summary>
    /// A trunk verdict as the board would hold it, passed unless said otherwise -
    /// at the default checkout's remote and the default trunk sha
    /// <c>PollTests.Heads()</c> gives "main", so a poll test that never mentions
    /// a trunk build finds this one already settled and reads nothing further.
    /// </summary>
    public static TrunkBuildDto TrunkBuild(
        string verdict = BuildVerdicts.Passed, string remote = "https://example.test/repo.git",
        string canonical = "example.test/repo", string trunk = "main", string? sha = null,
        DateTimeOffset? shaSince = null, string? bugIssueKey = null, string? projectKey = null,
        int rerunCount = 0, params string[] failing) =>
        new(
            1, remote, canonical, trunk, sha ?? new string('a', 40), shaSince ?? DateTimeOffset.UnixEpoch, verdict,
            verdict == BuildVerdicts.Failed
                ? (failing.Length == 0 ? ["api"] : failing).Select(n => new FailingCheckDto(n, $"https://{canonical}/checks/{n}")).ToList()
                : [],
            DateTimeOffset.UnixEpoch, "runner", "hatch", bugIssueKey, projectKey, rerunCount);

    /// <summary>
    /// A playbook-file row as the board would hold it, parsed and clean, unless
    /// said otherwise - at the default checkout's remote and the default trunk
    /// sha <c>PollTests.Heads()</c> gives "main", the same convention <see
    /// cref="TrunkBuild"/> follows, so a poll test that never mentions the
    /// playbook file finds this one already current and reads nothing further.
    /// </summary>
    public static PlaybookFileDto PlaybookFile(
        string remote = "https://example.test/repo.git", string canonical = "example.test/repo",
        string trunk = "main", string? sha = null, string? url = null) =>
        new(
            1, remote, canonical, trunk, sha ?? new string('a', 40), "parsed", "hash",
            [], null, null, null, url, DateTimeOffset.UnixEpoch, "runner", "hatch");

    /// <summary>
    /// A dependency-file row as the board would hold it, current at the same
    /// default remote and trunk sha as <see cref="PlaybookFile"/>, for the same
    /// reason.
    /// </summary>
    public static DependencyFileDto DependencyFile(
        string remote = "https://example.test/repo.git", string canonical = "example.test/repo",
        string trunk = "main", string? sha = null, string? url = null) =>
        new(
            1, remote, canonical, trunk, sha ?? new string('a', 40), "parsed", "hash",
            [], null, null, null, url, DateTimeOffset.UnixEpoch, "runner", "hatch");

    /// <summary>A changelog-file row as the board would hold it, behind by two at the same default remote and sha.</summary>
    public static ChangelogFileDto ChangelogFile(
        string remote = "https://example.test/repo.git", string canonical = "example.test/repo",
        string trunk = "main", string? sha = null, string state = "behind", int? behind = 2) =>
        new(
            1, remote, canonical, trunk, sha ?? new string('a', 40), state, "hash",
            behind, null, null, DateTimeOffset.UnixEpoch, "runner", "hatch");

    /// <summary>
    /// The repo copy a dispatch was judged against - carried on <see
    /// cref="WorkDto.PlaybookFile"/>, read by <see cref="Increment.RunAsync"/>'s
    /// spawn-time check (HA-809).
    /// </summary>
    public static PlaybookFileReferenceDto PlaybookFileReference(
        string path = ".hatch/playbooks.yaml", string canonical = "example.test/repo",
        string trunk = "main", string? sha = null, string? hash = null) =>
        new(path, canonical, trunk, sha ?? new string('a', 40), hash ?? "deadbeef");

    /// <summary>One row of the review read: an issue in review, and what the board holds about its branch.</summary>
    public static ReviewCheckDto Review(
        string key, IReadOnlyList<WorkRepositoryDto>? repositories = null, string? pullRequestUrl = null,
        MergeWorkDto? mergeWork = null, string? projectKey = null, params MergeCheckDto[] checks) =>
        new(key, repositories ?? [], checks, null, pullRequestUrl, mergeWork, projectKey ?? key[..key.IndexOf('-')]);

    /// <summary>The same, for a contribution that recorded its head <paramref name="branch"/>.</summary>
    public static ReviewCheckDto ReviewOn(string key, string branch, params MergeCheckDto[] checks) =>
        Review(key, checks: checks) with { Branch = branch };

    /// <summary>The same, with the build verdicts the board holds as well.</summary>
    public static ReviewCheckDto Review(
        string key, IReadOnlyList<WorkRepositoryDto> repositories, IReadOnlyList<MergeCheckDto> checks,
        IReadOnlyList<BuildCheckDto> builds, string? pullRequestUrl = null, MergeWorkDto? mergeWork = null,
        string? projectKey = null) =>
        new(key, repositories, checks, builds, pullRequestUrl, mergeWork, projectKey ?? key[..key.IndexOf('-')]);

    /// <summary>The canonical identity of the one repository <see cref="MergeRow"/> binds.</summary>
    public const string MergeCanonical = "example.test/repo";

    /// <summary>
    /// A row in the merges column, judged <paramref name="kind"/>: the project's
    /// one repository, bound so <c>where.Canonical</c> resolves to
    /// <see cref="MergeCanonical"/>, and a clean merge check on <paramref name="branch"/>
    /// whose shas already match origin - so Poll's own merge-check half vouches for
    /// it and fetches nothing, leaving only the merge train to ask anything of <c>gh</c>.
    /// Null <paramref name="kind"/> is an ordinary review row: no <c>MergeWork</c> at all.
    /// </summary>
    public static ReviewCheckDto MergeRow(
        string key, string branch, string pullRequestUrl, string? kind = WorkKinds.Merge, string? judgedSha = null,
        bool isHead = true, string? projectKey = null, IReadOnlyList<BuildCheckDto>? builds = null)
    {
        var sha = judgedSha ?? new string('b', 40);
        var repo = Repository("https://example.test/repo.git", MergeCanonical);
        var stored = MergeCheck(MergeVerdicts.Clean, "main", MergeCanonical, holdsTrunk: true) with
        {
            Remote = "https://example.test/repo.git", TrunkSha = new string('a', 40), Branch = branch, BranchSha = sha,
        };

        return Review(
            key, [repo], [stored], builds ?? [], pullRequestUrl,
            kind is null ? null : new MergeWorkDto(kind, "its branch holds main and its build passes", isHead),
            projectKey);
    }

    /// <summary>An issue in review whose branch has stopped merging, and the queue row that says to resolve it.</summary>
    public static QueueEntryDto ConflictRow(string key, string trunk = "main", params string[] files) =>
        new(
            Issue(key) with { MergeChecks = [MergeCheck(MergeVerdicts.Conflicted, trunk, files: files)] },
            Status(4, "In Review"), Status(4, "In Review"), null, WorkKinds.Conflicts);

    public static CommentDto Comment(string body = "ok") =>
        new(1, "hatch", body, "comment", null, null, DateTimeOffset.UnixEpoch);

    /// <summary>A message to the agent, unread unless it is told it was read.</summary>
    public static CommentDto Message(
        long id, string body = "use the other table", string author = "Nathan",
        DateTimeOffset? deliveredAt = null, string? deliveredTo = null) =>
        new(id, author, body, "message", null, null, DateTimeOffset.Parse("2026-09-28T03:00:00+00:00"), deliveredAt, deliveredTo);

    public static QuestionDto Question(
        long id, string key = "AER-1", string body = "Which way?", bool answered = false,
        string level = QuestionLevels.HoldName, IReadOnlyList<QuestionOptionDto>? options = null, string? settledOn = null) =>
        new(
            Id: id, IssueKey: key, IssueTitle: "A ticket", Body: body, AskedBy: "hatch",
            AskedAt: DateTimeOffset.UnixEpoch, Options: options,
            Answers: answered
                ? [new CommentDto(id + 100, "Nathan", "That way.", "answer", id, null, DateTimeOffset.UnixEpoch)]
                : [],
            Level: level,
            SettledOn: settledOn);

    public static WorkLogEntryDto WorkLogRow(
        decimal cost = 1.5m, long tokens = 12_345, long durationMs = 65_000,
        int? requests = null, long? peakContextTokens = null) =>
        new(
            Id: 1, SessionId: "s-1", StartedAt: DateTimeOffset.UnixEpoch, EndedAt: DateTimeOffset.UnixEpoch,
            DurationMs: durationMs, Title: "Did a thing", Summary: "In detail.", Described: true, IsError: false,
            Turns: 12, CostUsd: cost, InputTokens: tokens, OutputTokens: 0, CacheCreationTokens: 0,
            CacheReadTokens: 0, TotalTokens: tokens, Models: [],
            Requests: requests, PeakContextTokens: peakContextTokens, PromptChars: null,
            PlaybookSource: null, PlaybookFileTrunk: null, PlaybookFileSha: null, PlaybookFileHash: null,
            Agent: null, PlaybookKey: null, PlaybookFromStatusId: null, PlaybookToStatusId: null,
            IssueType: null, PlaybookModel: null, PlaybookEffort: null,
            DispatchModel: null, ModelPlacement: null, ModelDigest: null, Reads: [],
            Outcome: null, Reason: null);

    public static string Taken(Guid token, int ttlSeconds = 300, int stallLapseSeconds = 0, int maxRunSeconds = 0) =>
        JsonSerializer.Serialize(
            new ClaimTakenDto(token, "hatch", DateTimeOffset.UnixEpoch, ttlSeconds, stallLapseSeconds, maxRunSeconds), Json);

    /// <summary>What a heartbeat answers with when this runner is the one being preempted.</summary>
    public static string Preempted(string key, string title) =>
        JsonSerializer.Serialize(new ClaimPreemptedDto(key, title), Json);

    // ---- The events a session emits ----

    public static string Init(string sessionId = "s-1") =>
        $$"""{"type":"system","subtype":"init","session_id":"{{sessionId}}"}""";

    public static string ToolUse(string name, string command) =>
        JsonSerializer.Serialize(new
        {
            type = "assistant",
            message = new { content = new[] { new { type = "tool_use", name, input = new { command } } } },
        });

    /// <summary>A shell call carrying the id its result answers to - what makes it a call that can stay open.</summary>
    public static string ToolUse(string name, string command, string id) =>
        JsonSerializer.Serialize(new
        {
            type = "assistant",
            message = new { content = new[] { new { type = "tool_use", id, name, input = new { command } } } },
        });

    /// <summary>The user event a tool call's result arrives in.</summary>
    public static string ToolResult(string id, string content = "ok", bool isError = false) =>
        JsonSerializer.Serialize(new
        {
            type = "user",
            message = new
            {
                content = new[] { new { type = "tool_result", tool_use_id = id, content, is_error = isError } },
            },
        });

    /// <summary>A tool call with any input object; a sub-agent's carries its parent's tool use id.</summary>
    public static string ToolUse(string name, object input, string? parentToolUseId = null) =>
        JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["type"] = "assistant",
            ["parent_tool_use_id"] = parentToolUseId,
            ["message"] = new { content = new[] { new { type = "tool_use", name, input } } },
        });

    /// <summary>One assistant message of a single text block; a sub-agent's carries its parent's tool use id.</summary>
    public static string AssistantText(string text, string? parentToolUseId = null) =>
        JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["type"] = "assistant",
            ["parent_tool_use_id"] = parentToolUseId,
            ["message"] = new { content = new[] { new { type = "text", text } } },
        });

    /// <summary>
    /// One assistant message carrying a usage block, the way the stream repeats
    /// it on every content block of the same message - one call here is one
    /// message id, however many times a test plays it.
    /// </summary>
    public static string AssistantUsage(
        string messageId, long input = 0, long output = 0, long cacheCreate = 0, long cacheRead = 0, string? model = null) =>
        JsonSerializer.Serialize(new
        {
            type = "assistant",
            message = new
            {
                id = messageId,
                model,
                content = new[] { new { type = "text", text = "" } },
                usage = new
                {
                    input_tokens = input,
                    output_tokens = output,
                    cache_creation_input_tokens = cacheCreate,
                    cache_read_input_tokens = cacheRead,
                },
            },
        });

    /// <summary>
    /// The CLI's own answer to <c>/usage</c>, out of a probe rather than a
    /// session's stream - see <see cref="UsageReport"/> and the decisions on
    /// HA-173. <paramref name="scopedName"/> names the one row that carries an
    /// account-given name, <c>weekly_scoped</c>; absent there is a scoped row
    /// with none.
    /// </summary>
    public static string UsageReport(
        (string Kind, double Percent, string? ResetsAt)[]? limits = null,
        (bool IsEnabled, double? Utilization)? extra = null,
        string? scopedName = null) =>
        JsonSerializer.Serialize(new
        {
            type = "assistant",
            message = new
            {
                id = "usage-probe",
                content = Array.Empty<object>(),
                usage_report = new
                {
                    rate_limits = new
                    {
                        limits = (limits ?? []).Select(l => new Dictionary<string, object?>
                        {
                            ["kind"] = l.Kind,
                            ["group"] = "default",
                            ["percent"] = l.Percent,
                            ["resets_at"] = l.ResetsAt,
                            ["scope"] = l.Kind == "weekly_scoped" && scopedName is { } name
                                ? new { model = new { display_name = name } }
                                : null,
                            ["severity"] = "warning",
                            ["is_active"] = true,
                        }),
                        extra_usage = extra is { } e
                            ? new
                            {
                                is_enabled = e.IsEnabled,
                                monthly_limit = 2_000,
                                used_credits = 150,
                                utilization = e.Utilization,
                                currency = "usd",
                            }
                            : null,
                    },
                },
            },
        });

    /// <summary>The CLI's own reading of the account, out of the session's stream.</summary>
    public static string RateLimitEvent(params (string Window, double Utilization, long? ResetsAt)[] windows) =>
        JsonSerializer.Serialize(new
        {
            type = "rate_limit_event",
            rate_limit_info = new
            {
                unifiedWindows = windows.ToDictionary(
                    w => w.Window,
                    w => new { utilization = w.Utilization, resetsAt = w.ResetsAt },
                    StringComparer.Ordinal),
            },
        });

    public static string Result(
        string sessionId = "s-1", decimal cost = 1.5m, int turns = 12, bool error = false, string said = "",
        long durationMs = 65_000) =>
        JsonSerializer.Serialize(new
        {
            type = "result",
            session_id = sessionId,
            duration_ms = durationMs,
            num_turns = turns,
            is_error = error,
            total_cost_usd = cost,
            modelUsage = new Dictionary<string, object>
            {
                ["claude-opus-5"] = new
                {
                    inputTokens = 100,
                    outputTokens = 200,
                    cacheCreationInputTokens = 300,
                    cacheReadInputTokens = 400,
                    costUSD = cost,
                },
            },
            result = said,
        });

    // ---- Codex's own events ----

    public static string CodexThreadStarted(string threadId = "t-1") =>
        JsonSerializer.Serialize(new { type = "thread.started", thread_id = threadId });

    public static string CodexItemStarted(
        string itemType, string? command = null, string? tool = null, string? query = null, string? id = null) =>
        JsonSerializer.Serialize(new
        {
            type = "item.started",
            item = new Dictionary<string, object?>
            {
                ["id"] = id,
                ["type"] = itemType,
                ["command"] = command,
                ["tool"] = tool,
                ["query"] = query,
            },
        });

    public static string CodexItemCompleted(
        string itemType, string status = "completed", string? aggregatedOutput = null,
        string[]? changedPaths = null, string? errorMessage = null, string? text = null, string? message = null,
        string? id = null) =>
        JsonSerializer.Serialize(new
        {
            type = "item.completed",
            item = new Dictionary<string, object?>
            {
                ["id"] = id,
                ["type"] = itemType,
                ["status"] = status,
                ["aggregated_output"] = aggregatedOutput,
                ["changes"] = changedPaths?.Select(p => new { path = p }).ToArray(),
                ["error"] = errorMessage is null ? null : new { message = errorMessage },
                ["text"] = text,
                ["message"] = message,
            },
        });

    public static string CodexTurnCompleted(
        long inputTokens = 100, long cachedInputTokens = 0, long cacheWriteInputTokens = 0,
        long outputTokens = 50, long? reasoningOutputTokens = 0)
    {
        var usage = new Dictionary<string, object?>
        {
            ["input_tokens"] = inputTokens,
            ["cached_input_tokens"] = cachedInputTokens,
            ["cache_write_input_tokens"] = cacheWriteInputTokens,
            ["output_tokens"] = outputTokens,
        };
        if (reasoningOutputTokens is { } reasoning) usage["reasoning_output_tokens"] = reasoning;

        return JsonSerializer.Serialize(new { type = "turn.completed", usage });
    }

    public static string CodexTurnFailed(string message) =>
        JsonSerializer.Serialize(new { type = "turn.failed", error = new { message } });

    public static string CodexError(string message) =>
        JsonSerializer.Serialize(new { type = "error", message });

    // ---- Grok Build's own events - shapes confirmed on HA-918 against a
    // real 1.0.62 binary's own streaming-json and json output ----

    public static string GrokText(string data) =>
        JsonSerializer.Serialize(new { type = "text", data });

    public static string GrokThought(string data) =>
        JsonSerializer.Serialize(new { type = "thought", data });

    /// <summary>
    /// <c>title</c> mirrors <c>toolName</c> verbatim on a real run (grok's own
    /// snake_case name, not a Claude-style display label), a fresh
    /// <c>tool_call</c>'s own <c>status</c> is <c>"pending"</c>, and
    /// <c>rawInput</c>'s field is <c>target_file</c>, not <c>path</c> - all
    /// three confirmed on a real <c>read_file</c> call.
    /// </summary>
    public static string GrokToolCall(string toolCallId = "call_1") =>
        JsonSerializer.Serialize(new
        {
            type = "tool_call",
            toolCallId,
            title = "read_file",
            kind = "read",
            status = "pending",
            toolName = "read_file",
            rawInput = new { target_file = "src/main.rs" },
            content = Array.Empty<object>(),
            locations = Array.Empty<object>(),
        });

    /// <summary>Same envelope as the overload above, with <paramref name="toolName"/> and <paramref name="rawInput"/> free to vary - for the reads ledger's own tests.</summary>
    public static string GrokToolCall(string toolName, object rawInput, string toolCallId = "call_1") =>
        JsonSerializer.Serialize(new
        {
            type = "tool_call",
            toolCallId,
            title = toolName,
            kind = "read",
            status = "pending",
            toolName,
            rawInput,
            content = Array.Empty<object>(),
            locations = Array.Empty<object>(),
        });

    public static string GrokToolUpdate(string toolCallId = "call_1", string status = "completed") =>
        JsonSerializer.Serialize(new
        {
            type = "tool_call_update",
            toolCallId,
            status,
            content = Array.Empty<object>(),
            rawOutput = new { lines = 42 },
            locations = Array.Empty<object>(),
        });

    /// <summary>
    /// A real <c>usage</c> line carries only <c>usage</c> and
    /// <c>signature</c> - no <c>messageId</c>, no <c>stopReason</c>.
    /// <paramref name="messageId"/> defaults to null for that reason;
    /// <see cref="GrokStreamReaderTests"/>'s own dedup fact still overrides it
    /// to exercise that defence, which no real line has triggered yet.
    /// </summary>
    public static string GrokUsage(
        string? messageId = null, long inputTokens = 812, long outputTokens = 45,
        long cacheReadTokens = 0, long cacheCreationTokens = 0, long reasoningTokens = 0) =>
        JsonSerializer.Serialize(new
        {
            type = "usage",
            messageId,
            usage = new
            {
                input_tokens = inputTokens,
                output_tokens = outputTokens,
                cache_read_input_tokens = cacheReadTokens,
                cache_creation_input_tokens = cacheCreationTokens,
                reasoning_tokens = reasoningTokens,
            },
            signature = "sig",
        });

    public static string GrokEnd(
        string sessionId = "abc123", string requestId = "xyz789", int numTurns = 7, string stopReason = "end_turn",
        object? usage = null, object? modelUsage = null, decimal? totalCostUsd = null, long? totalCostUsdTicks = null) =>
        JsonSerializer.Serialize(new
        {
            type = "end",
            stopReason,
            sessionId,
            requestId,
            cwd = "/root",
            num_turns = numTurns,
            usage,
            modelUsage,
            total_cost_usd = totalCostUsd,
            total_cost_usd_ticks = totalCostUsdTicks,
        });

    public static string GrokError(string message) =>
        JsonSerializer.Serialize(new { type = "error", message, cwd = "/root" });

    public static string GrokJson(
        string? text = null, string sessionId = "abc123", string requestId = "xyz789", int numTurns = 7, string stopReason = "end_turn",
        long inputTokens = 7210, long outputTokens = 1893, long cacheReadTokens = 41000, long cacheCreationTokens = 0,
        object? modelUsage = null, decimal? totalCostUsd = null, long? totalCostUsdTicks = null) =>
        JsonSerializer.Serialize(new
        {
            text,
            stopReason,
            sessionId,
            requestId,
            num_turns = numTurns,
            usage = new
            {
                input_tokens = inputTokens,
                cache_read_input_tokens = cacheReadTokens,
                cache_creation_input_tokens = cacheCreationTokens,
                output_tokens = outputTokens,
            },
            modelUsage,
            total_cost_usd = totalCostUsd,
            total_cost_usd_ticks = totalCostUsdTicks,
        });
}
