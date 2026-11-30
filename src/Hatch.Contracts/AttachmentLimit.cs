namespace Hatch.Contracts;

/// <summary>
/// The largest file the board keeps, read by the command line and by the board
/// so both refuse at one size and in one sentence.
/// </summary>
public static class AttachmentLimit
{
    /// <summary>The largest file an upload may carry.</summary>
    public const int MaxBytes = 25 * 1024 * 1024;

    /// <summary>What an upload over <see cref="MaxBytes"/> is told, however far over it is.</summary>
    public const string TooLarge = "That file is larger than 25 MB.";
}
