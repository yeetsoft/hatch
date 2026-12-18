using System.Text.RegularExpressions;
using Hatch.Api.Modules.Hatch;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// The scale the server keeps and the one <c>readiness.md</c> prints are the same words:
/// each level's name, meaning and proof, and each stage's levels. Read from the page as
/// <see cref="ApiReferenceDocsTests"/> reads its own.
/// </summary>
public partial class ReadinessScaleTests
{
    private const string Page = "src/Hatch.Web/apps/hatch/docs/readiness.md";

    [Fact]
    public void TheScale_IsLevels0To9_InFourStages()
    {
        Assert.Equal(Enumerable.Range(0, 10), ReadinessScale.Levels.Select(l => l.Level));
        Assert.Equal(["Concept", "Prototype", "Beta", "Live"], ReadinessScale.Stages.Select(s => s.Name));
        Assert.Equal([(1, 3), (4, 5), (6, 6), (7, 9)], ReadinessScale.Stages.Select(s => (s.From, s.To)));
        Assert.All(ReadinessScale.Levels.Skip(1), l =>
        {
            Assert.NotEmpty(l.Meaning);
            Assert.NotEmpty(l.Proof);
            var stage = ReadinessScale.Stages.Single(s => l.Level >= s.From && l.Level <= s.To);
            Assert.Equal(stage.Name, l.Stage);
        });
    }

    [Fact]
    public void LevelZero_ReadsNotYetAtLevel1_InTheConceptBand_WithNoMeaningAndNoProof()
    {
        var zero = ReadinessScale.Levels[0];

        Assert.Equal("Not yet at level 1", zero.Name);
        Assert.Equal("Concept", zero.Stage);
        Assert.Equal("", zero.Meaning);
        Assert.Equal("", zero.Proof);
        Assert.False(ReadinessScale.IsWritable(0));
        Assert.True(ReadinessScale.IsWritable(1));
        Assert.True(ReadinessScale.IsWritable(9));
        Assert.False(ReadinessScale.IsWritable(10));
    }

    [Fact]
    public void EveryLevelsNameMeaningAndProof_IsOnTheReadinessPage()
    {
        var rows = File.ReadLines(Doc())
            .Select(l => LevelRow().Match(l))
            .Where(m => m.Success)
            .ToDictionary(m => int.Parse(m.Groups[1].Value), m => (Name: m.Groups[2].Value.Trim(), Meaning: m.Groups[3].Value.Trim(), Proof: m.Groups[4].Value.Trim()));

        foreach (var level in ReadinessScale.Levels.Skip(1))
        {
            Assert.True(rows.ContainsKey(level.Level), $"{Page} has no row for level {level.Level}.");
            var row = rows[level.Level];
            Assert.True(level.Name == row.Name, $"Level {level.Level}'s name differs: the server says '{level.Name}', {Page} says '{row.Name}'.");
            Assert.True(level.Meaning == row.Meaning, $"Level {level.Level}'s meaning differs between the server and {Page}.");
            Assert.True(level.Proof == row.Proof, $"Level {level.Level}'s proof differs between the server and {Page}.");
        }

        Assert.Equal(9, rows.Count);
    }

    [Fact]
    public void EveryStage_IsOnTheReadinessPage_WithItsLevelsAndItsLine()
    {
        var text = File.ReadAllText(Doc());

        foreach (var stage in ReadinessScale.Stages)
        {
            var levels = stage.From == stage.To ? $"{stage.From}" : stage.To - stage.From == 1 ? $"{stage.From} and {stage.To}" : $"{stage.From} to {stage.To}";
            Assert.Contains($"| {stage.Name} | {levels} | {stage.Summary} |", text);
        }
    }

    [GeneratedRegex(@"^\|\s*([1-9])\s*\|([^|]+)\|([^|]+)\|([^|]+)\|\s*$")]
    private static partial Regex LevelRow();

    private static string Doc()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            var candidate = Path.Combine(directory.FullName, Page.Replace('/', Path.DirectorySeparatorChar));
            if (File.Exists(candidate)) return candidate;
        }

        throw new FileNotFoundException($"Could not find {Page} above {AppContext.BaseDirectory}.");
    }
}
