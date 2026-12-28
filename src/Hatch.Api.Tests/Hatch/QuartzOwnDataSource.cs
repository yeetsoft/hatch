using Quartz;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// A data source name of its own for a scheduler a test builds by hand. Quartz keeps one table of
/// data sources for the whole process, <c>DBConnectionManager.Instance</c>, and a scheduler built
/// with <see cref="SchedulerBuilder"/> registers its database there under the name it was given,
/// which is <c>default</c> when it was given none. The last registration under a name wins, and
/// nothing takes one out. A job store looks its connection up by that name every time it opens
/// one. So two schedulers on two scratch databases shared the one entry, and building the second
/// moved the first, while it ran, onto the second's database: its trigger was not there, and its
/// job never fired (HA-3809).
///
/// <para>A host is not affected. <c>AddQuartz</c> gives each host a table of its own, so only a
/// scheduler built outside one shares the process's.</para>
///
/// <para>Call <see cref="UseOwnPostgres"/> where a builder would call <c>UsePostgres</c>. A guard
/// test (<c>QuartzOwnDataSourceTests</c>) fails a file that does not.</para>
/// </summary>
internal static class QuartzOwnDataSource
{
    /// <summary>
    /// <c>UsePostgres</c>, under a name no other scheduler in the process has. The name is letters
    /// and digits alone: Quartz splits its property keys on dots, so a dot would cut it in two.
    /// </summary>
    internal static void UseOwnPostgres(this SchedulerBuilder.PersistentStoreOptions store, string quartz) =>
        store.UsePostgres(c => c.ConnectionString = quartz, dataSourceName: $"own{Guid.NewGuid():N}");
}
