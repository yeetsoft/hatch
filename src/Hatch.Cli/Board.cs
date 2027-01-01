using System.Globalization;

namespace Hatch.Cli;

/// <summary>
/// The reads and writes a runner makes about a ticket, named once so that no
/// call site spells a route.
/// </summary>
/// <remarks>
/// Every one of these writes an event carrying the key's name as the actor, so
/// the trail says who did what without anybody being asked to record it. The
/// work log is the deliberate exception - a meter reading is not a decision.
/// </remarks>
public sealed class Board(HatchClient client, bool refusesDangerous = false)
{
    public HatchClient Client { get; } = client;

    /// <summary>
    /// The tags this runner declares on every dispatch read, one <c>tag=</c> each;
    /// none where it has none - and it follows the board's own list once a
    /// heartbeat answers with one.
    /// </summary>
    public IReadOnlyList<string> Tags { get; set; } = [];

    /// <summary>
    /// What this runner's machine has - detected and declared, merged - sent as
    /// one <c>has=</c> each on every dispatch read, so the board folds a move
    /// whose project needs a dependency this machine does not satisfy. A
    /// property set once detection finishes, not a constructor parameter: the
    /// board is built before detection runs. A hop sends none, since the
    /// board never judges a hop on it.
    /// </summary>
    public IReadOnlyList<string> Has { get; set; } = [];

    /// <summary>
    /// The models this runner can spawn, read afresh at each dispatch read and
    /// sent as one <c>model=</c> each, so the board folds a move whose model the
    /// runner does not offer. A delegate rather than a list because the board is
    /// built before the adapter, and what the runner offers shrinks mid-run as a
    /// model is narrowed; a list fixed at construction would go stale. Empty
    /// sends none, and the board then judges the agent alone.
    /// </summary>
    public Func<IReadOnlyList<string>> Models { get; set; } = () => [];

    /// <summary>
    /// What this machine says about signing its commits - <c>off</c>,
    /// <c>works</c> or <c>fails</c>, with a reason beside <c>fails</c> - read afresh
    /// at each read, as <see cref="Models"/> is, since a probe may finish after
    /// the board is built. Null is no answer, and then no parameter is sent.
    /// </summary>
    public Func<(string State, string? Why)?> Signing { get; set; } = () => null;

    /// <summary>
    /// What this machine says about being signed in to its forge - <c>works</c> or <c>fails</c>, with a
    /// reason beside <c>fails</c> - read afresh at each read, as <see cref="Signing"/> is. Null is no
    /// answer, and then no parameter is sent. <c>Until</c> is the end of a <c>limited</c>, which only the
    /// beat sends.
    /// </summary>
    public Func<(string State, string? Why, DateTimeOffset? Until)?> Forge { get; set; } = () => null;

    /// <summary>
    /// The agent this runner spawns, sent as <c>agent=</c> on every dispatch read
    /// so the board folds a move that runs on another one; null sends nothing.
    /// </summary>
    public string? Agent { get; set; }

    /// <summary>
    /// Whether this runner sends <c>dangerous=false</c> on every dispatch read, so the
    /// board leaves work flagged dangerous for a runner that takes it - set once from
    /// <c>--dangerous</c>/<c>HATCH_DANGEROUS</c> for the life of the run, never read
    /// back off a heartbeat.
    /// </summary>
    public bool RefusesDangerous { get; set; } = refusesDangerous;

    /// <summary>
    /// The project keys this runner is bound to on every scan, one
    /// <c>project=</c> each on a queue or next read; none where it is bound to
    /// no project - set once from <c>--project</c> for the life of the run, never
    /// read back off a heartbeat. A property rather than a constructor argument
    /// because the board is rebuilt when a command is pointed at another checkout,
    /// and the command assigns this after that.
    /// </summary>
    public IReadOnlyList<string> Projects { get; set; } = [];

    /// <summary>
    /// The models this runner's key refuses, held for comparison only - the
    /// twin of <see cref="Tags"/>. Never sent: the board folds a refused
    /// model out of the dispatch read itself, so this is read back off a
    /// heartbeat and compared against, not declared.
    /// </summary>
    public IReadOnlyList<string> Refused { get; set; } = [];

    /// <summary>
    /// This machine's offset from UTC in minutes, which is what the API wants in
    /// order to fold ready dates against the caller's calendar day rather than
    /// the server's.
    /// </summary>
    public static int OffsetMinutes(DateTimeOffset now) => (int)now.Offset.TotalMinutes;

    /// <summary>
    /// Every issue a pass would look at, in the order it looks, each with the
    /// reason it would be folded past - or nothing, where it is clear. The
    /// runner's name, where it has one, is sent so the board can leave a ticket
    /// that runner let go of to a different live runner. <paramref name="takers"/>
    /// asks the board to say, per row, which live runners could take its next
    /// step - only <c>queue</c> prints that, so a dispatch pass never asks.
    /// <paramref name="descriptions"/> false asks the board to leave each entry's
    /// description empty: nothing that reads the queue reads one, and the board
    /// then makes no read of the column. The brief comes from the named issue's own
    /// route when a ticket is picked. <paramref name="idle"/> asks for the small
    /// answer, in which a folded row carries only what <see cref="Digest"/> and
    /// the pick read: those rows come back as a stub entry (key, title, priority,
    /// project priority, sentence and kind, every other field defaulted), and the
    /// rest are whole. The list, and what a caller reads of it, is otherwise the same.
    /// </summary>
    public async Task<IReadOnlyList<QueueEntryDto>> QueueAsync(
        IReadOnlyList<CheckoutEntry> checkouts, string? under, int offsetMinutes, CancellationToken ct,
        bool clones = false, bool mine = false, string? runner = null, bool takers = false, bool descriptions = true,
        bool idle = false)
    {
        var scope = string.IsNullOrEmpty(under) ? "" : $"&ancestorKey={Uri.EscapeDataString(under)}";
        var narrowed = mine ? "&mine=true" : "";
        var asking = string.IsNullOrEmpty(runner) ? "" : $"&runner={Uri.EscapeDataString(runner)}";
        var who = takers ? "&takers=true" : "";
        var text = descriptions ? "" : "&descriptions=false";
        var small = idle ? "&idle=true" : "";
        var path = $"/api/work/queue?offsetMinutes={offsetMinutes}{scope}{narrowed}{asking}{who}{text}{small}{Declare(checkouts, clones)}&splits=true";
        if (!idle) return await Client.GetAsync<List<QueueEntryDto>>(path, ct) ?? [];

        var rows = await Client.GetAsync<List<IdleQueueRowDto>>(path, ct) ?? [];
        return rows.Select(Whole).ToList();
    }

    /// <summary>
    /// An idle row as the entry the rest of the loop reads: the whole entry where
    /// the board sent one, otherwise a stub carrying the fields an idle pass
    /// reads of a folded row and nothing else.
    /// </summary>
    private static QueueEntryDto Whole(IdleQueueRowDto row) =>
        row.Entry ?? new QueueEntryDto(
            new IssueDto(
                row.Key, 0, "", "", row.Title, "", 0, 0, null, [], [], [], null, null, null, null, null, null, "",
                default, default, Priority: row.Priority),
            new StatusDto(0, "", 0, false, false, false, ""),
            null,
            row.Blocked,
            BlockedKind: row.BlockedKind,
            ProjectPriority: row.ProjectPriority);

    /// <summary>
    /// Every issue in the review column that this runner holds a checkout for,
    /// and what the board holds about each one's branch - what the poll reads
    /// before it asks git anything. Declares the checkouts the way the queue
    /// does, and no more: a poll clones nothing.
    /// </summary>
    public async Task<IReadOnlyList<ReviewCheckDto>> ReviewAsync(
        IReadOnlyList<CheckoutEntry> checkouts, CancellationToken ct)
    {
        var parts = DeclareParts(checkouts);
        var query = parts.Count == 0 ? "" : $"?{string.Join('&', parts)}";
        return await Client.GetAsync<List<ReviewCheckDto>>($"/api/work/review{query}", ct) ?? [];
    }

    /// <summary>
    /// The tickets in a done column, finished lately, whose recorded pull request the board still holds
    /// as open. Declares the checkouts the way <see cref="ReviewAsync"/> does, and no more. A <c>404</c>
    /// throws with its status: a board that does not have the route.
    /// </summary>
    public async Task<IReadOnlyList<FinishedPullRequestDto>> FinishedPullRequestsAsync(
        IReadOnlyList<CheckoutEntry> checkouts, CancellationToken ct)
    {
        var parts = DeclareParts(checkouts);
        var query = parts.Count == 0 ? "" : $"?{string.Join('&', parts)}";
        return await Client.GetAsync<List<FinishedPullRequestDto>>($"/api/work/finished-pull-requests{query}", ct) ?? [];
    }

