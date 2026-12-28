using Hatch.Api.Common;
using System.Text.RegularExpressions;
using Hatch.Api.Ef;
using Hatch.Api.Models.Auth;
using Hatch.Api.Services.Auth;
using Hatch.Api.Services.Settings;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Hatch.Api.Modules.Hatch;

/// <summary>What an admin changes about the holidays: a field left out is left alone, and <c>null</c> forgets a choice.</summary>
/// <param name="Enabled">False turns every look off and keeps the choices.</param>
/// <param name="Choices">Holiday id to true, false, or null to forget it.</param>
public record HolidaysPatchRequest(bool? Enabled = null, Dictionary<string, bool?>? Choices = null);

/// <summary>
/// Which holidays this installation keeps - the setting behind the looks the pages put on.
/// A read for anybody signed in or any key, since a page asks it on every load; a write for an
/// admin only, since it changes what everybody sees.
///
/// No class-level attribute, for the reason <see cref="SettingsController"/> gives: the two
/// actions are cut differently, and a method-level role attribute replaces a class-level one.
/// The server does not know the list of holidays. <see cref="HolidaySettings.Choices"/> holds
/// only what an admin switched, and the browser gives every other holiday its kind's default.
/// </summary>
[ApiController]
[Route("api/holidays")]
public partial class HolidaysController(
    AppDbContext db,
    ISiteSettingsService siteSettings,
    IOptions<AuthOptions> authOptions,
    ICallerIdentity caller) : ControllerBase
{
    /// <summary>The advisory lock's class, so this route's lock cannot collide with another's.</summary>
    internal const int LockClass = 0x686f6c;

    [GeneratedRegex(@"^[a-z0-9]+(-[a-z0-9]+)*\z")]
    private static partial Regex IdPattern();

    [HttpGet]
    [RequireRole(PersonRole.User, AcceptKey = true)]
    public async Task<ActionResult<HolidaySettings>> GetHolidays(CancellationToken ct) =>
        (await siteSettings.GetAsync(ct)).Holidays ?? HolidaySettings.Default;

    /// <summary>
    /// Changes what is named and answers with the whole value. The order is the guarantee that a
    /// refusal writes nothing: the admin rule, then every id, then a transaction that takes a lock,
    /// reads the row, merges and checks the size, and only then writes. The lock is what keeps two
    /// admins naming different holidays at once from each reading the old row and the second
    /// write losing the first.
    /// </summary>
    [HttpPatch]
    [RequireRole(PersonRole.User)]
    public async Task<ActionResult<HolidaySettings>> PatchHolidays(HolidaysPatchRequest request, CancellationToken ct)
    {
        if (await caller.NotAnAdminAsync(authOptions.Value, "choosing holidays is an admin's to do", ct) is { } refusal) return refusal;

        foreach (var id in (IEnumerable<string>?)request.Choices?.Keys ?? [])
        {
            if (id.Length > HolidaySettings.MaxIdLength || !IdPattern().IsMatch(id))
                return BadRequest($"a holiday id is lower-case letters and digits in words joined by hyphens, at most {HolidaySettings.MaxIdLength} long - not \"{id}\"");
        }

        await using var transaction = db.Database.IsRelational() ? await db.Database.BeginTransactionAsync(ct) : null;

        // Two writes at once would each read the old row, and the second would drop the first's
        // choice. The second waits here until the first has committed. The in-memory provider
        // has no such thing to take.
        if (db.Database.IsNpgsql())
            await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock({LockClass}, 0)", ct);

        var row = await db.SiteSettings.FirstOrDefaultAsync(s => s.Key == SiteSettingKeys.Holidays, ct);
        var current = HolidaySettings.Parse(row?.Value);

        var choices = new Dictionary<string, bool>(current.Choices);
        foreach (var (id, choice) in request.Choices ?? new Dictionary<string, bool?>())
        {
            if (choice is { } kept) choices[id] = kept;
            else choices.Remove(id);
        }

        if (choices.Count > HolidaySettings.MaxChoices)
            return BadRequest($"an installation holds at most {HolidaySettings.MaxChoices} holiday choices");

        var merged = new HolidaySettings(request.Enabled ?? current.Enabled, choices);

        if (row is null) db.SiteSettings.Add(new EfSiteSetting { Key = SiteSettingKeys.Holidays, Value = merged.Serialize() });
        else row.Value = merged.Serialize();
        await db.SaveChangesAsync(ct);

        if (transaction is not null) await transaction.CommitAsync(ct);

        siteSettings.Invalidate();
        return merged;
    }
}
