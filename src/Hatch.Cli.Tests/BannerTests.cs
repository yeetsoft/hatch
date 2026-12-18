namespace Hatch.Cli.Tests;

/// <summary>
/// The eggs: what wraps one increment in the log, pure of any terminal.
/// </summary>
public sealed class BannerTests
{
    private static IncrementReport Report(
        string key = "AER-1", string from = "In Progress", string to = "In Review", string ended = "In Review",
        bool moved = false, bool resolved = false, bool fixPushed = false, bool stalled = false,
        bool lostLease = false, bool interrupted = false, bool preempted = false, int exitCode = 0, string? flag = null,
        long? totalTokens = 1234, decimal? cost = 1.5m, int? turns = 12,
        int? requests = 7, long? peakContextTokens = 50_000,
        DateTimeOffset? started = null, DateTimeOffset? ended2 = null) => new()
    {
        Key = key,
        From = from,
        To = to,
        Ended = ended,
        Moved = moved,
        Resolved = resolved,
        FixPushed = fixPushed,
        Stalled = stalled,
        LostLease = lostLease,
        Interrupted = interrupted,
        Preempted = preempted,
        PreemptedKey = preempted ? "AER-9" : null,
        PreemptedTitle = preempted ? "Trunk is down" : null,
        ExitCode = exitCode,
        Flag = flag,
        TotalTokens = totalTokens,
        Requests = requests,
        PeakContextTokens = peakContextTokens,
        Cost = cost,
        Turns = turns,
        StartedAt = started ?? DateTimeOffset.UnixEpoch,
        EndedAt = ended2 ?? DateTimeOffset.UnixEpoch.AddSeconds(272),
    };

    // ---- Opening ----

    [Fact]
    public void AnOrdinaryMove_NamesTheTicketTheModelAndTheRunner()
    {
        var work = Fixtures.Work("AER-1", from: "In Progress", to: "In Review");
        var report = Report();

        var lines = Banner.Opening(report, work, "opus", "high", "Chrissy", 3, conflict: null, build: null);

        Assert.Equal("🥚🥚🥚🥚🥚 STARTING WORK ON AER-1", lines[0]);
        Assert.Contains(lines, l => l.Contains("[task]", StringComparison.Ordinal));
        Assert.Contains(lines, l => l.Contains("In Progress -> In Review", StringComparison.Ordinal));
        Assert.Contains(lines, l => l.Contains("opus, effort high", StringComparison.Ordinal));
        Assert.Contains(lines, l => l.Contains("Chrissy, increment 3 of the night", StringComparison.Ordinal));
    }

    [Fact]
    public void AConflictIncrement_NamesTheTrunkInsteadOfAColumn()
    {
        var work = Fixtures.Work("AER-1", kind: WorkKinds.Conflicts);
        var report = Report();
        report.ConflictTrunk = "main";
        var conflict = new ConflictRun(new Rechecked([], false, true), _ => throw new NotSupportedException());

        var lines = Banner.Opening(report, work, "opus", "high", "Chrissy", 1, conflict, build: null);

        Assert.Contains(lines, l => l.Contains("resolving conflicts with main", StringComparison.Ordinal));
    }

    [Fact]
    public void AnOverriddenModel_SaysTheIssueChoseIt()
    {
        var issue = Fixtures.Issue("AER-1", modelOverride: "opus");
        var work = Fixtures.Work("AER-1", issue: issue,
            modelChoice: new WorkModelChoiceDto(ModelSources.Override, ModelSources.Row, "sonnet", "high"));
        var report = Report();

        var lines = Banner.Opening(report, work, "opus", "high", "Chrissy", 1, conflict: null, build: null);

        Assert.Contains(lines, l => l.Contains("model from AER-1, not the playbook", StringComparison.Ordinal));
    }

    // ---- Closing: the glyph ----

    [Fact]
    public void AMove_ClosesWithAChick()
    {
        var lines = Banner.Closing(Report(moved: true));
        Assert.StartsWith("🐣🐣🐣🐣🐣 STOPPING WORK ON AER-1", lines[0], StringComparison.Ordinal);
        Assert.Contains(lines, l => l.Contains("Moved from In Progress to In Review", StringComparison.Ordinal));
    }

