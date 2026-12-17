namespace Hatch.Api.Modules;

/// <summary>
/// Marks a migration that the unsafe-migration test would refuse as safe anyway, and
/// says why. Put it on the migration's own <c>partial class</c>, in the file the
/// author edits, not the Designer file. See <c>docs/migrations.md</c> for what a
/// reason must show.
/// </summary>
/// <remarks>
/// A migration runs while the previous build still serves. The reason has to show
/// that the old build keeps working across it: the table or column is one no old
/// build has ever read, or the data it touches is one no old build can write.
/// </remarks>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class SafeForOldBuildsAttribute(string reason) : Attribute
{
    /// <summary>Why the old build is unaffected. Blank is refused by the test.</summary>
    public string Reason { get; } = reason;
}
