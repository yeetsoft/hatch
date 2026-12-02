using Hatch.Api.Ef;
using Hatch.Api.Services.Auth;
using Hatch.Api.Services.Settings;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Hatch.Api.Modules.Hatch;

/// <summary>What a name is, as a writer: a person's, a key's, both, or nobody's.</summary>
internal enum WriterKind { Neither, Person, Key, Both }

/// <summary>
/// Who a name belongs to. A history records only the name a writer went by, so
/// reading it for who wrote what starts here.
///
/// A name is a person's where a row of People holds it, or where it is the
/// local person's and the wall is off. It is a key's where a row of ApiKeys
/// holds it - revoked or not, since a revoked key still wrote what it wrote -
/// or where it is one of the board's own names. Built once and answered from
/// memory, since the upgrade asks about thousands of names.
///
/// <para><see cref="CallerIdentity.Unattributed"/> is nobody's, whoever holds
/// it today: it is what a history records for a caller Hatch could not
/// identify, a person typing with nobody signed in among them, so it is never
/// looked up.</para>
/// </summary>
internal sealed class IssueTextWriterDirectory
{
    /// <summary>The board's own names, which are a key's: it writes as a program does.</summary>
    internal static readonly IReadOnlyList<string> BoardNames =
        [ReflectionCadenceJob.Actor, "Hatch"];

    private readonly HashSet<string> people;
    private readonly HashSet<string> keys;

    internal IssueTextWriterDirectory(IEnumerable<string> people, IEnumerable<string> keys)
    {
        this.people = new HashSet<string>(people, StringComparer.Ordinal);
        this.keys = new HashSet<string>(keys.Concat(BoardNames), StringComparer.Ordinal);
    }

    /// <summary>
    /// Reads People and ApiKeys once. Every row counts - a key's revocation and a
    /// person's role say what they may do now, not what they wrote then. The
    /// local person's name is added the way <see cref="CallerIdentity"/> resolves
    /// it, and only where the wall is off.
    /// </summary>
    internal static async Task<IssueTextWriterDirectory> BuildAsync(
        AppDbContext db, ISiteSettingsService settings, IOptions<AuthOptions> options, CancellationToken ct)
    {
        var people = await db.People.AsNoTracking().Select(p => p.Name).ToListAsync(ct);
        var keys = await db.ApiKeys.AsNoTracking().Select(k => k.Name).ToListAsync(ct);

        if (!options.Value.Enabled)
            people.Add(LocalCaller.PersonNameOf((await settings.GetAsync(ct)).LocalPersonName, options.Value.LocalPerson.Name));

        return new IssueTextWriterDirectory(people, keys);
    }

    internal WriterKind KindOf(string? name)
    {
        if (name is null or CallerIdentity.Unattributed) return WriterKind.Neither;

        var person = people.Contains(name);
        var key = keys.Contains(name);
        return person && key ? WriterKind.Both
            : person ? WriterKind.Person
            : key ? WriterKind.Key
            : WriterKind.Neither;
    }
}
