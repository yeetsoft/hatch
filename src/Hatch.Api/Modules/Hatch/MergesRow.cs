using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// One issue in the merges column, as the merge train and the attention panel read it:
/// the fields they use, its project with its repositories, and its contribution record.
/// Never the whole issue, so no description, specification or search vector is sent.
/// </summary>
public sealed record MergesRow
{
    public long Id { get; init; }
    public int ProjectId { get; init; }
    public int Number { get; init; }
    public string Type { get; init; } = "";
    public string Title { get; init; } = "";
    public long Rank { get; init; }
    public string? PullRequestUrl { get; init; }
    public DateTimeOffset? PullRequestClosedAt { get; init; }
    public string? PullRequestMergeState { get; init; }
    public string? PullRequestHeadSha { get; init; }
    public string? PullRequestHeadBranch { get; init; }
    public DateTimeOffset? PullRequestHeadSince { get; init; }
    public DateTimeOffset? BroughtCurrentAt { get; init; }
    public string? BroughtCurrentTrunkSha { get; init; }
    public DateTimeOffset? SplitAskedAt { get; init; }
    public long? SplitAskedQuestionId { get; init; }
    public EfHatchProject Project { get; init; } = null!;
    public EfHatchContribution? Contribution { get; init; }

    /// <summary>Carries the repositories out of the query; readers take them from <see cref="Project"/>.</summary>
    public List<EfHatchProjectRepository> Repositories { get; init; } = [];

    /// <summary>As <see cref="EfHatchIssue.RecordedBranch"/>.</summary>
    public string? RecordedBranch =>
        RecordedBranches.Of(PullRequestUrl, Contribution?.PullRequestUrl, Contribution?.HeadBranch, PullRequestHeadBranch);

    private static readonly Expression<Func<EfHatchIssue, MergesRow>> Projection = i => new MergesRow
    {
        Id = i.Id,
        ProjectId = i.ProjectId,
        Number = i.Number,
        Type = i.Type,
        Title = i.Title,
        Rank = i.Rank,
        PullRequestUrl = i.PullRequestUrl,
        PullRequestClosedAt = i.PullRequestClosedAt,
        PullRequestMergeState = i.PullRequestMergeState,
        PullRequestHeadSha = i.PullRequestHeadSha,
        PullRequestHeadBranch = i.PullRequestHeadBranch,
        PullRequestHeadSince = i.PullRequestHeadSince,
        BroughtCurrentAt = i.BroughtCurrentAt,
        BroughtCurrentTrunkSha = i.BroughtCurrentTrunkSha,
        SplitAskedAt = i.SplitAskedAt,
        SplitAskedQuestionId = i.SplitAskedQuestionId,
        Project = i.Project!,
        Contribution = i.Contribution,
        Repositories = i.Project!.Repositories.ToList(),
    };

    private static readonly Func<EfHatchIssue, MergesRow> Compiled = Projection.Compile();

    /// <summary>The same row of an issue already loaded, with its project, repositories and contribution.</summary>
    public static MergesRow Of(EfHatchIssue issue) => Compiled(issue);

    /// <summary>Reads <paramref name="issues"/>, already filtered and ordered, in one statement.</summary>
    public static async Task<List<MergesRow>> ReadAsync(IQueryable<EfHatchIssue> issues, CancellationToken ct)
    {
        var rows = await issues.Select(Projection).ToListAsync(ct);

        // A projected project has no repositories of its own: hand it the ones read beside it.
        foreach (var row in rows) row.Project.Repositories = row.Repositories;

        return rows;
    }
}
