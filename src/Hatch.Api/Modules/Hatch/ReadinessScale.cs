using Hatch.Contracts;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// The readiness scale, in the one place the server keeps it: Technology Readiness
/// Level said for software. Nine levels in four stages, and a level 0 for an area with
/// nothing holding. The words are the same on every install; <c>readiness.md</c> carries
/// the same two tables, and a test holds the two together.
/// </summary>
/// <remarks>
/// A level is proven, never claimed: an area stands at a level when every capability
/// written at or below it holds by its newest verdict. Nothing here reads a verdict -
/// this is the vocabulary, not the reading.
/// </remarks>
public static class ReadinessScale
{
    /// <summary>The lowest level a capability can be written at.</summary>
    public const int MinLevel = 1;

    /// <summary>The highest level a capability can be written at.</summary>
    public const int MaxLevel = 9;

    public const string Concept = "Concept";
    public const string Prototype = "Prototype";
    public const string Beta = "Beta";
    public const string Live = "Live";

    /// <summary>The four stages, in order, covering levels 1 to 9.</summary>
    public static IReadOnlyList<ReadinessStageDto> Stages { get; } =
    [
        new(Concept, 1, 3, "An idea, or an early prototype outside the product."),
        new(Prototype, 4, 5, "Built into the product and works, not yet proven at scale."),
        new(Beta, 6, 6, "Works at full scale on real data, not yet hardened."),
        new(Live, 7, 9, "Proven in production."),
    ];

    /// <summary>Levels 0 to 9, in order. Level 0 has no meaning and no proof: nothing is written at it.</summary>
    public static IReadOnlyList<ReadinessLevelDto> Levels { get; } =
    [
        new(0, "Not yet at level 1", Concept, "", ""),
        new(1, "Basic principles", Concept,
            "A need is noticed and the idea behind meeting it is understood. Nothing is designed.",
            "Written research or notes behind the idea."),
        new(2, "Concept", Concept,
            "How it would work is written down, as a design note or as capabilities with a way to check each. Nothing is built.",
            "A written concept that says whether it is feasible and what it is worth."),
        new(3, "Proof of concept", Concept,
            "A spike shows the hard part works, on its own, outside the product, against a fake or a single real call.",
            "Results that confirm the key prediction."),
        new(4, "Works in the lab", Prototype,
            "The parts are built into the product and work together, passing automated tests against fakes or scripted services. The real setting is defined.",
            "Passing tests against simulated services, and a definition of the real setting."),
        new(5, "Works in a relevant setting", Prototype,
            "It runs end to end against real outside services and real data in a deployed test setting. Accuracy and cost at scale are not yet measured.",
            "Results in realistic conditions, and what scaling up needs."),
        new(6, "Shown in a relevant setting", Beta,
            "Shown at full scale on real data in a setting like production, with known gaps in integration, automation or quality.",
            "Full-scale results that match what was predicted."),
        new(7, "Shown in operation", Live,
            "Runs in production for real users, wired into the live system and unattended, with most bugs removed. Access may still be limited.",
            "Results from real operation."),
        new(8, "Complete and qualified", Live,
            "Hardened and open to everyone it is for: security review, recovery drills, monitoring and documentation complete, acceptance passed.",
            "Verification results and a formal sign-off."),
        new(9, "Proven in operation", Live,
            "Has run at scale over time, with support in place and a track record behind it.",
            "A record of successful operation over time."),
    ];

    /// <summary>The stage a level falls in. Level 0 is in the Concept band.</summary>
    public static string StageOf(int level) =>
        Levels.Single(l => l.Level == level).Stage;

    /// <summary>True for a level a capability may be written at: 1 to 9.</summary>
    public static bool IsWritable(int level) => level is >= MinLevel and <= MaxLevel;
}
