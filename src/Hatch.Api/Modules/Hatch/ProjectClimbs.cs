namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// The defaults and limits of how many areas of a project climb at once - see
/// <see cref="EfHatchProject.AreasClimbingAtOnce"/>. One home so the entity, the route and
/// the migration agree.
/// </summary>
public static class ProjectClimbs
{
    /// <summary>How many areas climb at once, until an owner says otherwise.</summary>
    public const int DefaultAtOnce = 3;

    /// <summary>The fewest it may be set to.</summary>
    public const int MinAtOnce = 1;

    /// <summary>The most it may be set to.</summary>
    public const int MaxAtOnce = 100;
}
