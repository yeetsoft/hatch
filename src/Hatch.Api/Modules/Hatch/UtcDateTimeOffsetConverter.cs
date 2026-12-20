using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Writes every <see cref="DateTimeOffset"/> at offset zero. Npgsql refuses to
/// write any other offset to <c>timestamp with time zone</c> and throws, so a
/// runner heartbeat carrying a local time would fail on every beat. The instant
/// is unchanged; only the offset it is written at. The provider type stays
/// <see cref="DateTimeOffset"/>, so the column and the migration snapshot do not
/// change.
/// </summary>
public sealed class UtcDateTimeOffsetConverter()
    : ValueConverter<DateTimeOffset, DateTimeOffset>(to => to.ToUniversalTime(), from => from);
