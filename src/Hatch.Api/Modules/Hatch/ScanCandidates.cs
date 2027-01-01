using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// The rows a scan walks, read without the two columns it never judges by: the
/// description and the specification beside it. (The search vectors are not on the
/// entity at all: see <see cref="EfHatchIssueSearch"/>.) A scan reads the whole
/// board's walkable columns, so what it costs must not follow how much people
/// write in descriptions.
///
/// <para>What a scan needs from a description is its length, and only where a
/// playbook's brief limit could be over it. The length comes back in the same
/// statement as <c>length("Description")</c>; the text is read, in one more
/// statement, only for the rows where it can matter (<see cref="LoadBriefsAsync"/>).
/// A row not loaded carries an empty description, which no fold reads as over a
/// limit.</para>
///
/// <para>Rows are untracked, so nothing a fold does to one is written back, and
/// a scan leaves the context's change tracker as it found it.</para>
/// </summary>
internal static class ScanCandidates
{
    /// <summary>
    /// Every mapped scalar of <see cref="EfHatchIssue"/> except
    /// <see cref="EfHatchIssue.Description"/> and
    /// <see cref="EfHatchIssue.Specification"/>. A column added to the entity must
    /// be added here, or a fold reads its default: the guard test walks this
    /// expression and names the property that is missing.
    /// </summary>
    internal static readonly Expression<Func<EfHatchIssue, EfHatchIssue>> Columns = i => new EfHatchIssue
    {
        Id = i.Id,
        ProjectId = i.ProjectId,
        Number = i.Number,
        Type = i.Type,
        Title = i.Title,
        DescriptionWrittenBy = i.DescriptionWrittenBy,
        DescriptionWrittenByKind = i.DescriptionWrittenByKind,
        SpecificationWrittenBy = i.SpecificationWrittenBy,
        SpecificationWrittenByKind = i.SpecificationWrittenByKind,
        StatusId = i.StatusId,
        ClosedAt = i.ClosedAt,
        InboxAt = i.InboxAt,
        PreviousTitles = i.PreviousTitles,
        ParentId = i.ParentId,
        FiledFromId = i.FiledFromId,
        Rank = i.Rank,
        ReadyAt = i.ReadyAt,
        ReadyAtHasTime = i.ReadyAtHasTime,
        DueAt = i.DueAt,
        DueAtHasTime = i.DueAtHasTime,
        PullRequestUrl = i.PullRequestUrl,
        PullRequestRecordedBy = i.PullRequestRecordedBy,
        PullRequestRecordedByKind = i.PullRequestRecordedByKind,
        PullRequestClosedAt = i.PullRequestClosedAt,
        PullRequestMergeState = i.PullRequestMergeState,
        PullRequestReviewDecision = i.PullRequestReviewDecision,
        PullRequestHeadSha = i.PullRequestHeadSha,
        PullRequestHeadBranch = i.PullRequestHeadBranch,
        PullRequestHeadSince = i.PullRequestHeadSince,
        PullRequestReadAt = i.PullRequestReadAt,
        BroughtCurrentAt = i.BroughtCurrentAt,
        BroughtCurrentTrunkSha = i.BroughtCurrentTrunkSha,
        ModelOverride = i.ModelOverride,
        EffortOverride = i.EffortOverride,
        PlanningModel = i.PlanningModel,
        PlanningEffort = i.PlanningEffort,
        PlanningPickBy = i.PlanningPickBy,
        CodingModel = i.CodingModel,
        CodingEffort = i.CodingEffort,
        CodingPickBy = i.CodingPickBy,
        Priority = i.Priority,
        PrioritySetBy = i.PrioritySetBy,
        PreApproval = i.PreApproval,
        PreApprovalSetBy = i.PreApprovalSetBy,
        StartedBy = i.StartedBy,
        StartedAt = i.StartedAt,
        LocalModel = i.LocalModel,
        Design = i.Design,
        DesignedAt = i.DesignedAt,
        DesignDoneAt = i.DesignDoneAt,
        SplitAskedAt = i.SplitAskedAt,
        SplitAskedQuestionId = i.SplitAskedQuestionId,
        TitleLevel = i.TitleLevel,
        Category = i.Category,
        TitleStandIn = i.TitleStandIn,
        ChatProvider = i.ChatProvider,
        ChatChannelName = i.ChatChannelName,
        LeftWholeReason = i.LeftWholeReason,
        LeftWholeName = i.LeftWholeName,
        RunnerTags = i.RunnerTags,
        OnePullRequest = i.OnePullRequest,
        HumanWork = i.HumanWork,
        HumanWorkLocal = i.HumanWorkLocal,
        ReleaseNote = i.ReleaseNote,
        HumanNoteDo = i.HumanNoteDo,
        HumanNoteMinutes = i.HumanNoteMinutes,
        HumanNoteWith = i.HumanNoteWith,
        Dangerous = i.Dangerous,
        NoCode = i.NoCode,
        NoCodeAt = i.NoCodeAt,
        Stopgap = i.Stopgap,
        StopgapCauseId = i.StopgapCauseId,
        WaitsForQuestionId = i.WaitsForQuestionId,
        LookAgainOn = i.LookAgainOn,
        SplitUnseenAt = i.SplitUnseenAt,
        PrioritySetBySplit = i.PrioritySetBySplit,
        WaitingPrTitle = i.WaitingPrTitle,
        WaitingPrBody = i.WaitingPrBody,
        WaitingPrBranch = i.WaitingPrBranch,
        WaitingPrSha = i.WaitingPrSha,
        WaitingPrRemote = i.WaitingPrRemote,
        WaitingPrRunner = i.WaitingPrRunner,
        WaitingPrWhy = i.WaitingPrWhy,
        WaitingPrAt = i.WaitingPrAt,
        StalledAt = i.StalledAt,
        StalledWhy = i.StalledWhy,
        Held = i.Held,
        WipLimit = i.WipLimit,
        BudgetUsd = i.BudgetUsd,
        ClaimToken = i.ClaimToken,
        ClaimedBy = i.ClaimedBy,
        ClaimRunner = i.ClaimRunner,
        ClaimedAt = i.ClaimedAt,
        ClaimHeartbeatAt = i.ClaimHeartbeatAt,
        ClaimChatter = i.ClaimChatter,
        ClaimChatterAt = i.ClaimChatterAt,
        ClaimPlaybookId = i.ClaimPlaybookId,
        ClaimQuietLimitSeconds = i.ClaimQuietLimitSeconds,
        ClaimMaxRunSeconds = i.ClaimMaxRunSeconds,
        AssigneePersonId = i.AssigneePersonId,
        AssigneeApiKeyId = i.AssigneeApiKeyId,
        GivenByPersonId = i.GivenByPersonId,
        GivenByApiKeyId = i.GivenByApiKeyId,
        GivenAt = i.GivenAt,
        GivenCommentId = i.GivenCommentId,
        AskedByName = i.AskedByName,
        AskedByPersonId = i.AskedByPersonId,
        NeedsTicket = i.NeedsTicket,
        LeftOutOfReport = i.LeftOutOfReport,
        SourceKind = i.SourceKind,
        SourceQuote = i.SourceQuote,
        SourceLink = i.SourceLink,
        SourceName = i.SourceName,
        CreatedBy = i.CreatedBy,
        CreatedAt = i.CreatedAt,
        UpdatedAt = i.UpdatedAt,
        ActivityAt = i.ActivityAt,
    };

