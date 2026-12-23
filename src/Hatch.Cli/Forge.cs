using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Hatch.Cli;

/// <summary>One check that failed: what it is called, where to read it, and the job behind it where the forge has one.</summary>
/// <param name="Url">The check's own page, or null where it gave none.</param>
/// <param name="JobId">The id <c>gh run view --job</c> reads a log by. Set only for a check run - a commit status has no job.</param>
public sealed record FailingCheck(string Name, string? Url, long? JobId = null);

/// <summary>What the build on one sha came to - see <see cref="BuildVerdicts"/>.</summary>
public sealed record BuildRead(string Verdict, IReadOnlyList<FailingCheck> Failing);

/// <summary>
/// What a forge answered: the build, or why it could not say. The forge does not
/// complain itself - the poll's dedupe lives in its own closure, and a forge that
/// spoke directly would repeat itself every interval.
/// </summary>
/// <param name="Why">One line, for a sentence. Null for a fake that says nothing.</param>
public sealed record ForgeAnswer(BuildRead? Read, string? Why);

/// <summary>
/// What a forge answered about a pull request: the state, or why it could not
/// say. The forge does not complain itself - the caller's dedupe does.
/// </summary>
/// <param name="State">One of <see cref="PullRequestStates"/>.</param>
/// <param name="Why">One line, for a sentence. Null where <paramref name="State"/> was read.</param>
/// <param name="HeadSha">The pull request's own head sha. Null where it was not read.</param>
/// <param name="Number">The pull request's own number. Null where it was not read.</param>
/// <param name="MergeState">One of <see cref="MergeStates"/>. Null where it was not read - a failed read, a local path, a fake that says nothing - which is not the same as <see cref="MergeStates.Unknown"/>.</param>
/// <param name="ReviewDecision">One of <see cref="ReviewDecisions"/>. Null where it was not read, which is not the same as <see cref="ReviewDecisions.None"/>.</param>
/// <param name="Base">The branch the pull request merges into, by name. Null where it was not read.</param>
/// <param name="BaseSha">That branch's tip at the time of this read. Null where it was not read.</param>
/// <param name="HeadBranch">The branch the pull request comes from, by name. Null where it was not read.</param>
/// <param name="AuthorLogin">Who opened it. Null where it was not read, or the account is gone.</param>
/// <param name="IsCrossRepository">Whether its head is in another repository, which is a fork. Null where the forge did not say.</param>
/// <param name="Title">Its title. Null where it was not read.</param>
/// <param name="Body">Its description, verbatim. Null where it was not read; empty where it has none.</param>
/// <param name="CreatedAt">When it was opened. Null where it was not read.</param>
/// <param name="ChangedFiles">How many files it changes. Null where it was not read, which is not the same as 0.</param>
public sealed record PullRequestAnswer(
    string? State, string? Why, string? HeadSha = null, long? Number = null, string? MergeState = null,
    string? ReviewDecision = null, string? Base = null, string? BaseSha = null,
    string? HeadBranch = null, string? AuthorLogin = null, bool? IsCrossRepository = null,
    string? Title = null, string? Body = null, DateTimeOffset? CreatedAt = null, int? ChangedFiles = null);

/// <summary>
/// What a forge answered about how a pull request's author relates to its repository:
/// the forge's own word for it, or why it could not say.
/// </summary>
/// <param name="Association">Stored as the forge gives it (<c>MEMBER</c>, <c>OWNER</c>, <c>COLLABORATOR</c>, <c>NONE</c>...). Null where it was not read.</param>
/// <param name="Why">One line, for a sentence. Null where <paramref name="Association"/> was read.</param>
public sealed record AssociationAnswer(string? Association, string? Why);

/// <summary>
/// What a forge answered about every open pull request of a checkout at once: the
/// open ones by url, or why it could not say. Absence means nothing - see
/// <see cref="IForge.ReadOpenPullRequestsAsync"/>.
/// </summary>
/// <param name="Open">The open pull requests the forge listed, keyed by url with no trailing slash and compared case-insensitively. Null where the list was not read.</param>
/// <param name="Why">One line, for a sentence. Null where <paramref name="Open"/> was read.</param>
public sealed record PullRequestListAnswer(IReadOnlyDictionary<string, PullRequestAnswer>? Open, string? Why)
{
    /// <summary>The listed pull request at <paramref name="url"/>, or null where the list does not hold it. Case and a trailing <c>/</c> do not matter.</summary>
    public PullRequestAnswer? Find(string url) =>
        Open is not null && Open.TryGetValue(url.TrimEnd('/'), out var hit) ? hit : null;
}

/// <summary>What a forge answered about closing a pull request: whether it took, or why it did not.</summary>
/// <param name="Closed">True where the pull request was closed.</param>
/// <param name="Why">One line, for a sentence. Null where <paramref name="Closed"/> is true.</param>
public sealed record CloseAnswer(bool Closed, string? Why);

/// <summary>What a forge answered about a merge attempt: whether it took, or why it did not.</summary>
/// <param name="Merged">True where the merge went through.</param>
/// <param name="Why">One line, for a sentence. Null where <paramref name="Merged"/> is true.</param>
public sealed record MergeAnswer(bool Merged, string? Why);

/// <summary>What a forge answered about reading a pull request's body: the body, or why it could not say.</summary>
/// <param name="Body">The body as the forge holds it - empty for a pull request with none. Null where it was not read.</param>
/// <param name="Why">One line, for a sentence. Null where <paramref name="Body"/> was read.</param>
public sealed record PullRequestBodyAnswer(string? Body, string? Why);

/// <summary>What a forge answered about rewriting a pull request's body: whether it took, or why it did not.</summary>
/// <param name="Edited">True where the body was written.</param>
/// <param name="Why">One line, for a sentence. Null where <paramref name="Edited"/> is true.</param>
public sealed record BodyEditAnswer(bool Edited, string? Why);

/// <summary>What a forge answered about commenting on a pull request: whether it took, or why it did not.</summary>
/// <param name="Commented">True where the comment was posted.</param>
/// <param name="Why">One line, for a sentence. Null where <paramref name="Commented"/> is true.</param>
public sealed record CommentAnswer(bool Commented, string? Why);

/// <summary>What a forge answered about opening a pull request: where it is, or why it could not be opened.</summary>
/// <param name="Url">The pull request's address - the new one, or the one that already stood on the branch. Null where none was opened.</param>
/// <param name="Why">One line, for a sentence. Null where <paramref name="Url"/> is set.</param>
public sealed record PullRequestOpenAnswer(string? Url, string? Why);

