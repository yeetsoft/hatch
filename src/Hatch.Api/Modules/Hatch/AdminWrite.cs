using Hatch.Api.Ef;
using Hatch.Api.Models.Auth;
using Hatch.Api.Services.Auth;
using Microsoft.AspNetCore.Mvc;

namespace Hatch.Api.Modules.Hatch;

/// <summary>The rule a write that only an admin may make is held to.</summary>
public static class AdminWrite
{
    /// <summary>
    /// A write that is an admin's: refused to a key or a keyless runner whether the wall is up or
    /// not, and with the wall up to anybody who is not an admin. With the wall off there are no
    /// roles, so a caller that is not a program is the operator at their own machine. Checked in
    /// the action as well as by the attribute, because the role gate is dormant wherever the wall is off.
    /// </summary>
    /// <param name="sentence">What the refusal says, naming the thing that was refused.</param>
    /// <returns>The <c>403</c> to answer with, or null where the caller may go on.</returns>
    public static async Task<ObjectResult?> NotAnAdminAsync(
        this ICallerIdentity caller, AuthOptions auth, string sentence, CancellationToken ct)
    {
        var refused = await caller.IsProgramAsync(ct)
            || (auth.Enabled && (await caller.PersonAsync(ct))?.Role is not >= PersonRole.Admin);

        return refused
            ? new ObjectResult(sentence) { StatusCode = StatusCodes.Status403Forbidden }
            : null;
    }
}
