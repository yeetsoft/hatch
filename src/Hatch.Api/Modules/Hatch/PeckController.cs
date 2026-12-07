using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Services.Settings;
using Microsoft.AspNetCore.Mvc;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Whether Peck is on, for any signed-in person or key. It answers whether Peck
/// is on or off, so the board and Peck can ask, and it deliberately does not
/// wear <see cref="RequirePeckAttribute"/>. Changing it is
/// <see cref="SettingsController.PutHatchSettings"/>'s.
/// </summary>
[ApiController]
[Route("api/peck")]
[RequireRole(PersonRole.User, AcceptKey = true)]
public class PeckController(ISiteSettingsService siteSettings) : ControllerBase
{
    [HttpGet]
    public async Task<PeckDto> GetPeck(CancellationToken ct) => new((await siteSettings.GetAsync(ct)).PeckEnabled);
}

/// <summary>Whether Peck is on.</summary>
public record PeckDto(bool Enabled);