    /// <summary>
    /// What shipped, a window at a time - built the way <see cref="QueueAsync"/>
    /// is, leaving out every filter nobody set. <paramref name="projectId"/> is
    /// the id <c>changelog</c> resolved a <c>--project</c> key against; the
    /// route itself knows no key, only every other route's own <c>projectId</c>.
    /// </summary>
    public Task<ChangelogDto?> ChangelogAsync(int days, string? before, int? projectId, CancellationToken ct) =>
        Client.GetAsync<ChangelogDto>(ChangelogPath(days, before, projectId), ct);

    /// <summary>The query string <see cref="ChangelogAsync"/> sends - named out so a raw <c>--json</c> read can send the same one without going through a typed parse.</summary>
    public static string ChangelogPath(int days, string? before, int? projectId)
    {
        var beforeQ = string.IsNullOrEmpty(before) ? "" : $"&before={Uri.EscapeDataString(before)}";
        var projectQ = projectId is { } id ? $"&projectId={id}" : "";
        return $"/api/changelog?days={days}{beforeQ}{projectQ}";
    }

    /// <summary>The route that serves a repository's changelog file, for the remote as typed - the route canonicalises it.</summary>
    public static string ChangelogFilePath(string remote) => $"/api/changelog/file?remote={Uri.EscapeDataString(remote)}";

    /// <summary>
    /// One actor's rundown over a window, per <c>GET /api/reports/activity</c>.
    /// <c>offsetMinutes</c>, <c>gap</c>, <c>lead</c> and <c>window</c> are never sent:
    /// <c>activity</c> draws no series and no sessions, so the route's own defaults do.
    /// </summary>
    public Task<ActivityReportDto?> ActivityAsync(
        string actor, DateTimeOffset from, DateTimeOffset to, int? projectId, bool includeKeys, CancellationToken ct) =>
        Client.GetAsync<ActivityReportDto>(ActivityPath(actor, from, to, projectId, includeKeys), ct);

    /// <summary>The query string <see cref="ActivityAsync"/> sends - named out so a raw <c>--json</c> read can send the same one.</summary>
    public static string ActivityPath(
        string actor, DateTimeOffset from, DateTimeOffset to, int? projectId, bool includeKeys = false)
    {
        var projectQ = projectId is { } id ? $"&projectId={id}" : "";
        var keysQ = includeKeys ? "&includeKeys=true" : "";
        return $"/api/reports/activity?actor={Uri.EscapeDataString(actor)}&from={Instant(from)}&to={Instant(to)}{projectQ}{keysQ}";
    }

