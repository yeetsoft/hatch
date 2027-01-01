using System.Reflection;
using Hatch.Api.Modules.Hatch;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// What a split copies from the original, and the guard that makes a new
/// setting on an issue say whether a split copies it.
/// </summary>
public class SplitCopiesTests
{
    private static readonly DateTimeOffset Then = new(2026, 9, 7, 3, 0, 0, TimeSpan.Zero);

    // Each is copied by SplitCopies.StageAsync, and arrives on the copy.
    private static readonly string[] Copied =
    [
        // Where it stands.
        nameof(EfHatchIssue.ProjectId), nameof(EfHatchIssue.ParentId), nameof(EfHatchIssue.Type),
        nameof(EfHatchIssue.StatusId), nameof(EfHatchIssue.AssigneePersonId),
        nameof(EfHatchIssue.AssigneeApiKeyId), nameof(EfHatchIssue.StartedBy), nameof(EfHatchIssue.StartedAt),
        // What the tickets below inherit.
        nameof(EfHatchIssue.PreApproval), nameof(EfHatchIssue.PreApprovalSetBy), nameof(EfHatchIssue.Dangerous),
        nameof(EfHatchIssue.HumanWork), nameof(EfHatchIssue.HumanWorkLocal), nameof(EfHatchIssue.RunnerTags),
        nameof(EfHatchIssue.LocalModel),
        // What limits it.
        nameof(EfHatchIssue.WipLimit), nameof(EfHatchIssue.BudgetUsd), nameof(EfHatchIssue.ModelOverride),
        nameof(EfHatchIssue.EffortOverride), nameof(EfHatchIssue.PlanningModel),
        nameof(EfHatchIssue.PlanningEffort), nameof(EfHatchIssue.PlanningPickBy),
        nameof(EfHatchIssue.CodingModel), nameof(EfHatchIssue.CodingEffort), nameof(EfHatchIssue.CodingPickBy),
        nameof(EfHatchIssue.OnePullRequest), nameof(EfHatchIssue.TitleLevel), nameof(EfHatchIssue.Category),
    ];

