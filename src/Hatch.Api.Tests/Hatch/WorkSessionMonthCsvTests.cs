using System.Text;
using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Api.Tests.Auth;
using Hatch.Contracts;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// <c>GET /api/me/work-sessions/month.csv</c> (HA-3290), against the in-memory database: the
/// file's window, whose sessions are in it, and the refusals. What the rows say is
/// <see cref="WorkSessionCsvTests"/>.
/// </summary>
[Collection(HatchDatabaseCollection.Name)]
public class WorkSessionMonthCsvTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 7, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset NovemberStart = new(2026, 11, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset DecemberStart = new(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task TheAnswer_IsAFile_WithAByteOrderMark_TheTypeAndTheName()
    {
        var h = New();
        await h.AddAsync(NovemberStart.AddDays(2), NovemberStart.AddDays(2).AddHours(1), purpose: "plan");

        var file = Assert.IsType<FileContentResult>(await h.Controller.MonthCsv("2026-11", 0, default));

        Assert.Equal("text/csv; charset=utf-8", file.ContentType);
        Assert.Equal("work-sessions-2026-11.csv", file.FileDownloadName);
        Assert.Equal(Encoding.UTF8.GetPreamble(), file.FileContents.Take(3).ToArray());
        Assert.Equal(
            "Date,Time,Hours,Purpose\r\n2026-11-03,00:00,1,plan\r\n",
            Encoding.UTF8.GetString(file.FileContents, 3, file.FileContents.Length - 3));
    }

    [Fact]
    public async Task AMonthWithNoSessions_IsTheHeaderAlone()
    {
        var h = New();

        Assert.Equal("Date,Time,Hours,Purpose\r\n", Body(await h.Controller.MonthCsv("2026-11", 0, default)));
    }

    [Fact]
    public async Task ASessionAtTheMonthsFirstInstant_IsIn_AndOneAtTheNextMonthsFirstInstant_IsOut()
    {
        var h = New();
        await h.AddAsync(NovemberStart, NovemberStart.AddHours(1), purpose: "first");
        await h.AddAsync(NovemberStart.AddTicks(-1), NovemberStart.AddHours(1), purpose: "before");
        await h.AddAsync(DecemberStart, DecemberStart.AddHours(1), purpose: "next");
        await h.AddAsync(DecemberStart.AddTicks(-1), DecemberStart.AddHours(1), purpose: "last");

        var csv = Body(await h.Controller.MonthCsv("2026-11", 0, default));

        Assert.Contains("first", csv);
        Assert.Contains("last", csv);
        Assert.DoesNotContain("before", csv);
        Assert.DoesNotContain("next", csv);
    }

    [Fact]
    public async Task TheMonth_IsReadAtTheOffset()
    {
        var h = New();
        // At +120 November runs from 22:00 UTC on 31 October to 22:00 UTC on 30 November.
        var start = NovemberStart.AddHours(-2);
        await h.AddAsync(start.AddMinutes(-1), start.AddHours(1), purpose: "october");
        await h.AddAsync(start, start.AddHours(1), purpose: "first");
        await h.AddAsync(DecemberStart.AddHours(-2).AddMinutes(-1), DecemberStart, purpose: "last");
        await h.AddAsync(DecemberStart.AddHours(-2), DecemberStart, purpose: "december");

        var csv = Body(await h.Controller.MonthCsv("2026-11", 120, default));

        Assert.Equal(
            "Date,Time,Hours,Purpose\r\n2026-11-01,00:00,1,first\r\n2026-11-30,23:59,2.02,last\r\n",
            csv);
    }

    [Fact]
    public async Task AnotherPersonsSession_AndARunningOne_AreNeverIn()
    {
        var h = New();
        await h.AddAsync(NovemberStart.AddDays(1), NovemberStart.AddDays(1).AddHours(1), purpose: "mine");
        await h.AddAsync(NovemberStart.AddDays(2), NovemberStart.AddDays(2).AddHours(1), purpose: "theirs", of: Guid.NewGuid());
        await h.AddAsync(NovemberStart.AddDays(3), null, purpose: "running");

        var csv = Body(await h.Controller.MonthCsv("2026-11", 0, default));

        Assert.Contains("mine", csv);
        Assert.DoesNotContain("theirs", csv);
        Assert.DoesNotContain("running", csv);
    }

    [Fact]
    public async Task ASessionsNotes_AreItsPurpose_WhenItHasNone()
    {
        var h = New();
        var s = await h.AddAsync(NovemberStart.AddDays(1), NovemberStart.AddDays(1).AddHours(1));
        h.Db.WorkSessionEntries.Add(new EfHatchWorkSessionEntry
        {
            Id = Guid.NewGuid(), WorkSessionId = s.Id, Kind = "note", At = s.StartedAt.AddMinutes(5), Text = "- wrote the writer\nHA-3290",
        });
        await h.Db.SaveChangesAsync();

        Assert.Equal(
            "Date,Time,Hours,Purpose\r\n2026-11-02,00:00,1,wrote the writer - HA-3290\r\n",
            Body(await h.Controller.MonthCsv("2026-11", 0, default)));
    }

    [Fact]
    public async Task ThePersonsOwnRoundingStep_IsUsed()
    {
        var h = New();
        await h.AddAsync(NovemberStart.AddDays(1), NovemberStart.AddDays(1).AddMinutes(37));

        Assert.Contains(",0.62,", Body(await h.Controller.MonthCsv("2026-11", 0, default)));

        h.Db.PersonRoundings.Add(new EfHatchPersonRounding { PersonId = h.Person.Id, Step = WorkRoundingStep.Quarter, UpdatedAt = Now });
        await h.Db.SaveChangesAsync();

        Assert.Contains(",0.5,", Body(await h.Controller.MonthCsv("2026-11", 0, default)));
    }

    [Fact]
    public async Task TheRoute_StoresNothing()
    {
        var h = New();
        await h.AddAsync(NovemberStart.AddDays(1), NovemberStart.AddDays(1).AddHours(1));
        var before = await h.Db.WorkSessions.CountAsync();

        await h.Controller.MonthCsv("2026-11", 0, default);

        Assert.Equal(before, await h.Db.WorkSessions.CountAsync());
        Assert.Empty(await h.Db.PersonRoundings.ToListAsync());
    }

    [Theory]
    [InlineData(null, 0, "the month is needed - write it like 2026-11")]
    [InlineData("", 0, "the month is needed - write it like 2026-11")]
    [InlineData("   ", 0, "the month is needed - write it like 2026-11")]
    [InlineData("2026-13", 0, "'2026-13' is not a month - write it like 2026-11")]
    [InlineData("2026-1", 0, "'2026-1' is not a month - write it like 2026-11")]
    [InlineData("2026-11-01", 0, "'2026-11-01' is not a month - write it like 2026-11")]
    [InlineData("nov 2026", 0, "'nov 2026' is not a month - write it like 2026-11")]
    [InlineData("9999-12", 0, "'9999-12' is not a month - write it like 2026-11")]
    [InlineData("0001-01", 120, "'0001-01' is not a month - write it like 2026-11")]
    public async Task ABadMonth_Is400WithTheSentence(string? month, int offset, string sentence)
    {
        var h = New();

        var refused = Refused(await h.Controller.MonthCsv(month, offset, default));

        Assert.Equal(StatusCodes.Status400BadRequest, refused.StatusCode);
        Assert.Equal(sentence, refused.Value);
    }

    [Fact]
    public async Task AnOffsetOutsideADay_Is400WithTheOffsetSentence()
    {
        var h = New();

        var refused = Refused(await h.Controller.MonthCsv("2026-11", 2000, default));

        Assert.Equal(StatusCodes.Status400BadRequest, refused.StatusCode);
        Assert.Equal(AmbitionReads.OffsetRefusal(2000), refused.Value);
    }

    [Theory]
    [InlineData("1001-01")]
    [InlineData("9998-12")]
    public async Task TheEdgesOfTheYearsItReads_AreAnsweredAndDoNotThrow(string month)
    {
        var h = New();

        Assert.IsType<FileContentResult>(await h.Controller.MonthCsv(month, 840, default));
        Assert.IsType<FileContentResult>(await h.Controller.MonthCsv(month, -840, default));
    }

    [Fact]
    public async Task AKey_Is403_AsAKeyEvenWithABadMonth()
    {
        var h = New(key: new EfApiKey { Name = "hatch", Hash = [1], Prefix = "hatch_ak_x", CreatedAt = Now });

        foreach (var month in new[] { "2026-11", null })
        {
            var refused = Refused(await h.Controller.MonthCsv(month, 0, default));

            Assert.Equal(StatusCodes.Status403Forbidden, refused.StatusCode);
            Assert.Equal(MeWorkSessionsController.NotAnAgent, refused.Value);
        }
    }

    private static string Body(ActionResult result)
    {
        var file = Assert.IsType<FileContentResult>(result);
        return Encoding.UTF8.GetString(file.FileContents, 3, file.FileContents.Length - 3);
    }

    private static ObjectResult Refused(ActionResult result) =>
        result as ObjectResult ?? throw new InvalidOperationException($"expected a refusal, got {result.GetType().Name}");

    private static Harness New(EfApiKey? key = null)
    {
        var db = MeScopeTests.NewContext();
        var time = new FakeTimeProvider(Now);
        var person = key is null
            ? new EfPerson { Id = Guid.NewGuid(), Name = "Ada", Role = PersonRole.User, CreatedAt = Now, UpdatedAt = Now }
            : null;
        var actors = new StubActorDirectory
        {
            Principal = person is not null ? new Actor(ActorKind.Person, person.Id, person.Name) : new Actor(ActorKind.Person, Guid.NewGuid(), "Ada"),
        };

        return new Harness(db, person, actors.Principal!, new MeWorkSessionsController(db, new MeScopeTests.StubCaller(null, person, key), actors, time));
    }

    private sealed class Harness(HatchContext db, EfPerson? person, Actor principal, MeWorkSessionsController controller)
    {
        public HatchContext Db { get; } = db;
        public EfPerson Person { get; } = person!;
        public MeWorkSessionsController Controller { get; } = controller;

        /// <summary>A session already in the table, the caller's unless <paramref name="of"/> says whose.</summary>
        public async Task<EfHatchWorkSession> AddAsync(DateTimeOffset start, DateTimeOffset? end, Guid? of = null, string? purpose = null)
        {
            var row = new EfHatchWorkSession
            {
                Id = Guid.NewGuid(), PersonId = of ?? Person?.Id ?? principal.Id, StartedAt = start, EndedAt = end, Purpose = purpose,
            };
            Db.WorkSessions.Add(row);
            await Db.SaveChangesAsync();
            return row;
        }
    }
}
