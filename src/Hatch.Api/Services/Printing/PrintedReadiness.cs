namespace Hatch.Api.Services.Printing;

/// <summary>
/// What the print view of Readiness draws from: the C# twin of the hatch app's
/// <c>PrintedReadiness</c> (<c>lib/printedReadiness.ts</c>), and spelt the same, so a field
/// renamed there is renamed here. It is handed to the page as <c>window.__hatchReadiness</c>
/// before the page's own script runs.
/// </summary>
/// <param name="Read"><c>GET /api/readiness</c>'s answer for one project, with the areas left out already gone, and stripped for Client where asked.</param>
/// <param name="Project">The project the file is of: key, name, colour and logo.</param>
/// <param name="Written"><c>client</c> or <c>team</c>: who the file is written for.</param>
/// <param name="OffsetMinutes">The reader's offset from UTC in minutes, east positive.</param>
public record PrintedReadiness(ReadinessDto Read, PrintedProject Project, string Written, int OffsetMinutes);
