using System.Text;
using Hatch.Contracts;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// A project's ladder, read from and written to YAML text - the one shape the
/// plain editor, <c>hatch ladder</c> and a proposal all read and write, so
/// they can never disagree about what is valid or how it is spelled.
/// </summary>
/// <remarks>
/// A pure pair of functions, like <see cref="PlaybookFile"/>. <see cref="Parse"/>
/// only refuses what the YAML itself gets wrong - an unknown key, the wrong
/// kind of node, a line - never a field's length or a level's range; that is
/// <see cref="LadderChecks.Check"/>'s job, run once on the parsed result.
/// <see cref="Write"/> is hand-rolled rather than run through YamlDotNet's own
/// emitter: the fixed field order and the blank-line-free literal block the
/// golden test pins are easier to hold by hand than to coax out of a
/// general-purpose one, and it normalises its argument first, so the same
/// ladder always writes the same text regardless of which of two equal
/// spellings it was given.
/// </remarks>
public static class LadderFile
{
    private static readonly string[] RootKeys = ["stages", "levels"];
    private static readonly string[] LevelKeys = ["name", "meaning", "files", "design", "preApproved", "brief", "capabilities"];
    private static readonly string[] CapabilityKeys = ["name", "statement", "howToTell"];

    public static (LadderDto? Ladder, string? Problem) Parse(string text)
    {
        var yaml = new YamlStream();
        try
        {
            yaml.Load(new StringReader(text));
        }
        catch (YamlException ex)
        {
            return (null, Fail("is not valid YAML - " + ex.Message, ex.Start));
        }

        var empty = new LadderDto(new Dictionary<string, string>(), new Dictionary<string, LadderLevelDto>());

        if (yaml.Documents.Count == 0) return (empty, null);

        var rootNode = yaml.Documents[0].RootNode;
        if (rootNode is YamlScalarNode { Value: null or "" }) return (empty, null);

        if (rootNode is not YamlMappingNode root)
            return (null, Fail("a ladder is a mapping of \"stages\" and \"levels\"", rootNode.Start));

        foreach (var keyNode in root.Children.Keys)
        {
            var key = ((YamlScalarNode)keyNode).Value ?? "";
            if (!RootKeys.Contains(key)) return (null, Fail($"\"{key}\" is not a ladder field", keyNode.Start));
        }

        var (stages, stagesProblem) = ParseStages(root);
        if (stagesProblem is not null) return (null, stagesProblem);

        var (levels, levelsProblem) = ParseLevels(root);
        if (levelsProblem is not null) return (null, levelsProblem);

        return (new LadderDto(stages!, levels!), null);
    }

    private static (Dictionary<string, string>? Stages, string? Problem) ParseStages(YamlMappingNode root)
    {
        var stages = new Dictionary<string, string>();
        if (!root.Children.TryGetValue(new YamlScalarNode("stages"), out var stagesNode)) return (stages, null);

        if (stagesNode is not YamlMappingNode stagesMap)
            return (null, Fail("\"stages\" is a mapping of stage names", stagesNode.Start));

        foreach (var (keyNode, valueNode) in stagesMap.Children)
        {
            var key = ((YamlScalarNode)keyNode).Value ?? "";
            if (!LadderStages.All.Contains(key)) return (null, Fail($"\"{key}\" is not a stage", keyNode.Start));
            if (valueNode is not YamlScalarNode scalar) return (null, Fail($"the stage {key} is a line of text", valueNode.Start));
            stages[key] = scalar.Value ?? "";
        }

        return (stages, null);
    }

    private static (Dictionary<string, LadderLevelDto>? Levels, string? Problem) ParseLevels(YamlMappingNode root)
    {
        var levels = new Dictionary<string, LadderLevelDto>();
        if (!root.Children.TryGetValue(new YamlScalarNode("levels"), out var levelsNode)) return (levels, null);

        if (levelsNode is not YamlMappingNode levelsMap)
            return (null, Fail("\"levels\" is a mapping of level numbers", levelsNode.Start));

        foreach (var (keyNode, valueNode) in levelsMap.Children)
        {
            var key = ((YamlScalarNode)keyNode).Value ?? "";
            var (level, problem) = ParseLevel(key, valueNode);
            if (problem is not null) return (null, problem);
            levels[key] = level!;
        }

        return (levels, null);
    }

