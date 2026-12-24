using Hatch.Api.Jobs;
using Hatch.Api.Services.Auth;
using Hatch.Api.Services.Chat;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Quartz;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Once a minute, tells a person back from being away what was decided without them, what landed and what
/// still waits, in one direct message to their oldest confirmed link - see docs/hatch-in-slack.md, "While you
/// are away". <see cref="MeAwayController.PutAway"/> and <see cref="MeAwayController.DeleteAway"/> are the
/// only writers of <see cref="EfHatchPersonAway.Until"/>; this job only reads it and <see cref="EfHatchPersonAway.ReturnToldAt"/>.
/// </summary>
/// <remarks>
/// <para><b>Who is due.</b> Every <see cref="EfHatchPersonAway"/> row whose stretch has ended
/// (<see cref="EfHatchPersonAway.Until"/> at or before now), whose stretch has a start
/// (<see cref="EfHatchPersonAway.SpellStartedAt"/> set - a row from before that column existed is never
/// told), and that has not been told of this stretch yet (<see cref="EfHatchPersonAway.ReturnToldAt"/> null).</para>
///
/// <para><b>Nothing, ever.</b> A spell with nothing to report, or with nobody to send it to, still stamps
/// <see cref="EfHatchPersonAway.ReturnToldAt"/>: the next sweep does not read it again, and no message goes
/// out for it. <see cref="MeAwayController.PutAway"/> clears the stamp on every write, so an extended or a
/// fresh stretch is told again.</para>
///
/// <para>A job has no request, so it reads every project and takes no <c>IgnoreQueryFilters</c> of its own.
/// Each person is told alone, with their own save: a failure for one never stops the rest. Never throws,
/// because Quartz re-fires a job that does.</para>
/// </remarks>
[DisallowConcurrentExecution]
public class AwayReturnJob(
    HatchContext db, TimeProvider time, ChatOutbox outbox, ChatLinks links, ChatLinkRoster roster,
    AwayReturnReader reader, IOptions<AuthOptions> auth, ILogger<AwayReturnJob> logger) : IAppJob
{
    private const string Prefix = "return:";

    public string Name => "AwayReturn";

    public string Group => "Hatch.Api";

    public TimeSpan Interval => TimeSpan.FromMinutes(1);

    /// <summary>The subject a person's return message is remembered under: one per stretch of being away.</summary>
    internal static string SubjectOf(Guid personId, DateTimeOffset until) =>
        $"{Prefix}{personId:N}:{until.ToUnixTimeSeconds()}";

    /// <summary>The person a return message's subject names, or null when it is not one of these.</summary>
    internal static Guid? PersonIdOf(string subject)
    {
        if (!subject.StartsWith(Prefix, StringComparison.Ordinal)) return null;

        var rest = subject.AsSpan(Prefix.Length);
        var colon = rest.IndexOf(':');
        if (colon < 0) return null;

        return Guid.TryParseExact(rest[..colon], "N", out var personId) ? personId : null;
    }

    public Task Execute(IJobExecutionContext context) => RunAsync(context.CancellationToken);

    public async Task RunAsync(CancellationToken ct)
    {
        var now = time.GetUtcNow();

        var due = await db.PersonAways
            .Where(a => a.Until <= now && a.SpellStartedAt != null && a.ReturnToldAt == null)
            .ToListAsync(ct);
        if (due.Count == 0) return;

        foreach (var row in due)
        {
            ct.ThrowIfCancellationRequested();

            try
            {
                await TellAsync(row, now, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception e)
            {
                logger.LogWarning(e, "Telling {PersonId} what happened while they were away failed - the next sweep tries again", row.PersonId);
            }

            db.ChangeTracker.Clear();
        }
    }

    private async Task TellAsync(EfHatchPersonAway row, DateTimeOffset now, CancellationToken ct)
    {
        var owned = await db.ProjectMembers.AsNoTracking()
            .Where(m => m.Role == ProjectMemberRole.Owner && m.PersonId == row.PersonId)
            .Select(m => m.ProjectId).Distinct().ToListAsync(ct);

        var projectIds = new List<int>();
        foreach (var projectId in owned)
            if (await PersonScope.SeesAsync(db, auth, row.PersonId, projectId, ct)) projectIds.Add(projectId);

        var names = await roster.NamesAsync([row.PersonId], ct);
        var read = projectIds.Count == 0 || !names.TryGetValue(row.PersonId, out var name)
            ? new AwayReturnRead([], [], [])
            : await reader.ReadAsync(row.PersonId, name, row.SpellStartedAt!.Value, row.Until, projectIds, ct);

        var somethingToTell = read.Decided.Count > 0 || read.Landed.Count > 0 || read.StillWaits.Count > 0;
        if (somethingToTell && await OldestLinkAsync(row.PersonId, ct) is { } link)
        {
            var subject = SubjectOf(row.PersonId, row.Until);
            var content = AwayReturnContent.Build(links, subject, read);
            await outbox.QueueToLinksAsync(ChatMessageKind.Direct, subject, [link.Id], content, ct);

            foreach (var decided in read.Decided.Where(d => d.Keepable))
                db.AwayReturnDecisions.Add(new EfHatchAwayReturnDecision
                {
                    PersonId = row.PersonId, Subject = subject, QuestionId = decided.QuestionId,
                });
        }

        row.ReturnToldAt = now;
        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// The person's oldest confirmed link, across every workspace they have one in - never a project's own,
    /// since this message is the person's and names no single ticket.
    /// </summary>
    private async Task<EfHatchChatLink?> OldestLinkAsync(Guid personId, CancellationToken ct)
    {
        var workspaces = await db.ChatLinks.AsNoTracking()
            .Where(l => l.PersonId == personId).Select(l => l.WorkspaceId).Distinct().OrderBy(w => w).ToListAsync(ct);

        EfHatchChatLink? chosen = null;
        foreach (var workspaceId in workspaces)
        {
            var candidate = (await roster.ConfirmedAsync(workspaceId, ct))
                .Where(l => l.PersonId == personId)
                .OrderBy(l => l.ConfirmedAt).ThenBy(l => l.Id)
                .FirstOrDefault();
            if (candidate is null) continue;

            if (chosen is null
                || candidate.ConfirmedAt < chosen.ConfirmedAt
                || (candidate.ConfirmedAt == chosen.ConfirmedAt && candidate.Id < chosen.Id))
                chosen = candidate;
        }

        return chosen;
    }
}
