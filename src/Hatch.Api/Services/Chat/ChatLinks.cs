using Hatch.Api.Modules.Hatch;
using Microsoft.Extensions.Options;

namespace Hatch.Api.Services.Chat;

/// <summary>
/// Links back into Hatch for a chat message, built from the install's canonical
/// address (<see cref="HatchOptions.PublicBaseUrl"/>). Where that is unset or
/// unusable there is no honest link to give, so each method returns null and
/// the message shows plain text.
/// </summary>
public sealed class ChatLinks(IOptions<HatchOptions> options)
{
    private string? Origin => HatchOptions.NormalizeBaseUrl(options.Value.PublicBaseUrl);

    /// <summary>True when links can be built at all.</summary>
    public bool On => Origin is not null;

    /// <summary>
    /// The domain of this install's address, or null. Only a domain name with a dot in it counts: Slack
    /// takes no IP address, port or one-word host as a domain to draw link cards for.
    /// </summary>
    public string? Domain()
    {
        if (Origin is not { } origin) return null;

        var uri = new Uri(origin);
        if (uri.HostNameType != UriHostNameType.Dns) return null;

        var host = uri.IdnHost.TrimEnd('.');
        return host.Contains('.') ? host : null;
    }

    /// <summary>The page for an issue, or null.</summary>
    public string? Issue(string key) => Origin is { } origin ? $"{origin}/issues/{key}" : null;

    /// <summary>
    /// The key of the ticket an address opens on this install, in upper case, or null. The inverse of
    /// <see cref="Issue"/>: the address must have this install's scheme, host and port and no user
    /// information, and its path must be <c>/issues/KEY</c> and nothing more (no trailing slash, no
    /// sub-page). A query and a <c>#</c> part are fine. Null too where there is no address for this install.
    /// </summary>
    public string? KeyOf(string? address)
    {
        if (Origin is not { } origin || !Uri.TryCreate(origin, UriKind.Absolute, out var home)) return null;
        if (address is null || !Uri.TryCreate(address.Trim(), UriKind.Absolute, out var uri)) return null;

        if (uri.Scheme != home.Scheme || uri.Port != home.Port || uri.UserInfo.Length > 0) return null;
        if (!string.Equals(uri.IdnHost, home.IdnHost, StringComparison.OrdinalIgnoreCase)) return null;

        var prefix = home.AbsolutePath.TrimEnd('/') + "/issues/";
        if (!uri.AbsolutePath.StartsWith(prefix, StringComparison.Ordinal)) return null;

        var rest = uri.AbsolutePath[prefix.Length..];
        if (rest.Contains('/') || !IssueKey.TryParse(rest, out var projectKey, out var number)) return null;

        // int.TryParse takes "+5" and leading zeros; only the key as Hatch writes it counts.
        var key = IssueKey.Format(projectKey, number);
        return string.Equals(key, rest, StringComparison.OrdinalIgnoreCase) ? key : null;
    }

    /// <summary>The page where questions are answered, or null.</summary>
    public string? Ballot() => Origin is { } origin ? $"{origin}/ballot" : null;

    /// <summary>The Settings page, where a Slack account is linked, or null.</summary>
    public string? Settings() => Origin is { } origin ? $"{origin}/settings" : null;

    /// <summary>The Search page, run on an HQL query, or null where there is no address.</summary>
    public string? Search(string query) =>
        Origin is { } origin ? $"{origin}/search?q={Uri.EscapeDataString(query)}&mode=hql" : null;

    /// <summary>
    /// Where a person confirms a Slack link: Settings, with the secret in the
    /// query, which the page reads and posts. Null when there is no address.
    /// </summary>
    public string? LinkBack(string secret) =>
        Origin is { } origin ? $"{origin}/settings?chatLink={Uri.EscapeDataString(secret)}" : null;

    /// <summary>The goose's page, where its findings are read, or null.</summary>
    public string? Goose() => Origin is { } origin ? $"{origin}/goose" : null;

    /// <summary>
    /// The progress report, opened on the period and the wording a message was written for, or null.
    /// The page reads it as it reads its own address: <c>view=report</c>, the scope's keys with their
    /// commas as they stand, <c>for</c> always (<c>team</c>, and <c>client</c> for any other wording), and
    /// the two instants as <c>yyyy-MM-ddTHH:mm:ssZ</c>. No <c>scope</c> where no project is named.
    /// </summary>
    public string? Report(IReadOnlyList<string> projectKeys, DateTimeOffset from, DateTimeOffset to, string writtenFor)
    {
        if (Origin is not { } origin) return null;

        var scope = projectKeys.Count == 0 ? "" : $"&scope={string.Join(',', projectKeys.Select(Uri.EscapeDataString))}";
        var reader = writtenFor == "team" ? "team" : "client";

        return $"{origin}/ambitions?view=report{scope}&for={reader}&from={Instant(from)}&to={Instant(to)}";
    }

    /// <summary>
    /// The Readiness page, scoped to one project and reading from <paramref name="since"/>, as the page reads
    /// its own address: <c>scope</c> is the project's key, escaped, and <c>since</c> an instant in UTC. Null
    /// where there is no address.
    /// </summary>
    public string? Readiness(string key, DateTimeOffset since) =>
        Origin is { } origin ? $"{origin}/readiness?scope={Uri.EscapeDataString(key)}&since={Instant(since)}" : null;

    /// <summary>
    /// The cumulative flow page, scoped to these projects as the page reads its own address: one
    /// <c>project</c> for each key, keys escaped. Null where there is no address.
    /// </summary>
    public string? CumulativeFlow(IReadOnlyList<string> keys)
    {
        if (Origin is not { } origin) return null;

        var scope = string.Join('&', keys.Select(k => $"project={Uri.EscapeDataString(k)}"));

        return scope.Length == 0 ? $"{origin}/reports/cumulative-flow" : $"{origin}/reports/cumulative-flow?{scope}";
    }

    private static string Instant(DateTimeOffset at) =>
        at.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>A runner's page, or null. The name is typed by a person, so it is escaped into the path.</summary>
    public string? Runner(string name) => Origin is { } origin ? $"{origin}/runners/{Uri.EscapeDataString(name)}" : null;

    /// <summary>A conversation on the Assistant page, or null.</summary>
    public string? Conversation(Guid id) => Origin is { } origin ? $"{origin}/assistant/{id}" : null;
}
