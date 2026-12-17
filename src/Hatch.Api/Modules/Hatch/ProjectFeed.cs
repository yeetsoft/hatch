namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// The defaults and limits of a project's feed setting - see
/// <see cref="EfHatchProject.FeedFloor"/>. One home so the entity, the route and
/// the migration agree.
/// </summary>
public static class ProjectFeed
{
    /// <summary>How many tickets a feed files at once, until a project says otherwise.</summary>
    public const int DefaultBatchSize = 10;

    /// <summary>How many feeds a project may file in a day, until it says otherwise.</summary>
    public const int DefaultDailyLimit = 1;

    /// <summary>The longest brief a feed setting may carry, in characters.</summary>
    public const int BriefMaxChars = 4000;
}
