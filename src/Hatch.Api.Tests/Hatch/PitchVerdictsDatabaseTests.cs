using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Api.Tests.Chat;
using Hatch.Contracts;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// The half of a verdict the database owns: two yeses at once on one pitch file
/// one epic, and two on two pitches that collide on the issue number both file.
/// The in-memory provider takes no lock and opens no transaction, so only a
/// real one can show it. Skips without a Postgres; run it with
/// <c>make test-api-db</c>.
/// </summary>
public class PitchVerdictsDatabaseTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 4, 9, 0, 0, TimeSpan.Zero);

    /// <summary>Races enough pitches that a missing lock would not pass by luck.</summary>
    private const int Rounds = 10;

    [SkippableFact]
    public async Task TwoYesesAtOnceOnOnePitch_FileOneEpic()
    {
        var world = await SeedAsync();

        for (var round = 0; round < Rounds; round++)
        {
            var id = await world.SeedPitchAsync();

            var pitches = await world.RaceAsync(id, id);

            Assert.All(pitches, p => Assert.Equal(PitchStates.Filed, p.State));
            Assert.Equal(pitches[0].IssueKey, pitches[1].IssueKey);
            await using var read = world.Open();
            Assert.Equal(round + 1, await read.Issues.CountAsync());
            Assert.Equal(2, await read.PitchVerdicts.CountAsync(v => v.PitchId == id));
        }
    }

    [SkippableFact]
    public async Task TwoYesesAtOnceOnTwoPitches_FileBoth_WhenTheyReadTheSameIssueNumber()
    {
        var world = await SeedAsync();

        for (var round = 0; round < Rounds; round++)
        {
            var pitches = await world.RaceAsync(await world.SeedPitchAsync(), await world.SeedPitchAsync());

            Assert.All(pitches, p => Assert.Equal(PitchStates.Filed, p.State));
            Assert.NotEqual(pitches[0].IssueKey, pitches[1].IssueKey);
        }

        await using var read = world.Open();
        Assert.Equal(2 * Rounds, await read.Issues.CountAsync());
    }

    [SkippableFact]
    public async Task TwoYesesAtOnceOnOnePitch_InALadderedProject_MakeOneArea()
    {
        var world = await SeedAsync(laddered: true);

        for (var round = 0; round < Rounds; round++)
        {
            var id = await world.SeedPitchAsync();

            var pitches = await world.RaceAsync(id, id);

            Assert.All(pitches, p => Assert.Equal(PitchStates.Filed, p.State));
            Assert.Equal(pitches[0].Area, pitches[1].Area);
            await using var read = world.Open();
            Assert.Equal(1, await read.Areas.CountAsync(a => a.PitchId == id));
            Assert.Equal(round + 1, await read.Areas.CountAsync());
        }
    }

    [SkippableFact]
    public async Task TwoYesesAtOnceOnTwoPitchesOfOneTitle_MakeTwoAreasWithTwoNames()
    {
        var world = await SeedAsync(laddered: true);

        for (var round = 0; round < Rounds; round++)
        {
            var title = $"round {round}";
            var pitches = await world.RaceAsync(await world.SeedPitchAsync(title: title), await world.SeedPitchAsync(title: title));

            Assert.All(pitches, p => Assert.Equal(PitchStates.Filed, p.State));
            Assert.Equal(1, pitches.Count(p => p.Area!.Name == title));
            Assert.Equal(1, pitches.Count(p => p.Area!.Name == $"{title} #{p.Id}"));
        }

        await using var read = world.Open();
        var positions = await read.Areas.OrderBy(a => a.Position).Select(a => a.Position).ToListAsync();
        Assert.Equal(Enumerable.Range(1, 2 * Rounds), positions);
    }

    [SkippableFact]
    public async Task ABatchInALadderedProject_MakesItsAreasInOneTransaction()
    {
        var world = await SeedAsync(laddered: true);
        var first = await world.SeedPitchAsync();
        var second = await world.SeedPitchAsync();

        var result = await world.BatchAsync([new(first, PitchCalls.Yes), new(second, PitchCalls.Yes)]);

        Assert.Equal(2, result.Value!.Filed);
        await using var read = world.Open();
        Assert.Equal(2, await read.Areas.CountAsync());
        Assert.Equal(2, await read.AreaClimbs.CountAsync());
    }

    /// <summary>The issue read finds the pitch by either route in one statement, which only Npgsql shows it can translate.</summary>
    [SkippableFact]
    public async Task AnIssueFiledForAPitchsArea_ReadsThePitchId_OnNpgsql()
    {
        var world = await SeedAsync(laddered: true);
        var id = await world.SeedPitchAsync();
        var area = (await world.VerdictAsync(id)).Value!.Area!;

        await using var db = world.Open();
        var issue = new EfHatchIssue
        {
            ProjectId = world.ProjectId, Number = 90, Type = "epic", Title = "t", StatusId = (await db.Statuses.FirstAsync()).Id,
            Rank = 1024, CreatedBy = "board", CreatedAt = Now, UpdatedAt = Now,
        };
        db.Issues.Add(issue);
        await db.SaveChangesAsync();
        var climb = await db.AreaClimbs.SingleAsync(c => c.AreaId == area.Id);
        db.AreaClimbIssues.Add(new EfHatchAreaClimbIssue
        {
            ClimbId = climb.Id, IssueId = issue.Id, ProjectId = world.ProjectId, AreaId = area.Id, Level = 3, FiledAt = Now,
        });
        await db.SaveChangesAsync();

        var read = await IssueProjection.ToDtoAsync(
            db, world.Actors, await db.Issues.Include(i => i.Project).SingleAsync(i => i.Id == issue.Id), TestClaims.With(), Now, default);

        Assert.Equal(id, read.PitchId);
    }

    [SkippableFact]
    public async Task TwoIdenticalKeyVerdictsAtOnce_LeaveOneRow()
    {
        var world = await SeedAsync();

        for (var round = 0; round < Rounds; round++)
        {
            var id = await world.SeedPitchAsync();

            await world.RaceAsKeyAsync(id, PitchCalls.No, "we have it");

            await using var read = world.Open();
            Assert.Equal(1, await read.PitchVerdicts.CountAsync(v => v.PitchId == id));
        }
    }

    [SkippableFact]
    public async Task ABatchWhoseLastYesMeetsAFullColumn_LeavesTheFirstVerdictAndEpicUnwritten()
    {
        var world = await SeedAsync(epicLimit: 1);
        var no = await world.SeedPitchAsync();
        var fits = await world.SeedPitchAsync();
        var full = await world.SeedPitchAsync();

        var result = await world.BatchAsync(
            [new(no, PitchCalls.No), new(fits, PitchCalls.Yes), new(full, PitchCalls.Yes)]);

        Assert.IsType<ConflictObjectResult>(result.Result);
        await using var read = world.Open();
        Assert.Empty(await read.PitchVerdicts.ToListAsync());
        Assert.Empty(await read.Issues.ToListAsync());
        Assert.All(await read.Pitches.ToListAsync(), p => Assert.Equal(PitchStates.Waiting, p.State));
    }

    [SkippableFact]
    public async Task TwoBatchesOverTheSamePitchesInOppositeOrders_FinishWithNoDeadlock()
    {
        var world = await SeedAsync();

        for (var round = 0; round < Rounds; round++)
        {
            long[] ids = [await world.SeedPitchAsync(), await world.SeedPitchAsync(), await world.SeedPitchAsync()];
            var forward = ids.Select(id => new PitchVerdictBatchItemRequest(id, PitchCalls.No)).ToList();
            var backward = Enumerable.Reverse(forward).ToList();

            var gate = new TaskCompletionSource();
            var runs = new[] { forward, backward }.Select(items => Task.Run(async () =>
            {
                await gate.Task;
                return await world.BatchAsync(items);
            })).ToArray();
            gate.SetResult();
            var results = await Task.WhenAll(runs).WaitAsync(TimeSpan.FromSeconds(60));

            Assert.All(results, r => Assert.NotNull(r.Value));
            await using var read = world.Open();
            Assert.All(await read.Pitches.Where(p => ids.Contains(p.Id)).ToListAsync(), p => Assert.Equal(PitchStates.TurnedDown, p.State));
            Assert.Equal(2 * ids.Length, await read.PitchVerdicts.CountAsync(v => ids.Contains(v.PitchId)));
        }
    }

    [SkippableFact]
    public async Task ABatchAndASingleYesAtOnceOnOnePitch_FileOneEpic()
    {
        var world = await SeedAsync();

        for (var round = 0; round < Rounds; round++)
        {
            var id = await world.SeedPitchAsync();

            var gate = new TaskCompletionSource();
            var single = Task.Run(async () =>
            {
                await gate.Task;
                return (await world.VerdictAsync(id)).Value;
            });
            var batch = Task.Run(async () =>
            {
                await gate.Task;
                return await world.BatchAsync([new(id, PitchCalls.Yes)]);
            });
            gate.SetResult();
            var pitch = await single;
            var batched = (await batch).Value;

            Assert.NotNull(pitch);
            Assert.NotNull(batched);
            Assert.Equal(pitch.IssueKey, batched.Pitches.Single().IssueKey);
            Assert.Equal(1, batched.Filed + batched.Recorded);
            await using var read = world.Open();
            Assert.Equal(round + 1, await read.Issues.CountAsync());
            Assert.Equal(2, await read.PitchVerdicts.CountAsync(v => v.PitchId == id));
        }
    }

    [SkippableFact]
    public async Task TheListsOrdersAndUnjudged_RunOnNpgsql()
    {
        var world = await SeedAsync();
        var quiet = await world.SeedPitchAsync(at: Now.AddDays(-3));
        var favoured = await world.SeedPitchAsync(at: Now.AddDays(-2));
        var flipped = await world.SeedPitchAsync(at: Now.AddDays(-1));
        await using (var db = world.Open())
        {
            db.PitchVerdicts.AddRange(
                new EfHatchPitchVerdict { PitchId = favoured, Actor = "k1", ByKey = true, Call = PitchCalls.Yes, At = Now },
                new EfHatchPitchVerdict { PitchId = favoured, Actor = "k2", ByKey = true, Call = PitchCalls.YesDesign, At = Now },
                new EfHatchPitchVerdict { PitchId = flipped, Actor = "k1", ByKey = true, Call = PitchCalls.No, At = Now.AddHours(-2) },
                new EfHatchPitchVerdict { PitchId = flipped, Actor = "k1", ByKey = true, Call = PitchCalls.Yes, At = Now.AddHours(-1) },
                new EfHatchPitchVerdict { PitchId = flipped, Actor = "Nathan", ByKey = false, Call = PitchCalls.No, At = Now });
            await db.SaveChangesAsync();
        }

        async Task<PitchesPageDto> List(string? order, bool unjudged)
        {
            await using var db = world.Open();
            var controller = new PitchesController(
                db, new PitchVerdictsControllerTests.StubCallerIdentity { Person = new EfPerson { Name = "Nathan", CreatedAt = Now, UpdatedAt = Now } },
                new ProjectAccess(db, world.Actors), new FakeTimeProvider(Now), TestClaims.With());
            var result = await controller.GetPitches(null, null, null, null, 50, 0, order, unjudged, default);
            return result.Value ?? throw new InvalidOperationException($"expected a page, got {(result.Result as ObjectResult)?.Value ?? result.Result}");
        }

        var byAgents = await List(PitchOrders.Agents, false);
        Assert.Equal([favoured, flipped, quiet], byAgents.Pitches.Select(p => p.Id));
        Assert.Equal(new PitchAgentsDto(1, 1, 0), byAgents.Pitches[0].Agents);
        Assert.Equal(new PitchAgentsDto(1, 0, 0), byAgents.Pitches[1].Agents);
        Assert.Equal([quiet, favoured, flipped], (await List(PitchOrders.Oldest, false)).Pitches.Select(p => p.Id));
        Assert.Equal(3, (await List(PitchOrders.Asked, false)).Pitches.Count);

        var unjudged = await List(null, true);
        Assert.Equal([quiet, favoured], unjudged.Pitches.Select(p => p.Id));
        Assert.Equal(2, unjudged.Total);
    }

    [SkippableFact]
    public async Task ThePitchSourceCounts_AndRepeatedSourceKinds_RunOnNpgsql()
    {
        var world = await SeedAsync();
        await world.SeedPitchAsync(sourceKind: PitchSourceKinds.Brainstorm, source: "AER-7");
        await world.SeedPitchAsync(sourceKind: PitchSourceKinds.Brainstorm, source: "AER-8");
        await world.SeedPitchAsync(sourceKind: PitchSourceKinds.Outside, source: "support-desk");
        await world.SeedPitchAsync(sourceKind: PitchSourceKinds.Outside, source: "support-desk");
        await world.SeedPitchAsync(sourceKind: PitchSourceKinds.Outside, source: "public-form");
        await world.SeedPitchAsync(sourceKind: PitchSourceKinds.Person, source: "ann");

        await using var db = world.Open();
        var controller = new PitchesController(
            db, new PitchVerdictsControllerTests.StubCallerIdentity { Person = new EfPerson { Name = "Nathan", CreatedAt = Now, UpdatedAt = Now } },
            new ProjectAccess(db, world.Actors), new FakeTimeProvider(Now), TestClaims.With());

        var counts = await controller.GetPitchSources(null, PitchStates.Waiting, default);
        var own = await controller.GetPitches(null, null, [PitchSourceKinds.Brainstorm, PitchSourceKinds.Person], null, 50, 0, null, false, default);

        Assert.Equal(
            [
                (PitchSourceKinds.Brainstorm, (string?)null, 2),
                (PitchSourceKinds.Outside, "support-desk", 2),
                (PitchSourceKinds.Outside, "public-form", 1),
                (PitchSourceKinds.Person, null, 1),
            ],
            counts.Value!.Sources.Select(s => (s.SourceKind, s.Source, s.Count)));
        Assert.Equal(3, own.Value!.Total);
    }

    private sealed record World(string Connection, int ProjectId, StubActorDirectory Actors)
    {
        public HatchContext Open() => new(new DbContextOptionsBuilder<HatchContext>().UseNpgsql(Connection).Options);

        public async Task<long> SeedPitchAsync(
            DateTimeOffset? at = null, string sourceKind = PitchSourceKinds.Person, string source = "ann", string title = "a title")
        {
            await using var db = Open();
            var pitch = new EfHatchPitch
            {
                ProjectId = ProjectId, Title = title, Body = "a body", SourceKind = sourceKind,
                Source = source, FiledBy = "ann", State = PitchStates.Waiting, CreatedAt = at ?? Now, UpdatedAt = at ?? Now,
            };
            db.Pitches.Add(pitch);
            await db.SaveChangesAsync();
            return pitch.Id;
        }

        /// <summary>A batch on a context of its own, as a request gets one, from the person.</summary>
        public Task<ActionResult<PitchVerdictBatchResultDto>> BatchAsync(IReadOnlyList<PitchVerdictBatchItemRequest> items)
        {
            var db = Open();
            return Controller(db).PostVerdictBatch(new PitchVerdictBatchRequest(items), default);
        }

        /// <summary>A yes from the person, on a context of its own.</summary>
        public Task<ActionResult<PitchDto>> VerdictAsync(long id)
        {
            var db = Open();
            return Controller(db).PostVerdict(id, new PitchVerdictRequest(PitchCalls.Yes), default);
        }

        private PitchVerdictsController Controller(HatchContext db) => new(
            db, new FakeTimeProvider(Now),
            new PitchVerdictsControllerTests.StubCallerIdentity { Person = new EfPerson { Name = "Nathan", CreatedAt = Now, UpdatedAt = Now } },
            new ProjectAccess(db, Actors), Actors, new RankService(db), TestClaims.With(), RosterSeed.For(db, RosterSeed.NewAppDb()))
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
        };

        /// <summary>The same call from the same key twice, each on its own context, started together.</summary>
        public async Task RaceAsKeyAsync(long id, string call, string reason)
        {
            var gate = new TaskCompletionSource();
            var runs = Enumerable.Range(0, 2).Select(_ => Task.Run(async () =>
            {
                await using var db = Open();
                var caller = new PitchVerdictsControllerTests.StubCallerIdentity
                {
                    Key = new EfApiKey { Name = "a key", Hash = [1], Prefix = "hatch_ak_x", CreatedAt = Now },
                };
                var controller = new PitchVerdictsController(
                    db, new FakeTimeProvider(Now), caller, new ProjectAccess(db, Actors), Actors, new RankService(db), TestClaims.With(), RosterSeed.For(db, RosterSeed.NewAppDb()))
                {
                    ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
                };
                await gate.Task;
                var result = await controller.PostVerdict(id, new PitchVerdictRequest(call, reason), default);
                Assert.NotNull(result.Value);
            })).ToArray();
            gate.SetResult();
            await Task.WhenAll(runs);
        }

        /// <summary>A yes from a key of its own on each pitch, at <paramref name="at"/>, started together.</summary>
        public async Task<PitchDto[]> RaceKeysAsync(DateTimeOffset at, params long[] ids)
        {
            var gate = new TaskCompletionSource();
            var runs = ids.Select((id, i) => Task.Run(async () =>
            {
                await using var db = Open();
                var caller = new PitchVerdictsControllerTests.StubCallerIdentity
                {
                    Key = new EfApiKey { Name = $"key {i}", Hash = [1], Prefix = "hatch_ak_x", CreatedAt = Now },
                };
                var controller = new PitchVerdictsController(
                    db, new FakeTimeProvider(at), caller, new ProjectAccess(db, Actors), Actors, new RankService(db), TestClaims.With(),
                    RosterSeed.For(db, RosterSeed.NewAppDb()))
                {
                    ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
                };
                await gate.Task;
                var result = await controller.PostVerdict(id, new PitchVerdictRequest(PitchCalls.Yes), default);
                return result.Value
                    ?? throw new InvalidOperationException($"expected a pitch, got {(result.Result as ObjectResult)?.Value ?? result.Result}");
            })).ToArray();
            gate.SetResult();
            return await Task.WhenAll(runs);
        }

        /// <summary>A yes on each pitch, each on its own context as two requests would be, started together.</summary>
        public async Task<PitchDto[]> RaceAsync(params long[] ids)
        {
            var gate = new TaskCompletionSource();
            var runs = ids.Select(id => Task.Run(async () =>
            {
                await using var db = Open();
                var caller = new PitchVerdictsControllerTests.StubCallerIdentity
                {
                    Person = new EfPerson { Name = "Nathan", CreatedAt = Now, UpdatedAt = Now },
                };
                var controller = new PitchVerdictsController(
                    db, new FakeTimeProvider(Now), caller, new ProjectAccess(db, Actors), Actors, new RankService(db), TestClaims.With(), RosterSeed.For(db, RosterSeed.NewAppDb()))
                {
                    ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
                };
                await gate.Task;
                var result = await controller.PostVerdict(id, new PitchVerdictRequest(PitchCalls.Yes), default);
                return result.Value
                    ?? throw new InvalidOperationException($"expected a pitch, got {(result.Result as ObjectResult)?.Value ?? result.Result}");
            })).ToArray();
            gate.SetResult();
            return await Task.WhenAll(runs);
        }
    }

    [SkippableFact]
    public async Task TwoKeysAtOnce_OnAnAllowanceOfOne_StartOnePitch()
    {
        var world = await SeedAsync(laddered: true);
        await using (var db = world.Open())
        {
            var owner = world.Actors.AddPerson("Sam").Id;
            db.Add(new EfHatchProjectMember { ProjectId = world.ProjectId, PersonId = owner, Role = ProjectMemberRole.Owner, CreatedAt = Now });
            var project = await db.Projects.SingleAsync(p => p.Id == world.ProjectId);
            (project.AgentAllowancePerDay, project.AgentAllowanceSetBy) = (1, owner);
            await db.SaveChangesAsync();
        }

        // Each round is more than a day after the last, so it has the one place again.
        for (var round = 0; round < 5; round++)
        {
            var at = Now.AddDays(2 * round);
            var first = await world.SeedPitchAsync(title: $"round {round} first");
            var second = await world.SeedPitchAsync(title: $"round {round} second");

            var pitches = await world.RaceKeysAsync(at, first, second);

            Assert.Equal(1, pitches.Count(p => p.State == PitchStates.Filed));
            await using var db = world.Open();
            Assert.Equal(round + 1, await db.PitchVerdicts.CountAsync(v => v.Started));
            Assert.Equal(round + 1, await db.Areas.CountAsync());
        }
    }

    [SkippableFact]
    public async Task AKeyFilingWhileItHoldsAClaim_HasTheIssueRecorded_AndItsCallRefused()
    {
        var world = await SeedAsync();
        var key = new EfApiKey { Name = "a key", Hash = [1], Prefix = "hatch_ak_x", CreatedAt = Now };
        long working, brainstorm;
        await using (var db = world.Open())
        {
            var status = await db.Statuses.OrderBy(s => s.SortOrder).FirstAsync();

            EfHatchIssue Claimed(int number, string type) => new()
            {
                ProjectId = world.ProjectId, Number = number, Type = type, Title = "t", Description = "", StatusId = status.Id,
                Rank = number, CreatedBy = "ann", CreatedAt = Now, UpdatedAt = Now,
                ClaimToken = Guid.NewGuid(), ClaimedBy = key.Name, ClaimedAt = Now, ClaimHeartbeatAt = Now,
            };

            var task = Claimed(1, "task");
            var issue = Claimed(2, "brainstorm");
            db.Issues.AddRange(task, issue);
            await db.SaveChangesAsync();
            (working, brainstorm) = (task.Id, issue.Id);

            // The task's claim is the newer, so it is the one recorded.
            issue.ClaimedAt = Now.AddSeconds(-30);
            issue.ClaimHeartbeatAt = Now.AddSeconds(-30);
            await db.SaveChangesAsync();
        }

        var caller = new PitchVerdictsControllerTests.StubCallerIdentity { Key = key };

        async Task<long> File(string? brainstormKey)
        {
            await using var db = world.Open();
            var pitches = new PitchesController(db, caller, new ProjectAccess(db, world.Actors), new FakeTimeProvider(Now), TestClaims.With());
            var result = await pitches.AddPitch(new PitchCreateRequest(world.ProjectId, "a title", "a body", brainstormKey), default);
            return Assert.IsType<PitchDto>(Assert.IsType<CreatedResult>(result.Result).Value).Id;
        }

        async Task<string?> Refused(long id)
        {
            await using var db = world.Open();
            var verdicts = new PitchVerdictsController(
                db, new FakeTimeProvider(Now), caller, new ProjectAccess(db, world.Actors), world.Actors, new RankService(db), TestClaims.With(), RosterSeed.For(db, RosterSeed.NewAppDb()))
            {
                ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
            };
            var result = await verdicts.PostVerdict(id, new PitchVerdictRequest(PitchCalls.Yes), default);
            return (result.Result as BadRequestObjectResult)?.Value?.ToString();
        }

        var byKey = await File(null);
        var brainstormed = await File("AER-2");

        await using (var db = world.Open())
            Assert.Equal(working, (await db.Pitches.SingleAsync(p => p.Id == byKey)).FiledDuringIssueId);
        Assert.StartsWith("you are working AER-1,", await Refused(byKey));
        Assert.StartsWith("you are working AER-2,", await Refused(brainstormed));

        // An issue that goes takes only the record of it with it.
        await using (var db = world.Open())
        {
            await db.Database.ExecuteSqlInterpolatedAsync($"""DELETE FROM hatch."Issues" WHERE "Id" IN ({working}, {brainstorm})""");
            Assert.Null((await db.Pitches.SingleAsync(p => p.Id == byKey)).FiledDuringIssueId);
        }
    }

    private static async Task<World> SeedAsync(int? epicLimit = null, bool laddered = false)
    {
        Skip.IfNot(
            HatchDatabase.Available,
            "HATCH_TEST_DATABASE_URL is unset - the lock and the transaction are Postgres's. Run `make test-api-db`, " +
            "or point the variable at a scratch database.");

        var connection = await HatchDatabase.PrepareAsync();

        var actors = new StubActorDirectory();
        var nathan = actors.AddPerson("Nathan");
        actors.Principal = nathan;
        actors.Me = nathan;

        await using var db = new HatchContext(new DbContextOptionsBuilder<HatchContext>().UseNpgsql(connection).Options);
        var project = new EfHatchProject { Key = "AER", Name = "Aerie", CreatedAt = Now };
        var breakdown = new EfHatchStatus { Name = "breakdown", SortOrder = 20, IsWip = epicLimit is not null };
        var done = new EfHatchStatus { Name = "done", SortOrder = 30 };
        db.AddRange(project, breakdown, done);
        if (epicLimit is { } limit) db.WipLimits.Add(new EfHatchWipLimit { Types = EfHatchWipLimit.Epics, Limit = limit });
        await db.SaveChangesAsync();

        db.Add(new EfHatchProjectMember { ProjectId = project.Id, PersonId = nathan.Id, Role = ProjectMemberRole.Approver, CreatedAt = Now });
        db.Add(new EfHatchPlaybook
        {
            FromStatusId = breakdown.Id, ToStatusId = done.Id, Types = "epic", Shape = EfHatchPlaybook.AnyShape,
            Prompt = "break it down", Model = "sonnet", Effort = "high", CreatedAt = Now, UpdatedAt = Now,
        });
        if (laddered)
        {
            db.ProjectLadders.Add(new EfHatchProjectLadder
            {
                ProjectId = project.Id, Stages = "{}", Levels = """{"3":{"files":"epic"}}""",
                Version = 1, UpdatedAt = Now, UpdatedBy = "ann",
            });
        }

        await db.SaveChangesAsync();

        return new World(connection, project.Id, actors);
    }
}
