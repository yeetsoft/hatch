namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// The defaults and limits of a project's shaping pace - see
/// <see cref="EfHatchProject.ShapingDailyLimit"/>. One home so the entity, the route and
/// the migration agree.
/// </summary>
public static class ProjectShaping
{
    /// <summary>How many shapings the board files for a project in a day, until an owner says otherwise.</summary>
    public const int DefaultDailyLimit = Contracts.ReadinessProjectShapingDto.DefaultDailyLimit;

    /// <summary>The fewest a day may be set to.</summary>
    public const int MinDailyLimit = 1;

    /// <summary>The most a day may be set to.</summary>
    public const int MaxDailyLimit = 100;
}
