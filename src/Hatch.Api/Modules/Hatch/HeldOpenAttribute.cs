namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// On a controller action that holds its request open on purpose, a long poll:
/// the most seconds it may wait. <see cref="LongRequestCheck"/> adds it to the
/// bound, so a route that waits by design is not named for waiting.
/// </summary>
/// <remarks>
/// <para>Any action with a <c>wait</c> query parameter carries one; a test reads the
/// controllers to keep it so.</para>
///
/// <para>An action that carries one waits through <see cref="HeldOpenWait"/> and writes
/// no loop, sleep or catch of its own, so a caller that goes away is answered
/// quietly wherever in the wait it went. A test reads the source to keep that so
/// too, and it finds the attribute as it is written on an action: alone in its
/// brackets.</para>
/// </remarks>
[AttributeUsage(AttributeTargets.Method)]
public sealed class HeldOpenAttribute(int seconds) : Attribute
{
    /// <summary>The longest the action waits on purpose.</summary>
    public TimeSpan Allowance { get; } = TimeSpan.FromSeconds(seconds);
}
