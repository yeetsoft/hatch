namespace Hatch.Contracts;

/// <summary>
/// What raising a goal to a level files: nothing, an epic, or an ambition.
/// </summary>
public static class LadderFiles
{
    public const string None = "none";
    public const string Epic = "epic";
    public const string Ambition = "ambition";

    public static readonly string[] All = [None, Epic, Ambition];
}

/// <summary>
/// The four stages a ladder may rename. The ranges they cover stay fixed;
/// only the word a project uses for each one is its own.
/// </summary>
public static class LadderStages
{
    public const string Concept = "concept";
    public const string Prototype = "prototype";
    public const string Beta = "beta";
    public const string Live = "live";

    public static readonly string[] All = [Concept, Prototype, Beta, Live];
}

/// <summary>
/// One standard capability a level may ask for - the same fields a loose
/// capability carries, without an id: a ladder describes what a level needs,
/// it does not hold the rows raising a goal to it later writes.
/// </summary>
public sealed record LadderCapabilityDto(string? Name, string Statement, string? HowToTell);

/// <summary>
/// What one level of a ladder says, each field optional - a level a project
/// has not written anything for is every field null. <see cref="LadderDto.Normalise"/>
/// is the only place blank and default values are told apart from a level
/// with something to say.
/// </summary>
public sealed record LadderLevelDto(
    string? Name = null,
    string? Meaning = null,
    string? Files = null,
    bool? Design = null,
    bool? PreApproved = null,
    string? Brief = null,
    IReadOnlyList<LadderCapabilityDto>? Capabilities = null)
{
    /// <summary>
    /// Structural equality, since the compiler-generated one would compare
    /// <see cref="Capabilities"/> by reference - two lists built with the same
    /// entries, from two different reads, would otherwise never be equal.
    /// </summary>
    public bool Equals(LadderLevelDto? other) =>
        other is not null
        && Name == other.Name
        && Meaning == other.Meaning
        && Files == other.Files
        && Design == other.Design
        && PreApproved == other.PreApproved
        && Brief == other.Brief
        && (Capabilities ?? []).SequenceEqual(other.Capabilities ?? []);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Name);
        hash.Add(Meaning);
        hash.Add(Files);
        hash.Add(Design);
        hash.Add(PreApproved);
        hash.Add(Brief);
        foreach (var capability in Capabilities ?? []) hash.Add(capability);
        return hash.ToHashCode();
    }
}

/// <summary>
/// A project's whole ladder: the four stages it may have renamed, and what it
/// has written for levels 1 to 9. One shape, read and written as JSON on the
/// board's own routes and as YAML text everywhere a person edits it
/// (<c>LadderFile</c> in <c>Hatch.Api</c>) - this record is what both agree on.
/// </summary>
public sealed record LadderDto(
    IReadOnlyDictionary<string, string> Stages,
    IReadOnlyDictionary<string, LadderLevelDto> Levels)
{
    /// <summary>Structural equality over the two dictionaries, for the reason <see cref="LadderLevelDto.Equals(LadderLevelDto?)"/> overrides its own.</summary>
    public bool Equals(LadderDto? other) =>
        other is not null && DictionaryEqual(Stages, other.Stages) && DictionaryEqual(Levels, other.Levels);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        foreach (var (key, value) in Stages.OrderBy(kv => kv.Key, StringComparer.Ordinal))
        {
            hash.Add(key);
            hash.Add(value);
        }

        foreach (var (key, value) in Levels.OrderBy(kv => kv.Key, StringComparer.Ordinal))
        {
            hash.Add(key);
            hash.Add(value);
        }

        return hash.ToHashCode();
    }

    private static bool DictionaryEqual<TValue>(IReadOnlyDictionary<string, TValue> a, IReadOnlyDictionary<string, TValue> b) =>
        a.Count == b.Count && a.All(kv => b.TryGetValue(kv.Key, out var value) && EqualityComparer<TValue>.Default.Equals(kv.Value, value));

    /// <summary>
    /// Trims every field, drops an empty one, turns a level's missing
    /// <see cref="LadderLevelDto.Files"/> into <see cref="LadderFiles.None"/>
    /// and then back out again once it is the default, and drops a level or a
    /// stage rename left holding nothing - so two spellings of one ladder
    /// normalise to the same record, and <see cref="IsEmpty"/> is this with
    /// nothing left in either dictionary.
    /// </summary>
    public static LadderDto Normalise(LadderDto ladder)
    {
        var stages = new Dictionary<string, string>();
        foreach (var (key, value) in ladder.Stages)
        {
            if (Trimmed(value) is { } trimmed) stages[key] = trimmed;
        }

        var levels = new Dictionary<string, LadderLevelDto>();
        foreach (var (key, level) in ladder.Levels)
        {
            // A JSON body can say null where the types say it cannot: a null level says nothing.
            if (level is not null && NormaliseLevel(level) is { } normalised) levels[key] = normalised;
        }

        return new LadderDto(stages, levels);
    }

    /// <summary>No stage renamed and nothing written at any level.</summary>
    public static bool IsEmpty(LadderDto ladder)
    {
        var normalised = Normalise(ladder);
        return normalised.Stages.Count == 0 && normalised.Levels.Count == 0;
    }

    private static LadderLevelDto? NormaliseLevel(LadderLevelDto level)
    {
        var name = Trimmed(level.Name);
        var meaning = Trimmed(level.Meaning);
        var files = Trimmed(level.Files) ?? LadderFiles.None;
        var design = level.Design == true ? (bool?)true : null;
        var preApproved = level.PreApproved == true ? (bool?)true : null;
        var brief = Trimmed(level.Brief);
        var capabilities = NormaliseCapabilities(level.Capabilities);

        if (name is null && meaning is null && files == LadderFiles.None && design is null &&
            preApproved is null && brief is null && capabilities.Count == 0)
            return null;

        return new LadderLevelDto(
            name, meaning, files == LadderFiles.None ? null : files, design, preApproved, brief,
            capabilities.Count == 0 ? null : capabilities);
    }

    private static List<LadderCapabilityDto> NormaliseCapabilities(IReadOnlyList<LadderCapabilityDto>? capabilities)
    {
        var result = new List<LadderCapabilityDto>();
        foreach (var capability in capabilities ?? [])
        {
            if (capability is null) continue;

            var statement = capability.Statement?.Trim() ?? "";
            var name = Trimmed(capability.Name);
            var howToTell = Trimmed(capability.HowToTell);
            if (statement.Length == 0 && name is null && howToTell is null) continue;

            result.Add(new LadderCapabilityDto(name, statement, howToTell));
        }

        return result;
    }

    private static string? Trimmed(string? value) => value?.Trim() is { Length: > 0 } trimmed ? trimmed : null;
}

