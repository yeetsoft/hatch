using System.Net;
using System.Text.Json;
using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Contracts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// The events route answers one page at a time - <c>limit</c>, <c>before</c>,
/// <c>kind</c> - and cuts an edit's long texts unless asked for them whole.
/// </summary>
public class IssueEventsPageTests
{
    private const int CaseBudgetSeconds = 90;
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private static readonly DateTimeOffset Now = new(2026, 10, 21, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task ACallWithNoLimit_AnswersTheNewestHundred()
    {
        var h = await NewAsync();
        var seeded = await h.SeedAsync(150);

        var page = await h.PageAsync();

        Assert.Equal(seeded.AsEnumerable().Reverse().Take(100).Select(e => e.Id), page.Select(e => e.Id));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(501)]
    public async Task ALimitOutsideTheBounds_Is400(int limit)
    {
        var h = await NewAsync();

        var answer = await h.Thread.GetEvents(h.Key, default, limit: limit);

        Assert.IsType<BadRequestObjectResult>(answer.Result);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(500, 3)]
    public async Task ALimitAtTheBounds_Answers(int limit, int rows)
    {
        var h = await NewAsync();
        await h.SeedAsync(3);

        Assert.Equal(rows, (await h.PageAsync(limit: limit)).Count);
    }

    [Fact]
    public async Task Before_AnswersTheNextPage_ShorterThanTheLimitAtTheEnd()
    {
        var h = await NewAsync();
        var seeded = await h.SeedAsync(150);

        var first = await h.PageAsync();
        var second = await h.PageAsync(before: first[^1].Id);

        Assert.Equal(50, second.Count);
        Assert.Equal(seeded.AsEnumerable().Reverse().Select(e => e.Id), first.Concat(second).Select(e => e.Id));
    }

    [Fact]
    public async Task Before_SplitsAnEqualAtById()
    {
        var h = await NewAsync();
        var first = await h.AddAsync(EfHatchIssueEvent.Commented, Now);
        var second = await h.AddAsync(EfHatchIssueEvent.Commented, Now);
        var third = await h.AddAsync(EfHatchIssueEvent.Commented, Now);

        Assert.Equal([third.Id, second.Id, first.Id], (await h.PageAsync()).Select(e => e.Id));
        Assert.Equal([first.Id], (await h.PageAsync(before: second.Id)).Select(e => e.Id));
    }

    [Fact]
    public async Task Before_FollowsAtAndNotTheId()
    {
        var h = await NewAsync();
        var middle = await h.AddAsync(EfHatchIssueEvent.Commented, Now);
        var newest = await h.AddAsync(EfHatchIssueEvent.Commented, Now.AddMinutes(1));
        // Written last with an earlier At, as a timed todo change is: the highest id and the oldest event.
        var oldest = await h.AddAsync(EfHatchIssueEvent.Commented, Now.AddMinutes(-1));

        Assert.Equal([newest.Id, middle.Id, oldest.Id], (await h.PageAsync()).Select(e => e.Id));
        Assert.Equal([oldest.Id], (await h.PageAsync(before: middle.Id)).Select(e => e.Id));
        Assert.Empty(await h.PageAsync(before: oldest.Id));
    }

    [Fact]
    public async Task ABeforeThatIsNotThisIssuesEvent_Is400()
    {
        var h = await NewAsync();
        await h.SeedAsync(2);
        var elsewhere = await h.AddAsync(EfHatchIssueEvent.Commented, Now, issueId: h.OtherIssueId);

        foreach (var before in new[] { elsewhere.Id, 999_999L })
        {
            var answer = await h.Thread.GetEvents(h.Key, default, before: before);
            Assert.IsType<BadRequestObjectResult>(answer.Result);
        }
    }

    [Fact]
    public async Task Kind_NarrowsToTheKindsNamed()
    {
        var h = await NewAsync();
        var created = await h.AddAsync(EfHatchIssueEvent.Created, Now);
        var commented = await h.AddAsync(EfHatchIssueEvent.Commented, Now.AddMinutes(1));
        var retitled = await h.AddAsync(EfHatchIssueEvent.Retitled, Now.AddMinutes(2));

        Assert.Equal([commented.Id], (await h.PageAsync(kind: [EfHatchIssueEvent.Commented])).Select(e => e.Id));
        Assert.Equal([retitled.Id, created.Id],
            (await h.PageAsync(kind: [EfHatchIssueEvent.Created, EfHatchIssueEvent.Retitled])).Select(e => e.Id));
        Assert.Empty(await h.PageAsync(kind: ["no_such_kind"]));
        Assert.Equal(3, (await h.PageAsync(kind: ["", " "])).Count);
    }

    [Fact]
    public async Task ALongText_IsCut_AndAShortOneIsWhole()
    {
        var h = await NewAsync();
        var shortText = new string('a', 280);
        var longText = new string('b', 300);
        foreach (var kind in new[] { EfHatchIssueEvent.Redescribed, EfHatchIssueEvent.Respecified })
            await h.AddAsync(kind, Now, new { from = shortText, to = longText });

        foreach (var row in await h.PageAsync())
        {
            var payload = row.Payload!.Value;
            Assert.Equal(["from", "to", "cut"], payload.EnumerateObject().Select(p => p.Name));
            Assert.Equal(shortText, payload.GetProperty("from").GetString());
            Assert.Equal(new string('b', 280), payload.GetProperty("to").GetString());
            Assert.True(payload.GetProperty("cut").GetBoolean());
        }
    }

    [Fact]
    public async Task ShortTexts_AndATextThatIsNotAString_CarryNoCut()
    {
        var h = await NewAsync();
        await h.AddAsync(EfHatchIssueEvent.Respecified, Now, new { from = (string?)null, to = "short" });

        var payload = Assert.Single(await h.PageAsync()).Payload!.Value;

        Assert.False(payload.TryGetProperty("cut", out _));
        Assert.Equal(JsonValueKind.Null, payload.GetProperty("from").ValueKind);
        Assert.Equal("short", payload.GetProperty("to").GetString());
    }

    [Fact]
    public async Task TextFull_AnswersBothTextsWhole()
    {
        var h = await NewAsync();
        var from = new string('a', 300);
        var to = new string('b', 300);
        await h.AddAsync(EfHatchIssueEvent.Redescribed, Now, new { from, to });

        var payload = Assert.Single(await h.PageAsync(text: "full")).Payload!.Value;

        Assert.Equal(from, payload.GetProperty("from").GetString());
        Assert.Equal(to, payload.GetProperty("to").GetString());
        Assert.False(payload.TryGetProperty("cut", out _));
    }

    [Fact]
    public async Task TheCut_NeverSplitsASurrogatePair()
    {
        var h = await NewAsync();
        var head = new string('a', 279);
        await h.AddAsync(EfHatchIssueEvent.Respecified, Now, new { from = "", to = head + "\U0001F95A" + "tail" });

        var payload = Assert.Single(await h.PageAsync()).Payload!.Value;

        Assert.Equal(head, payload.GetProperty("to").GetString());
        Assert.True(payload.GetProperty("cut").GetBoolean());
    }

    [Fact]
    public async Task OtherKinds_AreNotCut()
    {
        var h = await NewAsync();
        var long1 = new string('a', 300);
        await h.AddAsync(EfHatchIssueEvent.Retitled, Now, new { from = long1, to = long1 });
        var texts = new { description = long1, specification = long1 };
        await h.AddAsync(EfHatchIssueEvent.TextsSplit, Now.AddMinutes(1), new { from = texts, to = texts });

        var rows = await h.PageAsync();

        Assert.Equal(long1, rows[0].Payload!.Value.GetProperty("to").GetProperty("description").GetString());
        Assert.Equal(long1, rows[1].Payload!.Value.GetProperty("to").GetString());
        Assert.All(rows, r => Assert.False(r.Payload!.Value.TryGetProperty("cut", out _)));
    }

    [Fact]
    public async Task ATextOtherThanFull_Is400()
    {
        var h = await NewAsync();

        var answer = await h.Thread.GetEvents(h.Key, default, text: "half");

        Assert.IsType<BadRequestObjectResult>(answer.Result);
    }

    /// <summary>
    /// What <c>hatch work</c> asks to find when a brief was set, on a trail long
    /// enough that the plain page no longer reaches back that far.
    /// </summary>
    [Fact]
    public async Task AKindFilter_ReachesAnEventOlderThanThePage()
    {
        var h = await NewAsync();
        var brief = await h.AddAsync(EfHatchIssueEvent.Respecified, Now.AddDays(-1), new { from = "", to = "the brief" });
        await h.SeedAsync(149);

        Assert.DoesNotContain(brief.Id, (await h.PageAsync()).Select(e => e.Id));
        var found = await h.PageAsync(kind: [EfHatchIssueEvent.Respecified, EfHatchIssueEvent.Created]);
        Assert.Equal(brief.Id, found[0].Id);
    }

    [Fact]
    public async Task AnUnknownKey_Is404()
    {
        var h = await NewAsync();

        Assert.IsType<NotFoundResult>((await h.Thread.GetEvents("AER-999", default)).Result);
        Assert.IsType<NotFoundResult>((await h.Thread.GetEvents("not a key", default, before: 1)).Result);
    }

    /// <summary>The query string binds on the real route: <c>kind</c> repeated, with <c>limit</c>.</summary>
    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task OnTheHost_ARepeatedKindAndALimitBind()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset. Run `make test-api-db`.");

        var logs = new CapturedLogs();
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), () => string.Join(Environment.NewLine, logs.Messages));
        await using var host = await WalledHost.StartAsync(deadline, logs);

        var person = await host.AddPersonAsync("events reader", PersonRole.User);
        await using (var db = ScopeSeed.Request(
            new DbContextOptionsBuilder<HatchContext>().UseNpgsql(host.ConnectionString).Options, VisibleProjects.Everything))
        {
            var issueId = host.Seed.IssueA;
            // Newer than anything the seed wrote.
            var at = DateTimeOffset.UtcNow.AddHours(1);
            foreach (var (kind, minute) in new[]
                { (EfHatchIssueEvent.Retitled, 0), (EfHatchIssueEvent.Commented, 1), (EfHatchIssueEvent.Retyped, 2), (EfHatchIssueEvent.Retitled, 3) })
                db.IssueEvents.Add(new EfHatchIssueEvent { IssueId = issueId, Actor = "operator", Kind = kind, At = at.AddMinutes(minute) });
            await db.SaveChangesAsync();
        }
        using var client = await host.AsPersonAsync(person);
        var issue = await KeyOfAsync(host, host.Seed.IssueA);

        var (status, body) = await deadline.BoundAsync("reading the events", async () =>
        {
            using var response = await client.GetAsync(
                $"/api/issues/{issue}/events?kind={EfHatchIssueEvent.Retitled}&kind={EfHatchIssueEvent.Commented}&limit=2");
            return (response.StatusCode, await response.Content.ReadAsStringAsync());
        });

        Assert.True(status == HttpStatusCode.OK, $"{(int)status} {body}");
        using var page = JsonDocument.Parse(body);
        Assert.Equal(
            [EfHatchIssueEvent.Retitled, EfHatchIssueEvent.Commented],
            page.RootElement.EnumerateArray().Select(e => e.GetProperty("kind").GetString()!));
    }

    private static async Task<string> KeyOfAsync(WalledHost host, long issueId)
    {
        await using var db = ScopeSeed.Request(
            new DbContextOptionsBuilder<HatchContext>().UseNpgsql(host.ConnectionString).Options, VisibleProjects.Everything);
        var row = await db.Issues.AsNoTracking().Where(i => i.Id == issueId)
            .Select(i => new { i.Project!.Key, i.Number }).SingleAsync();
        return IssueKey.Format(row.Key, row.Number);
    }

    private sealed class Harness
    {
        public required HatchContext Db { get; init; }
        public required IssueThreadController Thread { get; init; }
        public required long IssueId { get; init; }
        public required long OtherIssueId { get; init; }
        public required string Key { get; init; }

        public async Task<EfHatchIssueEvent> AddAsync(string kind, DateTimeOffset at, object? payload = null, long? issueId = null)
        {
            var row = new EfHatchIssueEvent
            {
                IssueId = issueId ?? IssueId,
                Actor = "operator",
                Kind = kind,
                Payload = payload is null ? null : JsonSerializer.Serialize(payload),
                At = at,
            };
            Db.IssueEvents.Add(row);
            await Db.SaveChangesAsync();
            return row;
        }

        /// <summary><paramref name="count"/> comments a minute apart from <see cref="Now"/>, oldest first.</summary>
        public async Task<List<EfHatchIssueEvent>> SeedAsync(int count)
        {
            var rows = new List<EfHatchIssueEvent>();
            for (var i = 0; i < count; i++)
                rows.Add(await AddAsync(EfHatchIssueEvent.Commented, Now.AddMinutes(i)));
            return rows;
        }

        public async Task<IReadOnlyList<IssueEventDto>> PageAsync(
            int limit = IssueThreadController.DefaultEvents, long? before = null, List<string>? kind = null, string? text = null)
        {
            var answer = await Thread.GetEvents(Key, default, limit, before, kind, text);
            return answer.Value ?? throw new InvalidOperationException("expected events");
        }
    }

    private static async Task<Harness> NewAsync()
    {
        var db = new HatchContext(
            new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

        var project = new EfHatchProject { Key = "AER", Name = "Hatch", CreatedAt = Now };
        var status = new EfHatchStatus { Name = "approved", SortOrder = 10 };
        db.Add(project);
        db.Add(status);
        await db.SaveChangesAsync();

        EfHatchIssue Issue(int number) => new()
        {
            ProjectId = project.Id,
            Number = number,
            Type = "task",
            Title = "a thing",
            Description = "",
            StatusId = status.Id,
            Rank = 1024 * number,
            CreatedBy = "operator",
            CreatedAt = Now,
            UpdatedAt = Now,
        };
        var one = Issue(1);
        var two = Issue(2);
        db.Issues.AddRange(one, two);
        await db.SaveChangesAsync();

        var caller = new MergeCheckControllerTests.StubCallerIdentity
        {
            Person = new EfPerson { Name = "Nathan", CreatedAt = Now, UpdatedAt = Now },
        };

        return new Harness
        {
            Db = db,
            Thread = new IssueThreadController(db, caller, new FakeTimeProvider(Now)),
            IssueId = one.Id,
            OtherIssueId = two.Id,
            Key = "AER-1",
        };
    }
}
