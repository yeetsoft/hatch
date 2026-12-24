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
/// calls is the route a person's press calls, and a key is refused there exactly as it is today. A new
/// kind of action fails here until its write is named and a key is shown refused.
/// </summary>
public class PartActionKeyTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 24, 12, 0, 0, TimeSpan.Zero);

    /// <summary>Each write an action calls, with what a key gets there today.</summary>
    private static readonly Dictionary<string, Func<Probe, Task<ObjectResult>>> Probes = new()
    {
        ["PUT /api/issues/{key}/human-work"] = async p =>
        {
            var refusal = await p.HumanWork.PutIssueHumanWork(p.Key, new HumanWorkRequest(HumanWorkValues.Human), default);
            return Assert.IsType<ObjectResult>(refusal.Result);
        },
    };

    public static TheoryData<string> Kinds => new(PartActions.All.Select(a => a.Kind));

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task AKey_IsRefusedAtTheWriteEachActionCalls_AsItIsToday(string kind)
    {
        var action = PartActions.Find(kind)!;
        Assert.True(Probes.TryGetValue(action.Writes, out var probe), $"{kind} writes {action.Writes}: add a probe showing a key refused there");

        Assert.NotNull(RouteOf(action.Writes));

        var p = await Probe.NewAsync();
        var refused = await probe!(p);

        Assert.Equal(StatusCodes.Status403Forbidden, refused.StatusCode);
        Assert.Equal(IssueHumanWorkController.NotAPersonSentence, refused.Value);
        Assert.Null((await p.Db.Issues.AsNoTracking().SingleAsync()).HumanWork);
        Assert.Empty(await p.Db.IssueEvents.AsNoTracking().Where(e => e.Kind == EfHatchIssueEvent.HumanWorkChanged).ToListAsync());
    }

    [Fact]
    public void EveryWriteAnActionCalls_IsARouteThatExists_AndTheProbesNameNoOther()
    {
        Assert.Equal(PartActions.All.Select(a => a.Writes).Order(), Probes.Keys.Order());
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
        public string Key => "AER-1";

        public static async Task<Probe> NewAsync()
        {
            var db = new HatchContext(new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
            var project = new EfHatchProject { Key = "AER", Name = "Aer", CreatedAt = Now };
            var status = new EfHatchStatus { Name = "to do", SortOrder = 20 };
            db.AddRange(project, status);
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
            };
        }
    }
}