/// <summary>
/// A project's ladder as <c>GET</c> and <c>PUT /api/projects/{id}/ladder</c> answer it: the ladder, the same
/// ladder as YAML, and who last wrote it. <see cref="Version"/> is what a write names as the one it read -
/// 0 where nobody has ever written one.
/// </summary>
public sealed record ProjectLadderDto(
    int Version,
    IReadOnlyDictionary<string, string> Stages,
    IReadOnlyDictionary<string, LadderLevelDto> Levels,
    string Yaml,
    DateTimeOffset? UpdatedAt,
    string? UpdatedBy);

/// <summary>
/// A write of a whole ladder: either <see cref="Stages"/> and <see cref="Levels"/>, or <see cref="Yaml"/>,
/// never both. <see cref="BasedOn"/> is the version the writer read.
/// </summary>
public sealed record ProjectLadderWriteRequest(
    int BasedOn,
    Dictionary<string, string>? Stages,
    Dictionary<string, LadderLevelDto>? Levels,
    string? Yaml);

/// <summary>
/// One change to a project's ladder. <see cref="Before"/> and <see cref="After"/> are the whole ladder, or null
/// where there was none. The proposal fields are null for a change an owner wrote.
/// </summary>
public sealed record LadderHistoryEntryDto(
    long Id,
    string Actor,
    DateTimeOffset At,
    int Version,
    LadderDto? Before,
    LadderDto? After,
    long? ProposalId,
    string? ProposalAuthor);

/// <summary>
/// A session's proposal of a whole ladder: <see cref="Reason"/>, the ticket it works (<see cref="IssueKey"/>,
/// optional), the version it read (<see cref="BasedOn"/>) and the ladder as <see cref="Stages"/> and
/// <see cref="Levels"/> or as <see cref="Yaml"/>, never both.
/// </summary>
public sealed record LadderProposalRequest(
    string? Reason,
    string? IssueKey,
    int BasedOn,
    Dictionary<string, string>? Stages,
    Dictionary<string, LadderLevelDto>? Levels,
    string? Yaml);

/// <summary>
/// One proposal to change a project's ladder. <see cref="Proposed"/> and <see cref="Before"/> are the whole
/// ladder, <see cref="Before"/> null for none. <see cref="OutOfDate"/> is worked out on every read: true while
/// the proposal is pending and the ladder is no longer at <see cref="BasedOnVersion"/>.
/// </summary>
public sealed record LadderProposalDto(
    long Id,
    int ProjectId,
    string Reason,
    string? IssueKey,
    string? IssueTitle,
    string Author,
    string State,
    DateTimeOffset CreatedAt,
    DateTimeOffset? DecidedAt,
    string? DecidedBy,
    int BasedOnVersion,
    bool OutOfDate,
    LadderDto Proposed,
    string ProposedYaml,
    LadderDto? Before,
    string? BeforeYaml);
