using System.Text.Json;
using Hatch.Api.Ef;
using Hatch.Api.Services.Auth;
using Hatch.Api.Services.Settings;
using Hatch.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// The upgrade's one step for Hatch: it walks every old issue whose description
/// no writer is named for, reads who wrote it from its history, and either names
/// the writer, moves a key's words to the Specification, or marks the issue left
/// whole (HA-2968). It runs in migrate mode after the migrations, through
/// <see cref="IModuleMigrationStep"/>, and never in serving mode.
///
/// <para>Concurrent runs are not guarded: migrate mode runs once per deploy,
/// ahead of any replica, so there is no second run to guard against. A run that
/// fails keeps the batches it saved, and the next one takes what is left.</para>
/// </summary>
internal sealed class IssueTextSplitStep(
    AppDbContext core, HatchContext db, ISiteSettingsService settings, IOptions<AuthOptions> auth, TimeProvider time)
    : IModuleMigrationStep
{
    public async Task RunAsync(ILogger logger, CancellationToken ct)
    {
        var directory = await IssueTextWriterDirectory.BuildAsync(core, settings, auth, ct);
        await IssueTextSplit.RunAsync(db, directory, time.GetUtcNow(), logger, ct);
        await IssueTextPutBack.RunAsync(db, time.GetUtcNow(), logger, ct);
    }
}

/// <summary>
/// The walk itself, with no DI around it so a test calls it directly.
///
/// <para>It selects the ids of the issues still to read - a description that is
/// not blank, no person named as its writer, and no left-whole mark - and takes
/// them in batches of <see cref="BatchSize"/>, keyed by id. Each batch loads its
/// issues, their <c>redescribed</c> events and their breakdown rows, reads each
/// issue with <see cref="IssueTextHistory"/>, acts on the answer, and saves in
/// one transaction before the next. Every issue it changes stops matching the
/// selection, so a second run reads nothing; an issue filed later names its
/// writer or holds no description, and is never selected.</para>
///
/// <para>It never assigns <see cref="EfHatchIssue.UpdatedAt"/> - nothing hooks
/// a save to do it - and it writes no <c>redescribed</c> or <c>respecified</c>
/// event: one <c>texts_split</c> event, by the board, says what moved. The log
/// names no issue and prints no text.</para>
/// </summary>
internal static class IssueTextSplit
{
    private const int BatchSize = 100;

    internal static async Task RunAsync(
        HatchContext db, IssueTextWriterDirectory directory, DateTimeOffset now, ILogger logger, CancellationToken ct)
    {
        var counts = new Counts();
        long after = 0;
        var batch = 0;

        while (true)
        {
            // Keyed by id rather than re-selected from the top, so an issue that
            // stays selected for any reason is passed once, not forever.
            var ids = await db.Issues.AsNoTracking()
                .Where(i => i.Id > after
                    && !string.IsNullOrWhiteSpace(i.Description)
                    && (i.DescriptionWrittenByKind == null || i.DescriptionWrittenByKind == ActorKind.Key)
                    && i.LeftWholeReason == null)
                .OrderBy(i => i.Id)
                .Select(i => i.Id)
                .Take(BatchSize)
                .ToListAsync(ct);
            if (ids.Count == 0) break;

            batch++;
            try
            {
                await WalkAsync(db, directory, ids, now, counts, ct);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                logger.LogError(
                    e, "Splitting old issue texts failed in batch {Batch}, issue ids {First} to {Last}. The batches before it are saved, and the next migrate-mode start takes the rest.",
                    batch, ids[0], ids[^1]);
                throw;
            }

            db.ChangeTracker.Clear();
            after = ids[^1];
        }

        if (counts.Read == 0)
        {
            logger.LogInformation("Splitting old issue texts: there was nothing to read.");
            return;
        }

        logger.LogInformation(
            "Splitting old issue texts: read {Read}, split {Split}, key's text alone {KeysTextAlone}, named a person {NamedAPerson}, "
            + "left whole for {UnknownWriter} unknown writer, {SharedName} shared name, {PersonAfterSession} person after session, {BrokenHistory} broken history.",
            counts.Read, counts.Split, counts.KeysTextAlone, counts.NamedAPerson,
            counts.UnknownWriter, counts.SharedName, counts.PersonAfterSession, counts.BrokenHistory);
    }

