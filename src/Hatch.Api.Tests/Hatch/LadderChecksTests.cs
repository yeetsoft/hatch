using Hatch.Api.Modules.Hatch;
using Hatch.Contracts;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// <see cref="LadderChecks.Check"/>: the length and range faults, each
/// returned together rather than the first one found, and the three coverage
/// rules read off the rows <see cref="Dispatch.PlaybooksForLadderAsync"/>
/// would hand it - built the way <see cref="DispatchTests"/>'s own
/// <c>WeaveRow</c>/<c>ShapesAmbitionRow</c>/<c>DesignsRow</c> helpers do, since
/// <see cref="LadderChecks.Check"/> is a pure function of rows and needs no
/// database of its own.
/// </summary>
public class LadderChecksTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 23, 12, 0, 0, TimeSpan.Zero);

    private static EfHatchProject Project(int id = 1, string key = "PYC") => new() { Id = id, Key = key, Name = "Project", CreatedAt = Now };

    private static EfHatchPlaybook Row(
        int fromSort, string types = "", bool shapesAmbition = false, bool designs = false, int? projectId = null) => new()
    {
        FromStatusId = fromSort,
        FromStatus = new EfHatchStatus { Name = $"c{fromSort}", SortOrder = fromSort },
        ToStatusId = fromSort + 1,
        Types = types,
        Shape = EfHatchPlaybook.AnyShape,
        Prompt = "do the thing",
        Model = "sonnet",
        Effort = "high",
        ShapesAmbition = shapesAmbition,
        Designs = designs,
        ProjectId = projectId,
        CreatedAt = Now,
        UpdatedAt = Now,
    };

    [Fact]
    public void Check_AnEmptyLadder_HasNoFault() =>
        Assert.Empty(LadderChecks.Check(new LadderDto(new Dictionary<string, string>(), new Dictionary<string, LadderLevelDto>()), [], Project()));

    [Theory]
    [InlineData("0")]
    [InlineData("10")]
    [InlineData("abc")]
    [InlineData("03")]
    [InlineData(" 3")]
    public void Check_ALevelOutsideOneToNine_IsRefused(string key)
    {
        var ladder = Ladder((key, new LadderLevelDto(Name: "x")));

        Assert.Contains($"\"{key}\" is not a level - levels are numbered 1 to 9", LadderChecks.Check(ladder, [], Project()));
    }

    [Fact]
    public void Check_ANameLongerThan40Characters_IsRefused()
    {
        var ladder = Ladder(("3", new LadderLevelDto(Name: new string('x', 41))));

        Assert.Contains("level 3's name is more than 40 characters", LadderChecks.Check(ladder, [], Project()));
    }

    [Fact]
    public void Check_ANameOfMoreThanOneLine_IsRefused()
    {
        var ladder = Ladder(("3", new LadderLevelDto(Name: "a\nb")));

        Assert.Contains("level 3's name is more than one line", LadderChecks.Check(ladder, [], Project()));
    }

    [Fact]
    public void Check_AMeaningLongerThan300Characters_IsRefused()
    {
        var ladder = Ladder(("3", new LadderLevelDto(Meaning: new string('x', 301))));

        Assert.Contains("level 3's meaning is more than 300 characters", LadderChecks.Check(ladder, [], Project()));
    }

    [Fact]
    public void Check_ABriefLongerThan8000Characters_IsRefused()
    {
        var ladder = Ladder(("3", new LadderLevelDto(Brief: new string('x', 8_001))));

        Assert.Contains("level 3's brief is more than 8000 characters", LadderChecks.Check(ladder, [], Project()));
    }

    [Fact]
    public void Check_AFilesOfNoneOfTheThree_IsRefused()
    {
        var ladder = Ladder(("3", new LadderLevelDto(Files: "launched")));

        Assert.Contains("level 3's files is none, epic or ambition - not \"launched\"", LadderChecks.Check(ladder, [], Project()));
    }

    [Theory]
    [InlineData("shipped")]
    public void Check_AnUnknownStage_IsRefused(string key)
    {
        var ladder = new LadderDto(new Dictionary<string, string> { [key] = "Shipped" }, new Dictionary<string, LadderLevelDto>());

        Assert.Contains($"\"{key}\" is not a stage - the stages are concept, prototype, beta and live", LadderChecks.Check(ladder, [], Project()));
    }

    [Fact]
    public void Check_AStageNameLongerThan40Characters_NamesTheStage()
    {
        var ladder = new LadderDto(
            new Dictionary<string, string> { [LadderStages.Live] = new string('x', 41) }, new Dictionary<string, LadderLevelDto>());

        Assert.Contains($"the stage {LadderStages.Live} is more than 40 characters", LadderChecks.Check(ladder, [], Project()));
    }

    [Fact]
    public void Check_EveryFault_ComesBackTogether()
    {
        var ladder = new LadderDto(
            new Dictionary<string, string> { ["shipped"] = "x" },
            new Dictionary<string, LadderLevelDto>
            {
                ["3"] = new(Name: new string('x', 41), Meaning: new string('y', 301)),
                ["12"] = new(Name: "x"),
            });

        var faults = LadderChecks.Check(ladder, [], Project());

        Assert.Equal(4, faults.Count);
        Assert.Contains("level 3's name is more than 40 characters", faults);
        Assert.Contains("level 3's meaning is more than 300 characters", faults);
        Assert.Contains("\"12\" is not a level - levels are numbered 1 to 9", faults);
        Assert.Contains("\"shipped\" is not a stage - the stages are concept, prototype, beta and live", faults);
    }

    // ---- Capabilities ----

    [Fact]
    public void Check_ACapabilityWithNoStatement_IsRefused()
    {
        var ladder = Ladder(("3", new LadderLevelDto(Capabilities: [new LadderCapabilityDto("x", "", null)])));

        Assert.Contains("level 3 has a capability with no statement", LadderChecks.Check(ladder, [], Project()));
    }

    [Fact]
    public void Check_ACapabilityStatementLongerThan300Characters_IsRefused()
    {
        var ladder = Ladder(("3", new LadderLevelDto(Capabilities: [new LadderCapabilityDto(null, new string('x', 301), null)])));

        Assert.Contains("level 3 has a capability statement more than 300 characters", LadderChecks.Check(ladder, [], Project()));
    }

    [Fact]
    public void Check_ACapabilityHowToTellLongerThan300Characters_IsRefused()
    {
        var ladder = Ladder(("3", new LadderLevelDto(Capabilities: [new LadderCapabilityDto(null, "x", new string('y', 301))])));

        Assert.Contains("level 3 has a capability howToTell more than 300 characters", LadderChecks.Check(ladder, [], Project()));
    }

    [Fact]
    public void Check_ACapabilityNameLongerThan60Characters_IsRefused()
    {
        var ladder = Ladder(("3", new LadderLevelDto(Capabilities: [new LadderCapabilityDto(new string('x', 61), "statement", null)])));

        Assert.Contains("level 3 has a capability name more than 60 characters", LadderChecks.Check(ladder, [], Project()));
    }

    [Fact]
    public void Check_MoreThan20Capabilities_IsRefused()
    {
        var capabilities = Enumerable.Range(1, 21).Select(i => new LadderCapabilityDto(null, $"statement {i}", null)).ToList();
        var ladder = Ladder(("3", new LadderLevelDto(Capabilities: capabilities)));

        Assert.Contains("level 3 has more than 20 capabilities", LadderChecks.Check(ladder, [], Project()));
    }

    // ---- Coverage ----

    [Fact]
    public void Check_FilesAnEpicWithNoWeaveRow_IsRefused()
    {
        var ladder = Ladder(("3", new LadderLevelDto(Files: LadderFiles.Epic)));
        var project = Project(key: "PYC");

        Assert.Contains("level 3 files an epic, and no playbook row in PYC covers an epic", LadderChecks.Check(ladder, [], project));
    }

    [Fact]
    public void Check_FilesAnEpicWithAWeaveRow_Passes()
    {
        var ladder = Ladder(("3", new LadderLevelDto(Files: LadderFiles.Epic)));
        var rows = new List<EfHatchPlaybook> { Row(10, "epic") };

        Assert.DoesNotContain(
            "level 3 files an epic, and no playbook row in PYC covers an epic", LadderChecks.Check(ladder, rows, Project()));
    }

    [Fact]
    public void Check_FilesAnEpicCoveredOnlyByAnotherProjectsRow_IsStillRefused()
    {
        var ladder = Ladder(("3", new LadderLevelDto(Files: LadderFiles.Epic)));
        var rows = new List<EfHatchPlaybook> { Row(10, "epic", projectId: 99) };

        Assert.Contains(
            "level 3 files an epic, and no playbook row in PYC covers an epic", LadderChecks.Check(ladder, rows, Project(id: 1)));
    }

    [Fact]
    public void Check_FilesAnEpicCoveredByARepoFileRow_Passes()
    {
        // A file row carries the same shape a table row does once Dispatch.PlaybooksForLadderAsync
        // has set its FromStatus - MatchWeave reads only FromStatus.SortOrder, Types and ProjectId,
        // none of which differ for a row that came from .hatch/playbooks.yaml rather than the table.
        var ladder = Ladder(("3", new LadderLevelDto(Files: LadderFiles.Epic)));
        var fileRow = Row(10, "epic");
        fileRow.Id = -999_999_999;

        Assert.DoesNotContain(
            "level 3 files an epic, and no playbook row in PYC covers an epic",
            LadderChecks.Check(ladder, [fileRow], Project()));
    }

    [Fact]
    public void Check_FilesAnAmbitionWithNoShapingRow_IsRefused()
    {
        var ladder = Ladder(("3", new LadderLevelDto(Files: LadderFiles.Ambition)));

        Assert.Contains("level 3 files an ambition, and no playbook row in PYC covers an ambition", LadderChecks.Check(ladder, [], Project()));
    }

    [Fact]
    public void Check_FilesAnAmbitionWithAShapingRow_Passes()
    {
        var ladder = Ladder(("3", new LadderLevelDto(Files: LadderFiles.Ambition)));
        var rows = new List<EfHatchPlaybook> { Row(10, shapesAmbition: true) };

        Assert.DoesNotContain(
            "level 3 files an ambition, and no playbook row in PYC covers an ambition", LadderChecks.Check(ladder, rows, Project()));
    }

    [Fact]
    public void Check_MarkedForDesignWithNoDesigningRow_IsRefused()
    {
        var ladder = Ladder(("3", new LadderLevelDto(Design: true)));

        Assert.Contains("level 3 is marked for design, and no playbook row in PYC designs", LadderChecks.Check(ladder, [], Project()));
    }

    [Fact]
    public void Check_MarkedForDesignWithADesigningRow_Passes()
    {
        var ladder = Ladder(("3", new LadderLevelDto(Design: true)));
        var rows = new List<EfHatchPlaybook> { Row(10, designs: true) };

        Assert.DoesNotContain(
            "level 3 is marked for design, and no playbook row in PYC designs", LadderChecks.Check(ladder, rows, Project()));
    }

    private static LadderDto Ladder(params (string Key, LadderLevelDto Level)[] levels) =>
        new(new Dictionary<string, string>(), levels.ToDictionary(l => l.Key, l => l.Level));
}
