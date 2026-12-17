namespace Hatch.Api.Modules;

/// <summary>
/// A destructive change to a module's schema - dropping or renaming a column or a
/// table - run apart from Entity Framework's migrations, so it can wait for every
/// serving copy to carry it before it runs. Register one in a module with
/// <c>AddSingleton&lt;IModuleContractStep, X&gt;()</c>.
/// </summary>
/// <remarks>
/// Write <see cref="Sql"/> with <c>IF EXISTS</c>: a step may find its work already
/// done, by an operator or by an earlier, partial run. The same release that ships a
/// step must already have taken what it removes out of the entity and, for a column,
/// made it nullable - an old build still running against the schema must be able to
/// keep writing rows without it.
/// </remarks>
public interface IModuleContractStep
{
    /// <summary>Sorts by time: <c>yyyyMMddHHmmss_Name</c>, compared with <see cref="string.CompareOrdinal(string?, string?)"/>.</summary>
    string Id { get; }

    /// <summary>One sentence saying what it removes.</summary>
    string Removes { get; }

    /// <summary>The SQL it runs, inside its own transaction.</summary>
    string Sql { get; }
}
