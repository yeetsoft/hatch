using System.Reflection;
using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Api.Tests.Auth;
using Hatch.Contracts;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// The part is a program that reads what strangers wrote, so it holds no credential: whatever write an action
/// calls is the route a person's press calls, and a key gets there what it got before the part could propose it.
/// Where a key is accepted there, what keeps the part out is that it never reaches the write itself: only a
/// person's press does, or code at a level an admin set. A new kind of action fails here until what a key gets
/// at its write is named.
/// </summary>
public class PartActionKeyTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 24, 12, 0, 0, TimeSpan.Zero);

    /// <summary>By kind, what a key gets at the write the kind calls, asserted.</summary>
    private static readonly Dictionary<string, Func<Probe, Task>> Probes = new()
    {
        [SetHumanWork.Name] = async p =>
        {
            var answer = await p.HumanWork.PutIssueHumanWork(p.Key, new HumanWorkRequest(HumanWorkValues.Human), default);
            var refused = Assert.IsType<ObjectResult>(answer.Result);

            Assert.Equal((StatusCodes.Status403Forbidden, IssueHumanWorkController.NotAPersonSentence), (refused.StatusCode, refused.Value));
            Assert.Null((await p.IssueAsync()).HumanWork);
            Assert.Empty(await p.Db.IssueEvents.AsNoTracking().Where(e => e.Kind == EfHatchIssueEvent.HumanWorkChanged).ToListAsync());
        },

        // A move within a column is anybody's, a key's too: the route builds a person with no name and reads nothing.
        [ReorderCard.Name] = async p =>
        {
            var issue = await p.IssueAsync(tracked: true);
            var column = await p.Db.Statuses.SingleAsync(s => s.Id == issue.StatusId);

            var moved = await p.Moves.MoveAsync(
                issue, column, column.Id, MovingPerson.Of("", null, false), wipOverride: false, after: null, before: null, default);

            Assert.IsType<MoveResult.Moved>(moved);
        },

        // A key into a protected column, as the route names it: a program.
        [StartAmbition.Name] = async p =>
        {
            var issue = await p.IssueAsync(tracked: true);
            var target = await p.Db.Statuses.SingleAsync(s => s.IsProtected);

            var moved = await p.Moves.MoveAsync(
                issue, target, issue.StatusId, new MovingPerson("the-part", null, _ => Task.FromResult(false), IsProgram: true),
                wipOverride: false, after: null, before: null, default);

            var refused = Assert.IsType<MoveResult.Refused>(moved);
            Assert.Equal(
                (StatusCodes.Status403Forbidden, "moving work into a protected column is an owner's or approver's call, not an agent's"),
                (refused.Status, refused.Words));
            Assert.NotEqual(target.Id, (await p.IssueAsync()).StatusId);
        },
    };

    public static TheoryData<string> Kinds => new(PartActions.All.Select(a => a.Kind));

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task AKey_GetsAtTheWriteEachActionCalls_WhatItGetsToday(string kind)
    {
        var action = PartActions.Find(kind)!;
        Assert.True(Probes.TryGetValue(kind, out var probe), $"{kind} writes {action.Writes}: add a probe showing what a key gets there");

        Assert.NotNull(RouteOf(action.Writes));

        await probe!(await Probe.NewAsync());
    }

    [Fact]
    public void EveryKind_HasAProbe_AndTheProbesNameNoOther()
    {
        Assert.Equal(PartActions.All.Select(a => a.Kind).Order(), Probes.Keys.Order());
        Assert.Distinct(PartActions.All.Select(a => a.Kind));
    }

    [Fact]
    public void NoRouteTheProposalsAddTakesAKey_ExceptTheRead()
    {
        var added = new[] { typeof(PartProposalsController) }
            .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            .Where(m => m.GetCustomAttributes<HttpMethodAttribute>().Any())
            .Append(typeof(PartsController).GetMethod(nameof(PartsController.PutLevel))!)
            .Append(typeof(PartsController).GetMethod(nameof(PartsController.ListActions))!)
            .ToList();
        Assert.Equal(5, added.Count);

        foreach (var method in added)
        {
            var gate = Assert.Single(method.GetCustomAttributes<RequireRoleAttribute>(inherit: true));
            Assert.Equal(method.Name == nameof(PartsController.ListActions), gate.AcceptKey);
        }
    }

    /// <summary>The route a write names, as the controller's own attributes spell it, or null where there is none.</summary>
    private static MethodInfo? RouteOf(string writes)
    {
        var (verb, path) = (writes.Split(' ')[0], writes.Split(' ')[1]);

        return typeof(HatchContext).Assembly.GetTypes()
            .Where(t => typeof(ControllerBase).IsAssignableFrom(t) && t.GetCustomAttribute<RouteAttribute>() is not null)
            .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            .FirstOrDefault(m => m.GetCustomAttributes<HttpMethodAttribute>().Any(h =>
                h.HttpMethods.Contains(verb) && "/" + m.DeclaringType!.GetCustomAttribute<RouteAttribute>()!.Template + "/" + h.Template == path));
    }

    private sealed class Probe
    {
        public required HatchContext Db { get; init; }
        public required IssueHumanWorkController HumanWork { get; init; }
        public required IssueMoves Moves { get; init; }
        public string Key => "AER-1";

        public Task<EfHatchIssue> IssueAsync(bool tracked = false) =>
            (tracked ? Db.Issues.Include(i => i.Project) : Db.Issues.Include(i => i.Project).AsNoTracking()).SingleAsync();

        public static async Task<Probe> NewAsync()
        {
            var db = new HatchContext(new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
            var project = new EfHatchProject { Key = "AER", Name = "Aer", CreatedAt = Now };
            var status = new EfHatchStatus { Name = "to do", SortOrder = 20 };
            db.AddRange(project, status, new EfHatchStatus { Name = "doing", SortOrder = 30, IsProtected = true });
            await db.SaveChangesAsync();
            db.Issues.Add(new EfHatchIssue
            {
                ProjectId = project.Id, Number = 1, Type = "task", Title = "t", Description = "", StatusId = status.Id,
                Rank = 1, CreatedBy = "Sam", CreatedAt = Now, UpdatedAt = Now,
            });
            await db.SaveChangesAsync();

            var key = new EfApiKey { Id = Guid.NewGuid(), Name = "the-part", Prefix = "hatch_ak_000", Hash = new byte[32], CreatedAt = Now };
            var caller = new StubCallerIdentity { ApiKey = key };
            return new Probe
            {
                Db = db,
                HumanWork = new IssueHumanWorkController(db, new StubActorDirectory(), TestClaims.With(), caller, new FakeTimeProvider(Now)),
                Moves = PartTestWorld.Moves(db, new FakeTimeProvider(Now)),
            };
        }
    }
}