    private static string Instant(DateTimeOffset at) => at.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);

    /// <summary>Every project in the house - what <c>--project &lt;KEY&gt;</c> resolves a key against, since the changelog route itself takes only an id.</summary>
    public async Task<IReadOnlyList<ProjectDto>> ProjectsAsync(CancellationToken ct) =>
        await Client.GetAsync<List<ProjectDto>>("/api/projects", ct) ?? [];

    /// <summary>
    /// Each project's level, by key, for the commands whose own answer carries
    /// only the project's key. Empty when the read fails - a Hatch too old to
    /// have the level, or a route refusing - so those commands print what they
    /// always printed.
    /// </summary>
    public async Task<Dictionary<string, string>> ProjectLevelsAsync(CancellationToken ct)
    {
        try
        {
            return (await ProjectsAsync(ct))
                .Where(p => p.Priority is { Length: > 0 })
                .ToDictionary(p => p.Key, p => p.Priority, StringComparer.Ordinal);
        }
        catch (HatchException)
        {
            return [];
        }
    }

    /// <summary>
    /// Every runner that has spoken to this Hatch lately, each with its live
    /// sessions alone, for a person to look at - the plain <c>hatch runners</c>
    /// list, which prints no ended session. Throws on a Hatch too old to have
    /// the route, the same as every other read here; the caller decides what
    /// that means.
    /// </summary>
    public async Task<IReadOnlyList<RunnerDto>> RunnersAsync(CancellationToken ct) =>
        await Client.GetAsync<List<RunnerDto>>(RunnersListPath, ct) ?? [];

    /// <summary>
    /// The read <c>hatch runners --json</c> makes: the live runners, and those
    /// whose key still calls though their loop is not beating (<c>quiet</c>),
    /// each with every session it has had. An older board ignores the second
    /// flag and answers the live ones alone.
    /// </summary>
    public const string RunnersPath = "/api/runners?live=true&quiet=true";

    /// <summary>
    /// The read the plain <c>hatch runners</c> list makes: the same runners as
    /// <see cref="RunnersPath"/>, each without its ended sessions, which the list
    /// never prints. An older board ignores <c>ended</c> and sends them all, and
    /// the list's own live filter leaves them out.
    /// </summary>
    public const string RunnersListPath = RunnersPath + "&ended=false";

    /// <summary>One named runner, whole - <c>GET /api/runners/{name}</c>.</summary>
    public Task<RunnerDto?> RunnerAsync(string name, CancellationToken ct) =>
        Client.GetAsync<RunnerDto>($"/api/runners/{Uri.EscapeDataString(name)}", ct);

    /// <summary>
    /// Tells the board this loop heard restart <paramref name="sequence"/> of a project's train and
    /// forgot - <c>POST /api/trains/{project}/restart/heard</c>, which answers 204.
    /// </summary>
    public Task HeardRestartAsync(string project, int sequence, CancellationToken ct) =>
        Client.PostAsync<object>($"/api/trains/{Uri.EscapeDataString(project)}/restart/heard", new TrainRestartHeardRequest(sequence), ct);

    /// <summary>
    /// Replaces the models a runner's key refuses, whole - see
    /// <see cref="RunnerRefusedModelsWriteRequest"/>. The caller sends the
    /// whole list each time; there is no add or remove on the wire, only a
    /// read-modify-write.
    /// </summary>
    public Task<RunnerDto?> WriteRefusedModelsAsync(string name, IReadOnlyList<string> models, CancellationToken ct) =>
        Client.WriteAsync<RunnerDto>(
            HttpMethod.Put, $"/api/runners/{Uri.EscapeDataString(name)}/refused-models",
            new RunnerRefusedModelsWriteRequest(models), ct);

    /// <summary>Who this call is - a key or a runner - per <c>/api/me</c>.</summary>
    public Task<MeDto?> MeAsync(CancellationToken ct) => Client.GetAsync<MeDto>("/api/me", ct);

    /// <summary>A cast-list name nothing has claimed yet, for <c>hatch config</c>'s mint prompt to offer as a default.</summary>
    public async Task<string> SuggestRunnerNameAsync(CancellationToken ct)
    {
        var path = "/api/runners/suggest-name";
        var answer = await Client.Send(HttpMethod.Get, path, null, ct);
        if (!answer.Ok) throw new HatchException(Client.Refusal(answer, path), answer.Status);

        var suggested = answer.Body.Trim().Trim('"');
        if (suggested.Length == 0) throw new HatchException(Client.Refusal(answer, path), answer.Status);

        return suggested;
    }

    /// <summary>
    /// Mints a runner: a key and its config row, answered once with the
    /// secret. A taken name (409) is handed back rather than thrown, since it
    /// is a name to pick again rather than a fault.
    /// </summary>
    public async Task<(RunnerMintedDto? Minted, string? Taken)> CreateRunnerAsync(string name, CancellationToken ct)
    {
        var path = "/api/runners";
        var answer = await Client.Send(HttpMethod.Post, path, new CreateRunnerRequest(name), ct);

        if (answer.Conflict) return (null, answer.Sentence);
        if (!answer.Ok) throw new HatchException(Client.Refusal(answer, path), answer.Status);

        return (System.Text.Json.JsonSerializer.Deserialize(answer.Body, HatchJson.Default.RunnerMintedDto), null);
    }

    /// <summary>What the Attention panel draws, so a terminal reading the same list cannot disagree with it.</summary>
    public Task<AttentionDto?> AttentionAsync(CancellationToken ct) => Client.GetAsync<AttentionDto>("/api/attention", ct);

    /// <summary>Where each project's feed stands - the sentence the project dialog and the feed job's log say too.</summary>
    public Task<List<ProjectFeedStandingDto>?> FeedStandingsAsync(CancellationToken ct) => Client.GetAsync<List<ProjectFeedStandingDto>>("/api/projects/feeds", ct);

    /// <summary>Where each project's screening stands - the sentence the project dialog and the screening job's log say too.</summary>
    public Task<List<ProjectScreeningStandingDto>?> ScreeningStandingsAsync(CancellationToken ct) => Client.GetAsync<List<ProjectScreeningStandingDto>>("/api/projects/screenings", ct);

    /// <summary>
    /// A verdict on one issue's branch in one repository - see
    /// <see cref="MergeCheckRequest"/>. The remote is spelled the way this
    /// runner has it; the board canonicalises it.
    /// </summary>
    public Task<MergeCheckDto?> MergeCheckAsync(string key, MergeCheckRequest request, CancellationToken ct) =>
        Client.WriteAsync<MergeCheckDto>(HttpMethod.Put, $"/api/issues/{key}/merge-check", request, ct);

    /// <summary>
    /// What the forge says of an issue's still-open pull request - see
    /// <see cref="PullRequestStateRequest"/>. The route answers <c>204</c>, so
    /// there is nothing to read back; a non-2xx throws <see cref="HatchException"/>
    /// carrying the status, for the caller to tell a board that does not know the
    /// route from one that refused this write.
    /// </summary>
    public Task PullRequestStateAsync(string key, PullRequestStateRequest request, CancellationToken ct) =>
        Client.WriteAsync<IssueDto>(HttpMethod.Put, $"/api/issues/{key}/pull-request-state", request, ct);

    /// <summary>
    /// That this runner brought an issue's branch current with the trunk - see
    /// <see cref="BroughtCurrentRequest"/>. The route answers <c>204</c>, so
    /// there is nothing to read back; a non-2xx throws <see cref="HatchException"/>
    /// carrying the status, for the caller to tell a board that does not know the
    /// route from one that refused this write.
    /// </summary>
    public Task BroughtCurrentAsync(string key, BroughtCurrentRequest request, CancellationToken ct) =>
        Client.WriteAsync<IssueDto>(HttpMethod.Put, $"/api/issues/{key}/brought-current", request, ct);

    /// <summary>
    /// What the build on the tip of one issue's branch came to in one repository -
    /// see <see cref="BuildCheckRequest"/>. The remote is spelled the way this
    /// runner has it; the board canonicalises it.
    /// </summary>
    public Task<BuildCheckDto?> BuildCheckAsync(string key, BuildCheckRequest request, CancellationToken ct) =>
        Client.WriteAsync<BuildCheckDto>(HttpMethod.Put, $"/api/issues/{key}/build-check", request, ct);

    /// <summary>
    /// What one repository now holds for an issue's branch - see
    /// <see cref="LandingWriteRequest"/>. The remote is spelled the way this
    /// runner has it; the board canonicalises it.
    /// </summary>
    public Task<LandingDto?> LandedAsync(string key, LandingWriteRequest request, CancellationToken ct) =>
        Client.WriteAsync<LandingDto>(HttpMethod.Put, $"/api/issues/{key}/landing", request, ct);

    /// <summary>
    /// Says a marked issue's design is done. The board answers the same on a
    /// repeat and writes nothing.
    /// </summary>
    public Task<IssueDto?> DesignedAsync(string key, CancellationToken ct) =>
        Client.WriteAsync<IssueDto>(HttpMethod.Post, $"/api/issues/{key}/designed", null, ct);

    /// <summary>
    /// Every trunk verdict the board holds, read once per poll and matched
    /// locally against each checkout - a trunk is nobody's issue, so there is
    /// no issue to ride the verdict in on the way the branch checks do.
    /// </summary>
    public async Task<IReadOnlyList<TrunkBuildDto>> TrunkBuildsAsync(CancellationToken ct) =>
        await Client.GetAsync<List<TrunkBuildDto>>("/api/trunk-builds", ct) ?? [];

    /// <summary>
    /// What the build on the tip of one repository's trunk came to - see
    /// <see cref="TrunkBuildRequest"/>. The remote is spelled the way this
    /// runner has it; the board canonicalises it.
    /// </summary>
    public Task<TrunkBuildDto?> TrunkBuildAsync(TrunkBuildRequest request, CancellationToken ct) =>
        Client.WriteAsync<TrunkBuildDto>(HttpMethod.Put, "/api/trunk-builds", request, ct);

    /// <summary>
    /// Every playbook file verdict the board holds, and the path it is reading
    /// at - read once per poll and matched locally against each checkout, the
    /// same as <see cref="TrunkBuildsAsync"/>.
    /// </summary>
    public async Task<PlaybookFilesDto> PlaybookFilesAsync(CancellationToken ct) =>
        await Client.GetAsync<PlaybookFilesDto>("/api/playbook-files", ct) ?? new PlaybookFilesDto("", []);

    /// <summary>
    /// What one repository's trunk now holds for the playbook file path - see
    /// <see cref="PlaybookFileRequest"/>. The remote is spelled the way this
    /// runner has it; the board canonicalises it.
    /// </summary>
    public Task<PlaybookFileDto?> PlaybookFileAsync(PlaybookFileRequest request, CancellationToken ct) =>
        Client.WriteAsync<PlaybookFileDto>(HttpMethod.Put, "/api/playbook-files", request, ct);

    /// <summary>
    /// Every dependency file verdict the board holds, and the path it is
    /// reading at - read once per poll and matched locally against each
    /// checkout, the same as <see cref="PlaybookFilesAsync"/>.
    /// </summary>
    public async Task<DependencyFilesDto> DependencyFilesAsync(CancellationToken ct) =>
        await Client.GetAsync<DependencyFilesDto>("/api/dependency-files", ct) ?? new DependencyFilesDto("", []);

    /// <summary>
    /// What one repository's trunk now holds for the dependency file path -
    /// see <see cref="DependencyFileRequest"/>. The remote is spelled the way
    /// this runner has it; the board canonicalises it.
    /// </summary>
    public Task<DependencyFileDto?> DependencyFileAsync(DependencyFileRequest request, CancellationToken ct) =>
        Client.WriteAsync<DependencyFileDto>(HttpMethod.Put, "/api/dependency-files", request, ct);

    /// <summary>
    /// The path the changelog file lives at, every verdict the board holds for
    /// it, and which of <paramref name="remotes"/> - spelled as this runner's
    /// checkouts have them - some project elects for a changelog. This runner
    /// canonicalises nothing, so it asks the board which checkouts to read.
    /// </summary>
    public async Task<ChangelogFilesDto> ChangelogFilesAsync(IEnumerable<string> remotes, CancellationToken ct)
    {
        var query = string.Join("&", remotes.Distinct().Select(r => $"remote={Uri.EscapeDataString(r)}"));
        return await Client.GetAsync<ChangelogFilesDto>($"/api/changelog-files{(query.Length == 0 ? "" : "?" + query)}", ct)
               ?? new ChangelogFilesDto("", [], []);
    }

    /// <summary>
    /// The exact bytes one elected repository's trunk holds for the changelog
    /// file - see <see cref="ChangelogFileRequest"/>. The board judges them
    /// itself and, where the file is behind, files the task. The remote is
    /// spelled the way this runner has it; the board canonicalises it.
    /// </summary>
    public Task<ChangelogFileDto?> ChangelogFileAsync(ChangelogFileRequest request, CancellationToken ct) =>
        Client.WriteAsync<ChangelogFileDto>(HttpMethod.Put, "/api/changelog-files", request, ct);

    /// <summary>
    /// Files the bug HA-95's button would have filed for this trunk build. A
    /// key sends no body - express, the priority and the column are the
    /// project's own standing permission (HA-792), not this call's to name. A
    /// row that already has a bug answers that one again rather than filing a
    /// second.
    /// </summary>
    public Task<IssueDto?> TrunkBuildBugAsync(long id, CancellationToken ct) =>
        Client.WriteAsync<IssueDto>(HttpMethod.Post, $"/api/trunk-builds/{id}/bug", null, ct);

    /// <summary>
    /// The dispatch for one named issue.
    /// </summary>
    /// <param name="heldToken">
    /// The claim this runner is holding, so that its own lease does not fold its
    /// own dispatch. Absent everywhere a caller holds nothing.
    /// </param>
    public async Task<WorkDto?> WorkAsync(
        IReadOnlyList<CheckoutEntry> checkouts, string key, Guid? heldToken, CancellationToken ct,
        bool clones = false)
    {
        var parts = new List<string>();
        if (heldToken is { } token) parts.Add($"heldToken={token}");
        parts.AddRange(DeclareParts(checkouts, clones));
        parts.AddRange(TagParts());
        parts.AddRange(HasParts());
        parts.AddRange(ModelParts());
        parts.AddRange(DangerousParts());
        parts.AddRange(SigningParts());
        parts.AddRange(ForgeParts());
        parts.AddRange(DeclaredReadsParts());

        var query = parts.Count == 0 ? "" : $"?{string.Join('&', parts)}";
        return WithIssueUrl(await Client.GetAsync<WorkDto>($"/api/work/{key}{query}", ct));
    }

    /// <summary>
    /// Carries an express issue one column right, with no session - see
    /// docs/hatch.md, "The hop". A <c>409</c> is not a fault: the row changed
    /// between the scan and this call, the same as a lost claim race, and the
    /// caller walks on to the next clear row rather than treating it as a
    /// refusal.
    /// </summary>
    public async Task<(IssueDto? Issue, string? WalkOn)> HopAsync(
        IReadOnlyList<CheckoutEntry> checkouts, string key, CancellationToken ct, bool clones = false)
    {
        var parts = DeclareParts(checkouts, clones);
        parts.AddRange(TagParts());
        parts.AddRange(SigningParts());
        parts.AddRange(ForgeParts());
        var query = parts.Count == 0 ? "" : $"?{string.Join('&', parts)}";
        var answer = await Client.Send(HttpMethod.Post, $"/api/work/{key}/hop{query}", null, ct);

        if (answer.Conflict) return (null, answer.Sentence);
        if (!answer.Ok) throw new HatchException(Client.Refusal(answer, $"/api/work/{key}/hop"));
        if (answer.Body.Trim().Length == 0) return (null, null);

        return (System.Text.Json.JsonSerializer.Deserialize(answer.Body, HatchJson.Default.IssueDto), null);
    }

    /// <summary>
    /// Applies the verdict a check session recorded under <paramref name="heldToken"/> -
    /// see <c>VerdictWork</c> on the server for what each of pass, first fail and held
    /// second fail does to the issue. Null on a <c>404</c>: no unapplied verdict was
    /// found under this token, which is what a dirty tree or a tree moved off the
    /// session's branch is reported as by the caller, never as a thrown exception.
    /// </summary>
    public async Task<IssueDto?> VerdictAsync(
        IReadOnlyList<CheckoutEntry> checkouts, string key, Guid heldToken, CancellationToken ct, bool clones = false)
    {
        var parts = DeclareParts(checkouts, clones);
        parts.Add($"heldToken={heldToken}");
        var answer = await Client.Send(HttpMethod.Post, $"/api/work/{key}/verdict?{string.Join('&', parts)}", null, ct);
        if (answer.Status == System.Net.HttpStatusCode.NotFound) return null;
        if (!answer.Ok) throw new HatchException(Client.Refusal(answer, $"/api/work/{key}/verdict"));
        if (answer.Body.Trim().Length == 0) return null;
        return System.Text.Json.JsonSerializer.Deserialize(answer.Body, HatchJson.Default.IssueDto);
    }

    /// <summary>
    /// Confirms a pull request's merge against the one recorded on an issue
    /// waiting in review - see <see cref="PullRequestMergedRequest"/>. A
    /// <c>409</c> is not a fault, the same as <see cref="HopAsync"/> documents:
    /// the row changed between the poll's read and this write, and the caller
    /// walks on rather than treating it as a refusal.
    /// </summary>
    public async Task<(IssueDto? Issue, string? WalkOn)> MergedAsync(
        string key, PullRequestMergedRequest request, CancellationToken ct)
    {
        var answer = await Client.Send(HttpMethod.Post, $"/api/work/{key}/merged", request, ct);

        if (answer.Conflict) return (null, answer.Sentence);
        if (!answer.Ok) throw new HatchException(Client.Refusal(answer, $"/api/work/{key}/merged"));
        if (answer.Body.Trim().Length == 0) return (null, null);

        return (System.Text.Json.JsonSerializer.Deserialize(answer.Body, HatchJson.Default.IssueDto), null);
    }

    /// <summary>
    /// Reports a pull request closed without merging, against the one recorded
    /// on an issue in a column that merges it - see
    /// <see cref="PullRequestClosedRequest"/>. A <c>409</c> is not a fault, the
    /// same as <see cref="MergedAsync"/> documents: the column stopped merging
    /// its pull request, or the url no longer matches, between the poll's read
    /// and this write, and the caller walks on rather than treating it as a
    /// refusal.
    /// </summary>
    public async Task<(IssueDto? Issue, string? WalkOn)> ClosedAsync(
        string key, PullRequestClosedRequest request, CancellationToken ct)
    {
        var answer = await Client.Send(HttpMethod.Post, $"/api/work/{key}/closed", request, ct);

        if (answer.Conflict) return (null, answer.Sentence);
        if (!answer.Ok) throw new HatchException(Client.Refusal(answer, $"/api/work/{key}/closed"));
        if (answer.Body.Trim().Length == 0) return (null, null);

        return (System.Text.Json.JsonSerializer.Deserialize(answer.Body, HatchJson.Default.IssueDto), null);
    }

    /// <summary>
    /// Reports that the merge column has judged an issue's branch a pushback -
    /// see <see cref="PullRequestPushbackRequest"/>. A <c>409</c> is not a fault,
    /// the same as <see cref="MergedAsync"/> documents: the issue left the merge
    /// column, or its judgement changed, between the poll's read and this write,
    /// and the caller walks on rather than treating it as a refusal.
    /// </summary>
    public async Task<(IssueDto? Issue, string? WalkOn)> PushbackAsync(
        string key, PullRequestPushbackRequest request, CancellationToken ct)
    {
        var answer = await Client.Send(HttpMethod.Post, $"/api/work/{key}/pushback", request, ct);

        if (answer.Conflict) return (null, answer.Sentence);
        if (!answer.Ok) throw new HatchException(Client.Refusal(answer, $"/api/work/{key}/pushback"));
        if (answer.Body.Trim().Length == 0) return (null, null);

        return (System.Text.Json.JsonSerializer.Deserialize(answer.Body, HatchJson.Default.IssueDto), null);
    }

    /// <summary>
    /// Declares a ticket whose open pull request changes no files finished with no code - see
    /// <see cref="PullRequestEmptiedRequest"/>. A <c>409</c> is not a fault, the same as
    /// <see cref="MergedAsync"/> documents. Any other refusal throws with its status, since a
    /// <c>404</c> is a board that does not have the route and is told apart from the rest.
    /// </summary>
    public async Task<(IssueDto? Issue, string? WalkOn)> EmptiedAsync(
        string key, PullRequestEmptiedRequest request, CancellationToken ct)
    {
        var answer = await Client.Send(HttpMethod.Post, $"/api/work/{key}/emptied", request, ct);

        if (answer.Conflict) return (null, answer.Sentence);
        if (!answer.Ok) throw new HatchException(Client.Refusal(answer, $"/api/work/{key}/emptied"), answer.Status);
        if (answer.Body.Trim().Length == 0) return (null, null);

        return (System.Text.Json.JsonSerializer.Deserialize(answer.Body, HatchJson.Default.IssueDto), null);
    }

    /// <summary>
    /// Asks the board to land a trunk-landing issue in review that it has
    /// judged <see cref="WorkKinds.Land"/>: the route takes no body, re-judges
    /// the row itself, and writes the status move and the ticket's comment. Not
    /// named <c>LandedAsync</c> - that is the existing <c>PUT .../landing</c>.
    /// A <c>409</c> is not a fault, the same as <see cref="HopAsync"/>
    /// documents: the row moved, or the judgement changed, between the poll's
    /// read and this write, and the caller walks on rather than treating it as
    /// a refusal.
    /// </summary>
    public async Task<(IssueDto? Issue, string? WalkOn)> LandWorkAsync(string key, CancellationToken ct)
    {
        var answer = await Client.Send(HttpMethod.Post, $"/api/work/{key}/landed", null, ct);

        if (answer.Conflict) return (null, answer.Sentence);
        if (!answer.Ok) throw new HatchException(Client.Refusal(answer, $"/api/work/{key}/landed"));
        if (answer.Body.Trim().Length == 0) return (null, null);

        return (System.Text.Json.JsonSerializer.Deserialize(answer.Body, HatchJson.Default.IssueDto), null);
    }

    /// <summary>
    /// What a pass would take, without taking it.
    /// </summary>
    /// <remarks>
    /// The one caller left is <c>work --dry-run</c>, which spawns nothing and so
    /// holds nothing - and a walk that claimed in order to print a prompt would
    /// be the one thing a dry run must not do. Everywhere an increment actually
    /// follows, the queue picks and the claim decides; see <see cref="Picker"/>
    /// for why the second read there is the named one. The runner's name, where
    /// it has one, is sent as <see cref="QueueAsync"/> sends it.
    /// </remarks>
    public async Task<WorkDto?> NextAsync(
        IReadOnlyList<CheckoutEntry> checkouts, string? under, int offsetMinutes, CancellationToken ct,
        bool clones = false, bool mine = false, string? runner = null)
    {
        var scope = string.IsNullOrEmpty(under) ? "" : $"&ancestorKey={Uri.EscapeDataString(under)}";
        var narrowed = mine ? "&mine=true" : "";
        var asking = string.IsNullOrEmpty(runner) ? "" : $"&runner={Uri.EscapeDataString(runner)}";
        return WithIssueUrl(await Client.GetAsync<WorkDto>(
            $"/api/work/next?offsetMinutes={offsetMinutes}{scope}{narrowed}{asking}{Declare(checkouts, clones)}&{string.Join('&', DeclaredReadsParts())}", ct));
    }

    /// <summary>
    /// This runner's checkouts, as query parameters: a repeatable <c>remote=</c>
    /// per checkout that has one, and <c>standing=true</c> where one of them is
    /// the process's own, then a repeatable <c>tag=</c> per tag this runner
    /// carries, then a repeatable <c>has=</c> per entry it has, then a
    /// repeatable <c>model=</c> per model it offers and its
    /// <c>agent=</c>, then a repeatable <c>project=</c> per project it is bound to.
    /// Prefixed with <c>&amp;</c> for a query that already has something in
    /// it, which every caller's does.
    /// </summary>
    private string Declare(IReadOnlyList<CheckoutEntry> checkouts, bool clones = false) =>
        DeclareParts(checkouts, clones).Concat(TagParts())
            .Concat(HasParts())
            .Concat(ModelParts())
            .Concat(DangerousParts())
            .Concat(SigningParts())
            .Concat(ForgeParts())
            .Concat(ProjectParts())
            .ToList() is { Count: > 0 } parts
            ? $"&{string.Join('&', parts)}"
            : "";

    private IEnumerable<string> TagParts() => Tags.Select(t => $"tag={Uri.EscapeDataString(t)}");

    /// <summary>
    /// What this runner declares on the two reads that carry a brief - the next work and a named one. The queue
    /// sends <c>splits=true</c> itself, as it sends no brief.
    /// </summary>
    /// <remarks>
    /// <c>specification=true</c>: this runner reads the Specification beside the description. Without it the board
    /// hands an issue's Specification under <c>description</c>, for an older runner that reads nothing else.
    /// <c>splits=true</c>: this runner can be sent a ticket marked to be split. Without it the board holds that
    /// ticket back rather than hand it to a session that would not know what to do.
    /// </remarks>
    private static IEnumerable<string> DeclaredReadsParts() => ["specification=true", "splits=true"];

    private IEnumerable<string> HasParts() => Has.Select(h => $"has={Uri.EscapeDataString(h)}");

    private IEnumerable<string> ModelParts()
    {
        foreach (var model in Models()) yield return $"model={Uri.EscapeDataString(model)}";
        if (!string.IsNullOrWhiteSpace(Agent)) yield return $"agent={Uri.EscapeDataString(Agent)}";
    }

    private IEnumerable<string> DangerousParts() => RefusesDangerous ? ["dangerous=false"] : [];

    private IEnumerable<string> SigningParts()
    {
        if (Signing() is not { } answer) yield break;
        yield return $"signing={Uri.EscapeDataString(answer.State)}";
        if (answer.State == "fails" && !string.IsNullOrWhiteSpace(answer.Why))
            yield return $"signingWhy={Uri.EscapeDataString(answer.Why)}";
    }

    private IEnumerable<string> ForgeParts()
    {
        if (Forge() is not { } answer) yield break;
        yield return $"forge={Uri.EscapeDataString(answer.State)}";

        // forgeUntil is deliberately not sent on a read: a dispatch is judged on the word alone, and the
        // time is the beat's to carry.
        if (answer.State == "fails" && !string.IsNullOrWhiteSpace(answer.Why))
            yield return $"forgeWhy={Uri.EscapeDataString(answer.Why)}";
    }

    private IEnumerable<string> ProjectParts() => Projects.Select(p => $"project={Uri.EscapeDataString(p)}");

    private static List<string> DeclareParts(IReadOnlyList<CheckoutEntry> checkouts, bool clones = false)
    {
        var parts = checkouts.Where(c => c.Remote is not null)
            .Select(c => $"remote={Uri.EscapeDataString(c.Remote!)}")
            .ToList();
        if (checkouts.Any(c => c.Standing)) parts.Add("standing=true");
        if (clones) parts.Add("clones=true");
        return parts;
    }

    /// <summary>
    /// The dispatch, with a link to its issue whenever one can be made. Hatch
    /// answers with one only where the install has a public origin configured;
    /// otherwise the origin this runner reached Hatch at is the best address
    /// there is. Left null where that is not an absolute http(s) URL, so a
    /// session is never handed a relative link.
    /// </summary>
    private WorkDto? WithIssueUrl(WorkDto? work)
    {
        if (work is null || !string.IsNullOrEmpty(work.IssueUrl)) return work;

        return Uri.TryCreate(Client.Origin, UriKind.Absolute, out var origin)
            && origin.Scheme is "http" or "https"
                ? work with { IssueUrl = $"{Client.Origin}/issues/{work.Issue.Key}" }
                : work;
    }

    public async Task<IReadOnlyList<QuestionDto>> QuestionsAsync(string? key, bool open, CancellationToken ct)
    {
        var path = string.IsNullOrEmpty(key)
            ? $"/api/questions?open={open.ToString().ToLowerInvariant()}"
            : $"/api/issues/{key}/questions?open={open.ToString().ToLowerInvariant()}";

        return await Client.GetAsync<List<QuestionDto>>(path, ct) ?? [];
    }

    /// <summary>
    /// How many cards one page of the issue list asks for - the most a listing answers by default.
    /// A page shorter than this is the last one.
    /// </summary>
    internal const int IssuePageSize = 500;

    /// <summary>
    /// Every card a filter matches: <paramref name="path"/> (a <c>/api/issues?...</c> read with its filter
    /// already on it) asked a page at a time until a page is short. A Hatch older than the paging ignores
    /// <c>limit</c> and <c>offset</c> and answers everything every time, so a page that adds no card not seen
    /// already ends the read too - or it would never end. Cards are kept once by key, which also covers a row
    /// filed mid-read shifting an offset.
    /// </summary>
    private async Task<IReadOnlyList<IssueCardDto>> AllIssuesAsync(string path, CancellationToken ct)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var cards = new List<IssueCardDto>();

        for (var offset = 0; ; offset += IssuePageSize)
        {
            var page = await Client.GetAsync<List<IssueCardDto>>(
                $"{path}&limit={IssuePageSize}&offset={offset}", ct) ?? [];

            var added = 0;
            foreach (var card in page)
            {
                if (!seen.Add(card.Key)) continue;
                cards.Add(card);
                added++;
            }

            if (page.Count < IssuePageSize || added == 0) return cards;
        }
    }

    public Task<IReadOnlyList<IssueCardDto>> UnderAsync(string ancestorKey, CancellationToken ct) =>
        AllIssuesAsync($"/api/issues?ancestorKey={Uri.EscapeDataString(ancestorKey)}", ct);

    /// <summary>
    /// Releases a claim a dead loop left, by the token it recorded, as
    /// <see cref="ClaimOutcomes.Abandoned"/>. The status is the answer, not an
    /// error: <c>204</c> is a claim that was still that token's and is now
    /// released, and <c>409</c> or <c>404</c> one that had lapsed, been taken,
    /// or been cleared already. Null is a board that did not answer.
    /// </summary>
    public async Task<System.Net.HttpStatusCode?> ReleaseAbandonedAsync(string key, Guid token, CancellationToken ct)
    {
        var answer = await Client.Send(
            HttpMethod.Delete, $"/api/issues/{key}/claim?token={token}&outcome={ClaimOutcomes.Abandoned}", null, ct);
        return answer.Status;
    }

    /// <summary>The issues that record <paramref name="url"/> as their pull request, or as their contribution's - at most one, but a list, as the route is.</summary>
    public Task<IReadOnlyList<IssueCardDto>> PullRequestRecordedAsync(string url, CancellationToken ct) =>
        AllIssuesAsync($"/api/issues?pullRequestUrl={Uri.EscapeDataString(url)}", ct);

    /// <summary>The issue in <paramref name="projectId"/> whose contribution already names <paramref name="key"/> on <paramref name="instance"/> as its origin - at most one, but a list, as the route is.</summary>
    public Task<IReadOnlyList<IssueCardDto>> OriginRecordedAsync(
        int projectId, string instance, string key, CancellationToken ct) =>
        AllIssuesAsync(
            $"/api/issues?projectId={projectId}&originInstance={Uri.EscapeDataString(instance)}"
            + $"&originKey={Uri.EscapeDataString(key)}", ct);

    /// <summary>
    /// The bugs of <paramref name="projectId"/> whose title the board's substring search matches
    /// <paramref name="title"/>, open or closed - the caller compares the whole title, since the search
    /// itself would also return <c>"{title} 2"</c> for a <paramref name="title"/> of <c>"{title}"</c>.
    /// </summary>
    public Task<IReadOnlyList<IssueCardDto>> BugsTitledAsync(int projectId, string title, CancellationToken ct) =>
        AllIssuesAsync($"/api/issues?projectId={projectId}&type=bug&text={Uri.EscapeDataString(title)}", ct);

    /// <summary>
    /// Records that an issue came from outside - see <see cref="ContributionRequest"/>. A <c>409</c> is not a
    /// fault, the same as <see cref="MergedAsync"/> documents: somebody else holds this pull request, or this
    /// issue holds another, and the caller says so and walks on rather than treating it as a refusal.
    /// </summary>
    public async Task<(IssueDto? Issue, string? Conflict)> ContributionAsync(
        string key, ContributionRequest request, CancellationToken ct)
    {
        var path = $"/api/issues/{key}/contribution";
        var answer = await Client.Send(HttpMethod.Put, path, request, ct);

        if (answer.Conflict) return (null, answer.Sentence);
        if (!answer.Ok) throw new HatchException(Client.Refusal(answer, path), answer.Status);
        if (answer.Body.Trim().Length == 0) return (null, null);

        return (System.Text.Json.JsonSerializer.Deserialize(answer.Body, HatchJson.Default.IssueDto), null);
    }

    public Task<CommentDto?> CommentAsync(string key, string body, CancellationToken ct, string? kind = null) =>
        Client.PostAsync<CommentDto>($"/api/issues/{key}/comments", new CommentCreateRequest(body, Kind: kind), ct);

    /// <summary>
    /// The tests one finished run passed only on a second try - <c>POST /api/second-tries</c>. A non-2xx throws
    /// <see cref="HatchException"/> carrying the status, for the caller to tell a board that does not know the
    /// route (<c>404</c>) from one that refused this report.
    /// </summary>
    public Task<List<SecondTryOutcomeDto>?> SecondTriesAsync(SecondTriesRequest request, CancellationToken ct) =>
        Client.PostAsync<List<SecondTryOutcomeDto>>("/api/second-tries", request, ct);

    /// <summary>The open todos the calling key or person has, in every list it was let into - <c>GET /api/todos/mine</c>.</summary>
    public Task<MineTodosDto?> MineTodosAsync(CancellationToken ct) =>
        Client.GetAsync<MineTodosDto>("/api/todos/mine", ct);

    /// <summary>A dream added to the Dream Board; the server sets its author.</summary>
    public Task<DreamDto?> AddDreamAsync(DreamCreateRequest request, CancellationToken ct) =>
        Client.PostAsync<DreamDto>("/api/dreams", request, ct);

    /// <summary>A new issue - the runner's own filer, for the one case nothing short of it covers: a hard-limited session that is gone before it can file anything itself.</summary>
    public Task<IssueDto?> CreateIssueAsync(IssueCreateRequest request, CancellationToken ct) =>
        Client.PostAsync<IssueDto>("/api/issues", request, ct);

    public Task<CommentDto?> AskAsync(
        string key, string body, IReadOnlyList<QuestionOptionDto> options, CancellationToken ct,
        string? undo = null, string? reason = null) =>
        Client.PostAsync<CommentDto>(
            $"/api/issues/{key}/comments",
            new CommentCreateRequest(body, Kind: "question", Options: options.Count > 0 ? options : null, Undo: undo, Reason: reason),
            ct);

    /// <summary>A check session's own verdict on the issue it was looking at - see <see cref="VerdictCreateRequest"/>. The endpoint answers 204, so there is nothing to read back.</summary>
    public Task RecordVerdictAsync(string key, string verdict, string? findings, CancellationToken ct) =>
        Client.PostAsync<object>($"/api/issues/{key}/verdicts", new VerdictCreateRequest(verdict, findings), ct);

    /// <summary>
    /// Marks the issue stalled - an increment saying it left the ticket where it
    /// found it, and why. See <see cref="StallRequest"/>; <see cref="IssueStallController.PutStall"/>
    /// is what answers it.
    /// </summary>
    public Task<IssueDto?> StallAsync(string key, string why, CancellationToken ct) =>
        Client.WriteAsync<IssueDto>(HttpMethod.Put, $"/api/issues/{key}/stall", new StallRequest(why), ct);

    /// <summary>
    /// Marks messages to the agent read, and answers with the ones this call
    /// marked - so a caller learns what it has to say, not what exists. Exactly
    /// <paramref name="ids"/> when given, every unread one when null.
    /// </summary>
    public async Task<IReadOnlyList<CommentDto>> DeliverMessagesAsync(
        string key, IReadOnlyList<long>? ids, CancellationToken ct) =>
        await Client.PostAsync<List<CommentDto>>(
            $"/api/issues/{key}/messages/deliver", new MessageDeliverRequest(ids), ct) ?? [];

    public Task<WorkLogEntryDto?> WorkLogAsync(string key, WorkLogEntryRequest entry, CancellationToken ct) =>
        Client.PostAsync<WorkLogEntryDto>($"/api/issues/{key}/work-log", entry, ct);

    // ---- The conversational half, which used to be jq over curl ----

    /// <summary>The columns and every card on them, in the board's own order.</summary>
    public Task<BoardDto?> BoardAsync(CancellationToken ct) =>
        Client.GetAsync<BoardDto>("/api/board", ct);

    /// <summary>The columns alone, which is what <c>show</c> needs to name one.</summary>
    public async Task<IReadOnlyList<StatusDto>> StatusesAsync(CancellationToken ct) =>
        await Client.GetAsync<List<StatusDto>>("/api/statuses", ct) ?? [];

    /// <summary>One issue, whole: the brief, its edges and where it is.</summary>
    public Task<IssueDto?> IssueAsync(string key, CancellationToken ct) =>
        Client.GetAsync<IssueDto>($"/api/issues/{key}", ct);

    public async Task<IReadOnlyList<CommentDto>> CommentsAsync(string key, CancellationToken ct) =>
        await Client.GetAsync<List<CommentDto>>($"/api/issues/{key}/comments", ct) ?? [];

    /// <summary>
    /// What has happened to one issue, newest first - a page of the route's default size.
    /// With <paramref name="kinds"/>, only the events of those kinds, one <c>kind=</c> each.
    /// </summary>
    public async Task<IReadOnlyList<IssueEventDto>> EventsAsync(
        string key, CancellationToken ct, IReadOnlyList<string>? kinds = null)
    {
        var query = kinds is { Count: > 0 }
            ? "?" + string.Join("&", kinds.Select(k => "kind=" + Uri.EscapeDataString(k)))
            : "";
        return await Client.GetAsync<List<IssueEventDto>>($"/api/issues/{key}/events{query}", ct) ?? [];
    }

    /// <summary>Into a column. The board decides the rank; nothing here has an opinion about it.</summary>
    public Task<IssueDto?> MoveAsync(string key, int statusId, CancellationToken ct) =>
        Client.PostAsync<IssueDto>($"/api/issues/{key}/move", new IssueMoveRequest(statusId, null, null), ct);

    /// <summary>
    /// Marks the issue <c>local</c>, or lifts the mark with <c>inherit</c>.
    /// The server refuses a mark while a runner holds the issue.
    /// </summary>
    public Task<IssueDto?> HumanWorkAsync(string key, string value, CancellationToken ct) =>
        Client.WriteAsync<IssueDto>(HttpMethod.Put, $"/api/issues/{key}/human-work", new HumanWorkRequest(value), ct);

    /// <summary>One field at a time, which is all the CLI ever edits.</summary>
    public Task<IssueDto?> PatchAsync(string key, IssuePatchRequest patch, CancellationToken ct) =>
        Client.WriteAsync<IssueDto>(HttpMethod.Patch, $"/api/issues/{key}", patch, ct);

    /// <summary><paramref name="key"/> waits on <paramref name="dependsOnKey"/>.</summary>
    public Task<IssueDto?> DependAsync(string key, string dependsOnKey, CancellationToken ct) =>
        Client.PostAsync<IssueDto>(
            $"/api/issues/{key}/dependencies", new IssueDependencyRequest(dependsOnKey), ct);

    /// <summary>...no longer.</summary>
    public Task<IssueDto?> UndependAsync(string key, string dependsOnKey, CancellationToken ct) =>
        Client.WriteAsync<IssueDto>(
            HttpMethod.Delete, $"/api/issues/{key}/dependencies/{dependsOnKey}", null, ct);

    /// <summary>How <paramref name="key"/> would be split at its blocker. Writes nothing.</summary>
    public Task<SplitPlanDto?> SplitPlanAsync(
        string key, IReadOnlyList<string> blocked, IReadOnlyList<string> stays, CancellationToken ct,
        bool cut = false, IReadOnlyList<string>? needsOnlyWhatStays = null)
    {
        var query = string.Join("&",
            blocked.Select(k => "blocked=" + Uri.EscapeDataString(k))
                .Concat(stays.Select(k => "stays=" + Uri.EscapeDataString(k)))
                .Concat(cut ? ["cut=true"] : [])
                .Concat((needsOnlyWhatStays ?? []).Select(k => "needsOnlyWhatStays=" + Uri.EscapeDataString(k))));
        return Client.GetAsync<SplitPlanDto>($"/api/issues/{key}/split{(query.Length > 0 ? "?" + query : "")}", ct);
    }

    /// <summary>The split the plan showed, made.</summary>
    public Task<SplitResultDto?> SplitAsync(string key, SplitRequest request, CancellationToken ct) =>
        Client.PostAsync<SplitResultDto>($"/api/issues/{key}/split", request, ct);

    /// <summary>An ambition's capabilities in position order, each with its state, newest verdict and the epics serving it.</summary>
    public async Task<IReadOnlyList<CapabilityDto>> CapabilitiesAsync(string key, CancellationToken ct) =>
        await Client.GetAsync<List<CapabilityDto>>($"/api/issues/{key}/capabilities", ct) ?? [];

    /// <summary>A new capability on an ambition, at the end unless <paramref name="position"/> says where.</summary>
    public Task<CapabilityDto?> AddCapabilityAsync(string key, CapabilityCreateRequest request, CancellationToken ct) =>
        Client.PostAsync<CapabilityDto>($"/api/issues/{key}/capabilities", request, ct);

    /// <summary>One or both lines of a capability; a field left null keeps its value.</summary>
    public Task<CapabilityDto?> EditCapabilityAsync(string key, long id, CapabilityPatchRequest request, CancellationToken ct) =>
        Client.WriteAsync<CapabilityDto>(HttpMethod.Patch, $"/api/issues/{key}/capabilities/{id}", request, ct);

    /// <summary>Every id of the ambition, once, in the wanted order.</summary>
    public async Task<IReadOnlyList<CapabilityDto>> OrderCapabilitiesAsync(string key, IReadOnlyList<long> ids, CancellationToken ct) =>
        await Client.WriteAsync<List<CapabilityDto>>(
            HttpMethod.Put, $"/api/issues/{key}/capabilities/order", new CapabilityOrderRequest(ids), ct) ?? [];

    /// <summary>Takes a capability off its ambition. The route answers 204, so there is nothing to read back.</summary>
    public Task RemoveCapabilityAsync(string key, long id, CancellationToken ct) =>
        Client.WriteAsync<object>(HttpMethod.Delete, $"/api/issues/{key}/capabilities/{id}", null, ct);

    /// <summary>A verdict on a capability: whether it holds, as of a sha.</summary>
    public Task<CapabilityVerdictDto?> JudgeCapabilityAsync(
        string key, long id, CapabilityVerdictRequest request, CancellationToken ct) =>
        Client.PostAsync<CapabilityVerdictDto>($"/api/issues/{key}/capabilities/{id}/verdicts", request, ct);

    /// <summary>A project's capabilities, those under an ambition first and then the loose ones; only the loose ones when <paramref name="loose"/>.</summary>
    public async Task<IReadOnlyList<CapabilityDto>> ProjectCapabilitiesAsync(int projectId, bool loose, CancellationToken ct) =>
        await Client.GetAsync<List<CapabilityDto>>(
            $"/api/projects/{projectId}/capabilities{(loose ? "?loose=true" : "")}", ct) ?? [];

    /// <summary>A project's areas in render order: a top-level area, then those under it.</summary>
    public async Task<IReadOnlyList<AreaDto>> ProjectAreasAsync(int projectId, CancellationToken ct) =>
        await Client.GetAsync<List<AreaDto>>($"/api/projects/{projectId}/areas", ct) ?? [];

    /// <summary>A new area in a project, last among its siblings; `parentId` puts it under a top-level area.</summary>
    public Task<AreaDto?> AddAreaAsync(int projectId, AreaCreateRequest request, CancellationToken ct) =>
        Client.PostAsync<AreaDto>($"/api/projects/{projectId}/areas", request, ct);

    /// <summary>An area's name, its summary, or both; a field left null keeps its value. Never carries a parent.</summary>
    public Task<AreaDto?> EditAreaAsync(long id, AreaPatchRequest request, CancellationToken ct) =>
        Client.WriteAsync<AreaDto>(HttpMethod.Patch, $"/api/areas/{id}", request, ct);

    /// <summary>Each area's TRL and what stops the next level, for the one project or every one the key can see.</summary>
    public Task<ReadinessDto?> ReadinessAsync(int? projectId, DateTimeOffset? since, CancellationToken ct)
    {
        var query = new List<string>();
        if (projectId is { } id) query.Add($"projectId={id}");
        if (since is { } from) query.Add($"since={Uri.EscapeDataString(from.ToString("o", System.Globalization.CultureInfo.InvariantCulture))}");

        return Client.GetAsync<ReadinessDto>($"/api/readiness{(query.Count == 0 ? "" : "?" + string.Join("&", query))}", ct);
    }

    /// <summary>A project's ladder: the version, the ladder and its YAML, and who last changed it.</summary>
    public Task<ProjectLadderDto?> LadderAsync(int projectId, CancellationToken ct) =>
        Client.GetAsync<ProjectLadderDto>($"/api/projects/{projectId}/ladder", ct);

    /// <summary>A project's ladder proposals in one state, or <c>all</c>, oldest first.</summary>
    public async Task<List<LadderProposalDto>> LadderProposalsAsync(int projectId, string state, CancellationToken ct) =>
        await Client.GetAsync<List<LadderProposalDto>>($"/api/projects/{projectId}/ladder/proposals?state={Uri.EscapeDataString(state)}", ct) ?? [];

    /// <summary>A new loose capability on a project: no ambition, so no position.</summary>
    public Task<CapabilityDto?> AddProjectCapabilityAsync(int projectId, CapabilityCreateRequest request, CancellationToken ct) =>
        Client.PostAsync<CapabilityDto>($"/api/projects/{projectId}/capabilities", request, ct);

    /// <summary>One or more lines of a capability named by its own id; a field left null keeps its value.</summary>
    public Task<CapabilityDto?> EditCapabilityByIdAsync(long id, CapabilityPatchRequest request, CancellationToken ct) =>
        Client.WriteAsync<CapabilityDto>(HttpMethod.Patch, $"/api/capabilities/{id}", request, ct);

    /// <summary>
    /// The same edit with a body sent as it stands. A take-out sends <c>areaId</c> and <c>level</c> as null, and the
    /// client leaves a null out of a typed request, which would send nothing.
    /// </summary>
    public Task<CapabilityDto?> EditCapabilityByIdAsync(long id, RawJson body, CancellationToken ct) =>
        Client.WriteAsync<CapabilityDto>(HttpMethod.Patch, $"/api/capabilities/{id}", body, ct);

    /// <summary>Takes a capability away by its own id. The route answers 204, so there is nothing to read back.</summary>
    public Task RemoveCapabilityByIdAsync(long id, CancellationToken ct) =>
        Client.WriteAsync<object>(HttpMethod.Delete, $"/api/capabilities/{id}", null, ct);

    /// <summary>A verdict on a capability named by its own id: whether it holds, as of a sha.</summary>
    public Task<CapabilityVerdictDto?> JudgeCapabilityByIdAsync(long id, CapabilityVerdictRequest request, CancellationToken ct) =>
        Client.PostAsync<CapabilityVerdictDto>($"/api/capabilities/{id}/verdicts", request, ct);

    /// <summary>The capabilities an epic serves, each with the ambition it belongs to.</summary>
    public async Task<IReadOnlyList<ServedCapabilityDto>> ServesAsync(string key, CancellationToken ct) =>
        await Client.GetAsync<List<ServedCapabilityDto>>($"/api/issues/{key}/serves", ct) ?? [];

    /// <summary>Replaces the set an epic serves; an empty list clears it.</summary>
    public async Task<IReadOnlyList<ServedCapabilityDto>> SetServesAsync(string key, IReadOnlyList<long> ids, CancellationToken ct) =>
        await Client.WriteAsync<List<ServedCapabilityDto>>(
            HttpMethod.Put, $"/api/issues/{key}/serves", new IssueServesWriteRequest(ids), ct) ?? [];

    /// <summary>An ambition's changes to its capabilities, newest first, each with its entries and recorded outcomes.</summary>
    public async Task<IReadOnlyList<ChangeDto>> ChangesAsync(string key, CancellationToken ct) =>
        await Client.GetAsync<List<ChangeDto>>($"/api/issues/{key}/changes", ct) ?? [];

    /// <summary>One epic's outcome on one of the ambition's changes.</summary>
    public Task<ChangeOutcomeDto?> RecordOutcomeAsync(string key, long eventId, ChangeOutcomeRequest request, CancellationToken ct) =>
        Client.PostAsync<ChangeOutcomeDto>($"/api/issues/{key}/changes/{eventId}/outcomes", request, ct);

    /// <summary>A story's own say over whether its tasks share one branch and one pull request: <c>on</c>, <c>off</c> or <c>inherit</c>.</summary>
    public Task<IssueDto?> SetOnePrAsync(string key, string value, CancellationToken ct) =>
        Client.WriteAsync<IssueDto>(HttpMethod.Put, $"/api/issues/{key}/one-pr", new OnePrRequest(value), ct);

    /// <summary>Flags the issue as dangerous to run, with the reason; an empty reason clears it.</summary>
    public Task<IssueDto?> SetDangerousAsync(string key, string reason, CancellationToken ct) =>
        Client.WriteAsync<IssueDto>(HttpMethod.Put, $"/api/issues/{key}/dangerous", new DangerousRequest(reason), ct);

    /// <summary>A project's known failures; <paramref name="retired"/> is <c>false</c>, <c>true</c> or <c>all</c>.</summary>
    public async Task<IReadOnlyList<KnownFailureDto>> KnownFailuresAsync(int projectId, string retired, CancellationToken ct) =>
        await Client.GetAsync<List<KnownFailureDto>>(
            $"/api/projects/{projectId}/known-failures?retired={Uri.EscapeDataString(retired)}", ct) ?? [];

    /// <summary>Records a known failure on a project, or re-confirms the active one of the same name.</summary>
    public Task<KnownFailureDto?> AddKnownFailureAsync(int projectId, KnownFailureRequest request, CancellationToken ct) =>
        Client.PostAsync<KnownFailureDto>($"/api/projects/{projectId}/known-failures", request, ct);

    /// <summary>Retires a known failure, with an optional note.</summary>
    public Task<KnownFailureDto?> RetireKnownFailureAsync(int projectId, int id, string? note, CancellationToken ct) =>
        Client.PostAsync<KnownFailureDto>(
            $"/api/projects/{projectId}/known-failures/{id}/retire", new KnownFailureRetireRequest(note), ct);

    /// <summary>Omits a runner from the issue, with the reason; the answer is the issue with its omitted runners as they now stand.</summary>
    public Task<IssueDto?> OmitRunnerAsync(string key, string runner, string reason, CancellationToken ct) =>
        Client.WriteAsync<IssueDto>(
            HttpMethod.Put, $"/api/issues/{key}/omitted-runners/{Uri.EscapeDataString(runner)}", new OmitRunnerRequest(reason), ct);

    /// <summary>
    /// Lifts the issue's own omission of a runner. Not <c>WriteAsync</c>:
    /// that turns every <c>404</c> into the fixed "no such issue or route" and drops the
    /// body, which is where the API says an omission is inherited from an ancestor. A
    /// <c>404</c> with a body is therefore a refusal sentence to print, not a fault; an
    /// empty-bodied one (an unknown issue) still throws.
    /// </summary>
    public async Task<(IssueDto? Issue, string? Refusal)> LiftOmissionAsync(string key, string runner, CancellationToken ct)
    {
        var path = $"/api/issues/{key}/omitted-runners/{Uri.EscapeDataString(runner)}";
        var answer = await Client.Send(HttpMethod.Delete, path, null, ct);

        if (answer.Status == System.Net.HttpStatusCode.NotFound && answer.Body.Trim().Length > 0) return (null, answer.Sentence);
        if (!answer.Ok) throw new HatchException(Client.Refusal(answer, path), answer.Status);
        if (answer.Body.Trim().Length == 0) return (null, null);

        return (System.Text.Json.JsonSerializer.Deserialize(answer.Body, HatchJson.Default.IssueDto), null);
    }

    /// <summary>Declares the issue finished with no code, with the reason; an empty reason clears the declaration.</summary>
    public Task<IssueDto?> SetNoCodeAsync(string key, string reason, CancellationToken ct) =>
        Client.WriteAsync<IssueDto>(HttpMethod.Put, $"/api/issues/{key}/no-code", new NoCodeRequest(reason), ct);

    /// <summary>Replaces the issue's human note whole; a note with all three parts empty clears it.</summary>
    public Task<IssueDto?> SetHumanNoteAsync(string key, HumanNoteDto note, CancellationToken ct) =>
        Client.WriteAsync<IssueDto>(HttpMethod.Put, $"/api/issues/{key}/human-note", note, ct);

    /// <summary>Marks the issue a stopgap with the reason and, where given, the issue that fixes the cause; an empty reason clears both.</summary>
    public Task<IssueDto?> SetStopgapAsync(string key, string reason, string? causeKey, CancellationToken ct) =>
        Client.WriteAsync<IssueDto>(HttpMethod.Put, $"/api/issues/{key}/stopgap", new StopgapRequest(reason, causeKey), ct);

    /// <summary>Sets the issue's picks; a null field is left alone.</summary>
    public Task<IssueDto?> SetPicksAsync(string key, IssuePicksRequest request, CancellationToken ct) =>
        Client.WriteAsync<IssueDto>(HttpMethod.Patch, $"/api/issues/{key}/picks", request, ct);

    /// <summary>
    /// Stores the pull request a session wrote but could not open, on the issue. A `409` - a url is
    /// already recorded - is the program's ordinary error exit.
    /// </summary>
    public Task<IssueDto?> PutWaitingPullRequestAsync(string key, WaitingPullRequestRequest request, CancellationToken ct) =>
        Client.WriteAsync<IssueDto>(HttpMethod.Put, $"/api/issues/{key}/waiting-pull-request", request, ct);

    /// <summary>The release note a session wrote for the issue, written under the claim the runner holds.</summary>
    public Task<IssueDto?> ReleaseNoteAsync(string key, string note, Guid heldToken, CancellationToken ct) =>
        Client.WriteAsync<IssueDto>(
            HttpMethod.Put, $"/api/issues/{key}/release-note?heldToken={heldToken}",
            new ReleaseNoteRequest(note), ct);

    /// <summary>
    /// A session says it will not split the ticket it was sent to split, and why. No token goes: the board knows
    /// the claim by the key's name, as it does for a split.
    /// </summary>
    public Task<IssueDto?> DeclineSplitAsync(string key, string reason, CancellationToken ct) =>
        Client.WriteAsync<IssueDto>(
            HttpMethod.Post, $"/api/issues/{key}/split-request/declined", new SplitDeclinedRequest(reason), ct);

    /// <summary>An answer to a question, which is a comment that names the one it answers.</summary>
    public Task<CommentDto?> AnswerAsync(string key, long questionId, string body, CancellationToken ct) =>
        Client.PostAsync<CommentDto>(
            $"/api/issues/{key}/comments",
            new CommentCreateRequest(body, Kind: "answer", AnswersId: questionId),
            ct);
}

