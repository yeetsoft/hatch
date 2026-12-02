namespace Hatch.Api.Modules;

/// <summary>
/// A step a module runs in migrate mode, after every module context has been
/// migrated. Program.cs finds each registered step without naming any module,
/// the same way it finds each <see cref="IModuleContext"/>, so the next module
/// that has data to bring forward never edits it.
/// </summary>
/// <remarks>
/// Nothing runs a step in serving mode: the migrate branch returns before the
/// host starts, and it runs once per deploy, ahead of any replica. A step may
/// therefore assume no other run of itself is going on - it is not guarded
/// against one - and it must be safe to run again, taking only what is left.
/// A step that throws fails the migration, and the next migrate-mode start
/// tries it again.
/// </remarks>
public interface IModuleMigrationStep
{
    Task RunAsync(ILogger logger, CancellationToken ct);
}