    [Fact]
    public void AResolvedConflict_ClosesWithAChick()
    {
        var report = Report(resolved: true);
        report.ConflictTrunk = "main";

        var lines = Banner.Closing(report);

        Assert.StartsWith("🐣🐣🐣🐣🐣 STOPPING WORK ON AER-1", lines[0], StringComparison.Ordinal);
        Assert.Contains(lines, l => l.Contains("conflicts with main resolved", StringComparison.Ordinal));
    }

    /// <summary>HA-224: a clamp that fired on an unmoved ticket still closes with the success glyph.</summary>
    [Fact]
    public void AClampedTicket_ClosesWithAChick()
    {
        var report = Report();
        report.ClampedAtTokens = 820_000;

        var lines = Banner.Closing(report);

        Assert.StartsWith("🐣🐣🐣🐣🐣 STOPPING WORK ON AER-1", lines[0], StringComparison.Ordinal);
    }

    [Fact]
    public void AStall_ClosesWithAnEgg()
    {
        var lines = Banner.Closing(Report(stalled: true, flag: "flagged"));
        Assert.StartsWith("🥚🥚🥚🥚🥚 STOPPING WORK ON AER-1", lines[0], StringComparison.Ordinal);
        Assert.Contains(lines, l => l.Contains("still in \"In Review\", flagged", StringComparison.Ordinal));
    }

    [Fact]
    public void ANonZeroExit_ClosesWithAPanEvenThoughItMoved()
    {
        // The error glyph outranks the rest - a session that exited badly said
        // nothing trustworthy about whether the board moved.
        var lines = Banner.Closing(Report(moved: true, exitCode: 1));
        Assert.StartsWith("🍳🍳🍳🍳🍳 STOPPING WORK ON AER-1", lines[0], StringComparison.Ordinal);
    }

    [Fact]
    public void ALostLease_ClosesWithAPan()
    {
        var lines = Banner.Closing(Report(lostLease: true));
        Assert.StartsWith("🍳🍳🍳🍳🍳 STOPPING WORK ON AER-1", lines[0], StringComparison.Ordinal);
    }

    /// <summary>HA-169: a preemption is its own glyph, not the error pan.</summary>
    [Fact]
    public void APreemption_ClosesWithASiren()
    {
        var lines = Banner.Closing(Report(preempted: true, exitCode: 143));
        Assert.StartsWith("🚨🚨🚨🚨🚨 STOPPING WORK ON AER-1", lines[0], StringComparison.Ordinal);
    }

    [Fact]
    public void AnInterruptedIncrement_ClosesWithAPan()
    {
        var lines = Banner.Closing(Report(interrupted: true, flag: "interrupted - nothing further could be read or written"));
        Assert.StartsWith("🍳🍳🍳🍳🍳 STOPPING WORK ON AER-1", lines[0], StringComparison.Ordinal);
    }

    // ---- Closing: what it took ----

    [Fact]
    public void TheTookLine_NamesTheWallClockTheTokensTheCostAndTheTurns()
    {
        var lines = Banner.Closing(Report(moved: true, totalTokens: 128_000, cost: 1.5m, turns: 42,
            started: DateTimeOffset.UnixEpoch, ended2: DateTimeOffset.UnixEpoch.AddSeconds(272),
            requests: 57, peakContextTokens: 183_000));

        Assert.Contains(
            lines,
            l => l.Contains(
                "Took 4m32s, 128k tokens, 57 requests, 183k peak context, $1.5, 42 turns", StringComparison.Ordinal));
    }

    [Fact]
    public void AFigureThatNeverArrived_ReadsNotReportedAndNeverZero()
    {
        var lines = Banner.Closing(Report(
            moved: true, totalTokens: null, cost: null, turns: null, requests: null, peakContextTokens: null));

        var took = Assert.Single(lines, l => l.Contains("Took", StringComparison.Ordinal));
        Assert.Contains("tokens not reported", took, StringComparison.Ordinal);
        Assert.Contains("requests not reported", took, StringComparison.Ordinal);
        Assert.Contains("peak context not reported", took, StringComparison.Ordinal);
        Assert.Contains("cost not reported", took, StringComparison.Ordinal);
        Assert.Contains("turns not reported", took, StringComparison.Ordinal);
        Assert.DoesNotContain("0 tokens", took, StringComparison.Ordinal);
    }

