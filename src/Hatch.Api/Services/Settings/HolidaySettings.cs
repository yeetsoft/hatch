using System.Text.Json;

namespace Hatch.Api.Services.Settings;

/// <summary>
/// Which holidays this installation keeps: the row stored under
/// <see cref="Ef.SiteSettingKeys.Holidays"/> and the shape <c>/api/holidays</c> answers with.
/// <see cref="Choices"/> holds only what an admin switched, by holiday id; the browser gives every
/// other holiday its kind's default, so the server never needs the list of holidays.
/// </summary>
public record HolidaySettings(bool Enabled, IReadOnlyDictionary<string, bool> Choices)
{
    /// <summary>The most choices one installation holds.</summary>
    public const int MaxChoices = 64;

    /// <summary>The longest holiday id.</summary>
    public const int MaxIdLength = 64;

    /// <summary>Looks on, and nothing switched: what a fresh installation answers.</summary>
    public static HolidaySettings Default { get; } = new(true, new Dictionary<string, bool>());

    /// <summary>The stored text as settings. A missing row and one nobody can read both come back as <see cref="Default"/>.</summary>
    public static HolidaySettings Parse(string? stored)
    {
        if (string.IsNullOrWhiteSpace(stored)) return Default;

        try
        {
            var read = JsonSerializer.Deserialize<HolidaySettings>(stored, JsonSerializerOptions.Web);
            return read is null ? Default : new(read.Enabled, read.Choices ?? new Dictionary<string, bool>());
        }
        catch (JsonException)
        {
            return Default;
        }
    }

    /// <summary>The text the row holds.</summary>
    public string Serialize() => JsonSerializer.Serialize(this, JsonSerializerOptions.Web);
}
