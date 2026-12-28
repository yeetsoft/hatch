using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Chat;
using Microsoft.Extensions.Options;

namespace Hatch.Api.Tests.Chat;

/// <summary>
/// The address a readiness message opens (HA-3841): the page, one project's key as its scope and the
/// instant its movement is read from, written as the page reads its own address. <c>readinessSince.ts</c>
/// takes the same <c>since</c>, so the two ends cannot drift apart.
/// </summary>
public class ChatLinksReadinessTests
{
    /// <summary>What a link for project HA, read from the 7th of December, comes to, character for character.</summary>
    public const string Fixture = "https://hatch.example.test/readiness?scope=HA&since=2026-12-07T00:00:00Z";

    private static readonly DateTimeOffset Since = new(2026, 12, 7, 0, 0, 0, TimeSpan.Zero);

    private static ChatLinks Links(string? origin = "https://hatch.example.test") =>
        new(Options.Create(new HatchOptions { PublicBaseUrl = origin }));

    [Fact]
    public void TheAddress_IsTheReadinessPage_ScopedToTheProject_FromTheInstant()
    {
        Assert.Equal(Fixture, Links().Readiness("HA", Since));
    }

    [Fact]
    public void TheInstant_IsUtc_WhateverOffsetItCameWith()
    {
        var since = new DateTimeOffset(2026, 12, 7, 9, 30, 0, TimeSpan.FromHours(10));

        Assert.EndsWith("&since=2026-12-06T23:30:00Z", Links().Readiness("HA", since));
    }

    [Fact]
    public void TheInstant_IsOneTheReadinessPageReadsBack()
    {
        // readinessSince.ts takes a since only as an instant with a time and a Z or an offset.
        var address = Links().Readiness("HA", Since)!;
        var since = address[(address.IndexOf("since=", StringComparison.Ordinal) + "since=".Length)..];

        Assert.Matches(@"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}Z$", since);
    }

    [Fact]
    public void AKeyWithACharacterAnAddressCannotHold_IsEscaped()
    {
        Assert.Contains("?scope=A%26B%20C&", Links().Readiness("A&B C", Since));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void WithNoPublicAddress_ThereIsNoLink(string? origin)
    {
        Assert.Null(Links(origin).Readiness("HA", Since));
    }

    [Fact]
    public void ATrailingSlashOnTheAddress_DoesNotDoubleUp()
    {
        Assert.StartsWith("https://hatch.example.test/readiness?", Links("https://hatch.example.test/").Readiness("HA", Since));
    }
}
