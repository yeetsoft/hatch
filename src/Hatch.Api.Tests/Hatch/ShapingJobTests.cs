using System.Text.Json;
using Hatch.Api.Modules.Hatch;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// <see cref="ShapingJob"/> and <see cref="ShapingFiler"/> against a board: the order asks are filed in,
/// the daily limit, idempotence across firings, what a ticket says, and an ask whose area has nothing left.
/// The rule itself is <see cref="ShapingVerdictTests"/>'s.
/// </summary>
public class ShapingJobTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 24, 12, 0, 0, TimeSpan.Zero);

    private sealed class Board
    {
        public required HatchContext Db { get; init; }
        public required FakeTimeProvider Clock { get; init; }
        public required EfHatchProject Project { get; init; }
        public required int Draft { get; init; }
        public required int Review { get; init; }

        public Task RunAsync() =>
            new ShapingJob(Db, new RankService(Db), Clock, NullLogger<ShapingJob>.Instance).RunAsync(CancellationToken.None);

        public async Task<long> AreaAsync(string name, long? parent = null, int? goal = null, int? level = null)
        {
            var siblings = await Db.Areas.CountAsync(a => a.ParentId == parent);
            var area = new EfHatchArea
            {
                ProjectId = Project.Id, ParentId = parent, Position = siblings + 1, Name = name, GoalLevel = goal,
                CreatedBy = "operator", CreatedAt = Start, UpdatedAt = Start,
            };
            Db.Areas.Add(area);
            await Db.SaveChangesAsync();

            if (level is { } held)
            {
                var capability = new EfHatchCapability
                {
                    ProjectId = Project.Id, Position = null, Statement = "it works", HowToTell = "run it", AreaId = area.Id, Level = held,
                    CreatedBy = "operator", CreatedAt = Start, UpdatedAt = Start,
                };
                Db.Capabilities.Add(capability);
                await Db.SaveChangesAsync();
                Db.CapabilityVerdicts.Add(new EfHatchCapabilityVerdict
                {
                    CapabilityId = capability.Id, Verdict = EfHatchCapabilityVerdict.Holds, LookedAt = "the code",
                    Sha = "abc1234", Author = "operator", CreatedAt = Start,
                });
                await Db.SaveChangesAsync();
            }

            return area.Id;
        }

        public async Task<EfHatchAreaShaping> AskAsync(long area, DateTimeOffset at, string by = "Ada")
        {
            var row = new EfHatchAreaShaping { ProjectId = Project.Id, AreaId = area, RequestedBy = by, RequestedAt = at };
            Db.AreaShapings.Add(row);
            await Db.SaveChangesAsync();
            return row;
        }

        public Task<List<EfHatchIssue>> Shapings() =>
            Db.Issues.Include(i => i.Events).Where(i => i.Type == "shaping").OrderBy(i => i.Number).ToListAsync();

        public Task<List<EfHatchProjectEvent>> Events(string kind) =>
            Db.ProjectEvents.Where(e => e.Kind == kind).OrderBy(e => e.Id).ToListAsync();
    }

    private static async Task<Board> NewBoardAsync(int limit = 5, bool withRow = true)
    {
        var db = new HatchContext(
            new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

        var draft = new EfHatchStatus { Name = "draft", SortOrder = 10 };
        var review = new EfHatchStatus { Name = "in review", SortOrder = 20 };
        db.AddRange(draft, review);
        await db.SaveChangesAsync();

        var project = new EfHatchProject { Key = "HA", Name = "HA", CreatedAt = Start, ShapingDailyLimit = limit };
        db.Add(project);
        if (withRow)
        {
            db.Playbooks.Add(new EfHatchPlaybook
            {
                FromStatusId = draft.Id, ToStatusId = review.Id, Types = "shaping", Shape = EfHatchPlaybook.AnyShape,
                Model = "sonnet", Effort = "medium", CreatedAt = Start, UpdatedAt = Start,
            });
        }
        await db.SaveChangesAsync();

        return new Board { Db = db, Clock = new FakeTimeProvider(Start), Project = project, Draft = draft.Id, Review = review.Id };
    }

    [Fact]
    public async Task EightAsked_AgainstALimitOfFive_FilesFive_TheOldestAskFirst_ThenInAreaOrder()
    {
        var board = await NewBoardAsync(limit: 5);
        var areas = new List<long>();
        for (var i = 1; i <= 8; i++) areas.Add(await board.AreaAsync($"Area {i}"));

        // The first ask names areas 3 and 1; a minute later the next names the other six.
        await board.AskAsync(areas[2], Start.AddMinutes(-2));
        await board.AskAsync(areas[0], Start.AddMinutes(-2));
        foreach (var i in new[] { 7, 5, 1, 3, 4, 6 }) await board.AskAsync(areas[i], Start.AddMinutes(-1));

        await board.RunAsync();

        var filed = await board.Shapings();
        Assert.Equal(
            ["Area 1: next levels", "Area 3: next levels", "Area 2: next levels", "Area 4: next levels", "Area 5: next levels"],
            filed.Select(i => i.Title));
        Assert.Equal(3, await board.Db.AreaShapings.CountAsync(s => s.IssueId == null));
        Assert.Equal(5, await board.Db.AreaShapings.CountAsync(s => s.IssueId != null && s.FiledAt == Start));
    }

    [Fact]
    public async Task ADayLater_AFiringFilesTheRest()
    {
        var board = await NewBoardAsync(limit: 5);
        for (var i = 1; i <= 8; i++) await board.AskAsync(await board.AreaAsync($"Area {i}"), Start.AddMinutes(-i));

        await board.RunAsync();
        Assert.Equal(5, (await board.Shapings()).Count);

        board.Clock.Advance(TimeSpan.FromHours(23));
        await board.RunAsync();
        Assert.Equal(5, (await board.Shapings()).Count);

        board.Clock.Advance(TimeSpan.FromHours(1.5));
        await board.RunAsync();
        Assert.Equal(8, (await board.Shapings()).Count);
        Assert.Equal(0, await board.Db.AreaShapings.CountAsync(s => s.IssueId == null));
    }

    [Fact]
    public async Task FiringTwice_FilesNothingTwice()
    {
        var board = await NewBoardAsync();
        await board.AskAsync(await board.AreaAsync("Area"), Start);

        await board.RunAsync();
        await board.RunAsync();

        Assert.Single(await board.Shapings());
        Assert.Single(await board.Events(EfHatchProjectEvent.ShapingFiled));
        Assert.Equal(2, board.Project.NextIssueNumber);
    }

    [Fact]
    public async Task AShapingFiledByHand_DoesNotCountAgainstTheLimit()
    {
        var board = await NewBoardAsync(limit: 1);
        board.Db.Issues.Add(new EfHatchIssue
        {
            ProjectId = board.Project.Id, Number = board.Project.NextIssueNumber++, Type = "shaping", Title = "by hand",
            StatusId = board.Draft, Rank = 0, CreatedBy = "Ada", CreatedAt = Start, UpdatedAt = Start,
        });
        await board.Db.SaveChangesAsync();
        await board.AskAsync(await board.AreaAsync("Area"), Start);

        await board.RunAsync();

        Assert.Equal(2, (await board.Shapings()).Count);
    }

    [Fact]
    public async Task ATicket_NamesTheArea_ItsParent_WhereTheDraftsStart_AndWhoAsked_AndNeverAnEmail()
    {
        var board = await NewBoardAsync();
        var parent = await board.AreaAsync("Boards");
        var child = await board.AreaAsync("Columns", parent, goal: 6, level: 3);
        var plain = await board.AreaAsync("Cards", parent, level: 4);
        await board.AskAsync(child, Start.AddHours(-3), by: "Ada");
        await board.AskAsync(plain, Start.AddHours(-3), by: "ada@example.com");

        await board.RunAsync();

        var issues = await board.Shapings();
        var columns = issues.Single(i => i.Title == "Columns: next levels");
        Assert.Equal("shaping", columns.Type);
        Assert.False(columns.TitleStandIn);
        Assert.Equal(board.Draft, columns.StatusId);
        Assert.Equal("the board", columns.CreatedBy);
        Assert.Contains("Boards › Columns", columns.Specification);
        Assert.Contains("The drafts start above level 6", columns.Specification);
        Assert.Contains("Asked by Ada on 2026-12-24 09:00 UTC", columns.Specification);

        var cards = issues.Single(i => i.Title == "Cards: next levels");
        Assert.Contains("The drafts start above level 4", cards.Specification);
        Assert.DoesNotContain("@", cards.Specification);
    }

    [Fact]
    public async Task TheAsk_TakesItsTicketAndStamp_AndWritesAShapingFiledEvent_InOneSave()
    {
        var board = await NewBoardAsync();
        var area = await board.AreaAsync("Area");
        var ask = await board.AskAsync(area, Start.AddMinutes(-5), by: "Ada");

        await board.RunAsync();

        var stored = await board.Db.AreaShapings.AsNoTracking().SingleAsync(s => s.Id == ask.Id);
        var issue = Assert.Single(await board.Shapings());
        Assert.Equal(issue.Id, stored.IssueId);
        Assert.Equal(Start, stored.FiledAt);

        var written = Assert.Single(await board.Events(EfHatchProjectEvent.ShapingFiled));
        Assert.Equal(area, written.AreaId);
        Assert.Equal("the board", written.Actor);
        var payload = JsonDocument.Parse(written.Payload!).RootElement;
        Assert.Equal(ask.Id, payload.GetProperty("shapingId").GetInt64());
        Assert.Equal("HA-1", payload.GetProperty("issueKey").GetString());
        Assert.Equal("Ada", payload.GetProperty("askedBy").GetString());
    }

    [Fact]
    public async Task AWaitingArea_ThatReachedTheTopMeanwhile_IsDropped_WithAWithdrawnEvent_AndTakesNoSlot()
    {
        var board = await NewBoardAsync(limit: 1);
        var top = await board.AreaAsync("Top", level: 9);
        var open = await board.AreaAsync("Open", level: 2);
        var ask = await board.AskAsync(top, Start.AddMinutes(-2));
        await board.AskAsync(open, Start.AddMinutes(-1));

        await board.RunAsync();

        Assert.Equal(["Open: next levels"], (await board.Shapings()).Select(i => i.Title));
        Assert.False(await board.Db.AreaShapings.AnyAsync(s => s.Id == ask.Id));
        var withdrawn = Assert.Single(await board.Events(EfHatchProjectEvent.ShapingWithdrawn));
        Assert.Equal(top, withdrawn.AreaId);
        var payload = JsonDocument.Parse(withdrawn.Payload!).RootElement;
        Assert.Equal(ask.Id, payload.GetProperty("shapingId").GetInt64());
        Assert.Equal("nothing_left", payload.GetProperty("why").GetString());
    }

    [Fact]
    public async Task AGoalOfNine_DropsTheAsk()
    {
        var board = await NewBoardAsync();
        await board.AskAsync(await board.AreaAsync("Aimed high", goal: 9, level: 3), Start);

        await board.RunAsync();

        Assert.Empty(await board.Shapings());
        Assert.Empty(board.Db.AreaShapings);
        Assert.Single(await board.Events(EfHatchProjectEvent.ShapingWithdrawn));
    }

    [Fact]
    public async Task AnAreaThatBecameAHeading_DropsTheAsk()
    {
        var board = await NewBoardAsync();
        var parent = await board.AreaAsync("Parent");
        await board.AskAsync(parent, Start);
        await board.AreaAsync("Child", parent);

        await board.RunAsync();

        Assert.Empty(await board.Shapings());
        Assert.Empty(board.Db.AreaShapings);
        Assert.Single(await board.Events(EfHatchProjectEvent.ShapingWithdrawn));
    }

    [Fact]
    public async Task WithNoPlaybookRowForAShaping_NothingIsFiled_AndTheAskWaits()
    {
        var board = await NewBoardAsync(withRow: false);
        await board.AskAsync(await board.AreaAsync("Area"), Start);

        await board.RunAsync();

        Assert.Empty(await board.Shapings());
        Assert.Equal(1, await board.Db.AreaShapings.CountAsync(s => s.IssueId == null));
    }

    [Fact]
    public async Task AProjectWithNoWaitingAsk_IsLeftAlone()
    {
        var board = await NewBoardAsync();
        var area = await board.AreaAsync("Area");
        await board.AskAsync(area, Start);
        await board.RunAsync();
        var events = await board.Db.ProjectEvents.CountAsync();

        board.Clock.Advance(TimeSpan.FromDays(2));
        await board.RunAsync();

        Assert.Equal(events, await board.Db.ProjectEvents.CountAsync());
        Assert.Single(await board.Shapings());
    }

    [Fact]
    public async Task TheFiledStamp_IsAConcurrencyToken_SoASecondFilingOfOneRowFails()
    {
        var options = new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        await using var first = new HatchContext(options);
        await using var second = new HatchContext(options);
        var project = new EfHatchProject { Key = "HA", Name = "HA", CreatedAt = Start };
        first.Add(project);
        await first.SaveChangesAsync();
        var area = new EfHatchArea { ProjectId = project.Id, Position = 1, Name = "A", CreatedBy = "x", CreatedAt = Start, UpdatedAt = Start };
        first.Add(area);
        await first.SaveChangesAsync();
        first.AreaShapings.Add(new EfHatchAreaShaping { ProjectId = project.Id, AreaId = area.Id, RequestedBy = "Ada", RequestedAt = Start });
        await first.SaveChangesAsync();

        var one = await first.AreaShapings.SingleAsync();
        var other = await second.AreaShapings.SingleAsync();
        one.FiledAt = Start;
        await first.SaveChangesAsync();
        other.FiledAt = Start.AddSeconds(1);

        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => second.SaveChangesAsync());
    }
}