    private static (LadderLevelDto? Level, string? Problem) ParseLevel(string key, YamlNode node)
    {
        if (node is not YamlMappingNode level)
            return (null, Fail($"level {key} is a mapping of fields", node.Start));

        foreach (var keyNode in level.Children.Keys)
        {
            var fieldKey = ((YamlScalarNode)keyNode).Value ?? "";
            if (!LevelKeys.Contains(fieldKey)) return (null, Fail($"\"{fieldKey}\" is not a field of a level", keyNode.Start));
        }

        var (name, nameProblem) = LineField(level, "name", $"level {key}'s name");
        if (nameProblem is not null) return (null, nameProblem);

        var (meaning, meaningProblem) = LineField(level, "meaning", $"level {key}'s meaning");
        if (meaningProblem is not null) return (null, meaningProblem);

        var (files, filesProblem) = LineField(level, "files", $"level {key}'s files");
        if (filesProblem is not null) return (null, filesProblem);

        var (brief, briefProblem) = LineField(level, "brief", $"level {key}'s brief");
        if (briefProblem is not null) return (null, briefProblem);

        var (design, designProblem) = BoolField(level, "design", key);
        if (designProblem is not null) return (null, designProblem);

        var (preApproved, preApprovedProblem) = BoolField(level, "preApproved", key);
        if (preApprovedProblem is not null) return (null, preApprovedProblem);

        var (capabilities, capabilitiesProblem) = ParseCapabilities(level, key);
        if (capabilitiesProblem is not null) return (null, capabilitiesProblem);

        return (new LadderLevelDto(name, meaning, files, design, preApproved, brief, capabilities), null);
    }

    private static (IReadOnlyList<LadderCapabilityDto>? Capabilities, string? Problem) ParseCapabilities(YamlMappingNode level, string key)
    {
        if (!level.Children.TryGetValue(new YamlScalarNode("capabilities"), out var capabilitiesNode)) return (null, null);

        if (capabilitiesNode is not YamlSequenceNode sequence)
            return (null, Fail($"level {key}'s capabilities is a list", capabilitiesNode.Start));

        var list = new List<LadderCapabilityDto>();
        foreach (var entryNode in sequence.Children)
        {
            if (entryNode is not YamlMappingNode entry)
                return (null, Fail($"level {key} has a capability that is not a mapping of fields", entryNode.Start));

            foreach (var keyNode in entry.Children.Keys)
            {
                var fieldKey = ((YamlScalarNode)keyNode).Value ?? "";
                if (!CapabilityKeys.Contains(fieldKey)) return (null, Fail($"\"{fieldKey}\" is not a capability field", keyNode.Start));
            }

            var (name, nameProblem) = LineField(entry, "name", $"level {key}'s capability name");
            if (nameProblem is not null) return (null, nameProblem);

            var (statement, statementProblem) = LineField(entry, "statement", $"level {key}'s capability statement");
            if (statementProblem is not null) return (null, statementProblem);

            var (howToTell, howToTellProblem) = LineField(entry, "howToTell", $"level {key}'s capability howToTell");
            if (howToTellProblem is not null) return (null, howToTellProblem);

            list.Add(new LadderCapabilityDto(name, statement ?? "", howToTell));
        }

        return (list, null);
    }

    /// <summary>A scalar field, or the sentence naming it when the node is not one.</summary>
    private static (string? Value, string? Problem) LineField(YamlMappingNode node, string field, string label)
    {
        if (!node.Children.TryGetValue(new YamlScalarNode(field), out var value)) return (null, null);
        if (value is YamlScalarNode scalar) return (scalar.Value, null);
        return (null, Fail($"{label} is a line of text", value.Start));
    }

    private static (bool? Value, string? Problem) BoolField(YamlMappingNode level, string field, string key)
    {
        if (!level.Children.TryGetValue(new YamlScalarNode(field), out var value)) return (null, null);
        if (value is YamlScalarNode scalar && bool.TryParse(scalar.Value, out var parsed)) return (parsed, null);
        return (null, Fail($"level {key}'s {field} is true or false", value.Start));
    }