    /// <summary>The columns, and the description's length as the database counts it - characters, not UTF-16 units.</summary>
    private sealed class Read
    {
        public EfHatchIssue Row { get; set; } = null!;
        public int Characters { get; set; }
    }

    /// <summary><see cref="Columns"/> with <c>length("Description")</c> beside it.</summary>
    private static readonly Expression<Func<EfHatchIssue, Read>> WithLength = BuildWithLength();

    private static Expression<Func<EfHatchIssue, Read>> BuildWithLength()
    {
        var issue = Columns.Parameters[0];
        // The brief's length is the rule in IssueBrief, rebound to this lambda's parameter.
        var length = new ParameterReplacer(IssueBrief.LengthOf.Parameters[0], issue).Visit(IssueBrief.LengthOf.Body)!;
        var body = Expression.MemberInit(
            Expression.New(typeof(Read)),
            Expression.Bind(typeof(Read).GetProperty(nameof(Read.Row))!, Columns.Body),
            Expression.Bind(typeof(Read).GetProperty(nameof(Read.Characters))!, length));
        return Expression.Lambda<Func<EfHatchIssue, Read>>(body, issue);
    }

    private sealed class ParameterReplacer(ParameterExpression from, ParameterExpression to) : ExpressionVisitor
    {
        protected override Expression VisitParameter(ParameterExpression node) => node == from ? to : node;
    }

    /// <summary>The rows, in the order <paramref name="ordered"/> gave them, and each one's brief length in characters.</summary>
    internal sealed record Rows(List<EfHatchIssue> Issues, IReadOnlyDictionary<long, int> Characters);

