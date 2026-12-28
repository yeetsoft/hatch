using System.Text.Json;
using Hatch.Contracts;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Hatch.Api.Modules.Hatch;

/// <summary>The proposal a ladder write came from, and who wrote it, for the change's event.</summary>
public sealed record LadderProposalRef(long Id, string Author);

/// <summary>
/// The one way a project's ladder is read from its row and written to it, so an owner's write and a
/// proposal's approval store the same text and leave the same event.
/// </summary>
public static class LadderWrites
{
    /// <summary>The refusal for a write made from a version that is no longer current.</summary>
    public const string Stale = "the ladder has changed since it was read - reload";

    /// <summary>The row's text and the event's payload: camelCase, as <see cref="LadderFile"/> spells the fields.</summary>
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>
    /// The ladder a write or a proposal carries: as <c>stages</c> and <c>levels</c> or as <c>yaml</c>, never both and
    /// never neither. <c>Problem</c> is the sentence for a 400 where it is not one or the other, or the YAML does not parse.
    /// </summary>
    public static (LadderDto? Ladder, string? Problem) FromBody(
        Dictionary<string, string>? stages, Dictionary<string, LadderLevelDto>? levels, string? yaml)
    {
        var asFields = stages is not null || levels is not null;
        if (asFields == (yaml is not null))
            return (null, "a ladder is written as \"stages\" and \"levels\" or as \"yaml\" - send one of the two");

        return yaml is { } text ? LadderFile.Parse(text) : (new LadderDto(stages ?? [], levels ?? []), null);
    }

    private sealed record Change(LadderDto? Before, LadderDto? After, int Version, long? ProposalId, string? ProposalAuthor);

    /// <summary>The ladder a row holds, normalised. No row and a cleared one both read as an empty ladder.</summary>
    public static LadderDto Read(EfHatchProjectLadder? row) =>
        LadderDto.Normalise(new LadderDto(
            row is null ? [] : JsonSerializer.Deserialize<Dictionary<string, string>>(row.Stages, Json)!,
            row is null ? [] : JsonSerializer.Deserialize<Dictionary<string, LadderLevelDto>>(row.Levels, Json)!));

    /// <summary>A <see cref="EfHatchProjectEvent.LadderChanged"/> row as the history answers it.</summary>
    public static LadderHistoryEntryDto ReadEntry(EfHatchProjectEvent e)
    {
        var change = JsonSerializer.Deserialize<Change>(e.Payload!, Json)!;
        return new LadderHistoryEntryDto(
            e.Id, e.Actor, e.At, change.Version, change.Before, change.After, change.ProposalId, change.ProposalAuthor);
    }

    /// <summary>
    /// Makes <paramref name="ladder"/> the project's ladder, where the one held is still at version
    /// <paramref name="basedOn"/> (0 for none), and saves the row and its one event together. A ladder
    /// equal to the one held writes nothing. An empty one clears the ladder but keeps the row, so
    /// <see cref="EfHatchProjectLadder.Version"/> goes on rising and anything written from an older one is out of date.
    /// The caller has already checked <paramref name="ladder"/> with <see cref="LadderChecks.Check"/>.
    /// </summary>
    /// <returns>False where the ladder is no longer at <paramref name="basedOn"/>, and nothing was saved.</returns>
    public static async Task<bool> WriteAsync(
        HatchContext db, EfHatchProject project, LadderDto ladder, int basedOn, string actor, DateTimeOffset now,
        LadderProposalRef? proposal, CancellationToken ct)
    {
        var row = await db.ProjectLadders.FirstOrDefaultAsync(l => l.ProjectId == project.Id, ct);

        // Asked of the very row that is saved, so no write can slip between this and the save: from here the
        // version's concurrency token holds.
        if ((row?.Version ?? 0) != basedOn) return false;

        var before = Read(row);
        var after = LadderDto.Normalise(ladder);
        if (before.Equals(after)) return true;

        var stages = JsonSerializer.Serialize(after.Stages, Json);
        var levels = JsonSerializer.Serialize(after.Levels, Json);
        var version = (row?.Version ?? 0) + 1;

        if (row is null)
        {
            db.ProjectLadders.Add(new EfHatchProjectLadder
            {
                ProjectId = project.Id,
                Stages = stages,
                Levels = levels,
                Version = version,
                UpdatedAt = now,
                UpdatedBy = actor,
            });
        }
        else
        {
            row.Stages = stages;
            row.Levels = levels;
            row.Version = version;
            row.UpdatedAt = now;
            row.UpdatedBy = actor;
        }

        db.ProjectEvents.Add(new EfHatchProjectEvent
        {
            ProjectId = project.Id,
            Actor = actor,
            Kind = EfHatchProjectEvent.LadderChanged,
            Payload = JsonSerializer.Serialize(
                new Change(
                    LadderDto.IsEmpty(before) ? null : before, LadderDto.IsEmpty(after) ? null : after,
                    version, proposal?.Id, proposal?.Author),
                Json),
            At = now,
        });

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException e) when (
            e is DbUpdateConcurrencyException
            || e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Another write moved the version, or made the first row, between the read and the save.
            return false;
        }

        return true;
    }
}