/// <summary>One of <see cref="UpdateOutcomes"/>, or the reason no outcome was reached - see <see cref="UpdateAnswer"/>.</summary>
public static class UpdateOutcomes
{
    /// <summary>The branch now holds the trunk, by a merge commit the forge made.</summary>
    public const string Updated = "updated";

    /// <summary>The branch conflicts with the trunk - nothing was pushed, and this is not a reason to retry.</summary>
    public const string Conflicted = "conflicted";

    /// <summary>
    /// The forge would make the merge, but not with this sign-in: the trunk's side changes a CI
    /// workflow file, and the credential may not write one (a <c>gh</c> token without the
    /// <c>workflow</c> scope, an app without the workflows permission). Nothing was pushed, and
    /// asking the forge again will not change its answer.
    /// </summary>
    public const string WorkflowRefused = "workflow-refused";

    /// <summary>
    /// Whether <paramref name="why"/> is the forge refusing a change to a workflow file for want of
    /// a scope or permission - GitHub's words for an OAuth token and for an app, matched loosely so
    /// a reworded line still reads as the same refusal.
    /// </summary>
    public static bool RefusesWorkflow(string? why) =>
        why is { Length: > 0 }
        && why.Contains("refusing to allow", StringComparison.OrdinalIgnoreCase)
        && why.Contains("workflow", StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// What a forge answered about bringing a pull request's branch current:
/// updated, conflicting, or why neither - see <see cref="UpdateOutcomes"/>.
/// </summary>
/// <param name="Outcome">One of <see cref="UpdateOutcomes"/>, or null where neither was reached.</param>
/// <param name="Why">One line, for a sentence. Null where <paramref name="Outcome"/> is <see cref="UpdateOutcomes.Updated"/>.</param>
public sealed record UpdateAnswer(string? Outcome, string? Why);

/// <summary>One of <see cref="RerunOutcomes"/>, or the reason no outcome was reached - see <see cref="RerunAnswer"/>.</summary>
public static class RerunOutcomes
{
    /// <summary>The job was queued to run again.</summary>
    public const string Reran = "reran";
}

/// <summary>What a forge answered about a re-run attempt: that it started, or why not - see <see cref="RerunOutcomes"/>.</summary>
/// <param name="Outcome">One of <see cref="RerunOutcomes"/>, or null where it was not reached.</param>
/// <param name="Why">One line, for a sentence. Null where <paramref name="Outcome"/> is <see cref="RerunOutcomes.Reran"/>.</param>
public sealed record RerunAnswer(string? Outcome, string? Why);

/// <summary>One of <see cref="RunnerForge.Words"/>, or no answer - see <see cref="ForgeSignInAnswer"/>.</summary>
public static class ForgeSignInStates
{
    /// <summary>The forge accepted the runner's sign-in.</summary>
    public const string Works = RunnerForge.Works;

    /// <summary>The forge refused it, or there is no <c>gh</c> to ask.</summary>
    public const string Fails = RunnerForge.Fails;
}

/// <summary>
/// What a forge answered about whether this runner is signed in to it: <c>works</c>
/// or <c>fails</c>, or nothing where the question could not be put - a host that
/// cannot be reached, a check that ran out of time, a repository with no forge.
/// A missing answer is weather, and leaves whatever was known before standing.
/// </summary>
/// <param name="State">One of <see cref="ForgeSignInStates"/>. Null is no answer.</param>
/// <param name="Why">One line, masked and at most <see cref="RunnerForge.MaxWhyLength"/> characters, beside <c>fails</c> only.</param>
public sealed record ForgeSignInAnswer(string? State, string? Why);

/// <summary>
/// Where a runner reads the build on a branch's tip from. A seam so a test can
/// say what the build came to without a forge to ask.
/// </summary>
public interface IForge
{
    /// <summary>The build on <paramref name="sha"/>, or why it could not be read.</summary>
    Task<ForgeAnswer> ReadAsync(string sha, CancellationToken ct);

    /// <summary>
    /// The lines of a failing check's log that lead up to its failure, or null
    /// where there is no log to give. See <see cref="GhForge.Excerpt"/>.
    /// </summary>
    Task<string?> LogAsync(FailingCheck check, CancellationToken ct);

    /// <summary>
    /// The pull request's own state - merged, open, or closed without merging.
    /// The only read that tells a merge from a close: see <see cref="PullRequestStates"/>.
    /// </summary>
    Task<PullRequestAnswer> ReadPullRequestAsync(string url, CancellationToken ct);

    /// <summary>
    /// Every open pull request of the checkout's repository, in one read. Absence from the list
    /// means nothing: <c>--state open</c> cannot tell a merged pull request from a closed one,
    /// from one past the list's limit, or from another repository's. Only
    /// <see cref="ReadPullRequestAsync"/> can.
    /// </summary>
    Task<PullRequestListAnswer> ReadOpenPullRequestsAsync(CancellationToken ct);

    /// <summary>
    /// How the author of pull request <paramref name="number"/> relates to the repository, in the forge's
    /// own word. A read of its own, since the list cannot carry it: only a pull request being considered pays it.
    /// </summary>
    Task<AssociationAnswer> ReadAssociationAsync(long number, CancellationToken ct);

    /// <summary>Merges the pull request at <paramref name="url"/>, provided its head is still <paramref name="sha"/>.</summary>
    Task<MergeAnswer> MergeAsync(string url, string sha, CancellationToken ct);

    /// <summary>Closes the pull request at <paramref name="url"/> without merging it. Its branch is left where it is.</summary>
    Task<CloseAnswer> CloseAsync(string url, CancellationToken ct);

    /// <summary>The body of the pull request at <paramref name="url"/>, or why it could not be read. An empty body is a body.</summary>
    Task<PullRequestBodyAnswer> ReadBodyAsync(string url, CancellationToken ct);

    /// <summary>Replaces the body of the pull request at <paramref name="url"/> with <paramref name="body"/>.</summary>
    Task<BodyEditAnswer> EditBodyAsync(string url, string body, CancellationToken ct);

    /// <summary>Posts <paramref name="body"/> as a comment on the pull request at <paramref name="url"/>.</summary>
    Task<CommentAnswer> CommentAsync(string url, string body, CancellationToken ct);

    /// <summary>
    /// Opens a pull request from <paramref name="head"/> into <paramref name="trunk"/>. A branch that
    /// already has one answers with that one's url, so that asking again records it.
    /// </summary>
    Task<PullRequestOpenAnswer> OpenPullRequestAsync(string head, string trunk, string title, string body, CancellationToken ct);

    /// <summary>
    /// Brings pull request <paramref name="number"/>'s branch current with the
    /// trunk by a merge commit, on the forge - provided its head is still
    /// <paramref name="sha"/>.
    /// </summary>
    Task<UpdateAnswer> UpdateAsync(long number, string sha, CancellationToken ct);

    /// <summary>Re-runs the job behind <paramref name="check"/>, provided it has one - see <see cref="FailingCheck.JobId"/>.</summary>
    Task<RerunAnswer> RerunAsync(FailingCheck check, CancellationToken ct);

    /// <summary>
    /// The forge's own page for <paramref name="filePath"/> on <paramref name="trunk"/>, or null where there is
    /// none to give - no <c>gh</c>, not signed in, a local-path repository, or a refusal. A missing link is
    /// never a failure and is never complained about.
    /// </summary>
    Task<string?> FileUrlAsync(string filePath, string trunk, CancellationToken ct);

    /// <summary>
    /// Whether this runner is signed in to the checkout's forge, asked of <c>gh</c> with its input closed
    /// and ended after <paramref name="limit"/>. No answer where the forge could not be reached, the
    /// check ran out of time, or the repository is a local path.
    /// </summary>
    Task<ForgeSignInAnswer> CheckSignInAsync(TimeSpan limit, CancellationToken ct);
}

/// <summary>
/// The build on a sha, read by asking the runner's own <c>gh</c> - as whichever
/// account it is signed in as, spending that account's API budget.
/// </summary>
/// <remarks>
/// <para>Nothing here names a forge or inspects a host. <c>gh</c> is handed the
/// board's own identity for the repository where the project binds one
/// (<c>host/owner/repo</c>, which is <c>gh</c>'s own <c>[HOST/]OWNER/REPO</c>
/// form) as <c>GH_REPO</c>, and decides for itself whether it can reach it. A
/// host it cannot reach reads no builds. Setting <c>GH_REPO</c> also stops
/// <c>gh</c> preferring an <c>upstream</c> remote over <c>origin</c>. Where the
/// project binds nothing, <c>gh</c> resolves the repository from the checkout's
/// remotes.</para>
///
/// <para><c>gh api</c> ignores the host in <c>GH_REPO</c> and asks the default
/// host, so the two <c>api</c> calls also pass <c>--hostname</c> with the
/// canonical's first segment. Without it a repository on another host would be
/// read from a same-named repository on the default host, and the verdict would
/// be wrong without saying so. This hands <c>gh</c> an argument taken from the
/// board's own canonical; it names and inspects no host. <c>gh run view</c> does
/// honour the host, and is given none - and so does <c>gh browse</c>, which has no
/// <c>--hostname</c> flag at all.</para>
///
/// <para>The binary is trimmed, so what <c>gh</c> prints is read with
/// <see cref="JsonDocument"/> and not by reflection.</para>
/// </remarks>
public sealed partial class GhForge(
    string path, string? canonical,
    Func<string, IReadOnlyDictionary<string, string>, IReadOnlyList<string>, CancellationToken, Task<GhForge.Ran>>? run = null,
    Func<string, TimeSpan, CancellationToken, Task<GhForge.Ran>>? gitCheck = null)
    : IForge
{
    /// <summary>What a process said. <c>-1</c> with nothing on stderr is a binary that is not there.</summary>
    public readonly record struct Ran(int Code, string Out, string Err);

    /// <summary>The most lines one failing check's excerpt has, ending at its last error.</summary>
    public const int MaxExcerptLines = 150;

    /// <summary>The most bytes one failing check's excerpt has.</summary>
    public const int MaxExcerptBytes = 12 * 1024;

    /// <summary>The most pull requests one <see cref="ReadOpenPullRequestsAsync"/> asks for - one GraphQL page. A pull request past it is not in the list, and is read on its own.</summary>
    public const int OpenPullRequestLimit = 100;

    private readonly Func<string, IReadOnlyDictionary<string, string>, IReadOnlyList<string>, CancellationToken, Task<Ran>> _run =
        run ?? Execute;

    /// <summary>
    /// <c>git ls-remote --exit-code origin HEAD</c> in a checkout, given how long it has: what git said.
    /// The seam <see cref="CheckSignInAsync"/> asks git through, so a test needs no git.
    /// </summary>
    private readonly Func<string, TimeSpan, CancellationToken, Task<Ran>> _gitCheck = gitCheck ?? AskGit;

    public async Task<ForgeAnswer> ReadAsync(string sha, CancellationToken ct)
    {
        // A local path has no host, and nothing to ask a forge about.
        if (canonical is { } c && (c.StartsWith('/') || c.StartsWith('.')))
            return new ForgeAnswer(null, "its repository is a local path, so there is no forge to read a build from");

        var hostArgs = HostArgs();

        var runs = await _run(path, Env(), [
            "api", "--paginate", .. hostArgs,
            $"repos/{{owner}}/{{repo}}/commits/{sha}/check-runs?per_page=100",
            "--jq", ".check_runs[] | {id,name,status,conclusion,url:.html_url,suite:.check_suite.id,app:.app.id,started:.started_at}",
        ], ct);
        if (runs.Code != 0) return new ForgeAnswer(null, Why(runs));

        var statuses = await _run(path, Env(), [
            "api", "--paginate", .. hostArgs,
            $"repos/{{owner}}/{{repo}}/commits/{sha}/status?per_page=100",
            "--jq", ".statuses[] | {context,state,url:.target_url}",
        ], ct);
        if (statuses.Code != 0) return new ForgeAnswer(null, Why(statuses));

        // Which workflow each check suite belongs to. Only a refinement: a forge
        // that refuses it still gives a verdict, counting every failed run.
        var flows = await _run(path, Env(), [
            "api", "--paginate", .. hostArgs,
            $"repos/{{owner}}/{{repo}}/actions/runs?head_sha={sha}&per_page=100",
            "--jq", ".workflow_runs[] | {suite:.check_suite_id,workflow:.workflow_id}",
        ], ct);
        var workflows = flows.Code == 0 ? flows.Out : "";

        try
        {
            return new ForgeAnswer(Classify(runs.Out, statuses.Out, workflows), null);
        }
        catch (JsonException)
        {
            return new ForgeAnswer(null, "gh answered with something that is not a build");
        }
    }

    public async Task<PullRequestAnswer> ReadPullRequestAsync(string url, CancellationToken ct)
    {
        // A local path has no host, and nothing to ask a forge about.
        if (canonical is { } c && (c.StartsWith('/') || c.StartsWith('.')))
            return new PullRequestAnswer(null, "its repository is a local path, so there is no forge to read a pull request from");

        // The url names the host, the owner and the number, so gh resolves the
        // repository from it without --hostname - unlike gh api, which ignores
        // the host in GH_REPO and always needs it.
        var ran = await _run(path, Env(), ["pr", "view", url, "--json", "state,headRefOid,headRefName,number,mergeStateStatus,reviewDecision,isDraft,baseRefName,baseRefOid,changedFiles,isCrossRepository"], ct);
        if (ran.Code != 0) return new PullRequestAnswer(null, Why(ran));

        try
        {
            using var doc = JsonDocument.Parse(ran.Out);
            return ToAnswer(doc.RootElement);
        }
        catch (JsonException)
        {
            return new PullRequestAnswer(null, "gh answered with something that is not a pull request");
        }
    }

    /// <summary>
    /// One <c>gh pr list</c> for every open pull request, at most <see cref="OpenPullRequestLimit"/>
    /// of them. It takes no <c>--hostname</c>: <c>GH_REPO</c> carries the host, as for <c>pr view</c>.
    /// </summary>
    public async Task<PullRequestListAnswer> ReadOpenPullRequestsAsync(CancellationToken ct)
    {
        // A local path has no host, and nothing to ask a forge about.
        if (canonical is { } c && (c.StartsWith('/') || c.StartsWith('.')))
            return new PullRequestListAnswer(null, "its repository is a local path, so there is no forge to read pull requests from");

        var ran = await _run(path, Env(), [
            "pr", "list", "--state", "open", "--limit", OpenPullRequestLimit.ToString(),
            "--json", "url,state,headRefOid,number,mergeStateStatus,reviewDecision,isDraft,baseRefName,baseRefOid,"
                + "headRefName,author,isCrossRepository,title,body,createdAt,changedFiles",
        ], ct);
        if (ran.Code != 0) return new PullRequestListAnswer(null, Why(ran));

        try
        {
            using var doc = JsonDocument.Parse(ran.Out);
            if (doc.RootElement.ValueKind != JsonValueKind.Array)
                return new PullRequestListAnswer(null, "gh answered with something that is not a list of pull requests");

            var open = new Dictionary<string, PullRequestAnswer>(StringComparer.OrdinalIgnoreCase);
            foreach (var element in doc.RootElement.EnumerateArray())
            {
                if (element.ValueKind == JsonValueKind.Object && Text(element, "url") is { Length: > 0 } url)
                    open[url.TrimEnd('/')] = ToAnswer(element);
            }

            return new PullRequestListAnswer(open, null);
        }
        catch (JsonException)
        {
            return new PullRequestListAnswer(null, "gh answered with something that is not a list of pull requests");
        }
    }

    /// <summary>
    /// <c>gh api</c>, not <c>gh pr list</c>, because <c>--json</c> has no field for it. It passes the
    /// host args every <c>api</c> call passes, since <c>gh api</c> ignores the host in <c>GH_REPO</c>.
    /// </summary>
    public async Task<AssociationAnswer> ReadAssociationAsync(long number, CancellationToken ct)
    {
        // A local path has no host, and nothing to ask a forge about.
        if (canonical is { } c && (c.StartsWith('/') || c.StartsWith('.')))
            return new AssociationAnswer(null, "its repository is a local path, so there is no forge to read an author from");

        var ran = await _run(path, Env(), [
            "api", .. HostArgs(), $"repos/{{owner}}/{{repo}}/pulls/{number}", "--jq", ".author_association",
        ], ct);
        if (ran.Code != 0) return new AssociationAnswer(null, Why(ran));

        return ran.Out.Trim() is { Length: > 0 } association
            ? new AssociationAnswer(association, null)
            : new AssociationAnswer(null, "gh answered with no author association");
    }

    /// <summary>One pull request as <c>gh</c> prints it, to its answer - shared by <c>pr view</c> and <c>pr list</c> so the two cannot read it differently.</summary>
    private static PullRequestAnswer ToAnswer(JsonElement pr)
    {
        var number = pr.TryGetProperty("number", out var n) && n.TryGetInt64(out var num) ? num : (long?)null;
        var isDraft = pr.TryGetProperty("isDraft", out var d) && d.ValueKind == JsonValueKind.True;

        // Absent says nothing: a fork is only a fork where the forge said so either way.
        bool? isCross = pr.TryGetProperty("isCrossRepository", out var x) && x.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? x.ValueKind == JsonValueKind.True
            : null;

        var login = pr.TryGetProperty("author", out var author) && author.ValueKind == JsonValueKind.Object
            ? Text(author, "login")
            : null;
        var createdAt = Text(pr, "createdAt") is { } created
            && DateTimeOffset.TryParse(created, System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.AssumeUniversal, out var at)
                ? at
                : (DateTimeOffset?)null;

        var changedFiles = pr.TryGetProperty("changedFiles", out var f) && f.TryGetInt32(out var count) ? count : (int?)null;

        return new PullRequestAnswer(
            ClassifyState(Text(pr, "state")), null, Text(pr, "headRefOid"), number,
            ClassifyMergeState(Text(pr, "mergeStateStatus"), isDraft),
            ClassifyReviewDecision(Text(pr, "reviewDecision")),
            Text(pr, "baseRefName"), Text(pr, "baseRefOid"),
            Text(pr, "headRefName"), login, isCross, Text(pr, "title"), Text(pr, "body"), createdAt, changedFiles);
    }

    public async Task<MergeAnswer> MergeAsync(string url, string sha, CancellationToken ct)
    {
        // A local path has no host, and nothing to ask a forge about.
        if (canonical is { } c && (c.StartsWith('/') || c.StartsWith('.')))
            return new MergeAnswer(false, "its repository is a local path, so there is no forge to merge a pull request on");

        var ran = await _run(path, Env(), ["pr", "merge", url, "--merge", "--admin", "--match-head-commit", sha], ct);
        return ran.Code == 0 ? new MergeAnswer(true, null) : new MergeAnswer(false, Why(ran));
    }

    public async Task<CloseAnswer> CloseAsync(string url, CancellationToken ct)
    {
        // A local path has no host, and nothing to ask a forge about.
        if (canonical is { } c && (c.StartsWith('/') || c.StartsWith('.')))
            return new CloseAnswer(false, "its repository is a local path, so there is no forge to close a pull request on");

        // No --delete-branch: the branch is kept.
        var ran = await _run(path, Env(), ["pr", "close", url], ct);
        return ran.Code == 0 ? new CloseAnswer(true, null) : new CloseAnswer(false, Why(ran));
    }

    public async Task<PullRequestBodyAnswer> ReadBodyAsync(string url, CancellationToken ct)
    {
        // A local path has no host, and nothing to ask a forge about.
        if (canonical is { } c && (c.StartsWith('/') || c.StartsWith('.')))
            return new PullRequestBodyAnswer(null, "its repository is a local path, so there is no forge to read a pull request's body from");

        var ran = await _run(path, Env(), ["pr", "view", url, "--json", "body"], ct);
        if (ran.Code != 0) return new PullRequestBodyAnswer(null, Why(ran));

        try
        {
            using var doc = JsonDocument.Parse(ran.Out);
            return doc.RootElement.ValueKind == JsonValueKind.Object && Text(doc.RootElement, "body") is { } body
                ? new PullRequestBodyAnswer(body, null)
                : new PullRequestBodyAnswer(null, "gh answered with something that is not a pull request");
        }
        catch (JsonException)
        {
            return new PullRequestBodyAnswer(null, "gh answered with something that is not a pull request");
        }
    }

    /// <summary>
    /// <c>gh pr edit --body-file</c> from a temporary file: the run delegate has no stdin, and a file is
    /// written without a byte-order mark, which redirected stdin on Windows is not.
    /// </summary>
    public async Task<BodyEditAnswer> EditBodyAsync(string url, string body, CancellationToken ct)
    {
        // A local path has no host, and nothing to ask a forge about.
        if (canonical is { } c && (c.StartsWith('/') || c.StartsWith('.')))
            return new BodyEditAnswer(false, "its repository is a local path, so there is no forge to edit a pull request's body on");

        var file = Path.GetTempFileName();
        try
        {
            await File.WriteAllTextAsync(file, body, new UTF8Encoding(false), ct);
            var ran = await _run(path, Env(), ["pr", "edit", url, "--body-file", file], ct);
            return ran.Code == 0 ? new BodyEditAnswer(true, null) : new BodyEditAnswer(false, Why(ran));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return new BodyEditAnswer(false, e.Message);
        }
        finally
        {
            try { File.Delete(file); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    /// <summary><c>gh pr comment --body-file</c> from a temporary file, for the reason <see cref="EditBodyAsync"/> has.</summary>
    public async Task<CommentAnswer> CommentAsync(string url, string body, CancellationToken ct)
    {
        // A local path has no host, and nothing to ask a forge about.
        if (canonical is { } c && (c.StartsWith('/') || c.StartsWith('.')))
            return new CommentAnswer(false, "its repository is a local path, so there is no forge to comment on a pull request on");

        var file = Path.GetTempFileName();
        try
        {
            await File.WriteAllTextAsync(file, body, new UTF8Encoding(false), ct);
            var ran = await _run(path, Env(), ["pr", "comment", url, "--body-file", file], ct);
            return ran.Code == 0 ? new CommentAnswer(true, null) : new CommentAnswer(false, Why(ran));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return new CommentAnswer(false, e.Message);
        }
        finally
        {
            try { File.Delete(file); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    /// <summary>
    /// <c>gh pr create --body-file</c> from a temporary file, for the reason <see cref="EditBodyAsync"/> has.
    /// When a pull request already stands on the branch, gh says so on stderr with its url and exits 1;
    /// that url is the answer, so a retry records the one that exists.
    /// </summary>
    public async Task<PullRequestOpenAnswer> OpenPullRequestAsync(
        string head, string trunk, string title, string body, CancellationToken ct)
    {
        // A local path has no host, and nothing to ask a forge about.
        if (canonical is { } c && (c.StartsWith('/') || c.StartsWith('.')))
            return new PullRequestOpenAnswer(null, "its repository is a local path, so there is no forge to open a pull request on");

        var file = Path.GetTempFileName();
        try
        {
            await File.WriteAllTextAsync(file, body, new UTF8Encoding(false), ct);
            var ran = await _run(path, Env(), [
                "pr", "create", "--head", head, "--base", trunk, "--title", title, "--body-file", file,
            ], ct);

            if (ran.Code == 0)
            {
                var url = LastLine(ran.Out);
                return url is not null && url.StartsWith("http", StringComparison.Ordinal)
                    ? new PullRequestOpenAnswer(url, null)
                    : new PullRequestOpenAnswer(null, "gh answered with something that is not a pull request's address");
            }

            if (ran.Err.Contains("already exists", StringComparison.OrdinalIgnoreCase)
                && ran.Err.Split('\n', StringSplitOptions.RemoveEmptyEntries)
                    .Select(l => l.Trim()).LastOrDefault(l => l.StartsWith("http", StringComparison.Ordinal)) is { } existing)
                return new PullRequestOpenAnswer(existing, null);

            return new PullRequestOpenAnswer(null, Why(ran));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return new PullRequestOpenAnswer(null, e.Message);
        }
        finally
        {
            try { File.Delete(file); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    private static string? LastLine(string text) =>
        text.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.Trim()).LastOrDefault(l => l.Length > 0);

    /// <summary>
    /// <c>gh pr update-branch</c> itself always reconciles against whichever
    /// head it has just read, which leaves no room to name an older one - so
    /// this calls the REST route it wraps directly, with <paramref name="sha"/>
    /// as <c>expected_head_sha</c>, the same role <c>--match-head-commit</c>
    /// plays for <see cref="MergeAsync"/>. The route answers <c>202</c> and
    /// updates in the background, but a conflict or a stale head answers
    /// <c>422</c> synchronously, before this returns - confirmed against a real
    /// pull request rather than assumed from the documentation, which only
    /// states the latter and not the former.
    /// </summary>
    public async Task<UpdateAnswer> UpdateAsync(long number, string sha, CancellationToken ct)
    {
        // A local path has no host, and nothing to ask a forge about.
        if (canonical is { } c && (c.StartsWith('/') || c.StartsWith('.')))
            return new UpdateAnswer(null, "its repository is a local path, so there is no forge to update a pull request's branch on");

        var ran = await _run(path, Env(), [
            "api", "--method", "PUT", .. HostArgs(),
            $"repos/{{owner}}/{{repo}}/pulls/{number}/update-branch",
            "-f", $"expected_head_sha={sha}",
        ], ct);
        if (ran.Code == 0) return new UpdateAnswer(UpdateOutcomes.Updated, null);

        var why = Why(ran);
        if (why.Contains("merge conflict between base and head", StringComparison.Ordinal))
            return new UpdateAnswer(UpdateOutcomes.Conflicted, why);

        return UpdateOutcomes.RefusesWorkflow(why)
            ? new UpdateAnswer(UpdateOutcomes.WorkflowRefused, why)
            : new UpdateAnswer(null, why);
    }

    public async Task<RerunAnswer> RerunAsync(FailingCheck check, CancellationToken ct)
    {
        // A status has no job to re-run, and nothing is guessed in its place.
        if (check.JobId is not { } job)
            return new RerunAnswer(null, "it is a commit status, which has no job to re-run");

        var ran = await _run(path, Env(), ["run", "rerun", "--job", job.ToString()], ct);
        return ran.Code == 0 ? new RerunAnswer(RerunOutcomes.Reran, null) : new RerunAnswer(null, Why(ran));
    }

    public async Task<string?> FileUrlAsync(string filePath, string trunk, CancellationToken ct)
    {
        // A local path has no host, and nothing to ask a forge about.
        if (canonical is { } c && (c.StartsWith('/') || c.StartsWith('.'))) return null;

        var ran = await _run(path, Env(), ["browse", "--no-browser", filePath, "-b", trunk], ct);
        return ran.Code == 0 && ran.Out.Trim() is { Length: > 0 } url ? url : null;
    }

    /// <summary>How long a sign-in check may take before it is ended and counts as no answer.</summary>
    public static readonly TimeSpan Limit = TimeSpan.FromSeconds(15);

    /// <summary>
    /// <c>gh auth status --active</c>, never with <c>--show-token</c>, and then - where <c>gh</c> is
    /// signed in - one <c>git ls-remote</c> in the checkout, since git has a credential of its own that
    /// <c>gh</c> does not read. Git refused for want of credentials is <c>fails</c> with git's own line;
    /// any other way it can fail, or run out of time, leaves <c>works</c> standing. Exit 0 is signed in. A host that
    /// cannot be reached also exits 1, and then prints <c>- The token in ... is invalid.</c> above its
    /// <c>Error:</c> line, which is wrong for a network fault - so the <c>Error:</c> line is judged first
    /// and a network fault is no answer. Any other failure is <c>fails</c>, with the first line that says
    /// something (the host alone on a line does not).
    /// </summary>
    public async Task<ForgeSignInAnswer> CheckSignInAsync(TimeSpan limit, CancellationToken ct)
    {
        // A local path has no host, and nothing to sign in to.
        if (canonical is { } c && (c.StartsWith('/') || c.StartsWith('.'))) return new ForgeSignInAnswer(null, null);

        var started = System.Diagnostics.Stopwatch.StartNew();
        using var ending = CancellationTokenSource.CreateLinkedTokenSource(ct);
        ending.CancelAfter(limit);

        Ran ran;
        try
        {
            ran = await _run(path, Env(), ["auth", "status", "--active", .. HostArgs()], ending.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            // Ran out of its own time while the caller still wants an answer: weather.
            return new ForgeSignInAnswer(null, null);
        }

        if (ran.Code == 0) return await CheckGitAsync(limit, started, ct);
        if (ran.Code == -1 && ran.Err.Length == 0) return new ForgeSignInAnswer(ForgeSignInStates.Fails, Why(ran));

        var lines = ran.Err.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).Select(StripMark).ToList();
        if (lines.FirstOrDefault(l => l.StartsWith("Error:", StringComparison.Ordinal)) is { } error
            && NetworkFault().IsMatch(error))
            return new ForgeSignInAnswer(null, null);

        var first = lines.FirstOrDefault(l => l.Contains(' '));
        var why = first is null ? null : Scrub.Lines([first]).FirstOrDefault();

        // Scrub appends an ellipsis past its own cap, which would make 201.
        if (why is { Length: > RunnerForge.MaxWhyLength }) why = why[..RunnerForge.MaxWhyLength];
        return new ForgeSignInAnswer(ForgeSignInStates.Fails, why ?? $"gh exited {ran.Code}");
    }

    /// <summary>
    /// Whether git, which keeps its own credential, can talk to the remote. Only a refusal for want of
    /// credentials counts: a network fault, a missing remote or running out of time is weather and says
    /// nothing about the sign-in, so <c>works</c> stands.
    /// </summary>
    private async Task<ForgeSignInAnswer> CheckGitAsync(TimeSpan limit, System.Diagnostics.Stopwatch started, CancellationToken ct)
    {
        var left = limit - started.Elapsed;
        if (left < TimeSpan.FromSeconds(1)) left = TimeSpan.FromSeconds(1);

        Ran ran;
        try
        {
            ran = await _gitCheck(path, left, ct);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return new ForgeSignInAnswer(ForgeSignInStates.Works, null);
        }

        if (ran.Code != 0 && GitProcess.Refusal(ran.Err) is { } line)
        {
            var why = Scrub.Lines([line]).FirstOrDefault() ?? line;

            // Scrub appends an ellipsis past its own cap, which would make 201.
            if (why.Length > RunnerForge.MaxWhyLength) why = why[..RunnerForge.MaxWhyLength];
            return new ForgeSignInAnswer(ForgeSignInStates.Fails, why);
        }

        return new ForgeSignInAnswer(ForgeSignInStates.Works, null);
    }

    /// <summary>The real <c>git ls-remote</c>: hardened, in the checkout, ended at <paramref name="limit"/>.</summary>
    private static Task<Ran> AskGit(string dir, TimeSpan limit, CancellationToken ct) => Task.Run(() =>
    {
        var start = new ProcessStartInfo { FileName = "git", WorkingDirectory = dir };
        foreach (var arg in new[] { "ls-remote", "--exit-code", "origin", "HEAD" }) start.ArgumentList.Add(arg);

        var result = GitProcess.Run(start, limit);
        return new Ran(result.Code, result.Out, result.Err);
    }, ct);

    /// <summary><c>X Failed to log in</c> and <c>- The token in ...</c> to the sentence after the mark.</summary>
    private static string StripMark(string line) =>
        line.StartsWith("X ", StringComparison.Ordinal) || line.StartsWith("- ", StringComparison.Ordinal) ? line[2..].TrimStart() : line;

    /// <summary>What an <c>Error:</c> line says when the host could not be spoken to at all, and not when it refused.</summary>
    [GeneratedRegex(@"dial tcp|no such host|timeout|timed out|connection refused|connection reset|\bTLS\b|\bEOF\b|HTTP 5\d\d|proxy",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex NetworkFault();

    /// <summary>One of <see cref="PullRequestStates"/>, matched case-insensitively against what <c>gh</c> prints (<c>OPEN</c>, <c>CLOSED</c>, <c>MERGED</c>).</summary>
    public static string ClassifyState(string? state) => state?.ToUpperInvariant() switch
    {
        "MERGED" => PullRequestStates.Merged,
        "OPEN" => PullRequestStates.Open,
        "CLOSED" => PullRequestStates.Closed,
        _ => PullRequestStates.Unknown,
    };

    /// <summary>
    /// One of <see cref="MergeStates"/>, matched case-insensitively against what <c>gh</c> prints for
    /// <c>mergeStateStatus</c>. A draft is a draft whatever the status says; <c>HAS_HOOKS</c> is mergeable, so clean.
    /// </summary>
    public static string ClassifyMergeState(string? status, bool isDraft) => isDraft ? MergeStates.Draft : status?.ToUpperInvariant() switch
    {
        "CLEAN" or "HAS_HOOKS" => MergeStates.Clean,
        "BLOCKED" => MergeStates.Blocked,
        "BEHIND" => MergeStates.Behind,
        "DIRTY" => MergeStates.Dirty,
        "UNSTABLE" => MergeStates.Unstable,
        "DRAFT" => MergeStates.Draft,
        _ => MergeStates.Unknown,
    };

    /// <summary>
    /// One of <see cref="ReviewDecisions"/>, matched case-insensitively against what <c>gh</c> prints for
    /// <c>reviewDecision</c>. It prints an empty string where the repository asks for no review, and a decision
    /// this does not know is not a hold, so both read <see cref="ReviewDecisions.None"/>.
    /// </summary>
    public static string ClassifyReviewDecision(string? decision) => decision?.ToUpperInvariant() switch
    {
        "APPROVED" => ReviewDecisions.Approved,
        "CHANGES_REQUESTED" => ReviewDecisions.ChangesRequested,
        "REVIEW_REQUIRED" => ReviewDecisions.ReviewRequired,
        _ => ReviewDecisions.None,
    };

    public async Task<string?> LogAsync(FailingCheck check, CancellationToken ct)
    {
        // A status has no job to read. Every check run is tried, and a check that
        // is not an Actions job answers with a failure, which is the answer.
        if (check.JobId is not { } job) return null;

        var ran = await _run(path, Env(), ["run", "view", "--job", job.ToString(), "--log-failed"], ct);
        return ran.Code == 0 ? Excerpt(ran.Out) : null;
    }

    private string[] HostArgs() =>
        canonical is { } c && c.Split('/')[0] is { Length: > 0 } host ? ["--hostname", host] : [];

    private IReadOnlyDictionary<string, string> Env()
    {
        var env = new Dictionary<string, string> { ["GH_PROMPT_DISABLED"] = "1", ["NO_COLOR"] = "1" };
        if (canonical is not null) env["GH_REPO"] = canonical;
        return env;
    }

    /// <summary>One line for a sentence: <c>gh</c> is not there, or what it said first.</summary>
    private static string Why(Ran ran)
    {
        if (ran.Code == -1 && ran.Err.Length == 0) return "gh is not installed";

        var first = ran.Err.Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0);

        return first ?? $"gh exited {ran.Code}";
    }

    /// <summary>
    /// The verdict over what the three calls printed: one JSON object a line, each
    /// check run <c>{id,name,status,conclusion,url,suite,app,started}</c>, each
    /// status <c>{context,state,url}</c> and each workflow run
    /// <c>{suite,workflow}</c>.
    /// </summary>
    /// <remarks>
    /// Only the <c>statuses</c> list counts, and never the endpoint's own
    /// <c>state</c>, which says <c>pending</c> for a sha that has no statuses at
    /// all. Pending outranks failed for the verdict - the read waits for every
    /// check to conclude before calling it <c>failed</c>, so one increment sees
    /// every failure - but a pending verdict still carries whatever has already
    /// failed, so a check that fails while others still run is visible before
    /// the last one concludes. No check of either kind is <c>none</c>. A check
    /// counts once per workflow, at the newest run of that workflow, found by the
    /// run's check suite, so a job that failed and passed when its workflow was
    /// started again reads passed. A run no workflow claims counts at its app's
    /// newest run of that name. With no workflow runs given - not asked for,
    /// refused, or none on the sha - every failed run counts. A status counts at
    /// the endpoint's latest per context.
    /// </remarks>
    public static BuildRead Classify(string checkRuns, string statuses, string workflowRuns = "")
    {
        var any = false;
        var pending = false;
        var failing = new List<FailingCheck>();

        var runs = new List<CheckRun>();
        foreach (var line in Lines(checkRuns))
        {
            using var doc = JsonDocument.Parse(line);
            var o = doc.RootElement;
            any = true;
            runs.Add(new CheckRun(
                Text(o, "name") ?? "unnamed check", Text(o, "status"), Text(o, "conclusion"), Text(o, "url"),
                Int(o, "id"), Int(o, "suite"), Int(o, "app"), Started(o)));
        }

        var suites = new Dictionary<long, long>();
        foreach (var line in Lines(workflowRuns))
        {
            using var doc = JsonDocument.Parse(line);
            if (Int(doc.RootElement, "suite") is { } suite && Int(doc.RootElement, "workflow") is { } workflow)
                suites[suite] = workflow;
        }

        // The newest run of each check in each workflow is the one that judges.
        // Newest first, so the failing entry a name keeps below carries its id.
        IEnumerable<CheckRun> judged = runs;
        if (suites.Count > 0)
        {
            judged = runs
                .GroupBy(r => r.Suite is { } s && suites.TryGetValue(s, out var w)
                    ? ("w", w, r.Name)
                    : ("a", r.App ?? -1, r.Name))
                .Select(g => g.OrderByDescending(r => r.Started).ThenByDescending(r => r.Id ?? long.MinValue).First())
                .OrderByDescending(r => r.Started).ThenByDescending(r => r.Id ?? long.MinValue);
        }

        foreach (var r in judged)
        {
            if (r.Status != "completed") pending = true;
            else if (r.Conclusion is "failure" or "timed_out" or "startup_failure")
                failing.Add(new FailingCheck(r.Name, r.Url, r.Id));
        }

        foreach (var line in Lines(statuses))
        {
            using var doc = JsonDocument.Parse(line);
            var o = doc.RootElement;
            any = true;

            var state = Text(o, "state");
            if (state == "pending") pending = true;
            else if (state is "failure" or "error")
                failing.Add(new FailingCheck(Text(o, "context") ?? "unnamed status", Text(o, "url")));
        }

        // Once a name, sorted: two checks of one name are one failure, and the
        // same failure in another order is the same verdict.
        var sorted = failing.GroupBy(f => f.Name, StringComparer.Ordinal).Select(g => g.First())
            .OrderBy(f => f.Name, StringComparer.Ordinal).ToList();

        if (!any) return new BuildRead(BuildVerdicts.None, []);
        if (pending) return new BuildRead(BuildVerdicts.Pending, sorted);
        if (sorted.Count == 0) return new BuildRead(BuildVerdicts.Passed, []);
        return new BuildRead(BuildVerdicts.Failed, sorted);
    }

    private sealed record CheckRun(string Name, string? Status, string? Conclusion, string? Url, long? Id, long? Suite, long? App, DateTimeOffset Started);

    private static long? Int(JsonElement o, string name) =>
        o.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var n) ? n : null;

    /// <summary>When a check run started; a missing or unreadable time sorts oldest.</summary>
    private static DateTimeOffset Started(JsonElement o) =>
        Text(o, "started") is { } t
        && DateTimeOffset.TryParse(t, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var at)
            ? at
            : DateTimeOffset.MinValue;

    private static IEnumerable<string> Lines(string text) =>
        text.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.Trim()).Where(l => l.Length > 0);

    private static string? Text(JsonElement o, string name) =>
        o.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    /// <summary>
    /// The lines of a job's failed log that lead up to its failure: up to
    /// <see cref="MaxExcerptLines"/>, ending at the log's last <c>##[error]</c>
    /// line or at its end where there is none, each line's
    /// <c>job&lt;TAB&gt;step&lt;TAB&gt;timestamp</c> prefix stripped, and at most
    /// <see cref="MaxExcerptBytes"/> - cut from the front, so what is nearest the
    /// failure is what stays.
    /// </summary>
    /// <remarks>
    /// The last lines of a job's log are the wrong ones: they are the post-job
    /// cleanup, and the test failures sit before the error line. The first line
    /// of the log carries a byte-order mark before its timestamp, and a step's
    /// name can contain spaces, so the prefix is taken apart on its first two
    /// tabs and not on whitespace.
    /// </remarks>
    public static string? Excerpt(string log)
    {
        var lines = log.ReplaceLineEndings("\n").Split('\n').Select(StripPrefix).ToList();
        while (lines.Count > 0 && lines[^1].Length == 0) lines.RemoveAt(lines.Count - 1);
        if (lines.Count == 0) return null;

        var end = lines.FindLastIndex(l => l.StartsWith("##[error]", StringComparison.Ordinal));
        end = end < 0 ? lines.Count - 1 : end;

        var from = Math.Max(0, end + 1 - MaxExcerptLines);
        var kept = lines.Skip(from).Take(end + 1 - from).ToList();

        while (kept.Count > 1 && Encoding.UTF8.GetByteCount(string.Join('\n', kept)) > MaxExcerptBytes)
            kept.RemoveAt(0);

        var text = string.Join('\n', kept);
        return text.Trim().Length == 0 ? null : text;
    }

    /// <summary>
    /// <c>job&lt;TAB&gt;step&lt;TAB&gt;timestamp text</c> to <c>text</c>. A line
    /// with fewer than two tabs is kept as it is.
    /// </summary>
    private static string StripPrefix(string line)
    {
        var line1 = line.TrimStart('﻿');

        var first = line1.IndexOf('\t');
        var second = first < 0 ? -1 : line1.IndexOf('\t', first + 1);
        if (second < 0) return line1;

        var rest = line1[(second + 1)..].TrimStart('﻿');
        var space = rest.IndexOf(' ');

        // The timestamp is what is left of the first space, and it is only
        // dropped when it looks like one.
        return space > 0 && rest[..space].Contains('T') && rest[..space].EndsWith('Z') ? rest[(space + 1)..] : rest;
    }

    /// <summary>Runs <c>gh</c> in <paramref name="dir"/>. A missing binary is an answer, not an exception.</summary>
    private static async Task<Ran> Execute(
        string dir, IReadOnlyDictionary<string, string> env, IReadOnlyList<string> args, CancellationToken ct)
    {
        var start = new ProcessStartInfo
        {
            FileName = "gh",
            WorkingDirectory = dir,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            UseShellExecute = false,
        };
        foreach (var arg in args) start.ArgumentList.Add(arg);
        foreach (var (name, value) in env) start.Environment[name] = value;

        try
        {
            using var process = Process.Start(start);
            if (process is null) return new Ran(-1, "", "");

            // Closed at once: a gh that asks something reads the end of its input
            // and gives up, instead of waiting on a person who is not there.
            // No call reads stdin - a body is handed over as --body-file.
            try { process.StandardInput.Close(); } catch (IOException) { }

            // Both at once: a command with more to say on stderr than a pipe
            // holds would otherwise wait for a reader that is busy on stdout.
            var stderr = process.StandardError.ReadToEndAsync(ct);
            var stdout = process.StandardOutput.ReadToEndAsync(ct);

            try
            {
                await process.WaitForExitAsync(ct);
            }
            catch (OperationCanceledException)
            {
                try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
                throw;
            }

            return new Ran(process.ExitCode, await stdout, await stderr);
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException)
        {
            return new Ran(-1, "", "");
        }
    }
}
