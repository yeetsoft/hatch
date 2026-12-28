using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Hatch.Api.Services.Auth;
using Hatch.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// The rules for a number on an area, and the one write a single post and a batch both use.
/// </summary>
/// <remarks>
/// The ten names a project may hold are a rule over many rows, which no index can hold. The
/// write locks the project's row first and reads everything it decides on afterwards, so two
/// writes to one project take turns. The lock is <c>FOR NO KEY UPDATE</c>: a row that only
/// points at the project can still be added while it is held.
/// </remarks>
internal static partial class AreaNumberWrites
{
    /// <summary>The most numbers one batch holds.</summary>
    internal const int MaxBatch = 1000;

    private const int MaxDigitsBeforePoint = 15;
    private const int MaxDigitsAfterPoint = 4;
    private const string DayFormat = "yyyy-MM-dd";

    /// <summary>What a day that does not read as one is refused with.</summary>
    internal const string NotADay = "a day is written YYYY-MM-DD";

    /// <summary>Reads a day written <c>YYYY-MM-DD</c>, the one way a number's day is written.</summary>
    internal static bool TryReadDay(string? text, out DateOnly day) =>
        DateOnly.TryParseExact(text, DayFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out day);

    [GeneratedRegex(@"\A[a-z][a-z0-9-]{0,39}\z")]
    private static partial Regex NamePattern();

    /// <summary>A number that has passed every rule of its own, ready to write.</summary>
    internal readonly record struct Number(long AreaId, string Name, DateOnly Day, decimal Value);

    // ---- the rules ----

    /// <summary>The first thing wrong with the name, the day or the value, in that order; null where all three are good.</summary>
    internal static string? Check(string? name, string? day, JsonElement value, TimeProvider time, out (DateOnly Day, decimal Value) read)
    {
        read = default;

        if (name is null || !NamePattern().IsMatch(name))
            return $"a name is 1 to {EfHatchAreaNumber.MaxNameLength} lower-case letters, digits and hyphens, and starts with a letter";

        if (!TryReadDay(day, out var date))
            return NotADay;

        var today = DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime);
        var latest = today.AddDays(1);
        var first = today.AddDays(-EfHatchAreaNumber.KeepDays);
        if (date > latest) return $"a day is no later than tomorrow in UTC, {Written(latest)}";
        if (date < first) return $"a day is no earlier than {Written(first)}, the first day Hatch keeps";

        if (CheckValue(value, out var number) is { } bad) return bad;