    private static async Task WalkAsync(
        HatchContext db, IssueTextWriterDirectory directory, List<long> ids, DateTimeOffset now, Counts counts, CancellationToken ct)
    {
        var issues = await db.Issues.Where(i => ids.Contains(i.Id)).ToListAsync(ct);

        var events = (await db.IssueEvents.AsNoTracking()
                .Where(e => ids.Contains(e.IssueId) && e.Kind == EfHatchIssueEvent.Redescribed)
                .OrderBy(e => e.At).ThenBy(e => e.Id)
                .Select(e => new { e.IssueId, e.Actor, e.Payload })
                .ToListAsync(ct))
            .ToLookup(e => e.IssueId, e => new RedescribedEvent(e.Actor, e.Payload));

        var rows = await db.IssueBreakdowns.Where(b => ids.Contains(b.IssueId)).ToDictionaryAsync(b => b.IssueId, ct);

        foreach (var issue in issues)
        {
            // The query's idea of blank is the database's; this is the code's. An
            // exotic white space the two disagree on has no words to read.
            if (string.IsNullOrWhiteSpace(issue.Description)) continue;

            counts.Read++;
            var held = new IssueHeldTexts(issue.Description, issue.DescriptionWrittenBy, issue.DescriptionWrittenByKind, issue.CreatedBy);
            rows.TryGetValue(issue.Id, out var row);

            switch (IssueTextHistory.Read(held, events[issue.Id].ToList(), directory))
            {
                case TextWriting.PersonsText person:
                    IssueTextWriters.SetDescription(issue, new IssueTextWriters.Writer(person.Person, ActorKind.Person), issue.Description);
                    counts.NamedAPerson++;
                    break;

                case TextWriting.KeysText keys:
                    Move(db, issue, row, now, keysText: issue.Description, new IssueTextWriters.Writer(keys.Key, ActorKind.Key), kept: null);
                    counts.KeysTextAlone++;
                    break;

                case TextWriting.Split split:
                    Move(
                        db, issue, row, now, keysText: split.KeyText, new IssueTextWriters.Writer(split.Key, ActorKind.Key),
                        kept: new IssueTextWriters.Writer(split.Person, ActorKind.Person), keptText: split.PersonText);
                    counts.Split++;
                    break;

                case TextWriting.PersonAfterSession:
                    issue.LeftWholeReason = LeftWholeReasons.PersonAfterSession;
                    counts.PersonAfterSession++;
                    break;

                case TextWriting.CannotSay cannot:
                    issue.LeftWholeReason = cannot.Reason;
                    issue.LeftWholeName = cannot.Reason is LeftWholeReasons.UnknownWriter or LeftWholeReasons.SharedName ? cannot.Name : null;
                    if (cannot.Reason == LeftWholeReasons.UnknownWriter) counts.UnknownWriter++;
                    else if (cannot.Reason == LeftWholeReasons.SharedName) counts.SharedName++;
                    else counts.BrokenHistory++;
                    break;
            }
        }

        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// A key's words leave the description. Where the Specification is blank it
    /// takes them and names the key; where it is held, it stays with its writer.
    /// The description keeps the person's last text where there is one,
    /// <paramref name="kept"/> naming them, and is empty otherwise. The breakdown
    /// row follows the description, and its mark stays. One event says it all.
    /// </summary>
    private static void Move(
        HatchContext db, EfHatchIssue issue, EfHatchIssueBreakdown? row, DateTimeOffset now,
        string keysText, IssueTextWriters.Writer key, IssueTextWriters.Writer? kept, string keptText = "")
    {
        var from = new Texts(issue.Description, issue.Specification);

        if (string.IsNullOrWhiteSpace(issue.Specification))
        {
            issue.Specification = keysText;
            IssueTextWriters.SetSpecification(issue, key, keysText);
        }

        issue.Description = keptText;
        IssueTextWriters.SetDescription(issue, kept ?? key, keptText);

        if (row is null)
            db.IssueBreakdowns.Add(new EfHatchIssueBreakdown
            {
                Issue = issue,
                Description = keptText,
                Specification = issue.Specification,
            });
        else
            row.Description = keptText;

        var payload = new { from, to = new Texts(issue.Description, issue.Specification) };
        issue.Events.Add(new EfHatchIssueEvent
        {
            Actor = ReflectionCadenceJob.Actor,
            Kind = EfHatchIssueEvent.TextsSplit,
            Payload = JsonSerializer.Serialize(payload, Camel),
            At = now,
        });
    }

    private static readonly JsonSerializerOptions Camel = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    private sealed record Texts(string Description, string Specification);

    private sealed class Counts
    {
        public int Read, Split, KeysTextAlone, NamedAPerson, UnknownWriter, SharedName, PersonAfterSession, BrokenHistory;
    }
}
