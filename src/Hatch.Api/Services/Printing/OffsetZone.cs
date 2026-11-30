using System.Globalization;

namespace Hatch.Api.Services.Printing;

/// <summary>
/// An IANA zone for an offset from UTC. A request carries minutes east of UTC and
/// no zone, while the printer's browser draws the masthead and the day words in a
/// zone of its own, and the two must agree.
/// </summary>
public static class OffsetZone
{
    /// <summary>
    /// A zone whose offset at <paramref name="at"/> is <paramref name="offsetMinutes"/>: <c>UTC</c> for
    /// none, an <c>Etc/GMT</c> zone for a whole hour (its sign is the other way round, so +2 is
    /// <c>Etc/GMT-2</c>), otherwise the first zone the system knows with that offset, preferring one
    /// with no daylight saving. <c>UTC</c> where no zone has it.
    /// </summary>
    public static string IdFor(int offsetMinutes, DateTimeOffset at)
    {
        if (offsetMinutes == 0) return "UTC";

        // Etc/GMT-14 to Etc/GMT+12 are the zones that exist.
        if (offsetMinutes % 60 == 0 && offsetMinutes / 60 is >= -12 and <= 14)
        {
            var hours = offsetMinutes / 60;
            return string.Create(CultureInfo.InvariantCulture, $"Etc/GMT{(hours > 0 ? "-" : "+")}{Math.Abs(hours)}");
        }

        var offset = TimeSpan.FromMinutes(offsetMinutes);

        return TimeZoneInfo.GetSystemTimeZones()
            .Where(z => z.GetUtcOffset(at) == offset)
            .OrderBy(z => z.SupportsDaylightSavingTime)
            .ThenBy(z => z.Id, StringComparer.Ordinal)
            .Select(Iana)
            .FirstOrDefault(id => id is not null) ?? "UTC";
    }

    /// <summary>The zone's IANA name, which is its id off Windows; null where Windows has none for it.</summary>
    private static string? Iana(TimeZoneInfo zone)
    {
        if (zone.Id.Contains('/')) return zone.Id;

        return TimeZoneInfo.TryConvertWindowsIdToIanaId(zone.Id, out var iana) ? iana : null;
    }
}
