using Hatch.Api.Modules.Hatch;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// HA-3924: every set of eight of the nine types fits the columns that store a
/// row's types. All nine is stored empty, so eight is the longest set there is.
///
/// <para>Needs a real Postgres and skips without one: the in-memory provider
/// ignores a column's length. Run <c>make test-api-db</c>.</para>
/// </summary>
public class PlaybookTypesLengthTests
{
    private static readonly DateTimeOffset T0 = new(2026, 3, 10, 0, 0, 0, TimeSpan.Zero);

    [SkippableFact]
    public async Task EverySetOfEightTypes_IsSaved_OnAPlaybookAWipLimitAndAWorkLogRow()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var connectionString = await HatchDatabase.PrepareAsync();
        await using var db = new HatchContext(new DbContextOptionsBuilder<HatchContext>().UseNpgsql(connectionString).Options);

        var project = new EfHatchProject { Key = "AER", Name = "Alpha", CreatedAt = T0 };
        var from = new EfHatchStatus { Name = "todo", SortOrder = 10 };
        var to = new EfHatchStatus { Name = "doing", SortOrder = 20 };
        db.AddRange(project, from, to);
        await db.SaveChangesAsync();

        var sets = EfHatchIssue.BoardTypes
            .Select(left => EfHatchPlaybook.NormalizeTypes(EfHatchIssue.BoardTypes.Where(t => t != left)))
            .ToList();
        Assert.Equal(9, sets.Distinct().Count());
        Assert.Equal(64, sets.Max(s => s.Length));

        foreach (var types in sets)
        {
            db.Add(new EfHatchPlaybook
            {
                FromStatusId = from.Id, ToStatusId = to.Id, Types = types, Shape = EfHatchPlaybook.ParentShape,
                Model = EfHatchPlaybook.DefaultModel, Effort = EfHatchPlaybook.DefaultEffort, Prompt = "p",
                CreatedAt = T0, UpdatedAt = T0,
            });
            db.Add(new EfHatchWipLimit { Types = types, Limit = 1 });
        }

        var issue = new EfHatchIssue
        {
            ProjectId = project.Id, Number = 1, Type = "story", Title = "t", StatusId = from.Id,
            Rank = 1024, CreatedBy = "bo", CreatedAt = T0, UpdatedAt = T0,
        };
        db.Add(issue);
        await db.SaveChangesAsync();

        // A file row's key is "{types}:{shape}". Both the longest one there is today and
        // one that fills the column to the length the model declares.
        var longest = $"{sets.MaxBy(s => s.Length)}:{EfHatchPlaybook.Shapes.MaxBy(s => s.Length)}";
        var full = new string('k', EfHatchPlaybook.MaxTypesLength + 1 + EfHatchPlaybook.MaxShapeLength);
        foreach (var (key, n) in new[] { longest, full }.Select((key, n) => (key, n)))
        {
            db.WorkLog.Add(new EfHatchWorkLogEntry
            {
                IssueId = issue.Id, SessionId = $"s{n}", StartedAt = T0, EndedAt = T0, DurationMs = 1,
                Title = "session", PlaybookKey = key, CreatedAt = T0,
            });
        }

        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        Assert.Equal(sets.Order(), (await db.Set<EfHatchPlaybook>().Select(p => p.Types).ToListAsync()).Order());
        Assert.Equal(sets.Order(), (await db.Set<EfHatchWipLimit>().Select(w => w.Types).ToListAsync()).Order());
        Assert.Equal(new[] { longest, full }.Order(), (await db.WorkLog.Select(w => w.PlaybookKey!).ToListAsync()).Order());
    }
}