/// <summary>The reasons a pass folded past what it folded past, counted rather than listed.</summary>
/// <remarks>
/// A column of two hundred cards folded for four reasons is four facts, and the
/// list of two hundred is not one of them.
/// </remarks>
public static class Digest
{
    /// <summary>
    /// The sentence of the first row folded because heavy rows are waiting on the
    /// session window, or null when no row is. Told apart by the row's kind, never
    /// by its words.
    /// </summary>
    public static string? Saving(IReadOnlyList<QueueEntryDto>? queue) =>
        queue?.FirstOrDefault(q => q.BlockedKind == BlockedKinds.Usage && q.Blocked is { Length: > 0 })?.Blocked;

    /// <summary>The folded rows, grouped by reason, commonest first and then alphabetically.</summary>
    public static IReadOnlyList<string> Of(IReadOnlyList<QueueEntryDto> queue)
    {
        var folded = queue.Where(q => q.Blocked is { Length: > 0 }).ToList();
        if (folded.Count == 0) return [];

        var groups = folded
            .GroupBy(q => q.Blocked!)
            .Select(g => (Count: g.Count(), Why: g.Key))
            .OrderByDescending(g => g.Count)
            .ThenBy(g => g.Why, StringComparer.Ordinal)
            .ToList();

        var width = groups.Max(g => g.Count.ToString().Length);
        return groups.Select(g => $"hatch:     {g.Count.ToString().PadLeft(width)}  {g.Why}").ToList();
    }