    // Each is named as not copied, and each scalar among them is checked not to arrive.
    private static readonly string[] LeftOut =
    [
        // Identity and bookkeeping.
        nameof(EfHatchIssue.Id), nameof(EfHatchIssue.Number), nameof(EfHatchIssue.Title),
        nameof(EfHatchIssue.Description), nameof(EfHatchIssue.DescriptionWrittenBy),
        nameof(EfHatchIssue.DescriptionWrittenByKind), nameof(EfHatchIssue.Specification),
        nameof(EfHatchIssue.SpecificationWrittenBy), nameof(EfHatchIssue.SpecificationWrittenByKind),
        nameof(EfHatchIssue.Rank), nameof(EfHatchIssue.CreatedBy), nameof(EfHatchIssue.CreatedAt),
        nameof(EfHatchIssue.UpdatedAt), nameof(EfHatchIssue.ActivityAt), nameof(EfHatchIssue.ClosedAt),
        nameof(EfHatchIssue.InboxAt), nameof(EfHatchIssue.PreviousTitles), nameof(EfHatchIssue.TitleStandIn),
        nameof(EfHatchIssue.FiledFromId), nameof(EfHatchIssue.Search),
        // What speaks of the original's own work.
        nameof(EfHatchIssue.ReadyAt), nameof(EfHatchIssue.ReadyAtHasTime),
        nameof(EfHatchIssue.DueAt), nameof(EfHatchIssue.DueAtHasTime),
        nameof(EfHatchIssue.PullRequestUrl), nameof(EfHatchIssue.PullRequestRecordedBy),
        nameof(EfHatchIssue.PullRequestRecordedByKind), nameof(EfHatchIssue.PullRequestClosedAt),
        nameof(EfHatchIssue.PullRequestMergeState), nameof(EfHatchIssue.PullRequestReviewDecision),
        nameof(EfHatchIssue.PullRequestHeadSha), nameof(EfHatchIssue.PullRequestHeadBranch),
        nameof(EfHatchIssue.PullRequestHeadSince), nameof(EfHatchIssue.PullRequestReadAt),
        nameof(EfHatchIssue.BroughtCurrentAt), nameof(EfHatchIssue.BroughtCurrentTrunkSha),
        nameof(EfHatchIssue.WaitingPrTitle), nameof(EfHatchIssue.WaitingPrBody),
        nameof(EfHatchIssue.WaitingPrBranch), nameof(EfHatchIssue.WaitingPrSha),
        nameof(EfHatchIssue.WaitingPrRemote), nameof(EfHatchIssue.WaitingPrRunner),
        nameof(EfHatchIssue.WaitingPrWhy), nameof(EfHatchIssue.WaitingPrAt),
        nameof(EfHatchIssue.ReleaseNote), nameof(EfHatchIssue.Stopgap), nameof(EfHatchIssue.StopgapCauseId),
        nameof(EfHatchIssue.Design), nameof(EfHatchIssue.DesignedAt), nameof(EfHatchIssue.DesignDoneAt),
        nameof(EfHatchIssue.NoCode), nameof(EfHatchIssue.NoCodeAt),
        nameof(EfHatchIssue.StalledAt), nameof(EfHatchIssue.StalledWhy),
        nameof(EfHatchIssue.ClaimToken), nameof(EfHatchIssue.ClaimedBy), nameof(EfHatchIssue.ClaimRunner),
        nameof(EfHatchIssue.ClaimedAt), nameof(EfHatchIssue.ClaimHeartbeatAt),
        nameof(EfHatchIssue.ClaimChatter), nameof(EfHatchIssue.ClaimChatterAt),
        nameof(EfHatchIssue.ClaimPlaybookId), nameof(EfHatchIssue.ClaimQuietLimitSeconds),
        nameof(EfHatchIssue.ClaimMaxRunSeconds),
        nameof(EfHatchIssue.LeftWholeReason), nameof(EfHatchIssue.LeftWholeName),
        nameof(EfHatchIssue.HumanNoteDo), nameof(EfHatchIssue.HumanNoteMinutes), nameof(EfHatchIssue.HumanNoteWith),
        nameof(EfHatchIssue.ChatProvider), nameof(EfHatchIssue.ChatChannelName),
        nameof(EfHatchIssue.SourceKind), nameof(EfHatchIssue.SourceQuote),
        nameof(EfHatchIssue.SourceLink), nameof(EfHatchIssue.SourceName),
        nameof(EfHatchIssue.AskedByName), nameof(EfHatchIssue.AskedByPersonId),
        nameof(EfHatchIssue.GivenByPersonId), nameof(EfHatchIssue.GivenByApiKeyId),
        nameof(EfHatchIssue.GivenAt), nameof(EfHatchIssue.GivenCommentId),
        nameof(EfHatchIssue.NeedsTicket), nameof(EfHatchIssue.LeftOutOfReport),
        // A person keeps the loop off this ticket: the stall check reads it from that ticket's own row.
        nameof(EfHatchIssue.Held),
        // The question a parked ticket waits for is a comment on the original or below it, so it is not
        // copied. For a parked epic the split sets it on the new epic itself, after the pause.
        nameof(EfHatchIssue.WaitsForQuestionId), nameof(EfHatchIssue.WaitsForQuestion),
        // The day to look again belongs to that question's wait, so a new pause starts with none.
        nameof(EfHatchIssue.LookAgainOn),
        // The write sets Paused.
        nameof(EfHatchIssue.Priority), nameof(EfHatchIssue.PrioritySetBy),
        // A split a session made, not yet seen: the split sets it on the new epic itself.
        nameof(EfHatchIssue.SplitUnseenAt),
        // A person's mark to split belongs to the ticket they marked: a copy never inherits it.
        nameof(EfHatchIssue.SplitAskedAt), nameof(EfHatchIssue.SplitAskedQuestionId), nameof(EfHatchIssue.SplitAskedQuestion),
        // The same: a pause a key's split made crosses project lines, and the split sets the mark itself.
        nameof(EfHatchIssue.PrioritySetBySplit),
        // Computed from the pull request fields above, and not stored.
        nameof(EfHatchIssue.RecordedBranch),
        // Collections and navigations.
        nameof(EfHatchIssue.Project), nameof(EfHatchIssue.Status), nameof(EfHatchIssue.Parent),
        nameof(EfHatchIssue.Children), nameof(EfHatchIssue.FiledFrom), nameof(EfHatchIssue.Filed),
        nameof(EfHatchIssue.StopgapCause), nameof(EfHatchIssue.Comments), nameof(EfHatchIssue.Events),
        nameof(EfHatchIssue.MergeChecks), nameof(EfHatchIssue.BuildChecks), nameof(EfHatchIssue.Landings),
        nameof(EfHatchIssue.Contribution), nameof(EfHatchIssue.Verdicts), nameof(EfHatchIssue.WorkLog),
        nameof(EfHatchIssue.RunnerOmissions),
    ];

