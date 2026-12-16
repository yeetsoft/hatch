using Hatch.Api.Modules.Hatch;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using System.Text.Json;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// What the board writes when it closes a ticket after its pull request merges, for a case to seed.
/// A plain <c>/move</c> reads as a person closing the ticket, and a look-back on a ticket a person
/// closed is not owed (HA-3300), so a case that needs a look-back on the Ballot marks the close as the board's.
/// </summary>
internal static class BoardClose
{
    /// <summary>A newer <c>status_changed</c> into the same column, with the extra key a person's move never carries.</summary>
    public static async Task MarkAsync(IServiceProvider services, string key)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<HatchContext>();
        Assert.True(IssueKey.TryParse(key, out var projectKey, out var number));
        var issue = await db.Issues.WithKey(projectKey, number).SingleAsync();
        var last = await db.IssueEvents
            .Where(e => e.IssueId == issue.Id && e.Kind == EfHatchIssueEvent.StatusChanged)
            .OrderByDescending(e => e.At).ThenByDescending(e => e.Id)
            .FirstAsync();

        var payload = JsonSerializer.Deserialize<Dictionary<string, object?>>(last.Payload!)!;
        payload["merged"] = true;
        db.IssueEvents.Add(new EfHatchIssueEvent
        {
            IssueId = issue.Id, Actor = "the-loop", Kind = EfHatchIssueEvent.StatusChanged,
            At = last.At.AddSeconds(1), Payload = JsonSerializer.Serialize(payload),
        });
        await db.SaveChangesAsync();
    }
}