    /// <summary>
    /// The folded rows that sit in a higher tier than the ticket the pass is
    /// about to spawn, in queue order - the ones a grouped count would hide the
    /// one name that matters out of. The tiers are the dispatcher's own walk:
    /// see <see cref="Rank"/>.
    /// </summary>
    public static IReadOnlyList<QueueEntryDto> Above(
        IReadOnlyList<QueueEntryDto> queue, string spawnedPriority, string? spawnedProjectPriority = null)
    {
        var floor = Rank(spawnedPriority, spawnedProjectPriority);
        return queue.Where(q => q.Blocked is { Length: > 0 } && Rank(q.Issue.Priority, q.ProjectPriority) < floor).ToList();
    }

    /// <summary>
    /// A row's place in the dispatcher's walk, lowest first: an emergency in an
    /// unpaused project; then an expedited project's rows at expedited, normal,
    /// low and economy; then a normal project's at the same four; then a low
    /// project's at the same four; then a paused issue or a paused project's
    /// row, which is never worked. A null or unknown level on either side
    /// reads as normal.
    ///
    /// <para>That is fourteen tiers: emergency 0; an expedited project's four
    /// 1-4; a normal project's 5-8; a low project's 9-12, after every normal
    /// project's and before paused; paused 13.</para>
    /// </summary>
    private static int Rank(string priority, string? projectPriority)
    {
        var level = Level(priority);
        if (level == PriorityLevels.Paused || projectPriority == ProjectPriorities.Paused) return 13;
        if (level == PriorityLevels.Emergency) return 0;

        var within = level switch
        {
            PriorityLevels.Expedited => 0,
            PriorityLevels.Low => 2,
            PriorityLevels.Economy => 3,
            _ => 1,
        };
        var band = projectPriority switch
        {
            ProjectPriorities.Expedited => 0,
            ProjectPriorities.Low => 2,
            _ => 1,
        };
        return 1 + band * 4 + within;
    }

    private static int Level(string name) => PriorityLevels.TryParse(name, out var level) ? level : PriorityLevels.Normal;
}