    private static string Fail(string problem, Mark at) => $"{problem} (line {at.Line})";

    /// <summary>
    /// The canonical text for a ladder: <paramref name="ladder"/> is normalised
    /// first, so two equal ladders - however their callers built them - always
    /// write the same characters.
    /// </summary>
    public static string Write(LadderDto ladder)
    {
        var normalised = LadderDto.Normalise(ladder);
        var sb = new StringBuilder();

        if (normalised.Stages.Count > 0)
        {
            sb.Append("stages:\n");
            foreach (var stage in LadderStages.All)
            {
                if (normalised.Stages.TryGetValue(stage, out var value))
                    sb.Append("  ").Append(stage).Append(": ").Append(EscapeScalar(value)).Append('\n');
            }
        }

        if (normalised.Levels.Count > 0)
        {
            sb.Append("levels:\n");
            foreach (var (key, level) in OrderedLevels(normalised.Levels))
            {
                sb.Append("  ").Append(key).Append(":\n");
                WriteLevel(sb, level);
            }
        }

        return sb.ToString();
    }

    private static IEnumerable<(string Key, LadderLevelDto Level)> OrderedLevels(IReadOnlyDictionary<string, LadderLevelDto> levels) =>
        levels
            .OrderBy(kv => int.TryParse(kv.Key, out var n) ? n : int.MaxValue)
            .ThenBy(kv => kv.Key, StringComparer.Ordinal)
            .Select(kv => (kv.Key, kv.Value));

    private const string LevelIndent = "    ";
    private const string ListMarker = "      - ";
    private const string ListContinuation = "        ";

    private static void WriteLevel(StringBuilder sb, LadderLevelDto level)
    {
        if (level.Name is { Length: > 0 } name) sb.Append(LevelIndent).Append("name: ").Append(EscapeScalar(name)).Append('\n');
        if (level.Meaning is { Length: > 0 } meaning) sb.Append(LevelIndent).Append("meaning: ").Append(EscapeScalar(meaning)).Append('\n');
        if (level.Files is { Length: > 0 } files) sb.Append(LevelIndent).Append("files: ").Append(files).Append('\n');
        if (level.Design == true) sb.Append(LevelIndent).Append("design: true\n");
        if (level.PreApproved == true) sb.Append(LevelIndent).Append("preApproved: true\n");

        if (level.Brief is { Length: > 0 } brief)
        {
            sb.Append(LevelIndent).Append("brief: |\n");
            foreach (var line in brief.Replace("\r\n", "\n").Split('\n'))
                sb.Append(LevelIndent).Append("  ").Append(line).Append('\n');
        }

        if (level.Capabilities is { Count: > 0 } capabilities)
        {
            sb.Append(LevelIndent).Append("capabilities:\n");
            foreach (var capability in capabilities) WriteCapability(sb, capability);
        }
    }

    private static void WriteCapability(StringBuilder sb, LadderCapabilityDto capability)
    {
        var first = true;

        void Field(string label, string? value, bool required = false)
        {
            if (!required && string.IsNullOrEmpty(value)) return;
            sb.Append(first ? ListMarker : ListContinuation).Append(label).Append(": ").Append(EscapeScalar(value ?? "")).Append('\n');
            first = false;
        }

        Field("name", capability.Name);
        Field("statement", capability.Statement, required: true);
        Field("howToTell", capability.HowToTell);
    }

    /// <summary>
    /// A plain scalar, or a double-quoted one where a plain one would read
    /// differently than intended or would not parse back the same way.
    /// </summary>
    private static string EscapeScalar(string value)
    {
        if (!NeedsQuoting(value)) return value;

        return "\"" + value.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
    }

    private static bool NeedsQuoting(string value)
    {
        if (value.Length == 0) return true;
        if (char.IsWhiteSpace(value[0]) || char.IsWhiteSpace(value[^1])) return true;
        if (value.Contains(": ") || value.EndsWith(':') || value.Contains(" #")) return true;

        return value[0] is '"' or '\'' or '-' or '?' or ':' or ',' or '[' or ']' or '{' or '}'
            or '#' or '&' or '*' or '!' or '|' or '>' or '%' or '@' or '`';
    }
}
