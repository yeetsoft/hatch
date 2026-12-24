using System.Globalization;
using Hatch.Contracts;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Every fault in a ladder, at once - the field limits, the level and stage
/// names, and whether the board's own playbook rows cover what each level
/// files. Run the same way on an owner's write, a proposal and its approval,
/// so none of the three can disagree about what is valid.
/// </summary>
/// <remarks>
/// Pure: <see cref="Check"/> reads nothing itself. <paramref name="rows"/> is
/// the project's candidate playbooks - its file rows beside the board-wide
/// table rows, as <see cref="Dispatch.PlaybooksForLadderAsync"/> builds them -
/// and the caller is the one holding a database.
/// </remarks>
public static class LadderChecks
{
    public const int MaxNameLength = 40;
    public const int MaxMeaningLength = 300;
    public const int MaxBriefLength = 8_000;
    public const int MaxStageNameLength = 40;
    public const int MaxCapabilitiesPerLevel = 20;

    public static IReadOnlyList<string> Check(LadderDto ladder, IReadOnlyList<EfHatchPlaybook> rows, EfHatchProject project)
    {
        var normalised = LadderDto.Normalise(ladder);
        var rowList = rows as List<EfHatchPlaybook> ?? rows.ToList();
        var faults = new List<string>();

        foreach (var (stageKey, name) in normalised.Stages) CheckStage(stageKey, name, faults);
        foreach (var (key, level) in normalised.Levels) CheckLevel(key, level, rowList, project, faults);

        return faults;
    }

    private static void CheckStage(string stageKey, string name, List<string> faults)
    {
        if (!LadderStages.All.Contains(stageKey))
        {
            faults.Add($"\"{stageKey}\" is not a stage - the stages are concept, prototype, beta and live");
            return;
        }

        if (name.Contains('\n')) faults.Add($"the stage {stageKey} is more than one line");
        if (name.Length > MaxStageNameLength) faults.Add($"the stage {stageKey} is more than {MaxStageNameLength} characters");
    }

    private static void CheckLevel(string key, LadderLevelDto level, List<EfHatchPlaybook> rows, EfHatchProject project, List<string> faults)
    {
        // Spelled one way only, so "3" and "03" cannot both say something about level 3.
        if (!int.TryParse(key, out var number) || number is < 1 or > 9 || key != number.ToString(CultureInfo.InvariantCulture))
        {
            faults.Add($"\"{key}\" is not a level - levels are numbered 1 to 9");
            return;
        }

        if (level.Name is { } name)
        {
            if (name.Contains('\n')) faults.Add($"level {key}'s name is more than one line");
            if (name.Length > MaxNameLength) faults.Add($"level {key}'s name is more than {MaxNameLength} characters");
        }

        if (level.Meaning is { Length: > MaxMeaningLength }) faults.Add($"level {key}'s meaning is more than {MaxMeaningLength} characters");
        if (level.Brief is { Length: > MaxBriefLength }) faults.Add($"level {key}'s brief is more than {MaxBriefLength} characters");

        if (level.Files is { } files && !LadderFiles.All.Contains(files))
            faults.Add($"level {key}'s files is none, epic or ambition - not \"{files}\"");

        if (level.Files == LadderFiles.Epic && Dispatch.MatchWeave(rows, project.Id) is null)
            faults.Add($"level {key} files an epic, and no playbook row in {project.Key} covers an epic");

        if (level.Files == LadderFiles.Ambition && Dispatch.MatchShapingPress(rows, project.Id) is null)
            faults.Add($"level {key} files an ambition, and no playbook row in {project.Key} covers an ambition");

        if (level.Design == true && Dispatch.MatchDesigningPress(rows, project.Id) is null)
            faults.Add($"level {key} is marked for design, and no playbook row in {project.Key} designs");

        CheckCapabilities(key, level.Capabilities, faults);
    }

    private static void CheckCapabilities(string key, IReadOnlyList<LadderCapabilityDto>? capabilities, List<string> faults)
    {
        if (capabilities is null) return;

        if (capabilities.Count > MaxCapabilitiesPerLevel)
            faults.Add($"level {key} has more than {MaxCapabilitiesPerLevel} capabilities");

        foreach (var capability in capabilities)
        {
            if (capability.Statement.Length == 0) faults.Add($"level {key} has a capability with no statement");
            if (capability.Statement.Length > EfHatchCapability.MaxStatementLength)
                faults.Add($"level {key} has a capability statement more than {EfHatchCapability.MaxStatementLength} characters");

            if (capability.HowToTell is { Length: > 0 } howToTell && howToTell.Length > EfHatchCapability.MaxHowToTellLength)
                faults.Add($"level {key} has a capability howToTell more than {EfHatchCapability.MaxHowToTellLength} characters");

            if (capability.Name is { Length: > 0 } name && name.Length > EfHatchCapability.MaxNameLength)
                faults.Add($"level {key} has a capability name more than {EfHatchCapability.MaxNameLength} characters");
        }
    }
}