    private static PropertyInfo[] IssueProperties() =>
        typeof(EfHatchIssue).GetProperties(BindingFlags.Public | BindingFlags.Instance);

    private static HatchContext NewContext() =>
        new(new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    [Fact]
    public void EveryProperty_IsCopied_OrNamedAsLeftOut()
    {
        var names = IssueProperties().Select(p => p.Name).ToHashSet();

        foreach (var name in names)
            Assert.True(
                Copied.Contains(name) || LeftOut.Contains(name),
                $"decide whether a split copies {name}: add it to Copied (and to SplitCopies) or to LeftOut.");

        foreach (var name in Copied.Concat(LeftOut))
            Assert.True(names.Contains(name), $"{name} is named here but is no property of EfHatchIssue.");

        Assert.Empty(Copied.Intersect(LeftOut));
        Assert.Equal(Copied.Length, Copied.Distinct().Count());
        Assert.Equal(LeftOut.Length, LeftOut.Distinct().Count());
    }

    [Fact]
    public async Task EveryCopiedProperty_Arrives_AndEveryLeftOutScalar_DoesNot()
    {
        using var db = NewContext();
        var original = Filled(Copied, 77);
        // A left-out scalar carries a value on the original too, so "does not arrive" means something.
        foreach (var name in LeftOut)
            Fill(typeof(EfHatchIssue).GetProperty(name)!, original, 5);
        var copy = Bare();

        await SplitCopies.StageAsync(db, original, copy, CancellationToken.None);

        var bare = Bare();
        foreach (var p in IssueProperties())
        {
            var got = p.GetValue(copy);
            if (Copied.Contains(p.Name))
            {
                Assert.True(p.GetValue(original) is not null, $"{p.Name} was not filled by the test.");
                Assert.Equal(p.GetValue(original), got);
            }
            else if (IsScalar(p))
            {
                Assert.True(
                    Equals(p.GetValue(bare), got),
                    $"{p.Name} is left out, yet arrived on the copy.");
            }
        }
    }

    [Fact]
    public async Task Omissions_AndCapabilityLinks_ArriveOneRowEach_WithWhoAndWhen_AndSaveNothing()
    {
        using var db = NewContext();
        // The rows are read through the scope filter, which joins to the issue's project.
        db.Projects.Add(new EfHatchProject { Id = 1, Key = "AB", Name = "a board", CreatedAt = Then });
        var original = Bare();
        var other = Bare();
        db.Issues.AddRange(original, other);
        await db.SaveChangesAsync();
        var originalId = original.Id;
        var by = new DateTimeOffset(2026, 8, 1, 9, 0, 0, TimeSpan.Zero);
        db.RunnerOmissions.AddRange(
            new EfHatchIssueRunnerOmission { IssueId = originalId, RunnerName = "alpha", Reason = "too slow", By = "Sam", At = by },
            new EfHatchIssueRunnerOmission { IssueId = originalId, RunnerName = "beta", Reason = null, By = "Kit", At = by.AddDays(1) });
        db.CapabilityLinks.Add(new EfHatchCapabilityLink { CapabilityId = 9, IssueId = originalId, Actor = "Sam", At = by });
        // Another issue's rows must not come along.
        db.RunnerOmissions.Add(new EfHatchIssueRunnerOmission { IssueId = other.Id, RunnerName = "gamma", By = "Sam", At = by });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var copy = Bare();
        await SplitCopies.StageAsync(db, original, copy, CancellationToken.None);

        // Nothing is saved until the caller saves.
        Assert.Equal(2, await db.RunnerOmissions.IgnoreQueryFilters().AsNoTracking().CountAsync(o => o.IssueId == originalId));
        Assert.Equal(1, await db.RunnerOmissions.IgnoreQueryFilters().AsNoTracking().CountAsync(o => o.IssueId == other.Id));
        Assert.Equal(1, await db.CapabilityLinks.IgnoreQueryFilters().AsNoTracking().CountAsync());
        Assert.Equal(2, db.ChangeTracker.Entries<EfHatchIssueRunnerOmission>().Count(e => e.State == EntityState.Added));
        Assert.Single(db.ChangeTracker.Entries<EfHatchCapabilityLink>(), e => e.State == EntityState.Added);

        await db.SaveChangesAsync();

        Assert.NotEqual(originalId, copy.Id);
        var omissions = await db.RunnerOmissions.IgnoreQueryFilters().AsNoTracking().Where(o => o.IssueId == copy.Id).OrderBy(o => o.RunnerName).ToListAsync();
        Assert.Equal(["alpha", "beta"], omissions.Select(o => o.RunnerName));
        Assert.Equal(["too slow", null], omissions.Select(o => o.Reason));
        Assert.Equal(["Sam", "Kit"], omissions.Select(o => o.By));
        Assert.Equal([by, by.AddDays(1)], omissions.Select(o => o.At));

        var link = await db.CapabilityLinks.IgnoreQueryFilters().AsNoTracking().SingleAsync(l => l.IssueId == copy.Id);
        Assert.Equal(9, link.CapabilityId);
        Assert.Equal("Sam", link.Actor);
        Assert.Equal(by, link.At);
        // The original's own rows are untouched.
        Assert.Equal(2, await db.RunnerOmissions.IgnoreQueryFilters().AsNoTracking().CountAsync(o => o.IssueId == originalId));
    }

    private static EfHatchIssue Bare() => new()
    {
        ProjectId = 1,
        Number = 1,
        StatusId = 1,
        Type = "task",
        Title = "t",
        Rank = 1,
        CreatedBy = "x",
        CreatedAt = Then,
        UpdatedAt = Then,
    };

    private static EfHatchIssue Filled(IEnumerable<string> names, int seed)
    {
        var issue = Bare();
        foreach (var name in names)
            Fill(typeof(EfHatchIssue).GetProperty(name)!, issue, seed);
        return issue;
    }

    private static bool IsScalar(PropertyInfo p)
    {
        var t = Nullable.GetUnderlyingType(p.PropertyType) ?? p.PropertyType;
        return t.IsPrimitive || t.IsEnum || t == typeof(string) || t == typeof(decimal)
            || t == typeof(Guid) || t == typeof(DateTimeOffset);
    }

    // A value that is not the default, for a property of a kind a split copies or leaves out.
    private static void Fill(PropertyInfo p, EfHatchIssue issue, int seed)
    {
        if (!IsScalar(p) || !p.CanWrite)
            return;

        var t = Nullable.GetUnderlyingType(p.PropertyType) ?? p.PropertyType;
        object value;
        if (t == typeof(string)) value = $"{p.Name}-{seed}";
        else if (t == typeof(int)) value = seed;
        else if (t == typeof(long)) value = (long)seed;
        else if (t == typeof(bool)) value = true;
        else if (t == typeof(decimal)) value = seed + 0.5m;
        else if (t == typeof(Guid)) value = new Guid(seed, 0, 0, [1, 2, 3, 4, 5, 6, 7, 8]);
        else if (t == typeof(DateTimeOffset)) value = Then.AddDays(seed);
        else throw new InvalidOperationException($"the test cannot fill {p.Name} ({p.PropertyType.Name}): teach Fill.");

        p.SetValue(issue, value);
    }
}
