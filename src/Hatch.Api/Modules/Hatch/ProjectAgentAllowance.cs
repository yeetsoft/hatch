namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// The default and limits of how many pitches a day an agent's yes may start in a project - see
/// <see cref="EfHatchProject.AgentAllowancePerDay"/>. One home so the entity, the route and
/// the migration agree.
/// </summary>
public static class ProjectAgentAllowance
{
    /// <summary>Agents only advise, until an owner says otherwise.</summary>
    public const int DefaultPerDay = 0;

    /// <summary>The fewest it may be set to.</summary>
    public const int MinPerDay = 0;

    /// <summary>The most it may be set to.</summary>
    public const int MaxPerDay = 100;
}
