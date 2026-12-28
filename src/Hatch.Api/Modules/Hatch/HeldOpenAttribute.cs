namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// On a controller action that holds its request open on purpose, a long poll:
/// the most seconds it may wait. <see cref="LongRequestCheck"/> adds it to the
/// bound, so a route that waits by design is not named for waiting.
/// </summary>
/// <remarks>
/// Any action with a <c>wait</c> query parameter carries one; a test reads the
/// controllers to keep it so.
/// </remarks>
[AttributeUsage(AttributeTargets.Method)]
public sealed class HeldOpenAttribute(int seconds) : Attribute
{
    /// <summary>The longest the action waits on purpose.</summary>
    public TimeSpan Allowance { get; } = TimeSpan.FromSeconds(seconds);
}