    [Fact]
    public void TokensWithNoPrice_ReadUnpricedAndNeverZeroOrNotReported()
    {
        var lines = Banner.Closing(Report(moved: true, totalTokens: 128_000, cost: null));

        var took = Assert.Single(lines, l => l.Contains("Took", StringComparison.Ordinal));
        Assert.Contains("128k tokens", took, StringComparison.Ordinal);
        Assert.Contains("unpriced", took, StringComparison.Ordinal);
        Assert.DoesNotContain("cost not reported", took, StringComparison.Ordinal);
        Assert.DoesNotContain("$0", took, StringComparison.Ordinal);
    }

    [Fact]
    public void AUsageLine_IsAddedOnlyWhereThereIsOne()
    {
        var withUsage = Banner.Closing(Report(moved: true), usageLine: "session 42% (reset in 3h)");
        Assert.Contains(withUsage, l => l.Contains("session 42%", StringComparison.Ordinal));

        var without = Banner.Closing(Report(moved: true));
        Assert.DoesNotContain(without, l => l.Contains("session 42%", StringComparison.Ordinal));
    }

    // ---- MergeBlocked (HA-2344) ----

    [Fact]
    public void MergeBlocked_HasAGlyphRowAboveAndBelow()
    {
        var lines = Banner.MergeBlocked(new MergeBlock(OwnMarker: false, Why: null, Uncommitted: 0), "/checkout", color: false);

        Assert.Equal("🟠🟠🟠🟠🟠", lines[0]);
        Assert.Equal("🟠🟠🟠🟠🟠", lines[^1]);
        Assert.True(lines.Count > 2);
    }

    [Fact]
    public void MergeBlocked_NamesTheCheckoutAndSomebodysMergeAndTheDiscardCount()
    {
        var lines = Banner.MergeBlocked(new MergeBlock(OwnMarker: false, Why: null, Uncommitted: 3), "/some/checkout", color: false);

        Assert.Contains(lines, l => l.Contains("/some/checkout", StringComparison.Ordinal));
        Assert.Contains(lines, l => l.Contains("hatch did not start it", StringComparison.Ordinal));
        Assert.Contains(lines, l => l.Contains("discard 3 uncommitted file(s)", StringComparison.Ordinal));
        Assert.Contains(lines, l => l.Contains("press a to abort it and carry on - nothing in 30 seconds ends the run", StringComparison.Ordinal));
        Assert.DoesNotContain(lines, l => l.Contains("git said", StringComparison.Ordinal));
    }

    [Fact]
    public void MergeBlocked_NamesTheLoopsOwnMergeDifferentlyAndQuotesGit()
    {
        var lines = Banner.MergeBlocked(
            new MergeBlock(OwnMarker: true, Why: "fatal: no merge to abort", Uncommitted: 0), "/checkout", color: false);

        Assert.Contains(lines, l => l.Contains("the loop started it", StringComparison.Ordinal));
        Assert.Contains(lines, l => l.Contains("git said: fatal: no merge to abort", StringComparison.Ordinal));
    }

    [Fact]
    public void MergeBlocked_InColour_Is256ColourIndex208()
    {
        var lines = Banner.MergeBlocked(new MergeBlock(OwnMarker: false, Why: null, Uncommitted: 0), "/checkout", color: true);

        Assert.All(lines, l => Assert.StartsWith("\x1b[38;5;208m", l, StringComparison.Ordinal));
        Assert.All(lines, l => Assert.EndsWith("\x1b[0m", l, StringComparison.Ordinal));
    }

    [Fact]
    public void MergeBlocked_NoColour_HasNoEscapeCodes()
    {
        var lines = Banner.MergeBlocked(new MergeBlock(OwnMarker: false, Why: null, Uncommitted: 0), "/checkout", color: false);

        Assert.All(lines, l => Assert.DoesNotContain('\x1b', l));
    }

    [Theory]
    [InlineData("Installed dotnet 10.0.100")]
    [InlineData("Could not install dotnet 10.0.100")]
    public void AnInstall_IsNamedInTheClosingBanner(string said)
    {
        var report = Report();
        report.InstallLine = said;

        Assert.Contains($"  {said}", Banner.Closing(report));
    }

    [Fact]
    public void NoInstall_AddsNoLine() => Assert.Equal(3, Banner.Closing(Report()).Count);
}
