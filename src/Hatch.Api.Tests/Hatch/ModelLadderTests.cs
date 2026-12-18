using Hatch.Api.Modules.Hatch;
using Hatch.Contracts;

namespace Hatch.Api.Tests.Hatch;

/// <summary>The order models and efforts climb in: <see cref="ModelLadder"/>.</summary>
public class ModelLadderTests
{
    [Theory]
    [InlineData("haiku", 0)]
    [InlineData("sonnet", 1)]
    [InlineData("opus", 2)]
    [InlineData("fable", 3)]
    [InlineData("Opus", 2)]
    [InlineData("claude-opus-5", 2)]
    [InlineData("claude-haiku-5-5", 0)]
    [InlineData("claude-sonnet-5-5", 1)]
    [InlineData("claude-fable-5-2", 3)]
    [InlineData("gpt-6-luna", null)]
    [InlineData("nonsense", null)]
    [InlineData("", null)]
    [InlineData("  ", null)]
    [InlineData(null, null)]
    public void TierOf_ReadsAliasesAndPinnedIds(string? model, int? expected) =>
        Assert.Equal(expected, ModelLadder.TierOf(model));

    [Theory]
    [InlineData("low", 0)]
    [InlineData("medium", 1)]
    [InlineData("high", 2)]
    [InlineData("xhigh", 3)]
    [InlineData("max", 4)]
    [InlineData("MAX", 4)]
    [InlineData("extreme", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void EffortRank_ClimbsInOrder(string? effort, int? expected) =>
        Assert.Equal(expected, ModelLadder.EffortRank(effort));

    [Fact]
    public void Efforts_AreThePlaybooksOwn() =>
        Assert.Equal(EfHatchPlaybook.Efforts, ModelLadder.Efforts);

    [Fact]
    public void Picks_AreTheTiersWithoutTheTop() =>
        Assert.Equal(ModelLadder.Tiers.Take(3), ModelLadder.Picks);

    [Theory]
    [InlineData("sonnet", "opus", "opus")]
    [InlineData("opus", "sonnet", "opus")]
    [InlineData(null, "haiku", "haiku")]
    [InlineData("haiku", null, "haiku")]
    [InlineData("claude-opus-5", "sonnet", "claude-opus-5")]
    [InlineData(null, null, null)]
    public void Higher_PicksTheHigherTier(string? a, string? b, string? expected) =>
        Assert.Equal(expected, ModelLadder.Higher(a, b));

    [Theory]
    [InlineData("low", "high", "high")]
    [InlineData("max", "xhigh", "max")]
    [InlineData(null, "low", "low")]
    [InlineData("medium", null, "medium")]
    public void HigherEffort_PicksTheHigherRank(string? a, string? b, string? expected) =>
        Assert.Equal(expected, ModelLadder.HigherEffort(a, b));
}
