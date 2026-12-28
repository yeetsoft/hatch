using Hatch.Api.Tests.Hatch;
using System.Text.RegularExpressions;

namespace Hatch.Api.Tests;

/// <summary>
/// The <c>e2e</c> jobs run in Playwright's own image, and a Playwright build
/// only drives the browser builds its own release was made for. So the image's
/// tag has to be the version of the <c>Microsoft.Playwright</c> package: a bump
/// to one and not the other leaves the job launching a browser the package does
/// not know, which fails far from the change that caused it.
///
/// <para>This reads both files and fails the build instead, naming both and both
/// versions.</para>
///
/// <para>Needs no database and no browser - it reads two text files from the
/// repository.</para>
/// </summary>
public class PlaywrightImageTagTests
{
    // `playwright/dotnet:v1.63.0-noble`: the version between the `v` and the
    // distro suffix. Anchored to non-comment lines, since the job's comment says
    // `Playwright's own image` and may one day quote a tag, and an unanchored
    // pattern would stay green if the real `image:` line were changed or removed.
    private static readonly Regex ImagePattern = new(@"^[^#\r\n]*playwright/dotnet:v(\d+\.\d+\.\d+)-", RegexOptions.Multiline);

    private static readonly Regex PackagePattern = new(@"^[^\r\n]*Include=""Microsoft\.Playwright""\s+Version=""(\d+\.\d+\.\d+)""", RegexOptions.Multiline);

    [Fact]
    public async Task TheBrowserJobsImageTagIsThePlaywrightPackagesVersion()
    {
        var root = MinimalDatabases.RepositoryRoot();
        var ciText = await File.ReadAllTextAsync(Path.Combine(root, ".github", "workflows", "ci.yml"));
        var csprojText = await File.ReadAllTextAsync(Path.Combine(root, "src", "Hatch.Api", "Hatch.Api.csproj"));

        // Two jobs name the image: one builds in it, the other runs the browsers.
        var images = ImagePattern.Matches(ciText).Select(m => m.Groups[1].Value).ToList();
        var package = PackagePattern.Match(csprojText);
        Assert.True(images.Count > 0, $".github/workflows/ci.yml has no line matching {ImagePattern}; this test expects a non-comment line naming `mcr.microsoft.com/playwright/dotnet:v<version>-<distro>`.");
        Assert.True(package.Success, $"src/Hatch.Api/Hatch.Api.csproj has no line matching {PackagePattern}; this test expects `<PackageReference Include=\"Microsoft.Playwright\" Version=\"<version>\" />`.");

        Assert.All(images, image => Assert.True(
            image == package.Groups[1].Value,
            $".github/workflows/ci.yml runs an e2e job in playwright/dotnet:v{image} but src/Hatch.Api/Hatch.Api.csproj references Microsoft.Playwright {package.Groups[1].Value} - the image's browsers are the ones its version of Playwright drives; bump every line together."));
    }
}
