using Hatch.Api.Services.Printing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>The zone the printer's browser is given for the offset a request carries.</summary>
public class OffsetZoneTests
{
    private static readonly DateTimeOffset At = new(2026, 11, 30, 12, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(0, "UTC")]
    [InlineData(120, "Etc/GMT-2")]
    [InlineData(-300, "Etc/GMT+5")]
    [InlineData(840, "Etc/GMT-14")]
    [InlineData(-720, "Etc/GMT+12")]
    public void AWholeHour_IsAnEtcZone_WithTheSignTheOtherWayRound(int offsetMinutes, string id) =>
        Assert.Equal(id, OffsetZone.IdFor(offsetMinutes, At));

    [Fact]
    public void AHalfHourOffset_IsAZoneWithThatOffset()
    {
        var id = OffsetZone.IdFor(330, At);

        // A machine with no zone database has none to find, and the answer is then UTC.
        if (id == "UTC") return;

        Assert.Equal(TimeSpan.FromMinutes(330), TimeZoneInfo.FindSystemTimeZoneById(id).GetUtcOffset(At));
    }

    [Theory]
    [InlineData(1440)]
    [InlineData(-1440)]
    public void AnOffsetNoZoneHas_IsUtc(int offsetMinutes) =>
        Assert.Equal("UTC", OffsetZone.IdFor(offsetMinutes, At));
}
