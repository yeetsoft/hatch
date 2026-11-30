using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Chat;
using Microsoft.Extensions.Options;

namespace Hatch.Api.Tests.Chat;

/// <summary>
/// The address a progress report message opens (HA-2913): the report view, the scope, the wording and the
/// two instants, written as the page reads its own address. <c>reportSettings.test.ts</c> parses the same
/// text, so the two ends cannot drift apart.
/// </summary>
public class ChatLinksReportTests
{
    /// <summary>What <c>reportSettings.test.ts</c> holds as its fixture, character for character.</summary>
    public const string Fixture =
        "https://hatch.example.test/ambitions?view=report&scope=AER,HA&for=team&from=2026-11-16T00:00:00Z&to=2026-11-29T23:59:59Z";

    private static readonly DateTimeOffset From = new(2026, 11, 16, 0, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset To = new(2026, 11, 29, 23, 59, 59, TimeSpan.Zero);

    private static ChatLinks Links(string? origin = "https://hatch.example.test") =>
        new(Options.Create(new HatchOptions { PublicBaseUrl = origin }));

    [Fact]
    public void TheAddress_IsTheReportView_WithTheScopesCommasAsTheyStand()
    {
        Assert.Equal(Fixture, Links().Report(["AER", "HA"], From, To, "team"));
    }

    [Fact]
    public void ANoScope_LeavesScopeOut()
    {
        Assert.Equal(
            "https://hatch.example.test/ambitions?view=report&for=client&from=2026-11-16T00:00:00Z&to=2026-11-29T23:59:59Z",
            Links().Report([], From, To, "client"));
    }

    [Theory]
    [InlineData("team", "team")]
    [InlineData("client", "client")]
    [InlineData("anything else", "client")]
    [InlineData("", "client")]
    public void TheWording_IsAlwaysWritten_AndAnythingButTeamIsClient(string writtenFor, string expected)
    {
        Assert.Contains($"&for={expected}&", Links().Report(["HA"], From, To, writtenFor));
    }

    [Fact]
    public void TheInstants_AreUtc_WhateverOffsetTheyCameWith()
    {
        var from = new DateTimeOffset(2026, 11, 16, 8, 30, 0, TimeSpan.FromHours(10));
        var to = new DateTimeOffset(2026, 11, 29, 23, 59, 59, TimeSpan.FromHours(-5));

        Assert.EndsWith("&from=2026-11-15T22:30:00Z&to=2026-11-30T04:59:59Z", Links().Report(["HA"], from, to, "team"));
    }

    [Fact]
    public void AKeyWithACharacterAnAddressCannotHold_IsEscaped()
    {
        Assert.Contains("&scope=A%26B,C%20D&", Links().Report(["A&B", "C D"], From, To, "team"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void WithNoPublicAddress_ThereIsNoLink(string? origin)
    {
        Assert.Null(Links(origin).Report(["HA"], From, To, "team"));
    }

    [Fact]
    public void ATrailingSlashOnTheAddress_DoesNotDoubleUp()
    {
        Assert.StartsWith("https://hatch.example.test/ambitions?", Links("https://hatch.example.test/").Report([], From, To, "team"));
    }
}