    /// <summary>
    /// Reads <paramref name="ordered"/> - already filtered and ordered - untracked and
    /// without its descriptions, then the projects (with their repositories) and
    /// contributions those rows name, each in one statement and shared between
    /// the rows that name them, as tracking shared them before.
    /// </summary>
    internal static async Task<Rows> ReadAsync(HatchContext db, IQueryable<EfHatchIssue> ordered, CancellationToken ct)
    {
        var read = await ordered.AsNoTracking().Select(WithLength).ToListAsync(ct);
        var issues = read.Select(r => r.Row).ToList();
        if (issues.Count == 0) return new Rows(issues, new Dictionary<long, int>());

        var projectIds = issues.Select(i => i.ProjectId).Distinct().ToList();
        var projects = (await db.Projects.AsNoTracking()
                .Include(p => p.Repositories)
                .Where(p => projectIds.Contains(p.Id))
                .ToListAsync(ct))
            .ToDictionary(p => p.Id);

        var ids = issues.Select(i => i.Id).ToList();
        var contributions = (await db.Contributions.AsNoTracking()
                .Where(c => ids.Contains(c.IssueId))
                .ToListAsync(ct))
            .ToDictionary(c => c.IssueId);

        foreach (var issue in issues)
        {
            issue.Project = projects.GetValueOrDefault(issue.ProjectId);
            issue.Contribution = contributions.GetValueOrDefault(issue.Id);
        }

        return new Rows(issues, read.ToDictionary(r => r.Row.Id, r => r.Characters));
    }

    /// <summary>
    /// Loads the description and the specification of each row whose brief (see
    /// <see cref="IssueBrief"/>) could be over the limit that applies to it, in
    /// one statement, and none otherwise. .NET counts UTF-16
    /// units and Postgres counts characters, so a brief of n characters is
    /// between n and 2n long to the folds: <c>2n &lt;= ceiling</c> can never be over.
    /// The text, where it is loaded, gives the exact length the sentence prints.
    /// </summary>
    /// <param name="ceilingOf">
    /// The smallest brief limit among the playbooks that could speak for a row of
    /// the project, or null where none carries one. A safe superset: the playbook
    /// a row is actually matched to is among them.
    /// </param>
    internal static async Task LoadBriefsAsync(
        HatchContext db, Rows rows, Func<int, int?> ceilingOf, CancellationToken ct)
    {
        var needed = new List<EfHatchIssue>();
        foreach (var issue in rows.Issues)
        {
            if (ceilingOf(issue.ProjectId) is not { } ceiling) continue;
            if (2L * rows.Characters[issue.Id] > ceiling) needed.Add(issue);
        }
        if (needed.Count == 0) return;

        var ids = needed.Select(i => i.Id).ToList();
        var text = await db.Issues.AsNoTracking()
            .Where(i => ids.Contains(i.Id))
            .Select(i => new { i.Id, i.Description, i.Specification })
            .ToListAsync(ct);
        var byId = text.ToDictionary(t => t.Id);
        foreach (var issue in needed)
        {
            if (!byId.TryGetValue(issue.Id, out var read)) continue;
            issue.Description = read.Description;
            issue.Specification = read.Specification;
        }
    }

    /// <summary>
    /// Loads the description and the specification of one row, for a route that answers with them. The
    /// text may already be there: a row <see cref="LoadBriefsAsync"/> loaded is left alone.
    /// </summary>
    internal static async Task LoadDescriptionAsync(HatchContext db, EfHatchIssue issue, CancellationToken ct)
    {
        var text = await db.Issues.AsNoTracking()
            .Where(i => i.Id == issue.Id)
            .Select(i => new { i.Id, i.Description, i.Specification })
            .FirstOrDefaultAsync(ct);
        issue.Description = text?.Description ?? "";
        issue.Specification = text?.Specification ?? "";
    }

    /// <summary>Loads the description and the specification of every row in <paramref name="issues"/>, in one statement - the queue's default answer carries them.</summary>
    internal static async Task LoadDescriptionsAsync(HatchContext db, IReadOnlyCollection<EfHatchIssue> issues, CancellationToken ct)
    {
        if (issues.Count == 0) return;
        var ids = issues.Select(i => i.Id).ToList();
        var text = (await db.Issues.AsNoTracking()
                .Where(i => ids.Contains(i.Id))
                .Select(i => new { i.Id, i.Description, i.Specification })
                .ToListAsync(ct))
            .ToDictionary(t => t.Id);
        foreach (var issue in issues)
        {
            if (!text.TryGetValue(issue.Id, out var read)) continue;
            issue.Description = read.Description;
            issue.Specification = read.Specification;
        }
    }
}