        read = (date, number);
        return null;
    }

    private static string Written(DateOnly day) => day.ToString(DayFormat, CultureInfo.InvariantCulture);

    /// <summary>
    /// Counts the digits in the number as it was written, exponent and all. A <c>decimal</c>
    /// rounds what it cannot hold, which would let a long tail of digits through unrefused.
    /// </summary>
    private static string? CheckValue(JsonElement value, out decimal number)
    {
        number = 0;
        if (value.ValueKind != JsonValueKind.Number) return "a value is a number";

        var text = value.GetRawText().AsSpan();
        var negative = text[0] == '-';
        if (negative) text = text[1..];

        long exponent = 0;
        if (text.IndexOfAny('e', 'E') is var e and >= 0)
        {
            var power = text[(e + 1)..];
            // A power past an int's range is as far past either limit as one at its edge.
            exponent = int.TryParse(power, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var parsed)
                ? parsed
                : power[0] == '-' ? int.MinValue : int.MaxValue;
            text = text[..e];
        }

        var digits = text.ToString();
        if (digits.IndexOf('.') is var point and >= 0)
        {
            exponent -= digits.Length - point - 1;
            digits = digits.Remove(point, 1);
        }

        // Zeros at either end say nothing about the size or the precision.
        digits = digits.TrimStart('0');
        var significant = digits.TrimEnd('0');
        exponent += digits.Length - significant.Length;
        if (significant.Length == 0) return null;

        if (significant.Length + exponent > MaxDigitsBeforePoint)
            return $"a value has at most {MaxDigitsBeforePoint} digits before the point";
        if (-exponent > MaxDigitsAfterPoint)
            return $"a value has at most {MaxDigitsAfterPoint} digits after the point";

        number = decimal.Parse($"{(negative ? "-" : "")}{significant}E{exponent}", NumberStyles.Float, CultureInfo.InvariantCulture);
        return null;
    }

    /// <summary>
    /// Reads a batch against the project's areas. Each entry reports its first failure: area,
    /// name, day, value. Entries that pass are then held to one for each area, name and day.
    /// </summary>
    internal static async Task<(List<AreaNumberRefusalDto> Refused, List<Number> Numbers)> ReadBatchAsync(
        HatchContext db, TimeProvider time, int projectId, IReadOnlyList<AreaNumberEntry?> entries, CancellationToken ct)
    {
        var areas = await db.Areas.AsNoTracking().Where(a => a.ProjectId == projectId)
            .Select(a => new { a.Id, a.Name }).ToListAsync(ct);
        var ids = areas.Select(a => a.Id).ToHashSet();
        var byName = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        foreach (var area in areas) byName.TryAdd(area.Name, area.Id);

        var refused = new List<AreaNumberRefusalDto>();
        var numbers = new List<Number>();
        var firstAt = new Dictionary<(long, string, DateOnly), int>();
        var firstRefused = new HashSet<int>();

        for (var i = 0; i < entries.Count; i++)
        {
            var position = i + 1;
            var entry = entries[i];
            long areaId = 0;
            string? bad = null;

            if (entry is null || entry.AreaId is null == (entry.Area is null))
                bad = "an entry names its area by areaId or by area, one of the two";
            else if (entry.AreaId is { } id)
            {
                if (ids.Contains(id)) areaId = id;
                else bad = $"area {id} is not an area of this project";
            }
            else if (!byName.TryGetValue(entry.Area!.Trim(), out areaId))
                bad = $"this project has no area named \"{entry.Area}\"";

            (DateOnly Day, decimal Value) read = default;
            bad ??= Check(entry!.Name, entry.Day, entry.Value, time, out read);

            if (bad is not null)
            {
                refused.Add(new(position, bad));
                continue;
            }

            var key = (areaId, entry!.Name!, read.Day);
            if (firstAt.TryGetValue(key, out var earlier))
            {
                var sentence = $"positions {earlier} and {position} name the same area, name and day";
                if (firstRefused.Add(earlier)) refused.Add(new(earlier, sentence));
                refused.Add(new(position, sentence));
                continue;
            }

            firstAt[key] = position;
            numbers.Add(new(areaId, entry.Name!, read.Day, read.Value));
        }

        return (refused.OrderBy(r => r.Position).ToList(), numbers);
    }

    // ---- the write ----

    /// <summary>
    /// Adds or replaces the numbers, all of one project, in one transaction. Refuses with a
    /// sentence, writing nothing, where they would take the project past its names.
    /// </summary>
    internal static async Task<(string? Refusal, AreaNumberBatchDto Written)> WriteAsync(
        HatchContext db, ICallerIdentity caller, TimeProvider time, int projectId, IReadOnlyList<Number> numbers, CancellationToken ct)
    {
        var actor = await caller.ActorNameAsync(ct);

        await using var transaction = db.Database.IsRelational() ? await db.Database.BeginTransactionAsync(ct) : null;

        if (db.Database.IsNpgsql())
        {
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT 1 FROM hatch.\"Projects\" WHERE \"Id\" = {projectId} FOR NO KEY UPDATE", ct);
        }

        // Nothing above reads what is decided on below: the lock comes first.
        var held = await db.AreaNumbers.AsNoTracking().Where(n => n.ProjectId == projectId)
            .Select(n => n.Name).Distinct().ToListAsync(ct);
        var adding = numbers.Select(n => n.Name).Distinct().Except(held).ToList();
        if (adding.Count > 0 && held.Count + adding.Count > EfHatchAreaNumber.MaxNames)
        {
            var holds = held.Count == 0 ? "none" : string.Join(", ", held.Order(StringComparer.Ordinal));
            return ($"a project holds at most {EfHatchAreaNumber.MaxNames} names: this one holds {holds}, "
                + $"and this would add {string.Join(", ", adding.Order(StringComparer.Ordinal))}; "
                + "remove one with DELETE /api/projects/{id}/numbers/{name}", new(0, 0));
        }

        var areaIds = numbers.Select(n => n.AreaId).Distinct().ToList();
        var names = numbers.Select(n => n.Name).Distinct().ToList();
        var days = numbers.Select(n => n.Day).Distinct().ToList();
        var rows = (await db.AreaNumbers
                .Where(n => areaIds.Contains(n.AreaId) && names.Contains(n.Name) && days.Contains(n.Day))
                .ToListAsync(ct))
            .ToDictionary(n => (n.AreaId, n.Name, n.Day));

        var now = time.GetUtcNow();
        var added = 0;
        foreach (var number in numbers)
        {
            if (rows.TryGetValue((number.AreaId, number.Name, number.Day), out var row))
            {
                row.Value = number.Value;
                row.PostedBy = actor;
                row.PostedAt = now;
                continue;
            }

            db.AreaNumbers.Add(new EfHatchAreaNumber
            {
                ProjectId = projectId,
                AreaId = number.AreaId,
                Name = number.Name,
                Day = number.Day,
                Value = number.Value,
                PostedBy = actor,
                PostedAt = now,
            });
            added++;
        }

        await db.SaveChangesAsync(ct);
        if (transaction is not null) await transaction.CommitAsync(ct);

        return (null, new(added, numbers.Count - added));
    }

    /// <summary>
    /// Removes every value of the name in the project, in one transaction, and writes one
    /// <see cref="EfHatchProjectEvent.NumbersRemoved"/> where any went. Takes the lock a write takes, so it
    /// takes its turn with the writes.
    /// </summary>
    internal static async Task<int> RemoveAsync(
        HatchContext db, ICallerIdentity caller, TimeProvider time, int projectId, string name, CancellationToken ct)
    {
        var actor = await caller.ActorNameAsync(ct);

        await using var transaction = db.Database.IsRelational() ? await db.Database.BeginTransactionAsync(ct) : null;

        if (db.Database.IsNpgsql())
        {
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT 1 FROM hatch.\"Projects\" WHERE \"Id\" = {projectId} FOR NO KEY UPDATE", ct);
        }

        var removed = await DeleteAsync(db, db.AreaNumbers.Where(n => n.ProjectId == projectId && n.Name == name), ct);
        if (removed == 0) return 0;

        db.ProjectEvents.Add(new EfHatchProjectEvent
        {
            ProjectId = projectId,
            Actor = actor,
            Kind = EfHatchProjectEvent.NumbersRemoved,
            Payload = JsonSerializer.Serialize(new { name, removed }),
            At = time.GetUtcNow(),
        });
        await db.SaveChangesAsync(ct);
        if (transaction is not null) await transaction.CommitAsync(ct);

        return removed;
    }

    /// <summary>
    /// Deletes the rows and answers how many went. In the database where there is one, since a name can hold
    /// areas times 400 rows; loaded and removed on the in-memory provider, which cannot run a bulk delete.
    /// </summary>
    internal static async Task<int> DeleteAsync(HatchContext db, IQueryable<EfHatchAreaNumber> rows, CancellationToken ct)
    {
        if (db.Database.IsRelational()) return await rows.ExecuteDeleteAsync(ct);

        var found = await rows.ToListAsync(ct);
        db.AreaNumbers.RemoveRange(found);
        await db.SaveChangesAsync(ct);
        return found.Count;
    }

    // Dividing by one at full scale drops the zeros the column pads with, so 412 reads back as 412, not 412.0000.
    internal static decimal Plain(decimal value) => value / 1.000000000000000000000000000000m;

    internal static AreaNumberDto Map(EfHatchAreaNumber n) =>
        new(n.AreaId, n.Name, n.Day, Plain(n.Value), n.PostedBy, n.PostedAt);
}
